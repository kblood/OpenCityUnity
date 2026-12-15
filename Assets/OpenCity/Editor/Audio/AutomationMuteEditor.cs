using OpenCity.Audio;
using UnityEditor;
using UnityEngine;

namespace OpenCity.EditorTools
{
    /// <summary>
    /// The editor half of <see cref="AutomationMute"/>: an automated editor (batch mode, -runTests, OPENCITY_MUTE=1,
    /// a private desktop) sets AudioListener.volume = 0 as soon as scripts load and again on every Play Mode entry
    /// (the runtime half then keeps it at 0 before the first scene and on every scene load).
    /// The editor's master mute (EditorUtility.audioMasterMute, the Game view's "Mute Audio") is never written: it is a
    /// per-user registry value shared by every Unity editor on the machine, so a killed test editor or a concurrent slot
    /// would leave the user's own editors muted (2026-12-15). A person's editor is left alone.
    /// </summary>
    [InitializeOnLoad]
    static class AutomationMuteEditor
    {
        static AutomationMuteEditor()
        {
            if (!AutomationMute.Active) return;
            if (!SessionState.GetBool("OpenCity.AutomationMute.logged", false))
            {
                SessionState.SetBool("OpenCity.AutomationMute.logged", true);
                Debug.Log($"[AutomationMute] editor audio {AutomationMute.Current}: AudioListener.volume = 0");
            }
            Mute();
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.ExitingEditMode || state == PlayModeStateChange.EnteredPlayMode) Mute();
            };
        }

        static void Mute() => AudioListener.volume = 0f;
    }
}
