using System.Collections;
using System.Collections.Generic;
using GameSystems.Smashables;
using NUnit.Framework;
using OpenCity.Look;
using OpenCity.TwoWheel.Ride;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane tree-colliders: a street tree's trunk stops a car with ordinary crash damage, a ridden bicycle knocks a street bin over
    /// (<c>RiderSmashed</c>), and a lamp pole lying in the road is bumped by a car that drives across it (it is no ghost).
    /// </summary>
    public class TreeCollisionPlayTests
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

        static Vector3 CentreOf(Transform piece)
        {
            bool any = false;
            Bounds b = default;
            foreach (var c in piece.GetComponentsInChildren<Collider>())
            {
                if (!c.enabled || c.isTrigger) continue;
                if (!any) { b = c.bounds; any = true; } else b.Encapsulate(c.bounds);
            }
            return any ? b.center : piece.position;
        }

        [UnityTest]
        public IEnumerator ATrunkStopsTheCarWithDamage()
        {
            var (_, car) = Scene();
            var tile = new GameObject("Tile");
            made.Add(tile);
            // one tree row in the browser frame (x is mirrored into the engine's): x 0 stays at x 0, z 14 ahead of the car
            var set = TileTrunks.Build(tile.transform, null, new[] { 0f, 14f, 3f, 1f, 3.2f }, new[] { "x", "z", "scale", "wide", "trunkHeight" }, 0f);
            Assert.IsNotNull(set, "no trunks built");
            Assert.AreEqual(1, set.Count);
            Assert.AreEqual(OpenCity.Tiers.PhysicsLayers.StreetSolid, set.gameObject.layer, "the trunks are not on the StreetSolid layer");
            Assert.IsTrue(TileTrunks.Nearest(new Vector3(0f, 0f, 13f), 3f, out Vector3 foot, out float radius), "the registry has no trunk");
            Assert.AreEqual(14f, foot.z, 0.01f);
            yield return new WaitForSeconds(0.5f);

            int impacts = car.Rig.Crashes.Impacts;
            double health = car.Rig.Damage.Health;
            car.Rig.Body.linearVelocity = new Vector3(0f, 0f, 10f);
            yield return new WaitForSeconds(3.5f);
            float nose = car.Model.position.z + car.Data.DimensionsM.z * 0.5f;
            Assert.Less(nose, foot.z + 0.4f, $"the car's nose (z {nose:0.00}) is past the trunk's centre (z {foot.z:0.00})");
            Assert.Less(Flat(car.Rig.Body.linearVelocity), 1.5f, "the car went on after the trunk");
            Assert.Greater(car.Rig.Crashes.Impacts, impacts, "the trunk was no crash");
            Assert.Less(car.Rig.Damage.Health, health, "the car took no damage from the trunk");
        }

        [UnityTest]
        public IEnumerator ABikeKnocksABin()
        {
            var ground = new GameObject("Ground");
            made.Add(ground);
            var box = ground.AddComponent<BoxCollider>();
            box.size = new Vector3(2000f, 2f, 2000f);
            box.center = new Vector3(0f, -1f, 0f);
            var smashGo = new GameObject("Street smash");
            made.Add(smashGo);
            var smash = smashGo.AddComponent<StreetSmash>();
            var bin = smash.AddProp(SmashKind.Bin, new Vector3(0f, 0f, 22f));

            Time.captureFramerate = 60;
            var background = InputSystem.settings.backgroundBehavior;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
#if UNITY_EDITOR
            var editorInput = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
#endif
            var keyboard = InputSystem.AddDevice<Keyboard>();
            PlayerBike bike = null;
            try
            {
                bike = PlayerBike.Spawn(BikeCatalog.Bicycle, new Vector3(0f, 0f, 0f), Quaternion.identity, ride: true);
                foreach (var a in bike.GetComponentsInChildren<AudioSource>(true)) a.mute = true;
                for (int i = 0; i < 30; i++) yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W));
                float fastest = 0f;
                for (int i = 0; i < 60 * 12 && bin.State != StreetSmash.PropState.Broken && !bike.Crashed; i++)
                {
                    fastest = Mathf.Max(fastest, (float)bike.Output.SpeedMps);
                    yield return null;
                }
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                Assert.AreEqual(StreetSmash.PropState.Broken, bin.State, $"the bicycle (up to {fastest:0.0} m/s, crashed {bike.Crashed}) never broke the bin");
                Assert.AreEqual(1, smash.RiderSmashed, "the bin's break was not counted as a rider's");
                Assert.AreEqual(1, smash.Smashed);
            }
            finally
            {
                InputSystem.RemoveDevice(keyboard);
                InputSystem.settings.backgroundBehavior = background;
#if UNITY_EDITOR
                InputSystem.settings.editorInputBehaviorInPlayMode = editorInput;
#endif
                Time.captureFramerate = 0;
                if (bike != null) Object.Destroy(bike.gameObject);
            }
            yield return null;
            Assert.AreNotEqual(SimulationMode.Script, Physics.simulationMode, "the physics clock was not given back");
        }

        [UnityTest]
        public IEnumerator AFallenLampIsNotAGhost()
        {
            var (smash, car) = Scene();
            var lamp = smash.AddProp(SmashKind.Lamp, new Vector3(-3f, 0f, 30f), 0f, height: 5.6f, arm: 1.6f);
            yield return new WaitForSeconds(0.5f);
            smash.Knock(lamp, Vector3.right, 7);
            Assert.AreEqual(StreetSmash.PropState.Broken, lamp.State);
            yield return new WaitForSeconds(3f);
            var piece = smash.PieceOf(lamp);
            Assert.IsNotNull(piece, "no loose lamp piece");
            Vector3 centre = CentreOf(piece);
            // along the way the car drives (+z), across the pole where it lies, 12 m back
            car.Place(new Vector3(centre.x, 0.2f, centre.z - 12f), Quaternion.identity);
            yield return new WaitForSeconds(0.6f);
            int bumps = smash.Bumps;
            double health = car.Rig.Damage.Health;
            Vector3 before = CentreOf(piece);
            car.Rig.Body.linearVelocity = new Vector3(0f, 0f, 8f);
            for (float until = Time.time + 4f; Time.time < until && car.Model.position.z < centre.z + 6f;) yield return null;
            Vector3 after = CentreOf(piece);
            double lost = health - car.Rig.Damage.Health;
            Assert.Greater(smash.Bumps, bumps, "the car drove across the fallen lamp and bumped nothing");
            Assert.Greater(Flat(after - before), 0.02f, "the fallen lamp did not move");
            Assert.Greater(lost, 0.0, "the bump cost the car no health");
            Assert.Less(lost, 0.05, $"the bumps cost the car {lost:0.000} health");
        }
    }
}
