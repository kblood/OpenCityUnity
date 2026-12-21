using System.Collections;
using System.Diagnostics;
using NUnit.Framework;
using OpenCity.Player;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.TestTools;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane test-diet: <see cref="CarOverlapProbe"/> asks the physics engine only about the pairs its <see cref="SheetGrid"/> cannot
    /// rule out. Every overlap limit of the car entry rests on that, so here the ruled-out pairs are measured too: none may overlap.
    /// </summary>
    public class CarOverlapProbeTests
    {
        const int Poses = 8;

        [UnityTest]
        public IEnumerator TheGridDropsNoPairThatOverlaps([Values("mote", "vireo", "halden", "linden", "skarv", "tolvan")] string car)
        {
            var player = Object.Instantiate(Resources.Load<GameObject>(PlayerRoute.PrefabResource));
            foreach (var b in player.GetComponentsInChildren<Behaviour>(true)) b.enabled = false;
            var model = Object.Instantiate(CarCatalog.Model(VehicleClips.Get($"veh_{car}_idle").car)).transform;
            model.SetPositionAndRotation(new Vector3(3f, 1f, -2f), Quaternion.Euler(4f, 35f, -3f));
            var pose = new VehiclePose(player.GetComponentInChildren<Animator>(true), player.transform);
            using var probe = new CarOverlapProbe(player.transform, model);
            int asked = 0, dropped = 0, wrong = 0, overlapping = 0;
            string first = "";
            Stopwatch sample = new Stopwatch(), rest = new Stopwatch();
            foreach (string kind in new[] { "enter_d", "exit_p" })
            {
                var clip = VehicleClips.Get($"veh_{car}_{kind}");
                for (int k = 0; k < Poses; k++)
                {
                    float t = clip.duration * k / (Poses - 1);
                    clip.Root(t, out Vector3 js, out float yaw);
                    // 6 cm off the take's own place, so that the body is in the panels and not only beside them
                    Vector3 at = CarFrame.Point(js) + new Vector3(k % 2 == 0 ? 0f : 0.06f, 0f, 0f);
                    player.transform.SetPositionAndRotation(model.TransformPoint(at), model.rotation * CarFrame.YawRotation(yaw));
                    pose.Apply(clip, t, null, 0f, 1f, 1f);
                    var now = new CarOverlapProbe.Result();
                    sample.Start();
                    probe.Sample(now, t);
                    sample.Stop();
                    if (now.MaxM > 0f) overlapping++;
                    rest.Start();
                    int n = probe.WronglyDropped(ref asked, ref dropped, out string what);
                    rest.Stop();
                    if (n > 0 && wrong == 0) first = $"{kind} at {t:0.00} s: {what}";
                    wrong += n;
                }
            }
            TestContext.WriteLine($"[grid] {car}: {asked} pairs asked, {dropped} dropped, {wrong} wrongly; {overlapping} of {2 * Poses} poses overlap; a sample {sample.Elapsed.TotalMilliseconds / (2 * Poses):0.0} ms, the dropped pairs {rest.Elapsed.TotalMilliseconds / (2 * Poses):0.0} ms");
            Object.Destroy(player);
            Object.Destroy(model.gameObject);
            yield return null;
            Assert.AreEqual(0, wrong, first);
            Assert.Greater(overlapping, 0, "no pose overlaps: nothing was tested");
            Assert.Greater(dropped, asked, "the grid drops too little to be worth it");
        }
    }
}
