using OpenCity.Weapons;
using UnityEngine;
using UnityEngine.UIElements;

namespace OpenCity.Session
{
    /// <summary>
    /// Lane aim-weapons: the weapon's part of the HUD, added to the mission HUD's panel (HudPanel) so it shares its scale and
    /// font. The crosshair in the middle of the screen fades in with the aim (the aim camera looks along the screen centre): a dot
    /// and four ticks in the HUD's ink with a dark edge, so it reads on sky and on asphalt. Bottom left (where the speedometer is
    /// while driving), the weapon in hand in the HUD's caption-over-value style: its slot and name, only on foot.
    /// </summary>
    public sealed class WeaponHud : MonoBehaviour
    {
        static readonly Color Panel = new Color(20f / 255f, 30f / 255f, 33f / 255f, 0.9f);
        static readonly Color Rule = new Color(230f / 255f, 235f / 255f, 220f / 255f, 0.22f);
        static readonly Color Caption = (Color)new Color32(0xbd, 0xc9, 0xc5, 255);
        static readonly Color Ink = (Color)new Color32(0xf7, 0xf5, 0xef, 255);
        static readonly Color Edge = new Color(0f, 0f, 0f, 0.7f);
        public const float Gap = 6f, Tick = 10f, Thick = 3f, Outline = 1f;

        public PlayerWeapons Weapons;
        public VisualElement Crosshair { get; private set; }
        public VisualElement Box { get; private set; }
        public Label Name { get; private set; }
        string shownName;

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
            Crosshair.Add(Bar(-Thick / 2, -Thick / 2, Thick, Thick)); // the dot
            Crosshair.Add(Bar(-Gap - Tick, -Thick / 2, Tick, Thick));
            Crosshair.Add(Bar(Gap, -Thick / 2, Tick, Thick));
            Crosshair.Add(Bar(-Thick / 2, -Gap - Tick, Thick, Tick));
            Crosshair.Add(Bar(-Thick / 2, Gap, Thick, Tick));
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
            Crosshair.style.opacity = Mathf.Clamp01((w - 0.3f) / 0.7f);
            var info = Weapons.Current;
            bool show = info != null && Weapons.IsOnFoot;
            Box.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            string text = show ? $"{Weapons.Slots.Selected}  {info.Name.ToUpperInvariant()}" : null;
            if (show && text != shownName) { Name.text = text; shownName = text; }
        }
    }
}
