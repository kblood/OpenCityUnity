using OpenCity.Weapons;
using UnityEngine;
using UnityEngine.UIElements;

namespace OpenCity.Session
{
    /// <summary>
    /// Lane aim-weapons: the weapon's part of the HUD, added to the mission HUD's panel (HudPanel) so it shares its scale and
    /// font. The crosshair in the middle of the screen fades in with the aim (the aim camera looks along the screen centre): a dot
    /// and four ticks in the HUD's ink with a dark edge, so it reads on sky and on asphalt. Lane weapon-hold: a heavier edge, the
    /// ticks open with the weapon's cone (the shotgun's spread, recoil heat), and a hit marker (an X) flashes when a shot hits a
    /// body, a vehicle or something movable. Bottom left (where the speedometer is
    /// while driving), the weapon in hand in the HUD's caption-over-value style: its slot and name, only on foot. Lane shooting:
    /// the ammunition under health and armour in the top-right column (magazine / reserve, RELOADING while it reloads).
    /// </summary>
    public sealed class WeaponHud : MonoBehaviour
    {
        static readonly Color Panel = new Color(20f / 255f, 30f / 255f, 33f / 255f, 0.9f);
        static readonly Color Rule = new Color(230f / 255f, 235f / 255f, 220f / 255f, 0.22f);
        static readonly Color Caption = (Color)new Color32(0xbd, 0xc9, 0xc5, 255);
        static readonly Color Ink = (Color)new Color32(0xf7, 0xf5, 0xef, 255);
        static readonly Color Edge = new Color(0f, 0f, 0f, 0.9f);
        public const float Gap = 5f, Tick = 11f, Thick = 3f, Outline = 1.5f;
        /// <summary>How far the ticks may open with the cone (px), and how long the hit marker shows (s).</summary>
        public const float MaxSpread = 26f, HitMarkerSeconds = 0.25f;

        public PlayerWeapons Weapons;
        public VisualElement Crosshair { get; private set; }
        public VisualElement HitMarker { get; private set; }
        /// <summary>The ticks' distance from the centre now (px): <see cref="Gap"/> plus the cone.</summary>
        public float SpreadGap { get; private set; } = Gap;
        VisualElement root;
        readonly VisualElement[] ticks = new VisualElement[4];
        public VisualElement Box { get; private set; }
        public Label Name { get; private set; }
        public VisualElement AmmoBox { get; private set; }
        public Label AmmoText { get; private set; }
        static readonly Color Warn = (Color)new Color32(0xf0, 0xb4, 0x4c, 255);
        string shownName, shownAmmo;

        public static WeaponHud Attach(PlayerWeapons weapons, VisualElement root)
        {
            var hud = weapons.gameObject.AddComponent<WeaponHud>();
            hud.Weapons = weapons;
            hud.Build(root);
            return hud;
        }

