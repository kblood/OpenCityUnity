using System.Linq;
using GameSystems.Weapons;
using NUnit.Framework;
using OpenCity.Weapons;
using UnityEngine;

namespace OpenCity.Tests
{
    /// <summary>Lane aim-weapons: the weapons the game ships (tools/weapons/import-weapons.mjs) load, and their sockets match the models.</summary>
    public class WeaponAssetsTests
    {
        [Test]
        public void TheSlotWeaponsAreInTheCatalog()
        {
            var manifest = WeaponCatalog.Manifest;
            Assert.IsNotNull(manifest, "Resources/" + WeaponCatalog.DataResource);
            string[] classes = WeaponCatalog.Slots.Select(id => manifest.Get(id)?.Class).ToArray();
            CollectionAssert.AreEqual(new[] { "pistol", "shotgun", "assault-rifle" }, classes, "slots 1, 2, 3: pistol, shotgun, rifle");
            foreach (var w in manifest.Weapons)
            {
                Assert.AreEqual("MIT", w.Licence, w.Id);
                Assert.IsTrue(w.Firearm, w.Id);
                Assert.Greater(w.AimTime, 0, w.Id);
            }
        }

        [Test]
        public void ModelsLoadWithTheirSocketsWhereTheManifestSays([ValueSource(typeof(WeaponCatalog), nameof(WeaponCatalog.Slots))] string id)
        {
            var info = WeaponCatalog.Manifest.Get(id);
            var model = WeaponCatalog.Model(id);
            Assert.IsNotNull(model, "Resources/" + WeaponCatalog.ModelFolder + id);
            var renderers = model.GetComponentsInChildren<MeshRenderer>(true);
            Assert.Greater(renderers.Length, 0, "renderers");
            Assert.IsTrue(renderers.All(r => r.sharedMaterials.All(m => m != null && m.shader.name == "Universal Render Pipeline/Lit")), "URP Lit materials (no car paint)");
            foreach (string role in new[] { "grip_primary", "muzzle" })
            {
                Assert.IsTrue(info.TryAnchor(role, out WeaponPoint p), role);
                var node = model.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "attach_" + role);
                Assert.IsNotNull(node, "attach_" + role);
                Vector3 at = model.transform.InverseTransformPoint(node.position);
                Assert.Less((at - WeaponCatalog.ToUnity(p)).magnitude, 0.002f, $"{role}: model {at}, manifest {WeaponCatalog.ToUnity(p)}");
            }
            // the muzzle is the model's -Z, in front of the grip
            info.TryAnchor("muzzle", out var muzzle);
            info.TryAnchor("grip_primary", out var grip);
            Assert.Less(WeaponCatalog.ToUnity(muzzle).z, WeaponCatalog.ToUnity(grip).z - 0.1f);
            var mesh = model.GetComponentsInChildren<MeshFilter>(true).Select(f => f.sharedMesh).First(m => m != null);
            Assert.IsNotNull(mesh);
        }
    }
}
