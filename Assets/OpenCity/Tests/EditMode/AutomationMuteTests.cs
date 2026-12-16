using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using OpenCity.Audio;
using UnityEngine;

namespace OpenCity.Tests
{
    public class AutomationMuteTests
    {
        static Func<string, string> Env(params (string key, string value)[] pairs)
        {
            var map = pairs.ToDictionary(p => p.key, p => p.value);
            return k => map.TryGetValue(k, out var v) ? v : null;
        }

        static readonly string[] Editor = { "Unity.exe", "-projectPath", "C:/p" };
        static readonly string[] Player = { "OpenCity.exe", "-screen-width", "2560" };

        [Test]
        public void PersonsEditorAndPlayerStayAudible()
        {
            Assert.IsFalse(AutomationMute.Decide(Editor, Env(), false).Muted);
            Assert.IsFalse(AutomationMute.Decide(Player, Env(), false).Muted);
            Assert.IsFalse(AutomationMute.Decide(null, null, false).Muted);
            Assert.AreEqual("interactive", AutomationMute.Decide(Player, Env(), false).Reason);
        }

        [Test]
        public void BatchModeMutes()
        {
            var d = AutomationMute.Decide(new[] { "Unity.exe", "-batchmode", "-nographics", "-runTests" }, Env(), true);
            Assert.IsTrue(d.Muted);
            Assert.AreEqual("batch mode", d.Reason);
        }

        [Test]
        public void TestRunnerSmokeFlagAndPrivateDesktopMute()
        {
            Assert.IsTrue(AutomationMute.Decide(new[] { "Unity.exe", "-runTests", "-testPlatform", "PlayMode" }, Env(), false).Muted);
            Assert.IsTrue(AutomationMute.Decide(new[] { "OpenCity.exe", "--", "--smoke", "--offscreen" }, Env(), false).Muted);
            var desk = AutomationMute.Decide(Player, Env(("OPENCITY_DESKTOP", "OpenCitySmoke-1234")), false);
            Assert.IsTrue(desk.Muted);
            StringAssert.Contains("OpenCitySmoke-1234", desk.Reason);
            Assert.IsFalse(AutomationMute.Decide(Player, Env(("OPENCITY_DESKTOP", "")), false).Muted);
        }

        [Test]
        public void InteractiveSmokeOnTheUsersDesktopIsAudible()
        {
            // `-- --smoke --interactive`: a person drives the player in a window and must hear it.
            var drive = new[] { "OpenCity.exe", "--", "--smoke", "--interactive" };
            var d = AutomationMute.Decide(drive, Env(), false);
            Assert.IsFalse(d.Muted);
            Assert.AreEqual("--interactive", d.Reason);
            Assert.IsFalse(AutomationMute.Decide(drive, Env(("OPENCITY_DESKTOP", "")), false).Muted);
            // ... but not on a private desktop, in batch mode, or when muted explicitly.
            Assert.IsTrue(AutomationMute.Decide(drive, Env(("OPENCITY_DESKTOP", "OpenCitySmoke-7")), false).Muted);
            Assert.IsTrue(AutomationMute.Decide(drive, Env(), true).Muted);
            Assert.IsTrue(AutomationMute.Decide(drive, Env(("OPENCITY_MUTE", "1")), false).Muted);
            Assert.IsTrue(AutomationMute.Decide(drive.Append("-opencity-mute").ToArray(), Env(), false).Muted);
        }

        [Test]
        public void ExplicitFlagAndVariableMute()
        {
            Assert.IsTrue(AutomationMute.Decide(new[] { "OpenCity.exe", "-OpenCity-Mute" }, Env(), false).Muted);
            Assert.IsTrue(AutomationMute.Decide(new[] { "OpenCity.exe", "--", "-opencity-mute" }, Env(), false).Muted);
            foreach (var on in new[] { "1", "true", "YES", " 1 " })
                Assert.IsTrue(AutomationMute.Decide(Player, Env(("OPENCITY_MUTE", on)), false).Muted, on);
            Assert.IsFalse(AutomationMute.Decide(Player, Env(("OPENCITY_MUTE", "maybe")), false).Muted);
        }

