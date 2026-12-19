using System.Collections;
using NUnit.Framework;
using OpenCity.Hud;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace OpenCity.Tests
{
    /// <summary>Lane polish-3: with a page open (the pause menu, its pages, the map) the HUD hides the world prompts ("F  Enter",
    /// "E  Stop call", "J · Start mission") and shows them again once it shuts.</summary>
    public class HudPagePromptTests
    {
        [UnityTest]
        public IEnumerator WorldPromptsHideWhileAPageIsOpen()
        {
            var rt = new RenderTexture(1920, 1080, 0);
            rt.Create();
            var panel = HudPanel.Create(rt);
            try
            {
                var m = new HudModel
                {
                    Fps = 60, Quality = "high", Position = "300.0 / 0.2 / 270.0", District = "Ledger Heights", MapX = 300, MapZ = 270,
                    VehiclePrompt = "F  Enter", MissionText = "J · Start mission · Corner Courier",
                };
                var prompt = panel.View.Root.Q("vehicle-prompt");
                var mission = panel.View.Root.Q("mission-hud");
                Assert.IsNotNull(prompt);
                Assert.IsNotNull(mission);
                panel.View.Apply(m);
                for (int i = 0; i < 3; i++) yield return null;
                Assert.AreEqual(DisplayStyle.Flex, prompt.resolvedStyle.display, "the prompt shows in play");
                Assert.AreEqual(DisplayStyle.Flex, mission.resolvedStyle.display);
                m.PageOpen = true;
                panel.View.Apply(m);
                for (int i = 0; i < 3; i++) yield return null;
                Assert.AreEqual(DisplayStyle.None, prompt.resolvedStyle.display, "no prompt under a page");
                Assert.AreEqual(DisplayStyle.None, mission.resolvedStyle.display, "no start prompt under a page");
                m.PageOpen = false;
                panel.View.Apply(m);
                for (int i = 0; i < 3; i++) yield return null;
                Assert.AreEqual(DisplayStyle.Flex, prompt.resolvedStyle.display, "back once the page shuts");
            }
            finally { Object.Destroy(panel.gameObject); rt.Release(); Object.Destroy(rt); }
        }
    }
}
