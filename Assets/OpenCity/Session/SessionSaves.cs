using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using GameSystems.PlayerState;
using GameSystems.Saves;
using OpenCity.City;
using OpenCity.CityData;
using OpenCity.Look;
using OpenCity.Player;
using OpenCity.Tiers;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.UIElements;

namespace OpenCity.Session
{
    /// <summary>Where the save files live, and how a slot reads in a menu.</summary>
    public static class GameSaves
    {
        public const string FolderName = "saves";

        /// <summary>The player's own saves: &lt;persistentDataPath&gt;/saves (on Windows %USERPROFILE%\AppData\LocalLow\&lt;company&gt;\&lt;product&gt;\saves).</summary>
        public static string PlayerFolder => Path.Combine(Application.persistentDataPath, FolderName);

        /// <summary>An automated run's saves when it names no folder: never the player's own.</summary>
        public static string AutomationFolder => Path.Combine(Application.temporaryCachePath, "automation-saves");

        /// <summary>The folder for a session: the one asked for, else an automated run's, else the player's.</summary>
        public static string FolderFor(string asked, bool unattended) => !string.IsNullOrEmpty(asked) ? asked : unattended ? AutomationFolder : PlayerFolder;

        /// <summary>"0:13" played (hours:minutes).</summary>
        public static string Played(double seconds)
        {
            long m = (long)Math.Max(0, seconds) / 60;
            return (m / 60).ToString(CultureInfo.InvariantCulture) + ":" + (m % 60).ToString("00", CultureInfo.InvariantCulture);
        }

        /// <summary>A slot as a menu row: the title ("Slot 1"), the value on the right (when it was saved, "Empty", "Unreadable")
        /// and the line under it (where, cash, missions, time played; or why it cannot be read).</summary>
        public static (string label, string value, string note) Describe(SaveSlot slot, DateTime? nowLocal = null)
        {
            switch (slot.Status)
            {
                case SaveStatus.Missing: return (slot.Title, "Empty", "");
                case SaveStatus.Corrupt: return (slot.Title, "Unreadable", slot.Problem ?? "");
                case SaveStatus.OtherVersion: return (slot.Title, "Other version", slot.Problem ?? "");
            }
            var s = slot.Save;
            DateTime local = s.SavedUtc.Kind == DateTimeKind.Utc ? s.SavedUtc.ToLocalTime() : s.SavedUtc;
            DateTime now = nowLocal ?? DateTime.Now;
            string when = local.Date == now.Date ? "Today " + local.ToString("HH:mm", CultureInfo.InvariantCulture) : local.ToString("d MMM HH:mm", CultureInfo.InvariantCulture);
            int passed = s.MissionsPassed;
            var parts = new List<string>();
            if (!string.IsNullOrEmpty(s.Area)) parts.Add(s.Area);
            parts.Add(Wallet.Format(s.Cash));
            parts.Add(passed == 1 ? "1 mission" : passed + " missions");
            parts.Add(Played(s.PlaySeconds) + " played");
            if (slot.IsAuto && !string.IsNullOrEmpty(s.Note)) parts.Add(s.Note);
            return (slot.Title, when, string.Join(" · ", parts));
        }
    }

    /// <summary>
    /// The session's saves (BACKLOG 28, 29, 70): what a save keeps of the game (<see cref="Capture"/>: where the player stands, his
    /// cash, health and armour, his guns and their ammunition, the missions passed, the car he last drove and where it stands, and
    /// the cars he owns (lane garages: <see cref="GarageHost"/>, in their garages or where he left them)) and putting it back (<see cref="Load"/>: behind a fade, the city round the place loaded first, the
    /// running mission and the wanted level gone). F5 quick-saves and F9 quick-loads, both through the autosave slot, which a
    /// passed mission also writes; a save is refused while wanted or in a mission (<see cref="SaveRules"/>). A line at the top of
    /// the HUD says what happened. The files: <see cref="GameSaves"/>, <see cref="SaveStore"/>.
    /// </summary>
    public sealed class SessionSaves
    {
        /// <summary>How long a line at the top of the HUD shows (s) and fades (s).</summary>
        public const float ToastSeconds = 2.6f, ToastFade = 0.5f;
        /// <summary>The fade to black and back of a load (s).</summary>
        public const float FadeSeconds = 0.35f;
        /// <summary>Tiles within this of the place loaded (m) are in before the player stands there.</summary>
        public const float LoadAround = 260f;
        /// <summary>The longest a load waits for those tiles (s, real time).</summary>
        public const float TileWait = 20f;

