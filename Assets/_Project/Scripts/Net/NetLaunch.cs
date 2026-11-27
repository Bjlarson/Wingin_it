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
    /// <item><c>-autopilot</c>: the local plane flies a set course instead of reading the controls (unattended tests).
    /// With <c>-hunt</c> it chases the nearest enemy plane instead and shoots at it; with <c>-steady</c> it flies the
    /// circuit as one level, even turn, an easy target. With <c>-ordnance</c> it uses its rockets, missiles and bombs
    /// too: a hunter fires rockets when they're lined up and a missile at each lock, and anyone with bombs drops one
    /// every so often. With <c>-raid</c> the circuit goes round the enemy home field, into its AA. With <c>-run</c> it
    /// flies banner runs, low through the enemy's stand and then its own (Capture the Banner).</item>
    /// <item><c>-bot</c> (with <c>-autopilot</c>): the local plane is flown by the usual bot brain instead, with the
    /// mode's duties by its client number (banner runner or defender, capture lander or cover), reading the mode's
    /// state as this client mirrors it.</item>
    /// <item><c>-mode Id</c>: the server's game mode, a game mode card's id (<c>Teams</c>, <c>Banner</c>,
    /// <c>Domination</c>, <c>RamRoyale</c>; default Teams). Clients get it from the server with the map.</item>
    /// <item><c>-class N</c>: the class to fly (an index into the session's classes; by default they take turns).</item>
    /// <item><c>-noLagComp</c>: the server tests bullets and rockets against where planes are, to compare with lag
    /// compensation.</item>
    /// <item><c>-teamSize N</c> (planes per team, bots filling the rest; 0: no bots), <c>-warmup S</c> and
    /// <c>-matchLength S</c>: the server's match (<see cref="NetMatch"/>).</item>
    /// <item><c>-quitAfter S</c>, <c>-screenshot path.png</c> and <c>-screenshotAt S</c>: for scripted test runs.</item>
    /// <item><c>-exitWhenEmpty S</c> (server): stop after S seconds with no players (a hosted server, so an empty
    /// match costs nothing; <see cref="HostedServer"/>).</item>
    /// <item><c>-quickJoin Mode</c>: from the main menu, quick-join that mode at once as FIND MATCH does
    /// (<see cref="QuickJoin"/>; with the other test options, e.g. <c>-autopilot</c>).</item>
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
            public bool Hunt;
            public bool Steady;
            public bool Ordnance;
            public bool Ability;
            public bool Raid;
            /// <summary>With <see cref="Autopilot"/>: a bot brain flies the local plane.</summary>
            public bool Bot;
            /// <summary>With <see cref="Autopilot"/>: banner runs through the enemy's stand and home (Capture the Banner).</summary>
            public bool Run;
            /// <summary>The server's game mode (a <see cref="Match.GameModeInfo.Id"/>); null for Teams.</summary>
            public string GameMode;
            /// <summary>-1: whatever the server gives.</summary>
            public int ClassIndex;
            /// <summary>The skin to fly in place of the profile's equipped one (test clients on one PC share a profile).</summary>
            public string Skin;
            /// <summary>The smoke trail to fly in place of the profile's equipped one (test clients, as <see cref="Skin"/>).</summary>
            public string Trail;
            /// <summary>The shoot-down blast to go down in, in place of the profile's equipped one (test clients, as <see cref="Skin"/>).</summary>
            public string Explosion;
            /// <summary>The nose art to wear in place of the profile's equipped one (test clients, as <see cref="Skin"/>).</summary>
            public string Decal;
            public bool NoLagComp;
            /// <summary>Server: planes per team, bots filling the places players don't (-1: the scene's).</summary>
            public int TeamSize;
            /// <summary>Server: seconds of warmup before each match (-1: the scene's).</summary>
            public float Warmup;
            /// <summary>Server: seconds of play (0: the Teams card's length).</summary>
            public float MatchLength;
            public float QuitAfter;
            /// <summary>Server: seconds with nobody connected before it stops itself (0: never). See <see cref="HostedServer"/>.</summary>
            public float ExitWhenEmpty;
            public string Screenshot;
            public float ScreenshotAt;
            /// <summary>With <see cref="Screenshot"/>: take it from behind and beside the nearest other pilot's plane
            /// (two stills, <c>_rear</c> and <c>_side</c>), to see the skin, trail and nose art this peer draws for them.</summary>
            public bool ShotOther;
            /// <summary>Joined from the main menu (quick-join): a player's match, not a test run.</summary>
            public bool FromMenu;
            /// <summary>
            /// <c>-watchAd [s]</c>: this many seconds after the server pays a round (default 2), press its WATCH AD
            /// double; -1: never. In a development build it puts in the Editor's fake ad network where the build has none,
            /// so a test client can (a release build gets no free doubles from it).
            /// </summary>
            public float WatchAd;
            /// <summary>A game mode to quick-join at once from the main menu, as FIND MATCH does (scripted tests).</summary>
            public string QuickJoin;
        }

        public const string SceneName = "NetTest";
        public const string MenuScene = "MainMenu";
        public const string DefaultAddress = "127.0.0.1";

        public static Options Current { get; private set; }

        /// <summary>The skin this peer's player flies: <see cref="Options.Skin"/>, else the profile's equipped one.</summary>
        public static string EquippedSkin =>
            !string.IsNullOrEmpty(Current.Skin) ? Current.Skin : Profile.PlayerProfile.Current.EquippedSkin;

        /// <summary>The trail this peer's player flies: <see cref="Options.Trail"/>, else the profile's equipped one.</summary>
        public static string EquippedTrail =>
            !string.IsNullOrEmpty(Current.Trail) ? Current.Trail : Profile.PlayerProfile.Current.EquippedTrail;

        /// <summary>The blast this peer's player goes down in: <see cref="Options.Explosion"/>, else the profile's equipped one.</summary>
        public static string EquippedExplosion =>
            !string.IsNullOrEmpty(Current.Explosion) ? Current.Explosion : Profile.PlayerProfile.Current.EquippedExplosion;

        /// <summary>The nose art this peer's player wears: <see cref="Options.Decal"/>, else the profile's equipped one.</summary>
        public static string EquippedDecal =>
            !string.IsNullOrEmpty(Current.Decal) ? Current.Decal : Profile.PlayerProfile.Current.EquippedDecal;

        /// <summary>From the main menu: open the network scene as a client of <paramref name="address"/>, flying <paramref name="classIndex"/>.</summary>
        public static void Join(string address, ushort port, int classIndex)
        {
            var o = Current; // a scripted quick-join keeps its test options (autopilot...)
            o.LaunchMode = Mode.Client;
            o.Address = address;
            o.Port = port;
            o.ClassIndex = classIndex;
            o.FromMenu = true;
            Current = o;
            SceneManager.LoadScene(SceneName);
        }

        /// <summary>Leaving a match joined from the menu: back to the main menu, as if never launched.</summary>
        public static void BackToMenu()
        {
            var o = Parse(Array.Empty<string>());
            o.QuickJoin = null;
            Current = o;
            SceneManager.LoadScene(MenuScene);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ReadCommandLine() => Current = Parse(Environment.GetCommandLineArgs());

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void OpenNetScene()
        {
            if (Current.LaunchMode != Mode.None && SceneManager.GetActiveScene().name != SceneName)
                SceneManager.LoadScene(SceneName);
            else if (Current.LaunchMode == Mode.None && !string.IsNullOrEmpty(Current.QuickJoin))
                Net.QuickJoin.Find(Current.QuickJoin, Current.ClassIndex);
        }

        public static Options Parse(string[] args)
        {
            var o = new Options { Address = DefaultAddress, ScreenshotAt = 20f, ClassIndex = -1, TeamSize = -1, Warmup = -1f, WatchAd = -1f };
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
                    case "-hunt": o.Hunt = true; break;
                    case "-steady": o.Steady = true; break;
                    case "-ordnance": o.Ordnance = true; break;
                    case "-ability": o.Ability = true; break;
                    case "-raid": o.Raid = true; break;
                    case "-bot": o.Bot = true; break;
                    case "-run": o.Run = true; break;
                    case "-mode": o.GameMode = next; break;
                    case "-quickjoin": o.QuickJoin = next ?? "Teams"; break;
                    case "-class":
                        if (int.TryParse(next, out int classIndex))
                            o.ClassIndex = classIndex;
                        break;
                    case "-skin": o.Skin = next; break;
                    case "-trail": o.Trail = next; break;
                    case "-blast": o.Explosion = next; break;
                    case "-decal": o.Decal = next; break;
                    case "-nolagcomp": o.NoLagComp = true; break;
                    case "-teamsize":
                        if (int.TryParse(next, out int teamSize))
                            o.TeamSize = Math.Max(0, teamSize);
                        break;
                    case "-warmup": o.Warmup = Math.Max(0f, ParseFloat(next)); break;
                    case "-matchlength": o.MatchLength = ParseFloat(next); break;
                    case "-quitafter": o.QuitAfter = ParseFloat(next); break;
                    case "-exitwhenempty": o.ExitWhenEmpty = ParseFloat(next); break;
                    case "-screenshot": o.Screenshot = next; break;
                    case "-screenshotat": o.ScreenshotAt = ParseFloat(next); break;
                    case "-shotother": o.ShotOther = true; break;
                    case "-watchad": o.WatchAd = next != null ? Math.Max(0f, ParseFloat(next)) : 2f; break;
                }
            }
            return o;
        }

        static float ParseFloat(string s) =>
            float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : 0f;
    }
}
