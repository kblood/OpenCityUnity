using System.Collections;
using System.Collections.Generic;
using GameSystems.Smashables;
using NUnit.Framework;
using OpenCity.Player;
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

        // ---- lane polish-4: lamps solid to the player on foot everywhere, not only beside a car ----

        /// <summary>A walker the player's size on the player's layer (Ignore Raycast, as PlayerSpawn puts him).</summary>
        CharacterController Walker(Vector3 at)
        {
            var go = new GameObject("walker") { layer = 2 };
            made.Add(go);
            go.transform.position = at;
            var cc = go.AddComponent<CharacterController>();
            cc.radius = PlayerMotor.Radius;
            cc.height = PlayerMotor.Height;
            cc.center = new Vector3(0f, PlayerMotor.Height / 2f, 0f);
            cc.skinWidth = 0.02f;
            cc.minMoveDistance = 0f;
            return cc;
        }

        /// <summary>A lamp far from any car is solid to the player on foot (he walks into it and stops or slides round it, never
        /// through), and no camera's cast meets its post; in a car or on a bike he arms nothing.</summary>
        [UnityTest]
        public IEnumerator ALampIsSolidToThePlayerOnFootFarFromAnyCar()
        {
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.transform.localScale = Vector3.one * 20f;
            made.Add(ground);
            var smash = new GameObject("Street smash").AddComponent<StreetSmash>();
            made.Add(smash.gameObject);
            var lamp = smash.AddProp(SmashKind.Lamp, new Vector3(0f, 0f, 4f), 0f, height: 5.6f, arm: 1.6f);
            var walker = Walker(new Vector3(0f, 0.05f, 0f));
            bool onFoot = false;
            smash.Walker = () => onFoot ? walker.transform : null;
            yield return new WaitForSeconds(StreetSmash.ArmEvery * 2f);
            Assert.AreEqual(0, PlayerCar.Active.Count, "a car is left over: the lamp must be far from any car");
            Assert.AreEqual(0, smash.ArmedNow, "a prop was armed for a player who is not on foot");

            onFoot = true;
            yield return new WaitForSeconds(StreetSmash.ArmEvery * 2f);
            Assert.AreEqual(1, smash.ArmedNow, "the lamp 4 m from the player on foot has no collider");

            // walk straight at the post for 3 s at the walk speed: the capsule stops against it (or slides round it), never through it
            float post = (float)SmashKinds.Of(SmashKind.Lamp).Radius, closest = float.MaxValue;
            for (float until = Time.time + 3f; Time.time < until;)
            {
                walker.Move(new Vector3(0f, -2f * Time.deltaTime, 1.95f * Time.deltaTime));
                var p = walker.transform.position;
                closest = Mathf.Min(closest, new Vector2(p.x, p.z - 4f).magnitude);
                yield return null;
            }
            Assert.Greater(closest, PlayerMotor.Radius + post - 0.05f, $"the player walked into the lamp post (axis {closest:0.00} m from his)");
            Assert.AreEqual(StreetSmash.PropState.Intact, lamp.State, "walking into the lamp broke it");

            // no camera snags on it: the on-foot boom's mask and the chase cameras' default layers both leave the post out (the
            // camera is made inactive, so it never runs; only its mask is read)
            var camObject = new GameObject("camera");
            camObject.SetActive(false);
            made.Add(camObject);
            var cam = camObject.AddComponent<PlayerCamera>();
            var from = new Vector3(0f, 1.3f, 8f);
            Assert.IsFalse(Physics.SphereCast(from, PlayerCamera.CastRadius, Vector3.back, out var hit, 7f, cam.obstacles, QueryTriggerInteraction.Ignore),
                $"the on-foot camera's cast met {(hit.collider != null ? hit.collider.name : "?")}");
            Assert.IsFalse(Physics.Raycast(from, Vector3.back, out hit, 7f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore),
                $"a chase camera's ray met {(hit.collider != null ? hit.collider.name : "?")}");

            // in a car (or on a bike) he arms nothing: the post goes again once no one is near
            onFoot = false;
            yield return new WaitForSeconds(StreetSmash.ArmEvery * 2f);
            Assert.AreEqual(0, smash.ArmedNow, "the lamp kept its collider after the player left his feet");
        }

        /// <summary>The props armed for the player on foot alone lose their collider once he is off his feet, also beside a parked car
        /// (which keeps what a moving car armed): the walk to its door never meets a bench or a lamp nobody else made solid.</summary>
        [UnityTest]
        public IEnumerator PropsArmedForTheWalkerGoWhenHeHeadsForACar()
        {
            var (smash, _) = Scene();
            smash.AddProp(SmashKind.Bench, new Vector3(2.6f, 0f, 1f), 0f);
            var walker = Walker(new Vector3(4f, 0.05f, -2f));
            bool onFoot = true;
            smash.Walker = () => onFoot ? walker.transform : null;
            yield return new WaitForSeconds(StreetSmash.ArmEvery * 3f);
            Assert.AreEqual(1, smash.ArmedNow, "the bench beside the player on foot has no collider");
            onFoot = false; // F: the walk to the door
            yield return new WaitForSeconds(StreetSmash.ArmEvery * 3f);
            Assert.AreEqual(0, smash.ArmedNow, "the bench kept the collider armed for the walker beside a parked car");
        }

        /// <summary>A lamp the player on foot keeps solid still snaps under a fast car (its collider goes before the physics step).</summary>
        [UnityTest]
        public IEnumerator ACarStillSnapsALampThePlayerKeepsSolid()
        {
            var (smash, car) = Scene();
            var lamp = smash.AddProp(SmashKind.Lamp, new Vector3(0f, 0f, 8f), 0f, height: 5.6f, arm: 1.6f);
            var walker = Walker(new Vector3(3f, 0.05f, 8f)); // on the pavement beside it, clear of the car's path
            smash.Walker = () => walker.transform;
            yield return new WaitForSeconds(0.5f);
            Assert.GreaterOrEqual(smash.ArmedNow, 1, "the lamp beside the player has no collider");
            car.Rig.Body.linearVelocity = new Vector3(0f, 0f, 13f);
            for (float until = Time.time + 2f; lamp.State != StreetSmash.PropState.Broken && Time.time < until;) yield return null;
            Assert.AreEqual(StreetSmash.PropState.Broken, lamp.State, "the car at 13 m/s never broke the lamp the player kept solid");
            Assert.Greater(Flat(car.Rig.Body.linearVelocity), 5f, "the lamp's walker collider stopped the car like a wall");
        }

        // ---- lane flakes-2: a fallen pole does not stay propped on a car ----

        /// <summary>The height of a pole capsule's highest point.</summary>
        static float TopOf(CapsuleCollider pole)
        {
            var t = pole.transform;
            float half = Mathf.Max(0f, pole.height * 0.5f - pole.radius);
            Vector3 a = t.TransformPoint(pole.center - Vector3.up * half), b = t.TransformPoint(pole.center + Vector3.up * half);
            return Mathf.Max(a.y, b.y) + pole.radius;
        }

        /// <summary>A lamp knocked onto the side of a standing car does not stay propped on it: the car's body only pushes it out
        /// (the pieces ignore the cars' colliders), so it is nudged off (StreetSmash.LeanOff) and lies on the road within seconds.</summary>
        [UnityTest]
        public IEnumerator AFallenPoleDoesNotStayProppedOnACar()
        {
            var (smash, car) = Scene();
            yield return new WaitForSeconds(0.5f);
            Vector3 at = car.Model.position;
            float side = car.Data.DimensionsM.x * 0.5f;
            // 4.2 m out from the car's left side: the 5.75 m pole falls onto the car's roof edge
            var lamp = smash.AddProp(SmashKind.Lamp, new Vector3(at.x - side - 4.2f, 0f, at.z), 0f, height: 5.6f, arm: 1.6f);
            yield return null;
            smash.Knock(lamp, Vector3.right, 7);
            var piece = smash.PieceOf(lamp);
            Assert.IsNotNull(piece, "no loose lamp piece");
            var pole = piece.GetComponentInChildren<CapsuleCollider>();
            Assert.IsNotNull(pole, "the lamp piece has no capsule");
            float start = Time.time, top = TopOf(pole), highest = 0f;
            for (float until = start + 10f; Time.time < until;)
            {
                yield return null;
                top = TopOf(pole);
                if (Time.time - start > 1.5f) highest = Mathf.Max(highest, top);
                if (Time.time - start > 3f && top < 0.5f) break;
            }
            Assert.Less(top, 0.6f, $"the fallen pole still leans on the car {Time.time - start:0.0} s after the knock: its top {top:0.00} m up (highest after 1.5 s {highest:0.00} m), {Vector3.Angle(piece.up, Vector3.up):0} deg off upright, {smash.Nudges} nudge(s)");
        }
    }
}
