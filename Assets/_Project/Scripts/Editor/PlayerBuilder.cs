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

        /// <summary>
        /// A Windows development build in Builds/WindowsDev/, for tests that need what release builds leave out (the fake
        /// ad network behind <c>-watchAd</c>).
        /// </summary>
        public static void BuildWindowsDevelopment()
        {
            string outputDir = Path.Combine(OutputRoot(), "WindowsDev");
            Build(BuildTarget.StandaloneWindows64, Path.Combine(outputDir, ProductName + ".exe"), development: true);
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

        /// <summary>Builds for whichever of Windows / Android the Editor is on, then switches to the other (build it next call).</summary>
        public static void BuildAll()
        {
            bool android = EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android;
            if (android) BuildAndroid(); else BuildWindows();
            if (android) BuildWindows(); else BuildAndroid();
        }

        static void Build(BuildTarget target, string locationPathName, bool server = false, bool development = false)
        {
            // URP picks the shader variants to keep from the quality levels of the Editor's active platform, not the
            // build's: an Android build made from a Windows-set Editor strips every Lit/Unlit/Terrain variant the
            // phone's Mobile_RPAsset needs, and the device draws only the custom shaders (sky, tree billboards).
            // So switch first and build on the next call, once the switch has settled.
            if (EditorUserBuildSettings.activeBuildTarget != target)
            {
                EditorUserBuildSettings.SwitchActiveBuildTarget(BuildPipeline.GetBuildTargetGroup(target), target);
                Debug.LogWarning($"[PlayerBuilder] {target}: switched the Editor to {target}; nothing built. " +
                                 "Run the build again now that shaders strip for this platform.");
                return;
            }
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
                options = development ? BuildOptions.Development : BuildOptions.None
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;
            Debug.Log($"[PlayerBuilder] {target}{(server ? " server" : "")}{(development ? " development" : "")}: {summary.result} in {summary.totalTime.TotalSeconds:F0}s, " +
                      $"{summary.totalErrors} errors -> {locationPathName} ({summary.totalSize / (1024 * 1024)} MB)");
        }

        static string OutputRoot()
        {
            return Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Builds");
        }
    }
}
