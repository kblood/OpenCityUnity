using System;
using System.Collections.Generic;
using System.Globalization;
using GameSystems.Missions;
using GameSystems.Phone;
using OpenCity.Missions;
using OpenCity.Player;
using UnityEngine;
using UnityEngine.InputSystem;

namespace OpenCity.Session
{
    /// <summary>
    /// The player's phone (lane phone, BACKLOG 71 and the cheap parts of 134) over GameSystems.Phone: contacts who give their missions,
    /// the list of jobs with how each stands, messages, the city map, quick-save, abandoning the running mission and the settings. T or
    /// LB + d-pad left (the phone binding) brings it up on foot, in a car and on a bike; the game goes on under it and every driving and
    /// walking control stays the player's (<see cref="PhoneKeys"/>).
    /// <para>A job taken by phone never moves the player: at the contact's ring it starts at once, elsewhere the GPS leads to the
    /// ring and the mission starts when they stop there. While wanted a contact says no, and on the way the start waits until the
    /// police are lost. With a mission running the others say so; the running one can be abandoned, a failed one tried again.</para>
    /// <para>It shuts by itself for a menu, a shop, an arrest, the player down or hurt, a gun out, getting in or out of anything, and
    /// does not open then (<see cref="PhoneRules"/>). The game hands in its state through the delegates, so it runs without a city.</para>
    /// </summary>
    public sealed class PhoneHost : MonoBehaviour
    {
        public const string Contacts = "contacts", Jobs = "jobs", Messages = "messages", Map = "map", Save = "save", Abandon = "abandon", Settings = "settings";
        /// <summary>The page of a mission ("job:corner-courier"), and the row on it that takes, starts, retries or cancels it.</summary>
        public const string JobPage = "job:", Go = "go";
        public const string WantedAnswer = "Not with the police after you. Lose them first.";

        public MissionDirector Director;
        public MissionContent Content;
        /// <summary>The player (JS frame), their speed (m/s), wanted or being reported, and what they are in the middle of.</summary>
        public Func<JsPoint> Player;
        public Func<double> Speed;
        public Func<bool> Wanted;
        public Func<PhoneFacts> Facts;
        /// <summary>Why quick-save would be refused, or null; the save; the map; the settings; the clock's hour; the district.</summary>
        public Func<string> SaveRefusal;
        public Func<bool> QuickSave;
        public Action ShowMap, ShowSettings, Holster, ClearWaypoint;
        public Func<double> Hour;
        public Func<string> District;
        /// <summary>A line at the top of the HUD (red when true).</summary>
        public Action<string, bool> Notice;
        /// <summary>In a car or on a bike; a save is being put back.</summary>
        public Func<bool> Driving, Loading;
        /// <summary>The mission whose contact writes first, once the player has the controls (a new player learns the phone's key from it), or null.</summary>
        public string Greeter;

        public PhoneMenu Menu { get; private set; }
        public readonly PhoneJobs Trip = new PhoneJobs();
        public readonly PhoneInbox Inbox = new PhoneInbox();
        public readonly PhoneKeys Keys = new PhoneKeys();
        public PhoneView View { get; private set; }
        public bool Open => Menu != null && Menu.Open;
        /// <summary>The frame the phone last shut (-1: never), and why ("" by the player).</summary>
        public int ClosedFrame { get; private set; } = -1;
        public string ClosedBy { get; private set; } = "";
        /// <summary>Esc belongs to the phone this frame (it shuts it; the pause menu stays away).</summary>
        public bool TakesEscape => Open || escapeFrame == Time.frameCount;
        /// <summary>How long a new message shows beside the shut phone (s).</summary>
        public const float ChipSeconds = 6f;
        public int Opened { get; private set; }

        int openedFrame = -1, escapeFrame = -1;
        float chipUntil, drawAt;
        /// <summary>The page is built again this often while nothing is pressed (distances, the clock), not every frame (s).</summary>
        const float DrawEvery = 0.1f;
        bool arrowsDrive, loading, hurt;
        JobStep told;

        public static PhoneHost Create(Transform parent)
        {
            var go = new GameObject("Phone");
            if (parent != null) go.transform.SetParent(parent, false);
            var host = go.AddComponent<PhoneHost>();
            host.Menu = new PhoneMenu(host.Build);
            host.View = PhoneView.Create(go);
            return host;
        }

