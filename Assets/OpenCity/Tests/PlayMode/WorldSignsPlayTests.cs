using System.Collections;
using System.Linq;
using GameSystems.Signage;
using NUnit.Framework;
using OpenCity.Session;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane world-signs: the signs exist in the world (a mesh of glyph quads on every board of the data, a garage's name board
    /// lettered by its host) and are culled by distance: on MINIMAL a fascia goes past 40 m, on HIGH it is still drawn at 120 m.
    /// No session: the signs on their own, the JS frame mapped straight to engine (x mirrored).
    /// </summary>
    public class WorldSignsPlayTests
    {
        GameObject root, garage;
        WorldSigns signs;

        [SetUp]
        public void Make()
        {
            root = new GameObject("Signs test");
            signs = WorldSigns.Create(root.transform);
            signs.Engine = (x, y, z) => new Vector3((float)-x, (float)y, (float)z);
            signs.Eye = () => new Vector3(10000f, 0f, 10000f);
        }

        [TearDown]
        public void Clean()
        {
            if (root != null) Object.Destroy(root);
            if (garage != null) Object.Destroy(garage);
        }

        [UnityTest]
        public IEnumerator SignsExistAndAreCulledByDistanceOnMinimal()
        {
            signs.Build();
            yield return null;
            int boards = WorldSigns.Data().Count;
            Assert.That(boards, Is.GreaterThanOrEqualTo(15));
            Assert.That(signs.Signs.Count, Is.EqualTo(boards), "a lettered mesh per board");
            var market = signs.Find("fascia:shop-market");
            Assert.That(market, Is.Not.Null);
            var mesh = market.Renderer.GetComponent<MeshFilter>().sharedMesh;
            Assert.That(mesh.vertexCount, Is.EqualTo(4 * "WrenCornerMarket".Length), "a quad per letter");
            Assert.That(market.Renderer.shadowCastingMode, Is.EqualTo(UnityEngine.Rendering.ShadowCastingMode.Off));
            Assert.That(market.Renderer.sharedMaterial.mainTexture, Is.Not.Null, "the atlas is on the ink");
            Assert.That(signs.Signs.Select(s => s.Renderer.sharedMaterial).Distinct().Count(), Is.LessThanOrEqualTo(2), "two shared inks");
            // facing: the market's lettering faces -z (onto the plaza); the mesh's +z is its outward normal
            Assert.That(market.Transform.forward.z, Is.EqualTo(-1f).Within(1e-3f));
            Assert.That(signs.Shown, Is.EqualTo(0), "far away nothing is drawn");

            Assert.That(signs.OffGrd, Is.GreaterThanOrEqualTo(signs.Signs.Count), "every sign kept out of the GPU Resident Drawer");
            Vector3 at = market.Transform.position, front = market.Transform.forward;
            int minimal = SignCulling.TierIndex("MINIMAL"), high = SignCulling.TierIndex("HIGH");
            signs.Cull(at + front * 12f + Vector3.up * -3f, minimal);
            Assert.That(market.Drawn, Is.True, "MINIMAL: drawn 12 m away");
            signs.Cull(at + front * 39f, minimal);
            Assert.That(market.Drawn, Is.True, "MINIMAL: drawn at 39 m");
            signs.Cull(at + front * 50f, minimal);
            Assert.That(market.Drawn, Is.False, "MINIMAL: gone past 40 m");
            signs.Cull(at + front * 120f, high);
            Assert.That(market.Drawn, Is.True, "HIGH: still drawn at 120 m");
            signs.Cull(at + front * 400f, high);
            Assert.That(market.Drawn, Is.False, "HIGH: gone at 400 m");
            // the barber and the outfitter are 16-18 m along the same frontage: about 20 m from a reader 12 m out
            signs.Cull(at + front * 12f, minimal);
            Assert.That(signs.Shown, Is.GreaterThanOrEqualTo(3), "the plaza's other fascias near it too");
            signs.SetAll(false);
            Assert.That(signs.Signs.Any(s => s.Drawn), Is.False, "all off for the costs A/B");
            signs.Refresh();
            Assert.That(signs.Shown, Is.EqualTo(0), "culling leaves them off");
            signs.SetAll(true);
        }

        [UnityTest]
        public IEnumerator AGaragesNameIsLetteredOverItsDoor()
        {
            var g = GarageBuilding.Create("Garage test", 2, new Vector3(0f, 0f, 0f), Quaternion.Euler(0f, 90f, 0f));
            garage = g.gameObject;
            var sign = signs.Letter(g.NameBoard, Vector3.back, "Seagrape Lock-ups", darkInk: true, id: "garage:test");
            yield return null;
            Assert.That(sign, Is.Not.Null);
            Assert.That(sign.Transform.parent, Is.EqualTo(g.transform), "it moves with the garage");
            Assert.That(Vector3.Dot(sign.Transform.forward, -g.transform.forward), Is.GreaterThan(0.999f), "on the door side");
            Assert.That(sign.Dark, Is.True);
            var bounds = sign.Renderer.GetComponent<MeshFilter>().sharedMesh.bounds;
            Assert.That(bounds.size.x, Is.LessThan(g.NameBoard.localScale.x), "inside the board");
            Assert.That(bounds.size.y, Is.LessThan(g.NameBoard.localScale.y));
            signs.Cull(g.transform.position - g.transform.forward * 8f, SignCulling.TierIndex("MINIMAL"));
            Assert.That(sign.Drawn, Is.True);
        }
    }
}
