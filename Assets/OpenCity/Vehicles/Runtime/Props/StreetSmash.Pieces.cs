using System.Collections.Generic;
using GameSystems.Smashables;
using OpenCity.Look;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Vehicles
{
    public sealed partial class StreetSmash
    {
        // ---- the loose pieces: a pool the tier sizes (SmashTier.Pieces), with a cap on how many move (LiveDebris) ----

        sealed class Piece
        {
            public GameObject Go;
            public Rigidbody Body;
            public MeshFilter Filter;
            public MeshRenderer Renderer;
            public BoxCollider Box;
            public CapsuleCollider Capsule;
            public Prop Owner;
            public double Still;
            public float Born;
            /// <summary>No bump before this (Time.time): one knock per touch.</summary>
            public float BumpAfter;
            /// <summary>The machines whose colliders this piece ignores now (cleared when its colliders are enabled again, which forgets the pairs).</summary>
            public readonly HashSet<int> Ignored = new HashSet<int>();
            /// <summary>When a machine's body last held it up (Time.time; <see cref="KeepOffCars"/> moved it out), the level way off
            /// that machine, and whether the machine was standing or creeping then.</summary>
            public float HeldAt = -1f;
            public Vector3 Off;
            public bool HeldSlow;
            /// <summary>Seconds it has leant on a standing machine, and no nudge off before this (Time.time).</summary>
            public float Leaning, NudgeAt;
        }

        DebrisLedger ledger;
        Piece[] pieces = new Piece[0];
        readonly Dictionary<string, Mesh> pieceMeshes = new Dictionary<string, Mesh>();
        Material fallbackMaterial;
        Transform pieceRoot;

        /// <summary>Pieces moving now, and pieces in the pool in all.</summary>
        public int LiveDebris => ledger != null ? ledger.Count(PieceState.Live) : 0;
        public int PiecesOut => ledger != null ? ledger.Count(PieceState.Live) + ledger.Count(PieceState.Resting) : 0;
        public int PieceSlots => pieces.Length;

        /// <summary>The loose piece <paramref name="p"/> broke into (null while it stands, or once its piece went back to the pool).</summary>
        public Transform PieceOf(Prop p) =>
            p != null && p.Piece >= 0 && p.Piece < pieces.Length && pieces[p.Piece] != null && pieces[p.Piece].Go != null ? pieces[p.Piece].Go.transform : null;

        void ResizePieces()
        {
            if (ledger == null)
            {
                ledger = new DebrisLedger(tier);
                pieces = new Piece[tier.Pieces];
                return;
            }
            var dropped = ledger.Resize(tier.Pieces, tier.LiveDebris, out var rested);
            foreach (int slot in dropped) FreePiece(slot, false);
            foreach (int slot in rested) Freeze(slot);
            for (int i = tier.Pieces; i < pieces.Length; i++)
                if (pieces[i] != null && pieces[i].Go != null) Destroy(pieces[i].Go);
            System.Array.Resize(ref pieces, tier.Pieces);
            foreach (var p in pieces) if (p != null && p.Renderer != null) p.Renderer.shadowCastingMode = tier.Shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
        }

        Piece PieceAt(int slot)
        {
            var piece = pieces[slot];
            if (piece != null && piece.Go != null) return piece;
            if (pieceRoot == null)
            {
                pieceRoot = new GameObject("prop pieces").transform;
                pieceRoot.SetParent(transform, false);
            }
            var go = new GameObject("prop piece " + slot) { layer = PropLayer };
            go.transform.SetParent(pieceRoot, false);
            go.SetActive(false);
            piece = new Piece
            {
                Go = go,
                Body = go.AddComponent<Rigidbody>(),
                Filter = go.AddComponent<MeshFilter>(),
                Renderer = go.AddComponent<MeshRenderer>(),
                Box = go.AddComponent<BoxCollider>(),
                Capsule = go.AddComponent<CapsuleCollider>(),
            };
            piece.Body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            piece.Body.interpolation = RigidbodyInterpolation.None;
            piece.Body.linearDamping = 0.05f;
            piece.Body.angularDamping = 0.2f;
            // one surface for every piece (made once, destroyed with the visuals)
            if (pieceSurface == null) pieceSurface = new PhysicsMaterial("prop piece") { dynamicFriction = 0.55f, staticFriction = 0.65f, bounciness = 0.12f };
            var surface = pieceSurface;
            piece.Box.sharedMaterial = surface;
            piece.Capsule.sharedMaterial = surface;
            piece.Renderer.shadowCastingMode = tier.Shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            piece.Renderer.receiveShadows = true;
            pieces[slot] = piece;
            return piece;
        }

        /// <summary>The prop's piece takes over from the batched mesh, launched by the rules (SmashRules.LaunchOf).</summary>
        void Launch(Prop p, KindSpec spec, Vector3 dir, double speed)
        {
            if (spec.Solid || ledger == null || pieces.Length == 0) return;
            var plan = ledger.Take(Time.timeAsDouble, PieceSeen);
            if (plan.Slot < 0) return;
            if (plan.Rest >= 0) Freeze(plan.Rest);
            if (plan.Recycle >= 0) FreePiece(plan.Recycle, false, keepLedger: true);
            var piece = PieceAt(plan.Slot);
            piece.Owner = p;
            piece.Still = 0;
            piece.Born = Time.time;
            // the machine that broke it paid already: no bump on its own fresh piece (KeepOffCars keeps the piece out of its body)
            piece.BumpAfter = Time.time + LaunchGrace;
            piece.HeldAt = -1f;
            piece.Leaning = 0f;
            piece.NudgeAt = 0f;
            p.Piece = plan.Slot;

            var go = piece.Go;
            float lift = (float)spec.Lift + 0.02f;
            var turn = Quaternion.LookRotation(p.Facing, Vector3.up);
            piece.Filter.sharedMesh = MeshFor(p, spec);
            piece.Renderer.sharedMaterial = MaterialFor(p);
            piece.Renderer.shadowCastingMode = tier.Shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            bool pole = spec.Behaviour == SmashBehaviour.Snap;
            piece.Capsule.enabled = pole;
            piece.Box.enabled = !pole;
            float h = p.Kind == SmashKind.Lamp && p.Height > 0f ? p.Height + 0.15f : (float)(spec.PieceHeight > 0 ? spec.PieceHeight : spec.Height);
            if (pole)
            {
                piece.Capsule.direction = 1;
                piece.Capsule.radius = Mathf.Max(0.06f, (float)spec.Radius);
                piece.Capsule.height = h;
                piece.Capsule.center = new Vector3(0f, h * 0.5f, 0f);
            }
            else
            {
                float w = (float)spec.PieceWidth, d = (float)spec.PieceDepth;
                piece.Box.size = new Vector3(w, h, d);
                piece.Box.center = new Vector3(0f, h * 0.5f, 0f);
            }
            go.transform.SetPositionAndRotation(p.World + Vector3.up * lift, turn);
            go.SetActive(true);
            var body = piece.Body;
            body.isKinematic = false;
            body.mass = (float)(spec.PieceMassKg > 0 ? spec.PieceMassKg : spec.MassKg);
            body.position = go.transform.position;
            body.rotation = turn;
            body.ResetCenterOfMass();
            body.ResetInertiaTensor();
            var l = SmashRules.LaunchOf(p.Kind, dir.x, dir.z, speed, SmashRules.Side(p.Id));
            body.linearVelocity = new Vector3((float)l.Vx, (float)l.Vy, (float)l.Vz);
            body.angularVelocity = new Vector3((float)l.Wx, (float)l.Wy, (float)l.Wz);
            body.WakeUp();
            // the colliders were switched off (the pool, a pole or a box): PhysX forgot every ignored pair
            piece.Ignored.Clear();
            IgnoreCars(piece);
        }

        /// <summary>The loose pieces never touch a player car or a bike: they would push it and lift its wheels (and count as its
        /// crashes). A machine meets a piece through <see cref="KeepOffCars"/> (the piece is moved) and <see cref="BumpPieces"/> (it bumps).</summary>
        void IgnoreCars(Piece piece)
        {
            var cars = PlayerCar.Active;
            var mine = pieceColliders;
            mine[0] = piece.Box;
            mine[1] = piece.Capsule;
            for (int c = 0; c < cars.Count; c++)
            {
                var car = cars[c];
                if (car == null || !piece.Ignored.Add(car.GetInstanceID())) continue;
                car.GetComponentsInChildren(true, carColliders);
                IgnoreAll(mine);
            }
            for (int r = 0; r < Riders.Count; r++) IgnoreRider(piece, Riders[r]);
        }

        void IgnoreAll(Collider[] mine)
        {
            foreach (var cc in carColliders)
                foreach (var pc in mine)
                    if (cc != null && pc != null) Physics.IgnoreCollision(cc, pc, true);
        }

        /// <summary>
        /// A ridden bike ignores the piece (it meets it through <see cref="BumpPieces"/>); a parked, fallen or crashed one is solid
        /// to it, as before. Not cached: a bike's rider box goes off and on as it is parked and ridden, which makes PhysX forget
        /// the pair, so this is applied again each time (a few pairs, and only for bikes near a piece).
        /// </summary>
        void IgnoreRider(Piece piece, ISmashRider rider)
        {
            if (!Alive(rider)) return;
            bool ridden = rider.SmashActive;
            carColliders.Clear();
            rider.CollidersInto(carColliders);
            var mine = pieceColliders;
            mine[0] = piece.Box;
            mine[1] = piece.Capsule;
            foreach (var cc in carColliders)
                foreach (var pc in mine)
                    if (cc != null && pc != null && cc.enabled && pc.enabled) Physics.IgnoreCollision(cc, pc, ridden);
        }

        readonly Collider[] pieceColliders = new Collider[2];
        readonly List<Collider> carColliders = new List<Collider>();

        void UpdatePieces(float dt)
        {
            if (ledger == null) return;
            if (ledger.Count(PieceState.Live) > 0) CollectMovers(true);
            for (int i = 0; i < pieces.Length; i++)
            {
                if (ledger.State(i) != PieceState.Live) continue;
                var piece = pieces[i];
                if (piece == null || piece.Go == null) { ledger.Free(i); continue; }
                if (Time.frameCount % 15 == i % 15) IgnoreCars(piece); // a car that joined since
                var body = piece.Body;
                if (!body.isKinematic) KeepOffCars(piece);
                piece.Still = SmashRules.StillFor(piece.Still, body.linearVelocity.magnitude, body.angularVelocity.magnitude, dt);
                if (body.position.y < -50f) { Freeze(i); continue; }
                // held up by a machine: never put to rest there (a frozen pole stayed propped on a car's side), it is nudged off
                if (!body.isKinematic && Time.time - piece.HeldAt < HeldMemory) { LeanOff(piece, dt); continue; }
                piece.Leaning = 0f;
                if (SmashRules.Settled(piece.Still, Time.time - piece.Born)) Freeze(i);
            }
        }

        /// <summary>A piece held up by a machine's body this recently (s) still leans on it (gravity puts it back in every frame or two).</summary>
        public const float HeldMemory = 0.25f;
        /// <summary>A piece that has leant this long (s) on a standing machine is nudged off it, and again every <see cref="NudgeEvery"/> s.</summary>
        public const float LeanSeconds = 1.5f, NudgeEvery = 0.75f;
        /// <summary>The nudge: level speed off the machine (m/s) and a pole's tip-down spin (rad/s).</summary>
        public const float NudgeMps = 1.2f, NudgeSpin = 1.5f;

        /// <summary>Nudges the pieces gave off machines they leant on.</summary>
        public int Nudges { get; private set; }

        /// <summary>
        /// A piece leaning on a standing machine (a pole's top on a car's side or sill, a bin on a bonnet): the machine's colliders
        /// do not touch it (only <see cref="KeepOffCars"/> moves it out), so nothing lets it slide off. After <see cref="LeanSeconds"/>
        /// it is pushed level off the machine, a pole's high end tips down, and after three times that it is also moved 0.25 m off.
        /// A machine that moves carries or pushes the piece as before.
        /// </summary>
        void LeanOff(Piece piece, float dt)
        {
            if (!piece.HeldSlow) { piece.Leaning = 0f; return; }
            piece.Leaning += dt;
            float now = Time.time;
            if (piece.Leaning < LeanSeconds || now < piece.NudgeAt) return;
            piece.NudgeAt = now + NudgeEvery;
            Nudges++;
            var body = piece.Body;
            Vector3 off = piece.Off, v = body.linearVelocity;
            float along = Vector3.Dot(v, off);
            if (along < NudgeMps) body.linearVelocity = v + off * (NudgeMps - along);
            if (piece.Capsule.enabled && Footprint(piece, out Vector3 a, out Vector3 b, out _, out _))
            {
                // the spin about the level axis square to the pole that takes its high end down
                Vector3 up = b.y >= a.y ? b - a : a - b;
                Vector3 axis = Vector3.Cross(Vector3.up, up);
                if (axis.sqrMagnitude > 1e-4f)
                {
                    // at least NudgeSpin about that axis, not added each nudge (it would build up while the pole still leans)
                    axis.Normalize();
                    float spin = Vector3.Dot(body.angularVelocity, axis);
                    if (spin < NudgeSpin) body.angularVelocity += axis * (NudgeSpin - spin);
                }
            }
            if (piece.Leaning > LeanSeconds * 3f)
            {
                body.position += off * 0.25f;
                piece.Go.transform.position = body.position;
            }
            body.WakeUp();
        }

        /// <summary>
        /// A loose piece ignores the player cars' colliders (it would count as their crash and lift their wheels), so a car that
        /// drives on into a falling pole would pass through it: the piece alone is moved out of the car's body and carried at the
        /// car's speed along the way out, so it rides on the bonnet or slides off it, and the car feels nothing. A standing
        /// machine does not hold it up for long (<see cref="LeanOff"/>).
        /// </summary>
        void KeepOffCars(Piece piece)
        {
            Collider mine = piece.Capsule.enabled ? piece.Capsule : piece.Box;
            var body = piece.Body;
            for (int c = 0; c < movers.Count; c++)
            {
                var m = movers[c];
                if ((m.Model.position - body.position).sqrMagnitude > 12f * 12f) continue;
                MoverColliders(m, carColliders);
                Vector3 carV = m.Body.linearVelocity;
                for (int k = 0; k < carColliders.Count; k++)
                {
                    var cc = carColliders[k];
                    if (cc == null || !cc.enabled || cc.isTrigger) continue;
                    var ct = cc.transform;
                    if (!Physics.ComputePenetration(mine, body.position, body.rotation, cc, ct.position, ct.rotation, out Vector3 dir, out float depth)) continue;
                    Vector3 off = OffOf(piece, m, out bool beside);
                    // never down: the road is under the machine, and a pole teleported below the floor pan of a parked car fell through
                    // it (play-session fallen-prop leg, lane tree-colliders); sideways when it can. A piece mostly beside the machine
                    // (a pole's tip under the sill) is slid out level away from it, not lifted (lifted, it hooked on the body's lower
                    // edge and stayed propped: flakes-2); else up over the body, as before
                    if (dir.y < 0f)
                    {
                        Vector3 level = new Vector3(dir.x, 0f, dir.z);
                        dir = level.sqrMagnitude > 0.25f ? level.normalized : beside && off != Vector3.zero ? off : Vector3.up;
                    }
                    body.position += dir * (depth + 0.005f);
                    piece.Go.transform.position = body.position;
                    // no speed into the car: at least the car's own along the way out
                    Vector3 v = body.linearVelocity;
                    float along = Vector3.Dot(v, dir), floor = Mathf.Max(0f, Vector3.Dot(carV, dir));
                    if (along < floor) body.linearVelocity = v + dir * (floor - along);
                    piece.HeldAt = Time.time;
                    piece.HeldSlow = new Vector2(carV.x, carV.z).magnitude < ArmSpeed;
                    piece.Off = off != Vector3.zero ? off : Level(dir, Level(m.Model.right, Vector3.right));
                }
            }
        }

        /// <summary>The level unit way from the machine's centre to the piece's centre of mass (zero within 0.2 m of it), and whether
        /// that centre lies outside the machine's footprint (a pole leaning on its side). The centre of mass, not the nearest point:
        /// a pole's tip on the roof past the car's middle would point the wrong way.</summary>
        static Vector3 OffOf(Piece piece, in Mover m, out bool beside)
        {
            Vector3 d = piece.Body.worldCenterOfMass - m.Model.position;
            d.y = 0f;
            Vector3 f = Level(m.Model.forward, Vector3.forward), r = new Vector3(f.z, 0f, -f.x);
            beside = Mathf.Abs(Vector3.Dot(d, r)) > m.Size.x * 0.5f || Mathf.Abs(Vector3.Dot(d, f)) > m.Size.z * 0.5f;
            return d.sqrMagnitude > 0.04f ? d.normalized : Vector3.zero;
        }

        // ---- a piece lying in the road is an obstacle: the machine that drives into it bumps it ----

        /// <summary>A piece whose lowest point is higher than this above the machine's footprint (on a bonnet, in the air, a pole
        /// leaning on a wall) is passed under; a lying pole (0.22 m) or bin is met.</summary>
        public const float BumpHeight = 0.45f;
        /// <summary>A freshly launched piece is not bumped for this long (s): the machine that broke it has paid already.</summary>
        public const float LaunchGrace = 1.0f;

        /// <summary>How far a piece reaches from its pivot (m): a lamp pole's is its foot, and the pole is up to about 9 m long.</summary>
        public const float PieceReach = 9f;

        /// <summary>Bumps machines gave the pieces in all.</summary>
        public int Bumps { get; private set; }

        /// <summary>
        /// The pieces ignore the machines' colliders (they would lift a car's wheels and count as its crashes), so without this a
        /// fallen pole or a bin in the road is a ghost. A machine whose footprint closes on a piece lying low (an analytic test,
        /// as for the props) pays <see cref="SmashRules.BumpOf"/>: a little of its speed, a small dent and at most 0.03 of its
        /// health (a car; a bike takes it as a jolt, which throws the rider when hard), and the piece is woken and shoved along.
        /// Runs only for machines faster than <see cref="SmashRules.MinBumpMps"/> and pieces within a few metres.
        /// </summary>
        void BumpPieces(float now)
        {
            if (ledger == null || pieces.Length == 0 || ledger.Count(PieceState.Free) == pieces.Length) return;
            for (int k = 0; k < movers.Count; k++)
            {
                var m = movers[k];
                Vector3 v = m.Body.linearVelocity;
                v.y = 0f;
                if (v.magnitude < CreepMps) continue;
                var box = BoxOf(m);
                Vector3 at = m.Model.position;
                // the piece's pivot is its foot: a lying lamp pole reaches PieceReach from it
                float near = (float)System.Math.Max(box.HalfLength, box.HalfWidth) + 4f + PieceReach;
                for (int i = 0; i < pieces.Length; i++)
                {
                    var state = ledger.State(i);
                    if (state == PieceState.Free) continue;
                    var piece = pieces[i];
                    if (piece == null || piece.Go == null || !piece.Go.activeSelf || now < piece.BumpAfter) continue;
                    Vector3 pos = piece.Go.transform.position;
                    float fx = pos.x - at.x, fz = pos.z - at.z;
                    if (fx * fx + fz * fz > near * near) continue;
                    if (m.Rider != null) IgnoreRider(piece, m.Rider); // before the physics meets them
                    if (!Footprint(piece, out Vector3 a, out Vector3 b, out float radius, out float low)) continue;
                    if (low > at.y + BumpHeight || low < at.y - 1f) continue; // over the machine, or (lost) under the road
                    Vector3 mid = (a + b) * 0.5f, axis = b - a;
                    axis.y = 0f;
                    float half = axis.magnitude * 0.5f;
                    axis = half > 1e-4f ? axis / (half * 2f) : Vector3.forward;
                    if (SweptFootprint.Clearance(box, mid.x, mid.z, axis.x, axis.z, half, radius) > 0.04) continue;
                    // the way out of the machine: from its centre to the nearest point of the piece's line
                    Vector3 q = Closest(a, b, at);
                    Vector3 n = q - at;
                    n.y = 0f;
                    n = n.sqrMagnitude > 1e-6f ? n.normalized : v.normalized;
                    Vector3 full = piece.Body.isKinematic ? Vector3.zero : piece.Body.linearVelocity, pv = new Vector3(full.x, 0f, full.z);
                    float closing = Vector3.Dot(v - pv, n);
                    var bump = SmashRules.BumpOf(piece.Body.mass, closing, m.MassKg);
                    if (!bump.Any)
                    {
                        // a creep (or a graze along it): no cost, but the piece wakes, so KeepOffCars moves it out of the body
                        if (piece.Body.isKinematic && WakePiece(i, piece)) piece.BumpAfter = now + (float)SmashRules.BumpCooldown;
                        continue;
                    }
                    piece.BumpAfter = now + (float)SmashRules.BumpCooldown;
                    Bumps++;
                    // the machine: a little speed, a small dent and damage (a car), a jolt (a bike), and the wheels ride up a little
                    Slow(m.Body, bump.Cost.SpeedLossMps);
                    if (m.Car != null)
                    {
                        if (m.Car.Rig != null)
                            m.Car.PropImpact(LocalPoint(m.Car, new Vector3(q.x, at.y + 0.3f, q.z)), LocalNormal(m.Car, n), bump.Cost.DentDeltaV, bump.Cost.Damage);
                        float lift = Mathf.Min(0.35f, 0.03f * closing);
                        m.Body.AddForceAtPosition(Vector3.up * (m.Body.mass * lift), new Vector3(q.x, at.y, q.z), ForceMode.Impulse);
                    }
                    else if (Alive(m.Rider)) m.Rider.SmashJolt(bump.JoltMps);
                    // the piece: awake and shoved ahead of the machine (KeepOffCars keeps it out of the body from here)
                    if (!WakePiece(i, piece)) continue;
                    Vector3 shove = n * (float)bump.PieceMps;
                    shove.y = Mathf.Min(1.2f, 0.08f * closing);
                    piece.Body.linearVelocity = new Vector3(pv.x + shove.x, Mathf.Max(full.y, shove.y), pv.z + shove.z);
                    piece.Body.angularVelocity += Vector3.up * (Vector3.Dot(Vector3.Cross(n, q - pos), Vector3.up) * 0.8f);
                }
            }
        }

        static Vector3 Closest(Vector3 a, Vector3 b, Vector3 to)
        {
            Vector3 ab = b - a;
            ab.y = 0f;
            float len2 = ab.sqrMagnitude;
            float u = len2 < 1e-8f ? 0f : Mathf.Clamp01(((to.x - a.x) * ab.x + (to.z - a.z) * ab.z) / len2);
            return a + (b - a) * u;
        }

        /// <summary>
        /// The piece's level footprint as a round-ended line (<paramref name="a"/> to <paramref name="b"/>, <paramref name="radius"/>)
        /// and its lowest point: a pole's capsule as it is; a box along its longest level extent, the next widest as the radius.
        /// </summary>
        static bool Footprint(Piece piece, out Vector3 a, out Vector3 b, out float radius, out float low)
        {
            var t = piece.Go.transform;
            if (piece.Capsule.enabled)
            {
                float r = piece.Capsule.radius, half = Mathf.Max(0f, piece.Capsule.height * 0.5f - r);
                Vector3 c = piece.Capsule.center;
                a = t.TransformPoint(c - Vector3.up * half);
                b = t.TransformPoint(c + Vector3.up * half);
                radius = r;
                low = Mathf.Min(a.y, b.y) - r;
                return true;
            }
            if (piece.Box.enabled)
            {
                Vector3 s = piece.Box.size * 0.5f, centre = t.TransformPoint(piece.Box.center);
                Vector3 ax = t.right * s.x, ay = t.up * s.y, az = t.forward * s.z;
                float lx = LevelLength(ax), ly = LevelLength(ay), lz = LevelLength(az);
                Vector3 along;
                if (lx >= ly && lx >= lz) { along = ax; radius = Mathf.Max(ly, lz); }
                else if (ly >= lz) { along = ay; radius = Mathf.Max(lx, lz); }
                else { along = az; radius = Mathf.Max(lx, ly); }
                radius = Mathf.Max(0.05f, radius);
                a = centre - along;
                b = centre + along;
                low = centre.y - (Mathf.Abs(ax.y) + Mathf.Abs(ay.y) + Mathf.Abs(az.y));
                return true;
            }
            a = b = default;
            radius = low = 0f;
            return false;
        }

        static float LevelLength(Vector3 v) => new Vector2(v.x, v.z).magnitude;

        /// <summary>Makes the piece in <paramref name="slot"/> move again (a resting one takes a live slot; the oldest live piece rests).</summary>
        bool WakePiece(int slot, Piece piece)
        {
            if (ledger.State(slot) == PieceState.Resting)
            {
                if (!ledger.Wake(slot, Time.timeAsDouble, out int rest)) return false;
                if (rest >= 0 && rest != slot) Freeze(rest);
            }
            piece.Still = 0;
            piece.Born = Time.time;
            if (piece.Body.isKinematic)
            {
                piece.Body.isKinematic = false;
                piece.Body.linearVelocity = Vector3.zero;
                piece.Body.angularVelocity = Vector3.zero;
            }
            piece.Body.WakeUp();
            IgnoreCars(piece); // a machine that came along since it rested
            return true;
        }

        /// <summary>The piece in <paramref name="slot"/> stops moving where it lies (it still shows, a walkers' and traffic obstacle).</summary>
        void Freeze(int slot)
        {
            if (ledger != null && slot < ledger.Pieces) ledger.Rest(slot);
            var piece = slot < pieces.Length ? pieces[slot] : null;
            if (piece == null || piece.Body == null) return;
            // a woken piece starts its lean grace afresh (lane flakes-2 review: no instant 0.25 m jump off a car)
            piece.HeldAt = -1f;
            piece.Leaning = 0f;
            piece.NudgeAt = 0f;
            if (!piece.Body.isKinematic)
            {
                piece.Body.linearVelocity = Vector3.zero;
                piece.Body.angularVelocity = Vector3.zero;
                piece.Body.isKinematic = true;
            }
        }

        void FreePiece(int slot) => FreePiece(slot, true);

        void FreePiece(int slot, bool toLedger, bool keepLedger = false)
        {
            var piece = slot < pieces.Length ? pieces[slot] : null;
            if (piece != null)
            {
                if (piece.Owner != null && piece.Owner.Piece == slot) piece.Owner.Piece = -1;
                piece.Owner = null;
                if (piece.Go != null)
                {
                    if (piece.Body != null && !piece.Body.isKinematic)
                    {
                        piece.Body.linearVelocity = Vector3.zero;
                        piece.Body.angularVelocity = Vector3.zero;
                    }
                    piece.Go.SetActive(false);
                }
            }
            if (toLedger && !keepLedger && ledger != null && slot < ledger.Pieces) ledger.Free(slot);
        }

        bool PieceSeen(int slot)
        {
            var piece = slot < pieces.Length ? pieces[slot] : null;
            if (piece == null || piece.Renderer == null || !piece.Go.activeSelf || !planesValid) return false;
            return GeometryUtility.TestPlanesAABB(planes, piece.Renderer.bounds);
        }

        Vector3 PiecePosition(int slot)
        {
            var piece = slot < pieces.Length ? pieces[slot] : null;
            return piece != null && piece.Go != null ? piece.Go.transform.position : Vector3.zero;
        }

        Material MaterialFor(Prop p)
        {
            if (p.Group != null && p.Group.Furniture != null && p.Group.Furniture.sharedMaterial != null) return p.Group.Furniture.sharedMaterial;
            if (fallbackMaterial == null)
            {
                var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                fallbackMaterial = new Material(shader) { name = "prop piece (plain)", color = new Color(0.25f, 0.26f, 0.27f) };
            }
            return fallbackMaterial;
        }

        // ---- the pieces' meshes, built with the street kit as the batched furniture is (StreetKit.StreetFurniture), at the origin ----

        static readonly Vector4 Steel = new Vector4(0.45f, 0.8f, 0f, 0f), Paint = new Vector4(0.6f, 0f, 0f, 0f);
        static readonly Color SteelColour = new Color(0.16f, 0.17f, 0.18f), HydrantColour = new Color(0.45f, 0.03f, 0.02f);
        static readonly Color BinColour = new Color(0.03f, 0.06f, 0.04f), WoodColour = new Color(0.2f, 0.11f, 0.05f);

        Mesh MeshFor(Prop p, KindSpec spec)
        {
            float h = p.Kind == SmashKind.Lamp ? Mathf.Round((p.Height > 0f ? p.Height : (float)spec.Height) * 10f) / 10f : 0f;
            float arm = p.Kind == SmashKind.Lamp ? Mathf.Round(p.Arm * 10f) / 10f : 0f;
            string key = SmashKinds.Name(p.Kind) + (p.Kind == SmashKind.Lamp ? h + "/" + arm : "");
            if (pieceMeshes.TryGetValue(key, out var mesh) && mesh != null) return mesh;
            var kit = new KitMesh();
            var o = Vector3.zero;
            switch (p.Kind)
            {
                case SmashKind.Lamp:
                    // the kit's lamp (StreetKit.StreetFurniture) with its arm along +z; the lens dark, its light is out
                    kit.Cylinder(o, 0.09f, 0.06f, h + 0.15f, 8, Steel, Vector4.zero, SteelColour);
                    kit.Box(new Vector3(0f, h + 0.12f, arm / 2f), new Vector3(0.07f, 0.07f, Mathf.Max(0.05f, arm)), 0f, 0f, Steel, Vector4.zero, SteelColour);
                    kit.Box(new Vector3(0f, h + 0.05f, arm), new Vector3(0.3f, 0.12f, 0.6f), 0f, 0f, Steel, Vector4.zero, SteelColour);
                    kit.Box(new Vector3(0f, h - 0.02f, arm), new Vector3(0.24f, 0.02f, 0.5f), 0f, 0f, Paint, Vector4.zero, new Color(0.5f, 0.45f, 0.38f));
                    break;
                case SmashKind.Hydrant:
                    kit.Cylinder(o, 0.14f, 0.12f, 0.62f, 8, Paint, Vector4.zero, HydrantColour);
                    kit.Box(new Vector3(0f, 0.42f, 0f), new Vector3(0.42f, 0.1f, 0.1f), 0f, 0f, Paint, Vector4.zero, HydrantColour);
                    break;
                case SmashKind.Bin:
                    kit.Box(new Vector3(0f, 0.48f, 0f), new Vector3(0.55f, 0.96f, 0.55f), 0f, 0f, Paint, Vector4.zero, BinColour);
                    break;
                case SmashKind.Bench:
                    kit.Box(new Vector3(0f, 0.44f, 0f), new Vector3(1.8f, 0.06f, 0.46f), 0f, 0f, Paint, Vector4.zero, WoodColour);
                    kit.Box(new Vector3(0f, 0.7f, -0.22f), new Vector3(1.8f, 0.4f, 0.05f), 0f, 0f, Paint, Vector4.zero, WoodColour);
                    kit.Box(new Vector3(-0.8f, 0.21f, 0f), new Vector3(0.06f, 0.42f, 0.44f), 0f, 0f, Steel, Vector4.zero, SteelColour);
                    kit.Box(new Vector3(0.8f, 0.21f, 0f), new Vector3(0.06f, 0.42f, 0.44f), 0f, 0f, Steel, Vector4.zero, SteelColour);
                    break;
                case SmashKind.Sign:
                    kit.Cylinder(o, 0.04f, 0.04f, 2.4f, 6, Steel, Vector4.zero, SteelColour);
                    kit.Box(new Vector3(0f, 2.15f, 0.05f), new Vector3(0.6f, 0.45f, 0.03f), 0f, 0f, Paint, Vector4.zero, new Color(0.55f, 0.55f, 0.5f));
                    break;
            }
            // the kit mirrors x (browser frame): every piece here is symmetric across x, so it stands as built
            mesh = kit.Build("prop piece " + key);
            pieceMeshes[key] = mesh;
            return mesh;
        }

        PhysicsMaterial pieceSurface;

        void DestroyVisuals()
        {
            foreach (var m in pieceMeshes.Values) if (m != null) Destroy(m);
            pieceMeshes.Clear();
            if (fallbackMaterial != null) Destroy(fallbackMaterial);
            if (pieceSurface != null) Destroy(pieceSurface);
            pieceSurface = null;
            DestroyJetAssets();
        }
    }
}
