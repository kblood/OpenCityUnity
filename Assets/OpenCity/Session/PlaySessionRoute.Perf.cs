using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using OpenCity.Look;
using OpenCity.MissionCars;
using OpenCity.Smoke;
using OpenCity.Vehicles;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;

namespace OpenCity.Session
{
    public static partial class PlaySessionRoute
    {
        sealed partial class Play
        {
            /// <summary>One measured stretch: the meter's frame times under its key, and what else the frames did.</summary>
            sealed class PerfWindow
            {
                public string Name, Key;
                public CpuLoad Load;
                public Dictionary<string, double> Loop;
                public double TicksPerFrame, DrawCalls, SetPass, Triangles, ShadowCasters;
                public int Collections, HudFps;
            }

            readonly List<PerfWindow> perf = new List<PerfWindow>();

            /// <summary>
            /// Lane perf-dealer (the perf group), about 3 min: the places the owner build showed at 8-13 fps against a normal street, back
            /// to back in one run and twice over: street, the car lot, street, the garage, street; the lot again without its cars, without
            /// sun shadows and with the shop's dialog up; then the old Mote and the new Skarv GT and Tolvan, each sat in and driven down the
            /// same lane. Every window has frame, main-thread, render-thread and GPU times, the slowest parts of the frame, physics ticks,
            /// draw calls and the PC's load with other programs' work, so a slow window says whose time it was. Last, the HUD's own FPS
            /// right after a screenshot. Numbers only: nothing here fails a run for being slow.
            /// </summary>
            IEnumerator PerfLeg()
            {
                meter.Begin("perf");
                yield return OwnStart("perf");
                if (Failed) yield break;
                float seconds = rig.Float("perf-seconds", 5f);
                var g = GarageHost.SpotOf(GarageLegId).Value;
                double fx = Math.Sin(g.Yaw), fz = Math.Cos(g.Yaw);
                IEnumerator Street(string round) { yield return OwnStart("perf", PlaySession.Starts[0]); yield return PerfRun("street-" + round, seconds); }
                IEnumerator Lot() => OwnStart("perf", CarDealerHost.DoorX + 0.4, CarDealerHost.DoorZ, Math.PI / 4); // looking over the stands
                for (int round = 0; round < 2 && !Failed; round++)
                {
                    yield return Street(round + "a");
                    yield return Lot();
                    for (float until = Time.time + 12f; Time.time < until && s.Dealer.Stands.Any(st => !st.Sold && !st.Broken && !st.Frozen);) yield return rig.Seconds(0.25f);
                    yield return PerfRun("dealer-" + round, seconds);
                    if (round == 0) yield return Shot("80-perf-dealer");
                    yield return Street(round + "b");
                    yield return OwnStart("perf", g.X - fx * 6, g.Z - fz * 6, g.Yaw);
                    yield return PerfRun("garage-" + round, seconds);
                    if (round == 0) yield return Shot("80a-perf-garage");
                }
                yield return Street("2");
                if (Failed) yield break;

                // the lot's suspects, one at a time, the full lot on both sides
                yield return Lot();
                yield return rig.Seconds(1f);
                yield return PerfRun("dealer-full-a", seconds);
                var cars = s.Dealer.Stands.Where(st => st.Car != null && st.Car.Model != null).Select(st => st.Car.Model.gameObject).ToList();
                foreach (var c in cars) c.SetActive(false);
                yield return PerfRun("dealer-no-cars", seconds);
                foreach (var c in cars) if (c != null) c.SetActive(true);
                var lights = UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None).Where(l => l.type == LightType.Directional && l.shadows != LightShadows.None).Select(l => (l, l.shadows)).ToList();
                foreach (var (l, _) in lights) l.shadows = LightShadows.None;
                yield return PerfRun("dealer-no-sun-shadows", seconds);
                foreach (var (l, was) in lights) l.shadows = was;
                yield return PerfRun("dealer-full-b", seconds);
                yield return OwnStart("perf", CarDealerHost.DoorX + 0.4, CarDealerHost.DoorZ, -Math.PI / 2);
                s.Motor.cameraYaw = CitySetup.UnityYaw(-Math.PI / 2).eulerAngles.y;
                yield return rig.Seconds(0.4f);
                yield return rig.Tap(Key.E);
                yield return rig.Seconds(0.5f);
                if (s.Dealer.Screen.Open)
                {
                    // a credit while the dialog is up: the HUD beside it must show the same amount at once
                    s.Wallet.Credit(30);
                    yield return null;
                    yield return null;
                    string hud = s.Missions.Model.Cash, purse = GameSystems.PlayerState.Wallet.Format(s.Wallet.Cash);
                    if (hud != purse) Fail($"perf: the HUD shows {hud} beside the dialog, the wallet has {purse}");
                    yield return Shot("80b-perf-dialog-cash");
                    yield return PerfRun("dealer-dialog", seconds);
                    yield return rig.Tap(Key.Escape);
                    yield return rig.Seconds(0.5f);
                }
                else Say("perf: WARNING the dealer's dialog did not open");
                yield return Street("3");

