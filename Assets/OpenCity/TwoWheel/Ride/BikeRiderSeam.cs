using UnityEngine;

namespace OpenCity.TwoWheel.Ride
{
    using RiderState = GameSystems.TwoWheel.RiderState; // the core's; OpenCity.TwoWheel has the rider's own of the same name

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
    /// The hand-over between the on-foot player and the bike, made by <see cref="BikeRiderSeams.Factory"/>:
    /// <see cref="BikeRiderAdapter"/> (the production BikeRider) whenever there is a player to put on the bike, else
    /// <see cref="PlaceholderRiderSeam"/>.
    ///   Mount: starts getting on (instant: sits at once); false with a problem when the rider cannot.
    ///   Dismount: starts getting off; the bike holds still and parks when <see cref="Busy"/> turns false.
    ///   Crash: throws the rider; <see cref="Busy"/> until it stands on foot again. The bike falls over by itself.
    ///   Pose: the frame's numbers, every frame after the bike's model and nodes are posed.
    /// </summary>
    public interface IBikeRiderSeam
    {
        void Attach(PlayerBike bike);
        bool Mount(PlayerBike bike, bool instant, out string problem);
        bool Dismount(PlayerBike bike);
        void Crash(PlayerBike bike, Vector3 bikeVelocity);
        void Pose(PlayerBike bike, in BikeRiderFrame frame);
        /// <summary>A mount, dismount or crash recovery is still playing.</summary>
        bool Busy { get; }
        /// <summary>The rider is on the bike (or getting on or off).</summary>
        bool RiderOn { get; }
        void Detach(PlayerBike bike);
    }

    public static class BikeRiderSeams
    {
        /// <summary>Makes the seam of each bike that gets a rider. Null: <see cref="PlaceholderRiderSeam"/>.</summary>
        public static System.Func<PlayerBike, IBikeRiderSeam> Factory;

        public static IBikeRiderSeam Create(PlayerBike bike) => Factory?.Invoke(bike) ?? new PlaceholderRiderSeam();
    }

    /// <summary>
    /// The hand-over without a rider model (a bike spawned ridden with no player: tests, the proving-ground route): mounting hides the on-foot player (the
    /// bike's <see cref="PlayerBike.OnFoot"/>) at once, dismounting shows it again at the bike's entry point, and a crash shows it
    /// standing beside the bike after <see cref="RecoverSeconds"/>.
    /// </summary>
    public sealed class PlaceholderRiderSeam : IBikeRiderSeam
    {
        public const float RecoverSeconds = 1.5f;
        float busyUntil;
        public bool Busy => Time.time < busyUntil;

        public bool RiderOn => true;

        public void Attach(PlayerBike bike) { }

        public bool Mount(PlayerBike bike, bool instant, out string problem)
        {
            problem = null;
            if (bike.OnFoot != null) bike.OnFoot.SetActive(false);
            return true;
        }

        public bool Dismount(PlayerBike bike)
        {
            ShowOnFoot(bike);
            return true;
        }

        public void Crash(PlayerBike bike, Vector3 bikeVelocity) => busyUntil = Time.time + RecoverSeconds;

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
