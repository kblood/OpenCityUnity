using System;
using System.Collections;
using System.Linq;
using GameSystems.Signage;
using OpenCity.Tiers;
using UnityEngine;

namespace OpenCity.Session
{
    public static partial class PlaySessionRoute
    {
        sealed partial class Play
        {
            /// <summary>
            /// Lane world-signs, about 20 s: the lettering on the boards that had none. In front of Wren Flat Motors' lot sign (a shot),
            /// across the street from Wren Police Station's band and entrance board (a shot), before the Seagrape lock-ups' name board
            /// (a shot). Last, 46 m along the street from the station's band (a shot): on MINIMAL its lettering is off there (the tier
            /// drops lettering past 40 m), on the other tiers it is still drawn. Fails when a sign is missing, not drawn in front of it,
            /// drawn past its tier's range, or when a storefront fascia is lettered again (the city's own sign faces letter those).
            /// </summary>
            IEnumerator SignsLeg()
            {
                meter.Begin("signs");
                var signs = s.Signs;
                if (signs == null) { Fail("signs: no world signs in the session"); yield break; }
                Say($"signs: {signs.Signs.Count} lettered faces ({string.Join(", ", signs.Signs.Select(g => g.Text).Distinct())}), tier {QualityTiers.Current}");
                if (signs.Signs.Count < 10) { Fail($"signs: only {signs.Signs.Count} lettered faces"); yield break; }
                // the fascias carry the city's own lettering (LookKit, the browser's sign atlas): a second layer doubles it
                if (signs.Signs.Any(g => g.Kind == "fascia")) { Fail("signs: a storefront fascia is lettered again (the city's sign faces letter them)"); yield break; }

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
                // Wren Police Station's band (and its entrance board under it) from the far sidewalk
                var band = WorldSigns.Data().First(e => e.Kind == "station-band" && e.Text == "Wren Police Station");
                yield return Look("70a-signs-station", band.Id, band.Board.X, band.Board.Z - 22, 0, band.Board.X, band.Board.Y - 3.2, band.Board.Z, 64f);
                if (Failed) yield break;
                var entrance = signs.Signs.FirstOrDefault(g => g.Kind == "station-entrance" && Vector3.Distance(g.Transform.position, signs.Find(band.Id).Transform.position) < 15f);
                if (entrance == null || !entrance.Drawn) Fail("signs: the station's entrance board is not lettered under its band");
                // the first lock-up's name board over its door (Seagrape Lock-ups, facing north)
                var lockups = GarageHost.Spots.First(g => g.Id == "seagrape-1");
                yield return Look("70b-signs-garage", "garage:" + lockups.Id, lockups.X, lockups.Z - 8, 0, lockups.X, s.City.Ground(lockups.X, lockups.Z).y + 2.2, lockups.Z, 55f);
                if (Failed) yield break;

                // 46 m from the band, along the street it faces: past MINIMAL's 40 m (and its 8 % hysteresis), well inside the other tiers'
                const double farM = 46, acrossM = 22;
                double alongM = Math.Sqrt(farM * farM - acrossM * acrossM);
                double fx = band.Board.X + alongM, fz = band.Board.Z - acrossM;
                yield return OwnStart("signs", fx + 2.5, fz, 0);
                if (Failed) yield break;
                Vector3 far = s.City.Engine(fx, s.City.Ground(fx, fz).y + 1.7, fz);
                var bandSign = signs.Find(band.Id);
                signs.Cull(far, WorldSigns.CurrentTier(), force: true);
                yield return rig.Seconds(0.5f); // two culling passes from the camera behind him
                bool minimal = QualityTiers.Current == "MINIMAL";
                float dist = Vector3.Distance(far, bandSign.Transform.position);
                Say(FormattableString.Invariant($"signs: {dist:0} m from the station's band on {QualityTiers.Current}: its lettering {(bandSign.Drawn ? "drawn" : "off")}, {signs.Shown} of {signs.Signs.Count} drawn"));
                if (minimal && bandSign.Drawn) Fail($"signs: MINIMAL draws the station's lettering {dist:0} m away (40 m is its limit)");
                if (!minimal && !bandSign.Drawn) Fail($"signs: {QualityTiers.Current} does not draw the station's lettering {dist:0} m away");
                yield return WorldShot("70c-signs-far", far, s.City.Engine(band.Board.X, band.Board.Y - 1, band.Board.Z), 50f);
                // after the shot: no sign of ours drawn past its tier's range (with the hysteresis) from the camera
                Vector3 cam = Camera.main != null ? Camera.main.transform.position : far;
                int tier = WorldSigns.CurrentTier();
                var past = signs.Signs.Where(g => g.Drawn && Vector3.Distance(cam, g.Transform.position) > SignCulling.Range(tier, g.Cap) * (1 + SignCulling.Hysteresis) + 1.0).ToList();
                Say($"signs: after the far shot {signs.Shown} of {signs.Signs.Count} drawn, {past.Count} past their range");
                if (past.Count > 0) Fail($"signs: drawn past their range on {QualityTiers.Current}: {string.Join(", ", past.Select(g => g.Id))}");
            }
        }
    }
}
