using System.Collections;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Networking;

namespace WingingIt.Net
{
    /// <summary>
    /// The game mode screen's FIND MATCH: looks for a server running that mode with room and joins it
    /// (<see cref="NetLaunch.Join"/>). With a matchmaker set (<see cref="OnlineConfig"/>) it queues an Edgegap ticket in
    /// the mode's profile and waits for a server to be assigned; without, it asks the local network
    /// (<see cref="LanDiscovery"/>) every second and takes the fullest server with room. The server fills the rest of
    /// both teams with bots, so one player is enough for a match. Lives across the scene change on its own object.
    /// </summary>
    public class QuickJoin : MonoBehaviour
    {
        public enum State { Idle, Searching, Joining, Failed }

        static QuickJoin s_instance;

        public static State Current { get; private set; }
        /// <summary>One line for the card: "FINDING MATCH… 12 s", "NO SERVER FOUND".</summary>
        public static string Status { get; private set; } = "";
        public static bool IsBusy => Current is State.Searching or State.Joining;

        string _mode;
        int _classIndex;
        string _ticket;
        float _started;

        /// <summary>Starts looking for a <paramref name="mode"/> match to fly <paramref name="classIndex"/> in.</summary>
        public static void Find(string mode, int classIndex)
        {
            if (s_instance == null)
            {
                var go = new GameObject("Quick Join");
                DontDestroyOnLoad(go);
                s_instance = go.AddComponent<QuickJoin>();
            }
            s_instance.Begin(mode, classIndex);
        }

        /// <summary>Stops looking (and takes the ticket out of the queue).</summary>
        public static void Cancel()
        {
            if (s_instance == null || !IsBusy)
                return;
            s_instance.StopAllCoroutines();
            s_instance.DropTicket();
            Current = State.Idle;
            Status = "";
        }

        /// <summary>Back to idle after a failure has been shown.</summary>
        public static void Clear()
        {
            if (Current == State.Failed)
            {
                Current = State.Idle;
                Status = "";
            }
        }

        void Begin(string mode, int classIndex)
        {
            StopAllCoroutines();
            _mode = mode;
            _classIndex = classIndex;
            _ticket = null;
            _started = Time.unscaledTime;
            Current = State.Searching;
            Status = "FINDING MATCH…";
            var config = OnlineConfig.Current;
            StartCoroutine(config.UsesMatchmaker ? Matchmake(config) : SearchLan(config));
        }

        float Waited => Time.unscaledTime - _started;

        void Fail(string why)
        {
            Debug.Log($"[Net] quick-join {_mode}: {why}");
            Current = State.Failed;
            Status = why;
        }

        void Join(string address, ushort port)
        {
            if (!System.Net.IPAddress.TryParse(address, out _))
            {
                try
                {
                    var found = System.Array.Find(System.Net.Dns.GetHostAddresses(address),
                        a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork);
                    if (found != null)
                        address = found.ToString();
                }
                catch (System.Net.Sockets.SocketException e)
                {
                    Fail($"CAN'T FIND {address}: {e.Message}".ToUpperInvariant());
                    return;
                }
            }
            Debug.Log($"[Net] quick-join {_mode}: joining {address}:{port}");
            Current = State.Joining;
            Status = "JOINING…";
            NetLaunch.Join(address, port, _classIndex);
            Current = State.Idle;
        }

        // ---- Local network ----

        IEnumerator SearchLan(OnlineConfig config)
        {
            using var finder = new LanDiscovery.Finder();
            float nextAsk = 0f;
            while (Waited < config.searchSeconds)
            {
                if (Time.unscaledTime >= nextAsk)
                {
                    finder.Ask(config.ServerAddresses);
                    nextAsk = Time.unscaledTime + 1f;
                }
                yield return null;
                finder.Poll();
                if (LanDiscovery.Pick(finder.Found, _mode) is { } server && Waited > 0.5f) // a moment for every answer
                {
                    Debug.Log($"[Net] quick-join: found {server}");
                    Join(server.Address, server.Port);
                    yield break;
                }
                Status = $"FINDING MATCH… {Waited:0} S";
            }
            Fail("NO SERVER FOUND");
        }

        // ---- Edgegap matchmaker ----

        /// <summary>The matchmaker profile a mode queues in: its card id, lower case ("teams", "ramroyale").</summary>
        public static string ProfileFor(string mode) => (mode ?? "teams").ToLowerInvariant();

