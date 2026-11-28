using System.IO;
using System.Text;
using Unity.Netcode;
using UnityEngine;
using WingingIt.Flight;
using WingingIt.Maps;
using WingingIt.Match;
using WingingIt.Profile;

namespace WingingIt.Net
{
    /// <summary>
    /// The <c>NetTest</c> scene's dev screen: before anything starts, a connect panel (map, address, Host / Server /
    /// Join); after, a stats box (F3 hides it) with the round trip, the planes, how often and how far the own plane's
    /// prediction was corrected, and the guns and damage, and the match (clock, score, the mode's headline and world:
    /// banners, capture fields, planes still flying; the kill feed; the scoreboard at the end). The same stats go to the
    /// log every few seconds, and the scripted-test options
    /// (<see cref="NetLaunch"/>: screenshot, quit after) run from here.
    /// </summary>
    public class NetPanel : MonoBehaviour
    {
        [SerializeField] NetSession session;
        [Tooltip("Seconds between stats lines in the log.")]
        [SerializeField] float logInterval = 5f;

        string _map, _address = NetLaunch.DefaultAddress;
        bool _showStats = true;
        float _nextLog;
        int _loggedFrame;
        float _loggedAt;
        bool _shotTaken;

        public void Configure(NetSession netSession) => session = netSession;

        void Start()
        {
            _map = MapInfo.All.Count > 0 ? MapInfo.All[0].Scene : "Map_IslandV2";
            _nextLog = logInterval;
            _showStats = !NetLaunch.Current.FromMenu; // a player's match: F3 shows them
            if (NetLaunch.Current.WatchAd >= 0f && Debug.isDebugBuild && RewardedAds.Backend == null)
                RewardedAds.Backend = new FakeAdBackend(); // a test client's ads where the build has none; never a release build's free coins
        }

        /// <summary>
        /// <c>-shotOther</c>: two stills of the nearest other pilot's plane as this peer draws it, one from behind and
        /// above (skin, trail) and one from the front quarter (nose art), through a throwaway camera. False while there
        /// is no other pilot flying.
        /// </summary>
        bool TryShootOther(string path)
        {
            var own = session.LocalPlane;
            Vector3 from = own != null && own.Plane != null ? own.Plane.transform.position : Vector3.zero;
            PlaneController best = null;
            float bestDist = float.MaxValue;
            foreach (var net in NetworkPlane.All)
            {
                if (net == own || net.IsBot || net.Plane == null || !net.Plane.gameObject.activeInHierarchy) continue;
                if (!net.Plane.IsAlive) continue;
                float d = (net.Plane.transform.position - from).sqrMagnitude;
                if (d < bestDist) { bestDist = d; best = net.Plane; }
            }
            if (best == null) return false;
            var tr = best.transform;
            string full = Path.GetFullPath(path);
            string stem = Path.Combine(Path.GetDirectoryName(full), Path.GetFileNameWithoutExtension(full));
            Render(tr.position - tr.forward * 22f + tr.up * 6f, tr.position + tr.forward * 4f, $"{stem}_rear.png");
            Render(tr.position + tr.forward * 9f + tr.right * 7f + tr.up * 1.5f, tr.position, $"{stem}_side.png");
            Debug.Log($"[Net] Screenshot of {best.name} -> {stem}_rear.png / _side.png");
            return true;

            static void Render(Vector3 at, Vector3 lookAt, string file)
            {
                var go = new GameObject("ShotOtherCamera");
                var cam = go.AddComponent<Camera>();
                if (Camera.main != null) cam.CopyFrom(Camera.main);
                go.transform.SetPositionAndRotation(at, Quaternion.LookRotation(lookAt - at, Vector3.up));
                cam.fieldOfView = 50f;
                cam.nearClipPlane = 0.3f;
                var rt = new RenderTexture(1280, 720, 24);
                cam.targetTexture = rt;
                cam.Render();
                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;
                File.WriteAllBytes(file, tex.EncodeToPNG());
                cam.targetTexture = null;
                Object.Destroy(tex);
                Object.Destroy(rt);
                Object.Destroy(go);
            }
        }

