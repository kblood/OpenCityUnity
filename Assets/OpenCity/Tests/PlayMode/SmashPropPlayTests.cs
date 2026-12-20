using System.Collections;
using System.Collections.Generic;
using GameSystems.Smashables;
using NUnit.Framework;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane smash-props (BACKLOG 85): a car that runs into a street lamp snaps it (the lamp falls, its light goes out, the car keeps
    /// going a little slower and dented), and a bollard stops the car the way a wall does.
    /// </summary>
    public class SmashPropPlayTests
    {
        readonly List<Object> made = new List<Object>();

        [TearDown]
        public void Clear()
        {
            foreach (var o in made) if (o != null) Object.Destroy(o);
            made.Clear();
        }

        (StreetSmash smash, PlayerCar car) Scene()
        {
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.transform.localScale = Vector3.one * 20f;
            made.Add(ground);
            var smash = new GameObject("Street smash").AddComponent<StreetSmash>();
            made.Add(smash.gameObject);
            var car = PlayerCar.Spawn("vireo_coupe", new Vector3(0f, 0.2f, 0f), Quaternion.identity);
            made.Add(car.gameObject);
            if (car.Model != null) made.Add(car.Model.gameObject);
            car.AcceptInput = false;
            foreach (var a in car.GetComponentsInChildren<AudioSource>(true)) a.mute = true;
            return (smash, car);
        }

        static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;

        [UnityTest]
        public IEnumerator ACarSnapsAStreetLamp()
        {
            var (smash, car) = Scene();
            var lightGo = new GameObject("lamp light");
            made.Add(lightGo);
            lightGo.transform.position = new Vector3(0f, 5.6f, 9.5f);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Spot;
            var lamp = smash.AddProp(SmashKind.Lamp, new Vector3(0f, 0f, 8f), 0f, light: light, height: 5.6f, arm: 1.6f);
            yield return new WaitForSeconds(0.5f);

            int prop = 0;
            car.Impact += (crash, deltaV) => { if (crash < 0) prop++; };
            double health = car.Rig.Damage.Health;
            car.Rig.Body.linearVelocity = new Vector3(0f, 0f, 13f);
            float before = 0f;
            for (float until = Time.time + 2f; lamp.State != StreetSmash.PropState.Broken && Time.time < until;)
            {
                before = Flat(car.Rig.Body.linearVelocity);
                yield return null;
            }
            Assert.AreEqual(StreetSmash.PropState.Broken, lamp.State, "the car at 13 m/s never broke the lamp");
            Assert.AreEqual(1, smash.Smashed);
            Assert.IsFalse(lightGo.activeSelf, "the lamp's light is still on");
            Assert.Greater(prop, 0, "the lamp's crash reached the car as a prop impact (negative id)");
            float after = Flat(car.Rig.Body.linearVelocity);
            Assert.Less(after, before - 0.3f, $"breaking the lamp cost the car no speed ({before:0.0} -> {after:0.0} m/s)");
            Assert.Greater(after, 5f, "the lamp stopped the car like a wall");
            Assert.Less(car.Rig.Damage.Health, health, "the car took no damage from the lamp");
            var piece = smash.PieceOf(lamp);
            Assert.IsNotNull(piece, "no loose lamp piece");

            yield return new WaitForSeconds(1.2f);
            float tilt = Vector3.Angle(piece.up, Vector3.up);
            Assert.Greater(tilt, 25f, $"the lamp piece still stands ({tilt:0} deg)");
            Assert.Greater(car.Model.position.z, 8f, "the car did not drive on past the lamp");
            // the fallen pole lies on or beside the car, never through its body
            var pole = piece.GetComponentInChildren<CapsuleCollider>();
            foreach (var cc in car.GetComponentsInChildren<Collider>())
            {
                if (cc.isTrigger || !cc.enabled || pole == null) continue;
                bool inside = Physics.ComputePenetration(pole, pole.transform.position, pole.transform.rotation, cc, cc.transform.position, cc.transform.rotation, out _, out float depth);
                Assert.IsFalse(inside && depth > 0.08f, $"the lamp pole is {depth:0.00} m inside the car ({cc.name})");
            }
        }

        [UnityTest]
        public IEnumerator ABollardStopsTheCar()
        {
            var (smash, car) = Scene();
            var bollard = smash.AddProp(SmashKind.Bollard, new Vector3(0f, 0f, 7.5f));
            yield return new WaitForSeconds(0.5f);
            int impacts = car.Rig.Crashes.Impacts;
            car.Rig.Body.linearVelocity = new Vector3(0f, 0f, 11f);
            yield return new WaitForSeconds(2.5f);
            float front = car.Model.position.z + car.Data.DimensionsM.z * 0.5f;
            Assert.AreEqual(StreetSmash.PropState.Intact, bollard.State, "a bollard broke");
            Assert.AreEqual(0, smash.Smashed);
            Assert.Less(Flat(car.Rig.Body.linearVelocity), 1.5f, "the car went on after the bollard");
            Assert.Less(front, 7.5f + 0.4f, $"the car's nose is past the bollard (z {front:0.00})");
            Assert.Greater(car.Rig.Crashes.Impacts, impacts, "the bollard was no crash");
        }

        [UnityTest]
        public IEnumerator AKnockedBinSpillsAndStandsAgainOnReset()
        {
            var (smash, car) = Scene();
            var bin = smash.AddProp(SmashKind.Bin, new Vector3(30f, 0f, 400f));
            yield return null;
            smash.Knock(bin, Vector3.forward, 9);
            Assert.AreEqual(StreetSmash.PropState.Broken, bin.State);
            Assert.AreEqual(1, smash.SpillBursts, "the bin spilled nothing");
            smash.Reset(bin);
            Assert.AreEqual(StreetSmash.PropState.Intact, bin.State);
            Assert.IsNull(smash.PieceOf(bin), "the bin's piece stayed out after the reset");
        }
    }
}
