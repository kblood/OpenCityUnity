using System;
using UnityEngine;

namespace OpenCity.TwoWheel
{
    /// <summary>Drives the production bike prefab without physics for rider tests and the pose smoke.</summary>
    public sealed class RiderPoseBike
    {
        readonly BikeSpec spec;
        readonly Transform steer, crank, leftPedal, rightPedal, frontWheel, rearWheel;
        readonly Quaternion steerRest, crankRest, leftPedalRest, rightPedalRest, frontRest, rearRest;
        float distance;

        public Transform Root { get; }

        public RiderPoseBike(BikeSpec spec)
        {
            this.spec = spec;
            var prefab = Resources.Load<GameObject>("TwoWheelModels/" + spec.Id);
            if (prefab == null) throw new InvalidOperationException($"No two-wheel prefab for {spec.Id}");
            Root = UnityEngine.Object.Instantiate(prefab).transform;
            steer = BikeRider.Find(Root, "Steer_F");
            frontWheel = BikeRider.Find(Root, "Wheel_F");
            rearWheel = BikeRider.Find(Root, "Wheel_R");
            steerRest = steer.localRotation;
            frontRest = frontWheel.localRotation;
            rearRest = rearWheel.localRotation;
            if (spec.Pedals)
            {
                crank = BikeRider.Find(Root, "Crank");
                leftPedal = crank.Find("Pedal_L");
                rightPedal = crank.Find("Pedal_R");
                crankRest = crank.localRotation;
                leftPedalRest = leftPedal.localRotation;
                rightPedalRest = rightPedal.localRotation;
            }
        }

        // The same rotations and contact-patch pitch pivot as TwoWheelRig.ModelPose and NodePose.
        public void SetPose(Vector3 ground, float yawDeg, float leanRad, float pitchRad, float steerRad, float crankRad)
        {
            var yaw = Quaternion.AngleAxis(yawDeg, Vector3.up);
            var lean = Quaternion.AngleAxis(leanRad * Mathf.Rad2Deg, Vector3.forward);
            var pitch = Quaternion.AngleAxis(-pitchRad * Mathf.Rad2Deg, Vector3.right);
            var pivot = Vector3.forward * (pitchRad > 0f ? spec.RearAxle.z : spec.FrontAxle.z);
            Root.SetPositionAndRotation(ground + yaw * (pivot - pitch * pivot), yaw * pitch * lean);
            steer.localRotation = steerRest * Quaternion.AngleAxis(-steerRad * Mathf.Rad2Deg, Vector3.up);
            if (crank == null) return;
            var turn = Quaternion.AngleAxis(crankRad * Mathf.Rad2Deg, Vector3.right);
            var level = Quaternion.Inverse(turn);
            crank.localRotation = crankRest * turn;
            leftPedal.localRotation = level * leftPedalRest;
            rightPedal.localRotation = level * rightPedalRest;
        }

        public void Roll(float metres)
        {
            distance += metres;
            frontWheel.localRotation = frontRest * Quaternion.AngleAxis(distance / spec.WheelRadiusF * Mathf.Rad2Deg, Vector3.right);
            rearWheel.localRotation = rearRest * Quaternion.AngleAxis(distance / spec.WheelRadiusR * Mathf.Rad2Deg, Vector3.right);
        }
    }
}
