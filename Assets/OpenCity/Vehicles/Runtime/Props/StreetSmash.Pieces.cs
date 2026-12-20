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
            public readonly HashSet<int> Ignored = new HashSet<int>();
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
            IgnoreCars(piece);
        }

        /// <summary>The loose pieces never touch a player car: they would push it and lift its wheels (and count as its crashes).</summary>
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
                foreach (var cc in carColliders)
                    foreach (var pc in mine)
                        if (cc != null && pc != null) Physics.IgnoreCollision(cc, pc, true);
            }
        }

        readonly Collider[] pieceColliders = new Collider[2];
        readonly List<Collider> carColliders = new List<Collider>();

        void UpdatePieces(float dt)
        {
            if (ledger == null) return;
            for (int i = 0; i < pieces.Length; i++)
            {
                if (ledger.State(i) != PieceState.Live) continue;
                var piece = pieces[i];
                if (piece == null || piece.Go == null) { ledger.Free(i); continue; }
                if (Time.frameCount % 15 == i % 15) IgnoreCars(piece); // a car that joined since
                var body = piece.Body;
                if (!body.isKinematic) KeepOffCars(piece);
                piece.Still = SmashRules.StillFor(piece.Still, body.linearVelocity.magnitude, body.angularVelocity.magnitude, dt);
                if (SmashRules.Settled(piece.Still, Time.time - piece.Born) || body.position.y < -50f) Freeze(i);
            }
        }

        /// <summary>
        /// A loose piece ignores the player cars' colliders (it would count as their crash and lift their wheels), so a car that
        /// drives on into a falling pole would pass through it: the piece alone is moved out of the car's body and carried at the
        /// car's speed along the way out, so it rests on the bonnet or slides off it, and the car feels nothing.
        /// </summary>
        void KeepOffCars(Piece piece)
        {
            Collider mine = piece.Capsule.enabled ? piece.Capsule : piece.Box;
            var body = piece.Body;
            var cars = PlayerCar.Active;
            for (int c = 0; c < cars.Count; c++)
            {
                var car = cars[c];
                if (car == null || car.Model == null || car.Rig == null || car.Rig.Body == null) continue;
                if ((car.Model.position - body.position).sqrMagnitude > 12f * 12f) continue;
                car.GetComponentsInChildren(false, carColliders);
                Vector3 carV = car.Rig.Body.linearVelocity;
                for (int k = 0; k < carColliders.Count; k++)
                {
                    var cc = carColliders[k];
                    if (cc == null || !cc.enabled || cc.isTrigger) continue;
                    var ct = cc.transform;
                    if (!Physics.ComputePenetration(mine, body.position, body.rotation, cc, ct.position, ct.rotation, out Vector3 dir, out float depth)) continue;
                    body.position += dir * (depth + 0.005f);
                    piece.Go.transform.position = body.position;
                    // no speed into the car: at least the car's own along the way out
                    Vector3 v = body.linearVelocity;
                    float along = Vector3.Dot(v, dir), floor = Mathf.Max(0f, Vector3.Dot(carV, dir));
                    if (along < floor) body.linearVelocity = v + dir * (floor - along);
                }
            }
        }

        /// <summary>The piece in <paramref name="slot"/> stops moving where it lies (it still shows, a walkers' and traffic obstacle).</summary>
        void Freeze(int slot)
        {
            if (ledger != null && slot < ledger.Pieces) ledger.Rest(slot);
            var piece = slot < pieces.Length ? pieces[slot] : null;
            if (piece == null || piece.Body == null) return;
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
