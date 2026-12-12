using UnityEngine;
using UnityEngine.UIElements;

namespace OpenCity.Hud
{
    /// <summary>
    /// The HUD's UIDocument host. The panel is 1920x1080 reference pixels scaled with the screen (match 0.5), so the HUD keeps its
    /// proportions at 1080p, 1440p and 4K. <see cref="Create"/> builds the document on a new GameObject; a test passes a render
    /// texture to lay the panel out at an exact resolution without a window.
    /// </summary>
    public sealed class HudPanel : MonoBehaviour
    {
        public const string SettingsResource = "OpenCityHudPanel";
        public static readonly Vector2Int Reference = new Vector2Int(1920, 1080);

        public UIDocument Document { get; private set; }
        public HudView View { get; private set; }
        PanelSettings settings;
        bool ownsSettings;

        public static HudPanel Create(RenderTexture target = null, int sortingOrder = 10)
        {
            var go = new GameObject("OpenCity HUD");
            var panel = go.AddComponent<HudPanel>();
            panel.Build(target, sortingOrder);
            return panel;
        }

        void Build(RenderTexture target, int sortingOrder)
        {
            // The committed asset (built by Ci.BuildMissionAssets, with the editor's runtime theme) when the build has it; else one made here.
            settings = Resources.Load<PanelSettings>(SettingsResource);
            if (settings != null) settings = Instantiate(settings);
            else settings = ScriptableObject.CreateInstance<PanelSettings>();
            ownsSettings = true;
            settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            settings.referenceResolution = Reference;
            settings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            settings.match = 0.5f;
            settings.sortingOrder = sortingOrder;
            settings.clearColor = false;
            if (target != null) settings.targetTexture = target;
            Document = gameObject.AddComponent<UIDocument>();
            Document.panelSettings = settings;
            View = new HudView(Document.rootVisualElement);
        }

        void OnDestroy()
        {
            if (ownsSettings && settings != null) Destroy(settings);
        }
    }
}
