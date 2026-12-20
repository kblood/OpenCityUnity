using System.Collections.Generic;
using GameSystems.Wanted;
using OpenCity.Hud;
using OpenCity.Wanted;
using UnityEngine;
using UnityEngine.UIElements;

namespace OpenCity.Session
{
    /// <summary>
    /// Lane police-perception (BACKLOG 54, 59): the police's knowledge on the HUD. Over each officer and unit that has the player in
    /// sight, an eye whose iris fills as it recognises him (red once identified); the HUD's own eye under the stars shows the highest
    /// (<see cref="HudModel.Detection"/>); and a short line under the stars when the description changes ("Suspect vehicle: blue Mote
    /// hatch") or is broken ("Description broken"). The wanted area and the hollow stars come from the mission host's model.
    /// BACKLOG 59: each crime reported (a call through, or the police saw it) blinks as a red diamond on the minimap and the pause
    /// map for a few seconds where it happened (<see cref="CrimeBlips"/>).
    /// </summary>
    public sealed class PoliceSearchHud : MonoBehaviour
    {
        public const float ToastSeconds = 3.6f, ToastFade = 0.6f;
        /// <summary>After its toast, "Description broken" stays under the stars at this opacity while the description is broken.</summary>
        public const float BrokenAlpha = 0.6f;
        /// <summary>Officers and units farther than this (m) get no eye on screen.</summary>
        public const float MarkRange = 90f;
        public const string BrokenToast = "Description broken";
        /// <summary>The marks keep this far (px) out of the HUD's top-right column (the FPS, the cash, the bars, the stars).</summary>
        public const float PanelMargin = 6f;

        public PolicePerception Perception;
        public CrimeReporter Crime;
        public VisualElement Overlay { get; private set; }
        /// <summary>The line under the stars now, and when it was put up (game time).</summary>
        public string Toast { get; private set; } = "";
        public float ToastAt { get; private set; } = float.NegativeInfinity;
        /// <summary>Every line put up so far (tests, the smoke).</summary>
        public readonly List<string> Toasts = new List<string>();
        /// <summary>The crimes reported in the last few seconds, blinking on the maps.</summary>
        public readonly CrimeBlips Reports = new CrimeBlips();

        struct Mark { public Vector2 At; public float Size, Fill; public bool Identified; }
        readonly List<Mark> marks = new List<Mark>();
        public int MarksShown => marks.Count;

        public static PoliceSearchHud Attach(PolicePerception perception, CrimeReporter crime, VisualElement root)
        {
            var hud = perception.gameObject.AddComponent<PoliceSearchHud>();
            hud.Perception = perception;
            hud.Crime = crime;
            var o = new VisualElement { name = "police-sight-marks", pickingMode = PickingMode.Ignore };
            o.style.position = Position.Absolute;
            o.style.left = 0; o.style.top = 0; o.style.right = 0; o.style.bottom = 0;
            o.generateVisualContent += hud.Draw;
            // under the rest of the HUD
            root.Insert(0, o);
            hud.Overlay = o;
            crime.Level.DescriptionChanged += hud.OnDescription;
            crime.Level.DescriptionBroken += hud.OnBroken;
            crime.Level.Reported += hud.OnReported;
            return hud;
        }

        void OnDestroy()
        {
            if (Crime != null && Crime.Level != null)
            {
                Crime.Level.DescriptionChanged -= OnDescription;
                Crime.Level.DescriptionBroken -= OnBroken;
                Crime.Level.Reported -= OnReported;
            }
            if (Overlay != null) Overlay.RemoveFromHierarchy();
        }

        void OnDescription(VehicleDescription car, double? heading)
        {
            if (Crime == null || !Crime.Level.Knowledge) return;
            Say(car != null ? "Suspect vehicle: " + car.Color + " " + car.Label : "Suspect on foot");
        }

        /// <summary>A report went through: its place (the level's lead, the crime's place for a first call) blinks. A later caller
        /// about the same crime adds no blip.</summary>
        void OnReported(WantedReport report)
        {
            if (report.FollowUp) return;
            Reports.Add(report.Position.X, report.Position.Z, Time.time);
        }

        void OnBroken(bool broken)
        {
            if (broken) Say(BrokenToast);
        }

        public void Say(string line)
        {
            Toast = line;
            ToastAt = Time.time;
            Toasts.Add(line);
            Debug.Log("[police] HUD: " + line);
        }