        /// <summary>The in-match menu of a match joined from the menu (Esc / Start / ☰): RESUME or LEAVE MATCH.</summary>
        bool _menuOpen;

        void SetMenu(bool open)
        {
            _menuOpen = open;
            var own = session.LocalPlane;
            var input = own != null && own.Plane != null ? own.Plane.GetComponent<Input.PlayerFlightInput>() : null;
            if (input != null)
                input.enabled = !open; // released controls: the plane flies on with the stick centred, as offline
        }

        void Update()
        {
            var launch = NetLaunch.Current;
            float t = Time.realtimeSinceStartup;
            if (!string.IsNullOrEmpty(launch.Screenshot) && !_shotTaken && t >= launch.ScreenshotAt && launch.ShotOther)
            {
                if (TryShootOther(launch.Screenshot))
                    _shotTaken = true; // else: nobody else flying yet, try again next frame
            }
            else if (!string.IsNullOrEmpty(launch.Screenshot) && !_shotTaken && t >= launch.ScreenshotAt)
            {
                _shotTaken = true;
                ScreenCapture.CaptureScreenshot(Path.GetFullPath(launch.Screenshot));
                Debug.Log($"[Net] Screenshot -> {launch.Screenshot}");
            }
            if (launch.QuitAfter > 0f && t >= launch.QuitAfter)
            {
                LogStats();
                Debug.Log("[Net] Quitting (quitAfter)");
                Application.Quit();
            }
            if (t >= _nextLog)
            {
                _nextLog = t + logInterval;
                if (session.Mode != NetLaunch.Mode.None)
                    LogStats();
            }
            var offer = session.Match != null ? session.Match.CoinDouble : null;
            if (launch.WatchAd >= 0f && offer != null && offer.LastResult == null && t >= session.Match.CoinDoubleAt + launch.WatchAd
                && offer.CanWatch(RewardedAds.Backend))
            {
                Debug.Log($"[Net] watchAd: pressing {offer.ButtonLabel(RewardedAds.Backend)} ({session.Match.View.Phase})");
                offer.Watch(PlayerProfile.Current, RewardedAds.Backend);
            }
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            if (keyboard != null && keyboard.f3Key.wasPressedThisFrame)
                _showStats = !_showStats;
            var pad = UnityEngine.InputSystem.Gamepad.current;
            if (launch.FromMenu && !session.IsDisconnected
                && (keyboard != null && keyboard.escapeKey.wasPressedThisFrame || pad != null && pad.startButton.wasPressedThisFrame))
                SetMenu(!_menuOpen);
        }

        /// <summary>Joined from the menu, the panel is drawn for a 1080-high screen, so a phone's isn't specks.</summary>
        float UiScale => NetLaunch.Current.FromMenu ? Mathf.Max(1f, Screen.height / 1080f) : 1f;

        void OnGUI()
        {
            if (session.Mode == NetLaunch.Mode.None)
            {
                DrawConnectPanel();
                return;
            }
            float scale = UiScale;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            float width = Screen.width / scale, height = Screen.height / scale;
            if (NetLaunch.Current.FromMenu && DrawPlayerScreens(width, height))
                return;
            if (_showStats)
                GUI.Box(new Rect(10, 10, 420, 300), StatsText().Replace(" | ", "\n"));
            if (session.Match != null && session.Match.View.HasState)
            {
                float boxH = session.Match.View.Phase == MatchPhase.Ended ? 420 : 230;
                GUI.Box(new Rect(width - 380, 10, 370, boxH), MatchText());
                DrawCoinDouble(new Rect(width - 380, 20 + boxH, 370, 70));
            }
        }

        /// <summary>
        /// The round's WATCH AD double under the match box, from the scoreboard through the next warmup, while this
        /// platform has an ad network (<see cref="RewardedAds.Backend"/>) and the coins aren't doubled yet.
        /// </summary>
        void DrawCoinDouble(Rect rect)
        {
            var offer = session.Match.CoinDouble;
            var ads = RewardedAds.Backend;
            if (offer == null || !offer.Offered(ads))
                return;
            var style = new GUIStyle(GUI.skin.button) { fontSize = 24 };
            bool wasEnabled = GUI.enabled;
            GUI.enabled = offer.CanWatch(ads);
            if (GUI.Button(rect, offer.ButtonLabel(ads), style))
                offer.Watch(PlayerProfile.Current, ads);
            GUI.enabled = wasEnabled;
        }