        readonly PlaySession s;
        public SaveStore Store { get; }
        /// <summary>The car the player drove last (the one a save keeps; null when none or gone).</summary>
        public PlayerCar LastCar { get; private set; }
        /// <summary>Time played: the loaded save's and this session's since (s, the menu's pauses not counted).</summary>
        public double PlaySeconds { get; private set; }
        /// <summary>The live save's flags (BACKLOG 65: "tip.cars" and the other first-run tips shown); a save keeps them, a load
        /// replaces them, a new game starts with none.</summary>
        public readonly SortedSet<string> Flags = new SortedSet<string>(StringComparer.Ordinal);
        /// <summary>A load is under way (the screen goes black, the city round the place comes in).</summary>
        public bool Loading { get; private set; }
        /// <summary>The fade of a load, 0 to 1 (the session draws it with the others).</summary>
        public float Fade { get; private set; }
        public int Saves { get; private set; }
        public int Loads { get; private set; }
        public int Refusals { get; private set; }
        public string LastRefusal { get; private set; }
        /// <summary>The slot and the save written last.</summary>
        public string LastSlot { get; private set; }
        public SaveGame LastSave { get; private set; }
        /// <summary>The save put back last and how far from its place the player stood after (m; NaN before any load).</summary>
        public SaveGame LastLoaded { get; private set; }
        public float LastLoadError { get; private set; } = float.NaN;
        /// <summary>The line at the top of the HUD now ("" when none).</summary>
        public string Toast => toast;

        string toast = "";
        bool toastBad;
        float toastAt = float.NegativeInfinity;
        string autosaveNote;
        Label toastLabel;

        public SessionSaves(PlaySession session, string folder)
        {
            s = session ?? throw new ArgumentNullException(nameof(session));
            Store = new SaveStore(folder);
            if (s.Missions != null && s.Missions.Director != null) s.Missions.Director.Passed += OnPassed;
            if (s.Missions != null && s.Missions.Panel != null) AttachToast(s.Missions.Panel.View.Root);
        }

        // ---- what the player is doing ----

        /// <summary>The facts a save is judged by; <paramref name="fromMenu"/>: the pause menu asks (it is open then, which is fine).</summary>
        public SaveFacts Facts(bool fromMenu = false)
        {
            var crime = s.Crime;
            bool down = s.Downed != null && s.Downed.Down;
            bool police = s.Police != null && (s.Police.Holding || s.Police.Fade > 0.001f);
            bool outfit = s.Outfit != null && s.Outfit.Fade > 0.001f;
            bool menu = !fromMenu && s.Menu != null && s.Menu.Open || s.Map != null && s.Map.Open;
            bool bike = s.BikeEntry != null && s.BikeEntry.State != OpenCity.TwoWheel.Ride.BikeEntry.Phase.OnFoot && s.BikeEntry.State != OpenCity.TwoWheel.Ride.BikeEntry.Phase.Riding;
            return new SaveFacts
            {
                Wanted = crime != null && (crime.Stars > 0 || crime.Level.PendingCount > 0),
                InMission = s.Missions != null && s.Missions.Director != null && s.Missions.Director.Mission != null,
                Busy = !s.Ready || Loading || down || police || outfit || menu || bike || s.Vitals.Dead,
            };
        }

        // ---- saving ----