                foreach (string id in new[] { "mote_hatch", "skarv_gt", "tolvan_box" })
                {
                    yield return PerfDrive(id, seconds);
                    if (Failed) yield break;
                }
                yield return Street("4");
                rig.Release();

                // the HUD's FPS (what the owner build's pictures showed) settled, and at its lowest in the second after two shots
                int settled = s.Missions.Model.Fps, low = int.MaxValue;
                yield return Shot("80c-perf-fps-a");
                for (float until = Time.realtimeSinceStartup + 0.6f; Time.realtimeSinceStartup < until;) { yield return null; low = Math.Min(low, s.Missions.Model.Fps); }
                yield return Shot("80d-perf-fps-b");
                for (float until = Time.realtimeSinceStartup + 0.6f; Time.realtimeSinceStartup < until;) { yield return null; low = Math.Min(low, s.Missions.Model.Fps); }
                Say($"perf: the HUD's FPS {settled} settled, {low} at its lowest in the second after two screenshots");

                double P(List<double> v, bool p95 = false) { if (v.Count == 0) return 0; var f = FrameStats.Summarize(v); return p95 ? f.P95 : f.P50; }
                var rows = perf.Select(w =>
                {
                    var t = meter.Phases[w.Key];
                    return string.Format(inv, "\"{0}\":{{\"n\":{1},\"frameMs\":[{2:0.00},{3:0.00}],\"mainMs\":[{4:0.00},{5:0.00}],\"renderMs\":[{6:0.00},{7:0.00}],\"gpuMs\":[{8:0.00},{9:0.00}],\"ticksPerFrame\":{10:0.0},\"drawCalls\":{11:0},\"setPass\":{12:0},\"triangles\":{13:0},\"shadowCasters\":{14:0},\"collections\":{15},\"hudFps\":{16},\"cpu\":{17},\"loop\":{18}}}",
                        w.Name, t.Frame.Count, P(t.Frame), P(t.Frame, true), P(t.Main), P(t.Main, true), P(t.Render), P(t.Render, true), P(t.Gpu), P(t.Gpu, true),
                        w.TicksPerFrame, w.DrawCalls, w.SetPass, w.Triangles, w.ShadowCasters, w.Collections, w.HudFps, w.Load.Json(SystemInfo.processorCount),
                        LoopTimer.Json(w.Loop.OrderByDescending(kv => kv.Value).Take(8).ToDictionary(kv => kv.Key, kv => kv.Value)));
                });
                var job = CpuClock.Job();
                Debug.Log(string.Format(inv, "[session] perf {{\"tier\":\"{0}\",\"cores\":{1},\"jobCapPercent\":{2},\"priority\":{3},\"windows\":{{{4}}}}}",
                    OpenCity.Tiers.QualityTiers.Current, SystemInfo.processorCount, (job.flags & 4) != 0 ? job.rate / 100.0 : 100, CpuClock.PriorityClass(), string.Join(",", rows)));
            }

