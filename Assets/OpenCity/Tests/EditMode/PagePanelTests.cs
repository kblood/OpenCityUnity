using System;
using NUnit.Framework;
using OpenCity.Session;
using UnityEngine;
using UnityEngine.UIElements;

namespace OpenCity.Tests
{
    /// <summary>
    /// A screen page owns its panel, so it may not sit under another UIDocument: the slot pages under the pause menu's document
    /// failed UIDocument.set_panelSettings in the IL2CPP player and stopped the session on start (smoke jmxtqc1clca78).
    /// </summary>
    public class PagePanelTests
    {
        GameObject holder;

        [TearDown]
        public void Clean()
        {
            if (holder != null) UnityEngine.Object.DestroyImmediate(holder);
        }

        [Test]
        public void APageUnderAnotherDocumentIsRefused()
        {
            holder = new GameObject("menu with a document");
            holder.AddComponent<UIDocument>();
            Assert.Throws<InvalidOperationException>(() => SlotMenu.Create(holder.transform, null));
        }

        [Test]
        public void APageBesideTheOtherDocumentsGetsItsOwnPanel()
        {
            holder = new GameObject("session");
            var menu = SlotMenu.Create(holder.transform, null);
            var document = menu.GetComponent<UIDocument>();
            Assert.IsNotNull(document);
            Assert.IsNotNull(document.panelSettings);
            Assert.IsFalse(menu.Open);
        }
    }
}
