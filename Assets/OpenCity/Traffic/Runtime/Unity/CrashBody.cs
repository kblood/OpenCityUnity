using System.Collections.Generic;
using GameSystems.Traffic;
using OpenCity.Tiers;
using UnityEngine;

namespace OpenCity.Traffic
{
    /// <summary>
    /// BACKLOG 80: the physics side of one traffic car's collider box. Three phases:
    /// <list type="bullet">
    /// <item><b>Box</b>: the kinematic box it always was, following the lane simulation.</item>
    /// <item><b>Armed</b>: a hit is near (<see cref="TrafficRunner"/> decides). The box has the car's real mass and follows the simulated
    /// car by its velocity, flat on the road, so the very first contact already meets a car and not a wall. Nothing is seen of it.</item>
    /// <item><b>Loose</b>: it was hit. A real body on four sprung corners with tyres that slide (<see cref="CrashRules.Tyre"/>), its driver
    /// on the brake a moment later; the car is drawn where this body is until it has come to rest.</item>
    /// </list>
    /// Every blow is measured from the contact impulses (the change of speed they gave the car), so a small car hardly moves a truck.
    /// </summary>
    public sealed class CrashBody : MonoBehaviour
    {
        public enum Phase { Box, Armed, Loose }

        /// <summary>One blow: how hard (m/s change of speed), where and from which side (the body's own frame, the normal outwards).</summary>
        public struct Blow
        {
            public float DeltaV;
            public Vector3 LocalPoint, LocalNormal, At;
            /// <summary>The player's vehicle struck it, and by its own speed (not the car running into it).</summary>
            public bool ByPlayer, AtFault;
            /// <summary>The traffic car that struck it, if one did.</summary>
            public string By;
        }

        /// <summary>The box's underside is raised this far (m) while it is a dynamic body: over kerbs, and the springs carry it.</summary>
        public const float Clearance = 0.25f;
        /// <summary>A touch slower than this (m/s) that hardly pushes does not let a car go.</summary>
        public const float TouchSpeed = 0.25f;
        const float MountHeight = 0.6f, Droop = 0.25f, SpringHz = 1.6f, SpringDamping = 0.35f, BlowTime = 0.1f, MaxCatchUp = 3f;
        const int GroundMask = Physics.DefaultRaycastLayers & ~PhysicsLayers.VehicleMask & ~PhysicsLayers.StreetSolidMask;

        public Phase State { get; private set; }
        public string Id { get; private set; }
        public int Model { get; private set; }
        public float Mass { get; private set; } = 1500f;
        public Rigidbody Body { get; private set; }
        /// <summary>Its driver has the brakes on.</summary>
        public bool Braking { get; private set; }
        /// <summary>It has come to rest since it was hit.</summary>
        public bool Settled { get; private set; }
        /// <summary>Whether the player's vehicle set it off, itself or through another car.</summary>
        public bool FromPlayer { get; private set; }
        public CrashRecord Record;
        /// <summary>When it was last wanted armed (Time.time), and how urgent that is (less is sooner).</summary>
        public float WantedAt, Urgency;

        TrafficRunner runner;
        Transform tf;
        BoxCollider box;
        static PhysicsMaterial metal;
        Vector3 boxSize, boxCentre, target, velocity, before, pre;
        Quaternion beforeTurn = Quaternion.identity;
        float targetYaw, yawRate, step = 1f / 120f;
        bool onSide;
        // the blow being measured
        Vector3 blow, blowPoint;
        float blowWeight, blowAge = -1f;
        bool blowPlayer, blowFault;
        string blowBy;
        public readonly List<Blow> Blows = new List<Blow>();
        static readonly List<ContactPoint> points = new List<ContactPoint>(8);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => metal = null;

        public void Init(TrafficRunner owner, Transform at, Rigidbody body, BoxCollider collider)
        {
            runner = owner;
            tf = at;
            Body = body;
            box = collider;
        }

        // ---- phases ----

