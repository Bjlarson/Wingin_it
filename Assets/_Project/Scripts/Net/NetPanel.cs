using System.IO;
using Unity.Netcode;
using UnityEngine;
using WingingIt.Flight;
using WingingIt.Maps;

namespace WingingIt.Net
{
    /// <summary>
    /// The <c>NetTest</c> scene's dev screen: before anything starts, a connect panel (map, address, Host / Server /
    /// Join); after, a stats box (F3 hides it) with the round trip, the planes, and how often and how far the own plane's
    /// prediction was corrected. The same stats go to the log every few seconds, and the scripted-test options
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
        bool _shotTaken;

        public void Configure(NetSession netSession) => session = netSession;

        void Start()
        {
            _map = MapInfo.All.Count > 0 ? MapInfo.All[0].Scene : "Map_IslandV2";
            _nextLog = logInterval;
        }

        void Update()
        {
            var launch = NetLaunch.Current;
            float t = Time.realtimeSinceStartup;
            if (!string.IsNullOrEmpty(launch.Screenshot) && !_shotTaken && t >= launch.ScreenshotAt)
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
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            if (keyboard != null && keyboard.f3Key.wasPressedThisFrame)
                _showStats = !_showStats;
        }

        void OnGUI()
        {
            if (session.Mode == NetLaunch.Mode.None)
                DrawConnectPanel();
            else if (_showStats)
                GUI.Box(new Rect(10, 10, 360, 150), StatsText().Replace(" | ", "\n"));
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
            if (net.IsServer)
                foreach (var p in FindObjectsByType<NetworkPlane>(FindObjectsSortMode.None))
                    if (!p.IsOwnedByServer)
                        text += $" | client {p.OwnerClientId}: queued {p.ServerQueued}, starved {p.ServerStarved}, dropped {p.ServerDropped}";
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
                }
            }
            return text;
        }

        void LogStats() => Debug.Log($"[Net] t={Time.realtimeSinceStartup:F0}s {StatsText()}");
    }
}