        /// <summary>Follows the missions: a message when one is passed. Call once the delegates are set.</summary>
        public void Begin()
        {
            if (Director != null) Director.Passed += OnPassed;
        }

        void OnDestroy()
        {
            Keys.Release();
            if (Director != null) Director.Passed -= OnPassed;
        }

        // ---- up and down ----

        /// <summary>Brings the phone up (on <paramref name="page"/>); false when it may not be up now.</summary>
        public bool Show(string page = PhoneMenu.Home)
        {
            if (Open || Blocked(true) != null || Facts != null && Facts().Armed) return false; // aiming or firing
            Holster?.Invoke();
            hurt = false;
            openedFrame = Time.frameCount;
            Opened++;
            Keys.Take(arrowsDrive && Driving != null && Driving());
            Menu.Show(page);
            View.Chip(null);
            Draw();
            return true;
        }

        public void Hide(string why = "")
        {
            if (!Keys.Active && !Open) return;
            Menu.Close();
            Keys.Release();
            ClosedFrame = Time.frameCount;
            ClosedBy = why;
            View.Show(false);
        }

        /// <summary>The player was hurt: the phone goes away.</summary>
        public void Hurt() => hurt = true;

        string Blocked(bool opening)
        {
            var f = Facts != null ? Facts() : default;
            return PhoneRules.Blocked(f, opening);
        }

        void Update()
        {
            if (Menu == null || Time.timeScale <= 0f)
            {
                if (Open) Hide("screen");
                View?.Step(0f, false);
                return;
            }
            bool load = Loading != null && Loading();
            if (load && !loading) { Trip.Drop(); Inbox.Clear(); chipUntil = 0f; }
            loading = load;
            if (Greeter != null && Blocked(false) == null)
            {
                var m = Content?.Catalog.Find(Greeter);
                Greeter = null;
                if (m != null) Tell(m, "Got your number from the depot. Pick up the phone when you want work.");
            }
            Steering();
            Travel();
            if (Open)
            {
                string why = hurt ? "hurt" : Blocked(false);
                if (why != null) Hide(why);
                else if (Time.frameCount != openedFrame) Read();
                if (Open && Time.unscaledTime >= drawAt) Draw();
            }
            else if (KeyBindings.Pressed(Act.Phone, Ctx.Global)) Show();
            hurt = false;
            bool free = !Open && Blocked(false) == null;
            View.Step(Time.unscaledDeltaTime, free && Time.unscaledTime < chipUntil);
        }

        void Read()
        {
            var kb = Keyboard.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame) { escapeFrame = Time.frameCount; Hide(); return; }
            if (KeyBindings.Pressed(Act.Phone, Ctx.Global)) { Hide(); return; }
            if (Keys.Pressed() is PhoneKey key) Press(key);
        }

        /// <summary>What a key does (tests and the smoke route may call it).</summary>
        public PhoneResult Press(PhoneKey key)
        {
            var result = Menu.Press(key);
            if (result == PhoneResult.Closed) Hide();
            else if (result == PhoneResult.Chosen) Do(Menu.Chosen.Id);
            else if (result == PhoneResult.Opened && Menu.PageId == Messages) Inbox.ReadAll();
            if (Open) Draw();
            return result;
        }

        /// <summary>Whether the player steers with the arrows (then the phone leaves them alone): the last of the arrows and the
        /// steering keys they used at the wheel.</summary>
        void Steering()
        {
            var kb = Keyboard.current;
            if (kb == null || Open || Driving == null || !Driving()) return;
            if (kb.upArrowKey.isPressed || kb.downArrowKey.isPressed || kb.leftArrowKey.isPressed || kb.rightArrowKey.isPressed) arrowsDrive = true;
            else if (kb.wKey.isPressed || kb.aKey.isPressed || kb.sKey.isPressed || kb.dKey.isPressed) arrowsDrive = false;
        }

        void Draw()
        {
            drawAt = Time.unscaledTime + DrawEvery;
            Menu.Refresh();
            View.Draw(Menu, Clock(), District?.Invoke() ?? "", Keys.KeyHint, Keys.PadHint + "   " + KeyBindings.Label(Act.Phone, GameSystems.Bindings.BindingSide.Pad) + ": close", KeyBindings.Label(Act.Phone));
            View.Show(true);
        }

