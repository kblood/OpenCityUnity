using System.Collections;
using NUnit.Framework;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.TestTools;

namespace OpenCity.Tests
{
    /// <summary>Lane U5e: the camera hand-over goes round the car, keeps its distance from it and takes its time.</summary>
    public class CameraBlendTests
    {
        GameObject camera, car;

        [TearDown]
        public void Clean()
        {
            Time.captureDeltaTime = 0f;
            Object.Destroy(camera);
            Object.Destroy(car);
        }

        /// <summary>Stands in for the camera rig: the pose the camera has without a hand-over.</summary>
        sealed class Rig : MonoBehaviour
        {
            public Vector3 at;
            public Transform look;
            void LateUpdate()
            {
                transform.position = at;
                transform.LookAt(look.position + Vector3.up);
            }
        }

        [UnityTest]
        public IEnumerator GoesRoundTheCar([Values(0f, 60f, 135f, 178f, 182f, 270f)] float from)
        {
            Time.captureDeltaTime = 1f / 60f;
            car = new GameObject("car");
            car.transform.position = new Vector3(40f, 0f, -20f);
            camera = new GameObject("camera", typeof(Camera));
            var rig = camera.AddComponent<Rig>();
            rig.look = car.transform;
            var blend = camera.AddComponent<CameraBlend>();
            Vector3 At(float angle, float distance, float height) => car.transform.position + Quaternion.Euler(0f, angle, 0f) * new Vector3(0f, height, -distance);
            rig.at = At(from, 5f, 2f);
            yield return null;
            yield return null;
            Vector3 last = camera.transform.position;
            Quaternion turned = camera.transform.rotation;
            rig.at = At(0f, 6.5f, 2.4f);
            blend.Begin(50f, car.transform);
            float end = Time.time + 4f, near = float.MaxValue, speed = 0f, turn = 0f, off = 0f;
            do
            {
                yield return null; // the pose of the frame before: LateUpdate has not run yet
                Vector3 p = camera.transform.position, v = p - car.transform.position;
                near = Mathf.Min(near, new Vector2(v.x, v.z).magnitude);
                speed = Mathf.Max(speed, (p - last).magnitude * 60f);
                turn = Mathf.Max(turn, Quaternion.Angle(turned, camera.transform.rotation) * 60f);
                off = Mathf.Max(off, Vector3.Angle(Vector3.ProjectOnPlane(camera.transform.forward, Vector3.up), Vector3.ProjectOnPlane(-v, Vector3.up)));
                last = p;
                turned = camera.transform.rotation;
            }
            while (blend.Active && Time.time < end);
            Assert.IsFalse(blend.Active, "the hand-over ends");
            Assert.Less((camera.transform.position - rig.at).magnitude, 0.001f);
            Assert.Greater(near, 4.95f, "distance from the car");
            Assert.Less(speed, 20f, "m/s");
            Assert.Less(turn, 200f, "deg/s");
            Assert.Less(off, 1f, "degrees off the car");
            if (from == 0f) Assert.Less(blend.LastBlendSeconds, 0.9f);
        }
    }
}