        [Test]
        public void OptOutWinsOverEverySignal()
        {
            var all = new[] { "Unity.exe", "-batchmode", "-runTests", "-opencity-mute", "--", "--smoke" };
            var desktop = ("OPENCITY_DESKTOP", "OpenCityUnityRun-9");
            Assert.IsFalse(AutomationMute.Decide(all.Append("-opencity-unmute").ToArray(), Env(desktop), true).Muted);
            foreach (var off in new[] { "0", "false", "No" })
            {
                var d = AutomationMute.Decide(all, Env(("OPENCITY_MUTE", off), desktop), true);
                Assert.IsFalse(d.Muted, off);
                StringAssert.StartsWith("OPENCITY_MUTE=", d.Reason);
            }
        }

        [Test]
        public void ThisTestRunIsMuted()
        {
            // EditMode tests run through unity-run: batch mode with OPENCITY_MUTE=1. A person's Test Runner window is not.
            if (!Application.isBatchMode) Assert.Ignore("interactive editor: nothing to check");
            if (!AutomationMute.Active && AutomationMute.Current.Reason != "interactive") Assert.Ignore($"opted out: {AutomationMute.Current}");
            Assert.IsTrue(AutomationMute.Active, AutomationMute.Current.ToString());
            Assert.AreEqual(0f, AudioListener.volume);
            AutomationMute.SetMasterVolume(0.8f);
            Assert.AreEqual(0f, AudioListener.volume, "a settings write must not un-mute an automated run");
            Assert.AreEqual(0.8f, AutomationMute.MasterVolume, 1e-6f);
            AutomationMute.SetMasterVolume(1f);
        }

        // Only volume writes: AudioListener.pause (the pause menu) cannot un-mute an automated run.
        static readonly Regex DirectWrite = new Regex(@"AudioListener\s*\.\s*volume\s*(=(?!=)|\+=|-=|\*=|/=)", RegexOptions.Compiled);
        // The editor's master mute is one per-user registry value shared by every Unity editor: never written.
        static readonly Regex MasterMuteWrite = new Regex(@"audioMasterMute\s*(=(?!=)|\|=|&=|\^=)", RegexOptions.Compiled);

        [Test]
        public void NoGameCodeWritesTheListenerVolumeDirectly()
        {
            string root = Path.Combine(Application.dataPath, "OpenCity");
            var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "AutomationMute.cs", "AutomationMuteEditor.cs", "AutomationMuteTests.cs",
            };
            var offenders = new List<string>();
            foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                if (allowed.Contains(Path.GetFileName(file))) continue;
                var lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                    if (DirectWrite.IsMatch(lines[i])) offenders.Add($"{Path.GetFileName(file)}:{i + 1}");
            }
            CollectionAssert.IsEmpty(offenders, "set the master volume through OpenCity.Audio.AutomationMute.SetMasterVolume");
        }

        [Test]
        public void TheListenerPauseIsNotAVolumeWrite()
        {
            Assert.IsFalse(DirectWrite.IsMatch("AudioListener.pause = on;"));
            Assert.IsFalse(DirectWrite.IsMatch("if (AudioListener.volume == 0f) return;"));
            Assert.IsTrue(DirectWrite.IsMatch("AudioListener.volume = 0.5f;"));
            Assert.IsTrue(DirectWrite.IsMatch("AudioListener . volume *= 2;"));
        }

        [Test]
        public void NothingWritesTheEditorsSharedMasterMute()
        {
            string root = Path.Combine(Application.dataPath, "OpenCity");
            var offenders = new List<string>();
            foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                var lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                    if (MasterMuteWrite.IsMatch(lines[i])) offenders.Add($"{Path.GetFileName(file)}:{i + 1}");
            }
            CollectionAssert.IsEmpty(offenders, "EditorUtility.audioMasterMute is shared by every editor of this user; set AudioListener.volume = 0 instead");
            Assert.IsTrue(MasterMuteWrite.IsMatch("EditorUtility.audioMaster" + "Mute = true;"), "the scan finds a write");
        }
    }
}