        string Clock()
        {
            double h = Hour != null ? Hour() : 12;
            int minutes = (int)Math.Floor(((h % 24 + 24) % 24) * 60 + 1e-6) % 1440;
            return (minutes / 60).ToString("00", CultureInfo.InvariantCulture) + ":" + (minutes % 60).ToString("00", CultureInfo.InvariantCulture);
        }

        // ---- the jobs ----

        JobFacts Of(MissionDefinition m)
        {
            bool offered = false;
            foreach (var o in Director.Offered()) if (o.Id == m.Id) { offered = true; break; }
            return new JobFacts
            {
                Running = Director.Mission?.Id, Failed = Director.Failed, Wanted = Wanted != null && Wanted(),
                Distance = JsPoint.Distance(Player(), Content.Place(m.Start)), StartRadius = Director.StartRadius,
                Speed = Speed != null ? Speed() : 0, Offered = offered, Refusal = Director.Refusal(m),
            };
        }

        /// <summary>The start of the job the player is on the way to (for the GPS), or null.</summary>
        public JsPoint? Goal()
        {
            if (Trip.Taken == null || Director == null || Director.Mission != null) return null;
            var m = Content.Catalog.Find(Trip.Taken);
            return m != null ? Content.Place(m.Start) : (JsPoint?)null;
        }

        /// <summary>One frame on the way to a job: it starts when the player stops in its ring and no police are after them.</summary>
        public void Travel()
        {
            if (Trip.Taken == null || Director == null) return;
            var facts = Facts != null ? Facts() : default;
            if (facts.Loading || facts.Down || facts.Arrest || facts.Held || facts.Screen) return;
            var m = Content.Catalog.Find(Trip.Taken);
            if (m == null) { Trip.Drop(); return; }
            var step = Trip.Step(Of(m));
            if (step == JobStep.Arrived) { Start(m); return; }
            if (step != told)
            {
                if (step == JobStep.WaitWanted) Notice?.Invoke($"{First(m)} waits until you lose the police", true);
                else if (step == JobStep.WaitStop) Notice?.Invoke($"Stop in the ring to start {m.Name}", false);
            }
            told = step;
        }

        bool Start(MissionDefinition m)
        {
            if (Director.NearStart()?.Id != m.Id || !Director.Interact()) return false;
            Trip.Drop();
            told = JobStep.None;
            return true;
        }

        /// <summary>Calls the contact of mission <paramref name="id"/>: starts it here, sets the way there, tries a failed one again, or says why not.</summary>
        public JobAnswer Call(string id)
        {
            var m = Content.Catalog.Find(id);
            if (m == null) return JobAnswer.Unavailable;
            var answer = PhoneJobs.Ask(id, Of(m));
            switch (answer)
            {
                case JobAnswer.Start: if (Start(m)) Hide(); break;
                case JobAnswer.Retry: Director.Interact(); Hide(); break;
                case JobAnswer.Guide:
                    ClearWaypoint?.Invoke(); // the GPS leads to one place: this one now
                    Trip.Take(id);
                    told = JobStep.None;
                    Tell(m, $"Come and find me: {Place(m)}. The way is on your GPS.", read: true);
                    Notice?.Invoke($"{m.Name} · follow the GPS to {First(m)}", false);
                    Hide();
                    break;
                default: Menu.Say(Why(m, answer), true); break;
            }
            return answer;
        }

        string Why(MissionDefinition m, JobAnswer answer) => answer switch
        {
            JobAnswer.Wanted => WantedAnswer,
            JobAnswer.Busy => $"Finish or abandon {Director.Mission?.Name} first.",
            JobAnswer.Unavailable => Director.Refusal(m) ?? "Not now.",
            _ => null,
        };

