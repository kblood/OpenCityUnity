using OpenCity.Audio;
using UnityEditor;
using UnityEngine;

namespace OpenCity.EditorTools
{
    /// <summary>
    /// The editor half of <see cref="AutomationMute"/>: an automated editor (batch mode, -runTests, OPENCITY_MUTE=1,
    /// a private desktop) mutes the editor's master audio group (EditorUtility.audioMasterMute, the Game view's
    /// "Mute Audio") as soon as scripts load, and sets AudioListener.volume = 0 again on every Play Mode entry. Game code
    /// cannot lift the master mute, so a PlayMode test that changes AudioListener.volume still plays nothing. The previous
    /// mute state is put back when the editor quits, so nothing carries over to an editor a person opens later.
    /// A person's editor is left alone.
    /// </summary>
    [InitializeOnLoad]
    static class AutomationMuteEditor
    {
        const string SessionKey = "OpenCity.AutomationMute.previousMasterMute";

        static AutomationMuteEditor()
        {
            if (!AutomationMute.Active) return;
            if (!SessionState.GetBool(SessionKey + ".saved", false))
            {
                SessionState.SetBool(SessionKey, EditorUtility.audioMasterMute);
                SessionState.SetBool(SessionKey + ".saved", true);
                Debug.Log($"[AutomationMute] editor audio {AutomationMute.Current}: master mute on");
            }
            Mute();
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.ExitingEditMode || state == PlayModeStateChange.EnteredPlayMode) Mute();
            };
            EditorApplication.quitting += () => EditorUtility.audioMasterMute = SessionState.GetBool(SessionKey, false);
        }

        static void Mute()
        {
            EditorUtility.audioMasterMute = true;
            AudioListener.volume = 0f;
        }
    }
}