        IEnumerator Matchmake(OnlineConfig config)
        {
            string url = config.matchmakerUrl.TrimEnd('/') + "/tickets";
            string body = $"{{\"profile\":\"{ProfileFor(_mode)}\",\"player_ip\":null,\"attributes\":{{}}}}";
            using (var post = Request(url, "POST", config, body))
            {
                yield return post.SendWebRequest();
                if (post.result != UnityWebRequest.Result.Success)
                {
                    Fail($"MATCHMAKER: {post.error}".ToUpperInvariant());
                    yield break;
                }
                _ticket = Field(post.downloadHandler.text, "id");
            }
            if (string.IsNullOrEmpty(_ticket))
            {
                Fail("MATCHMAKER: NO TICKET");
                yield break;
            }
            Debug.Log($"[Net] quick-join {_mode}: ticket {_ticket}");
            while (Waited < config.searchSeconds)
            {
                yield return new WaitForSecondsRealtime(1f);
                using var get = Request($"{url}/{_ticket}", "GET", config);
                yield return get.SendWebRequest();
                if (get.responseCode == 429)
                    continue; // too many requests: the next poll is a second away anyway
                if (get.result != UnityWebRequest.Result.Success)
                {
                    _ticket = null; // 404: gone (expired or removed)
                    Fail($"MATCHMAKER: {get.error}".ToUpperInvariant());
                    yield break;
                }
                string text = get.downloadHandler.text;
                string status = Field(text, "status");
                Status = status == "SEARCHING" ? $"FINDING MATCH… {Waited:0} S" : "STARTING SERVER…";
                if (status == "CANCELLED")
                {
                    Fail("MATCHMAKER: CANCELLED");
                    yield break;
                }
                if (status == "HOST_ASSIGNED" && TryAssignment(text, out string host, out ushort port))
                {
                    _ticket = null; // matched: the matchmaker clears it on its own
                    Join(host, port);
                    yield break;
                }
            }
            DropTicket();
            Fail("NO MATCH FOUND");
        }

        void DropTicket()
        {
            var config = OnlineConfig.Current;
            if (string.IsNullOrEmpty(_ticket) || !config.UsesMatchmaker)
                return;
            Request($"{config.matchmakerUrl.TrimEnd('/')}/tickets/{_ticket}", "DELETE", config).SendWebRequest()
                .completed += op => ((UnityWebRequestAsyncOperation)op).webRequest.Dispose();
            _ticket = null;
        }

        static UnityWebRequest Request(string url, string method, OnlineConfig config, string json = null)
        {
            var request = new UnityWebRequest(url, method) { downloadHandler = new DownloadHandlerBuffer(), timeout = 10 };
            if (json != null)
            {
                request.uploadHandler = new UploadHandlerRaw(System.Text.Encoding.UTF8.GetBytes(json));
                request.SetRequestHeader("Content-Type", "application/json");
            }
            if (!string.IsNullOrEmpty(config.matchmakerToken))
                request.SetRequestHeader("Authorization", config.matchmakerToken);
            return request;
        }

        /// <summary>A top-level string field of a ticket's JSON (the first by that name).</summary>
        public static string Field(string json, string name)
        {
            var m = Regex.Match(json ?? "", $"\"{Regex.Escape(name)}\"\\s*:\\s*\"([^\"]*)\"");
            return m.Success ? m.Groups[1].Value : null;
        }

        /// <summary>
        /// Where an assigned ticket's server is: its <c>public_ip</c> (the transport wants an address; else the
        /// <c>fqdn</c>, looked up on joining) and the external port of its game port (the one named <c>gameport</c>,
        /// else the first with an <c>external</c>).
        /// </summary>
        public static bool TryAssignment(string json, out string host, out ushort port)
        {
            port = 0;
            int at = json?.IndexOf("\"assignment\"", System.StringComparison.Ordinal) ?? -1;
            host = null;
            if (at < 0)
                return false;
            string assignment = json.Substring(at);
            host = Field(assignment, "public_ip");
            if (string.IsNullOrEmpty(host))
                host = Field(assignment, "fqdn");
            int game = assignment.IndexOf("\"gameport\"", System.StringComparison.Ordinal);
            var m = Regex.Match(game >= 0 ? assignment.Substring(game) : assignment, "\"external\"\\s*:\\s*(\\d+)");
            return !string.IsNullOrEmpty(host) && m.Success && ushort.TryParse(m.Groups[1].Value, out port);
        }
    }
}