        void Build(VisualElement root)
        {
            Crosshair = new VisualElement { name = "crosshair", pickingMode = PickingMode.Ignore };
            Crosshair.style.position = Position.Absolute;
            Crosshair.style.left = Length.Percent(50); Crosshair.style.top = Length.Percent(50);
            Crosshair.style.width = 0; Crosshair.style.height = 0;
            this.root = root;
            Crosshair.Add(Bar(-Thick / 2, -Thick / 2, Thick, Thick)); // the dot
            Crosshair.Add(ticks[0] = Bar(-Gap - Tick, -Thick / 2, Tick, Thick));
            Crosshair.Add(ticks[1] = Bar(Gap, -Thick / 2, Tick, Thick));
            Crosshair.Add(ticks[2] = Bar(-Thick / 2, -Gap - Tick, Thick, Tick));
            Crosshair.Add(ticks[3] = Bar(-Thick / 2, Gap, Thick, Tick));
            HitMarker = new VisualElement { name = "hit-marker", pickingMode = PickingMode.Ignore };
            HitMarker.style.position = Position.Absolute;
            HitMarker.style.left = 0; HitMarker.style.top = 0; HitMarker.style.width = 0; HitMarker.style.height = 0;
            HitMarker.style.rotate = new Rotate(new Angle(45f, AngleUnit.Degree));
            const float hm = 9f, hg = 7f;
            HitMarker.Add(Bar(-hg - hm, -Thick / 2, hm, Thick));
            HitMarker.Add(Bar(hg, -Thick / 2, hm, Thick));
            HitMarker.Add(Bar(-Thick / 2, -hg - hm, Thick, hm));
            HitMarker.Add(Bar(-Thick / 2, hg, Thick, hm));
            HitMarker.style.display = DisplayStyle.None;
            Crosshair.Add(HitMarker);
            Crosshair.style.opacity = 0f;
            Crosshair.style.display = DisplayStyle.None;
            root.Add(Crosshair);

            Box = new VisualElement { name = "weapon-hud", pickingMode = PickingMode.Ignore };
            Box.style.position = Position.Absolute;
            Box.style.left = OpenCity.Hud.HudView.Inset; Box.style.bottom = OpenCity.Hud.HudView.Inset;
            Box.style.backgroundColor = Panel;
            Box.style.borderTopWidth = Box.style.borderRightWidth = Box.style.borderBottomWidth = Box.style.borderLeftWidth = 1;
            Box.style.borderTopColor = Box.style.borderRightColor = Box.style.borderBottomColor = Box.style.borderLeftColor = Rule;
            Box.style.paddingTop = Box.style.paddingBottom = 8; Box.style.paddingLeft = Box.style.paddingRight = 12;
            Box.style.minWidth = 150;
            var caption = new Label("WEAPON") { pickingMode = PickingMode.Ignore };
            caption.style.fontSize = 10.5f; caption.style.letterSpacing = 1.26f; caption.style.color = Caption;
            caption.style.unityFontStyleAndWeight = FontStyle.Bold;
            NoSpace(caption);
            Name = new Label("") { name = "weapon-name", pickingMode = PickingMode.Ignore };
            Name.style.fontSize = 13.8f; Name.style.color = Ink; Name.style.unityFontStyleAndWeight = FontStyle.Bold;
            NoSpace(Name);
            Name.style.marginTop = 2;
            Box.Add(caption);
            Box.Add(Name);
            Box.style.display = DisplayStyle.None;
            root.Add(Box);

            AmmoBox = new VisualElement { name = "ammo", pickingMode = PickingMode.Ignore };
            AmmoBox.style.flexDirection = FlexDirection.Row; AmmoBox.style.alignItems = Align.Center;
            AmmoBox.style.marginTop = 8;
            AmmoBox.style.backgroundColor = Panel;
            AmmoBox.style.borderTopWidth = AmmoBox.style.borderRightWidth = AmmoBox.style.borderBottomWidth = AmmoBox.style.borderLeftWidth = 1;
            AmmoBox.style.borderTopColor = AmmoBox.style.borderRightColor = AmmoBox.style.borderBottomColor = AmmoBox.style.borderLeftColor = Rule;
            AmmoBox.style.paddingTop = AmmoBox.style.paddingBottom = 6; AmmoBox.style.paddingLeft = AmmoBox.style.paddingRight = 12;
            var ammoCaption = new Label("AMMO") { pickingMode = PickingMode.Ignore };
            ammoCaption.style.fontSize = 10.5f; ammoCaption.style.letterSpacing = 1.26f; ammoCaption.style.color = Caption;
            ammoCaption.style.unityFontStyleAndWeight = FontStyle.Bold;
            NoSpace(ammoCaption);
            ammoCaption.style.marginRight = 10;
            AmmoText = new Label("") { name = "ammo-count", pickingMode = PickingMode.Ignore };
            AmmoText.style.fontSize = 16f; AmmoText.style.color = Ink; AmmoText.style.unityFontStyleAndWeight = FontStyle.Bold;
            NoSpace(AmmoText);
            AmmoBox.Add(ammoCaption);
            AmmoBox.Add(AmmoText);
            AmmoBox.style.display = DisplayStyle.None;
            var column = root.Q("top-right");
            if (column != null) column.Add(AmmoBox);
            else
            {
                AmmoBox.style.position = Position.Absolute;
                AmmoBox.style.right = OpenCity.Hud.HudView.Inset; AmmoBox.style.top = OpenCity.Hud.HudView.Inset;
                root.Add(AmmoBox);
            }
        }

