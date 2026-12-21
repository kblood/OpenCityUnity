using System.Collections;
using NUnit.Framework;
using OpenCity.City;
using OpenCity.CityData;
using OpenCity.Player;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane smoke-flakes: a bus shelter's roof plate (<see cref="SurfaceKind.Canopy"/>, on the Ignore Raycast layer) stops the on-foot
    /// camera under it with the camera pitched down (it sat over the roof looking at its top), while a ground probe cast down from
    /// above still finds the pavement under it; a plate on that layer that is not a canopy (the player's own colliders) changes nothing.
    /// </summary>
    public class ShelterCameraTests
    {
        GameObject ground, cameraObject, player, roof;
        PlayerMotor motor;
        PlayerCamera follow;

        [UnitySetUp]
        public IEnumerator Scene()
        {
            Time.captureFramerate = 60;
            ground = new GameObject("Ground");
            var box = ground.AddComponent<BoxCollider>();
            box.size = new Vector3(200f, 2f, 200f);
            box.center = new Vector3(0f, -1f, 0f);
            cameraObject = new GameObject("Main Camera") { tag = "MainCamera" };
            cameraObject.AddComponent<Camera>();
            player = Object.Instantiate(Resources.Load<GameObject>(PlayerRoute.PrefabResource), new Vector3(0f, 0.02f, 0f), Quaternion.identity);
            foreach (var t in player.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 2;
            motor = player.GetComponent<PlayerMotor>();
            motor.readDevices = false;
            follow = cameraObject.AddComponent<PlayerCamera>();
            follow.target = motor;
            motor.cameraYaw = 0f;
            motor.cameraPitch = 0.6f;
            yield return Frames(30);
        }

        [UnityTearDown]
        public IEnumerator Clean()
        {
            Time.captureFramerate = 0;
            foreach (var o in new[] { player, cameraObject, ground, roof }) if (o != null) Object.Destroy(o);
            yield return null;
        }

        static IEnumerator Frames(int n)
        {
            for (int i = 0; i < n; i++) yield return null;
        }

        /// <summary>A shelter's roof plate (1.91 x 0.08 x 4.44 m, underside 2.42 m) over the player's back, its long side along the boom.</summary>
        GameObject Roof(bool canopy)
        {
            var go = new GameObject(canopy ? "Canopy" : "Plate") { layer = 2 };
            go.transform.position = new Vector3(0.4f, 2.46f, -1.6f);
            var c = go.AddComponent<BoxCollider>();
            c.size = new Vector3(1.91f, 0.08f, 4.44f);
            if (canopy) go.AddComponent<SurfaceTag>().kind = SurfaceKind.Canopy;
            return go;
        }

        [UnityTest]
        public IEnumerator TheCameraStopsUnderAShelterRoofAndTheGroundUnderItIsThePavement()
        {
            float open = follow.Distance;
            float openY = cameraObject.transform.position.y;
            Assert.Greater(openY, 2.6f, "pitched down, the camera rides above roof height in the open: " + openY);

            roof = Roof(canopy: false);
            yield return Frames(30);
            Assert.AreEqual(open, follow.Distance, 0.05f, "a plate on the Ignore Raycast layer that is not a canopy changes nothing");
            Object.Destroy(roof);

            roof = Roof(canopy: true);
            yield return Frames(30);
            float y = cameraObject.transform.position.y;
            Debug.Log(FormattableString(open, openY, follow.Distance, y));
            Assert.Less(y, 2.42f - 0.05f, "the camera is under the roof");
            Assert.Less(follow.Distance, open - 1f, "the boom came in");
            Assert.GreaterOrEqual(follow.Distance, 1.2f - 0.01f, "not into the player's back");

            // a probe cast down from above roof height (spawns, officers, parked cars) still meets the pavement
            Assert.IsTrue(Physics.Raycast(new Vector3(0.4f, 30f, -1.6f), Vector3.down, out RaycastHit hit, 80f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore));
            Assert.AreEqual(0f, hit.point.y, 0.01f, "the ground under the shelter, not its roof");
        }

        static string FormattableString(float open, float openY, float d, float y) =>
            System.FormattableString.Invariant($"shelter camera: open boom {open:0.00} m at y {openY:0.00}; under the canopy {d:0.00} m at y {y:0.00}");
    }
}
