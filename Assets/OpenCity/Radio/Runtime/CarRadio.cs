using System;
using System.Collections.Generic;
using GameSystems.Radio;
using OpenCity.Hud;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace OpenCity.Radio
{
    /// <summary>
    /// The car radio (OpenCity src/game/sound/radio.js): on while the player sits in a car, off on foot and on a bike. Every station
    /// is live: the schedule (GameSystems.Radio) says what is on at this wall-clock second, so a station tuned to plays from the middle of
    /// the track, as a real one would. , and . (gamepad d-pad left and right) turn the dial through off and every station; each car
    /// remembers its station, a new one picks by its id. A short burst of static on every tune, the station's name on the HUD for
    /// 2.6 s, a crossfade between clips on HIGH and MEDIUM, the music dulled and quiet behind the pause menu, a fade as the door closes.
    /// Plays at <see cref="RadioVolume.Radio"/> (master x music). Automated runs (tests, smokes, batch mode) are muted.
    /// </summary>
    public sealed class CarRadio : MonoBehaviour
    {
        public const float ToastSeconds = 2.6f, StaticSeconds = 0.3f, StaticLevel = 0.16f, ExitFadeSeconds = 0.8f, EnterFadeSeconds = 0.35f;
        const float OpenHz = 22000f, PausedHz = 900f, ClosedHz = 600f;

        /// <summary>The id of the car the player drives (one per car, not per model), or null on foot, on a bike, getting in or out.</summary>
        public Func<string> CarId;
        /// <summary>The pause menu is up: the radio plays on, quiet and dulled (the browser's stale-update state).</summary>
        public Func<bool> Paused;
        /// <summary>False while the controls are held (loading, the menu): the dial keys are not read.</summary>
        public bool ReadKeys = true;
        /// <summary>Unix seconds; the schedule's clock.</summary>
        public Func<double> Clock = () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;
        /// <summary>Every source muted (automated runs; tests).</summary>
        public bool Mute;
        /// <summary>Crossfade between clips in seconds (radio.js TIERS: HIGH 0.5, MEDIUM 0.35, LOW and MINIMAL none, no muffle).</summary>
        public float Crossfade = 0.5f;
        public bool Muffle = true;

        public IReadOnlyList<RadioStation> Stations => stations;
        public RadioTuner Tuner { get; private set; }
        public RadioStation Station => Tuner?.Station;
        public bool InCar => Tuner?.Car != null;
        public string Problem { get; private set; }
        /// <summary>The clip on air (null between clips, off, or out of the car).</summary>
        public RadioClip OnAir => live >= 0 && slots[live].Source.isPlaying ? slots[live].Clip : null;
        public AudioSource LiveSource => live >= 0 ? slots[live].Source : null;
        /// <summary>Seconds into the clip the schedule says should be playing now.</summary>
        public double ScheduledOffset => hasCursor && Station != null ? Station.Schedule.Time(Clock()) - cursor.StartsAt : 0;
        public float Fader => fader;
        public string ToastText { get; private set; } = "";
        public bool ToastShown => toastUntil > Time.unscaledTime;
        public int Tunes { get; private set; }

        sealed class Slot
        {
            public AudioSource Source;
            public AudioLowPassFilter Filter;
            public RadioClip Clip;
            public float Gain, Target, Rate;
        }

        readonly List<RadioStation> stations = new List<RadioStation>();
        readonly Slot[] slots = new Slot[2];
        int live = -1;
        RadioCursor cursor;
        bool hasCursor;
        // the clip being fetched for the cursor (Resources.LoadAsync, then LoadAudioData) and how it fades in
        ResourceRequest request;
        AudioClip pending;
        RadioCursor pendingCursor;
        float pendingFade;
        // the next clip, fetched ahead
        ResourceRequest ahead;
        string aheadPath;
        float fader, cutoff = OpenHz;
        AudioSource noise;
        AudioClip staticClip;
        float toastUntil;
        VisualElement toast;
        Label toastFreq, toastName, toastMeta;
        PanelSettings panelSettings;

        public static CarRadio Create(Transform parent, Func<string> carId, string tier)
        {
            var go = new GameObject("Car radio");
            go.transform.SetParent(parent, false);
            var radio = go.AddComponent<CarRadio>();
            radio.CarId = carId;
            radio.SetTier(tier);
            return radio;
        }

        public void SetTier(string tier)
        {
            switch ((tier ?? "").ToUpperInvariant())
            {
                case "HIGH": Crossfade = 0.5f; Muffle = true; break;
                case "MEDIUM": Crossfade = 0.35f; Muffle = true; break;
                default: Crossfade = 0f; Muffle = false; break;
            }
        }

        void Awake()
        {
            Mute = Mute || Automated();
            var problems = new List<string>();
            stations.AddRange(RadioStations.Load(problems));
            if (problems.Count > 0) Problem = string.Join("; ", problems);
            if (problems.Count > 0) Debug.LogWarning("[radio] " + Problem);
            Tuner = new RadioTuner(stations, (uint)UnityEngine.Random.Range(int.MinValue, int.MaxValue));
            for (int i = 0; i < slots.Length; i++)
            {
                var go = new GameObject("Radio slot " + i);
                go.transform.SetParent(transform, false);
                var source = Source(go);
                slots[i] = new Slot { Source = source, Filter = go.AddComponent<AudioLowPassFilter>() };
                slots[i].Filter.cutoffFrequency = OpenHz;
            }
            noise = Source(gameObject);
            staticClip = Static();
        }

        static AudioSource Source(GameObject go)
        {
            var s = go.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.loop = false;
            s.spatialBlend = 0f;
            s.volume = 0f;
            s.ignoreListenerPause = true; // the radio plays on, quietly, behind the pause menu
            s.bypassReverbZones = true;
            return s;
        }

        /// <summary>The same rule as the automation mute (lane silent-tests): batch mode, a test run, a smoke, OPENCITY_MUTE, a private desktop.</summary>
        public static bool Automated()
        {
            if (Application.isBatchMode) return true;
            string mute = Environment.GetEnvironmentVariable("OPENCITY_MUTE")?.Trim();
            if (mute == "0" || string.Equals(mute, "false", StringComparison.OrdinalIgnoreCase)) return false;
            if (mute == "1" || string.Equals(mute, "true", StringComparison.OrdinalIgnoreCase) || string.Equals(mute, "yes", StringComparison.OrdinalIgnoreCase)) return true;
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("OPENCITY_DESKTOP"))) return true;
            foreach (string a in Environment.GetCommandLineArgs())
                if (a == "-runTests" || a == "--smoke" || a == "-opencity-mute") return true;
            return false;
        }

        // a 0.3 s burst of seeded white noise with a quick attack and an exponential tail (radio.js staticBurst)
        static AudioClip Static()
        {
            const int rate = 48000;
            int n = Mathf.RoundToInt(StaticSeconds * rate);
            var data = new float[n];
            uint a = 0x5eed;
            for (int i = 0; i < n; i++)
            {
                a += 0x6D2B79F5; uint t = a; t = (t ^ (t >> 15)) * (t | 1); t ^= t + (t ^ (t >> 7)) * (t | 61);
                float u = ((t ^ (t >> 14)) / 4294967296f) * 2f - 1f, s = i / (float)rate;
                data[i] = u * Mathf.Min(1f, s / 0.01f) * Mathf.Exp(-s / 0.12f);
            }
            var clip = AudioClip.Create("radio-static", n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        void Update()
        {
            string id = CarId?.Invoke();
            if (id != Tuner.Car)
            {
                if (Tuner.Car != null) Exit();
                if (id != null) Enter(id);
            }
            if (InCar && ReadKeys && stations.Count > 0)
            {
                var kb = Keyboard.current;
                var pad = Gamepad.current;
                int step = 0;
                if (kb != null && kb.periodKey.wasPressedThisFrame || pad != null && pad.dpad.right.wasPressedThisFrame) step++;
                if (kb != null && kb.commaKey.wasPressedThisFrame || pad != null && pad.dpad.left.wasPressedThisFrame) step--;
                if (step != 0) Step(step);
            }
            float dt = Time.unscaledDeltaTime;
            bool paused = InCar && Paused != null && Paused();
            float target = InCar && Station != null ? (paused ? 0.3f : 1f) : 0f;
            fader = Mathf.MoveTowards(fader, target, dt / (target < fader ? (InCar ? 0.25f : ExitFadeSeconds) : EnterFadeSeconds));
            float wantCutoff = !InCar ? ClosedHz : paused ? PausedHz : OpenHz;
            cutoff = Muffle ? Mathf.Lerp(cutoff, wantCutoff, 1f - Mathf.Exp(-dt / 0.25f)) : OpenHz;
            if (!InCar && fader <= 0f) StopAll();
            else if (InCar && Station != null) Play();
            float volume = RadioVolume.Radio * fader * (float)(Station?.Gain ?? 1);
            foreach (var slot in slots)
            {
                slot.Gain = Mathf.MoveTowards(slot.Gain, slot.Target, slot.Rate * dt);
                slot.Source.volume = slot.Gain * volume;
                slot.Source.mute = Mute;
                slot.Filter.enabled = Muffle;
                slot.Filter.cutoffFrequency = cutoff;
                if (slot.Target <= 0f && slot.Gain <= 0f && slot.Source.isPlaying) slot.Source.Stop();
            }
            noise.mute = Mute;
            if (toast != null && toastUntil <= Time.unscaledTime && toast.style.display != DisplayStyle.None) toast.style.display = DisplayStyle.None;
            else if (toast != null && ToastShown) toast.style.opacity = Mathf.Clamp01((toastUntil - Time.unscaledTime) / (ToastSeconds * 0.15f));
        }

        public void Enter(string id)
        {
            Tuner.Enter(id);
            Tune(true);
        }

        public void Exit()
        {
            Tuner.Exit();
            hasCursor = false;
            request = null;
            pending = null;
        }

        /// <summary>One click of the dial; false when not in a car.</summary>
        public bool Step(int direction)
        {
            if (!Tuner.Step(direction)) return false;
            Tune(true);
            return true;
        }

        void Tune(bool announce)
        {
            Tunes++;
            foreach (var slot in slots) Fade(slot, 0f, 0.12f);
            live = -1;
            hasCursor = false;
            request = null;
            pending = null;
            if (announce) ShowToast();
            var station = Station;
            if (station == null) return;
            if (!Mute) noise.PlayOneShot(staticClip, StaticLevel * RadioVolume.Radio);
            Queue(station.Schedule.Locate(station.Schedule.Time(Clock())), 0.25f);
        }

        void Queue(in RadioCursor cur, float fade)
        {
            pendingCursor = cur;
            pendingFade = fade;
            hasCursor = true;
            cursor = cur;
            string path = RadioStations.ResourcePath(cur.Clip);
            pending = null;
            request = path != null ? (path == aheadPath && ahead != null ? ahead : Resources.LoadAsync<AudioClip>(path)) : null;
            if (request == null) Debug.LogWarning($"[radio] {Station?.Id}: a clip without a source");
        }

        void Play()
        {
            var schedule = Station.Schedule;
            double now = schedule.Time(Clock());
            if (request != null && request.isDone)
            {
                pending = request.asset as AudioClip;
                request = null;
                if (pending == null) { Debug.LogWarning($"[radio] no clip at Resources/{RadioStations.ResourcePath(pendingCursor.Clip)}"); hasCursor = false; return; }
                if (pending.loadState == AudioDataLoadState.Unloaded) pending.LoadAudioData();
            }
            if (pending != null && pending.loadState != AudioDataLoadState.Loading)
            {
                if (pending.loadState == AudioDataLoadState.Failed) { pending = null; hasCursor = false; return; }
                double offset = now - pendingCursor.StartsAt;
                if (offset >= pendingCursor.Clip.Duration - 0.25) { var next = schedule.Next(pendingCursor); pending = null; Queue(next, 0.05f); return; }
                int to = live < 0 ? 0 : 1 - live;
                var slot = slots[to];
                slot.Source.Stop();
                slot.Source.clip = pending;
                slot.Clip = pendingCursor.Clip;
                slot.Source.time = Mathf.Clamp((float)offset, 0f, Mathf.Max(0f, pending.length - 0.05f));
                slot.Source.Play();
                slot.Gain = 0f;
                Fade(slot, 1f, Mathf.Max(0.02f, pendingFade));
                if (live >= 0) Fade(slots[live], 0f, Mathf.Max(0.03f, pendingFade));
                live = to;
                pending = null;
                aheadPath = null;
                ahead = null;
            }
            if (live < 0 || request != null || pending != null) return;
            double left = cursor.EndsAt - now;
            // fetch the next clip 10 s ahead, start it a crossfade before this one ends (or the moment this one ran out)
            if (left < 10 && aheadPath == null)
            {
                var next = schedule.Next(cursor);
                aheadPath = RadioStations.ResourcePath(next.Clip);
                if (aheadPath != null) ahead = Resources.LoadAsync<AudioClip>(aheadPath);
            }
            if (left <= Crossfade || !slots[live].Source.isPlaying) Queue(schedule.Next(cursor), Crossfade > 0 ? Crossfade : 0.05f);
        }

        static void Fade(Slot slot, float target, float seconds)
        {
            slot.Target = target;
            slot.Rate = 1f / Mathf.Max(0.01f, seconds);
        }

        void StopAll()
        {
            foreach (var slot in slots)
            {
                slot.Gain = slot.Target = 0f;
                if (slot.Source.isPlaying) slot.Source.Stop();
            }
            live = -1;
        }

        // ---- the toast: frequency, name, genre and mood, top left under the HUD's first line (radio.js showToast) ----
        void ShowToast()
        {
            var station = Station;
            if (toast == null) BuildToast();
            ToastText = station != null ? $"{station.Frequency} {station.Name}" : "OFF Radio off";
            toastFreq.text = station != null ? station.Frequency : "OFF";
            toastName.text = station != null ? station.Name : "Radio off";
            toastMeta.text = station != null ? string.Join(" · ", new[] { station.Genre, station.Mood }).Trim(' ', '·').ToUpperInvariant() : "";
            Color accent = station != null && ColorUtility.TryParseHtmlString(station.Color, out Color c) ? c : new Color(0.6f, 0.65f, 0.64f);
            toastFreq.style.color = accent;
            toast.style.borderLeftColor = accent;
            toast.style.display = DisplayStyle.Flex;
            toast.style.opacity = 1f;
            toastUntil = Time.unscaledTime + ToastSeconds;
        }

        void BuildToast()
        {
            var asset = Resources.Load<PanelSettings>(HudPanel.SettingsResource);
            panelSettings = asset != null ? Instantiate(asset) : ScriptableObject.CreateInstance<PanelSettings>();
            panelSettings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panelSettings.referenceResolution = HudPanel.Reference;
            panelSettings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            panelSettings.match = 0.5f;
            panelSettings.sortingOrder = 20;
            panelSettings.clearColor = false;
            var document = gameObject.AddComponent<UIDocument>();
            document.panelSettings = panelSettings;
            var root = document.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;
            root.style.position = Position.Absolute;
            root.style.left = root.style.right = root.style.top = root.style.bottom = 0;
            toast = new VisualElement { name = "radio-toast", pickingMode = PickingMode.Ignore };
            toast.style.position = Position.Absolute;
            toast.style.left = 28;
            toast.style.top = 28 + 74;
            toast.style.paddingTop = toast.style.paddingBottom = 10;
            toast.style.paddingLeft = 14;
            toast.style.paddingRight = 18;
            toast.style.backgroundColor = new Color(20f / 255f, 30f / 255f, 33f / 255f, 0.86f);
            toast.style.borderLeftWidth = 4;
            var top = new VisualElement { pickingMode = PickingMode.Ignore };
            top.style.flexDirection = FlexDirection.Row;
            top.style.alignItems = Align.FlexEnd;
            toast.Add(top);
            toastFreq = Text(top, "radio-freq", 25, true);
            toastFreq.style.marginRight = 12;
            toastName = Text(top, "radio-name", 23, true);
            toastMeta = Text(toast, "radio-meta", 14, false);
            toastMeta.style.marginTop = 4;
            toastMeta.style.color = new Color(0xbd / 255f, 0xc9 / 255f, 0xc5 / 255f);
            toastMeta.style.letterSpacing = 1.2f;
            root.Add(toast);
        }

        static Label Text(VisualElement parent, string name, float size, bool bold)
        {
            var l = new Label { name = name, pickingMode = PickingMode.Ignore };
            l.style.fontSize = size;
            l.style.color = new Color(0xf7 / 255f, 0xf5 / 255f, 0xef / 255f);
            l.style.marginLeft = l.style.marginRight = l.style.marginTop = l.style.marginBottom = 0;
            l.style.paddingLeft = l.style.paddingRight = l.style.paddingTop = l.style.paddingBottom = 0;
            if (bold) l.style.unityFontStyleAndWeight = FontStyle.Bold;
            parent.Add(l);
            return l;
        }

        void OnDestroy()
        {
            if (panelSettings != null) Destroy(panelSettings);
            if (staticClip != null) Destroy(staticClip);
        }
    }
}
