using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace WingingIt.Net
{
    /// <summary>
    /// Starting the game as a network peer from the command line. Any of <c>-server</c>, <c>-host</c> or
    /// <c>-client [address]</c> skips the main menu and opens the <c>NetTest</c> scene, which starts that way at once
    /// (<see cref="NetSession"/>). The rest are optional:
    /// <list type="bullet">
    /// <item><c>-port N</c> (default 7777) and <c>-map Map_Name</c> (the server's map; clients get it from the server).</item>
    /// <item><c>-autopilot</c>: the local plane flies a set course instead of reading the controls (unattended tests).</item>
    /// <item><c>-quitAfter S</c>, <c>-screenshot path.png</c> and <c>-screenshotAt S</c>: for scripted test runs.</item>
    /// </list>
    /// A dedicated server: <c>Planes.exe -batchmode -nographics -server -logFile server.log</c>.
    /// </summary>
    public static class NetLaunch
    {
        public enum Mode { None, Server, Host, Client }

        public struct Options
        {
            public Mode LaunchMode;
            public string Address;
            public ushort Port;
            public string Map;
            public bool Autopilot;
            public float QuitAfter;
            public string Screenshot;
            public float ScreenshotAt;
        }

        public const string SceneName = "NetTest";
        public const string DefaultAddress = "127.0.0.1";

        public static Options Current { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ReadCommandLine() => Current = Parse(Environment.GetCommandLineArgs());

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void OpenNetScene()
        {
            if (Current.LaunchMode != Mode.None && SceneManager.GetActiveScene().name != SceneName)
                SceneManager.LoadScene(SceneName);
        }

        public static Options Parse(string[] args)
        {
            var o = new Options { Address = DefaultAddress, ScreenshotAt = 20f };
            for (int i = 0; i < args.Length; i++)
            {
                string next = i + 1 < args.Length && !args[i + 1].StartsWith("-") ? args[i + 1] : null;
                switch (args[i].ToLowerInvariant())
                {
                    case "-server": o.LaunchMode = Mode.Server; break;
                    case "-host": o.LaunchMode = Mode.Host; break;
                    case "-client":
                        o.LaunchMode = Mode.Client;
                        if (next != null)
                            o.Address = next;
                        break;
                    case "-port":
                        if (ushort.TryParse(next, out ushort port))
                            o.Port = port;
                        break;
                    case "-map": o.Map = next; break;
                    case "-autopilot": o.Autopilot = true; break;
                    case "-quitafter": o.QuitAfter = ParseFloat(next); break;
                    case "-screenshot": o.Screenshot = next; break;
                    case "-screenshotat": o.ScreenshotAt = ParseFloat(next); break;
                }
            }
            return o;
        }

        static float ParseFloat(string s) =>
            float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : 0f;
    }
}
