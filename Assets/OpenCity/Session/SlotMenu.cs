using System.Linq;
using GameSystems.Saves;
using UnityEngine;
using UnityEngine.UIElements;

namespace OpenCity.Session
{
    /// <summary>
    /// The pause menu's Save game and Load game pages (BACKLOG 28): the slots with when each was saved and what it holds, then Back.
    /// Saving takes any of the three slots (refused while wanted, in a mission or busy: the reason shows under the title); loading
    /// takes the autosave or a slot that reads. Arrows or W/S, the d-pad or the left stick, Enter, Space or A; Esc, Backspace or B
    /// go back to the menu; the mouse works too. Its own panel over the pause menu's, so the menu needs to know only
    /// <see cref="Show"/>, <see cref="Hide"/> and <see cref="Tick"/>.
    /// </summary>
    public sealed class SlotMenu : MonoBehaviour
    {
        public const string BackItem = "back";

        public bool Open { get; private set; }
        /// <summary>The save page (else the load page).</summary>
        public bool Saving { get; private set; }
        /// <summary>The row the keys act on (a slot's id, or <see cref="BackItem"/>).</summary>
        public string Selected => list.Current?.Id;
        /// <summary>The line under the title: why a save is refused, or what the last choice did.</summary>
        public string Why => why.text;

        PlaySession session;
        PanelSettings settings;
        VisualElement root;
        Label title, why;
        MenuList list;
        int shownFrame = -1;

        public static SlotMenu Create(Transform parent, PlaySession session)
        {
            var go = new GameObject("Save slots");
            go.transform.SetParent(parent, false);
            var menu = go.AddComponent<SlotMenu>();
            menu.session = session;
            menu.Build();
            return menu;
        }

        void Build()
        {
            UIDocument document;
            (document, settings) = Page.Panel(gameObject, 95);
            root = document.rootVisualElement;
            root.style.backgroundColor = new Color(0.03f, 0.05f, 0.06f, 0.72f);
            root.style.alignItems = Align.Center;
            root.style.justifyContent = Justify.Center;
            var box = new VisualElement { name = "slots" };
            box.style.width = 700;
            box.style.paddingTop = box.style.paddingBottom = 30;
            box.style.paddingLeft = box.style.paddingRight = 36;
            box.style.backgroundColor = Page.Box;
            Page.Frame(box, Page.Rule);
            root.Add(box);
            title = Page.Text(box, "slots-title", "", 30, Page.Ink, true, 5);
            title.style.marginBottom = 8;
            why = Page.Text(box, "slots-why", "", 16, Problem);
            why.style.marginBottom = 14;
            why.style.whiteSpace = WhiteSpace.Normal;
            list = new MenuList(box, "slots");
            var hint = Page.Text(box, "slots-hint", "Enter or A to choose  ·  Esc or B back", 14, Page.Caption);
            hint.style.marginTop = 14;
            root.style.display = DisplayStyle.None;
        }

        string Refusal => session != null && session.Saves != null ? SaveRules.SaveRefusal(session.Saves.Facts(fromMenu: true)) : SaveRules.BusyRefusal;

        /// <summary>The save page (<paramref name="save"/>) or the load page, the slots read anew.</summary>
        public void Show(bool save, string select = null)
        {
            if (session == null || session.Saves == null) return;
            Saving = save;
            Open = true;
            shownFrame = Time.frameCount;
            title.text = save ? "SAVE GAME" : "LOAD GAME";
            var store = session.Saves.Store;
            var slots = save ? SaveStore.ManualSlots.Select(store.Read) : store.List();
            var rows = MenuList.SlotRows(slots, s => save || s.Ok);
            rows.Add(new MenuList.Row { Id = BackItem, Label = "Back" });
            list.Set(rows, select);
            if (save) Say(Refusal, Problem);
            else Say(rows.Count(r => r.Enabled) == 1 ? "Nothing saved yet" : null, Page.Caption);
            root.style.display = DisplayStyle.Flex;
        }

        public void Hide()
        {
            Open = false;
            if (root != null) root.style.display = DisplayStyle.None;
        }

        /// <summary>A refusal or failure reads red; what a choice did reads in the accent.</summary>
        static readonly Color Problem = new Color32(0xef, 0x88, 0x7f, 255);

        void Say(string text, Color color)
        {
            why.text = text ?? "";
            why.style.color = color;
            why.style.display = string.IsNullOrEmpty(text) ? DisplayStyle.None : DisplayStyle.Flex;
        }

        /// <summary>
        /// The page's frame, called by the pause menu while it is open: the keys and the mouse. Returns the slot to load when one
        /// was chosen on the load page (the menu shuts and the game fades to it), else null.
        /// </summary>
        public string Tick()
        {
            if (!Open || shownFrame == Time.frameCount) return null; // the Enter that opened the page
            var keys = MenuKeys.Read();
            if (keys.Back) { Hide(); return null; }
            if (keys.Down) list.Move(1);
            if (keys.Up) list.Move(-1);
            if (keys.Accept) return Choose(Selected);
            var clicked = list.Pointer(root, out _);
            return clicked != null ? Choose(clicked.Id) : null;
        }

        /// <summary>Chooses <paramref name="item"/> as Enter or A would. A save is written at once (the page shows it); a load
        /// returns the slot for the menu to start.</summary>
        public string Choose(string item)
        {
            var row = item != null ? list.Find(item) : null;
            if (!Open || row == null || !row.Enabled) return null;
            if (item == BackItem) { Hide(); return null; }
            if (!Saving) return item;
            if (session.Saves.SaveTo(item)) { Show(true, item); Say("Saved to " + SaveStore.TitleOf(item), Page.Accent); }
            else Say(Refusal ?? "The game could not be saved", Problem);
            return null;
        }

        void OnDestroy()
        {
            if (settings != null) Destroy(settings);
        }
    }
}