        static void NoSpace(VisualElement e)
        {
            e.style.marginTop = e.style.marginBottom = e.style.marginLeft = e.style.marginRight = 0;
            e.style.paddingTop = e.style.paddingBottom = e.style.paddingLeft = e.style.paddingRight = 0;
        }

        static VisualElement Bar(float x, float y, float w, float h)
        {
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            e.style.position = Position.Absolute;
            // the border is inside the box in UI Toolkit: the box grows by the outline, so the ink keeps its full width
            e.style.left = x - Outline; e.style.top = y - Outline; e.style.width = w + 2 * Outline; e.style.height = h + 2 * Outline;
            e.style.backgroundColor = Ink;
            e.style.borderTopWidth = e.style.borderRightWidth = e.style.borderBottomWidth = e.style.borderLeftWidth = Outline;
            e.style.borderTopColor = e.style.borderRightColor = e.style.borderBottomColor = e.style.borderLeftColor = Edge;
            return e;
        }

        void LateUpdate()
        {
            if (Weapons == null || Crosshair == null) return;
            float w = (float)Weapons.Aim.Weight;
            Crosshair.style.display = w > 0.01f ? DisplayStyle.Flex : DisplayStyle.None;
            Crosshair.style.opacity = Mathf.Clamp01((w - 0.15f) / 0.5f);
            if (w > 0.01f)
            {
                // the cone in pixels: the panel's height over the camera's vertical field of view
                var cam = Camera.main;
                float height = root != null ? root.layout.height : 0f;
                float perRad = cam != null && height > 0f ? height / (2f * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad)) : 0f;
                float gap = Gap + Mathf.Min(MaxSpread, Weapons.CurrentSpread * perRad);
                if (Mathf.Abs(gap - SpreadGap) > 0.25f)
                {
                    SpreadGap = gap;
                    ticks[0].style.left = -gap - Tick - Outline;
                    ticks[1].style.left = gap - Outline;
                    ticks[2].style.top = -gap - Tick - Outline;
                    ticks[3].style.top = gap - Outline;
                }
                double since = Weapons.Clock - Weapons.LastTargetHitAt;
                bool hit = since >= 0 && since < HitMarkerSeconds;
                HitMarker.style.display = hit ? DisplayStyle.Flex : DisplayStyle.None;
                if (hit) HitMarker.style.opacity = 1f - (float)(since / HitMarkerSeconds) * 0.6f;
            }
            var info = Weapons.Current;
            bool show = info != null && Weapons.IsOnFoot;
            Box.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            string text = show ? $"{Weapons.Slots.Selected}  {info.Name.ToUpperInvariant()}" : null;
            if (show && text != shownName) { Name.text = text; shownName = text; }

            var ammo = show ? Weapons.CurrentAmmo : null;
            AmmoBox.style.display = ammo != null ? DisplayStyle.Flex : DisplayStyle.None;
            if (ammo == null) return;
            string count = ammo.Reloading ? $"RELOADING  {ammo.Rounds} / {ammo.Reserve}" : $"{ammo.Rounds} / {ammo.Reserve}";
            if (count != shownAmmo)
            {
                AmmoText.text = count;
                AmmoText.style.color = ammo.Reloading || ammo.Rounds == 0 ? Warn : Ink;
                shownAmmo = count;
            }
        }
    }
}
