using System.Collections;
using System.Collections.Generic;
using GameSystems.Soundscape;
using NUnit.Framework;
using OpenCity.Audio;
using OpenCity.Player;
using OpenCity.Radio;
using OpenCity.Session;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane audio-mix in Play Mode: the mixer's exposed volumes follow the settings while an automated run stays silent (the
    /// listener at 0 and the mixer's master at -80 dB, whatever the buses say); the horn sounds per car class while H is held;
    /// the ambience follows the hour, the district and the rain and thunder follows a strike; G pushes a tipped car upright.
    /// </summary>
    public class AudioMixPlayTests
    {
        readonly List<Object> made = new List<Object>();
        Keyboard keyboard;
        InputSettings.BackgroundBehavior background;
#if UNITY_EDITOR
        InputSettings.EditorInputBehaviorInPlayMode editorInput;
#endif

        [SetUp]
        public void Make()
        {
            // these tests turn every bus up: only where nothing can reach a speaker
            if (!AutomationMute.Active) Assert.Ignore("not an automated run: these tests would be audible");
            background = InputSystem.settings.backgroundBehavior;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
#if UNITY_EDITOR
            editorInput = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
#endif
            AudioMix.Begin(null, false); // the defaults, and nothing written to PlayerPrefs
            ViewSettings.Begin(false);
        }

        [TearDown]
        public void Clear()
        {
            foreach (var o in made) if (o != null) Object.Destroy(o);
            made.Clear();
            if (keyboard != null) { InputSystem.RemoveDevice(keyboard); keyboard = null; }
            if (!AutomationMute.Active) return;
            InputSystem.settings.backgroundBehavior = background;
#if UNITY_EDITOR
            InputSystem.settings.editorInputBehaviorInPlayMode = editorInput;
#endif
            AudioMix.Begin(null, false);
            ViewSettings.Begin(false);
        }

        static void Silent()
        {
            foreach (var s in Object.FindObjectsByType<AudioSource>(FindObjectsSortMode.None)) s.mute = true;
            Assert.AreEqual(0f, AudioListener.volume, "an automated run is silent");
        }

        /// <summary>Frames until <paramref name="done"/> or <paramref name="seconds"/> of real time, silent throughout.</summary>
        static IEnumerator Until(System.Func<bool> done, float seconds)
        {
            for (float until = Time.realtimeSinceStartup + seconds; !done() && Time.realtimeSinceStartup < until;) { Silent(); yield return null; }
        }

        [UnityTest]
        public IEnumerator TheMixerFollowsTheSettingsButNeverUnmutesAnAutomatedRun()
        {
            var host = new GameObject("mix host");
            made.Add(host);
            AudioMix.Begin(host, false);
            Assert.IsFalse(AudioMix.Persist, "an unattended run saves nothing");
            foreach (string bus in MixBus.All) AudioMix.Set(bus, 1f);
            // something playing through every group, as in the game
            foreach (string bus in MixBus.Groups)
            {
                var s = AudioMix.Route(host.AddComponent<AudioSource>(), bus);
                s.clip = AudioClip.Create("tone " + bus, 4800, 1, 48000, false);
                s.loop = true;
                s.Play();
                Assert.AreSame(AudioMix.Group(bus), s.outputAudioMixerGroup, bus);
            }
            for (int i = 0; i < 5; i++) { Silent(); yield return null; }
            Assert.AreEqual(0f, AudioListener.volume, "every bus at full: the listener stays at 0");
            Assert.LessOrEqual(AudioMix.Read(MixBus.Master), (float)MixBus.SilentDb + 0.5f, "the mixer's master is held silent");
            foreach (string bus in MixBus.Groups) Assert.AreEqual(0f, AudioMix.Read(bus), 0.05f, bus + " at full is 0 dB");

            RadioVolume.Music = 0.5f;
            yield return null;
            Assert.AreEqual(-6.02f, AudioMix.Read(MixBus.Music), 0.1f, "music at 50 %");
            Assert.AreEqual(1f, RadioVolume.Radio, "the radio's own gain leaves the level to its bus");
            AudioMix.Set(MixBus.Sfx, 0f);
            Assert.LessOrEqual(AudioMix.Read(MixBus.Sfx), (float)MixBus.SilentDb + 0.5f, "effects at 0 are silent");
            AudioMix.Levels.SetMuted(true);
            yield return null;
            foreach (string bus in MixBus.Groups) Assert.LessOrEqual(AudioMix.Read(bus), (float)MixBus.SilentDb + 0.5f, bus + " muted");
            AudioMix.Levels.SetMuted(false);
            RadioVolume.Master = 1f;
            Assert.IsFalse(AudioMix.Persist, "and nothing was saved");

            // something (a stray script, a snapshot) puts the mixer's master and the listener back to full: the keeper takes them back
            AudioMix.Mixer.SetFloat(AudioMix.Parameter(MixBus.Master), 0f);
            yield return null;
            Assert.AreEqual(0f, AudioMix.Read(MixBus.Master), 0.05f, "the master was turned up from outside");
            yield return Until(() => AudioMix.Read(MixBus.Master) <= MixBus.SilentDb + 0.5f, 2.5f);
            Assert.LessOrEqual(AudioMix.Read(MixBus.Master), (float)MixBus.SilentDb + 0.5f, "the keeper put the mixer's master back to -80 dB");
            Assert.AreEqual(0f, AudioListener.volume);
        }

        [UnityTest]
        public IEnumerator TheHornSoundsWhileHeldWithAHornPerClass()
        {
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.transform.localScale = Vector3.one * 10f;
            made.Add(ground);
            keyboard = InputSystem.AddDevice<Keyboard>();
            var car = PlayerCar.Spawn("mote_hatch", new Vector3(0f, 0.2f, 0f), Quaternion.identity);
            made.Add(car.gameObject);
            car.AcceptInput = true;
            yield return Until(() => false, 0.2f);
            Assert.IsFalse(car.Horn.Sounding);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.H));
            yield return Until(() => car.Horn.Gain > 0.5f, 2f);
            Assert.IsTrue(car.Intent.Horn, "H holds the horn");
            Assert.IsTrue(car.Horn.Sounding);
            Assert.IsTrue(car.Horn.Source.isPlaying);
            Assert.AreEqual("horn_high", car.Horn.Source.clip.name, "the hatch's bright horn");
            Assert.AreEqual(MixBus.Vehicles, car.Horn.Source.outputAudioMixerGroup.name);
            Assert.Greater(car.Horn.Gain, 0.5f);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            float t = 0f;
            while (car.Horn.Sounding && t < 1f) { Silent(); t += Time.deltaTime; yield return null; }
            Assert.IsFalse(car.Horn.Sounding, "it stops when H is let go");
            Assert.IsFalse(car.Horn.Source.isPlaying);
            Assert.AreEqual(1, car.Horn.Blasts);
            car.AcceptInput = false;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.H));
            for (int i = 0; i < 5; i++) { Silent(); yield return null; }
            Assert.IsFalse(car.Horn.Sounding, "a parked car (no driver) does not honk");

            var hosts = new GameObject("horns");
            made.Add(hosts);
            foreach (var (id, clip) in new[] { ("halden_suv", "horn_deep"), ("vireo_coupe", "horn_dual"), ("linden_saloon", "horn_dual"), ("skarv_gt", "horn_dual"), ("tolvan_box", "horn_deep") })
            {
                var horn = new CarHorn(hosts, id);
                horn.Update(true, 0.02f);
                Silent();
                Assert.AreEqual(clip, horn.Source.clip.name, id);
                horn.Silence();
            }
            // BACKLOG 24: ids whose last word is no kit class take CarHorn.Classes (the truck's deep horn, slower than the SUV's)
            Assert.AreEqual("truck", CarHorn.ProfileOf("tolvan_box").Class);
            Assert.Less(CarHorn.ProfileOf("tolvan_box").Pitch, CarHorn.ProfileOf("halden_suv").Pitch);
            Assert.AreEqual("coupe", CarHorn.ProfileOf("skarv_gt").Class);
        }

        [UnityTest]
        public IEnumerator TheAmbienceFollowsTheHourTheDistrictAndTheRain()
        {
            var go = new GameObject("ambience");
            made.Add(go);
            var a = go.AddComponent<CityAmbience>();
            a.DistrictOverride = "suburb";
            a.HourOverride = 12f;
            a.RainOverride = 0f;
            yield return Until(() => a.Gain(CityAmbience.Birds) > 0.05f, 5f);
            Assert.Greater(a.Target.Birds, 0.5, "birds at noon in the suburb");
            Assert.AreEqual(0.0, a.Target.Insects, 1e-9);
            Assert.Greater(a.Gain(CityAmbience.Birds), 0.05f, "the birds loop has come up");
            Assert.IsTrue(a.Loop(CityAmbience.Traffic).isPlaying);
            Assert.AreEqual(MixBus.Ambience, a.Loop(CityAmbience.Traffic).outputAudioMixerGroup.name);
            a.HourOverride = 0f;
            a.DistrictOverride = "downtown";
            yield return null;
            Assert.AreEqual(0.0, a.Target.Birds, 1e-9, "no birds at midnight");
            Assert.Greater(a.Target.Insects, 0.0, "insects at night");
            a.RainOverride = 1f;
            yield return null;
            Assert.AreEqual(1.0, a.Target.Rain, 1e-9, "the rain loop at full in a downpour");
            var cue = a.Strike(343, 1);
            Assert.AreEqual(1.0, cue.DelayS, 1e-6, "thunder 343 m off comes a second later");
            Assert.AreEqual(0, a.Thunders);
            float t = 0f;
            while (a.Thunders == 0 && t < 3f) { Silent(); t += Time.deltaTime; yield return null; }
            Assert.AreEqual(1, a.Thunders, "the thunder played");
            Assert.That(t, Is.InRange(0.8f, 1.6f));
        }

        [UnityTest]
        public IEnumerator GPushesATippedCarUpright()
        {
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.transform.localScale = Vector3.one * 10f;
            made.Add(ground);
            // the hatch on its roof (its weight is low: on its flank it rolls back onto its wheels by itself)
            var car = PlayerCar.Spawn("mote_hatch", new Vector3(0f, 0.2f, 0f), Quaternion.Euler(0f, 30f, 0f));
            made.Add(car.gameObject);
            made.Add(car.Model.gameObject);
            car.AcceptInput = false;
            car.Parked = true;
            float width = car.Data.DimensionsM.x, height = car.Data.DimensionsM.y;
            yield return null;
            var roll = Quaternion.Euler(0f, 30f, 180f);
            car.Place(new Vector3(0f, height * 0.5f + 0.1f, 0f) - roll * Vector3.up * (height * 0.5f), roll);
            CarEntry.Register(car);
            float settle = Time.realtimeSinceStartup + 1f;
            yield return Until(() => Time.realtimeSinceStartup > settle && car.Rig.Body.linearVelocity.magnitude < 0.2f && car.Rig.Body.angularVelocity.magnitude < 0.2f, 6f);
            Assert.Less(car.Model.up.y, CarEntry.UprightY, "the car lies on its roof");

            var player = new GameObject("player");
            made.Add(player);
            var upright = player.AddComponent<CarUpright>();
            upright.readKeys = false;
            Vector3 centre = car.Model.TransformPoint(0f, height * 0.5f, 0f);
            player.transform.position = new Vector3(centre.x + 3.5f, 0f, centre.z);
            yield return null;
            Assert.IsNull(upright.Prompt, "too far to push");
            player.transform.position = new Vector3(centre.x, 0f, centre.z) + Vector3.ProjectOnPlane(car.Model.right, Vector3.up).normalized * (width * 0.5f + 0.6f);
            yield return null;
            Assert.AreEqual(CarUpright.PushPrompt, upright.Prompt, $"in reach: gap {CarUpright.Gap(car, player.transform.position):0.00} m");
            upright.Press();
            yield return null;
            Assert.AreSame(car, upright.Pushing);
            Assert.AreSame(upright, EntryClaims.Engaged, "no door opens mid-roll");
            float t = 0f;
            while (upright.Pushing != null && t < 3f) { Silent(); t += Time.deltaTime; yield return null; }
            Assert.AreEqual(1, upright.Righted);
            Assert.IsNull(EntryClaims.Engaged, "the player is free again");
            Assert.That(t, Is.InRange(CarUpright.Seconds * 0.8f, CarUpright.Seconds + 0.5f));
            settle = Time.realtimeSinceStartup + 1.5f;
            yield return Until(() => Time.realtimeSinceStartup > settle && car.Rig.Body.linearVelocity.magnitude < 0.2f, 5f);
            Assert.Greater(car.Model.up.y, 0.95f, "back on its wheels and staying there");
            Assert.AreEqual(30f, car.Model.eulerAngles.y, 3f, "facing the way it lay");
            Assert.Less(Mathf.Abs(car.Model.position.y), 0.35f, "on the ground");
            Assert.IsNull(upright.Prompt, "nothing left to push");
            CarEntry.Unregister(car);
        }
    }
}