        /// <summary>
        /// What a player who joined from the menu sees besides the HUD: the ☰ button, the in-match menu, and once the
        /// connection is gone (lost, refused, the server closed) why, with the way back. True when it covers the rest.
        /// </summary>
        bool DrawPlayerScreens(float width, float height)
        {
            var big = new GUIStyle(GUI.skin.button) { fontSize = 28 };
            var label = new GUIStyle(GUI.skin.box) { fontSize = 26, alignment = TextAnchor.MiddleCenter, wordWrap = true };
            if (session.IsDisconnected)
            {
                GUI.Box(new Rect(width / 2 - 300, height / 2 - 120, 600, 120), session.Status, label);
                if (GUI.Button(new Rect(width / 2 - 200, height / 2 + 20, 400, 80), "BACK TO MENU", big))
                    session.Leave();
                return true;
            }
            if (!_menuOpen)
            {
                if (GUI.Button(new Rect(width - 470, 10, 80, 80), "☰", big)) // beside the match box, clear of the minimap and the buttons
                    SetMenu(true);
                return false;
            }
            GUI.Box(new Rect(width / 2 - 220, height / 2 - 150, 440, 300), "", label);
            if (GUI.Button(new Rect(width / 2 - 180, height / 2 - 110, 360, 90), "RESUME", big))
                SetMenu(false);
            if (GUI.Button(new Rect(width / 2 - 180, height / 2 + 20, 360, 90), "LEAVE MATCH", big))
                session.Leave();
            return false;
        }

        /// <summary>The match: phase and clock, the score, then the kill feed (the scoreboard once it's over).</summary>
        string MatchText()
        {
            var match = session.Match;
            var view = match.View;
            int seconds = Mathf.CeilToInt(view.TimeLeft);
            var mode = session.GameMode;
            string name = (mode.Info != null ? mode.Info.Name : "Teams").ToUpperInvariant();
            string phase = view.Phase switch
            {
                MatchPhase.Menu => "WAITING FOR PLAYERS",
                MatchPhase.Countdown => $"{name} · WARMUP {seconds} s",
                MatchPhase.Playing => $"{name} {seconds / 60}:{seconds % 60:00}",
                _ => $"MATCH OVER (next in {seconds} s)",
            };
            var text = new StringBuilder(phase).Append('\n');
            if (view.Phase == MatchPhase.Ended)
            {
                text.Append(match.ScoreboardText("\n"));
                if (match.Payout is { } payout)
                    text.Append('\n').Append(payout.Breakdown);
                if (match.CoinDouble is { Current: DoubleCoinsOffer.State.Doubled } doubled)
                    text.Append("\nAD DOUBLED · +").Append(doubled.Bonus.ToString("#,0")).Append(" COINS");
                if (match.Xp is { } xp)
                    text.Append('\n').Append(xp.Breakdown);
                return text.ToString();
            }
            if (!view.FreeForAll)
                for (int t = 0; t < view.TeamCount; t++)
                    text.Append(t == 0 ? "" : "   ").Append(NetMatchView.TeamName(t)).Append(' ').Append(view.TeamScore(t));
            if (mode is not TeamsMode && !string.IsNullOrEmpty(view.Result))
                text.Append(view.FreeForAll ? "" : "\n").Append(view.Result);
            string world = match.ModeText();
            if (world.Length > 0)
                text.Append('\n').Append(world.Replace(" / ", "\n"));
            if (match.Spectating != null)
                text.Append("\nOUT · watching ").Append(match.Spectating.name);
            foreach (var line in view.Feed)
                text.Append('\n').Append(line);
            return text.ToString();
        }

