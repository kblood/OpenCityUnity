using System;
using System.Collections.Generic;
using GameSystems.Weapons;
using OpenCity.Player;
using OpenCity.Tiers;
using UnityEngine;
using UnityEngine.InputSystem;

namespace OpenCity.Weapons
{
    /// <summary>The weapons the game ships (tools/weapons/import-weapons.mjs): the GameSystems manifest subset and the LOD0 models.</summary>
    public static class WeaponCatalog
    {
        public const string DataResource = "WeaponData/weapons", ModelFolder = "WeaponModels/";
        /// <summary>Slots 1, 2, 3: pistol, shotgun, rifle (BACKLOG 5; the other weapons of the catalog later).</summary>
        public static readonly string[] Slots = { "kestrel", "brant", "corvid" };

        static WeaponManifest manifest;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => manifest = null;

        /// <summary>The manifest, or null when the build lacks it.</summary>
        public static WeaponManifest Manifest
        {
            get
            {
                if (manifest != null) return manifest;
                var text = Resources.Load<TextAsset>(DataResource);
                if (text != null) manifest = WeaponManifest.Parse(text.text);
                return manifest;
            }
        }

        public static GameObject Model(string id) => Resources.Load<GameObject>(ModelFolder + id);

        /// <summary>A point of the weapon frame (glTF, +X right) in the imported model's frame (GlbImporter mirrors x).</summary>
        public static Vector3 ToUnity(WeaponPoint p) => new Vector3(-(float)p.X, (float)p.Y, (float)p.Z);
    }

    /// <summary>
    /// Lane aim-weapons (BACKLOG 4 and 5): the player's guns and the over-the-shoulder aim, GTA style. Holstered at the start.
    /// Keys 1, 2, 3 draw the pistol (Kestrel Service), the shotgun (Brant Pump) and the rifle (Corvid AR), pressed again they
    /// holster; the mouse wheel (down next, up previous) and the d-pad (right next, left previous) step round holstered and the
    /// three. Right mouse or the left trigger aims (with empty hands it draws the weapon last held): the camera blends into the
    /// aim framing (PlayerCamera.aimWeight, eased by GameSystems.Weapons.AimState over the weapon's aim time), the body turns
    /// with the camera and walks, the right arm reaches along the aim line (LimbIK) and the left hand takes the support grip.
    /// Q or R3 swaps the shoulder. Left click or the right trigger fires (PlayerFiring.cs), R or the pad's X while aiming
    /// reloads. Not on foot (in or on a vehicle, getting in or out) there is no aim, no firing and no switching, and the weapon
    /// is out of sight.
    /// The model is the weapon's export/weapons GLB, its grip_primary socket in the right palm: low at the side from the hand
    /// bone's forearm (muzzle forward), along the aim line aimed. Poses and IK proper are BACKLOG 7.
    /// </summary>
    [DefaultExecutionOrder(500)] // after the Animator and FootIK (0) wrote the bones, before the cameras (1000+)
    public sealed partial class PlayerWeapons : MonoBehaviour
    {
        /// <summary>Aim ramps: never quicker than this in (s; the camera moves 2 m), and the ramp out.</summary>
        public const float MinAimSeconds = 0.22f, AimOutSeconds = 0.3f;
        /// <summary>The palm centre ahead of the wrist along the forearm (m).</summary>
        public const float PalmAhead = 0.075f;
        /// <summary>How far the crosshair's aim ray looks for a surface (m).</summary>
        public const float AimReach = 250f;

        public PlayerMotor motor;
        public PlayerCamera follow;
        /// <summary>Read the keyboard, mouse and pad (with the motor's own readDevices); false: a test sets <see cref="AimHeld"/>.</summary>
        public bool readDevices = true;
        /// <summary>The session's say on whether the player is on foot (no car or bike entry under way); null: the motor alone decides.</summary>
        public Func<bool> OnFoot;

