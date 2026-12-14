using OpenCity.Player;
using UnityEngine;

namespace OpenCity.TwoWheel.Ride
{
    using RiderState = GameSystems.TwoWheel.RiderState;

    /// <summary>
    /// The production rider on a bike: <see cref="BikeRider"/> (pose, mount, dismount, crash and recovery) behind
    /// <see cref="IBikeRiderSeam"/>. The BikeRider lives on the player's root and is bound to a bike when it mounts; it poses in
    /// its own LateUpdate (order 100), after the bike's Update has posed the model and passed this frame's numbers.
    /// </summary>
    public sealed class BikeRiderAdapter : IBikeRiderSeam
    {
        public BikeRider Rider { get; private set; }
        BikeSpec spec;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
        static void Install() => BikeRiderSeams.Factory = bike => bike.OnFoot != null && bike.OnFoot.GetComponent<PlayerMotor>() != null ? new BikeRiderAdapter() : null;

        public void Attach(PlayerBike bike) => spec = BikeSpec.Parse(bike.Data.Json);

        public bool Mount(PlayerBike bike, bool instant, out string problem)
        {
            problem = null;
            if (bike.OnFoot == null) { problem = "no player to mount"; return false; }
            if (!bike.OnFoot.TryGetComponent(out BikeRider rider)) rider = bike.OnFoot.AddComponent<BikeRider>();
            Rider = rider;
            if (!rider.Setup(bike.Model, spec, bike.transform)) { problem = rider.Problem; return false; }
            rider.Input = new BikeRiderInput { State = TwoWheel.RiderState.FootDown, LeanRad = bike.StandLeanRad };
            if (!rider.Mount(instant)) { problem = rider.Problem; return false; }
            return true;
        }

        public bool Dismount(PlayerBike bike) => Rider != null && Rider.Dismount();

        public void Crash(PlayerBike bike, Vector3 bikeVelocity)
        {
            if (Rider != null && !Rider.Crash(bikeVelocity)) Debug.LogError($"[two-wheel] {bike.Data.Id}: {Rider.Problem}");
        }

        public void Pose(PlayerBike bike, in BikeRiderFrame f)
        {
            if (Rider == null) return;
            Rider.Input = new BikeRiderInput
            {
                SpeedMps = f.SpeedMps, LeanRad = f.LeanRad, SteerRad = f.SteerRad, PitchRad = f.PitchRad, CrankRad = f.CrankRad,
                CadenceRpm = f.CadenceRpm, Throttle = f.Throttle, Brake = f.Brake, State = Convert(f.State),
            };
        }

        static TwoWheel.RiderState Convert(RiderState s)
        {
            switch (s)
            {
                case RiderState.FootDown: return TwoWheel.RiderState.FootDown;
                case RiderState.Wheelie: return TwoWheel.RiderState.Wheelie;
                case RiderState.Stoppie: return TwoWheel.RiderState.Stoppie;
                case RiderState.Crashed: return TwoWheel.RiderState.Crashed;
                default: return TwoWheel.RiderState.Riding;
            }
        }

        public bool Busy => Rider != null && Rider.Current != BikeRider.Phase.OnFoot && Rider.Current != BikeRider.Phase.Riding;
        public bool RiderOn => Rider != null && Rider.OnBike;

        public void Detach(PlayerBike bike) { }
    }
}
