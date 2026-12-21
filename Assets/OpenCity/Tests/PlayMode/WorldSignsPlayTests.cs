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
    /// lettered by its host) and are culled by distance: on MINIMAL a station's band goes past 40 m, on HIGH it is still drawn at 120 m.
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
            Assert.That(boards, Is.GreaterThanOrEqualTo(6));
            Assert.That(signs.Signs.Count, Is.EqualTo(boards), "a lettered mesh per board");
            var band = signs.Signs.First(s => s.Kind == "station-band" && s.Text == "Wren Police Station");
            var mesh = band.Renderer.GetComponent<MeshFilter>().sharedMesh;
            Assert.That(mesh.vertexCount, Is.EqualTo(4 * "WRENPOLICESTATION".Length), "a quad per letter");
            Assert.That(band.Renderer.shadowCastingMode, Is.EqualTo(UnityEngine.Rendering.ShadowCastingMode.Off));
            Assert.That(band.Renderer.sharedMaterial.mainTexture, Is.Not.Null, "the atlas is on the ink");
            Assert.That(signs.Signs.Select(s => s.Renderer.sharedMaterial).Distinct().Count(), Is.LessThanOrEqualTo(2), "two shared inks");
            // facing: the station's band faces -z (onto the street); the mesh's +z is its outward normal
            Assert.That(band.Transform.forward.z, Is.EqualTo(-1f).Within(1e-3f));
            Assert.That(signs.Shown, Is.EqualTo(0), "far away nothing is drawn");

            Vector3 at = band.Transform.position, front = band.Transform.forward;
            int minimal = SignCulling.TierIndex("MINIMAL"), high = SignCulling.TierIndex("HIGH");
            float minRange = (float)SignCulling.Range(minimal, band.Cap), highRange = (float)SignCulling.Range(high, band.Cap);
            Assert.That(minRange, Is.LessThanOrEqualTo(40f), "never past 40 m on MINIMAL");
            Assert.That(highRange, Is.GreaterThanOrEqualTo(120f), "a station's band reads far on HIGH");
            signs.Cull(at + front * 12f + Vector3.up * -3f, minimal);
            Assert.That(band.Drawn, Is.True, "MINIMAL: drawn 12 m away");
            signs.Cull(at + front * (minRange - 1f), minimal);
            Assert.That(band.Drawn, Is.True, $"MINIMAL: drawn at {minRange - 1f:0} m");
            signs.Cull(at + front * 46f, minimal);
            Assert.That(band.Drawn, Is.False, "MINIMAL: gone past 40 m (and its 8 % hysteresis)");
            signs.Cull(at + front * 120f, high);
            Assert.That(band.Drawn, Is.True, "HIGH: still drawn at 120 m");
            signs.Cull(at + front * (highRange * 1.2f), high);
            Assert.That(band.Drawn, Is.False, $"HIGH: gone past {highRange:0} m");
            // the entrance board under the band is lettered too, about 5 m below it
            signs.Cull(at + front * 12f, minimal);
            Assert.That(signs.Shown, Is.GreaterThanOrEqualTo(2), "the band and the entrance board");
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