        /// <summary>The game as a save now (<paramref name="made"/>: <see cref="SaveGame.ByMenu"/> and the rest).</summary>
        public SaveGame Capture(string made, string note = null)
        {
            var save = new SaveGame
            {
                Made = made,
                Note = note,
                SavedUtc = DateTime.UtcNow,
                PlaySeconds = PlaySeconds,
                Area = s.Missions != null ? s.Missions.District : null,
                Health = s.Vitals.Health,
                Armour = s.Vitals.Armour,
                Cash = s.Wallet.Cash,
                Hour = s.Clock != null && s.Clock.Following ? s.Clock.Hour : (double?)null,
            };
            // where he stands: on foot his feet; in a car or on a bike the street beside it (a load puts him there on foot)
            Transform me = s.Motor.transform;
            Vector3 at = me.position, facing = me.forward;
            var car = s.Car;
            var bike = s.Bike;
            if (car != null && car.Model != null)
            {
                at = car.Model.position - Flat(car.Model.right) * (car.Data.DimensionsM.x * 0.5f + 0.7f);
                facing = car.Model.forward;
            }
            else if (bike != null)
            {
                at = bike.transform.position - Flat(bike.transform.right) * 1.1f;
                facing = bike.transform.forward;
            }
            save.Player = Place(at, facing);
            var w = s.Weapons;
            if (w != null && w.Slots != null)
                for (int slot = 1; slot <= w.Slots.Count; slot++)
                {
                    string id = w.Slots.At(slot);
                    if (id == null) continue;
                    var ammo = w.Ammo(id);
                    save.Weapons.Add(new SavedWeapon { Slot = slot, Id = id, Rounds = ammo?.Rounds ?? 0, Reserve = ammo?.Reserve ?? 0 });
                }
            if (s.Missions != null && s.Missions.Director != null)
                foreach (var m in s.Missions.Director.Completed.OrderBy(p => p.Key, StringComparer.Ordinal))
                    save.Missions.Add(new SavedMission { Id = m.Key, Passes = m.Value });
            foreach (string f in Flags) save.Flags.Add(f);
            var last = LiveLastCar();
            if (last != null && (s.Garages == null || !s.Garages.Owns(last)))
                save.Cars.Add(new SavedCar { Model = last.Data.Id, Paint = last.Paint, Place = Place(last.Model.position, last.Model.forward), Role = SavedCar.LastDriven });
            if (s.Garages != null) save.Cars.AddRange(s.Garages.Saved());
            return save;
        }

        /// <summary>A save into <paramref name="slot"/> from the pause menu (refused while wanted, in a mission or busy).</summary>
        public bool SaveTo(string slot) => Write(slot, SaveGame.ByMenu, null, fromMenu: true);

        /// <summary>F5: a save into the autosave slot (refused while wanted, in a mission or busy).</summary>
        public bool QuickSave() => Write(SaveStore.Auto, SaveGame.ByQuickSave, "Quick-save", fromMenu: false);

        bool Write(string slot, string made, string note, bool fromMenu)
        {
            string refusal = SaveRules.SaveRefusal(Facts(fromMenu));
            if (refusal != null)
            {
                Refusals++;
                LastRefusal = refusal;
                Say(refusal, true);
                Debug.Log($"[saves] {SaveStore.TitleOf(slot)} refused: {refusal}");
                return false;
            }
            return WriteNow(slot, made, note);
        }

        bool WriteNow(string slot, string made, string note)
        {
            SaveGame save;
            try
            {
                save = Capture(made, note);
                Store.Write(slot, save);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[saves] {SaveStore.TitleOf(slot)} could not be written to {Store.Folder}: {e.Message}");
                Say("Save failed", true);
                return false;
            }
            Saves++;
            LastSlot = slot;
            LastSave = save;
            Say(made == SaveGame.ByMission ? "Autosaved" : made == SaveGame.ByQuickSave ? "Quick-saved" : "Game saved · " + SaveStore.TitleOf(slot), false);
            Debug.Log(FormattableString.Invariant($"[saves] {SaveStore.TitleOf(slot)} written ({made}): JS ({save.Player.X:0.0}, {save.Player.Z:0.0}), ${save.Cash}, health {save.Health:0.#}, armour {save.Armour:0.#}, {save.MissionsPassed} missions, {save.Cars.Count} cars"));
            return true;
        }

