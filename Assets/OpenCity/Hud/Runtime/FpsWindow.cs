namespace OpenCity.Hud
{
    /// <summary>
    /// The HUD's frame rate: frames over the time they took, renewed twice a second. A frame that is not the game's (a smoke's
    /// screenshot is read back and written on the main thread, 0.2-0.5 s) can be left out with its time, or the next picture shows
    /// the picture before it (lane perf-dealer).
    /// </summary>
    public sealed class FpsWindow
    {
        public const double Seconds = 0.5;
        double time;
        int frames;

        /// <summary>Frames per second over the last full window (0 before the first).</summary>
        public double Value { get; private set; }

        /// <summary>One frame that took <paramref name="seconds"/>; <paramref name="counts"/> false leaves it out.</summary>
        public void Add(double seconds, bool counts = true)
        {
            if (!counts || !(seconds > 0)) return;
            time += seconds;
            frames++;
            if (time < Seconds) return;
            Value = frames / time;
            time = 0;
            frames = 0;
        }
    }
}
