namespace OpenCity.Traffic
{
    /// <summary>
    /// Time spent in a state that is only looked at now and then: each look counts the time since the look before it when the state held
    /// then. A smoke's driver looks once per rendered frame, however many physics steps that frame had, so a fixed time per look is wrong:
    /// traffic-drive counted 2/120 s per look and reported 12.07 s of a 21.99 s red at 33 frames a second.
    /// </summary>
    public sealed class WaitClock
    {
        double last = double.NaN;
        bool held;
        public double Seconds { get; private set; }
        /// <summary>The looks at which the state held.</summary>
        public int Looks { get; private set; }

        /// <summary>The state as it is at <paramref name="now"/> (s, any clock that does not run backwards).</summary>
        public void Look(double now, bool holds)
        {
            if (held && now > last) Seconds += now - last;
            last = now;
            held = holds;
            if (holds) Looks++;
        }
    }
}