        /// <summary>An autosave for the game's own reasons (lane garages: a car stored), refused like F5 (while wanted, in a mission,
        /// busy); <paramref name="said"/> is the line shown when it was written.</summary>
        public bool Autosave(string note, string said)
        {
            string refusal = SaveRules.SaveRefusal(Facts());
            if (refusal != null) { Debug.Log($"[saves] autosave ({note}) skipped: {refusal}"); return false; }
            if (!WriteNow(SaveStore.Auto, GarageHost.ByGarage, note)) return false;
            if (!string.IsNullOrEmpty(said)) Say(said, false);
            return true;
        }

        /// <summary>A line at the top of the HUD from elsewhere in the game (red when <paramref name="bad"/>).</summary>
        public void Notice(string text, bool bad) => Say(text, bad);

        void OnPassed(GameSystems.Missions.MissionDefinition mission, int payout) => autosaveNote = "Mission passed: " + mission.Name;

        // ---- loading ----

        /// <summary>F9: the autosave slot back (quick-save or the last mission passed).</summary>
        public bool QuickLoad() => LoadFrom(SaveStore.Auto);

        /// <summary>Starts loading <paramref name="slot"/>; false (and a line on the HUD) when it is empty, unreadable or the game is busy.</summary>
        public bool LoadFrom(string slot, bool fromMenu = false)
        {
            string refusal = SaveRules.LoadRefusal(Facts(fromMenu));
            if (refusal != null) { Say(refusal, true); return false; }
            var read = Store.Read(slot);
            if (!read.Ok)
            {
                string why = read.Empty ? (slot == SaveStore.Auto ? "No quick-save yet" : SaveStore.TitleOf(slot) + " is empty") : SaveStore.TitleOf(slot) + " cannot be loaded";
                if (!read.Empty) Debug.LogWarning($"[saves] {SaveStore.TitleOf(slot)}: {read.Status} ({read.Problem})");
                Say(why, true);
                return false;
            }
            s.StartCoroutine(Guarded(PlaySession.Flat(Load(read.Save, fade: true))));
            return true;
        }

        /// <summary><paramref name="steps"/> run with an exception caught: the load is given up, the screen comes back and the
        /// player has the controls again where he is (the error is in the log; a smoke counts it).</summary>
        IEnumerator Guarded(IEnumerator steps)
        {
            for (;;)
            {
                bool more;
                try { more = steps.MoveNext(); }
                catch (Exception e)
                {
                    Debug.LogException(e);
                    Loading = false;
                    Fade = 0f;
                    if (s.Motor != null) s.Motor.enabled = true;
                    s.Hold(false);
                    Say("Load failed", true);
                    yield break;
                }
                if (!more) yield break;
                yield return steps.Current;
            }
        }

