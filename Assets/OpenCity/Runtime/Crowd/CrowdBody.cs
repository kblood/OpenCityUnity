using System.Collections.Generic;
using GameSystems.Crowd;
using OpenCity.Player;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Crowd
{
    /// <summary>
    /// A crowd walker drawn as a rig (the near and mid bands): the CharacterCreator body with the player's locomotion controller,
    /// put where the crowd simulation presents the walker each frame. Near rigs plant their feet with the player's
    /// <see cref="FootIK"/> (which reads this body as its <see cref="ILocomotionBody"/>); mid rigs drop the IK, the face and mouth
    /// meshes, animate only while on screen and draw a coarser mesh level. The Animator plays the gait at the walker's ground
    /// speed through the gait table's rate, so the stride covers the ground walked (as the player's does).
    /// A look recolours the rig's own material instances (skin, hair and brows, top, bottom, shoes), as the browser's
    /// dress.js sets material colours: no property blocks, so the rigs stay on the SRP Batcher.
    /// </summary>
    public sealed class CrowdBody : MonoBehaviour, ILocomotionBody
    {
        static readonly int SpeedId = Animator.StringToHash("Speed"), RateId = Animator.StringToHash("LocoRate"), GroundedId = Animator.StringToHash("Grounded");
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        public const int NearBand = 0, MidBand = 1;
        /// <summary>The Mesh LOD level mid rigs draw (each level about half the triangles of the one before).</summary>
        public const int MidMeshLod = 2;

        public GaitTable gaits = new GaitTable();
        public Animator Animator { get; private set; }
        public FootIK Feet { get; private set; }
        public int Slot { get; private set; } = -1;
        public int Generation { get; private set; } = -1;
        /// <summary>0 near (IK), 1 mid (no IK, coarser), -1 unbound.</summary>
        public int Band { get; private set; } = -1;
        public bool Bound => Slot >= 0;
        /// <summary>Frame the rig was last driven (the director frees rigs it did not drive).</summary>
        public int DrivenFrame { get; private set; } = -1;

        public bool Grounded => true;
        public float PlanarSpeed { get; private set; }
        public bool TurningInPlace => false;
        public float Yaw { get; private set; }
        public Vector3 WalkVelocity { get; private set; }
        public float AnimSpeed { get; private set; }
        public float LocoRate { get; private set; } = 1f;
        public GaitTable Gaits => gaits;
        public StairSense Stairs { get; } = new StairSense();
        public float StairWeight => 0f;

        Renderer[] renderers;
        SkinnedMeshRenderer[] skins;
        readonly List<Renderer> faceParts = new List<Renderer>();
        readonly List<(Material material, string part)> tinted = new List<(Material, string)>();
        Vector3 lastPosition;
        bool midShadows;

        /// <summary>Takes the rig's parts and its own material instances. Call once, after the rig is made.</summary>
        public void Init(bool midCastsShadows)
        {
            midShadows = midCastsShadows;
            Animator = GetComponentInChildren<Animator>(true);
            Feet = GetComponentInChildren<FootIK>(true);
            renderers = GetComponentsInChildren<Renderer>(true);
            skins = GetComponentsInChildren<SkinnedMeshRenderer>(true);
            foreach (var r in renderers)
            {
                var mats = r.materials; // this rig's own instances
                foreach (var m in mats)
                {
                    string part = PartOf(m != null ? m.name : "");
                    if (part != null) tinted.Add((m, part));
                }
                if (IsFacePart(r.name, mats)) faceParts.Add(r);
                if (r is SkinnedMeshRenderer smr) smr.updateWhenOffscreen = false;
            }
            Unbind();
        }

        /// <summary>The look part a material of the body shows: skin, hair, top, bottom, shoes (null: left as it is).</summary>
        public static string PartOf(string material)
        {
            string m = material.Replace(" (Instance)", "").ToLowerInvariant();
            if (m.StartsWith("skin")) return "skin";
            if (m.StartsWith("hair") || m.StartsWith("eyebrow")) return "hair";
            if (m.Contains("jacket") || m.Contains("shirt") || m.Contains("hoodie") || m.Contains("dress") || m.Contains("coat")) return "top";
            if (m.Contains("jeans") || m.Contains("skirt") || m.Contains("shorts") || m.Contains("trousers")) return "bottom";
            if (m.Contains("boots") || m.Contains("shoes")) return "shoes";
            return null;
        }

        /// <summary>Eyes, brows, lashes, teeth and tongue: a few pixels past the near band (the browser's rig-lod.js NEAR_ONLY).</summary>
        static bool IsFacePart(string rendererName, Material[] mats)
        {
            string n = rendererName.ToLowerInvariant();
            if (n.StartsWith("eye") || n.StartsWith("teeth") || n.StartsWith("tongue")) return true;
            foreach (var m in mats)
            {
                string mn = m != null ? m.name.ToLowerInvariant() : "";
                if (mn.StartsWith("eye") || mn.StartsWith("iris") || mn.StartsWith("cornea") || mn.StartsWith("teeth") || mn.StartsWith("tongue")) return true;
            }
            return false;
        }

        /// <summary>Takes the walker of a slot. A new person (another slot or generation) starts with their feet where they stand.</summary>
        public void Bind(int slot, int generation, int band, Look look, Vector3 position, float yaw, float groundSpeed)
        {
            bool person = slot != Slot || generation != Generation;
            bool bandChanged = band != Band;
            Slot = slot;
            Generation = generation;
            if (person)
            {
                transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
                lastPosition = position;
                Yaw = yaw;
                PlanarSpeed = groundSpeed;
                WalkVelocity = Vector3.zero;
                ApplyLook(look);
            }
            if (bandChanged || person) SetBand(band, person);
        }

        void SetBand(int band, bool person)
        {
            int was = Band;
            Band = band;
            bool near = band == NearBand;
            foreach (var r in renderers) r.forceRenderingOff = false;
            foreach (var r in faceParts) r.forceRenderingOff = !near;
            var shadows = near || midShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            foreach (var r in renderers) r.shadowCastingMode = shadows;
            foreach (var s in skins)
            {
                s.quality = near ? SkinQuality.Auto : SkinQuality.Bone2;
                // Mid rigs draw a coarser Mesh LOD level (CrowdRigBuilder's levels; none on a mesh without them).
                if (s.sharedMesh != null && s.sharedMesh.lodCount > MidMeshLod) s.forceMeshLod = (short)(near ? -1 : MidMeshLod);
            }
            Animator.enabled = true;
            Animator.cullingMode = near ? AnimatorCullingMode.AlwaysAnimate : AnimatorCullingMode.CullUpdateTransforms;
            if (Feet != null)
            {
                // Leaving the near band ends the open contact windows where the last IK frame left them (logged, not dropped).
                if (!near && was == NearBand && Feet.enabled) Feet.FlushStances();
                Feet.enabled = near;
                if (near && (person || was != NearBand)) Feet.ResetFeet();
            }
        }

        /// <summary>Frees the rig: hidden, not animated, its feet forgotten.</summary>
        public void Unbind()
        {
            if (Feet != null && Feet.enabled && Band == NearBand) Feet.FlushStances();
            Slot = Generation = Band = -1;
            if (renderers != null) foreach (var r in renderers) r.forceRenderingOff = true;
            if (Animator != null) Animator.enabled = false;
            if (Feet != null) Feet.enabled = false;
        }

        /// <summary>Puts the body at this frame's presented position and heading and sets the gait from the ground speed.</summary>
        public void Drive(Vector3 position, float yaw, float groundSpeed, float dt)
        {
            DrivenFrame = Time.frameCount;
            Vector3 step = position - lastPosition;
            step.y = 0f;
            // The presented root glides straight between the simulation's samples; the gait follows the simulation's own ground
            // speed (steady) and the glide only gives the direction.
            float k = 1f - Mathf.Exp(-12f * dt);
            float speed = Mathf.Lerp(PlanarSpeed, groundSpeed, k);
            PlanarSpeed = speed;
            WalkVelocity = step.sqrMagnitude > 1e-8f ? step.normalized * speed : Vector3.zero;
            Yaw = Mathf.LerpAngle(Yaw, yaw, 1f - Mathf.Exp(-10f * dt));
            transform.SetPositionAndRotation(position, Quaternion.Euler(0f, Yaw, 0f));
            lastPosition = position;
            AnimSpeed = speed;
            LocoRate = gaits.Valid ? gaits.Rate(Mathf.Max(speed, 0.05f)) : 1f;
            Animator.SetFloat(SpeedId, AnimSpeed);
            Animator.SetFloat(RateId, LocoRate);
            Animator.SetBool(GroundedId, true);
        }

        /// <summary>The floating origin moved the world by <paramref name="delta"/>.</summary>
        public void Shift(Vector3 delta)
        {
            lastPosition += delta;
            if (Feet != null && Feet.isActiveAndEnabled) Feet.Shift(delta);
        }

        void ApplyLook(Look look)
        {
            if (look == null) return;
            var c = LookColors.Of(look);
            foreach (var (material, part) in tinted)
                material.SetColor(BaseColorId, part == "skin" ? c.Skin : part == "hair" ? c.Hair : part == "top" ? c.Top : part == "bottom" ? c.Bottom : c.Shoes);
        }
    }

    /// <summary>The five colours a crowd body shows for a look (sRGB), as the browser's dress.js sets them on its materials.</summary>
    public readonly struct LookColors
    {
        public readonly Color Skin, Hair, Top, Bottom, Shoes;

        LookColors(Color skin, Color hair, Color top, Color bottom, Color shoes) { Skin = skin; Hair = hair; Top = top; Bottom = bottom; Shoes = shoes; }

        /// <summary>0 skin, 1 hair, 2 top, 3 bottom, 4 shoes.</summary>
        public Color Part(int part) => part == 0 ? Skin : part == 1 ? Hair : part == 2 ? Top : part == 3 ? Bottom : Shoes;

        /// <summary>
        /// The stand-in body wears a jacket, jeans and boots: its jacket shows the look's outer garment (or its top), its jeans the
        /// look's bottom garment, its boots the look's shoes or boots.
        /// </summary>
        public static LookColors Of(Look look)
        {
            string top = null, bottom = null, shoes = null, outer = null;
            if (look.Outfit != null)
                foreach (var g in look.Outfit)
                {
                    switch (g)
                    {
                        case "jacket": case "trenchcoat": outer = g; break;
                        case "tshirt": case "shirt": case "hoodie": case "dress": top = g; break;
                        case "jeans": case "skirt": case "shorts": bottom = g; break;
                        case "shoes": case "boots": shoes = g; break;
                    }
                }
            return new LookColors(Hex(look.Skin, "#d2a083"), Hex(look.HairColor, "#2b1e16"),
                Hex(Primary(look, outer ?? top), "#5a4632"), Hex(Primary(look, bottom ?? (top == "dress" ? "dress" : null)), "#2c3f5c"),
                Hex(Primary(look, shoes), "#1c1b1b"));
        }

        static string Primary(Look look, string garment)
        {
            if (garment == null || look.Colors == null) return null;
            return look.Colors.TryGetValue(garment, out var c) ? c.primary : null;
        }

        public static Color Hex(string hex, string fallback)
        {
            if (hex != null && ColorUtility.TryParseHtmlString(hex, out Color c)) return c;
            ColorUtility.TryParseHtmlString(fallback, out Color f);
            return f;
        }
    }
}