        /// <summary>The aim button is held (read from the devices, or set by a test).</summary>
        public bool AimHeld { get; set; }
        public WeaponSlots Slots { get; private set; }
        public readonly AimState Aim = new AimState();
        public WeaponManifest Manifest { get; private set; }
        /// <summary>The weapon in hand, null when holstered.</summary>
        public WeaponInfo Current => Slots == null ? null : Manifest?.Get(Slots.Current);
        /// <summary>The weapon's model is shown this frame.</summary>
        public bool Shown { get; private set; }
        public GameObject ShownModel => Shown && Current != null && held.TryGetValue(Current.Id, out var h) ? h.Root : null;
        public int DryClicks { get; private set; }
        /// <summary>Where the screen centre's ray meets the world (aimed), engine frame.</summary>
        public Vector3 AimPoint { get; private set; }
        public string Problem { get; private set; }
        public bool IsOnFoot => CheckOnFoot();

        sealed class Held
        {
            public GameObject Root;
            public Vector3 Grip, Support, Muzzle;
            public bool HasSupport, TwoHanded;
        }

        readonly Dictionary<string, Held> held = new Dictionary<string, Held>();
        Animator anim;
        LimbIK rightArm, leftArm;
        Transform rightUpper, rightLower, rightHand, leftLower;
        AudioSource click;
        bool wasAimHeld;

        /// <summary>Adds the weapons to <paramref name="motor"/>'s player; null (and a warning) when the build lacks the catalog.</summary>
        public static PlayerWeapons Install(PlayerMotor motor, PlayerCamera follow, Func<bool> onFoot = null)
        {
            var w = motor.gameObject.AddComponent<PlayerWeapons>();
            w.motor = motor;
            w.follow = follow;
            w.OnFoot = onFoot;
            w.Init();
            if (w.Problem == null) return w;
            Debug.LogWarning("[weapons] " + w.Problem);
            Destroy(w);
            return null;
        }

        void Awake()
        {
            if (motor == null) motor = GetComponent<PlayerMotor>();
        }

        void Init()
        {
            if (Slots != null) return;
            Manifest = WeaponCatalog.Manifest;
            if (Manifest == null) { Problem = $"no Resources/{WeaponCatalog.DataResource} in the build"; return; }
            foreach (string id in WeaponCatalog.Slots)
                if (!Manifest.Has(id)) { Problem = $"the weapon catalog lacks {id}"; return; }
            Slots = new WeaponSlots(WeaponCatalog.Slots);
            anim = motor != null ? motor.Animator : GetComponentInChildren<Animator>();
            if (anim != null && anim.isHuman)
            {
                rightArm = LimbIK.RightArm(anim);
                leftArm = LimbIK.LeftArm(anim);
                rightUpper = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
                rightLower = anim.GetBoneTransform(HumanBodyBones.RightLowerArm);
                rightHand = anim.GetBoneTransform(HumanBodyBones.RightHand);
                leftLower = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            }
            click = gameObject.AddComponent<AudioSource>();
            click.playOnAwake = false;
            click.spatialBlend = 0.7f;
            click.volume = 0.55f;
            click.clip = DryClickClip();
        }

        void Start() => Init();

        bool CheckOnFoot()
        {
            if (motor == null || !motor.enabled || motor.Controller == null || !motor.Controller.enabled) return false;
            if (follow != null && (!follow.enabled || follow.followPoint != null)) return false;
            return OnFoot == null || OnFoot();
        }