        /// <summary>The mission HUD's model hook: the eye under the stars, the line and the crimes just reported.</summary>
        public void Fill(HudModel m)
        {
            Reports.Fill(m.Blips, Time.time, Time.unscaledTime);
            bool wanted = Crime != null && Crime.Stars > 0;
            m.Detection = wanted && Perception != null ? Perception.Detection : 0f;
            m.DetectionIdentified = wanted && Perception != null && Perception.AnyIdentified;
            float age = Time.time - ToastAt;
            if (Toast.Length > 0 && age < ToastSeconds)
            {
                m.WantedToast = Toast;
                m.WantedToastAlpha = Mathf.Clamp01((ToastSeconds - age) / ToastFade);
            }
            else if (wanted && Crime.Level.ChangedDescription)
            {
                // out of the description for as long as it lasts: the line stays, dimmer
                m.WantedToast = BrokenToast;
                m.WantedToastAlpha = BrokenAlpha;
            }
            else { m.WantedToast = ""; m.WantedToastAlpha = 0f; }
        }

        void LateUpdate()
        {
            int before = marks.Count;
            marks.Clear();
            var cam = Camera.main;
            if (Overlay != null && cam != null && Perception != null && Crime != null && Crime.Stars > 0)
            {
                float w = Overlay.layout.width, h = Overlay.layout.height;
                if (w > 1f && h > 1f && !float.IsNaN(w))
                {
                    Rect panel = Panel();
                    foreach (var e in Perception.Eyes)
                    {
                        float fill = (float)e.Sighting.Confidence;
                        bool spotted = e.Sighting.Identified;
                        if (fill < 0.02f && !spotted) continue;
                        Vector3 above = e.At + Vector3.up * (e.Sighting.Kind == GameSystems.Police.ObserverKind.Foot ? 0.55f : 1.1f);
                        float d = Vector3.Distance(cam.transform.position, above);
                        if (d > MarkRange) continue;
                        Vector3 v = cam.WorldToViewportPoint(above);
                        if (v.z <= 0f || v.x < -0.05f || v.x > 1.05f || v.y < -0.05f || v.y > 1.05f) continue;
                        float size = Mathf.Clamp(34f - d * 0.22f, 18f, 34f);
                        marks.Add(new Mark
                        {
                            // never under the top-right column (an eye showed under the cash figure)
                            At = KeepOut(new Vector2(v.x * w, (1f - v.y) * h), size, panel),
                            Size = size,
                            Fill = fill, Identified = spotted,
                        });
                    }
                }
            }
            if (Overlay != null && (marks.Count > 0 || before > 0)) Overlay.MarkDirtyRepaint();
        }

        /// <summary>The HUD's top-right column in the overlay's frame (an empty rect when there is none).</summary>
        Rect Panel()
        {
            var top = Overlay.parent?.Q("top-right");
            if (top == null || top.resolvedStyle.display == DisplayStyle.None) return Rect.zero;
            Rect r = top.worldBound, o = Overlay.worldBound;
            if (float.IsNaN(r.width) || r.width <= 0f || r.height <= 0f) return Rect.zero;
            return new Rect(r.x - o.x, r.y - o.y, r.width, r.height);
        }

        /// <summary>
        /// A mark of <paramref name="size"/> px centred at <paramref name="at"/> moved out of <paramref name="panel"/> (plus
        /// <see cref="PanelMargin"/>): to the panel's left or below it, whichever is nearer. Outside it, it stays where it is.
        /// </summary>
        public static Vector2 KeepOut(Vector2 at, float size, Rect panel)
        {
            if (panel.width <= 0f || panel.height <= 0f) return at;
            float half = size * 0.5f + PanelMargin;
            Rect keep = Rect.MinMaxRect(panel.xMin - half, panel.yMin - half, panel.xMax + half, panel.yMax + half);
            if (!keep.Contains(at)) return at;
            float left = at.x - keep.xMin, below = keep.yMax - at.y;
            return left <= below ? new Vector2(keep.xMin, at.y) : new Vector2(at.x, keep.yMax);
        }

        void Draw(MeshGenerationContext ctx)
        {
            foreach (var k in marks) DetectionEye.Draw(ctx.painter2D, k.At, k.Size, k.Fill, k.Identified);
        }
    }
}