        /// <summary>
        /// Puts <paramref name="save"/> back. With <paramref name="fade"/> the screen goes black first and the controls are held
        /// (in play); without, the loading screen covers it (the session's start from a save).
        /// </summary>
        public IEnumerator Load(SaveGame save, bool fade)
        {
            if (save == null || Loading) yield break;
            Loading = true;
            float started = Time.realtimeSinceStartup;
            if (fade)
            {
                s.Hold(true);
                for (float t = 0f; t < FadeSeconds; t += Time.unscaledDeltaTime) { Fade = Mathf.Clamp01(t / FadeSeconds); yield return null; }
                Fade = 1f;
            }
            // out of the car where it stands, the mission and the wanted level gone with the world they were in
            if (s.CarEntry != null && s.CarEntry.State != CarEntry.Phase.OnFoot) s.CarEntry.Cancel();
            s.Missions?.Director?.Abandon();
            if (s.Police != null) s.Police.StandDown();
            else s.Crime?.ClearWanted();

            if (save.Hour is double hour) s.Clock?.SetHour(hour); // the time he saved at (none in an older save: the clock goes on)

            // the city round the place first: the player waits there, frozen, until its tiles are in
            Vector3 rough = s.City.Engine(save.Player.X, save.Player.Y, save.Player.Z);
            var bike = s.Bike;
            Quaternion yaw = Quaternion.Euler(0f, CityPlacement.YawDegrees(save.Player.Yaw), 0f);
            if (bike != null) bike.Place(rough + Vector3.up * 0.3f, yaw);
            else s.Motor.Teleport(rough + Vector3.up * 0.3f, yaw.eulerAngles.y);
            bool motorWas = s.Motor.enabled;
            if (bike == null) s.Motor.enabled = false;
            var streamer = s.City.Streamer;
            var keys = s.City.Manifest.tiles.Where(t => CityManifest.Distance(t, save.Player.X, save.Player.Z) <= LoadAround).Select(t => t.key).ToList();
            var tiles = streamer.LoadAll(keys);
            for (float until = Time.realtimeSinceStartup + TileWait; Time.realtimeSinceStartup < until;)
            {
                if (!tiles.MoveNext()) break;
                yield return tiles.Current;
            }
            if (!streamer.AllLoaded(keys)) Debug.LogWarning($"[saves] the city round JS ({save.Player.X:0}, {save.Player.Z:0}) was not in after {TileWait:0} s");
            yield return null; // the floating origin follows the player before the ground is read
            Physics.SyncTransforms();

            // his state
            Put(s.Vitals, save.Health, save.Armour);
            s.Wallet.Restore(save.Cash);
            var w = s.Weapons;
            if (w != null && w.Slots != null)
            {
                w.Slots.Holster();
                for (int slot = 1; slot <= w.Slots.Count; slot++) w.Slots.Set(slot, null);
                foreach (var g in save.Weapons)
                {
                    if (!w.Manifest.Has(g.Id) || g.Slot < 1 || g.Slot > w.Slots.Count) continue;
                    w.Slots.Set(g.Slot, g.Id);
                    w.SetAmmo(g.Id, g.Rounds, g.Reserve);
                }
            }
            s.Missions?.Director?.RestorePasses(save.Missions.Select(m => new KeyValuePair<string, int>(m.Id, m.Passes)));
            Flags.Clear();
            Flags.UnionWith(save.Flags);
            s.Tips?.Loaded(Flags);
            s.Garages?.Restore(save.Cars);
            foreach (var c in save.Cars) if (c.Role != SavedCar.Owned) PutCar(c);

            // and where he stands: on the street there, clear of what stands on it now
            Vector3 ground = Ground(save.Player.X, save.Player.Y, save.Player.Z);
            Vector3 spot = Clear(ground);
            if (bike != null) bike.Place(spot + Vector3.up * 0.05f, yaw);
            else
            {
                s.Motor.enabled = motorWas;
                s.Motor.Teleport(spot + Vector3.up * 0.02f, yaw.eulerAngles.y);
            }
            if (s.Feet != null) s.Feet.FlushStances();
            if (s.Follow != null) s.Follow.Snap();
            s.Garages?.Settle(); // his cars round the place come back now, under the fade
            PlaySeconds = save.PlaySeconds;
            LastLoaded = save;
            Loads++;
            yield return null;
            Vector2 js = s.City.Js(s.Motor.transform.position);
            LastLoadError = new Vector2(js.x - (float)save.Player.X, js.y - (float)save.Player.Z).magnitude;
            Debug.Log(FormattableString.Invariant($"[saves] loaded a {save.Made} save in {Time.realtimeSinceStartup - started:0.0} s: JS ({save.Player.X:0.0}, {save.Player.Z:0.0}), {LastLoadError:0.00} m off, ${save.Cash}, health {save.Health:0.#}, armour {save.Armour:0.#}, {save.MissionsPassed} missions, {save.Cars.Count} cars, {keys.Count} tiles"));
            if (fade)
            {
                for (float t = 0f; t < FadeSeconds; t += Time.unscaledDeltaTime) { Fade = 1f - Mathf.Clamp01(t / FadeSeconds); yield return null; }
                Fade = 0f;
                s.Hold(false);
            }
            Loading = false;
            Say("Loaded", false);
        }