        void Update()
        {
            if (Slots == null) return;
            bool onFoot = CheckOnFoot();
            bool read = readDevices && motor != null && motor.readDevices && Time.timeScale > 0f;
            bool trigger = false, swap = false, reload = false;
            if (read)
            {
                var kb = Keyboard.current;
                var mouse = Mouse.current;
                var pad = Gamepad.current;
                bool aim = false;
                int step = 0;
                if (kb != null)
                {
                    if (onFoot)
                    {
                        if (kb.digit1Key.wasPressedThisFrame) Slots.Press(1);
                        if (kb.digit2Key.wasPressedThisFrame) Slots.Press(2);
                        if (kb.digit3Key.wasPressedThisFrame) Slots.Press(3);
                    }
                    swap |= kb.qKey.wasPressedThisFrame;
                    reload |= kb.rKey.wasPressedThisFrame;
                }
                bool fireHeld = false;
                if (mouse != null)
                {
                    aim |= mouse.rightButton.isPressed;
                    trigger |= mouse.leftButton.wasPressedThisFrame;
                    fireHeld |= mouse.leftButton.isPressed;
                    float scroll = mouse.scroll.ReadValue().y;
                    if (scroll < 0f) step = 1;
                    else if (scroll > 0f) step = -1;
                }
                if (pad != null)
                {
                    aim |= pad.leftTrigger.ReadValue() > 0.4f;
                    trigger |= pad.rightTrigger.wasPressedThisFrame;
                    fireHeld |= pad.rightTrigger.ReadValue() > 0.4f;
                    reload |= aim && pad.buttonWest.wasPressedThisFrame; // X is the car door unless aiming
                    swap |= pad.rightStickButton.wasPressedThisFrame;
                    if (pad.dpad.right.wasPressedThisFrame) step = 1;
                    else if (pad.dpad.left.wasPressedThisFrame) step = -1;
                }
                if (onFoot && step != 0) Slots.Step(step);
                AimHeld = aim;
                TriggerHeld = fireHeld;
            }
            if (onFoot && AimHeld && !wasAimHeld && Slots.Holstered) Slots.DrawLast();
            wasAimHeld = AimHeld;

            var info = Current;
            float dt = Time.deltaTime;
            Clock += dt;
            TriggerInput(onFoot, trigger, reload);
            if (!onFoot) Aim.Cancel();
            else
            {
                float aimIn = Mathf.Max(MinAimSeconds, info != null ? (float)info.AimTime : 0f);
                Aim.Update(dt, AimHeld || Raised, info != null, aimIn, AimOutSeconds);
                if (swap && info != null) Aim.SwapShoulder();
                if (trigger && info != null && info.Fire == null) DryClick();
            }
            UpdateFiring(onFoot, dt);
            float w = (float)Aim.Weight;
            if (follow != null)
            {
                follow.aimWeight = w;
                follow.aimSide = (float)Aim.Side;
            }
            if (motor != null)
            {
                motor.aimFacing = onFoot && (Aim.Aiming || w > 0.5f);
                motor.aimSpeedCap = PlayerInputReader.JogSpeed * (info != null ? Mathf.Clamp((float)info.MoveSpeed, 0.5f, 1f) : 1f);
                motor.pitchMin = Mathf.Lerp(PlayerMotor.PitchMin, PlayerMotor.AimPitchMin, w);
            }
        }

        /// <summary>An empty trigger (or a weapon that does not fire): a dry click.</summary>
        public void DryClick()
        {
            if (Current == null) return;
            DryClicks++;
            if (click != null && click.clip != null) click.PlayOneShot(click.clip);
        }

        void LateUpdate()
        {
            if (Slots == null) return;
            var info = Current;
            // in hand where the player has his body to himself: on foot, or walking up to a car (the motor runs)
            bool show = info != null && motor != null && motor.enabled && rightHand != null && rightLower != null;
            Held h = show ? Get(info) : null;
            show &= h != null;
            foreach (var kv in held) if (kv.Value != null && kv.Value.Root.activeSelf != (show && kv.Value == h)) kv.Value.Root.SetActive(show && kv.Value == h);
            Shown = show;
            if (!show) return;

            float w = (float)Aim.Weight;
            Vector3 aimDir = Vector3.zero;
            if (w > 0f && follow != null)
            {
                Transform eye = follow.transform;
                AimPoint = Physics.Raycast(eye.position, eye.forward, out var hit, AimReach, ~(1 << 2), QueryTriggerInteraction.Ignore)
                    ? hit.point : eye.position + eye.forward * AimReach;
                if (rightArm != null) ReachAlong(h, w);
            }

            // the weapon in the right palm: low at the side, the muzzle forward, square to the forearm; aimed, along the aim line
            Vector3 forearm = rightHand.position - rightLower.position;
            Vector3 f = forearm.sqrMagnitude > 1e-8f ? forearm.normalized : Vector3.down;
            Vector3 palm = rightHand.position + f * PalmAhead;
            Vector3 hipBarrel = Vector3.ProjectOnPlane(motor.transform.forward, f);
            hipBarrel = hipBarrel.sqrMagnitude > 1e-6f ? hipBarrel.normalized : motor.transform.forward;
            Vector3 barrel = hipBarrel, up = -f;
            if (w > 0f)
            {
                aimDir = AimPoint - palm;
                aimDir = aimDir.sqrMagnitude > 1e-6f ? aimDir.normalized : motor.transform.forward;
                Vector3 aimUp = Vector3.ProjectOnPlane(Vector3.up, aimDir);
                aimUp = aimUp.sqrMagnitude > 1e-6f ? aimUp.normalized : Vector3.up;
                barrel = Vector3.Slerp(hipBarrel, aimDir, w);
                up = Vector3.Slerp(-f, aimUp, w);
            }
            Quaternion rot = Quaternion.LookRotation(-barrel, up); // the muzzle is the model's -Z
            h.Root.transform.SetPositionAndRotation(palm - rot * h.Grip + VisualKick(barrel, Time.deltaTime), rot);

            // the support hand on the fore grip (two-handed) or wrapped round the grip hand (pistols)
            if (w > 0f && leftArm != null && h.HasSupport)
            {
                Vector3 support = h.Root.transform.TransformPoint(h.Support);
                Vector3 pole = (leftLower != null ? leftLower.position : support) + Vector3.down * 0.3f - motor.transform.right * 0.15f;
                leftArm.Solve(support - (support - leftArm.Lower.position).normalized * PalmAhead, w, pole);
            }
        }

