using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OpenCity.Tests
{
    /// <summary>
    /// A crash may add a car while the cars step: the session's Impact handler turns a rammed driver's traffic car into a real one
    /// (DriverReactions.Rammed), and PlayerCar.Spawn ran inside the step's loop over the cars, which threw "Collection was modified"
    /// (the parked-cars play-session leg pulled out into a traffic car on HIGH, 2026-12-19).
    /// </summary>
    public class PlayerCarStepTests
    {
        readonly List<Object> made = new List<Object>();

        [TearDown]
        public void Clear()
        {
            foreach (var o in made) if (o != null) Object.Destroy(o);
            made.Clear();
        }

        [UnityTest]
        public IEnumerator ACarSpawnedFromACrashDoesNotBreakTheStep()
        {
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.transform.localScale = Vector3.one * 20f;
            made.Add(ground);
            var ram = PlayerCar.Spawn("vireo_coupe", new Vector3(0f, 0.2f, 0f), Quaternion.identity);
            var hit = PlayerCar.Spawn("vireo_coupe", new Vector3(0f, 0.2f, 9f), Quaternion.identity);
            made.Add(ram.gameObject);
            made.Add(hit.gameObject);
            ram.AcceptInput = false;
            hit.AcceptInput = false;
            yield return new WaitForSeconds(0.5f);

            PlayerCar spawned = null;
            int impacts = 0;
            ram.Impact += (crash, deltaV) =>
            {
                impacts++;
                if (spawned != null) return;
                spawned = PlayerCar.Spawn("vireo_coupe", new Vector3(30f, 0.2f, 0f), Quaternion.identity);
                made.Add(spawned.gameObject);
            };
            ram.Rig.Body.linearVelocity = new Vector3(0f, 0f, 14f);
            for (float until = Time.time + 3f; spawned == null && Time.time < until;) yield return new WaitForFixedUpdate();
            Assert.Greater(impacts, 0, "the moving car never struck the standing one");
            Assert.IsNotNull(spawned, "the Impact handler spawned no car");
            for (int i = 0; i < 10; i++) yield return null;
            Assert.That(PlayerCar.Active, Does.Contain(spawned), "the car spawned in the crash steps with the rest");
        }
    }
}
