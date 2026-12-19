// CarPanelUse: E on foot next to a car opens or shuts the nearest door, bonnet, rear opening or fuel flap (lane doors-passengers,
// BACKLOG 44; the browser's index.js togglePart and partTarget, its HUD's "open door" / "close hood").
//  - Candidate: a car of CarEntry.Cars that stands (CarEntry.Stopped), upright (up.y >= 0.75), not a wreck, its centre within 5 m;
//    the panel whose anchor (CarPanelSet.AnchorFor: a door at its seat's entry point, the bonnet ahead of the nose, the rear
//    opening behind the tail, the flap out by its hinge) is nearest the feet within 1.65 m, with a clear line from 0.55 m above
//    the feet to 0.55 m above it (city colliders). A locked car's lockable panels are not offered (its doors are the break-in's).
//  - E (pad B) is the stop-call's first: Busy (the session: a witness's call to stop or a wardrobe in reach) takes the key and the
//    prompt. On foot only, not while another vehicle system holds the player (EntryClaims), not in mid-air.
//  - Prompt "E  Open door", "E  Close hood", "E  Open fuel flap"; the session shows it beside the car's F prompt.

using System;
using GameSystems.Vehicles;
using OpenCity.Player;
using OpenCity.Tiers;
using UnityEngine;
using UnityEngine.InputSystem;

namespace OpenCity.Vehicles
{
    /// <summary>Works a car's panels with E (see the note at the top of this file). Sits on the player root next to <see cref="CarEntry"/>.</summary>
    [DefaultExecutionOrder(-48)]
    [DisallowMultipleComponent]
    public sealed class CarPanelUse : MonoBehaviour
    {
        public const float CentreReach = 5f, SightLift = 0.55f;

        /// <summary>Read E from the devices (off: only <see cref="Press"/>).</summary>
        public bool readKeys = true;
        /// <summary>Whether the player may work a panel now (null: always): the session's on foot and not in a menu.</summary>
        public Func<bool> CanUse;
        /// <summary>Something else has the interact key now (a call to stop, a wardrobe): no prompt, E is not taken.</summary>
        public Func<bool> Busy;

        public string Prompt { get; private set; }
        /// <summary>The car and panel the prompt is for (null when none).</summary>
        public PlayerCar Target { get; private set; }
        public CarPanel Panel { get; private set; }
        /// <summary>The last refusal, and when (game seconds).</summary>
        public string Message { get; private set; }
        public float MessageAt { get; private set; }
        /// <summary>Panels opened or shut so far.</summary>
        public int Uses { get; private set; }
        /// <summary>A panel was opened (true) or shut (false).</summary>
        public event Action<PlayerCar, CarPanel, bool> Used;

        CarEntry entry;
        PlayerMotor motor;
        bool queuedPress;
        static readonly RaycastHit[] Hits = new RaycastHit[16];

        void Awake()
        {
            entry = GetComponent<CarEntry>();
            motor = GetComponent<PlayerMotor>();
        }

        /// <summary>An E tap from code: acted on in the next Update like the key.</summary>
        public void Press() => queuedPress = true;

        void Update()
        {
            bool press = queuedPress;
            queuedPress = false;
            Prompt = null;
            Target = null;
            Panel = null;
            if (entry != null && entry.State != CarEntry.Phase.OnFoot) return;
            if (EntryClaims.Engaged != null) return;
            if (CanUse != null && !CanUse()) return;
            if (Busy != null && Busy()) return;
            if (motor != null && motor.isActiveAndEnabled && !motor.Grounded) return;
            if (!Candidate(out var car, out var panel)) return;
            Target = car;
            Panel = panel;
            Prompt = "E  " + CarPanelSet.Action(panel);
            if (press || (readKeys && KeyPressed())) Use(car, panel);
        }

        static bool KeyPressed()
        {
            var kb = Keyboard.current;
            var pad = Gamepad.current;
            return (kb != null && kb.eKey.wasPressedThisFrame) || (pad != null && pad.buttonEast.wasPressedThisFrame);
        }

        void Use(PlayerCar car, CarPanel shown)
        {
            var panels = CarPanels.Of(car);
            var panel = panels != null ? panels.Set.Find(shown.Id) : null;
            if (panel == null) return;
            var why = panels.Toggle(panel);
            if (why != PanelRefusal.None)
            {
                Message = CarPanelSet.Message(why);
                MessageAt = Time.time;
                return;
            }
            Uses++;
            Used?.Invoke(car, panel, panel.Open);
            Prompt = "E  " + CarPanelSet.Action(panel);
            Panel = panel;
        }

        /// <summary>The nearest panel in reach (see the note at the top of this file): the car and the panel as its set has it now.</summary>
        public bool Candidate(out PlayerCar best, out CarPanel bestPanel)
        {
            best = null;
            bestPanel = null;
            double bestD = double.PositiveInfinity;
            Vector3 feet = transform.position;
            foreach (var car in CarEntry.Cars)
            {
                if (car == null || !car.isActiveAndEnabled || car.Model == null || car.Data == null || car.Wrecked) continue;
                if ((car.Model.position - feet).sqrMagnitude > CentreReach * CentreReach) continue;
                if (car.Model.up.y < CarSeats.UprightY || !CarEntry.Stopped(car)) continue;
                var worked = CarPanels.Find(car);
                var set = worked != null ? worked.Set : CarPanels.Layout(car.Data.Id);
                if (set == null) continue;
                bool locked = car.Locked;
                Vec3 at = CarPanels.Local(car, feet);
                int i = set.Nearest(at, CarPanelSet.Reach, p => !(locked && p.Lockable) && NodeThere(car, p) && Clear(feet, CarPanels.World(car, p.Anchor)), out double d);
                if (i < 0 || d >= bestD) continue;
                best = car;
                bestPanel = set.Panels[i];
                bestD = d;
            }
            return best != null;
        }

        /// <summary>The panel's node is on the car and not knocked off.</summary>
        static bool NodeThere(PlayerCar car, CarPanel p)
        {
            var t = CarEntry.FindDeep(car.Model, p.Node);
            return t != null && t.gameObject.activeInHierarchy;
        }

        bool Clear(Vector3 feet, Vector3 anchor)
        {
            Vector3 a = feet + Vector3.up * SightLift, b = anchor + Vector3.up * SightLift;
            Vector3 d = b - a;
            float length = d.magnitude;
            if (length < 1e-4f) return true;
            int n = Physics.RaycastNonAlloc(a, d / length, Hits, length, Physics.DefaultRaycastLayers & ~PhysicsLayers.VehicleMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++) if (!Hits[i].collider.transform.IsChildOf(transform)) return false;
            return true;
        }
    }
}