        /// <summary>The right arm along the aim line: a pistol at arm's length, a long gun's grip hand under the shoulder it is set into.</summary>
        void ReachAlong(Held h, float w)
        {
            Vector3 shoulder = rightUpper.position;
            Vector3 dir = AimPoint - shoulder;
            dir = dir.sqrMagnitude > 1e-6f ? dir.normalized : motor.transform.forward;
            Vector3 side = motor.transform.right;
            float reach = Vector3.Distance(rightUpper.position, rightLower.position) + Vector3.Distance(rightLower.position, rightHand.position);
            Vector3 target = h.TwoHanded
                ? shoulder + dir * 0.3f + Vector3.down * 0.05f - side * 0.05f
                : shoulder + dir * reach * 0.9f - side * 0.06f;
            Vector3 pole = rightLower.position + Vector3.down * 0.3f + side * (h.TwoHanded ? 0.25f : 0.1f);
            Quaternion wrist = Quaternion.Inverse(rightLower.rotation) * rightHand.rotation;
            rightArm.Solve(target - dir * PalmAhead, w, pole);
            rightHand.rotation = rightLower.rotation * wrist; // the wrist keeps its animated bend against the forearm
        }

        Held Get(WeaponInfo info)
        {
            if (held.TryGetValue(info.Id, out var h)) return h;
            var prefab = WeaponCatalog.Model(info.Id);
            if (prefab == null)
            {
                Debug.LogWarning($"[weapons] no Resources/{WeaponCatalog.ModelFolder}{info.Id} model");
                held[info.Id] = null;
                return null;
            }
            var root = Instantiate(prefab, transform);
            root.name = "Weapon " + info.Id;
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = gameObject.layer;
            foreach (var c in root.GetComponentsInChildren<Collider>(true)) Destroy(c);
            RenderLayers.Add(root, RenderLayers.Characters);
            h = new Held { Root = root, TwoHanded = info.Class != "pistol" && info.Class != "revolver" };
            if (info.TryAnchor("grip_primary", out var g)) h.Grip = WeaponCatalog.ToUnity(g);
            if (info.TryAnchor("grip_support", out var s)) { h.Support = WeaponCatalog.ToUnity(s); h.HasSupport = true; }
            if (info.TryAnchor("muzzle", out var m)) h.Muzzle = WeaponCatalog.ToUnity(m);
            held[info.Id] = h;
            return h;
        }

        /// <summary>A dry trigger: a 40 ms click (a sharp noise tick and a short metal ping), made here (CC0, no recording).</summary>
        static AudioClip DryClickClip()
        {
            const int rate = 44100;
            int n = rate * 40 / 1000;
            var data = new float[n];
            var rng = new System.Random(7);
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)rate;
                float noise = (float)(rng.NextDouble() * 2 - 1) * Mathf.Exp(-t / 0.0025f);
                float ping = Mathf.Sin(2f * Mathf.PI * 2900f * t) * Mathf.Exp(-t / 0.008f) * 0.35f;
                data[i] = (noise * 0.8f + ping) * 0.8f;
            }
            var clip = AudioClip.Create("dry-click", n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        void OnDisable()
        {
            if (follow != null) follow.aimWeight = 0f;
            if (motor != null)
            {
                motor.aimFacing = false;
                motor.pitchMin = PlayerMotor.PitchMin;
            }
        }

        void OnDestroy()
        {
            foreach (var h in held.Values) if (h != null && h.Root != null) Destroy(h.Root);
        }
    }
}
