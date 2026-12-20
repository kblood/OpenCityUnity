using UnityEngine;
using UnityEngine.UIElements;

namespace OpenCity.Session
{
    /// <summary>
    /// Lane police-combat: the police's part of the HUD, added to the mission HUD's panel like <see cref="WeaponHud"/>. It has three
    /// parts, all over the lower middle of the screen.
    /// <list type="bullet">
    /// <item>Subtitles for what the officers shout ("POLICE  Police! Stop!").</item>
    /// <item>The dispatcher's line on the scanner when the response grows.</item>
    /// <item>While an officer cuffs the player, the prompt "Mash F to break free" with two bars. The upper bar is the struggle and
    /// fills as he mashes. The thin lower bar is the cuffing running out.</item>
    /// </list>
    /// Nothing is drawn while none of these is up.
    /// </summary>
    public sealed class PoliceHud : MonoBehaviour
    {
        static readonly Color Panel = new Color(20f / 255f, 30f / 255f, 33f / 255f, 0.9f);
        static readonly Color Caption = (Color)new Color32(0xbd, 0xc9, 0xc5, 255);
        static readonly Color Ink = (Color)new Color32(0xf7, 0xf5, 0xef, 255);
        static readonly Color Warn = (Color)new Color32(0xf0, 0xb4, 0x4c, 255);
        static readonly Color Scanner = (Color)new Color32(0x7f, 0xa8, 0xe0, 255);
        static readonly Color Track = new Color(1f, 1f, 1f, 0.16f);

        public PoliceHost Police;
        public VisualElement Subtitle { get; private set; }
        public Label SubtitleText { get; private set; }
        public Label RadioText { get; private set; }
        public VisualElement Struggle { get; private set; }
        public VisualElement StruggleFill { get; private set; }
        public VisualElement CuffFill { get; private set; }
        /// <summary>What shows now (for tests and the smoke).</summary>
        public string Shown { get; private set; } = "";
        public bool StruggleShown { get; private set; }

        public static PoliceHud Attach(PoliceHost police, VisualElement root)
        {
            var hud = police.gameObject.AddComponent<PoliceHud>();
            hud.Police = police;
            hud.Build(root);
            return hud;
        }

        void Build(VisualElement root)
        {
            Subtitle = new VisualElement { name = "police-subtitles", pickingMode = PickingMode.Ignore };
            Subtitle.style.position = Position.Absolute;
            Subtitle.style.left = Length.Percent(20); Subtitle.style.right = Length.Percent(20);
            Subtitle.style.bottom = Length.Percent(17);
            Subtitle.style.alignItems = Align.Center;
            SubtitleText = Text(26, Ink);
            SubtitleText.style.backgroundColor = Panel;
            SubtitleText.style.paddingLeft = SubtitleText.style.paddingRight = 14;
            SubtitleText.style.paddingTop = SubtitleText.style.paddingBottom = 6;
            RadioText = Text(19, Scanner);
            RadioText.style.backgroundColor = Panel;
            RadioText.style.marginTop = 6;
            RadioText.style.paddingLeft = RadioText.style.paddingRight = 12;
            RadioText.style.paddingTop = RadioText.style.paddingBottom = 4;
            Subtitle.Add(SubtitleText);
            Subtitle.Add(RadioText);
            root.Add(Subtitle);

            Struggle = new VisualElement { name = "police-struggle", pickingMode = PickingMode.Ignore };
            Struggle.style.position = Position.Absolute;
            Struggle.style.left = Length.Percent(50); Struggle.style.bottom = Length.Percent(30);
            Struggle.style.width = 480; Struggle.style.marginLeft = -240;
            Struggle.style.backgroundColor = Panel;
            Struggle.style.paddingLeft = Struggle.style.paddingRight = 16;
            Struggle.style.paddingTop = Struggle.style.paddingBottom = 12;
            Struggle.style.alignItems = Align.Stretch;
            var prompt = Text(26, Warn);
            prompt.text = PoliceHost.StrugglePrompt.ToUpperInvariant();
            prompt.style.unityTextAlign = TextAnchor.MiddleCenter;
            prompt.style.display = DisplayStyle.Flex;
            Struggle.Add(prompt);
            Struggle.Add(BarOf(18, Warn, out var fill));
            StruggleFill = fill;
            var cuffs = BarOf(5, Caption, out var cuffFill);
            cuffs.style.marginTop = 6;
            Struggle.Add(cuffs);
            CuffFill = cuffFill;
            Struggle.style.display = DisplayStyle.None;
            root.Add(Struggle);
        }

        static Label Text(int size, Color colour)
        {
            var l = new Label { pickingMode = PickingMode.Ignore };
            l.style.fontSize = size;
            l.style.color = colour;
            l.style.unityFontStyleAndWeight = FontStyle.Bold;
            l.style.whiteSpace = WhiteSpace.Normal;
            l.style.unityTextAlign = TextAnchor.MiddleCenter;
            l.style.display = DisplayStyle.None;
            return l;
        }

        static VisualElement BarOf(float height, Color colour, out VisualElement fill)
        {
            var track = new VisualElement { pickingMode = PickingMode.Ignore };
            track.style.height = height;
            track.style.marginTop = 8;
            track.style.backgroundColor = Track;
            fill = new VisualElement { pickingMode = PickingMode.Ignore };
            fill.style.height = Length.Percent(100);
            fill.style.width = Length.Percent(0);
            fill.style.backgroundColor = colour;
            track.Add(fill);
            return track;
        }

        void LateUpdate()
        {
            if (Police == null || Subtitle == null) return;
            float now = Time.time;
            // nothing from the police over the DOWN screen (lane ragdoll-death)
            bool down = Police.PlayerDown;
            bool bark = !down && Police.Bark.Length > 0 && now - Police.BarkAt < PoliceHost.BarkShown;
            bool radio = !down && Police.RadioLine.Length > 0 && now - Police.RadioAt < PoliceHost.RadioShown;
            string sub = bark ? "POLICE  " + Police.Bark : "";
            if (SubtitleText.text != sub) SubtitleText.text = sub;
            SubtitleText.style.display = bark ? DisplayStyle.Flex : DisplayStyle.None;
            string scanner = radio ? "SCANNER  " + Police.RadioLine : "";
            if (RadioText.text != scanner) RadioText.text = scanner;
            RadioText.style.display = radio ? DisplayStyle.Flex : DisplayStyle.None;
            var cuff = Police.Cuffing;
            // a prompt for a key: not under the pause menu (lane polish-3; time stands still under it)
            var session = PlaySession.Active;
            StruggleShown = cuff != null && (session == null || !session.PageOpen);
            Struggle.style.display = StruggleShown ? DisplayStyle.Flex : DisplayStyle.None;
            if (StruggleShown)
            {
                StruggleFill.style.width = Length.Percent((float)cuff.Progress * 100f);
                CuffFill.style.width = Length.Percent((float)(1 - cuff.Cuffed) * 100f);
            }
            Shown = (bark ? sub : "") + (radio ? " | " + scanner : "") + (StruggleShown ? " | " + PoliceHost.StrugglePrompt : "");
        }
    }
}
