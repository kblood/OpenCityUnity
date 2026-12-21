using System;
using System.Collections.Generic;
using GameSystems.Bindings;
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
    /// is out of sight. The keys and buttons are the player's bindings (BACKLOG 76, <see cref="KeyBindings"/> on foot); the mouse
    /// wheel is read as it is.
    /// The model is the weapon's export/weapons GLB, held by its sockets (grip_primary in the right hand, grip_support in the
    /// left, the stock in the shoulder): the pose is PlayerWeaponPose.cs (lane weapon-hold, BACKLOG 7).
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
        /// <summary>True where pad d-pad right does something else on foot (a mission ring, a retry): then it does not step the gun
        /// (while the gun's step is bound to the mission's fixed d-pad right).</summary>
        public Func<bool> DpadRightTaken;

        /// <summary>The aim button is held (read from the devices, or set by a test).</summary>
        public bool AimHeld { get; set; }
        public WeaponSlots Slots { get; private set; }
        public readonly AimState Aim = new AimState();
        public WeaponManifest Manifest { get; private set; }
        /// <summary>The weapon in hand, null when holstered.</summary>
        public WeaponInfo Current => Slots == null ? null : Manifest?.Get(Slots.Current);
        /// <summary>The weapon's model is shown this frame.</summary>
        public bool Shown { get; private set; }
        public GameObject ShownModel => Shown && poseId != null && held.TryGetValue(poseId, out var h) && h != null ? h.Root : null;
        public int DryClicks { get; private set; }
        /// <summary>Where the screen centre's ray meets the world (aimed), engine frame.</summary>
        public Vector3 AimPoint { get; private set; }
        public string Problem { get; private set; }
        public bool IsOnFoot => CheckOnFoot();

        sealed class Held
        {
            public GameObject Root;
            public WeaponInfo Info;
            public PoseClass Cls;
            /// <summary>Sockets in the model's frame (PoseSockets, with the class's fallbacks).</summary>
            public Vector3 Grip, Support, Muzzle, Stock, SightRear, MagWell, Mechanism, Holster;
            /// <summary>The class's hand frames (F, D) on the grip and the support socket, in the model's frame.</summary>
            public Vector3 PF, PD, SF, SD;
            public bool HasSupport;
            public PoseRecoil Spring;
            /// <summary>The kick of the class's reference weapon: a weapon kicking harder springs further.</summary>
            public double KickRef;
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
                InitPose();
            }
            click = OpenCity.Audio.AudioMix.Route(gameObject.AddComponent<AudioSource>(), GameSystems.Soundscape.MixBus.Sfx);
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
                const BindingSide keys = BindingSide.Keys, padSide = BindingSide.Pad;
                var mouse = Mouse.current;
                var pad = Gamepad.current;
                bool aim = false;
                int step = 0;
                if (onFoot)
                {
                    if (KeyBindings.Pressed(Act.Pistol, Ctx.Foot)) Slots.Press(1);
                    if (KeyBindings.Pressed(Act.Shotgun, Ctx.Foot)) Slots.Press(2);
                    if (KeyBindings.Pressed(Act.Rifle, Ctx.Foot)) Slots.Press(3);
                }
                swap |= KeyBindings.PressedOn(keys, Act.Shoulder, Ctx.Foot);
                reload |= KeyBindings.PressedOn(keys, Act.Reload, Ctx.Foot);
                aim |= KeyBindings.HeldOn(keys, Act.Aim, Ctx.Foot);
                trigger |= KeyBindings.PressedOn(keys, Act.Fire, Ctx.Foot);
                bool fireHeld = KeyBindings.HeldOn(keys, Act.Fire, Ctx.Foot);
                if (mouse != null)
                {
                    float scroll = mouse.scroll.ReadValue().y;
                    if (scroll < 0f) step = 1;
                    else if (scroll > 0f) step = -1;
                }
                if (pad != null)
                {
                    aim |= PadRules.AimHeld(pad);
                    trigger |= KeyBindings.PressedOn(padSide, Act.Fire, Ctx.Foot);
                    fireHeld |= KeyBindings.ValueOn(padSide, Act.Fire, Ctx.Foot) > PadRules.TriggerHeld;
                    reload |= PadRules.ReloadX(pad); // X is the car door unless LT is held, then only the reload (PadRules)
                    swap |= KeyBindings.PressedOn(padSide, Act.Shoulder, Ctx.Foot);
                    // at a mission ring (or after a fail) d-pad right is the mission's, not the next gun (MissionHost.ClaimsDpadRight)
                    if (KeyBindings.PressedOn(padSide, Act.GunNext, Ctx.Foot)) { if (!MissionTakes(Act.GunNext)) step = 1; }
                    else if (KeyBindings.PressedOn(padSide, Act.GunPrev, Ctx.Foot)) { if (!MissionTakes(Act.GunPrev)) step = -1; }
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
            lateOnFoot = onFoot; // the trigger is pulled in LateUpdate, after the gun is placed (PlayerWeaponPose.cs)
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

        /// <summary>Whether the mission claims this frame's press of <paramref name="id"/>'s pad chord: it is the mission's fixed
        /// alternate (d-pad right) and <see cref="DpadRightTaken"/> says a ring or a retry is there.</summary>
        bool MissionTakes(string id)
        {
            var mission = KeyBindings.Set.Find(Act.Mission);
            if (mission == null || KeyBindings.Set.Get(id, BindingSide.Pad) != mission.Alternate(BindingSide.Pad)) return false;
            return DpadRightTaken?.Invoke() ?? false;
        }

        /// <summary>An empty trigger (or a weapon that does not fire): a dry click.</summary>
        public void DryClick()
        {
            if (Current == null) return;
            DryClicks++;
            if (click != null && click.clip != null) click.PlayOneShot(click.clip);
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
            var cls = PoseClass.For(info);
            var sockets = PoseSockets.Of(info, cls);
            Vector3 U(WeaponPoint p) => WeaponCatalog.ToUnity(p);
            h = new Held
            {
                Root = root, Info = info, Cls = cls,
                Grip = U(sockets.Grip), Muzzle = U(sockets.Muzzle), SightRear = U(sockets.SightRear), MagWell = U(sockets.MagWell),
                Mechanism = U(sockets.Mechanism), Holster = U(sockets.Holster),
                Stock = sockets.Stock.HasValue ? U(sockets.Stock.Value) : U(sockets.Grip) + Vector3.forward * 0.3f,
                HasSupport = sockets.Support.HasValue,
                Support = sockets.Support.HasValue ? U(sockets.Support.Value) : U(sockets.Grip),
                PF = U(cls.Primary.F), PD = U(cls.Primary.D), SF = U(cls.Support.F), SD = U(cls.Support.D),
                Spring = new PoseRecoil(cls.Recoil, (uint)(info.Id.GetHashCode() & 0x7fffffff) | 1u),
                KickRef = cls.Long ? 0.013 : 0.018,
            };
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
            ForgetPhone();
        }
    }
}
