using System;
using System.Collections.Generic;
using GameSystems.Shops;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace OpenCity.Session
{
    /// <summary>
    /// BACKLOG 62, the interaction dialog UI kit: a shop, ATM or garage dialog over the game in the session's page style. It draws a
    /// <see cref="ShopDialog"/> (GameSystems shops: the rows, the selection, the confirm step and the money checks are there): the title,
    /// the player's cash, a row per item with its price on the right and a note under it (a colour swatch for a paint), rows the player
    /// cannot afford or cannot have now dimmed with the reason in red, the selected row framed in the accent, the confirm question,
    /// the last receipt or refusal and the keys. Arrows or W/S, the d-pad or the left stick move; Enter, Space or A choose and confirm;
    /// Esc, Backspace or B go back and close; the mouse selects and clicks rows. Opening it takes the player's controls (the session's
    /// Hold) but not the world: the clock, the traffic and the police go on.
    /// </summary>
    public sealed class ShopScreen : MonoBehaviour
    {
        public bool Open { get; private set; }
        public ShopDialog Dialog { get; private set; }
        /// <summary>The frame the dialog last shut (-1: never): its Esc / B does nothing else that frame (the pause menu, a prompt).</summary>
        public int ClosedFrame { get; private set; } = -1;
        /// <summary>Fired with what each key or click did (the host refreshes rows, starts the work after a purchase).</summary>
        public event Action<ShopResult> Acted;
        /// <summary>Rows rebuilt each frame from the host's state while open (prices, refusals); null: the rows stay as shown.</summary>
        public Func<IEnumerable<ShopItem>> Rows;
        /// <summary>The player's cash (the line under the title); null hides it.</summary>
        public Func<int> Cash;
        /// <summary>The line under the title, read each frame (the garage: whether a respray loses the police); null keeps the dialog's subtitle.</summary>
        public Func<string> Note;
        /// <summary>What Enter does, in the hint line: "Buy" (a shop), "Sell" (the dealer's bay), "Pay" (the impound).</summary>
        public string Accept = "Buy";
        /// <summary>The player's controls off and on (the session's Hold); whether they are off; whether a game screen pauses the game over it.</summary>
        public Action<bool> Hold;
        public Func<bool> Held, Paused;

        PanelSettings settings;
        VisualElement root, box, list, confirm;
        Label title, subtitle, cash, message, question, hint;
        readonly List<(VisualElement row, Label label, Label price, Label note, VisualElement swatch)> drawn = new List<(VisualElement, Label, Label, Label, VisualElement)>();
        int openedFrame = -1;
        Vector2 pointer = new Vector2(float.NaN, float.NaN);

        static readonly Color Problem = new Color32(0xef, 0x88, 0x7f, 255);
        static readonly Color Selection = new Color(240f / 255f, 199f / 255f, 126f / 255f, 0.16f);

        public static ShopScreen Create(Transform parent)
        {
            var go = new GameObject("Shop dialog");
            if (parent != null) go.transform.SetParent(parent, false);
            var screen = go.AddComponent<ShopScreen>();
            screen.Build();
            return screen;
        }

        void Build()
        {
            UIDocument document;
            (document, settings) = Page.Panel(gameObject, 80); // under the pause menu (90) and its slot pages (95)
            root = document.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;
            // on the left, clear of the HUD's right column (cash, bars, stars, the minimap) and above the car panel at the bottom
            root.style.alignItems = Align.FlexStart;
            root.style.justifyContent = Justify.Center;
            root.style.paddingLeft = 90;
            box = new VisualElement { name = "shop" };
            box.style.width = 560;
            box.style.paddingTop = box.style.paddingBottom = 24;
            box.style.paddingLeft = box.style.paddingRight = 28;
            box.style.backgroundColor = Page.Box;
            Page.Frame(box, Page.Rule);
            root.Add(box);
            title = Page.Text(box, "shop-title", "", 28, Page.Ink, true, 4);
            subtitle = Page.Text(box, "shop-subtitle", "", 15, Page.Caption);
            subtitle.style.marginTop = 4;
            subtitle.style.whiteSpace = WhiteSpace.Normal;
            cash = Page.Text(box, "shop-cash", "", 18, Page.Accent, true);
            cash.style.marginTop = 8;
            cash.style.marginBottom = 14;
            list = new VisualElement { name = "shop-rows" };
            box.Add(list);
            confirm = new VisualElement { name = "shop-confirm" };
            confirm.style.marginTop = 10;
            confirm.style.paddingTop = confirm.style.paddingBottom = 12;
            confirm.style.paddingLeft = confirm.style.paddingRight = 14;
            confirm.style.backgroundColor = new Color(240f / 255f, 199f / 255f, 126f / 255f, 0.10f);
            Page.Frame(confirm, Page.Accent);
            question = Page.Text(confirm, "shop-question", "", 20, Page.Ink, true);
            Page.Text(confirm, "shop-confirm-keys", "Enter or A  Confirm     Esc or B  Back", 14, Page.Caption).style.marginTop = 6;
            box.Add(confirm);
            message = Page.Text(box, "shop-message", "", 16, Page.Accent, true);
            message.style.marginTop = 10;
            message.style.whiteSpace = WhiteSpace.Normal;
            hint = Page.Text(box, "shop-hint", "W S or d-pad  Choose     Enter or A  Buy     Esc or B  Leave", 13, Page.Caption);
            hint.style.marginTop = 12;
            root.style.display = DisplayStyle.None;
        }

        /// <summary>Shows <paramref name="dialog"/> and takes the player's controls.</summary>
        public void Show(ShopDialog dialog)
        {
            if (dialog == null) return;
            Dialog = dialog;
            Open = true;
            openedFrame = Time.frameCount;
            pointer = new Vector2(float.NaN, float.NaN);
            title.text = dialog.Title;
            hint.text = "W S or d-pad  Choose     Enter or A  " + (string.IsNullOrEmpty(Accept) ? "Buy" : Accept) + "     Esc or B  Leave";
            Hold?.Invoke(true);
            root.style.display = DisplayStyle.Flex;
            Draw();
            Debug.Log($"[shop] {dialog.Title}: open, {dialog.Items.Count} rows");
        }

        /// <summary>Shuts the dialog; <paramref name="release"/> gives the controls back (false: something else holds them now, a bust or
        /// the garage's work behind the fade).</summary>
        public void Hide(bool release = true)
        {
            if (!Open) return;
            Open = false;
            ClosedFrame = Time.frameCount;
            Dialog?.Close();
            root.style.display = DisplayStyle.None;
            if (release) Hold?.Invoke(false);
        }

        void Update()
        {
            if (!Open || Dialog == null) return;
            bool paused = Paused != null && Paused();
            if (!paused && Held != null && !Held()) Hold?.Invoke(true); // the pause menu shut over it gave them back
            if (Rows != null && Dialog.Phase != ShopPhase.Closed) Dialog.Refresh(Rows());
            if (paused || openedFrame == Time.frameCount) { Draw(); return; } // the pause menu has the keys; the key that opened it
            var keys = MenuKeys.Read();
            ShopResult result = ShopResult.None;
            if (keys.Back) result = Dialog.Back();
            else if (keys.Accept) result = Dialog.Accept();
            else if (keys.Down) result = Dialog.Move(1);
            else if (keys.Up) result = Dialog.Move(-1);
            else result = Mouse();
            Act(result);
            if (Open) Draw();
        }

        /// <summary>What the key would do, for tests and the smoke route: Enter (<see cref="ShopDialog.Accept"/>), Esc, up or down.</summary>
        public ShopResult Press(string key)
        {
            if (!Open || Dialog == null) return ShopResult.None;
            if (Rows != null) Dialog.Refresh(Rows());
            var result = key switch
            {
                "accept" => Dialog.Accept(),
                "back" => Dialog.Back(),
                "down" => Dialog.Move(1),
                "up" => Dialog.Move(-1),
                _ => ShopResult.None,
            };
            Act(result);
            if (Open) Draw();
            return result;
        }

        /// <summary>Selects the row <paramref name="id"/> (tests, the smoke route).</summary>
        public bool Select(string id)
        {
            if (!Open || Dialog == null) return false;
            for (int i = 0; i < Dialog.Items.Count; i++)
                if (Dialog.Items[i].Id == id) { Dialog.Point(i); Draw(); return Dialog.Index == i; }
            return false;
        }

        void Act(ShopResult result)
        {
            if (result == ShopResult.None) return;
            if (result == ShopResult.Bought) Debug.Log($"[shop] {Dialog.Title}: bought {Dialog.Bought.Id} for ${Dialog.Bought.Price}");
            else if (result == ShopResult.Refused) Debug.Log($"[shop] {Dialog.Title}: refused {Dialog.Selected?.Id}: {Dialog.Message}");
            if (result == ShopResult.Closed) Hide();
            Acted?.Invoke(result);
        }

        ShopResult Mouse()
        {
            var mouse = UnityEngine.InputSystem.Mouse.current;
            if (mouse == null || root.panel == null) return ShopResult.None;
            Vector2 at = mouse.position.ReadValue();
            bool click = mouse.leftButton.wasPressedThisFrame;
            if (at == pointer && !click) return ShopResult.None;
            pointer = at;
            Vector2 p = RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(at.x, Screen.height - at.y));
            if (Dialog.Phase == ShopPhase.Confirming)
                return click ? (confirm.worldBound.Contains(p) ? Dialog.Accept() : Dialog.Back()) : ShopResult.None;
            for (int i = 0; i < drawn.Count && i < Dialog.Items.Count; i++)
            {
                if (!drawn[i].row.worldBound.Contains(p)) continue;
                var moved = Dialog.Point(i);
                return click ? Dialog.Accept() : moved;
            }
            return ShopResult.None;
        }

        /// <summary>The dialog drawn again from its state.</summary>
        void Draw()
        {
            var d = Dialog;
            if (d == null) return;
            Set(subtitle, (Note != null ? Note() : d.Subtitle) ?? "");
            subtitle.style.display = subtitle.text.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            if (Cash != null) { cash.text = "Cash  " + ShopDialog.Dollars(Cash()); cash.style.display = DisplayStyle.Flex; }
            else cash.style.display = DisplayStyle.None;
            while (drawn.Count < d.Items.Count) drawn.Add(MakeRow(drawn.Count));
            for (int i = 0; i < drawn.Count; i++)
            {
                var (row, label, price, note, swatch) = drawn[i];
                bool shown = i < d.Items.Count;
                row.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
                if (!shown) continue;
                var item = d.Items[i];
                string why = d.Why(item);
                bool selected = i == d.Index;
                Set(label, item.Label ?? "");
                Set(price, ShopDialog.PriceText(item));
                price.style.color = why == ShopDialog.NoCash ? Problem : Page.Accent;
                string line = why ?? item.Note ?? "";
                Set(note, line);
                note.style.color = why != null ? Problem : Page.Caption;
                note.style.display = line.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
                Color c = default;
                bool paint = !string.IsNullOrEmpty(item.Swatch) && ColorUtility.TryParseHtmlString(item.Swatch, out c);
                swatch.style.display = paint ? DisplayStyle.Flex : DisplayStyle.None;
                if (paint) swatch.style.backgroundColor = c;
                row.style.opacity = why != null ? 0.5f : 1f;
                row.style.backgroundColor = selected ? Selection : Color.clear;
                Page.Frame(row, selected ? Page.Accent : Color.clear);
            }
            bool confirming = d.Phase == ShopPhase.Confirming;
            confirm.style.display = confirming ? DisplayStyle.Flex : DisplayStyle.None;
            if (confirming) Set(question, d.Question);
            Set(message, d.Message ?? "");
            message.style.color = d.MessageIsRefusal ? Problem : Page.Accent;
            message.style.display = string.IsNullOrEmpty(d.Message) ? DisplayStyle.None : DisplayStyle.Flex;
            hint.style.display = confirming ? DisplayStyle.None : DisplayStyle.Flex;
        }

        static void Set(Label l, string text) { if (l.text != text) l.text = text; }

        (VisualElement, Label, Label, Label, VisualElement) MakeRow(int i)
        {
            var row = new VisualElement { name = "shop-row-" + i };
            row.style.paddingTop = row.style.paddingBottom = 8;
            row.style.paddingLeft = row.style.paddingRight = 12;
            row.style.marginBottom = 4;
            Page.Frame(row, Color.clear);
            var top = new VisualElement();
            top.style.flexDirection = FlexDirection.Row;
            top.style.justifyContent = Justify.SpaceBetween;
            top.style.alignItems = Align.Center;
            row.Add(top);
            var left = new VisualElement();
            left.style.flexDirection = FlexDirection.Row;
            left.style.alignItems = Align.Center;
            top.Add(left);
            var swatch = new VisualElement { name = row.name + "-swatch", pickingMode = PickingMode.Ignore };
            swatch.style.width = swatch.style.height = 18;
            swatch.style.marginRight = 10;
            Page.Frame(swatch, Page.Rule);
            left.Add(swatch);
            var label = Page.Text(left, row.name + "-label", "", 19, Page.Ink, true);
            var price = Page.Text(top, row.name + "-price", "", 18, Page.Accent, true);
            var note = Page.Text(row, row.name + "-note", "", 14, Page.Caption);
            note.style.marginTop = 3;
            note.style.whiteSpace = WhiteSpace.Normal;
            list.Add(row);
            return (row, label, price, note, swatch);
        }

        void OnDestroy()
        {
            if (settings != null) Destroy(settings);
        }
    }
}