        /// <summary>Gives the box its car's mass, standing at <paramref name="position"/>; <paramref name="tipped"/>: a wreck on its side.</summary>
        public void Arm(string id, int model, float mass, Vector3 position, Quaternion rotation, bool tipped)
        {
            if (State != Phase.Box) return;
            Id = id;
            Model = model;
            Mass = mass;
            onSide = tipped;
            boxSize = box.size;
            boxCentre = box.center;
            State = Phase.Armed;
            if (!tipped)
            {
                box.size = new Vector3(boxSize.x, boxSize.y - Clearance, boxSize.z);
                box.center = new Vector3(boxCentre.x, boxCentre.y + Clearance / 2f, boxCentre.z);
            }
            if (metal == null)
                metal = new PhysicsMaterial("struck car") { dynamicFriction = (float)CrashRules.BodyGrip, staticFriction = (float)CrashRules.BodyGrip, bounciness = 0.05f, frictionCombine = PhysicsMaterialCombine.Average, bounceCombine = PhysicsMaterialCombine.Average };
            box.sharedMaterial = metal;
            tf.SetPositionAndRotation(position, rotation);
            Body.position = position;
            Body.rotation = rotation;
            Body.constraints = RigidbodyConstraints.FreezePositionY | RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;
            Body.useGravity = false;
            Body.mass = mass;
            Body.linearDamping = 0f;
            Body.angularDamping = 0.05f;
            Body.maxDepenetrationVelocity = 3f;
            Body.isKinematic = false;
            Body.centerOfMass = new Vector3(0f, boxSize.y * 0.32f, boxCentre.z);
            float x2 = boxSize.x * boxSize.x, y2 = boxSize.y * boxSize.y, z2 = boxSize.z * boxSize.z;
            Body.inertiaTensorRotation = Quaternion.identity;
            Body.inertiaTensor = new Vector3(y2 + z2, x2 + z2, x2 + y2) * (mass / 12f);
            Body.linearVelocity = Vector3.zero;
            Body.angularVelocity = Vector3.zero;
            before = position;
            beforeTurn = rotation;
            blowAge = -1f;
            Blows.Clear();
        }

        /// <summary>Where the simulated car is this frame, and how it moves: the armed box keeps up with it until the next.</summary>
        public void Aim(Vector3 position, Quaternion rotation, Vector3 speed, float turnRate)
        {
            target = position;
            targetYaw = rotation.eulerAngles.y;
            velocity = speed;
            yawRate = turnRate;
        }

        /// <summary>Back to the kinematic box.</summary>
        public void Rest()
        {
            if (State == Phase.Box) return;
            State = Phase.Box;
            if (!Body.isKinematic) { Body.linearVelocity = Vector3.zero; Body.angularVelocity = Vector3.zero; }
            Body.isKinematic = true;
            Body.collisionDetectionMode = CollisionDetectionMode.Discrete;
            Body.constraints = RigidbodyConstraints.None;
            box.sharedMaterial = null;
            box.size = boxSize;
            box.center = boxCentre;
            Id = null;
            Record = null;
            FromPlayer = false;
            Settled = false;
            Blows.Clear();
            blowAge = -1f;
        }

        void LetGo()
        {
            State = Phase.Loose;
            Body.constraints = RigidbodyConstraints.None;
            Body.useGravity = true;
            Body.collisionDetectionMode = CollisionDetectionMode.Continuous;
            Settled = false;
            Braking = false;
            runner.WentLoose(this);
        }

        /// <summary>The city moved under the origin.</summary>
        public void Shift(Vector3 delta)
        {
            before += delta;
            target += delta;
            blowPoint += delta * blowWeight;
        }

        /// <summary>The body between the last two physics steps.</summary>
        public void Drawn(float alpha, out Vector3 position, out Quaternion rotation)
        {
            position = Vector3.LerpUnclamped(before, Body.position, alpha);
            rotation = Quaternion.SlerpUnclamped(beforeTurn, Body.rotation, alpha);
        }

        // ---- the physics steps ----

        /// <summary>Before each physics step.</summary>
        public void Step(float dt, float grip)
        {
            if (State == Phase.Box) return;
            step = dt;
            before = Body.position;
            beforeTurn = Body.rotation;
            if (blowAge >= 0f && (blowAge += dt) >= BlowTime) EndBlow();
            if (State == Phase.Armed) Follow(dt); else Slide(dt, grip);
            pre = Body.linearVelocity;
        }

        void Follow(float dt)
        {
            target += velocity * dt;
            targetYaw += yawRate * Mathf.Rad2Deg * dt;
            Vector3 off = target - before;
            off.y = 0f;
            Body.linearVelocity = velocity + Vector3.ClampMagnitude(off * 10f, MaxCatchUp);
            float turn = onSide ? 0f : Mathf.DeltaAngle(beforeTurn.eulerAngles.y, targetYaw) * Mathf.Deg2Rad;
            Body.angularVelocity = new Vector3(0f, yawRate + Mathf.Clamp(turn * 10f, -1f, 1f), 0f);
        }

