using System;
using GameSystems.Reactions;
using OpenCity.Player;
using OpenCity.Weapons;
using UnityEngine;
using UnityEngine.UIElements;

namespace OpenCity.Session
{
    /// <summary>
    /// Lane street-reactions: the player gives up. The hands-up key (H, d-pad up; <see cref="Act.HandsUp"/>) on foot puts his gun away and
    /// both hands by his head; while they are up (<see cref="Up"/>) the police who have him hold their fire at any number of stars,
    /// walk up and cuff him (the kit's OfficerSense.Surrendering). The key again, moving off, drawing a gun, being knocked down or
    /// getting into anything takes them down. A line at the bottom of the screen says what is going on.
    /// </summary>
    [DefaultExecutionOrder(520)] // after the guns' arms (500), before the cuffs' (550)
    public sealed class HandsUp : MonoBehaviour
    {
        /// <summary>The hands' way up and down (s), and how long the walk he was in may run out before it counts as moving off (s).</summary>
        public const float UpSeconds = 0.35f, DownSeconds = 0.25f, MoveGrace = 0.5f;
        /// <summary>An officer this near (m) with his gun out brings up the hint.</summary>
        public const float HintWithin = 25f;

        public PlayerMotor Motor;
        public PlayerWeapons Weapons;
        /// <summary>He can put his hands up now: on foot in play, on his feet, controls his own.</summary>
        public Func<bool> CanGiveUp = () => true;
        /// <summary>An armed officer stands near with his eyes on him (the hint).</summary>
        public Func<bool> Threatened;
        public Func<bool> Wanted;

        public bool Up { get; private set; }
        public float Weight { get; private set; }
        public int Times { get; private set; }
        /// <summary>Why they last came down.</summary>
        public string Ended { get; private set; } = "";
        public Label Line { get; private set; }

        float since;
        bool let;
        Animator bound;
        LimbIK left, right;

        public static HandsUp Attach(GameObject host, VisualElement root)
        {
            var h = host.AddComponent<HandsUp>();
            h.Line = new Label("") { name = "hands-up", pickingMode = PickingMode.Ignore };
            var s = h.Line.style;
            s.position = Position.Absolute;
            s.left = 0; s.right = 0; s.bottom = Length.Percent(17);
            s.unityTextAlign = TextAnchor.MiddleCenter;
            s.fontSize = 17;
            s.unityFontStyleAndWeight = FontStyle.Bold;
            s.color = (Color)new Color32(0xf7, 0xf5, 0xef, 255);
            s.unityTextOutlineColor = new Color(0f, 0f, 0f, 0.85f);
            s.unityTextOutlineWidth = 1f;
            s.display = DisplayStyle.None;
            root?.Add(h.Line);
            return h;
        }

        bool Free => Motor != null && Motor.enabled && (CanGiveUp == null || CanGiveUp());

        /// <summary>Hands up; false when he cannot now.</summary>
        public bool Raise()
        {
            if (Up || !Free) return Up;
            Up = true;
            since = Time.time;
            let = false;
            Times++;
            Weapons?.Slots?.Holster();
            return true;
        }

        public void Lower(string why)
        {
            if (!Up) return;
            Up = false;
            Ended = why;
        }

        void Update()
        {
            if (Time.timeScale <= 0f || Motor == null) return;
            if (Motor.readDevices && Free && KeyBindings.Pressed(Act.HandsUp, Ctx.Foot))
            {
                if (Up) Lower("key"); else Raise();
            }
            if (Up)
            {
                bool moving = Motor.Intent.Move.sqrMagnitude > 0.04f;
                if (!moving) let = true;
                if (!Free) Lower("not free");
                else if (Weapons != null && Weapons.Slots != null && !Weapons.Slots.Holstered) Lower("drew");
                else if (Motor.Intent.JumpPressed || moving && (let || Time.time - since > MoveGrace)) Lower("moved");
            }
            Weight = Mathf.MoveTowards(Weight, Up ? 1f : 0f, Time.deltaTime / (Up ? UpSeconds : DownSeconds));
            Say();
        }

        void Say()
        {
            if (Line == null) return;
            string text = "";
            if (Up && Wanted != null && Wanted()) text = "Giving up. Move or draw to break off";
            else if (!Up && Free && Threatened != null && Threatened()) text = KeyBindings.Text("{hands-up}  Give up");
            if (Line.text != text) Line.text = text;
            Line.style.display = text.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        void LateUpdate()
        {
            if (Weight <= 0f || Motor == null || !Motor.enabled) { if (Motor != null && !Motor.enabled) Weight = 0f; return; }
            var anim = Motor.Animator;
            if (anim == null || !anim.isHuman || !anim.enabled) return;
            if (anim != bound)
            {
                bound = anim;
                left = LimbIK.LeftArm(anim);
                right = LimbIK.RightArm(anim);
            }
            if (left == null || right == null) return;
            // the drivers' hands-up pose standing (DriverReactions.HandsUpPose): palms by the ears, elbows out
            float e = Weight * Weight * (3f - 2f * Weight);
            Vector3 l = left.Upper.position, r = right.Upper.position, up = Vector3.up;
            Vector3 side = Vector3.ProjectOnPlane(r - l, up);
            if (side.sqrMagnitude < 1e-4f) side = Motor.transform.right;
            side.Normalize();
            Vector3 fwd = Vector3.Cross(side, up);
            left.Solve(l + up * 0.42f + fwd * 0.08f - side * 0.2f, e, l - side * 0.4f - up * 0.05f + fwd * 0.15f);
            right.Solve(r + up * 0.42f + fwd * 0.08f + side * 0.2f, e, r + side * 0.4f - up * 0.05f + fwd * 0.15f);
        }

        /// <summary>How near an officer must be to take it (m), by the one table.</summary>
        public static float Reach => (float)ReactionTable.Street.Reach(StreetEvent.HandsUp, Audience.Officer);
    }
}
