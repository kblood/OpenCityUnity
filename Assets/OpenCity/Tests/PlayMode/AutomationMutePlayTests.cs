using System.Collections;
using NUnit.Framework;
using OpenCity.Audio;
using UnityEngine;
using UnityEngine.TestTools;

namespace OpenCity.Tests
{
    public class AutomationMutePlayTests
    {
        [UnityTest]
        public IEnumerator AnAutomatedPlayModeRunStaysAtVolumeZero()
        {
            // unity-run's PlayMode editor: AutomationMuteEditor on Play Mode entry, AutomationMute before the first scene.
            if (!AutomationMute.Active) Assert.Ignore($"not an automated run: {AutomationMute.Current}");
            Assert.AreEqual(0f, AudioListener.volume, "Play Mode entry");
            AutomationMute.SetMasterVolume(0.7f);
            yield return null;
            Assert.AreEqual(0f, AudioListener.volume, "a settings write keeps an automated run silent");
            AutomationMute.SetMasterVolume(1f);
        }
    }
}
