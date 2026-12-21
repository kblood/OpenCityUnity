using System;
using System.Collections.Generic;
using GameSystems.Reactions;
using OpenCity.Player;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace OpenCity.Session
{
    /// <summary>
    /// Lane street-reactions: the one call for everything that hits the player, <see cref="Hit"/> (cause, damage, where from). It draws a red
    /// arc round the middle of the screen on the side the hit came from (it turns with the camera), jolts the camera
    /// (<see cref="CameraShake"/>, nothing with reduced motion on) and rumbles the gamepad (<see cref="RumbleSettings"/>). How much
    /// each cause does is the kit's table (<see cref="ImpactFeel"/>).
    /// </summary>
    public sealed class ImpactFeedback : MonoBehaviour
    {
        /// <summary>The arc's radius over the screen's height, its half width (degrees) and its thickness over the radius.</summary>
        public const float Radius = 0.25f, HalfWidthDeg = 25f, Thick = 0.2f;
        /// <summary>A hit from within this of an arc still shown (degrees) renews that arc.</summary>
        public const float SameWay = 20f;
        const int MaxArcs = 4;

        public sealed class Arc
        {
            public Vector3 From;
            public float Strength, Seconds, Left, Bearing;
            public float Alpha => Strength * Mathf.Clamp01(Left / (Seconds * 0.5f));
        }

        public Func<Camera> View;
        /// <summary>Where the player is (the arcs' bearings are from here).</summary>
        public Transform Player;
        public IReadOnlyList<Arc> Arcs => arcs;
        public int Hits { get; private set; }
        public ImpactCause LastCause { get; private set; }
        public float LastStrength { get; private set; }
        /// <summary>The motors as last asked for (0..1); tests set <see cref="Motors"/> to see them.</summary>
        public float Low { get; private set; }
        public float High { get; private set; }
        /// <summary>Drives the motors (low, high); null: the current gamepad's, never in an automated run.</summary>
        public Action<float, float> Motors;

        readonly List<Arc> arcs = new List<Arc>();
        readonly RumbleMix rumble = new RumbleMix();
        Gamepad driven;
        VisualElement element;
        bool focused = true;

        public static ImpactFeedback Attach(GameObject host, VisualElement root)
        {
            var f = host.AddComponent<ImpactFeedback>();
            f.element = new VisualElement { name = "impact-arcs", pickingMode = PickingMode.Ignore };
            var s = f.element.style;
            s.position = Position.Absolute;
            s.left = 0; s.top = 0; s.right = 0; s.bottom = 0;
            s.display = DisplayStyle.None;
            f.element.generateVisualContent += f.Draw;
            root?.Add(f.element);
            return f;
        }

        /// <summary>Something hit the player for <paramref name="damage"/> (before his armour); <paramref name="from"/> is where it came from (null: nowhere to point to).</summary>
        public void Hit(ImpactCause cause, double damage, Vector3? from = null)
        {
            double strength = ImpactFeel.StrengthOf(damage);
            if (strength <= 0) return;
            var feel = ImpactFeel.Of(cause, strength);
            Hits++;
            LastCause = cause;
            LastStrength = (float)strength;
            if (feel.Jolt > 0) CameraShake.On(View?.Invoke())?.Shake((float)feel.Jolt);
            if (RumbleSettings.On) rumble.Add(feel.Low, feel.High, feel.RumbleSeconds);
            if (feel.Arc > 0 && from.HasValue && Player != null) Point(from.Value, (float)feel.Arc, (float)feel.ArcSeconds);
        }

        void Point(Vector3 from, float strength, float seconds)
        {
            float bearing = Bearing(from);
            Arc arc = null;
            foreach (var a in arcs) if (Mathf.Abs(Mathf.DeltaAngle(a.Bearing, bearing)) < SameWay) arc = a;
            if (arc == null)
            {
                if (arcs.Count >= MaxArcs) arcs.RemoveAt(0);
                arcs.Add(arc = new Arc());
            }
            arc.From = from;
            arc.Bearing = bearing;
            arc.Strength = Mathf.Max(strength, arc.Left > 0f ? arc.Alpha : 0f);
            arc.Seconds = arc.Left = seconds;
        }

        float Bearing(Vector3 from)
        {
            var cam = View?.Invoke();
            Vector3 to = from - Player.position;
            float yaw = cam != null ? cam.transform.eulerAngles.y : Player.eulerAngles.y;
            return (float)ImpactFeel.Bearing(yaw, to.x, to.z);
        }

        /// <summary>The floating origin moved the world.</summary>
        public void Shift(Vector3 delta)
        {
            foreach (var a in arcs) a.From += delta;
        }

        /// <summary>No arcs and no rumble (a respawn, a load).</summary>
        public void Clear()
        {
            arcs.Clear();
            rumble.Stop();
            Drive(0f, 0f);
        }

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            for (int i = arcs.Count - 1; i >= 0; i--)
            {
                arcs[i].Left -= dt;
                if (arcs[i].Left <= 0f) arcs.RemoveAt(i);
                else if (Player != null) arcs[i].Bearing = Bearing(arcs[i].From);
            }
            if (element != null)
            {
                element.style.display = arcs.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
                if (arcs.Count > 0) element.MarkDirtyRepaint();
            }
            rumble.Step(dt);
            bool still = Time.timeScale <= 0f || !focused || !RumbleSettings.On; // paused, another window: no motor left running
            Drive(still ? 0f : (float)rumble.Low, still ? 0f : (float)rumble.High);
        }

        void Drive(float low, float high)
        {
            if (Mathf.Approximately(low, Low) && Mathf.Approximately(high, High) && (driven == null || driven == Gamepad.current)) return;
            Low = low;
            High = high;
            if (Motors != null) { Motors(low, high); return; }
            if (OpenCity.Audio.AutomationMute.Active) return;
            var pad = Gamepad.current;
            if (driven != null && driven != pad && driven.added) driven.ResetHaptics();
            driven = low > 0f || high > 0f ? pad : null;
            pad?.SetMotorSpeeds(low, high);
        }

        void OnApplicationFocus(bool focus)
        {
            focused = focus;
            if (!focus) Drive(0f, 0f);
        }

        void OnDisable()
        {
            rumble.Stop();
            Drive(0f, 0f);
        }

        void OnApplicationQuit() => OnDisable();

        // a crescent on the side the hit came from: up is ahead of the camera
        void Draw(MeshGenerationContext context)
        {
            var box = element.contentRect;
            if (box.height <= 0f || arcs.Count == 0) return;
            var p = context.painter2D;
            Vector2 c = box.center;
            float r = box.height * Radius;
            foreach (var a in arcs)
            {
                float mid = a.Bearing - 90f, from = mid - HalfWidthDeg, to = mid + HalfWidthDeg;
                Vector2 At(float deg, float radius) => c + new Vector2(Mathf.Cos(deg * Mathf.Deg2Rad), Mathf.Sin(deg * Mathf.Deg2Rad)) * radius;
                p.fillColor = new Color(0.92f, 0.2f, 0.14f, 0.9f * a.Alpha);
                p.strokeColor = new Color(0f, 0f, 0f, 0.55f * a.Alpha);
                p.lineWidth = 1.5f;
                p.BeginPath();
                p.Arc(c, r, new Angle(from, AngleUnit.Degree), new Angle(to, AngleUnit.Degree));
                p.QuadraticCurveTo(At(mid, r * (2f * (1f - Thick) - Mathf.Cos(HalfWidthDeg * Mathf.Deg2Rad))), At(from, r));
                p.ClosePath();
                p.Fill();
                p.Stroke();
            }
        }
    }
}
