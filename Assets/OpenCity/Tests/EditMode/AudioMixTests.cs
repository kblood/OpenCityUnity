using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using GameSystems.Soundscape;
using NUnit.Framework;
using OpenCity.Audio;
using OpenCity.Player;
using UnityEngine;
using UnityEngine.Audio;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane audio-mix (BACKLOG 31/33/34, 73 part): the mixer asset has a group per bus with its exposed volume, every source the
    /// game makes is routed to a bus, the mix cannot un-mute an automated run, the recordings load, and the view settings shape
    /// the look input.
    /// </summary>
    public class AudioMixTests
    {
        [Test]
        public void TheMixerHasAGroupPerBus()
        {
            var mixer = Resources.Load<AudioMixer>(AudioMix.MixerResource);
            Assert.IsNotNull(mixer, "Resources/" + AudioMix.MixerResource + ".mixer");
            foreach (string bus in MixBus.All)
            {
                var group = AudioMix.Group(bus);
                Assert.IsNotNull(group, bus);
                Assert.AreEqual(bus, group.name);
                Assert.AreSame(mixer, group.audioMixer);
            }
            var master = AudioMix.Group(MixBus.Master);
            foreach (string bus in MixBus.Groups)
                Assert.That(mixer.FindMatchingGroups("Master/" + bus).Select(g => g.name), Does.Contain(bus), bus + " sits under Master");
            Assert.IsNotNull(master);
        }

        [Test]
        public void EverySourceTheGameMakesIsRoutedToABus()
        {
            var add = new Regex(@"AddComponent\s*<\s*AudioSource\s*>");
            var route = new Regex(@"AudioMix\s*\.\s*Route\s*\(");
            var offenders = Directory.GetFiles(Path.Combine(Application.dataPath, "OpenCity"), "*.cs", SearchOption.AllDirectories)
                .Where(p => !p.Replace('\\', '/').Contains("/Tests/"))
                .Select(p => (path: p, text: File.ReadAllText(p)))
                .Where(f => add.Matches(f.text).Count > route.Matches(f.text).Count)
                .Select(f => Path.GetFileName(f.path)).ToList();
            CollectionAssert.IsEmpty(offenders, "an AudioSource that plays straight to the listener bypasses the settings' buses: route it with AudioMix.Route");
        }

        [Test]
        public void TheMixCannotUnmuteAnAutomatedRun()
        {
            Assert.IsTrue(AutomationMute.Active, "an EditMode test run is automated");
            AudioMix.Begin(null, false);
            try
            {
                foreach (string bus in MixBus.All) AudioMix.Set(bus, 1f);
                AudioMix.Levels.SetMuted(false);
                AudioMix.Apply();
                Assert.AreEqual(0f, AudioListener.volume, "every bus at full keeps the listener at 0");
                Assert.AreEqual(1f, AudioMix.Levels.Effective(MixBus.Master), 1e-6, "the setting itself is kept");
                // the mixer's own master held at -80 dB is checked in Play Mode (AudioMixPlayTests): out of Play Mode a mixer
                // asset does not run, and its exposed values read back the snapshot's
            }
            finally { AudioMix.Begin(null, false); }
        }

        [Test]
        public void AnAutomatedRunNeverWritesThePlayersSettings()
        {
            Assert.IsTrue(AutomationMute.Active, "an EditMode test run is automated");
            string key = AudioMix.PrefsPrefix + "." + MixBus.Sfx;
            bool had = PlayerPrefs.HasKey(key);
            float before = had ? PlayerPrefs.GetFloat(key) : float.NaN;
            float fovBefore = PlayerPrefs.GetFloat(ViewSettings.FovKey, float.NaN);
            try
            {
                // even a session that asks to persist (a person's) writes nothing while automated
                AudioMix.Begin(null, true);
                AudioMix.Set(MixBus.Sfx, AudioMix.Levels.Level(MixBus.Sfx) > 0.5 ? 0.15f : 0.85f);
                ViewSettings.Begin(true);
                ViewSettings.Fov = ViewSettings.Fov > 60f ? 51f : 77f;
                Assert.AreEqual(had, PlayerPrefs.HasKey(key), "no level key written");
                if (had) Assert.AreEqual(before, PlayerPrefs.GetFloat(key), "the saved level is untouched");
                float fovAfter = PlayerPrefs.GetFloat(ViewSettings.FovKey, float.NaN);
                Assert.IsTrue(float.IsNaN(fovBefore) ? float.IsNaN(fovAfter) : fovAfter == fovBefore, "the saved field of view is untouched");
            }
            finally { AudioMix.Begin(null, false); ViewSettings.Begin(false); }
        }

        [Test]
        public void TheDefaultsAreTheMixersNotTheOld70Percent()
        {
            var levels = new MixLevels();
            Assert.AreEqual(1.0, levels.Level(MixBus.Master));
            Assert.AreEqual(0.7, levels.Level(MixBus.Music));
            Assert.Less(levels.Level(MixBus.Ambience), levels.Level(MixBus.Sfx));
        }

        [Test]
        public void TheRecordingsLoad()
        {
            foreach (string layer in OpenCity.Session.CityAmbience.Layers)
            {
                var clip = Resources.Load<AudioClip>(OpenCity.Session.CityAmbience.Folder + layer);
                Assert.IsNotNull(clip, layer);
                Assert.Greater(clip.length, 15f, layer + " is a long loop");
            }
            for (int i = 1; i <= OpenCity.Session.CityAmbience.ThunderVariants; i++)
                Assert.IsNotNull(Resources.Load<AudioClip>(OpenCity.Session.CityAmbience.ThunderFolder + i), "thunder " + i);
            foreach (var horn in Horns.Known)
            {
                var clip = Resources.Load<AudioClip>(OpenCity.Vehicles.CarHorn.ClipFolder + horn.Voice);
                Assert.IsNotNull(clip, horn.Class + " horn " + horn.Voice);
                Assert.That(clip.length, Is.InRange(0.12f, 2f), horn.Voice);
            }
        }

        [Test]
        public void ViewSettingsShapeTheLook()
        {
            try
            {
                ViewSettings.Begin(false);
                Assert.AreEqual(new Vector2(3f, -2f), ViewSettings.Shape(new Vector2(3f, -2f)), "the defaults change nothing");
                Assert.AreEqual(59f, ViewSettings.Fov);
                ViewSettings.InvertY = true;
                ViewSettings.Sensitivity = 2f;
                Assert.AreEqual(new Vector2(6f, 4f), ViewSettings.Shape(new Vector2(3f, -2f)));
                ViewSettings.Fov = 200f;
                Assert.AreEqual(ViewSettings.MaxFov, ViewSettings.Fov);
                Assert.AreEqual(ViewSettings.MaxFov - 59f, ViewSettings.FovOffset);
                Assert.AreEqual(ViewSettings.Fov, PlayerCamera.Fov, "the on-foot camera follows the setting");
                ViewSettings.Sensitivity = 0f;
                Assert.AreEqual(ViewSettings.MinSensitivity, ViewSettings.Sensitivity);
                Assert.IsFalse(ViewSettings.Persist, "an unattended run saves nothing");
            }
            finally { ViewSettings.Begin(false); }
        }
    }
}
