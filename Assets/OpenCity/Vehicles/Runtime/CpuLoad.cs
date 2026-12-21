using System.Diagnostics;
using System.Globalization;

namespace OpenCity.Vehicles
{
    /// <summary>
    /// How busy the PC was over a stretch of a smoke, and with whose work (lane perf-dealer): the cores this process used, the cores
    /// every other program used, and how long the main thread really ran. A long frame while the main thread hardly ran and other
    /// programs held the cores is the PC's load, not the game's cost: the owner build's 8-13 fps "at the dealer" was read as the
    /// game's. <see cref="Take"/> is a mark on the main thread; <see cref="Add"/> sums the stretch between two marks.
    /// </summary>
    public struct CpuLoad
    {
        /// <summary>From this share of the PC's logical cores in other programs' hands a stretch's frame times do not judge the game.</summary>
        public const double BusyShare = 0.5;

        public double WallMs, MachineMs, OwnMs, MainMs;
        public long Frames;

        public static CpuLoad Take(long frames) => new CpuLoad
        {
            WallMs = Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency, MachineMs = CpuClock.MachineMs(),
            OwnMs = CpuClock.CyclesPerMs > 0 ? CpuClock.Process() / CpuClock.CyclesPerMs : 0,
            MainMs = CpuClock.CyclesPerMs > 0 ? CpuClock.Thread() / CpuClock.CyclesPerMs : 0, Frames = frames,
        };

        /// <summary>This plus the stretch from <paramref name="a"/> to <paramref name="b"/>.</summary>
        public CpuLoad Add(CpuLoad a, CpuLoad b) => new CpuLoad
        {
            WallMs = WallMs + b.WallMs - a.WallMs, MachineMs = MachineMs + b.MachineMs - a.MachineMs, OwnMs = OwnMs + b.OwnMs - a.OwnMs,
            MainMs = MainMs + b.MainMs - a.MainMs, Frames = Frames + b.Frames - a.Frames,
        };

        /// <summary>Cores in use, mean over the stretch: this process's, and everybody else's (never under 0: the two clocks differ a little).</summary>
        public double OwnCores => WallMs > 0 ? OwnMs / WallMs : 0;
        public double OtherCores => WallMs > 0 ? System.Math.Max(0, (MachineMs - OwnMs) / WallMs) : 0;
        /// <summary>CPU time the main thread got per frame (ms): well under the frame's main-thread time means it waited or was held.</summary>
        public double MainCpuMs => Frames > 0 ? MainMs / Frames : 0;

        /// <summary>Other programs held at least <see cref="BusyShare"/> of a PC with <paramref name="cores"/> logical cores.</summary>
        public bool Busy(int cores) => cores > 0 && OtherCores >= BusyShare * cores;

        public string Json(int cores) => string.Format(CultureInfo.InvariantCulture,
            "{{\"seconds\":{0:0.0},\"ownCores\":{1:0.0},\"otherCores\":{2:0.0},\"mainCpuMsPerFrame\":{3:0.00},\"pcBusy\":{4}}}",
            WallMs / 1000, OwnCores, OtherCores, MainCpuMs, Busy(cores) ? "true" : "false");
    }
}