        /// <summary>Health and armour set outright (Vitals has no setter: full health less a hit taken with no armour, then the armour).</summary>
        public static void Put(Vitals v, double health, double armour)
        {
            v.Restore(0);
            double hit = v.MaxHealth - Math.Min(v.MaxHealth, Math.Max(1e-3, health));
            if (hit > 0) v.Damage(hit, "load");
            v.AddArmour(armour);
        }

        /// <summary>A saved car where it stood: the session's car of that model and paint moved there, or a new one. Out of the
        /// player's reach it rests (kinematic) until he comes near, as every unused car does.</summary>
        void PutCar(SavedCar saved)
        {
            bool Free(PlayerCar c) => c != null && c.Model != null && c.Data != null && c.Data.Id == saved.Model && c != s.Car && (s.Garages == null || !s.Garages.Owns(c));
            PlayerCar car = s.Cars.FirstOrDefault(c => Free(c) && c.Paint == saved.Paint) ?? s.Cars.FirstOrDefault(Free);
            Vector3 at = Ground(saved.Place.X, saved.Place.Y, saved.Place.Z) + Vector3.up * 0.1f;
            Quaternion rotation = CitySetup.UnityYaw(saved.Place.Yaw);
            if (car == null)
            {
                try { car = PlayerCar.Spawn(saved.Model, at, rotation, null, string.IsNullOrEmpty(saved.Paint) ? PlayerCar.DefaultPaint : saved.Paint); }
                catch (Exception e) { Debug.LogWarning($"[saves] the saved {saved.Model} cannot be made: {e.Message}"); return; }
                OpenCity.MissionCars.CarVehicleLeg.Park(car);
                CarEntry.Register(car);
                s.Cars.Add(car);
            }
            else
            {
                if (!car.enabled) { car.Rig.Body.isKinematic = false; car.enabled = true; }
                car.Place(at, rotation);
                OpenCity.MissionCars.CarVehicleLeg.Park(car);
            }
            LastCar = car;
        }

        /// <summary>The ground under a JS point at the saved height (from 2 m over it: not the awning or the bridge above), else the
        /// highest under 30 m over it, else the saved height.</summary>
        Vector3 Ground(double x, double y, double z)
        {
            Vector3 p = s.City.Engine(x, y, z);
            const int mask = Physics.DefaultRaycastLayers & ~PhysicsLayers.VehicleMask;
            if (Physics.Raycast(p + Vector3.up * 2f, Vector3.down, out RaycastHit near, 6f, mask, QueryTriggerInteraction.Ignore) && !Mine(near.collider)) p.y = near.point.y;
            else if (Physics.Raycast(p + Vector3.up * 30f, Vector3.down, out RaycastHit hit, 80f, mask, QueryTriggerInteraction.Ignore) && !Mine(hit.collider)) p.y = hit.point.y;
            return p;
        }

        bool Mine(Collider c)
        {
            Transform t = c.transform;
            return t.IsChildOf(s.Motor.transform) || (s.Bike != null && t.IsChildOf(s.Bike.transform));
        }

        /// <summary><paramref name="at"/>, or the nearest spot round it where the player's capsule touches nothing (a car parked there since, a wall).</summary>
        Vector3 Clear(Vector3 at)
        {
            if (Free(at)) return at;
            for (float r = 1.2f; r <= 4.8f; r += 1.2f)
                for (int i = 0; i < 8; i++)
                {
                    float a = i * Mathf.PI / 4f;
                    Vector2 js = s.City.Js(at + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * r);
                    Vector3 p = Ground(js.x, at.y, js.y);
                    if (Mathf.Abs(p.y - at.y) < 0.6f && Free(p)) return p;
                }
            return at;
        }

        readonly Collider[] touching = new Collider[16];