        void Do(string row)
        {
            switch (row)
            {
                case Map: Hide(); ShowMap?.Invoke(); return;
                case Settings: Hide(); ShowSettings?.Invoke(); return;
                case Save:
                {
                    bool ok = QuickSave != null && QuickSave();
                    Menu.Say(ok ? "Saved." : "Could not save.", !ok);
                    return;
                }
                case Abandon:
                {
                    var m = Director.Mission;
                    if (m == null || !Director.Abandon()) return;
                    Tell(m, "You walked away. The job is still here if you want it.", read: true);
                    Notice?.Invoke("Mission abandoned · " + m.Name, false);
                    Menu.GoHome();
                    Menu.Say(m.Name + " abandoned.");
                    return;
                }
                case Go when Menu.PageId.StartsWith(JobPage, StringComparison.Ordinal):
                {
                    string id = Menu.PageId.Substring(JobPage.Length);
                    if (Trip.Taken == id && Content.Catalog.Find(id) is MissionDefinition m && PhoneJobs.Ask(id, Of(m)) != JobAnswer.Start)
                    {
                        Trip.Drop();
                        Menu.Say("Trip called off.");
                        return;
                    }
                    Call(id);
                    return;
                }
            }
        }

        // ---- messages ----

        void Tell(MissionDefinition m, string text, bool read = false)
        {
            if (!Inbox.Add(m.Contact, text, Clock())) return;
            if (read) { Inbox.Messages[0].Read = true; return; }
            Chip(m.Contact);
        }

        /// <summary>A message from <paramref name="contact"/> about their job; it shows beside the shut phone for a moment with the phone's key.</summary>
        public void Message(MissionDefinition m, string text) => Tell(m, text);

        void Chip(string from)
        {
            chipUntil = Time.unscaledTime + ChipSeconds;
            View.Chip(KeyBindings.Prompt(Act.Phone, "Message from " + from));
        }

        void OnPassed(MissionDefinition m, int payout) =>
            Tell(m, m.Repeat ? $"Good work. {Dollars(payout)} is yours, and there is always another one." : $"Good work. {Dollars(payout)} is yours. We are even.");

        // ---- the pages ----

        PhonePage Build(string id)
        {
            var page = new PhonePage();
            if (Director == null || Content == null) return page;
            if (id == Contacts) { page.Title = "Contacts"; page.Empty = "Nobody has work for you"; People(page); }
            else if (id == Jobs) { page.Title = "Jobs"; page.Empty = "No jobs"; List(page); }
            else if (id == Messages) { page.Title = "Messages"; page.Empty = "No messages yet"; Mail(page); }
            else if (id.StartsWith(JobPage, StringComparison.Ordinal)) Job(page, Content.Catalog.Find(id.Substring(JobPage.Length)));
            else First(page);
            return page;
        }

        void First(PhonePage page)
        {
            page.Title = "Menu";
            var running = Director.Mission;
            if (running != null)
                page.Rows.Add(new PhoneRow(Abandon, "Abandon mission") { Note = running.Name, Ask = $"Abandon {running.Name}? It pays nothing.", Tone = "bad" });
            int open = 0;
            foreach (var _ in Director.Offered()) open++;
            page.Rows.Add(new PhoneRow(Contacts, "Contacts") { Page = Contacts, Value = open.ToString(CultureInfo.InvariantCulture) });
            string note = null;
            if (Trip.Taken != null && Content.Catalog.Find(Trip.Taken) is MissionDefinition t) note = $"On the way to {t.Name} · {Metres(Of(t).Distance)}";
            else if (running != null) note = running.Name + (Director.Failed ? " · failed" : " · running");
            page.Rows.Add(new PhoneRow(Jobs, "Jobs") { Page = Jobs, Note = note });
            int unread = Inbox.Unread;
            page.Rows.Add(new PhoneRow(Messages, "Messages") { Page = Messages, Value = unread > 0 ? unread + " new" : null });
            page.Rows.Add(new PhoneRow(Map, "City map"));
            page.Rows.Add(new PhoneRow(Save, "Quick-save") { Why = SaveRefusal?.Invoke() });
            page.Rows.Add(new PhoneRow(Settings, "Settings"));
        }

        void People(PhonePage page)
        {
            foreach (var m in Director.Offered())
                page.Rows.Add(new PhoneRow(m.Contact, m.Contact) { Page = JobPage + m.Id, Note = m.Name + " · " + Status(m, out string tone), Tone = tone });
        }

