using System.Collections;
using System.Collections.Generic;
using System.Linq;
using GameSystems.Bindings;
using GameSystems.Missions;
using GameSystems.Phone;
using GameSystems.PlayerState;
using NUnit.Framework;
using OpenCity.Hud;
using OpenCity.Missions;
using OpenCity.Player;
using OpenCity.Session;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace OpenCity.Tests
{
    /// <summary>Lane phone (BACKLOG 71): the drawn phone against the whole HUD at the player's resolutions, and its keys through a virtual keyboard and pad.</summary>
    public class PhonePlayTests
    {
        static readonly Vector2Int[] Sizes = { new Vector2Int(1920, 1080), new Vector2Int(2560, 1440), new Vector2Int(1280, 720), new Vector2Int(2560, 1080), new Vector2Int(3440, 1440) };

        Keyboard keyboard;
        Gamepad pad;
        PhoneHost phone;
        MissionDirector director;
        MissionContent content;
        PhoneFacts facts;
        JsPoint me;
        bool driving;
        InputSettings.BackgroundBehavior background;
#if UNITY_EDITOR
        InputSettings.EditorInputBehaviorInPlayMode editorInput;
#endif

        [SetUp]
        public void Make()
        {
            background = InputSystem.settings.backgroundBehavior;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
#if UNITY_EDITOR
            editorInput = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
#endif
            KeyBindings.Set.ResetAll();
            keyboard = InputSystem.AddDevice<Keyboard>();
            pad = InputSystem.AddDevice<Gamepad>();
            keyboard.MakeCurrent();
            pad.MakeCurrent();
            content = MissionContent.Load();
            me = content.Place(content.Catalog.Find("corner-courier").Start);
            director = new MissionDirector(content, () => me, null, new Wallet());
            facts = default;
            driving = false;
            phone = PhoneHost.Create(null);
            phone.Director = director;
            phone.Content = content;
            phone.Player = () => me;
            phone.Facts = () => facts;
            phone.Driving = () => driving;
            phone.SaveRefusal = () => "Can't save during a mission";
            phone.District = () => "Ledger Heights";
            phone.Begin();
        }

        [UnityTearDown]
        public IEnumerator Clean()
        {
            Object.Destroy(phone.gameObject);
            director.Dispose();
            yield return null;
            InputSystem.RemoveDevice(keyboard);
            InputSystem.RemoveDevice(pad);
            KeyBindings.Set.ResetAll();
            InputSystem.settings.backgroundBehavior = background;
#if UNITY_EDITOR
            InputSystem.settings.editorInputBehaviorInPlayMode = editorInput;
#endif
            yield return null;
        }

        IEnumerator Tap(params Key[] keys)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));
            yield return null;
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            yield return null;
        }

        IEnumerator Buttons(params GamepadButton[] held)
        {
            foreach (int n in Enumerable.Range(1, held.Length)) // one after the other, a chord's modifier first
            {
                InputSystem.QueueStateEvent(pad, held.Take(n).Aggregate(new GamepadState(), (s, b) => s.WithButton(b)));
                yield return null;
            }
            yield return null;
            InputSystem.QueueStateEvent(pad, new GamepadState());
            yield return null;
            yield return null;
        }

        /// <summary>Every page, with all of the HUD up: inside the panel, on none of the HUD's parts, no text cut off.</summary>
        [UnityTest]
        public IEnumerator EveryPageIsClearOfTheHud([ValueSource(nameof(Sizes))] Vector2Int size)
        {
            var rt = new RenderTexture(size.x, size.y, 0);
            rt.Create();
            var hud = HudPanel.Create(rt);
            phone.View.Panel.targetTexture = rt;
            var failures = new List<string>();
            try
            {
                hud.View.Apply(HudLayoutTests.Everything());
                Assert.IsTrue(director.Interact());
                for (int i = 0; i < 9; i++) phone.Inbox.Add("Pax Reed", "Come and find me: Ledger Heights. The way is on your GPS. " + i, "12:0" + i);
                var pages = new List<string> { PhoneMenu.Home, PhoneHost.Contacts, PhoneHost.Jobs, PhoneHost.Messages };
                pages.AddRange(content.Catalog.Missions.Select(m => PhoneHost.JobPage + m.Id));
                foreach (string page in pages)
                {
                    Assert.IsTrue(phone.Show(page), page);
                    if (page == PhoneMenu.Home) { phone.Press(PhoneKey.Open); Assert.IsNotNull(phone.Menu.Question); }
                    else phone.Press(PhoneKey.Up); // the last row: it scrolls into sight
                    if (page.StartsWith(PhoneHost.JobPage)) phone.Press(PhoneKey.Open);
                    for (float t = 0; t < 0.4f; t += Time.unscaledDeltaTime) yield return null;
                    yield return null;
                    var body = phone.View.Body;
                    Check(hud, body, page, failures);
                    foreach (var label in body.Query<Label>().ToList())
                    {
                        bool shown = true;
                        for (VisualElement up = label; up != null; up = up.parent) shown &= up.resolvedStyle.display != DisplayStyle.None;
                        if (!shown || label.text.Length == 0) continue;
                        var at = label.worldBound;
                        var row = label.parent.worldBound;
                        if (at.xMin < body.worldBound.xMin - 0.5f || at.xMax > body.worldBound.xMax + 0.5f || at.xMax > row.xMax + 0.5f)
                            failures.Add($"{page}: \"{label.text}\" {at} leaves its box {row}");
                    }
                    var picked = body.Query<VisualElement>("phone-row").ToList().ElementAtOrDefault(phone.Menu.Index);
                    var view = body.Q<ScrollView>().worldBound;
                    if (picked != null && (picked.worldBound.yMin < view.yMin - 1f || picked.worldBound.yMax > view.yMax + 1f)) failures.Add($"{page}: the selected row {picked.worldBound} is not in sight {view}");
                    phone.Hide();
                    yield return null;
                }
                phone.Message(content.Catalog.Find("corner-courier"), "Good work.");
                for (float t = 0; t < 0.4f; t += Time.unscaledDeltaTime) yield return null;
                StringAssert.Contains("Pax Reed", phone.View.ChipShown);
                StringAssert.StartsWith("T", phone.View.ChipShown, "the note names the key");
                Check(hud, phone.View.ChipBox, "chip", failures);
                Assert.IsEmpty(failures, string.Join("\n", failures.Distinct()));
            }
            finally
            {
                phone.View.Panel.targetTexture = null;
                Object.Destroy(hud.gameObject);
                rt.Release();
                Object.Destroy(rt);
            }
        }

        static void Check(HudPanel hud, VisualElement e, string what, List<string> failures)
        {
            var r = e.worldBound;
            var bound = hud.View.Root.worldBound;
            if (r.width < 10f || r.height < 10f) failures.Add($"{what}: not drawn ({r})");
            if (r.xMin < bound.xMin || r.yMin < bound.yMin || r.xMax > bound.xMax || r.yMax > bound.yMax) failures.Add($"{what}: {r} leaves the panel {bound}");
            foreach (var (name, element) in hud.View.LayoutElements)
                if (MissionRoute.Intersect(r, element.worldBound) > 0.5f) failures.Add($"{what}: {r} x {name} {element.worldBound}");
        }

        [UnityTest]
        public IEnumerator TheKeyboardWorksItAndTheArrowsAreItsOwnMeanwhile()
        {
            yield return null;
            yield return Tap(Key.T);
            Assert.IsTrue(phone.Open, "T brings it up");
            Assert.AreEqual(0, phone.Menu.Index);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.DownArrow, Key.W));
            yield return null;
            yield return null;
            Assert.AreEqual(1, phone.Menu.Index, "Down moves");
            Assert.IsFalse(KeyBindings.Held(Act.WalkBack, Ctx.Foot), "and walks nobody back");
            Assert.IsTrue(KeyBindings.Held(Act.WalkForward, Ctx.Foot), "W still walks");
            yield return Tap();
            yield return Tap(Key.RightArrow);
            Assert.AreEqual(1, phone.Menu.Depth, "Right opens the page");
            yield return Tap(Key.Backspace);
            Assert.AreEqual(0, phone.Menu.Depth, "Backspace goes back");
            yield return Tap(Key.Escape);
            Assert.IsFalse(phone.Open, "Esc shuts it");
            yield return Tap(Key.T);
            yield return Tap(Key.T);
            Assert.IsFalse(phone.Open, "T shuts it");
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.DownArrow));
            yield return null;
            yield return null;
            Assert.IsTrue(KeyBindings.Held(Act.WalkBack, Ctx.Foot), "shut, the arrows walk again");
        }

        [UnityTest]
        public IEnumerator ThePadsDpadWorksItAndItsChordsStillCount()
        {
            yield return null;
            yield return Buttons(GamepadButton.LeftShoulder, GamepadButton.DpadLeft);
            Assert.IsTrue(phone.Open, "LB + d-pad left brings it up");
            Assert.AreEqual(0, phone.Menu.Index);
            yield return Buttons(GamepadButton.DpadDown);
            yield return Buttons(GamepadButton.DpadRight);
            Assert.AreEqual(1, phone.Menu.Depth);
            InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.LeftShoulder));
            yield return null;
            InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.LeftShoulder).WithButton(GamepadButton.DpadUp));
            int index = phone.Menu.Index;
            bool save = false;
            for (int i = 0; i < 3; i++) { yield return null; save |= KeyBindings.Pressed(Act.QuickSave, Ctx.Global); }
            Assert.IsTrue(save, "LB + d-pad up is still the quick-save");
            Assert.AreEqual(index, phone.Menu.Index, "and moves nothing on the phone");
            yield return Buttons();
            yield return Buttons(GamepadButton.LeftShoulder, GamepadButton.DpadLeft);
            Assert.IsFalse(phone.Open);
        }

        [UnityTest]
        public IEnumerator ADriverWhoSteersWithTheArrowsKeepsThem()
        {
            driving = true;
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.UpArrow));
            yield return null;
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.UpArrow, Key.T));
            yield return null;
            yield return null;
            Assert.IsTrue(phone.Open);
            Assert.IsTrue(KeyBindings.Held(Act.Throttle, Ctx.Car), "the car keeps its throttle");
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.UpArrow, Key.PageDown));
            yield return null;
            yield return null;
            Assert.AreEqual(1, phone.Menu.Index, "Page Down moves on the phone");
            Assert.IsTrue(KeyBindings.Held(Act.Throttle, Ctx.Car));
            StringAssert.DoesNotContain("arrow", phone.Keys.KeyHint.ToLowerInvariant());
        }

        [UnityTest]
        public IEnumerator ItGoesAwayByItselfAndARebindIsFollowed()
        {
            yield return null;
            foreach (var bad in new[] { new PhoneFacts { Arrest = true }, new PhoneFacts { Down = true }, new PhoneFacts { Entering = true }, new PhoneFacts { Screen = true }, new PhoneFacts { Armed = true } })
            {
                facts = default;
                Assert.IsTrue(phone.Show());
                yield return null;
                Assert.IsTrue(phone.Open);
                facts = bad;
                yield return null;
                yield return null;
                Assert.IsFalse(phone.Open);
                Assert.IsFalse(KeyBindings.AnyClaimed, "its keys are given back");
            }
            facts = default;
            Assert.IsTrue(phone.Show());
            phone.Hurt();
            yield return null;
            yield return null;
            Assert.IsFalse(phone.Open, "hurt: it goes away");
            Assert.IsTrue(KeyBindings.Set.Set(Act.Phone, BindingSide.Keys, Chord.Parse("F7")));
            yield return Tap(Key.T);
            Assert.IsFalse(phone.Open);
            yield return Tap(Key.F7);
            Assert.IsTrue(phone.Open, "on its new key");
        }
    }
}
