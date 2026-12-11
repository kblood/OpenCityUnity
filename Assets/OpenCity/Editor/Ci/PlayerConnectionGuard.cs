using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace OpenCity.EditorTools
{
    /// <summary>
    /// Keeps development players off the network. A development build's boot.config says player-connection-mode=Listen:
    /// the player then listens for the editor / profiler on every interface and multicasts its address, and Windows
    /// Firewall shows an "allow access" prompt on the user's desktop (it takes the focus) for every new OpenCity.exe path
    /// (each unpacked build has its own; focus guard round 5, 2026-12-11). After every development build this rewrites the
    /// player's boot.config so the player connection listens on 127.0.0.1 only and never multicasts:
    ///   player-connection-listen-address=127.0.0.1, player-connection-multicast=false, player-connection-debug=0,
    ///   wait-for-managed-debugger=0, and no player-connection-ip lines (the build machine's LAN addresses).
    /// The editor's Attach-to-player and the profiler still reach it on this PC (127.0.0.1). To profile without any live
    /// connection, run the player with -profiler-enable -profiler-log-file &lt;file.raw&gt; [-profiler-capture-frame-count N]
    /// and open the .raw in the Profiler window. OpenCity's gpu-run checks (and patches) the unpacked copy again before a
    /// local run, so a build made before this guard is safe too.
    /// </summary>
    public sealed class PlayerConnectionGuard : IPostprocessBuildWithReport
    {
        public int callbackOrder => 10_000; // after everything else that may write the Data folder

        /// <summary>The boot.config keys this guard owns; any other line is kept as the build wrote it.</summary>
        static readonly string[] Owned = { "player-connection-ip", "player-connection-listen-address", "player-connection-multicast",
            "player-connection-debug", "wait-for-managed-debugger" };

        public static readonly string[] LoopbackLines = { "player-connection-listen-address=127.0.0.1", "player-connection-multicast=false",
            "player-connection-debug=0", "wait-for-managed-debugger=0" };

        /// <summary>
        /// boot.config text with the player connection held to 127.0.0.1 (see the class summary). A boot.config without
        /// player-connection-mode (a release build: no player connection) comes back unchanged.
        /// </summary>
        public static string LoopbackOnly(string text)
        {
            var lines = (text ?? "").Replace("\r\n", "\n").Split('\n').Where(line => line.Length > 0).ToList();
            if (!lines.Any(line => Key(line) == "player-connection-mode")) return text;
            var kept = lines.Where(line => !Owned.Contains(Key(line))).ToList();
            kept.AddRange(LoopbackLines);
            return string.Join("\n", kept) + "\n";
        }

        static string Key(string line)
        {
            int eq = line.IndexOf('=');
            return (eq < 0 ? line : line.Substring(0, eq)).Trim();
        }

        /// <summary>The boot.config of a standalone player at <paramref name="exePath"/> (&lt;name&gt;_Data/boot.config next to it).</summary>
        public static string BootConfigOf(string exePath)
        {
            string dir = Path.GetDirectoryName(exePath) ?? ".";
            string name = Path.GetFileNameWithoutExtension(exePath);
            return Path.Combine(dir, name + "_Data", "boot.config");
        }

        public void OnPostprocessBuild(BuildReport report)
        {
            var summary = report.summary;
            bool dev = (summary.options & BuildOptions.Development) != 0;
            var risky = summary.options & (BuildOptions.AllowDebugging | BuildOptions.ConnectWithProfiler | BuildOptions.WaitForPlayerConnection
                | BuildOptions.ConnectToHost);
            if (risky != 0) Debug.LogWarning($"[ci] PlayerConnectionGuard: build options {risky} are ignored here: the player connection stays on 127.0.0.1 without a debugger");
            if (!dev) return;
            string file = BootConfigOf(summary.outputPath);
            if (!File.Exists(file)) { Debug.LogWarning($"[ci] PlayerConnectionGuard: no boot.config at {file}"); return; }
            string before = File.ReadAllText(file);
            string after = LoopbackOnly(before);
            if (after != before) File.WriteAllText(file, after);
            Debug.Log($"[ci] PlayerConnectionGuard: {file}: player connection on 127.0.0.1 only, no multicast, no managed debugger");
        }
    }
}