        void List(PhonePage page)
        {
            foreach (var m in Director.Offered())
            {
                Director.Completed.TryGetValue(m.Id, out int times);
                page.Rows.Add(new PhoneRow(m.Id, m.Name)
                {
                    Page = JobPage + m.Id, Value = Dollars(MissionOutcomes.Payout(m, times)), Tone = Tone(m),
                    Note = Status(m, out _) + (times > 0 ? times == 1 ? " · done" : $" · done {times} times" : ""),
                });
            }
        }

        void Mail(PhonePage page)
        {
            var list = Inbox.Messages;
            for (int i = 0; i < list.Count; i++)
            {
                MissionDefinition about = null;
                foreach (var m in Director.Offered()) if (m.Contact == list[i].From) { about = m; break; }
                page.Rows.Add(new PhoneRow("message-" + (list.Count - i), list[i].From) { Value = list[i].At, Note = list[i].Text, Page = about != null ? JobPage + about.Id : null });
            }
        }

        void Job(PhonePage page, MissionDefinition m)
        {
            if (m == null) return;
            var f = Of(m);
            var answer = PhoneJobs.Ask(m.Id, f);
            page.Title = m.Name;
            page.Text = m.Contact + "\n" + Line(m);
            Director.Completed.TryGetValue(m.Id, out int times);
            string pay = Dollars(MissionOutcomes.Payout(m, times));
            bool going = Trip.Taken == m.Id;
            if (answer == JobAnswer.Running || answer == JobAnswer.Retry)
            {
                if (answer == JobAnswer.Retry) page.Rows.Add(new PhoneRow(Go, "Try again") { Note = Director.FailureReason });
                page.Rows.Add(new PhoneRow(Abandon, "Abandon mission") { Ask = $"Abandon {m.Name}? It pays nothing.", Tone = "bad" });
                return;
            }
            if (going && answer != JobAnswer.Start)
                page.Rows.Add(new PhoneRow(Go, "Call it off") { Note = "On the way · " + Metres(f.Distance), Value = pay });
            else if (answer == JobAnswer.Start) page.Rows.Add(new PhoneRow(Go, "Start now") { Value = pay, Note = "You are there" });
            else page.Rows.Add(new PhoneRow(Go, "Take the job") { Value = pay, Why = Why(m, answer), Note = $"{Place(m)} · {Metres(f.Distance)}" });
            page.Rows.Add(new PhoneRow(Map, "City map"));
        }

        string Status(MissionDefinition m, out string tone)
        {
            var f = Of(m);
            var state = Trip.StateOf(m.Id, f);
            tone = Tone(state);
            return state switch
            {
                JobState.Running => "running",
                JobState.Failed => "failed, try again",
                JobState.OnTheWay => "on the way · " + Metres(f.Distance),
                JobState.Here => "you are there",
                JobState.Unavailable => f.Refusal ?? "not now",
                _ => Metres(f.Distance) + " away",
            };
        }

        string Tone(MissionDefinition m) => Tone(Trip.StateOf(m.Id, Of(m)));
        static string Tone(JobState s) => s == JobState.Running || s == JobState.OnTheWay || s == JobState.Here ? "live" : s == JobState.Failed ? "bad" : null;

        /// <summary>The contact's words about the job: the export's line of its first objective without the name in front, else what is to do.</summary>
        public static string Line(MissionDefinition m)
        {
            var o = m.Objectives != null && m.Objectives.Count > 0 ? m.Objectives[0] : null;
            if (o == null) return "";
            if (string.IsNullOrEmpty(o.Dialogue)) return o.Text ?? "";
            string head = First(m) + ": ";
            return o.Dialogue.StartsWith(head, StringComparison.Ordinal) ? o.Dialogue.Substring(head.Length) : o.Dialogue;
        }

        static string First(MissionDefinition m)
        {
            string c = m.Contact ?? "";
            int space = c.IndexOf(' ');
            return space > 0 ? c.Substring(0, space) : c;
        }

        string Place(MissionDefinition m)
        {
            var p = Content.Place(m.Start);
            return Content.Districts.NameAt(p.X, p.Z);
        }

        static string Dollars(int n) => "$" + n.ToString("N0", CultureInfo.InvariantCulture);
        static string Metres(double d) => d >= 1000 ? (d / 1000).ToString("0.0", CultureInfo.InvariantCulture) + " km" : Math.Round(d / 10) * 10 + " m";
    }
}
