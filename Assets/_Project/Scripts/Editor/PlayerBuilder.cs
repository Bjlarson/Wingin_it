using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace WingingIt.Editor
{
    /// Command-line friendly player builds. Outputs land in <project>/Builds/<Platform>/.
    /// Call from the CLI or eval, e.g. PlayerBuilder.BuildAndroid(). No menu items on purpose: menus can block on dialogs.
    public static class PlayerBuilder
    {
        const string ProductName = "Planes";

        public static void BuildWindows()
        {
            string outputDir = Path.Combine(OutputRoot(), "Windows");
            Build(BuildTarget.StandaloneWindows64, Path.Combine(outputDir, ProductName + ".exe"));
        }

        public static void BuildAndroid()
        {
            string outputDir = Path.Combine(OutputRoot(), "Android");
            Build(BuildTarget.Android, Path.Combine(outputDir, ProductName + ".apk"));
        }

        /// <summary>
        /// The headless Linux dedicated server (needs the Linux Dedicated Server module): Builds/LinuxServer/, what the
        /// Edgegap container runs (Server/Dockerfile).
        /// </summary>
        public static void BuildLinuxServer()
        {
            string outputDir = Path.Combine(OutputRoot(), "LinuxServer");
            Build(BuildTarget.StandaloneLinux64, Path.Combine(outputDir, ProductName + "Server.x86_64"), server: true);
        }

        public static void BuildAll()
        {
            BuildWindows();
            BuildAndroid();
        }

        static void Build(BuildTarget target, string locationPathName, bool server = false)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(locationPathName));

            var scenes = new List<string>();
            foreach (EditorBuildSettingsScene scene in EditorBuildSettings.scenes)
            {
                if (scene.enabled) scenes.Add(scene.path);
            }

            var options = new BuildPlayerOptions
            {
                scenes = scenes.ToArray(),
                locationPathName = locationPathName,
                target = target,
                subtarget = server ? (int)StandaloneBuildSubtarget.Server : (int)StandaloneBuildSubtarget.Player,
                options = BuildOptions.None
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;
            Debug.Log($"[PlayerBuilder] {target}{(server ? " server" : "")}: {summary.result} in {summary.totalTime.TotalSeconds:F0}s, " +
                      $"{summary.totalErrors} errors -> {locationPathName} ({summary.totalSize / (1024 * 1024)} MB)");
        }

        static string OutputRoot()
        {
            return Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Builds");
        }
    }
}
