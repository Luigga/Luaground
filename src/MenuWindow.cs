using System;
using System.Collections.Generic;
using MoonSharp.Interpreter;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Luaground
{
    /// <summary>
    /// Keeps the game from reacting, with the counter that the game's own colour picker and number fields use (Global.AddUiBlocker).
    /// Counts what all windows of all mods hold together, so that they can tell their own blocking from somebody else's.
    /// </summary>
    internal static class MenuBlock
    {
        private static Global on;
        private static int count, map;

        private static void Look()      // the game's counter is gone with its map
        {
            if (ReferenceEquals(on, Global.main)) return;
            on = Global.main; count = 0; map++;
        }

        public static int Count { get { Look(); return count; } }

        /// <summary>mine: 0 = not blocking, otherwise the map in which it was taken.</summary>
        public static void Set(ref int mine, bool want)
        {
            Look();
            if (mine != map) mine = 0;
            if (want == (mine != 0) || !on) return;
            if (want) { on.AddUiBlocker(); count++; mine = map; }
            else
            {
                mine = 0; count--;
                if (on.ActiveUiBlockers > 0) on.RemoveUiBlocker();
            }
        }
    }

    /// <summary>
    /// The window in the game. Built when it is first needed in a map, hidden while closed, thrown away with the map.
    /// The mouse only leaves notes; everything happens in Frame, where one mistake closes the window and nothing else.
    /// </summary>
    internal sealed class MenuWindow
    {
        public readonly ModHost Host;
        public readonly MenuToasts Toasts;
        public readonly MenuPictures Pictures;
        public readonly List<MenuTab> Tabs = new List<MenuTab>();
        public string Title, Subtitle, Image, KeyId;
        public Color A, B;
        public float W, H;
        public MenuAsk OnOpen, OnClose, OnKey;
        public bool KeyPressed;                     // set by the mod.key function

        private bool open, told;
        private float shown;                        // 0 hidden .. 1 there
        private int current;
        private int failures, block, keyFrame = -1, escapeFrame = -1, unfocused;
        private bool pressing, pressedInside, typing, forcedHud;
        private readonly List<Action> notes = new List<Action>(), doing = new List<Action>();

        // what exists in the map
        private RectTransform root, view, content, marker, knob;
        private CanvasGroup group;
        private MenuShape fadeTop, fadeBottom, knobShape;
        private MenuHot barHot;
        private TextMeshProUGUI footName, footText, keyText, nothing, meter;
        private readonly List<TabButton> buttons = new List<TabButton>();
        private readonly List<MenuView> views = new List<MenuView>();
        private float builtScale, markerY, scroll, scrollAim, contentHeight, barGlow;
        private int builtTabs = -1, builtTab = -1, builtRevision = -1, cursor;
        private bool layoutStale;
        private string builtQuery = "";
        private MenuHot hover, grabbed;
        private bool grabStarted;
        private Vector2 grabFrom, middle = new Vector2(0.5f, 0.52f);

        private sealed class TabButton { public MenuShape Over, Icon; public TextMeshProUGUI Label; public MenuHot Hot; public float Y, Glow; public bool Lit; }

        public MenuWindow(ModHost host)
        {
            Host = host;
            Pictures = new MenuPictures(host);
            Toasts = new MenuToasts();
        }

        public void Start()
        {
            Host.Frame += Frame;
            Host.MapChanged += () => { open = false; Toasts.Clear(); TearDown(); };
            Host.Stopped += () => { open = false; try { Toasts.Clear(); TearDown(); } finally { Pictures.Free(); } };
        }

        // ------------------------------------------------------------------ what Lua and the player ask for

        public bool IsOpen { get { return open; } }

        /// <summary>Takes effect in the next frame that has a map, so it may be called at any time.</summary>
        public void Open(string tab)
        {
            if (tab != null)
            {
                int i = Tabs.FindIndex(t => string.Equals(t.Name, tab, StringComparison.OrdinalIgnoreCase));
                if (i < 0) throw new ScriptRuntimeException("menu:open: there is no tab \"" + tab + "\"");
                current = i;
            }
            open = true;
        }
        public void Close() { open = false; }
        public void Toggle() { if (open) Close(); else Open(null); }
        /// <summary>The mod may say which tab the key opens, for example the one for the body part that is selected.</summary>
        private void ByKey()
        {
            DynValue tab = open || OnKey == null ? null : OnKey.Call();
            if (Gone) return;
            int i = tab == null || tab.Type != DataType.String ? -1 : Tabs.FindIndex(t => string.Equals(t.Name, tab.String, StringComparison.OrdinalIgnoreCase));
            if (i < 0) Toggle(); else Open(Tabs[i].Name);
        }

        public MenuTab Tab { get { return current < Tabs.Count ? Tabs[current] : null; } }
        public float ContentWidth { get { return W - MenuLook.Side - MenuLook.Pad - MenuLook.Pad - 6; } }
        public float Scale { get { return builtScale; } }

        // ------------------------------------------------------------------ notes from the mouse

        public void Entered(MenuHot h) { if (!string.IsNullOrEmpty(h.Name) || !string.IsNullOrEmpty(h.Description)) hover = h; }
        public void Left(MenuHot h) { if (hover == h) hover = null; }
        public void Later(Action a) { if (notes.Count < 50) notes.Add(a); }
        public void Grab(MenuHot h) { grabbed = h; grabStarted = true; }
        /// <summary>True in the first frame of a drag.</summary>
        public bool GrabStarted { get { return grabStarted; } }
        public bool Grabs(MenuHot h) { return grabbed && grabbed == h; }

        public static void Sound()
        {
            if (UISoundBehaviour.Main) UISoundBehaviour.Main.Blip();
        }

        /// <summary>Runs a Lua function of a button. False if it failed.</summary>
        public bool Run(DynValue f, params DynValue[] args)
        {
            if (f == null) return true;
            bool good = Host.Call(f, args) != null;
            AskAgain();
            return good;
        }
        /// <summary>After something was pressed everything on the screen is asked at once.</summary>
        public void AskAgain() { for (int i = 0; i < views.Count; i++) views[i].NextAsk = 0; }

        // ------------------------------------------------------------------ every frame

        private void Frame(float gameTime)
        {
            try { Live(Mathf.Min(Time.unscaledDeltaTime, 0.1f)); }
            catch (Exception e)
            {
                failures++;
                if (failures <= 3) Host.Log("error: the menu window had a problem and was closed: " + e);
                open = false;
                try { TearDown(); } catch (Exception) { root = null; }
                MenuBlock.Set(ref block, false);
            }
        }

        private void Live(float dt)
        {
            if (Gone)
            {
                open = false;
                if (root || block != 0) TearDown();
                return;
            }
            Keys();
            if (told != open)
            {
                told = open;
                MenuAsk f = open ? OnOpen : OnClose;
                if (f != null) f.Call();
                if (Gone) return;
            }
            Toasts.Frame(dt);
            if (!open && shown <= 0)
            {
                if (block != 0) Block(false);
                return;
            }
            if (failures >= 3) { open = false; return; }       // it cannot be drawn in this version of the game

            Canvas canvas = GameCanvas();
            if (!canvas) { Block(false); return; }
            if (open && !canvas.enabled)
            {
                if (root && shown > 0.5f) open = false;         // the player has just hidden the whole interface
                else canvas.enabled = forcedHud = true;         // the pause menu does the same; undone when the window closes
            }
            if (open && (!root || builtTabs != Tabs.Count || Mathf.Abs(builtScale - WantedScale()) > 0.001f)) Build(canvas);
            if (!root) { shown = 0; return; }

            if (open && !root.gameObject.activeSelf) { root.gameObject.SetActive(true); AskAgain(); }
            shown = Mathf.MoveTowards(shown, open ? 1 : 0, dt / (open ? 0.16f : 0.11f));
            if (shown <= 0) { Hide(); return; }
            float soft = 1 - (1 - shown) * (1 - shown);
            group.alpha = soft;
            group.blocksRaycasts = open;

            Notes();
            if (Gone || !root) return;
            if (open)
            {
                Dragging();
                if (Gone || !root) return;
                LoadTab();
                Poll();
                if (Gone || !root) return;
                Wheel(canvas);
                Arrange(dt);
                for (int i = 0; i < views.Count; i++) if (views[i].OnScreen) views[i].Tick(dt);
                Decorate(dt);
            }
            Place(canvas, 0.965f + 0.035f * soft);
            Block(open && canvas.enabled);
        }

        private bool Gone { get { return Host.IsStopped || Host.Box.Dead != null; } }

        internal static Canvas GameCanvas()
        {
            Global g = Global.main;
            return g && g.CatalogToggleBehaviour && g.PauseMenu ? g.CatalogToggleBehaviour.Canvas : null;
        }

        /// <summary>No pause menu, no dialog, and no text field of the game has the keyboard.</summary>
        private static bool KeysFree()
        {
            Global g = Global.main;
            return g && !g.GetPausedMenu() && !DialogBox.IsAnyDialogboxOpen && !TriggerEditorBehaviour.IsBeingEdited && g.ActiveUiBlockers <= MenuBlock.Count;
        }

        private void Keys()
        {
            int now = Time.frameCount;
            typing = Typing();
            if (KeyPressed)
            {
                KeyPressed = false;
                keyFrame = now;
                ByKey();
            }
            else if (KeyId != null && keyFrame != now && MenuBlock.Count > 0 && !typing && InputSystem.Down(KeyId) && KeysFree())
            {
                keyFrame = now;         // mod.key is silent while a window of ours blocks the keys
                ByKey();
            }
            if (open && !typing && (InputSystem.Down("pause") || Input.GetKeyDown(KeyCode.Escape)) && KeysFree())
            {
                Close();
                escapeFrame = now;      // the game looks at Escape after us; blocked for this frame it does not open its pause menu
                Block(false);
            }
        }

        private bool Typing()
        {
            EventSystem events = EventSystem.current;
            GameObject chosen = events ? events.currentSelectedGameObject : null;
            if (!chosen || !root || !chosen.transform.IsChildOf(root)) { unfocused = 0; return false; }
            TMP_InputField field = chosen.GetComponent<TMP_InputField>();
            if (!field) return false;
            unfocused = field.isFocused ? 0 : unfocused + 1;
            if (unfocused < 3) return true;
            events.SetSelectedGameObject(null);     // Enter was pressed: the keys belong to the game again
            unfocused = 0;
            return false;
        }

        private void Block(bool there)
        {
            bool any = Input.GetMouseButton(0) || Input.GetMouseButton(1) || Input.GetMouseButton(2) || InputSystem.Held("drag");
            bool down = Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1) || Input.GetMouseButtonDown(2);
            bool up = Input.GetMouseButtonUp(0) || Input.GetMouseButtonUp(1) || Input.GetMouseButtonUp(2) || InputSystem.Up("drag");
            bool over = there && root && RectTransformUtility.RectangleContainsScreenPoint(root, Input.mousePosition, null);
            // whoever gets the press also gets the release: something dragged in the world is let go even over the window, and the other way round
            if (pressing && !any && !up) pressing = false;
            if (!pressing && any) { pressing = true; pressedInside = over && down; }
            Global g = Global.main;
            bool own = g && !g.GetPausedMenu() && !DialogBox.IsAnyDialogboxOpen;        // those block the game themselves
            bool want = own && (pressing ? pressedInside : over) || own && there && typing;
            MenuBlock.Set(ref block, want || escapeFrame == Time.frameCount);
        }

        private void Notes()
        {
            if (notes.Count == 0) return;
            doing.AddRange(notes);
            notes.Clear();
            try { for (int i = 0; i < doing.Count && !Gone && root; i++) doing[i](); }
            finally { doing.Clear(); }
        }

        private void Dragging()
        {
            if (!grabbed) return;
            if (!grabStarted && !Input.GetMouseButton(0)) { grabbed = null; AskAgain(); return; }
            MenuHot h = grabbed;
            h.Drag(Input.mousePosition);
            grabStarted = false;
        }

        // ------------------------------------------------------------------ the contents of a tab

        private void LoadTab()
        {
            MenuTab tab = Tab;
            if (tab == null) return;
            bool other = builtTab != current;
            if (!other && builtRevision == tab.Revision) return;
            DropViews();
            builtTab = current; builtRevision = tab.Revision;
            foreach (MenuItem i in tab.Items)
            {
                MenuView v = MenuView.For(i);
                v.Prepare(this, content, ContentWidth);
                views.Add(v);
            }
            scroll = scrollAim = tab.Scroll;
            builtQuery = null;
            cursor = 0;
            for (int i = 0; i < views.Count && !Gone; i++)
            {
                AskShow(views[i]);
                if (views[i].NeedsAskAlways) views[i].Ask();
                views[i].NextAsk = Time.unscaledTime + 0.2f;
            }
            layoutStale = true;
        }

        private void DropViews()
        {
            Unfocus();
            hover = null; grabbed = null;
            foreach (MenuView v in views) if (v.Root) UnityEngine.Object.Destroy(v.Root.gameObject);
            views.Clear();
        }

        private void AskShow(MenuView v)
        {
            if (v.Item.Show == null) return;
            bool now = v.Item.Show.Yes(false);
            if (now != v.Item.Shown) { v.Item.Shown = now; layoutStale = true; }
        }

        /// <summary>A few elements per frame, so that each is asked five times per second at most and the calls are spread out.</summary>
        private void Poll()
        {
            float now = Time.unscaledTime;
            int budget = Mathf.Max(4, views.Count / 8);
            for (int k = 0; k < views.Count && budget > 0; k++)
            {
                if (++cursor >= views.Count) cursor = 0;
                MenuView v = views[cursor];
                if (v.NextAsk > now || v.Item.Show == null && !v.OnScreen && !v.NeedsAskAlways) continue;
                v.NextAsk = now + 0.2f;
                budget--;
                AskShow(v);
                if ((v.OnScreen || v.NeedsAskAlways) && v.Item.Shown) v.Ask();
                if (Gone) return;
            }
        }

        public void Relayout() { layoutStale = true; }

        /// <summary>The height of a wrapped text.</summary>
        public float Measure(string text, float width, float size)
        {
            meter.fontSize = size;
            return Mathf.Max(size, meter.GetPreferredValues(text, width, 10000).y);
        }

        private void Filter(MenuTab tab)
        {
            builtQuery = tab.Query;
            string[] words = tab.Query.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (MenuView v in views) if (v.Item.Kind == MenuKind.Search && !v.Item.Shown) words = new string[0];       // a hidden search field hides nothing
            bool below = false;
            MenuView header = null;
            int found = 0;
            foreach (MenuView v in views)
            {
                bool fits = true;
                if (words.Length > 0 && !below && v.Item.Kind != MenuKind.Search)       // the field only filters what is below it
                {
                    if (v.Item.Parts != null) foreach (MenuPart p in v.Item.Parts) p.Fits = true;
                    v.Fits = true;
                    continue;
                }
                if (words.Length > 0)
                    switch (v.Item.Kind)
                    {
                        case MenuKind.Search: below = true; break;
                        case MenuKind.Header: fits = !below; header = below ? v : null; break;
                        case MenuKind.Row: case MenuKind.Text: fits = !below; break;
                        case MenuKind.Cards: case MenuKind.Grid:
                            fits = false;
                            foreach (MenuPart p in v.Item.Parts) fits |= (p.Fits = Has(p.Text, words)) && p.Shown;
                            break;
                        default: fits = Has(v.Item.Text, words); break;
                    }
                else if (v.Item.Kind == MenuKind.Cards || v.Item.Kind == MenuKind.Grid) foreach (MenuPart p in v.Item.Parts) p.Fits = true;
                v.Fits = fits;
                if (!fits || !v.Item.Shown || v.Item.Kind <= MenuKind.Text || v.Item.Kind == MenuKind.Row || v.Item.Kind == MenuKind.Search) continue;
                found++;
                if (header != null) { header.Fits = true; header = null; }      // a headline stays if something below it does
            }
            nothing.gameObject.SetActive(words.Length > 0 && found == 0);
        }
        private static bool Has(string text, string[] words)
        {
            foreach (string w in words) if (text.IndexOf(w, StringComparison.OrdinalIgnoreCase) < 0) return false;
            return true;
        }

        private float ViewHeight { get { return H - MenuLook.Title - MenuLook.Foot; } }

        private void Arrange(float dt)
        {
            MenuTab tab = Tab;
            if (tab == null) return;
            if (layoutStale || builtQuery != tab.Query)
            {
                layoutStale = false;
                Filter(tab);
                float y = MenuLook.Pad;
                foreach (MenuView v in views)
                {
                    if (!v.Item.Shown || !v.Fits) continue;
                    v.Y = y; v.H = v.Height();
                    if (v.Root) v.Root.anchoredPosition = new Vector2(MenuLook.Pad, -y);
                    y += v.H + MenuLook.Gap;
                }
                MenuMake.Place(nothing.rectTransform, MenuLook.Pad, y + 10, ContentWidth, 30);
                contentHeight = y + MenuLook.Pad - MenuLook.Gap;
            }
            float most = Mathf.Max(0, contentHeight - ViewHeight);
            scrollAim = Mathf.Clamp(scrollAim, 0, most);
            scroll = Mathf.Min(scroll, most);
            if (Mathf.Abs(scroll - scrollAim) < 0.5f) scroll = scrollAim;
            else scroll = Mathf.Lerp(scrollAim, scroll, Mathf.Exp(-18 * dt));
            tab.Scroll = scrollAim;
            content.anchoredPosition = new Vector2(0, Mathf.Round(scroll * builtScale) / builtScale);       // whole pixels keep the letters sharp

            for (int i = 0; i < views.Count; i++)
            {
                MenuView v = views[i];
                bool on = v.Item.Shown && v.Fits && v.Y + v.H > scroll - 40 && v.Y < scroll + ViewHeight + 40;
                if (on == v.OnScreen && (!on || v.Root)) continue;
                v.OnScreen = on;
                if (on && !v.Root)
                {
                    v.Create();
                    v.Ask();
                    if (Gone) return;
                }
                else if (v.Root) { v.Root.gameObject.SetActive(on); if (on) v.NextAsk = 0; }
            }
        }

        /// <summary>Is this part of a view (counted from its top) inside the visible area or close to it?</summary>
        public bool Near(MenuView v, float from, float to) { return v.Y + to > scroll - 60 && v.Y + from < scroll + ViewHeight + 60; }

        private void Wheel(Canvas canvas)
        {
            float d = Input.mouseScrollDelta.y;
            if (d == 0 || grabbed || !canvas.enabled || !KeysFree()) return;
            if (RectTransformUtility.RectangleContainsScreenPoint(root, Input.mousePosition, null)) scrollAim -= Mathf.Clamp(d, -5, 5) * 74;
        }

        // ------------------------------------------------------------------ place and size

        private float WantedScale()     // readable on small screens, and never larger than the screen
        {
            float s = Mathf.Clamp(Screen.height / 1080f, 0.85f, 4);
            return Mathf.Max(0.3f, Mathf.Min(s, Mathf.Min((Screen.width - 12) / W, (Screen.height - 12) / H)));
        }

        private void Place(Canvas canvas, float grow)
        {
            Vector2 p = OnScreen(new Vector2(middle.x * Screen.width, middle.y * Screen.height));
            float unit = Mathf.Max(0.01f, canvas.scaleFactor);      // screen pixels per unit of the game's own interface
            root.anchoredPosition = new Vector2(Mathf.Round(p.x - W * builtScale / 2) + W * builtScale / 2, Mathf.Round(p.y - H * builtScale / 2) + H * builtScale / 2) / unit;
            root.localScale = Vector3.one * (builtScale / unit * grow);
        }

        private Vector2 OnScreen(Vector2 p)     // the middle of the window, so that all of it can be seen
        {
            float w = Screen.width, h = Screen.height, hw = Mathf.Min(W * builtScale / 2 + 4, w / 2), hh = Mathf.Min(H * builtScale / 2 + 4, h / 2);
            return new Vector2(Mathf.Clamp(p.x, hw, w - hw), Mathf.Clamp(p.y, hh, h - hh));
        }

        private void DragTitle(Vector2 mouse)
        {
            var size = new Vector2(Mathf.Max(1, Screen.width), Mathf.Max(1, Screen.height));
            if (grabStarted) { grabFrom = mouse - OnScreen(Vector2.Scale(middle, size)); return; }
            Vector2 p = OnScreen(mouse - grabFrom);
            middle = new Vector2(p.x / size.x, p.y / size.y);
            Storage.Of(Host).SetWindow(middle);
        }

        private void DragBar(Vector2 mouse)
        {
            Vector2 p;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(view, mouse, null, out p)) return;
            float length = KnobLength(), room = ViewHeight - 12 - length;
            if (room <= 0) return;
            float y = -p.y - 6;
            if (grabStarted)
            {
                float at = scroll / Mathf.Max(1, contentHeight - ViewHeight) * room;
                grabFrom = new Vector2(0, y >= at && y <= at + length ? y - at : length / 2);
            }
            scrollAim = scroll = Mathf.Clamp01((y - grabFrom.y) / room) * Mathf.Max(0, contentHeight - ViewHeight);
        }
        private float KnobLength() { return Mathf.Max(36, (ViewHeight - 12) * ViewHeight / Mathf.Max(contentHeight, ViewHeight)); }

        // ------------------------------------------------------------------ building

        private void Build(Canvas canvas)
        {
            bool again = root;
            TearDown(true);
            if (Tabs.Count == 0) Tabs.Add(new MenuTab { Name = "Menu" });
            if (current >= Tabs.Count) current = 0;
            Vector2? saved = Storage.Of(Host).Window;
            if (saved != null) middle = saved.Value;
            builtScale = WantedScale();
            builtTabs = Tabs.Count;
            MenuShape.Pixel = 1 / builtScale;
            MenuMake.Fonts();

            root = MenuMake.Box(Title + " menu", canvas.transform, 0, 0, W, H);
            root.anchorMin = root.anchorMax = Vector2.zero;
            root.pivot = new Vector2(0.5f, 0.5f);
            BelowPauseMenu(root);
            group = root.gameObject.AddComponent<CanvasGroup>();
            group.alpha = 0;
            Place(canvas, 1);

            float title = MenuLook.Title, side = MenuLook.Side, corner = MenuLook.Corner;
            MenuMake.Shape("shadow", root, -30, -22, W + 60, H + 62, corner + 26, new Color(0, 0, 0, 0.6f)).Shadow(38);
            MenuMake.Shape("back", root, 0, 0, W, H, corner, Color.white).Down(MenuLook.Top, MenuLook.Bottom).raycastTarget = true;
            MenuMake.Shape("side", root, 0, title, side, H - title, corner, MenuLook.SideBack).Square(true, true, false, true);

            Color dark = MenuLook.Mix(MenuLook.Bottom, A, 0.32f);
            MenuShape bar = MenuMake.Shape("title", root, 0, 0, W, title, corner, dark).Square(false, false, true, true);
            Texture banner = Pictures.Get(Image);
            if (!banner) bar.Across(dark, MenuLook.Mix(MenuLook.Bottom, B, 0.32f));
            MenuMake.Hot(this, bar, null).Drag = DragTitle;
            if (banner)
            {
                float w = Mathf.Min(W, title * banner.width / Mathf.Max(1, banner.height));
                MenuMake.Shape("banner", root, W - w, 0, w, title, corner, Color.white).Square(false, w < W, true, true).Picture(banner);
                MenuMake.Shape("veil", root, W - w - 1, 0, Mathf.Min(w, 250), title, 0, dark).Across(dark, MenuLook.Fade(dark, 0));
            }
            MenuMake.Shape("accent", root, 0, title - 2, W, 2, 0, A).Across(A, B);
            MenuMake.Text(root, Title, 22, 17, W - 90, 32, MenuLook.TitleSize, Color.white, true);
            MenuMake.Text(root, Subtitle, 23, 47, W - 90, 20, MenuLook.SubtitleSize, MenuLook.Light(B));

            MenuShape x = MenuMake.Shape("close", root, W - 32, 7, 25, 25, 7, new Color(0, 0, 0, 0.5f));
            MenuMake.Hot(this, x, () => { Sound(); Close(); }, "Close", "");
            MenuMake.Stroke(x.transform, 12.5f, 12.5f, 13, 2, 45, MenuLook.White);
            MenuMake.Stroke(x.transform, 12.5f, 12.5f, 13, 2, -45, MenuLook.White);

            BuildTabs(title, side);

            view = MenuMake.Box("view", root, side, title, W - side, ViewHeight);
            view.gameObject.AddComponent<RectMask2D>();
            content = MenuMake.Box("content", view, 0, 0, W - side, ViewHeight);
            nothing = MenuMake.Text(content, "Nothing found", 0, 0, ContentWidth, 30, MenuLook.TextSize, MenuLook.Dim, false, TextAlignmentOptions.Center);
            nothing.gameObject.SetActive(false);
            Color above = MenuLook.Mix(MenuLook.Top, MenuLook.Bottom, title / H), below = MenuLook.Mix(MenuLook.Top, MenuLook.Bottom, 1 - MenuLook.Foot / H);
            fadeTop = MenuMake.Shape("fade", root, side, title, W - side - MenuLook.BarZone, 18, 0, above).Down(above, MenuLook.Fade(above, 0));
            fadeBottom = MenuMake.Shape("fade", root, side, H - MenuLook.Foot - 18, W - side - MenuLook.BarZone, 18, 0, below).Down(MenuLook.Fade(below, 0), below);

            MenuShape zone = MenuMake.Shape("bar", root, W - MenuLook.BarZone, title + 6, MenuLook.BarZone, ViewHeight - 12, 0, new Color(0, 0, 0, 0.02f));
            barHot = MenuMake.Hot(this, zone, null);
            barHot.Drag = DragBar;
            knobShape = MenuMake.Shape("knob", zone.transform, (MenuLook.BarZone - MenuLook.Bar) / 2, 0, MenuLook.Bar, 40, MenuLook.Bar / 2, MenuLook.Fade(Color.white, 0.55f));
            knob = knobShape.rectTransform;

            MenuMake.Shape("line", root, side + MenuLook.Pad, H - MenuLook.Foot, W - side - 2 * MenuLook.Pad, 1, 0, MenuLook.Edge);
            footName = MenuMake.Text(root, "", side + MenuLook.Pad, H - MenuLook.Foot, 10, MenuLook.Foot, MenuLook.SmallSize, MenuLook.White, true);
            footText = MenuMake.Text(root, "", side + MenuLook.Pad, H - MenuLook.Foot, ContentWidth, MenuLook.Foot, MenuLook.SmallSize, MenuLook.Grey);
            footText.enableWordWrapping = true;         // a long one becomes smaller, in two lines
            footText.fontSizeMax = MenuLook.SmallSize;
            footText.fontSizeMin = 10.5f;
            footText.enableAutoSizing = true;
            meter = MenuMake.Text(root, "", 0, 0, 100, 20, MenuLook.TextSize, Color.clear);
            meter.enableWordWrapping = true;
            MenuMake.Shape("edge", root, 0, 0, W, H, corner, MenuLook.Edge).Outline(1);
            if (!again) shown = 0;
        }

        /// <summary>Above the toolbox and the tool bar, below the pause menu, dialogs and tooltips of the game.</summary>
        internal static void BelowPauseMenu(RectTransform r)
        {
            Transform t = Global.main.PauseMenu.transform;
            while (t.parent && t.parent != r.parent) t = t.parent;
            if (!t.parent) return;
            r.SetAsFirstSibling();                      // first, because taking it out from before the pause menu moves that one
            r.SetSiblingIndex(t.GetSiblingIndex() - 1);
        }

        private void BuildTabs(float title, float side)
        {
            float room = H - title - MenuLook.Foot - 24, step = Mathf.Min(MenuLook.TabHeight + MenuLook.TabGap, room / Tabs.Count), high = step - MenuLook.TabGap;
            MenuShape mark = MenuMake.Shape("marker", root, 10, title + 12, side - 20, high, MenuLook.TabCorner, A).Across(MenuLook.Fade(A, 0.42f), MenuLook.Fade(B, 0.16f));
            marker = mark.rectTransform;
            MenuMake.Shape("accent", marker, 0, 8, 3.5f, high - 16, 1.75f, A).Down(MenuLook.Light(A), B);
            for (int i = 0; i < Tabs.Count; i++)
            {
                int n = i;
                var b = new TabButton { Y = title + 12 + i * step };
                MenuShape place = MenuMake.Shape("tab", root, 10, b.Y, side - 20, high, MenuLook.TabCorner, new Color(1, 1, 1, 0.012f));
                b.Hot = MenuMake.Hot(this, place, () => { if (current != n) { Sound(); current = n; } });
                b.Over = MenuMake.Shape("over", place.transform, 0, 0, side - 20, high, MenuLook.TabCorner, MenuLook.Over);
                b.Over.Visible = 0;
                Texture icon = Pictures.Get(Tabs[i].Icon);
                if (icon) b.Icon = MenuMake.Shape("icon", place.transform, 14, (high - MenuLook.TabIcon) / 2, MenuLook.TabIcon, MenuLook.TabIcon, 0, MenuLook.Grey).Picture(icon);
                b.Label = MenuMake.Text(place.transform, Tabs[i].Name, icon ? 44 : 16, 0, side - 20 - (icon ? 50 : 22), high, MenuLook.TabSize, MenuLook.Grey);
                buttons.Add(b);
            }
            markerY = buttons[current].Y;
            MenuMake.Place(marker, 10, markerY, side - 20, high);
            keyText = MenuMake.Text(root, "", 22, H - MenuLook.Foot, side - 30, MenuLook.Foot, MenuLook.SmallSize, MenuLook.Dim);
        }

        /// <summary>Tabs, scroll bar and the line at the bottom.</summary>
        private void Decorate(float dt)
        {
            for (int i = 0; i < buttons.Count; i++)
            {
                TabButton b = buttons[i];
                if (MenuLook.Glide(ref b.Glow, b.Hot.Over && i != current ? 1 : 0, dt, 18)) b.Over.Visible = b.Glow;
                bool lit = i == current;
                if (lit == b.Lit) continue;
                b.Lit = lit;
                b.Label.color = lit ? Color.white : MenuLook.Grey;
                if (b.Icon) b.Icon.color = lit ? Color.white : MenuLook.Grey;
            }
            if (MenuLook.Glide(ref markerY, buttons[current].Y, dt, 20)) marker.anchoredPosition = new Vector2(10, -markerY);

            float most = contentHeight - ViewHeight;
            bool long_ = most > 1;
            if (barHot.gameObject.activeSelf != long_) barHot.gameObject.SetActive(long_);
            if (long_)
            {
                MenuLook.Glide(ref barGlow, barHot.Over || Grabs(barHot) ? 1 : 0, dt, 16);
                float length = KnobLength(), wide = MenuLook.Bar + 3 * barGlow;
                MenuMake.Place(knob, (MenuLook.BarZone - wide) / 2, Mathf.Clamp01(scroll / most) * (ViewHeight - 12 - length), wide, length);
                knobShape.Visible = 0.45f + 0.55f * barGlow;
            }
            fadeTop.Visible = long_ ? Mathf.Clamp01(scroll / 24) : 0;
            fadeBottom.Visible = long_ ? Mathf.Clamp01((most - scroll) / 24) : 0;

            string name = "", text = "";
            if (hover) { name = hover.Name ?? ""; text = hover.Description ?? ""; }
            if (footName.text != name)
            {
                footName.text = name;
                float w = name.Length == 0 ? 0 : Mathf.Min(footName.GetPreferredValues(name).x + 10, ContentWidth);
                MenuMake.Place(footName.rectTransform, MenuLook.Side + MenuLook.Pad, H - MenuLook.Foot, w, MenuLook.Foot);
                MenuMake.Place(footText.rectTransform, MenuLook.Side + MenuLook.Pad + w, H - MenuLook.Foot, Mathf.Max(10, ContentWidth - w), MenuLook.Foot);
            }
            if (footText.text != text) footText.text = text;
            string key = KeyId == null ? "Escape: close" : KeyHint();
            if (keyText.text != key) keyText.text = key;
        }

        private string keyHint = "", keyName;
        private string KeyHint()
        {
            string now = InputSystem.GetDisplayText(KeyId);
            if (now != keyName) { keyName = now; keyHint = now + ": open and close"; }
            return keyHint;
        }

        // ------------------------------------------------------------------ taking down

        private void Unfocus()
        {
            EventSystem events = EventSystem.current;
            GameObject chosen = events ? events.currentSelectedGameObject : null;
            if (chosen && root && chosen.transform.IsChildOf(root) && !events.alreadySelecting) events.SetSelectedGameObject(null);
        }

        private void Hide()
        {
            Unfocus();
            hover = null; grabbed = null;
            notes.Clear();
            foreach (MenuTab t in Tabs) t.Query = "";       // it opens with everything the next time
            root.gameObject.SetActive(false);
            Block(false);
            ReleaseHud();
        }

        private void ReleaseHud()
        {
            if (!forcedHud) return;
            forcedHud = false;
            if (GameCanvas() && !Global.main.GetPausedMenu()) Global.main.CatalogToggleBehaviour.UpdateUiVisibility();
        }

        private void TearDown(bool rebuild = false)
        {
            Unfocus();
            if (!rebuild) ReleaseHud();
            MenuBlock.Set(ref block, false);
            views.Clear(); buttons.Clear(); notes.Clear();
            hover = null; grabbed = null;
            builtTab = builtTabs = builtRevision = -1;
            if (root) UnityEngine.Object.Destroy(root.gameObject);
            root = null;
            if (!open) shown = 0;
        }
    }
}
