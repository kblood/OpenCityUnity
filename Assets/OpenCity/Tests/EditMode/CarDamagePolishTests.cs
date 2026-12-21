using GameSystems.Vehicles;
using NUnit.Framework;
using OpenCity.Vehicles;
using OpenCity.Wanted;
using UnityEngine;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane car-damage-polish: the slice cars' damage rigs keep their doors shut (only people open them; a blast may blow one ajar),
    /// and a witness's call marker stays a readable icon on screen: never giant beside the camera, faded out when very close.
    /// </summary>
    public class CarDamagePolishTests
    {
        [Test]
        public void DamageNeverOpensOrTearsOffADoor([Values("mote_hatch", "vireo_coupe", "halden_suv", "linden_saloon", "skarv_gt", "tolvan_box")] string id)
        {
            var rig = CarDamageRigs.For(id);
            int doors = 0, others = 0;
            var zones = new[] { 1.0, 1.0, 1.0, 1.0, 1.0, 1.0 };
            foreach (var part in rig)
            {
                var mode = DamageParts.Mode(part, zones, 2.0);
                if (part.Node.StartsWith("Door_"))
                {
                    doors++;
                    Assert.AreEqual(DamagePartMode.None, mode, $"{id} {part.Node}: a wrecked side and a 2 m crush leave the door shut");
                }
                else if (part.Kind == DamagePartKind.Panel && mode != DamagePartMode.None) others++;
            }
            Assert.GreaterOrEqual(doors, 2, $"{id} has its doors in the rig");
            Assert.Greater(others, 0, $"{id}: the bonnet, bumpers and rear opening still give");
        }

        [Test]
        public void CallMarkersStayReadableAndNeverGiant()
        {
            float k = 2f * Mathf.Tan(30f * Mathf.Deg2Rad) / 1080f; // a 60° camera, metres per reference pixel at 1 m
            foreach (float d in new[] { 0.8f, 1.5f, 3f, 6f, 12f, 25f, 40f, 80f })
            {
                float px = CallMarkers.SizeAt(d, k) / (d * k);
                Assert.LessOrEqual(px, CallMarkers.MaxPixels + 0.01f, $"{d} m: at most {CallMarkers.MaxPixels} px high");
                Assert.GreaterOrEqual(px, CallMarkers.MinPixels - 0.01f, $"{d} m: at least {CallMarkers.MinPixels} px high");
            }
            Assert.AreEqual(CallMarkers.MinSize, CallMarkers.SizeAt(9f, k), 1e-4, "mid range keeps its world size");
            Assert.AreEqual(0f, CallMarkers.AlphaAt(1.2f), 1e-4, "beside the camera: gone");
            Assert.AreEqual(1f, CallMarkers.AlphaAt(5f), 1e-4, "a few metres off: whole");
            Assert.Greater(CallMarkers.AlphaAt(2.6f), CallMarkers.AlphaAt(1.9f), "it fades as the camera comes close");
        }
    }
}
