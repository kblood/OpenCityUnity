using System;
using System.Collections;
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
            /// controls sheet over the game and time stands still (a shot), F1 closes it; Esc, down to Controls and Enter opens it
            /// over the pause menu, Esc goes back to the menu and Esc closes that. Last, a first-run tip is shown for a shot (tips
            /// never show by themselves in an automated run) and taken away again.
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
                for (int i = 0; i < 8 && menu.Selected != PauseMenu.ControlsItem; i++) yield return rig.Tap(Key.DownArrow);
                yield return rig.Tap(Key.Enter);
                if (!sheet.Open || !sheet.FromMenu) { Fail($"Enter on '{menu.Selected}' did not open the controls sheet over the menu"); yield break; }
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
        }
    }
}