        void DrawConnectPanel()
        {
            GUILayout.BeginArea(new Rect(20, 20, 320, 220), GUI.skin.box);
            GUILayout.Label("Network test");
            GUILayout.Label("Map (host / server)");
            _map = GUILayout.TextField(_map);
            if (GUILayout.Button("Host"))
                session.StartHost(_map);
            if (GUILayout.Button("Dedicated server"))
                session.StartServer(_map);
            GUILayout.Label("Server address");
            _address = GUILayout.TextField(_address);
            if (GUILayout.Button("Join"))
                session.StartClient(_address);
            GUILayout.EndArea();
        }

        string StatsText()
        {
            var net = session.Network;
            string text = $"{session.Mode}: {session.Status}";
            if (net == null || !net.IsListening)
                return text;
            int planes = FindObjectsByType<NetworkPlane>(FindObjectsSortMode.None).Length;
            text += $" | planes {planes}";
            if (session.Match != null)
            {
                text += $"{(net.IsServer ? $", bots {session.Match.BotCount}" : "")} | match {session.Match.View.Summary()}";
                string world = session.Match.ModeText();
                if (world.Length > 0)
                    text += $" | {world}{(net.IsServer ? "" : $" ({session.Match.ModeSyncs} syncs)")}";
            }
            if (session.AirDefense != null)
                text += $" | {session.AirDefense.StatsText()}";
            if (net.IsServer)
                foreach (var p in FindObjectsByType<NetworkPlane>(FindObjectsSortMode.None))
                    if (!p.IsOwnedByServer)
                        text += $" | client {p.OwnerClientId}: queued {p.ServerQueued}, starved {p.ServerStarved}, dropped {p.ServerDropped}"
                            + $"; rewind {p.RewindSeconds * 1000f:F0} ms; fired {p.ShotsFired}, hits {p.HitsDealt} ({p.DamageDealt:F0} dmg)"
                            + $"; aim rewound {AimText(p.AimRewound)}, now {AimText(p.AimNow)}; {OrdnanceText(p)}; {AbilityText(p)}; {HealthText(p.Health)}";
            var own = session.LocalPlane;
            if (own != null && own.Plane != null)
            {
                var plane = own.Plane;
                text += $" | {plane.Speed * 3.6f:F0} km/h, {plane.Position.y:F0} m{(plane.IsAlive ? "" : " (down)")}";
                float nearest = float.PositiveInfinity;
                foreach (var other in PlaneController.All)
                    if (other != plane && other.IsAlive)
                        nearest = Mathf.Min(nearest, Vector3.Distance(other.transform.position, plane.transform.position));
                if (nearest < float.PositiveInfinity)
                    text += $", nearest plane {nearest:F0} m";
                if (!net.IsServer)
                {
                    float mean = own.Corrections > 0 ? own.TotalCorrection / own.Corrections : 0f;
                    text += $" | input delay {own.InputDelay * 1000f:F0} ms (pending {own.PendingInputs})"
                        + $" | snapshots {own.Snapshots}, corrections {own.Corrections}"
                        + $" | correction last {own.LastCorrection:F3} m, mean {mean:F3} m, max {own.MaxCorrection:F3} m";
                    var guns = own.Guns;
                    text += $" | guns: fired {own.ShotsFired}, hits here {(guns != null ? guns.PredictedHits : 0)}, "
                        + $"confirmed {own.HitsConfirmed} ({own.DamageConfirmed:F0} dmg), heat {(guns != null ? guns.Heat : 0f):F2}, aim {AimText(own.AimSeen)}"
                        + $" | ours: {OrdnanceText(own)}; {AbilityText(own)} | {HealthText(own.Health)}";
                    foreach (var p in FindObjectsByType<NetworkPlane>(FindObjectsSortMode.None))
                        if (p != own && !p.IsBot)
                            text += $" | client {p.OwnerClientId} seen: {OrdnanceText(p)}; {AbilityText(p)}; {HealthText(p.Health)}";
                }
            }
            return text;
        }

        /// <summary>Rounds aimed near an enemy, their mean miss and how many passed within 5 m, e.g. "40 rounds, miss 12.3 m, 9 close".</summary>
        static string AimText(in NetworkPlane.AimStats a) => $"{a.Rounds} rounds, miss {a.MeanMiss:F1} m, {a.Close} close";

