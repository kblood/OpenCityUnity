# Window and focus sampler for player smokes (tools/window-watch.mjs runs it; see there). Windows only.
# Every IntervalMs: the foreground window (GetForegroundWindow: handle, pid, process name; never its title) and, for each running OpenCity.exe whose path contains
# Match, every top-level window it owns (EnumWindows) with IsWindowVisible, IsIconic, rect, class and title. One JSON line
# per sample goes to Out. Stops when StopFile exists, after MaxS seconds, or IdleExitS seconds after the last matching
# player exited (it waits up to MaxS for the first one).
param(
  [Parameter(Mandatory = $true)][string]$Match,
  [Parameter(Mandatory = $true)][string]$Out,
  [int]$IntervalMs = 100,
  [int]$MaxS = 3600,
  [string]$StopFile = '',
  [int]$IdleExitS = 20
)
$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

public static class OpenCityWindowWatch
{
    delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc callback, IntPtr lParam);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    struct Rect { public int Left, Top, Right, Bottom; }

    static string Q(string s)
    {
        if (s == null) return "null";
        var b = new StringBuilder("\"");
        foreach (char c in s)
        {
            if (c == '"' || c == '\\') b.Append('\\').Append(c);
            else if (c < 0x20) b.Append("\\u").Append(((int)c).ToString("x4"));
            else b.Append(c);
        }
        return b.Append('"').ToString();
    }

    static string Text(IntPtr hwnd) { var b = new StringBuilder(256); GetWindowText(hwnd, b, 256); return b.ToString(); }
    static string Class(IntPtr hwnd) { var b = new StringBuilder(256); GetClassName(hwnd, b, 256); return b.ToString(); }

    static readonly Dictionary<int, bool> matches = new Dictionary<int, bool>();
    static readonly Dictionary<uint, string> names = new Dictionary<uint, string>();

    static string ProcessName(uint pid)
    {
        string name;
        if (names.TryGetValue(pid, out name)) return name;
        try { using (var p = Process.GetProcessById((int)pid)) name = p.ProcessName; } catch { name = "?"; }
        names[pid] = name;
        return name;
    }

    public static int Run(string match, string outPath, int intervalMs, int maxS, string stopFile, int idleExitS)
    {
        var clock = Stopwatch.StartNew();
        long lastPlayerMs = -1;
        int samples = 0;
        using (var w = new StreamWriter(outPath, false, new UTF8Encoding(false)))
        {
            while (true)
            {
                long now = clock.ElapsedMilliseconds;
                if (now > maxS * 1000L) break;
                if (!string.IsNullOrEmpty(stopFile) && File.Exists(stopFile)) break;
                if (lastPlayerMs >= 0 && now - lastPlayerMs > idleExitS * 1000L) break;

                var players = new List<int>();
                foreach (var p in Process.GetProcessesByName("OpenCity"))
                {
                    try
                    {
                        bool ok;
                        if (!matches.TryGetValue(p.Id, out ok))
                        {
                            string path = "";
                            try { path = p.MainModule.FileName; } catch { }
                            ok = path.IndexOf(match, StringComparison.OrdinalIgnoreCase) >= 0;
                            // A process that has just started may not show its path yet: ask again next sample.
                            if (path.Length > 0) matches[p.Id] = ok;
                        }
                        if (ok && !p.HasExited) players.Add(p.Id);
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
                if (players.Count > 0) lastPlayerMs = now;

                var line = new StringBuilder();
                IntPtr fg = GetForegroundWindow();
                uint fgPid;
                GetWindowThreadProcessId(fg, out fgPid);
                line.Append("{\"t\":").Append(now);
                line.Append(",\"fg\":{\"hwnd\":").Append(fg.ToInt64()).Append(",\"pid\":").Append(fgPid)
                    .Append(",\"name\":").Append(Q(fgPid == 0 ? "" : ProcessName(fgPid))).Append('}'); // no title: other windows are the user's
                line.Append(",\"players\":[");
                for (int k = 0; k < players.Count; k++)
                {
                    uint pid = (uint)players[k];
                    int all = 0;
                    var visible = new StringBuilder();
                    EnumWindows((hwnd, l) =>
                    {
                        uint owner;
                        GetWindowThreadProcessId(hwnd, out owner);
                        if (owner != pid) return true;
                        all++;
                        if (!IsWindowVisible(hwnd)) return true;
                        Rect r;
                        GetWindowRect(hwnd, out r);
                        if (visible.Length > 0) visible.Append(',');
                        visible.Append("{\"hwnd\":").Append(hwnd.ToInt64()).Append(",\"class\":").Append(Q(Class(hwnd))).Append(",\"title\":").Append(Q(Text(hwnd)))
                            .Append(",\"iconic\":").Append(IsIconic(hwnd) ? "true" : "false")
                            .Append(",\"rect\":[").Append(r.Left).Append(',').Append(r.Top).Append(',').Append(r.Right).Append(',').Append(r.Bottom).Append("]}");
                        return true;
                    }, IntPtr.Zero);
                    if (k > 0) line.Append(',');
                    line.Append("{\"pid\":").Append(pid).Append(",\"windows\":").Append(all).Append(",\"visible\":[").Append(visible).Append("]}");
                }
                line.Append("]}");
                w.WriteLine(line.ToString());
                w.Flush();
                samples++;
                Thread.Sleep(intervalMs);
            }
        }
        return samples;
    }
}
'@
$n = [OpenCityWindowWatch]::Run($Match, $Out, $IntervalMs, $MaxS, $StopFile, $IdleExitS)
Write-Output "window-watch: $n samples"
