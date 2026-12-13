using GameSystems.TwoWheel;
using UnityEngine;

namespace OpenCity.TwoWheel.Ride
{
    /// <summary>
    /// What the rider needs from the bike each frame, in the core's conventions (field for field the rider lane's
    /// OpenCity.TwoWheel.BikeRiderInput): lean and steer positive to the left, pitch positive nose-up, radians;
    /// CrankRad is the crank's angle about its local +X added to the imported rest (positive moves the top of the crank
    /// forward, as TwoWheelRig.NodePose turns the Crank node). The bike's visual root (<see cref="PlayerBike.Model"/>, already
    /// leaned and pitched) and its HP_* hard points are posed before the seam's <see cref="IBikeRiderSeam.Pose"/> is called.
    /// </summary>
    public struct BikeRiderFrame
    {
        public float SpeedMps, LeanRad, SteerRad, PitchRad, CrankRad, CadenceRpm, Throttle, Brake;
        public RiderState State;
    }

    /// <summary>
    /// The hand-over between the on-foot player and the bike. Part B replaces <see cref="PlaceholderRiderSeam"/> with
    /// OpenCity.TwoWheel.BikeRider by setting <see cref="BikeRiderSeams.Factory"/>:
    ///   Attach: BikeRider.Setup(bike.Model, BikeSpec.Parse(bike.Data.Json), bike.Body.transform); AutoPose off.
    ///   Mount: BikeRider.Mount(instant); the bike is ridden from the call (input is read while <see cref="Busy"/> is false).
    ///   Dismount: BikeRider.Dismount(); the bike parks when <see cref="Busy"/> turns false.
    ///   Crash: BikeRider.Crash(bikeVelocity); the bike lies down physically; <see cref="Busy"/> holds the player off until the
    ///   rider has got up (BikeRider.Recovered), then the player is on foot.
    ///   Pose: every frame after the bike's model and nodes are posed: copy the frame into BikeRider.Input, call PoseNow().
    /// </summary>
    public interface IBikeRiderSeam
    {
        void Attach(PlayerBike bike);
        void Mount(PlayerBike bike, bool instant);
        void Dismount(PlayerBike bike);
        void Crash(PlayerBike bike, Vector3 bikeVelocity);
        void Pose(PlayerBike bike, in BikeRiderFrame frame);
        /// <summary>A mount, dismount or crash recovery is still playing.</summary>
        bool Busy { get; }
        void Detach(PlayerBike bike);
    }

    public static class BikeRiderSeams
    {
        /// <summary>Makes the seam of each bike that gets a rider. Null: <see cref="PlaceholderRiderSeam"/>.</summary>
        public static System.Func<PlayerBike, IBikeRiderSeam> Factory;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Factory = null;

        public static IBikeRiderSeam Create(PlayerBike bike) => Factory?.Invoke(bike) ?? new PlaceholderRiderSeam();
    }

    /// <summary>
    /// PLACEHOLDER hand-over until part B wires BikeRider: there is no rider model; mounting hides the on-foot player (the
    /// bike's <see cref="PlayerBike.OnFoot"/>) at once, dismounting shows it again at the bike's entry point, and a crash shows it
    /// standing beside the bike after <see cref="RecoverSeconds"/>. Every call logs that it is the placeholder.
    /// </summary>
    public sealed class PlaceholderRiderSeam : IBikeRiderSeam
    {
        public const float RecoverSeconds = 1.5f;
        float busyUntil;
        public bool Busy => Time.time < busyUntil;

        static void Log(string what, PlayerBike bike) =>
            Debug.Log($"[two-wheel] PLACEHOLDER rider seam: {what} on {bike.Data.Id} (no rider model; part B replaces this with BikeRider)");

        public void Attach(PlayerBike bike) => Log("attach", bike);

        public void Mount(PlayerBike bike, bool instant)
        {
            Log(instant ? "instant mount" : "mount", bike);
            if (bike.OnFoot != null) bike.OnFoot.SetActive(false);
        }

        public void Dismount(PlayerBike bike)
        {
            Log("dismount", bike);
            ShowOnFoot(bike);
        }

        public void Crash(PlayerBike bike, Vector3 bikeVelocity)
        {
            Log($"crash at {bikeVelocity.magnitude:0.0} m/s", bike);
            busyUntil = Time.time + RecoverSeconds;
        }

        public void Pose(PlayerBike bike, in BikeRiderFrame frame)
        {
            if (frame.State == RiderState.Crashed && !Busy && bike.OnFoot != null && !bike.OnFoot.activeSelf) ShowOnFoot(bike);
        }

        public void Detach(PlayerBike bike) { }

        static void ShowOnFoot(PlayerBike bike)
        {
            if (bike.OnFoot == null) return;
            Vector3 at = bike.EntryWorld();
            bike.OnFoot.SetActive(true);
            var motor = bike.OnFoot.GetComponent<OpenCity.Player.PlayerMotor>();
            float yaw = bike.Model != null ? bike.Model.eulerAngles.y : 0f;
            if (motor != null) motor.Teleport(at, yaw);
            else bike.OnFoot.transform.position = at;
        }
    }
}
