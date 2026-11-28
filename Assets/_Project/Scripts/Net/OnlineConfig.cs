using System;
using UnityEngine;

namespace WingingIt.Net
{
    /// <summary>
    /// Where quick-join looks for a match: the Edgegap matchmaker's API URL and client token if there is one, else the
    /// local network (<see cref="LanDiscovery"/>), also asking <see cref="ServerAddresses"/> directly. Read from
    /// <c>Resources/Online.json</c> (a build's defaults) and then the command line: <c>-matchmaker URL</c>,
    /// <c>-matchmakerToken T</c>, <c>-serverAddress A[,B]</c>.
    /// </summary>
    [Serializable]
    public class OnlineConfig
    {
        public string matchmakerUrl = "";
        public string matchmakerToken = "";
        /// <summary>Comma-separated addresses asked directly, besides the broadcast (a server on another subnet, or this PC).</summary>
        public string serverAddresses = NetLaunch.DefaultAddress;
        /// <summary>Seconds a quick-join searches before giving up.</summary>
        public float searchSeconds = 60f;

        static OnlineConfig s_current;

        public static OnlineConfig Current => s_current ??= Load(Environment.GetCommandLineArgs());

        public bool UsesMatchmaker => !string.IsNullOrWhiteSpace(matchmakerUrl);

        public string[] ServerAddresses => (serverAddresses ?? "").Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);

        public static OnlineConfig Load(string[] args)
        {
            var asset = Resources.Load<TextAsset>("Online");
            var config = asset != null ? JsonUtility.FromJson<OnlineConfig>(asset.text) : new OnlineConfig();
            for (int i = 0; i + 1 < args.Length; i++)
            {
                switch (args[i].ToLowerInvariant())
                {
                    case "-matchmaker": config.matchmakerUrl = args[i + 1]; break;
                    case "-matchmakertoken": config.matchmakerToken = args[i + 1]; break;
                    case "-serveraddress": config.serverAddresses = args[i + 1]; break;
                }
            }
            return config;
        }
    }
}
