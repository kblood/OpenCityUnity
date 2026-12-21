using GameSystems.Weather;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Look
{
    /// <summary>
    /// The city on the day/night clock (lane day-cycle, BACKLOG 35). <see cref="Night"/> and <see cref="ClockHour"/> are the city's
    /// time for everybody (the shops' hours, the ambience, the kerb's parked cars, the police's eyes); a play session's clock is
    /// the only one that sets them, through <see cref="SetClock"/>. Until it does the city stands at the pinned time it was loaded
    /// with, lit exactly as before, which is what the tests, the look routes and the smokes compare their frames at.
    /// </summary>
    public sealed partial class CityLook
    {
        /// <summary>Seconds the street lamps, and the traffic's, take to come on one after the other with the clock running (2 s, all together, without).</summary>
        public const double DuskSwitchS = 12;
        /// <summary>The least time between two renders of the sky's reflection while the clock runs (s, real time).</summary>
        public const float SkyRefreshGapS = 1.2f;

        /// <summary>The clock has the city's light (<see cref="SetClock"/>).</summary>
        public bool FollowClock { get; private set; }
        /// <summary>The city's time, 0-24 (<see cref="ClockHour"/> without its rounding).</summary>
        public double Hour => FollowClock ? clockHour : ClockHour;
        double clockHour;
        float nextSkyRefresh;
        int skyRender = -1; // the probe render under way

        /// <summary>
        /// The time is <paramref name="hour"/> (0-24). The first call hands the light to the clock. <paramref name="jump"/>: the time
        /// did not get here by itself (a load, a wait, a pinned hour), so the lamps, the light groups and the sky are set at once.
        /// </summary>
        public void SetClock(double hour, bool jump = false)
        {
            if (!Ready || Lights == null) return;
            clockHour = SkyClock.WrapHour(hour);
            ClockHour = Mathf.Min((float)clockHour, 23.99999f);
            Night = (float)DayLight.At(clockHour).Dark;
            if (!FollowClock)
            {
                FollowClock = true;
                jump = true;
                Lamps.FadeS = DuskSwitchS;
                LookGlobals.SetSpread(true);
                Lights.StartClock(clockHour);
            }
            if (!jump) return;
            lampsSet = false;
            appliedNight = Night;
            LookGlobals.SetLight(Night);
            Lights.StepClock(clockHour);
            RefreshSky();
            Groups?.Update(Night, ClockHour, force: true);
        }

        /// <summary>The clock lets go: the city stands at the pinned <paramref name="night"/> and <paramref name="hour"/>, lit as a pinned look.</summary>
        public void StopClock(float night, float hour)
        {
            Night = night;
            ClockHour = hour;
            if (!FollowClock) return;
            FollowClock = false;
            Lamps.FadeS = new LampSwitch().FadeS;
            LookGlobals.SetSpread(false);
            LookGlobals.SetLight(Night);
            appliedNight = Night;
            lampsSet = false;
            Lights.StopClock(Night, RefreshSky);
            Groups?.Update(Night, ClockHour, force: true);
        }

        /// <summary>The frame's light with the clock running: all that is cheap now, the sky's reflection when it is out of date.</summary>
        void StepClock()
        {
            if (!Mathf.Approximately(Night, appliedNight))
            {
                appliedNight = Night;
                LookGlobals.SetLight(Night);
            }
            Lights.StepClock(clockHour);
            // a render under way: the old picture shows, at the brightness faded from its own sky, until the new one is done
            if (skyRender >= 0 && probe != null && probe.IsFinishedRendering(skyRender)) { skyRender = -1; Lights.SkyRenderEnds(); }
            if (probe != null) probe.intensity = Lights.ReflectionScale / Lights.SkyDisplay;
            if (Time.unscaledTime < nextSkyRefresh) return;
            if (skyRender < 0 && !Lights.SkyStale) return;
            nextSkyRefresh = Time.unscaledTime + SkyRefreshGapS; // a render that did not end in this time (the probe was off) starts again
            SkyRefreshes++;
            // The skylight is set colour by colour and needs no render. The reflection is the sky probe's, a face a frame; MINIMAL draws
            // no realtime probe and takes the default reflection, which is rendered here for that tier alone.
            if (tierIndex <= 0 || probe == null) { skyRender = -1; Lights.SkyRendered(); DynamicGI.UpdateEnvironment(); return; }
            Lights.SkyRenderBegins();
            probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.IndividualFaces;
            skyRender = probe.RenderProbe();
        }
    }
}