        void Slide(float dt, float grip)
        {
            Vector3 up = beforeTurn * Vector3.up;
            Braking = Record == null || Record.SinceHit > CrashRules.BrakeAfter;
            if (up.y > 0.2f)
            {
                float share = Mass / 4f, rate = 2f * Mathf.PI * SpringHz, spring = share * rate * rate, damper = 2f * SpringDamping * share * rate, rest = share * -Physics.gravity.y;
                float side = boxSize.x / 2f - 0.15f, half = boxSize.z * 0.29f;
                for (int i = 0; i < 4; i++)
                {
                    Vector3 mount = before + beforeTurn * new Vector3((i & 1) == 0 ? side : -side, MountHeight, boxCentre.z + ((i & 2) == 0 ? half : -half));
                    if (!Physics.Raycast(mount, -up, out RaycastHit hit, MountHeight + Droop, GroundMask, QueryTriggerInteraction.Ignore)) continue;
                    Vector3 v = Body.GetPointVelocity(hit.point);
                    float load = Mathf.Clamp(rest + spring * (MountHeight - hit.distance) - damper * Vector3.Dot(v, up), 0f, rest * 5f);
                    if (load <= 0f) continue;
                    Vector3 ahead = Vector3.ProjectOnPlane(beforeTurn * Vector3.forward, hit.normal).normalized, across = Vector3.Cross(hit.normal, ahead);
                    CrashRules.Tyre(load, Vector3.Dot(v, ahead), Vector3.Dot(v, across), Braking ? 1 : 0, CrashRules.Grip * grip, share * 0.7f, dt, out double fAhead, out double fAcross);
                    Body.AddForceAtPosition(up * load + ahead * (float)fAhead + across * (float)fAcross, hit.point);
                }
            }
            if (Record != null) Settled = Record.Step(dt, Body.linearVelocity.magnitude, Body.angularVelocity.magnitude, up.y) && blowAge < 0f;
        }

        // ---- contacts ----

        void OnCollisionEnter(Collision c) => Touch(c);
        void OnCollisionStay(Collision c) => Touch(c);

        void Touch(Collision c)
        {
            if (State == Phase.Box) return;
            float push = c.impulse.magnitude;
            if (push <= 0f) return; // near, not touching
            var other = c.rigidbody;
            CrashBody car = null;
            if (other != null) other.TryGetComponent(out car);
            bool player = other != null && runner.PlayerBody == other;
            int n = c.GetContacts(points);
            if (n == 0) return;
            Vector3 normal = Vector3.zero, at = Vector3.zero;
            for (int i = 0; i < n; i++) { normal += points[i].normal; at += points[i].point; }
            at /= n;
            if (normal.sqrMagnitude < 1e-6f) return;
            normal.Normalize(); // from the other into this car
            if (State == Phase.Armed)
            {
                // only a vehicle with a body of its own lets it go: not the road, a person, or another car that is still driven
                if (other == null || other.isKinematic || !player && other.gameObject.layer != TrafficRunner.ProxyLayer || car != null && car.State != Phase.Loose) return;
                if (Mathf.Abs(Vector3.Dot(c.relativeVelocity, normal)) < TouchSpeed && push < 0.15f * Mass * 9.81f * step) return;
                FromPlayer = player || car != null && car.FromPlayer;
                LetGo();
            }
            else
            {
                if (Mathf.Abs(normal.y) > 0.8f && push < Mass) return; // it lies on the road
                if (push < 0.12f * Mass) return; // leaning, being pushed along
                FromPlayer |= player;
            }
            if (blowAge < 0f)
            {
                blowAge = 0f;
                blow = blowPoint = Vector3.zero;
                blowWeight = 0f;
                blowPlayer = blowFault = false;
                blowBy = null;
            }
            blow += normal * (push / Mass);
            blowPoint += at * push;
            blowWeight += push;
            if (car != null) blowBy = car.Id;
            if (player && !blowPlayer)
            {
                blowPlayer = true;
                float his = Vector3.Dot(runner.PlayerVelocity, normal), mine = -Vector3.Dot(pre, normal);
                blowFault = his > 1f && his >= mine * 0.7f;
                runner.PlayerStruck(this);
            }
        }

        void EndBlow()
        {
            blowAge = -1f;
            float deltaV = blow.magnitude;
            if (deltaV < 0.05f || blowWeight <= 0f) return;
            Vector3 at = blowPoint / blowWeight;
            var back = Quaternion.Inverse(Body.rotation);
            Blows.Add(new Blow
            {
                DeltaV = deltaV, At = at, LocalPoint = back * (at - Body.position), LocalNormal = back * (-blow / deltaV),
                ByPlayer = blowPlayer, AtFault = blowFault, By = blowBy,
            });
        }
    }
}
