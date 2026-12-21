using System;
using System.Collections;
using System.Linq;
using OpenCity.Tiers;
using UnityEngine;

namespace OpenCity.Session
{
    public static partial class PlaySessionRoute
    {
        sealed partial class Play
        {
            /// <summary>
            /// Lane world-signs, about 25 s: the lettering on the boards. In front of Wren Flat Motors' lot sign (a shot), on the plaza in
            /// front of Wren Corner Market (a shot), on the service row's street with Slant Motor Works and, across it, the police station's
            /// band (shots), before the Seagrape lock-ups' name board (a shot). Last, 45 m back from the market on the plaza (a shot): on
            /// MINIMAL its lettering is off there (the tier drops lettering past 40 m), on the other tiers it is still drawn. Fails when a
            /// sign is missing, not drawn in front of it, or MINIMAL draws lettering past 40 m.
            /// </summary>
            IEnumerator SignsLeg()
            {
                meter.Begin("signs");
                var signs = s.Signs;
                if (signs == null) { Fail("signs: no world signs in the session"); yield break; }
                Say($"signs: {signs.Signs.Count} lettered faces ({string.Join(", ", signs.Signs.Select(g => g.Text).Distinct())}), tier {QualityTiers.Current}");
                if (signs.Signs.Count < 15) { Fail($"signs: only {signs.Signs.Count} lettered faces"); yield break; }
                // the GPU Resident Drawer kept drawing culled lettering (the MINIMAL far shot): every sign is kept out of it
                Say($"signs: {signs.OffGrd} of {signs.Signs.Count} kept out of the GPU Resident Drawer");
                if (signs.OffGrd < signs.Signs.Count) { Fail($"signs: only {signs.OffGrd} of {signs.Signs.Count} kept out of the GPU Resident Drawer"); yield break; }

                // stands at (x, z) facing +z (south) or -z, shoots the board at (bx, by over the ground, bz)
                IEnumerator Look(string shot, string id, double x, double z, double yaw, double bx, double by, double bz, float fov)
                {
                    // the player a step to the side, out of the shot
                    yield return OwnStart("signs", x + 2.5, z, yaw);
                    if (Failed) yield break;
                    var sign = signs.Find(id);
                    if (sign == null) { Fail($"signs: no sign '{id}'"); yield break; }
                    Vector3 ground = s.City.Ground(x, z);
                    Vector3 eye = s.City.Engine(x, ground.y + 1.8, z), at = s.City.Engine(bx, by, bz);
                    signs.Cull(eye, WorldSigns.CurrentTier(), force: true);
                    yield return rig.Seconds(0.3f);
                    float d = Vector3.Distance(eye, sign.Transform.position);
                    Say(FormattableString.Invariant($"signs: '{sign.Text}' ({id}) {d:0.0} m away, {(sign.Drawn ? "drawn" : "not drawn")}, capitals {sign.Cap:0.00} m on {sign.Lines} line(s), {(sign.Dark ? "dark" : "light")} ink; {signs.Shown} of {signs.Signs.Count} drawn"));
                    if (!sign.Drawn) Fail($"signs: '{sign.Text}' is not drawn {d:0} m in front of it");
                    yield return WorldShot(shot, eye, at, fov);
                }

                // Wren Flat Motors' lot sign, from the street in front of the lot
                double dealerX = (CarDealerHost.LotMinX + CarDealerHost.BayX - CarDealerHost.BayHalfX) / 2 + 2;
                double lotY = s.City.Ground(dealerX, CarDealerHost.LotMinZ + 0.4).y;
                yield return Look("70-signs-dealer", "dealer-sign", dealerX, CarDealerHost.LotMinZ - 9, 0, dealerX, lotY + 2.9, CarDealerHost.LotMinZ + 0.4, 50f);
                if (Failed) yield break;
                // Wren Corner Market's fascia from the plaza
                var market = WorldSigns.Data().First(e => e.Id == "fascia:shop-market");
                yield return Look("70a-signs-market", "fascia:shop-market", market.Board.X, market.Board.Z - 13, 0, market.Board.X, market.Board.Y - 0.6, market.Board.Z, 58f);
                if (Failed) yield break;
                // the service row: Slant Motor Works' fascia, then the police station's band across the street
                var slant = WorldSigns.Data().First(e => e.Id == "fascia:respray");
                yield return Look("70b-signs-slant", "fascia:respray", slant.Board.X + 1.5, slant.Board.Z + 11, Math.PI, slant.Board.X, slant.Board.Y - 0.6, slant.Board.Z, 58f);
                if (Failed) yield break;
                var band = WorldSigns.Data().First(e => e.Kind == "station-band" && e.Text == "Wren Police Station");
                yield return Look("70c-signs-station", band.Id, band.Board.X, band.Board.Z - 22, 0, band.Board.X, band.Board.Y - 3.2, band.Board.Z, 64f);
                if (Failed) yield break;
                // the first lock-up's name board over its door (Seagrape Lock-ups, facing north)
                var lockups = GarageHost.Spots.First(g => g.Id == "seagrape-1");
                yield return Look("70d-signs-garage", "garage:" + lockups.Id, lockups.X, lockups.Z - 8, 0, lockups.X, s.City.Ground(lockups.X, lockups.Z).y + 2.2, lockups.Z, 55f);
                if (Failed) yield break;

                // 45 m back from the market on the plaza: MINIMAL has dropped its lettering, the other tiers draw it
                // he stands a step to the side: the shot is taken from where he would stand, not from inside his head
                yield return OwnStart("signs", market.Board.X + 2.5, market.Board.Z - 45, 0);
                if (Failed) yield break;
                Vector3 far = s.City.Engine(market.Board.X, s.City.Ground(market.Board.X, market.Board.Z - 45).y + 1.7, market.Board.Z - 45);
                yield return rig.Seconds(0.5f); // two culling passes from the camera behind him
                var marketSign = signs.Find("fascia:shop-market");
                bool minimal = QualityTiers.Current == "MINIMAL";
                float dist = Vector3.Distance(far, marketSign.Transform.position);
                Say(FormattableString.Invariant($"signs: {dist:0} m from the market on {QualityTiers.Current}: its lettering {(marketSign.Drawn ? "drawn" : "off")}, {signs.Shown} of {signs.Signs.Count} drawn"));
                if (minimal && marketSign.Drawn) Fail("signs: MINIMAL draws the market's lettering 45 m away (40 m is its limit)");
                if (!minimal && !marketSign.Drawn) Fail($"signs: {QualityTiers.Current} does not draw the market's lettering 45 m away");
                yield return WorldShot("70e-signs-far", far, s.City.Engine(market.Board.X, market.Board.Y - 1, market.Board.Z), 50f);
                // after the shot: every lettering renderer in the scene (ours or not) against the camera's distance; MINIMAL must draw none
                // past its range
                var inks = new System.Collections.Generic.HashSet<Material>(signs.Signs.Select(g => g.Renderer.sharedMaterial));
                Vector3 cityCam = s.City.Cam != null ? s.City.Cam.transform.position : Vector3.positiveInfinity;
                Vector3 mainCam = Camera.main != null ? Camera.main.transform.position : Vector3.positiveInfinity;
                var lit = UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None).Where(r => r.enabled && r.isVisible && inks.Contains(r.sharedMaterial)).ToList();
                int unknown = lit.Count(r => !signs.Signs.Any(g => g.Renderer == r));
                float nearest = lit.Count > 0 ? lit.Min(r => Vector3.Distance(mainCam, r.transform.position)) : float.PositiveInfinity;
                Say(FormattableString.Invariant($"signs: after the far shot: {lit.Count} lettering renderer(s) on ({unknown} not in the sign list), nearest {nearest:0} m from the camera; the city camera {Vector3.Distance(cityCam, marketSign.Transform.position):0} m and the main camera {Vector3.Distance(mainCam, marketSign.Transform.position):0} m from the market, {(s.City.Cam == Camera.main ? "the same" : "not the same")} camera; {signs.Shown} of {signs.Signs.Count} drawn"));
                if (minimal && lit.Any(r => Vector3.Distance(mainCam, r.transform.position) > 43.5f)) Fail($"signs: MINIMAL draws lettering past 40 m after the far shot ({lit.Count} on, nearest {nearest:0} m)");
            }
        }
    }
}