        /// <summary>
        /// Each of the plane's rockets, missiles and bombs it carries: launches and blasts (on the server, what happened;
        /// on a client, the server's shown here, or for our own rockets and bombs, fired here), hits and damage (server:
        /// dealt; owner: confirmed), ammo, and the missile lock, e.g. "rockets 6 launched, 6 blasts, 2 hits (31 dmg), ammo 2".
        /// </summary>
        static string OrdnanceText(NetworkPlane p)
        {
            string text = "";
            Add(WeaponKind.Rockets, p.Rockets);
            Add(WeaponKind.Missiles, p.Missiles);
            Add(WeaponKind.Bombs, p.Bombs);
            if (p.Missiles != null && p.Missiles.IsEquipped && p.Missiles.LockTarget != null)
                text += $", lock {p.Missiles.LockProgress:F2} on {p.Missiles.LockTarget.name}";
            return text.Length > 0 ? text : "no ordnance";

            void Add(WeaponKind kind, IOrdnance weapon)
            {
                if (weapon == null || weapon.Ammo == 0 && weapon.Launches == 0 && p.Launched[(int)kind] == 0)
                    return;
                int k = (int)kind;
                bool firedHere = p.IsOwner && !p.IsServer && weapon.PredictsLaunches;
                int launched = firedHere ? weapon.Launches : p.Launched[k];
                text += $"{(text.Length > 0 ? ", " : "")}{kind.ToString().ToLowerInvariant()} {launched} launched"
                    + $"{(firedHere ? "" : $", {p.Blasts[k]} blasts")}, {p.OrdnanceHits[k]} hits ({p.OrdnanceDamage[k]:F0} dmg), ammo {weapon.Ammo}";
            }
        }

        /// <summary>The ability, how often it started and what it's doing, e.g. "Afterburner used 3, cooldown 12.4 s".</summary>
        static string AbilityText(NetworkPlane p)
        {
            var a = p.Ability;
            if (a == null || a.Stats == null)
                return "no ability";
            string now = a.IsActive ? $"active {a.ActiveTimeLeft:F1} s" : a.CooldownLeft > 0f ? $"cooldown {a.CooldownLeft:F1} s" : "ready";
            return $"{a.Stats.displayName} used {p.AbilityUses}, {now}";
        }

        /// <summary>
        /// Every part's HP (%, in <see cref="PlanePartType"/> order: body, wings, stabilizers, engine) and the parts lost,
        /// e.g. "hp 64.0 0.0 100.0 100.0 100.0 91.3, lost WingLeft".
        /// </summary>
        static string HealthText(PlaneHealth health)
        {
            if (health == null)
                return "no health";
            string text = "hp";
            for (int i = 0; i < PlanePart.TypeCount; i++)
            {
                var part = health.GetPart((PlanePartType)i);
                text += $" {(part != null ? part.NormalizedHealth * 100f : 0f):F1}";
            }
            int lost = health.LostPartsMask;
            if (lost == 0)
                return text;
            text += ", lost";
            for (int i = 0; i < PlanePart.TypeCount; i++)
                if ((lost & (1 << i)) != 0)
                    text += " " + (PlanePartType)i;
            return text;
        }

        void LogStats()
        {
            string text = StatsText();
            var own = session.LocalPlane;
            float fps = (Time.frameCount - _loggedFrame) / Mathf.Max(0.001f, Time.realtimeSinceStartup - _loggedAt);
            if (own != null && own.Plane != null && session.Network != null && !session.Network.IsServer)
            {
                own.TakePops(out float transformPop, out float drawnPop);
                text += $" | biggest frame pop: transform {transformPop:F2} m, drawn {drawnPop:F2} m ({fps:F0} fps)";
            }
            else if (session.Network != null && session.Network.IsServer)
                text += $" | {fps:F0} fps, {session.Players}/{session.Capacity} players";
            Debug.Log($"[Net] t={Time.realtimeSinceStartup:F0}s {text}");
            _loggedFrame = Time.frameCount;
            _loggedAt = Time.realtimeSinceStartup;
        }
    }
}
