using UnityEngine;

namespace OpenCity.TwoWheel
{
    /// <summary>
    /// Lane street-reactions: the thrown rider's tumble, lying, getting up and hand-over for a player knocked down on foot (a car, a
    /// hard fall). It is the same take with no bike in it: the body starts from where he stands and falls the way he was hit.
    /// </summary>
    public sealed partial class BikeRider
    {
        /// <summary>Knocked down on foot, until he has his own legs back (<see cref="Phase.OnFoot"/>).</summary>
        public bool Knocked { get; private set; }
        /// <summary>Seconds the fall takes to leave the pose he was hit in.</summary>
        public const float FromFeetSeconds = 0.15f;

        RiderSkeleton.Snapshot feetSnapshot;
        Vector3 rootFrom;

        /// <summary>The player, on his feet, goes over at <paramref name="velocity"/> (m/s): he tumbles against the city, never through
        /// it, lies a moment, gets up and is handed back. False (nothing done) when he is not on foot or has no skeleton.</summary>
        public bool KnockDown(Vector3 velocity)
        {
            if (Current != Phase.OnFoot) { Problem = $"cannot fall while {Current}"; return false; }
            Problem = null;
            if (!BindBody()) return false;
            Bike = null;
            bikeCollisionRoot = null;
            Vector3 way = Flat(velocity), facing = Flat(transform.forward);
            facing = facing.sqrMagnitude > 1e-4f ? facing.normalized : Vector3.forward;
            Vector3 dir = way.sqrMagnitude > 0.04f ? way.normalized : facing;
            feetSnapshot = Skeleton.Capture();
            TakeOver();
            if (motor != null) motor.Still();
            last = Standing(transform.position, Quaternion.LookRotation(facing, Vector3.up), crashGround: true);
            last.HipMid.y = Mathf.Max(last.HipMid.y, Skeleton.Hips.position.y); // in the air: from there
            haveLast = true;
            bodyPos = last.HipMid;
            bodyRot = last.Pelvis;
            bodyVel = velocity;
            bodyOmega = Vector3.Cross(Vector3.up, dir) * Mathf.Clamp(way.magnitude * 0.6f, 1.5f, 5f); // over, the way he was hit
            crashFromLocal = ToLocal(last, bodyPos, bodyRot);
            settleTimer = crashTime = stillTimer = 0f;
            stillAt = bodyPos;
            bikeSolid = bikeBlocks = false;
            cueLean = cueHip = 0f;
            Knocked = true;
            Jumps.Clear();
            SetPhase(Phase.Crashing);
            return true;
        }

        /// <summary>The first moment of the fall eases out of the pose he was hit in.</summary>
        void BlendFromFeet()
        {
            if (feetSnapshot == null) return;
            if (!Knocked || PhaseTime >= FromFeetSeconds) { feetSnapshot = null; return; }
            Skeleton.BlendFrom(feetSnapshot, Ease(PhaseTime / FromFeetSeconds));
        }

        /// <summary>His root goes to where he will stand while he gets up, so the camera behind him does not jump at the hand-over.</summary>
        void RootToFeet(float u)
        {
            if (!Knocked) return;
            if (PhaseTime <= Time.deltaTime * 1.5f) rootFrom = transform.position;
            transform.position = Vector3.Lerp(rootFrom, CrashGroundAt(lieOrigin + Flat(-lieHead).normalized * 0.42f), Ease(u));
        }
    }
}
