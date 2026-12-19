using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.UIElements;

namespace OpenCity.Session
{
    /// <summary>One press of the menus' keys this frame, keyboard or gamepad (the pause menu and the title screen read the same).</summary>
    public struct MenuKeys
    {
        public bool Up, Down, Left, Right, Accept, Back;

        public bool Any => Up || Down || Left || Right || Accept || Back;

        static bool Hit(ButtonControl b) => b != null && b.wasPressedThisFrame;

        /// <summary>Arrows or W/S/A/D, the d-pad or the left stick; Enter, Space or A; Esc or Backspace or B.</summary>
        public static MenuKeys Read()
        {
            var kb = Keyboard.current;
            var pad = Gamepad.current;
            return new MenuKeys
            {
                Up = Hit(kb?.upArrowKey) || Hit(kb?.wKey) || Hit(pad?.dpad.up) || Hit(pad?.leftStick.up),
                Down = Hit(kb?.downArrowKey) || Hit(kb?.sKey) || Hit(pad?.dpad.down) || Hit(pad?.leftStick.down),
                Left = Hit(kb?.leftArrowKey) || Hit(kb?.aKey) || Hit(pad?.dpad.left) || Hit(pad?.leftStick.left),
                Right = Hit(kb?.rightArrowKey) || Hit(kb?.dKey) || Hit(pad?.dpad.right) || Hit(pad?.leftStick.right),
                Accept = Hit(kb?.enterKey) || Hit(kb?.numpadEnterKey) || Hit(kb?.spaceKey) || Hit(pad?.buttonSouth),
                Back = Hit(kb?.escapeKey) || Hit(kb?.backspaceKey) || Hit(pad?.buttonEast),
            };
        }
    }

    /// <summary>
    /// A menu's rows in the session's page style: a label, a value on the right (a stepped setting, when a slot was saved), a
    /// caption under it, the selected row framed in the accent colour, rows that cannot be chosen dimmed and passed over by the keys.
    /// The mouse selects the row under it.
    /// </summary>
    public sealed class MenuList
    {
        public sealed class Row
        {
            public string Id, Label, Value, Note;
            public bool Enabled = true;
            internal VisualElement Box;
            internal Label LabelText, ValueText, NoteText;
        }

        static readonly Color Selection = new Color(240f / 255f, 199f / 255f, 126f / 255f, 0.16f);

        readonly VisualElement box;
        readonly string prefix;
        readonly List<Row> rows = new List<Row>();
        Vector2 pointer = new Vector2(float.NaN, float.NaN);

        public IReadOnlyList<Row> Rows => rows;
        public int Index { get; private set; }
        public Row Current => Index >= 0 && Index < rows.Count ? rows[Index] : null;

        public MenuList(VisualElement parent, string prefix)
        {
            this.prefix = prefix;
            box = new VisualElement { name = prefix + "-rows" };
            parent.Add(box);
        }

        public VisualElement Root => box;

        /// <summary>The rows anew; <paramref name="select"/> is selected if it can be, else the first that can.</summary>
        public void Set(IEnumerable<Row> list, string select = null)
        {
            box.Clear();
            rows.Clear();
            foreach (var r in list)
            {
                var row = new VisualElement { name = prefix + "-" + r.Id };
                row.style.paddingTop = row.style.paddingBottom = 10;
                row.style.paddingLeft = row.style.paddingRight = 14;
                row.style.marginBottom = 6;
                Page.Frame(row, Color.clear);
                var top = new VisualElement();
                top.style.flexDirection = FlexDirection.Row;
                top.style.justifyContent = Justify.SpaceBetween;
                row.Add(top);
                r.LabelText = Page.Text(top, row.name + "-label", r.Label ?? "", 21, Page.Ink, true);
                r.ValueText = Page.Text(top, row.name + "-value", r.Value ?? "", 19, Page.Accent, true);
                r.NoteText = Page.Text(row, row.name + "-note", r.Note ?? "", 15, Page.Caption);
                r.NoteText.style.marginTop = 4;
                r.NoteText.style.whiteSpace = WhiteSpace.Normal;
                r.Box = row;
                box.Add(row);
                rows.Add(r);
            }
            Index = select != null ? rows.FindIndex(r => r.Id == select && r.Enabled) : -1;
            if (Index < 0) Index = rows.FindIndex(r => r.Enabled);
            Mark();
        }

        public Row Find(string id) => rows.Find(r => r.Id == id);

        /// <summary>Selects <paramref name="id"/> (false when there is no such row or it cannot be chosen).</summary>
        public bool Select(string id)
        {
            int i = rows.FindIndex(r => r.Id == id && r.Enabled);
            if (i < 0) return false;
            Index = i;
            Mark();
            return true;
        }

        /// <summary>The next row that can be chosen, down (+1) or up (-1), round the ends.</summary>
        public void Move(int by)
        {
            if (rows.Count == 0) return;
            int i = Index < 0 ? 0 : Index;
            for (int n = 0; n < rows.Count; n++)
            {
                i = (i + by + rows.Count) % rows.Count;
                if (rows[i].Enabled) { Index = i; break; }
            }
            Mark();
        }

        /// <summary>The rows' texts and the selection drawn again.</summary>
        public void Mark()
        {
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                if (r.LabelText.text != (r.Label ?? "")) r.LabelText.text = r.Label ?? "";
                if (r.ValueText.text != (r.Value ?? "")) r.ValueText.text = r.Value ?? "";
                if (r.NoteText.text != (r.Note ?? "")) r.NoteText.text = r.Note ?? "";
                r.NoteText.style.display = string.IsNullOrEmpty(r.Note) ? DisplayStyle.None : DisplayStyle.Flex;
                r.Box.style.opacity = r.Enabled ? 1f : 0.42f;
                r.Box.style.backgroundColor = i == Index ? Selection : Color.clear;
                Page.Frame(r.Box, i == Index ? Page.Accent : Color.clear);
            }
        }

        /// <summary>
        /// The mouse: the row under it is selected when it moves or clicks; returns the row clicked (null when none), and
        /// <paramref name="side"/> -1 when the click was left of the row's value (a stepped row goes down), +1 otherwise.
        /// </summary>
        public Row Pointer(VisualElement root, out float side)
        {
            side = 1f;
            var mouse = Mouse.current;
            if (mouse == null || root.panel == null) return null;
            Vector2 at = mouse.position.ReadValue();
            bool click = mouse.leftButton.wasPressedThisFrame;
            if (at == pointer && !click) return null;
            pointer = at;
            Vector2 p = RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(at.x, Screen.height - at.y));
            for (int i = 0; i < rows.Count; i++)
            {
                if (!rows[i].Box.worldBound.Contains(p) || !rows[i].Enabled) continue;
                if (Index != i) { Index = i; Mark(); }
                if (!click) return null;
                side = p.x < rows[i].ValueText.worldBound.center.x ? -1f : 1f;
                return rows[i];
            }
            return null;
        }

        /// <summary>The save slots as rows: <paramref name="slots"/> in order, each with when it was saved and what it holds;
        /// <paramref name="usable"/> says which can be chosen (a load: those that read; a save: every manual slot).</summary>
        public static List<Row> SlotRows(IEnumerable<GameSystems.Saves.SaveSlot> slots, Func<GameSystems.Saves.SaveSlot, bool> usable)
        {
            var list = new List<Row>();
            foreach (var slot in slots)
            {
                var (label, value, note) = GameSaves.Describe(slot);
                list.Add(new Row { Id = slot.Id, Label = label, Value = value, Note = note, Enabled = usable(slot) });
            }
            return list;
        }
    }
}
