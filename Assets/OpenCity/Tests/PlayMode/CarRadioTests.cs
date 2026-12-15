using System;
using System.Collections;
using System.Collections.Generic;
using GameSystems.Radio;
using NUnit.Framework;
using OpenCity.Radio;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OpenCity.Tests
{
    /// <summary>
    /// The car radio (OpenCity's browser radio): five commercial-safe stations, each clip loads; in a car a station plays the clip the
    /// live schedule has on air at its second; , . and the d-pad turn the dial through off and every station with the name on the HUD;
    /// out of the car it fades out and stops. Every source is muted.
    /// </summary>
    public class CarRadioTests
    {
        GameObject host;
        CarRadio radio;
        string car;
        Keyboard keyboard;
        Gamepad pad;
        InputSettings.BackgroundBehavior background;
#if UNITY_EDITOR
        InputSettings.EditorInputBehaviorInPlayMode editorInput;
#endif

        [SetUp]
        public void Make()
        {
            background = InputSystem.settings.backgroundBehavior;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
#if UNITY_EDITOR
            editorInput = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
#endif
            keyboard = InputSystem.AddDevice<Keyboard>();
            pad = InputSystem.AddDevice<Gamepad>();
            car = null;
            host = new GameObject("radio test");
            radio = CarRadio.Create(host.transform, () => car, "HIGH");
            radio.Mute = true;
        }

        [TearDown]
        public void Clear()
        {
            Object.Destroy(host);
            InputSystem.RemoveDevice(keyboard);
            InputSystem.RemoveDevice(pad);
            InputSystem.settings.backgroundBehavior = background;
#if UNITY_EDITOR
            InputSystem.settings.editorInputBehaviorInPlayMode = editorInput;
#endif
        }

        [Test]
        public void TheStationsAreTheBrowsersCommercialSafeOnesAndEveryClipLoads()
        {
            var problems = new List<string>();
            var stations = RadioStations.Load(problems);
            Assert.IsEmpty(problems);
            CollectionAssert.AreEquivalent(new[] { "chrome-hours", "low-tide", "rustline", "sol-y-asfalto", "quiet-hours" }, stations.ConvertAll(s => s.Id));
            foreach (var station in stations)
            {
                Assert.IsFalse(station.Placeholder, station.Id);
                Assert.That(station.Tracks.Count, Is.GreaterThanOrEqualTo(2), station.Id);
                foreach (var clip in station.Tracks)
                {
                    var audio = Resources.Load<AudioClip>(RadioStations.ResourcePath(clip));
                    Assert.IsNotNull(audio, RadioStations.ResourcePath(clip));
                    Assert.AreEqual(clip.Duration, audio.length, 0.5, clip.Title);
                    Resources.UnloadAsset(audio);
                }
            }
        }

        [UnityTest]
        public IEnumerator InACarItPlaysLiveTurnsTheDialAndStopsOutside()
        {
            yield return null;
            Assert.IsFalse(radio.InCar);
            Assert.IsNull(radio.LiveSource);

            car = "mote_hatch#1";
            yield return Until(() => radio.OnAir != null, 8f, "nothing on air in the car");
            var station = radio.Station;
            Assert.IsNotNull(station);
            Assert.IsTrue(radio.ToastShown, "the station's name on the HUD");
            StringAssert.Contains(station.Name, radio.ToastText);
            yield return Seconds(0.5f);
            double drift = radio.LiveSource.time - radio.ScheduledOffset;
            TestContext.WriteLine($"{station.Id}: '{radio.OnAir.Title}' at {radio.LiveSource.time:0.00} s, schedule {radio.ScheduledOffset:0.00} s");
            Assert.AreEqual(0, drift, 1.0, "the clip plays at the live schedule's second");
            var expected = station.Schedule.Locate(station.Schedule.Time(radio.Clock()));
            Assert.AreSame(expected.Clip, radio.OnAir, "the clip the schedule has on air");

            // . and d-pad right step forward, , and d-pad left back; the ring runs through off
            int index = radio.Tuner.Index, slots = radio.Stations.Count + 1;
            yield return Tap(() => InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Period)), () => InputSystem.QueueStateEvent(keyboard, new KeyboardState()));
            Assert.AreEqual((index + 2) % slots - 1, radio.Tuner.Index, ". is the next station");
            yield return Tap(() => InputSystem.QueueStateEvent(pad, new GamepadState(GamepadButton.DpadLeft)), () => InputSystem.QueueStateEvent(pad, new GamepadState()));
            Assert.AreEqual(index, radio.Tuner.Index, "d-pad left is the previous one");
            for (int i = 0; radio.Tuner.Index != -1 && i < slots; i++)
                yield return Tap(() => InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Comma)), () => InputSystem.QueueStateEvent(keyboard, new KeyboardState()));
            Assert.AreEqual(-1, radio.Tuner.Index, "off is on the dial");
            StringAssert.Contains("off", radio.ToastText.ToLowerInvariant());
            yield return Seconds(0.6f);
            Assert.IsNull(radio.OnAir, "off plays nothing");
            yield return Tap(() => InputSystem.QueueStateEvent(pad, new GamepadState(GamepadButton.DpadRight)), () => InputSystem.QueueStateEvent(pad, new GamepadState()));
            Assert.AreEqual(0, radio.Tuner.Index);
            yield return Until(() => radio.OnAir != null, 8f, "nothing on air after turning back on");

            // out of the car: a fade, then silence; back in, the car's station again
            int kept = radio.Tuner.Index;
            car = null;
            yield return Seconds(0.2f);
            Assert.IsFalse(radio.InCar);
            yield return Until(() => radio.LiveSource == null || !radio.LiveSource.isPlaying, 2f, "the radio played on outside the car");
            yield return Tap(() => InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Period)), () => InputSystem.QueueStateEvent(keyboard, new KeyboardState()));
            Assert.AreEqual(kept, radio.Tuner.Index, "the dial does nothing on foot");
            car = "mote_hatch#1";
            yield return null;
            Assert.AreEqual(kept, radio.Tuner.Index, "the car keeps its station");
        }

        [Test]
        public void AutomatedRunsAreMuted() => Assert.IsTrue(CarRadio.Automated() || !Application.isBatchMode);

        static IEnumerator Seconds(float s)
        {
            for (float until = Time.unscaledTime + s; Time.unscaledTime < until;) yield return null;
        }

        static IEnumerator Until(Func<bool> done, float seconds, string what)
        {
            for (float until = Time.unscaledTime + seconds; !done() && Time.unscaledTime < until;) yield return null;
            Assert.IsTrue(done(), what);
        }

        static IEnumerator Tap(Action down, Action up)
        {
            down();
            yield return null;
            yield return null;
            up();
            yield return null;
        }
    }
}
