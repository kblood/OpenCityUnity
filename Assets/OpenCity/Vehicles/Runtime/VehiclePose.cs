using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace OpenCity.Vehicles
{
    /// <summary>
    /// The vehicle takes' bone rotations (lane U5e): Resources/player-vehicles-pose.bytes, written next to player-vehicles.json by
    /// tools/character/vehicle-clearance (layout in bake-vehicle-clips.mjs poseFile). Quaternions in Unity's axes: how far each bone has turned
    /// from its rest against the keyed bone above it.
    /// </summary>
    public sealed class VehiclePoseData
    {
        public const string Resource = "player-vehicles-pose";

        public sealed class Take
        {
            public string Name;
            public int Frames;
            /// <summary>frames x joints x 4, quaternion * 32767.</summary>
            public short[] Q;
        }

        public int Fps { get; private set; }
        public string[] Joints { get; private set; }
        readonly Dictionary<string, Take> takes = new Dictionary<string, Take>();
        static VehiclePoseData loaded;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => loaded = null;

        public IEnumerable<Take> Takes => takes.Values;
        public Take Get(string take) => take != null && takes.TryGetValue(take, out var t) ? t : null;

        /// <summary>The shipped file, or null (with a warning) when the build has none.</summary>
        public static VehiclePoseData Load()
        {
            if (loaded != null) return loaded;
            var asset = Resources.Load<TextAsset>(Resource);
            if (asset == null) { Debug.LogWarning($"VehiclePose: no Resources/{Resource}.bytes (tools/character/bake-vehicle-clips.mjs)"); return null; }
            loaded = Parse(asset.bytes);
            return loaded;
        }

        public static VehiclePoseData Parse(byte[] b)
        {
            int at = 0;
            int U16() { int v = b[at] | b[at + 1] << 8; at += 2; return v; }
            string Text() { int n = b[at++]; string s = Encoding.ASCII.GetString(b, at, n); at += n; return s; }
            if (b.Length < 12 || Encoding.ASCII.GetString(b, 0, 4) != "OCVP") throw new ArgumentException("vehicle pose file: not an OCVP file");
            at = 4;
            int version = U16();
            if (version != 1) throw new ArgumentException($"vehicle pose file: version {version} (want 1)");
            var data = new VehiclePoseData { Fps = U16() };
            data.Joints = new string[U16()];
            int count = U16();
            for (int i = 0; i < data.Joints.Length; i++) data.Joints[i] = Text();
            for (int i = 0; i < count; i++)
            {
                var take = new Take { Name = Text() };
                take.Frames = U16() | U16() << 16;
                take.Q = new short[take.Frames * data.Joints.Length * 4];
                Buffer.BlockCopy(b, at, take.Q, 0, take.Q.Length * 2); // little-endian, as every platform we build for
                at += take.Q.Length * 2;
                data.takes[take.Name] = take;
            }
            return data;
        }
    }

    /// <summary>
    /// Plays the vehicle takes on the player's skeleton (lane U5e), our own player instead of Humanoid clips: the bones get the
    /// browser's baked pose as it is. Mecanim's Humanoid path put the seated feet up to 17 cm, the knees 7 cm and the hips 5 cm
    /// from the same bake, which no contact with a car survives. Call <see cref="Apply"/> in LateUpdate, after the Animator (which
    /// keeps idling underneath and is what the pose fades from and to), before the hand IK.
    /// A bone's local rotation is inv(rest parent) * E * rest, E from the file, so only the rest pose must match the baked
    /// skeleton, not the bones' own axes. The rest pose is read from the skinned meshes' bind poses: the prefab's transforms hold
    /// a posed body (the upper arms 35 degrees off). The hips' place comes from the sidecar's hips track, over the player root.
    /// </summary>
    public sealed class VehiclePose
    {
        readonly VehiclePoseData data;
        readonly Transform root, hips;
        readonly Transform[] bones;
        readonly Quaternion[] pre, post, rest;
        readonly bool[] animated, arm;
        readonly Quaternion[] held;
        Vector3 heldHips;

        /// <summary>Every joint of the file was found on the skeleton.</summary>
        public bool Ready { get; }
        public string Problem { get; }
        public int Bones => bones.Length;

        /// <param name="root">The player root (the feet point the sidecar root track places).</param>
        public VehiclePose(Animator animator, Transform root, VehiclePoseData data = null)
        {
            this.root = root;
            this.data = data ??= VehiclePoseData.Load();
            int n = data?.Joints.Length ?? 0;
            bones = new Transform[n];
            pre = new Quaternion[n];
            post = new Quaternion[n];
            rest = new Quaternion[n];
            held = new Quaternion[n];
            animated = new bool[n];
            arm = new bool[n];
            if (data == null) { Problem = "no pose file"; return; }
            if (animator == null || root == null) { Problem = "no animator"; return; }
            hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            var human = new HashSet<Transform>();
            for (int b = 0; b < (int)HumanBodyBones.LastBone; b++)
            {
                var t = animator.GetBoneTransform((HumanBodyBones)b);
                if (t != null) human.Add(t);
            }
            var bind = BindPose(root, out var byName);
            for (int i = 0; i < n; i++)
            {
                string name = data.Joints[i];
                if (!byName.TryGetValue(name, out bones[i])) { Problem = $"no skinned bone {name}"; return; }
                var parent = bones[i].parent;
                post[i] = bind[bones[i]];
                // above the skeleton nothing is animated
                pre[i] = Quaternion.Inverse(bind.TryGetValue(parent, out var p) ? p : Quaternion.Inverse(root.rotation) * parent.rotation);
                rest[i] = pre[i] * post[i];
                animated[i] = human.Contains(bones[i]);
                arm[i] = IsArm(bones[i], animator.GetBoneTransform(HumanBodyBones.LeftUpperArm)) || IsArm(bones[i], animator.GetBoneTransform(HumanBodyBones.RightUpperArm));
            }
            Ready = hips != null;
            if (!Ready) Problem = "no hips";
        }

        static bool IsArm(Transform bone, Transform upper) => upper != null && bone.IsChildOf(upper);

        /// <summary>Every skinned bone's rotation in the bind pose, in <paramref name="root"/>'s frame.</summary>
        internal static Dictionary<Transform, Quaternion> BindPose(Transform root, out Dictionary<string, Transform> byName)
        {
            var rotations = new Dictionary<Transform, Quaternion>();
            byName = new Dictionary<string, Transform>();
            foreach (var skin in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (skin.sharedMesh == null) continue;
                var bindposes = skin.sharedMesh.bindposes;
                var skinBones = skin.bones;
                Quaternion mesh = Quaternion.Inverse(root.rotation) * skin.transform.rotation;
                for (int i = 0; i < skinBones.Length && i < bindposes.Length; i++)
                {
                    if (skinBones[i] == null || rotations.ContainsKey(skinBones[i])) continue;
                    rotations[skinBones[i]] = mesh * Quaternion.Inverse(bindposes[i].rotation);
                    byName[skinBones[i].name] = skinBones[i];
                }
            }
            return rotations;
        }

        public bool Has(VehicleClip clip) => Ready && clip != null && data.Get(clip.name) != null;

        /// <summary>Keeps the pose the bones show now (call it before the Animator writes the next one): what the first take fades
        /// from. The Animator's own lacks what the foot IK did to it, and the hips jumped up by their drop in one frame.</summary>
        public void Hold()
        {
            if (!Ready) return;
            for (int i = 0; i < bones.Length; i++) held[i] = bones[i].localRotation;
            heldHips = root.InverseTransformPoint(hips.position);
        }

        /// <summary>
        /// The pose of <paramref name="clip"/> at <paramref name="t"/>, mixed from <paramref name="from"/> at <paramref name="fromT"/>
        /// (null: none) by <paramref name="mix"/>, over the pose the bones have now by <paramref name="weight"/>
        /// (<paramref name="fromHeld"/>: over the one <see cref="Hold"/> kept).
        /// </summary>
        public void Apply(VehicleClip clip, float t, VehicleClip from, float fromT, float mix, float weight, bool fromHeld = false)
        {
            var a = Ready && clip != null ? data.Get(clip.name) : null;
            if (a == null || (weight <= 0f && !fromHeld)) return;
            var b = from != null && mix < 1f ? data.Get(from.name) : null;
            Cursor ca = At(clip, a, t), cb = b != null ? At(from, b, fromT) : default;
            for (int i = 0; i < bones.Length; i++)
            {
                Quaternion e = Sample(a, ca, i);
                if (b != null) e = Nlerp(Sample(b, cb, i), e, mix);
                Quaternion local = pre[i] * e * post[i];
                // a bone Mecanim does not write keeps last frame's value: it fades from its rest instead
                if (weight < 1f) local = Quaternion.Slerp(fromHeld ? held[i] : animated[i] ? bones[i].localRotation : rest[i], local, weight);
                bones[i].localRotation = local;
            }
            Vector3 p = HipsInRoot(clip, t);
            if (b != null) p = Vector3.Lerp(HipsInRoot(from, fromT), p, mix);
            Vector3 world = root.TransformPoint(p);
            hips.position = weight < 1f ? Vector3.Lerp(fromHeld ? root.TransformPoint(heldHips) : hips.position, world, weight) : world;
        }

        /// <summary>The arms and hands alone as <paramref name="clip"/> has them at <paramref name="t"/>, over the pose the bones have
        /// now by <paramref name="weight"/> (the last steps to a car: arms that do not swing into it).</summary>
        public void ApplyArms(VehicleClip clip, float t, float weight)
        {
            var a = Ready && clip != null ? data.Get(clip.name) : null;
            if (a == null || weight <= 0f) return;
            Cursor c = At(clip, a, t);
            for (int i = 0; i < bones.Length; i++)
                if (arm[i]) bones[i].localRotation = Quaternion.Slerp(animated[i] ? bones[i].localRotation : rest[i], pre[i] * Sample(a, c, i) * post[i], weight);
        }

        /// <summary>The fade back to the Animator is over: the bones it does not write return to rest.</summary>
        public void Release()
        {
            if (!Ready) return;
            for (int i = 0; i < bones.Length; i++) if (!animated[i]) bones[i].localRotation = rest[i];
        }

        /// <summary>The hips over the take's own root (Unity axes).</summary>
        static Vector3 HipsInRoot(VehicleClip clip, float t)
        {
            clip.Root(t, out Vector3 js, out float yaw);
            return Quaternion.Inverse(CarFrame.YawRotation(yaw)) * (CarFrame.Point(clip.Vec3(clip.hips, t)) - CarFrame.Point(js));
        }

        struct Cursor { public int A, B; public float W; }

        Cursor At(VehicleClip clip, VehiclePoseData.Take take, float t)
        {
            clip.Frame(t, out int i0, out int i1, out float w);
            int stride = data.Joints.Length * 4;
            return new Cursor { A = Mathf.Min(i0, take.Frames - 1) * stride, B = Mathf.Min(i1, take.Frames - 1) * stride, W = w };
        }

        static Quaternion Sample(VehiclePoseData.Take take, Cursor c, int joint)
        {
            int a = c.A + joint * 4, b = c.B + joint * 4;
            var q = take.Q;
            return Nlerp(new Quaternion(q[a], q[a + 1], q[a + 2], q[a + 3]), new Quaternion(q[b], q[b + 1], q[b + 2], q[b + 3]), c.W);
        }

        static Quaternion Nlerp(Quaternion a, Quaternion b, float w)
        {
            float s = a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w < 0f ? -w : w, k = 1f - w;
            float x = a.x * k + b.x * s, y = a.y * k + b.y * s, z = a.z * k + b.z * s, v = a.w * k + b.w * s;
            float l = 1f / Mathf.Sqrt(x * x + y * y + z * z + v * v);
            return new Quaternion(x * l, y * l, z * l, v * l);
        }
    }
}