            /// <summary><paramref name="seconds"/> of frames measured as <paramref name="name"/> (while <paramref name="during"/> says so, when given).</summary>
            IEnumerator PerfRun(string name, float seconds, Func<bool> during = null)
            {
                if (Failed) yield break;
                meter.Begin("perf");
                if (during == null) yield return rig.Seconds(1.5f); // the place's cars, crowd and HUD settled
                var w = new PerfWindow { Name = name, Key = "cost:perf-" + name };
                string[] counters = { "Draw Calls Count", "SetPass Calls Count", "Triangles Count", "Shadow Casters Count" };
                var recorders = counters.Select(c => ProfilerRecorder.StartNew(ProfilerCategory.Render, c)).ToArray();
                var sums = new double[counters.Length];
                yield return null;
                meter.Begin(w.Key);
                var load = CpuLoad.Take(Time.frameCount);
                var loop = LoopTimer.Mark();
                long steps = VehicleClock.Steps;
                int gen = GC.CollectionCount(0), n = 0;
                for (float until = Time.realtimeSinceStartup + seconds; Time.realtimeSinceStartup < until && (during == null || during());)
                {
                    yield return null;
                    n++;
                    for (int i = 0; i < sums.Length; i++) if (recorders[i].Valid) sums[i] += recorders[i].LastValue;
                }
                w.Load = default(CpuLoad).Add(load, CpuLoad.Take(Time.frameCount));
                w.Loop = LoopTimer.Between(loop, LoopTimer.Mark());
                w.TicksPerFrame = (VehicleClock.Steps - steps) / (double)Math.Max(1, n);
                w.Collections = GC.CollectionCount(0) - gen;
                w.HudFps = s.Missions.Model.Fps;
                for (int i = 0; i < sums.Length; i++) { sums[i] /= Math.Max(1, n); recorders[i].Dispose(); }
                (w.DrawCalls, w.SetPass, w.Triangles, w.ShadowCasters) = (sums[0], sums[1], sums[2], sums[3]);
                meter.Begin("perf");
                perf.Add(w);
            }

            /// <summary>A car of <paramref name="id"/> on the kerb row: sat in standing, then driven down the lane beside it.</summary>
            IEnumerator PerfDrive(string id, float seconds)
            {
                yield return OwnStart("perf", PlaySession.Starts[0]);
                if (Failed) yield break;
                PlayerCar car = null;
                var dims = CarCatalog.Load(id).DimensionsM;
                var half = new Vector3(dims.x / 2f + 0.2f, 0.8f, dims.z / 2f + 0.3f);
                foreach (double z in WreckSpotsZ)
                {
                    Vector3 at = s.City.Ground(WreckKerbX, z);
                    Quaternion yaw = CitySetup.UnityYaw(0);
                    if (Physics.CheckBox(at + Vector3.up * (half.y + 0.3f), half, yaw, Physics.DefaultRaycastLayers & ~(1 << 2), QueryTriggerInteraction.Ignore)) continue;
                    car = PlayerCar.Spawn(id, at + Vector3.up * 0.1f, yaw);
                    CarVehicleLeg.Park(car);
                    CarEntry.Register(car);
                    s.Cars.Add(car);
                    break;
                }
                if (car == null) { Say($"perf: WARNING no free kerb spot for the {id}"); yield break; }
                yield return rig.Seconds(1f);
                s.Crime?.Level.Clear();
                Vector3 f = car.Model.forward, r = car.Model.right;
                s.Motor.Teleport(car.Model.position - f * (dims.z * 0.5f + 1.2f) + r * (dims.x * 0.5f + 1.0f) + Vector3.up * 0.05f, Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg);
                yield return rig.Seconds(0.4f);
                yield return GetIn(car, "81-perf-" + VehicleClips.Short(id));
                if (Failed) yield break;
                yield return PerfRun("sit-" + id, seconds);
                Vector2 pos = s.City.Js(car.Model.position);
                double pull = ArcS(South, pos.x, pos.y), end = Math.Min(s.Roads.ById.Get(South).Length - 4, pull + 90);
                yield return LookBack(South, pull);
                var pilot = PilotFor(s, car).Point(pos.x, pos.y).Point(pos.x + 0.3, pos.y + 4).Point(pos.x + 2.2, pos.y + 12);
                if (end <= pull + 22 || !pilot.Lanes(South, pull + 18, South, end)) { Say($"perf: WARNING no lane ahead of the {id}"); }
                else
                {
                    // measured beside the drive: the pilot steers frame by frame, the window only counts
                    bool driving = true;
                    int have = perf.Count;
                    s.StartCoroutine(PlaySession.Flat(PerfRun("drive-" + id, 30f, () => driving)));
                    yield return DriveAlong(pilot, at => null);
                    driving = false;
                    while (perf.Count == have && !Failed) yield return null;
                    if (Failed) yield break;
                    yield return Shot("81-perf-" + VehicleClips.Short(id) + "-driven");
                }
                yield return GetOut();
                if (Failed) yield break;
                CarEntry.Unregister(car);
                s.Cars.Remove(car);
                UnityEngine.Object.Destroy(car.gameObject);
                yield return rig.Seconds(0.3f);
            }
        }
    }
}
