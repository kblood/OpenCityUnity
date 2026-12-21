using System;
using System.Collections;
using System.IO;
using GameSystems.Bindings;
using OpenCity.Player;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.InputSystem;

namespace OpenCity.Session
{
    public static partial class PlaySessionRoute
    {
        sealed partial class Play
        {
            /// <summary>
            /// Lane controls-sheet (BACKLOG 65), right after the start (--skip=controls leaves it out), a few seconds: F1 opens the
            /// controls sheet over the game and time stands still (a shot), F1 closes it; Esc opens the pause menu, F1 there opens the
            /// sheet over it (the menu's Controls row opens the rebind page now, BACKLOG 76: <see cref="RebindLeg"/>), Esc goes back to
            /// the menu and Esc closes that. Last, a first-run tip is shown for a shot (tips never show by themselves in an automated
            /// run) and taken away again.
            /// </summary>
            IEnumerator ControlsLeg()
            {
                meter.Begin("controls");
                var menu = s.Menu;
                var sheet = menu != null ? menu.Controls : null;
                if (sheet == null) { Fail("the session has no controls sheet"); yield break; }
                if (s.Tips == null || s.Tips.Enabled) Fail("first-run tips are on in an automated run");
                yield return rig.Tap(Key.F1);
                if (!sheet.Open || sheet.FromMenu || Time.timeScale != 0f) { Fail($"F1 did not open the controls sheet over the game (open {sheet.Open}, time x{Time.timeScale})"); yield break; }
                if (!s.Paused || !s.Held) Fail("the game is not paused and held under the controls sheet");
                for (int i = 0; i < 4; i++) yield return null;
                Say(FormattableString.Invariant($"controls sheet: {sheet.Table.Sections.Count} groups, {sheet.Table.RowCount} rows, {sheet.Labels.Count} labels, fit x{sheet.Fit:0.00}"));
                yield return Shot("01b-controls-sheet");
                yield return rig.Tap(Key.F1);
                if (sheet.Open || Time.timeScale != 1f || s.Held) { Fail($"F1 did not close the controls sheet (open {sheet.Open}, time x{Time.timeScale}, held {s.Held})"); yield break; }
                if (menu.Open) { Fail("closing the controls sheet opened the pause menu"); yield break; }

                yield return rig.Tap(Key.Escape);
                if (!menu.Open) { Fail("Esc did not open the pause menu"); yield break; }
                yield return rig.Tap(Key.F1);
                if (!sheet.Open || !sheet.FromMenu) { Fail("F1 in the pause menu did not open the controls sheet over it"); yield break; }
                yield return rig.Tap(Key.Escape);
                if (sheet.Open || !menu.Open) { Fail($"Esc on the controls sheet did not go back to the menu (sheet {sheet.Open}, menu {menu.Open})"); yield break; }
                yield return rig.Tap(Key.Escape);
                if (menu.Open || Time.timeScale != 1f) { Fail("Esc did not close the pause menu after the controls sheet"); yield break; }

                s.Tips.Preview(SessionTips.CarsTip);
                for (int i = 0; i < 3; i++) yield return null;
                var hud = s.Missions != null ? s.Missions.Model : null;
                if (hud != null && (hud.TipAlpha < 0.99f || string.IsNullOrEmpty(hud.Tip))) Fail("a previewed tip is not on the HUD");
                yield return Shot("01c-first-run-tip");
                s.Tips.EndPreview();
                for (int i = 0; i < 2; i++) yield return null;
                if (hud != null && hud.TipAlpha > 0f) Fail("the previewed tip stayed on the HUD");
            }

