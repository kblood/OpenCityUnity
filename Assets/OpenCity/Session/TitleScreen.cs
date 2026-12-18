using System.Collections.Generic;
using System.Linq;
using GameSystems.Saves;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace OpenCity.Session
{
    /// <summary>
    /// The title screen a person starts the game on (BACKLOG 72; an automated run never sees it: <see cref="PlayBoot.Automated"/>):
    /// Continue (the newest save that reads, with where and when; dimmed when there is none), New game, Load game (the autosave and the
    /// three slots, then Back), Quit to desktop. The arrow keys or W/S, the d-pad or the left stick, and Enter, Space or A choose; Esc,
    /// Backspace or B goes back from the slots; the mouse works too. Choosing starts the <see cref="PlaySession"/> under its loading
    /// screen, from the save when there is one.
    /// </summary>
    public sealed class TitleScreen : MonoBehaviour
    {
        public const string ContinueItem = "continue", NewItem = "new", LoadItem = "load", QuitItem = "quit", BackItem = "back";

        public enum Pages { Main, Load }

        public static TitleScreen Active { get; private set; }
        public Pages Page { get; private set; }
        public string Selected => list.Current?.Id;
        public SaveStore Store { get; private set; }

        PanelSettings settings;
        VisualElement root;
        Label heading;
        MenuList list;
        SaveSlot latest;
        bool hasLatest, chosen;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Active = null;

        /// <summary>The title screen over an empty scene; <paramref name="folder"/>: where the saves are (the player's own when null).</summary>
        public static TitleScreen Create(string folder = null)
        {
            if (Active != null) return Active;
            var go = new GameObject("Title screen");
            DontDestroyOnLoad(go);
            Active = go.AddComponent<TitleScreen>();
            Active.Store = new SaveStore(folder ?? GameSaves.PlayerFolder);
            Active.Build();
            return Active;
        }

        void Build()
        {
            UIDocument document;
            (document, settings) = OpenCity.Session.Page.Panel(gameObject, 110);
            root = document.rootVisualElement;
            root.style.backgroundColor = OpenCity.Session.Page.Back;
            root.style.alignItems = Align.Center;
            root.style.justifyContent = Justify.Center;
            var box = new VisualElement { name = "title" };
            box.style.width = 640;
            root.Add(box);
            OpenCity.Session.Page.Text(box, "title-name", "OPENCITY", 72, OpenCity.Session.Page.Ink, true, 14);
            var rule = new VisualElement();
            rule.style.height = 4;
            rule.style.width = 120;
            rule.style.marginTop = 18;
            rule.style.marginBottom = 30;
            rule.style.backgroundColor = OpenCity.Session.Page.Accent;
            box.Add(rule);
            heading = OpenCity.Session.Page.Text(box, "title-heading", "", 18, OpenCity.Session.Page.Caption, true, 3);
            heading.style.marginBottom = 12;
            list = new MenuList(box, "title");
            var hint = OpenCity.Session.Page.Text(box, "title-hint", "Arrows or d-pad to choose  ·  Enter or A to start  ·  Esc or B back", 14, OpenCity.Session.Page.Caption);
            hint.style.marginTop = 22;
            UnityEngine.Cursor.lockState = CursorLockMode.None;
            UnityEngine.Cursor.visible = true;
            ShowPage(Pages.Main);
        }

        /// <summary>The menu (Continue selected when there is a save, else New game), or the slots to load.</summary>
        public void ShowPage(Pages page, string select = null)
        {
            Page = page;
            if (page == Pages.Main)
            {
                heading.text = "";
                heading.style.display = DisplayStyle.None;
                hasLatest = Store.Latest(out latest);
                var rows = new List<MenuList.Row>();
                if (hasLatest)
                {
                    var (_, value, note) = GameSaves.Describe(latest);
                    rows.Add(new MenuList.Row { Id = ContinueItem, Label = "Continue", Value = value, Note = latest.Title + " · " + note });
                }
                else rows.Add(new MenuList.Row { Id = ContinueItem, Label = "Continue", Note = "No saved game yet", Enabled = false });
                rows.Add(new MenuList.Row { Id = NewItem, Label = "New game" });
                bool any = Store.List().Any(s => s.Ok);
                rows.Add(new MenuList.Row { Id = LoadItem, Label = "Load game", Enabled = any, Note = any ? null : "Nothing saved yet" });
                rows.Add(new MenuList.Row { Id = QuitItem, Label = "Quit to desktop" });
                list.Set(rows, select);
            }
            else
            {
                heading.text = "LOAD GAME";
                heading.style.display = DisplayStyle.Flex;
                var rows = MenuList.SlotRows(Store.List(), s => s.Ok);
                rows.Add(new MenuList.Row { Id = BackItem, Label = "Back" });
                list.Set(rows, select);
            }
        }

        void Update()
        {
            if (chosen) return;
            var keys = MenuKeys.Read();
            if (keys.Back && Page == Pages.Load) { ShowPage(Pages.Main, LoadItem); return; }
            if (keys.Down) list.Move(1);
            if (keys.Up) list.Move(-1);
            if (keys.Accept) { Choose(Selected); return; }
            var clicked = list.Pointer(root, out _);
            if (clicked != null) Choose(clicked.Id);
        }

        /// <summary>Chooses <paramref name="item"/> as Enter or A would (false when it is not on the page shown or cannot be chosen).</summary>
        public bool Choose(string item)
        {
            var row = item != null ? list.Find(item) : null;
            if (chosen || row == null || !row.Enabled) return false;
            switch (item)
            {
                case ContinueItem: Play(latest.Save); break;
                case NewItem: Play(null); break;
                case LoadItem: ShowPage(Pages.Load); break;
                case BackItem: ShowPage(Pages.Main, LoadItem); break;
                case QuitItem: Application.Quit(0); break;
                default:
                    // a slot: read again (it may have changed since the list was drawn)
                    var slot = Store.Read(item);
                    if (!slot.Ok) { ShowPage(Pages.Load); return false; }
                    Play(slot.Save);
                    break;
            }
            return true;
        }

        void Play(SaveGame save)
        {
            chosen = true;
            Debug.Log(save == null ? "[title] new game" : $"[title] continue from a {save.Made} save of {save.SavedUtc:yyyy-MM-dd HH:mm} UTC");
            PlaySession.Begin(new PlaySession.Options { Load = save, SaveFolder = Store.Folder });
            Destroy(gameObject);
        }

        void OnDestroy()
        {
            if (settings != null) Destroy(settings);
            if (Active == this) Active = null;
        }
    }
}
