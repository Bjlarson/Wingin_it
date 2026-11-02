using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using UnityEditor;
using Debug = UnityEngine.Debug;

namespace WingingIt.Editor
{
    /// <summary>
    /// Catches a script stuck in play mode. The Editor's main thread ticks <see cref="EditorApplication.update"/> every
    /// frame; a background thread watches that heartbeat, and when play mode has gone <see cref="StallSeconds"/> without
    /// one it aborts the main thread. Mono raises a <see cref="ThreadAbortException"/> wherever the loop is, so the
    /// console (and <c>Logs/Editor.log</c>) gets its stack and the Editor comes back; play mode then stops. Outside play
    /// mode it does nothing (imports, builds and domain reloads block the main thread for minutes on purpose).
    /// Off with <c>Winging It/Debug/Play Mode Hang Watchdog</c>.
    /// </summary>
    [InitializeOnLoad]
    internal static class PlayModeHangWatchdog
    {
        const float StallSeconds = 30f;
        const string PrefKey = "WingingIt.HangWatchdog";
        const string MenuPath = "Winging It/Debug/Play Mode Hang Watchdog";
        const string HangLog = "Logs/PlayModeHangs.log";

        static readonly Thread Main;
        static readonly Stopwatch Clock = Stopwatch.StartNew();
        static long _lastBeat;
        static volatile bool _playing, _enabled, _stopping, _aborted;
        static Thread _watcher;

        static PlayModeHangWatchdog()
        {
            Main = Thread.CurrentThread;
            _enabled = EditorPrefs.GetBool(PrefKey, true);
            _playing = EditorApplication.isPlaying;
            EditorApplication.update += Beat;
            AssemblyReloadEvents.beforeAssemblyReload += () => _stopping = true;
            _watcher = new Thread(Watch) { IsBackground = true, Name = "Play Mode Hang Watchdog" };
            _watcher.Start();
        }

        static void Beat()
        {
            Interlocked.Exchange(ref _lastBeat, Clock.ElapsedMilliseconds);
            _playing = EditorApplication.isPlaying && !EditorApplication.isCompiling;
            if (_aborted)
            {
                _aborted = false;
                EditorApplication.isPlaying = false; // whatever hung would only hang again
            }
        }

        static void Watch()
        {
            while (!_stopping)
            {
                Thread.Sleep(1000);
                if (!_enabled || !_playing || _aborted)
                    continue;
                float stalled = (Clock.ElapsedMilliseconds - Interlocked.Read(ref _lastBeat)) / 1000f;
                if (stalled < StallSeconds)
                    continue;
                string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} play mode main thread stuck {stalled:0} s: aborting it for a stack";
                try { File.AppendAllText(HangLog, line + Environment.NewLine); } catch (IOException) { }
                Debug.LogError($"[HangWatchdog] {line}. The ThreadAbortException below shows where it was.");
                _aborted = true;
                try
                {
#pragma warning disable SYSLIB0006, CS0618
                    Main.Abort();
#pragma warning restore SYSLIB0006, CS0618
                }
                catch (Exception e)
                {
                    Debug.LogError($"[HangWatchdog] couldn't abort the main thread ({e.GetType().Name}); attach a debugger to Unity.exe for its stack.");
                }
            }
        }

        [MenuItem(MenuPath)]
        static void Toggle()
        {
            _enabled = !_enabled;
            EditorPrefs.SetBool(PrefKey, _enabled);
        }

        [MenuItem(MenuPath, true)]
        static bool ToggleCheck()
        {
            Menu.SetChecked(MenuPath, _enabled);
            return true;
        }
    }
}