        /// <summary>Nothing but the player himself in his capsule at <paramref name="p"/> (feet 0.3 m up: kerbs and slopes do not count).</summary>
        bool Free(Vector3 p)
        {
            int n = Physics.OverlapCapsuleNonAlloc(p + Vector3.up * (PlayerMotor.Radius + 0.3f), p + Vector3.up * (PlayerMotor.Height - PlayerMotor.Radius), PlayerMotor.Radius + 0.1f, touching, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++) if (!Mine(touching[i])) return false;
            return true;
        }

        SavedPlace Place(Vector3 engine, Vector3 forward)
        {
            s.City.Origin.ToWorld(engine, out double x, out double y, out double z);
            Vector3 f = Flat(forward);
            return new SavedPlace(-x, y, z, Math.Atan2(-f.x, f.z));
        }

        static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.forward;
        }

        PlayerCar LiveLastCar() => LastCar != null && LastCar.Model != null && LastCar.Data != null ? LastCar : null;

        // ---- each frame ----

        /// <summary>The session's frame: play time, the car he drives, F5 / F9 (with the controls his and the menu shut), and the
        /// autosave of a mission passed once the game is in play again.</summary>
        public void Tick(bool keys)
        {
            if (Time.timeScale > 0f && !Loading) PlaySeconds += Time.unscaledDeltaTime;
            // a held-up driver's car he only sits in is not his yet (DriverReactions tows it once he walks off): his last car stays
            // the one he drove until he drives that one off (lane smoke-flakes)
            if (s.Car != null && s.CarEntry.State == CarEntry.Phase.Seated && (s.Drivers == null || !s.Drivers.Left.Contains(s.Car))) LastCar = s.Car;
            if (autosaveNote != null && !Facts().Busy && (s.Missions?.Director?.Mission == null))
            {
                string note = autosaveNote;
                autosaveNote = null;
                WriteNow(SaveStore.Auto, SaveGame.ByMission, note);
            }
            if (keys)
            {
                if (KeyBindings.Pressed(Act.QuickSave, Ctx.Global)) QuickSave();
                else if (KeyBindings.Pressed(Act.QuickLoad, Ctx.Global)) QuickLoad();
            }
            ShowToast();
        }

        // ---- the line at the top of the HUD ----

        void Say(string text, bool bad)
        {
            toast = text;
            toastBad = bad;
            toastAt = Time.unscaledTime;
            ShowToast();
        }

        void AttachToast(VisualElement root)
        {
            var bar = new VisualElement { name = "save-toast-bar", pickingMode = PickingMode.Ignore };
            bar.style.position = Position.Absolute;
            bar.style.left = 0; bar.style.right = 0; bar.style.top = 26;
            bar.style.alignItems = Align.Center;
            toastLabel = new Label("") { name = "save-toast", pickingMode = PickingMode.Ignore };
            toastLabel.style.fontSize = 20;
            toastLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            toastLabel.style.color = Page.Ink;
            toastLabel.style.backgroundColor = Page.Box;
            toastLabel.style.paddingLeft = toastLabel.style.paddingRight = 18;
            toastLabel.style.paddingTop = toastLabel.style.paddingBottom = 7;
            toastLabel.style.borderLeftWidth = 4;
            toastLabel.style.display = DisplayStyle.None;
            bar.Add(toastLabel);
            root.Add(bar);
        }

        void ShowToast()
        {
            float age = Time.unscaledTime - toastAt;
            bool on = toast.Length > 0 && age < ToastSeconds;
            if (!on && toast.Length > 0 && age >= ToastSeconds) toast = "";
            if (toastLabel == null) return;
            toastLabel.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            if (!on) return;
            if (toastLabel.text != toast) toastLabel.text = toast;
            toastLabel.style.opacity = Mathf.Clamp01((ToastSeconds - age) / ToastFade);
            toastLabel.style.borderLeftColor = toastBad ? (Color)new Color32(0xef, 0x88, 0x7f, 255) : Page.Accent;
        }

        public void Dispose()
        {
            if (s.Missions != null && s.Missions.Director != null) s.Missions.Director.Passed -= OnPassed;
        }
    }
}