            /// <summary>
            /// BACKLOG 76, right after the controls sheet (--skip=rebind leaves it out), under 30 s: Esc, down to Controls and Enter opens
            /// the rebind page over the menu; down to "Get in or out" by real taps, Enter takes the next key and G becomes get-in's key
            /// (it clashes with push-upright on foot: shown red, the note names it), a shot of the page, Esc back to the menu and Esc
            /// out. The car leg then gets in and out with G and shoots the "G  Enter" prompt at the door (<see cref="EnterKey"/>);
            /// <see cref="RebindReset"/> puts the defaults back after it (here, when the car leg is left out). Nothing is written: an
            /// automated run keeps no settings file.
            /// </summary>
            IEnumerator RebindLeg()
            {
                meter.Begin("rebind");
                var menu = s.Menu;
                var page = menu != null ? menu.Rebind : null;
                if (page == null || ControlsPage.Current != page) { Fail("the pause menu has no rebind page"); yield break; }
                if (KeyBindings.Persist) Fail("an automated run keeps its bindings in the settings file");
                string path = KeyBindings.SettingsPath;
                bool existed = File.Exists(path);
                DateTime stamp = existed ? File.GetLastWriteTimeUtc(path) : default;
                yield return OpenRebind();
                if (Failed) yield break;
                for (int i = 0; i < 60 && ControlsPage.Selected.Id != Act.Enter; i++) yield return rig.Tap(Key.DownArrow);
                if (ControlsPage.Selected.Side != BindingSide.Keys) yield return rig.Tap(Key.LeftArrow);
                if (ControlsPage.Selected != (Act.Enter, BindingSide.Keys)) { Fail($"the arrows did not reach get-in's keyboard cell (at {ControlsPage.Selected.Id} {ControlsPage.Selected.Side})"); yield break; }
                yield return rig.Tap(Key.Enter);
                if (!ControlsPage.Capturing) { Fail("Enter on get-in's keyboard cell did not wait for a key"); yield break; }
                if (!menu.Open || menu.Rebind != page || !page.Shown) { Fail("the Enter that started the capture left the page"); yield break; }
                yield return rig.Tap(Key.G);
                if (ControlsPage.Capturing) { Fail("G did not end the capture"); yield break; }
                string label = KeyBindings.Label(Act.Enter);
                if (label != "G") { Fail($"G was captured for get-in but its key shows '{label}'"); yield break; }
                if (!page.Shown || !menu.Open) { Fail("the captured key shut the page or the menu"); yield break; }
                if (!ControlsPage.Note.Contains(KeyBindings.Set.Find(Act.Upright).Name)) Fail($"the note does not name the clash with push-upright: '{ControlsPage.Note}'");
                Say($"rebind: get-in on {label}, prompt '{CarEntry.EnterPrompt}', note '{ControlsPage.Note}'");
                for (int i = 0; i < 3; i++) yield return null;
                yield return Shot("01d-controls-page");
                if (skip.Contains("car"))
                {
                    yield return ResetRow();
                    if (Failed) yield break;
                }
                yield return rig.Tap(Key.Escape);
                if (page.Shown || !menu.Open) { Fail($"Esc on the rebind page did not go back to the menu (page {page.Shown}, menu {menu.Open})"); yield break; }
                yield return rig.Tap(Key.Escape);
                if (menu.Open || Time.timeScale != 1f) { Fail("Esc did not close the pause menu after the rebind page"); yield break; }
                if (File.Exists(path) != existed || existed && File.GetLastWriteTimeUtc(path) != stamp) Fail($"an automated run wrote the settings file {path}");
            }

            /// <summary>After the car leg (with G for get-in): Esc, Controls, the page's "Reset to defaults" and out again; F gets in again.</summary>
            IEnumerator RebindReset()
            {
                meter.Begin("rebind-reset");
                yield return OpenRebind();
                if (Failed) yield break;
                yield return ResetRow();
                if (Failed) yield break;
                yield return rig.Tap(Key.Escape);
                yield return rig.Tap(Key.Escape);
                if (ControlsPage.IsOpen || s.Menu.Open || Time.timeScale != 1f) Fail("Esc, Esc did not leave the rebind page and the pause menu");
            }

            /// <summary>Esc, down to Controls and Enter: the rebind page over the menu.</summary>
            IEnumerator OpenRebind()
            {
                var menu = s.Menu;
                yield return rig.Tap(Key.Escape);
                if (!menu.Open) { Fail("Esc did not open the pause menu"); yield break; }
                for (int i = 0; i < 8 && menu.Selected != PauseMenu.ControlsItem; i++) yield return rig.Tap(Key.DownArrow);
                yield return rig.Tap(Key.Enter);
                if (!ControlsPage.IsOpen || menu.Controls.Open) { Fail($"Enter on '{menu.Selected}' did not open the rebind page (the sheet {(menu.Controls.Open ? "opened" : "did not")})"); yield break; }
                if (!menu.Open || Time.timeScale != 0f) Fail("the game is not paused under the rebind page");
            }

            /// <summary>Up to "Reset to defaults" (round the top) and Enter: every binding back to the game's own.</summary>
            IEnumerator ResetRow()
            {
                for (int i = 0; i < 60 && ControlsPage.Selected.Id != ControlsPage.ResetRow; i++) yield return rig.Tap(Key.UpArrow);
                if (ControlsPage.Selected.Id != ControlsPage.ResetRow) { Fail($"up from the top did not reach Reset to defaults (at {ControlsPage.Selected.Id})"); yield break; }
                yield return rig.Tap(Key.Enter);
                if (KeyBindings.Set.AnyChanged || KeyBindings.Label(Act.Enter) != "F") { Fail($"Reset to defaults left get-in on '{KeyBindings.Label(Act.Enter)}'"); yield break; }
                if (!ControlsPage.IsOpen) Fail("Reset to defaults shut the page");
                Say("rebind: reset to defaults, get-in on F again");
            }

            /// <summary>The key bound to get in (F unless the rebind leg moved it): what the car legs tap.</summary>
            static Key EnterKey()
            {
                string control = KeyBindings.Set.Get(Act.Enter, BindingSide.Keys).Control;
                return control != null && KeyBindings.TryKey(control, out Key key) ? key : Key.F;
            }
        }
    }
}
