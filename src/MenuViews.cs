using System;
using MoonSharp.Interpreter;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Luaground
{
    /// <summary>One element of a tab on the screen. Its pieces are made when it is scrolled into view for the first time.</summary>
    internal abstract class MenuView
    {
        public MenuItem Item;
        public RectTransform Root;
        public float Y, H, NextAsk;
        public bool Fits = true, OnScreen;

        protected MenuWindow Win;
        protected float W;
        protected Color Tint, Second;
        private Transform parent;
        private bool fresh = true;

        public static MenuView For(MenuItem i)
        {
            MenuView v;
            switch (i.Kind)
            {
                case MenuKind.Header: v = new HeaderView(); break;
                case MenuKind.Text: v = new TextView(); break;
                case MenuKind.Button: v = new ButtonView(); break;
                case MenuKind.Row: v = new RowView(); break;
                case MenuKind.Grid: v = new GridView(); break;
                case MenuKind.Cards: v = new CardsView(); break;
                case MenuKind.Toggle: v = new ToggleView(); break;
                case MenuKind.Slider: v = new SliderView(); break;
                case MenuKind.Choice: v = new ChoiceView(); break;
                default: v = new SearchView(); break;
            }
            v.Item = i;
            return v;
        }

        public void Prepare(MenuWindow window, Transform content, float width)
        {
            Win = window; parent = content; W = width;
            Tint = Item.Tint ?? window.A;
            Second = Item.Tint == null ? window.B : MenuLook.Mix(Tint, Color.white, 0.25f);
        }

        public void Create()
        {
            Root = MenuMake.Box(Item.Kind.ToString(), parent, MenuLook.Pad, Y, W, H);
            Make();
        }

        /// <summary>The first time everything stands where it belongs at once, later it moves there.</summary>
        public void Tick(float dt)
        {
            Move(fresh ? 1000 : dt);
            fresh = false;
        }

        public virtual bool NeedsAskAlways { get { return false; } }
        /// <summary>Asks the Lua functions of this element.</summary>
        public virtual void Ask() { }
        public abstract float Height();
        protected abstract void Make();
        protected virtual void Move(float dt) { }

        // ------------------------------------------------------------------ what several kinds have in common

        protected MenuShape Over;
        protected MenuHot Hot;
        private float glow;
        private int lines;

        private float Start { get { return Win.Pictures.Get(Item.Icon) ? 48 : 15; } }       // where the name starts
        /// <summary>How wide the name and the description may be.</summary>
        protected virtual float NameSpace(float x) { return W - x - 15; }

        protected float Plate(Action click)     // background, sign, name and description; answers where the name starts
        {
            MenuShape back = MenuMake.Shape("plate", Root, 0, 0, W, H, MenuLook.ItemCorner, MenuLook.Item);
            Hot = MenuMake.Hot(Win, back, click, Item.Text, Item.Description);
            Over = MenuMake.Shape("over", Root, 0, 0, W, H, MenuLook.ItemCorner, MenuLook.Over);
            Over.Visible = 0;
            if (Item.Tint != null) MenuMake.Shape("color", Root, 0, 9, 3, H - 18, 1.5f, Tint);
            Texture icon = Win.Pictures.Get(Item.Icon);
            if (icon) MenuMake.Shape("icon", Root, 13, (H - 24) / 2, 24, 24, 4, Color.white).Picture(icon);
            float x = Start, width = NameSpace(x);
            bool two = Item.Description.Length > 0;
            MenuMake.Text(Root, Item.Text, x, two ? 6 : 0, width, two ? 22 : H, MenuLook.LabelSize, MenuLook.White);
            if (two) MenuMake.Text(Root, Item.Description, x, 26, width, 4 + 15 * lines, MenuLook.SmallSize, MenuLook.Grey).enableWordWrapping = lines > 1;
            return x;
        }
        protected float NamedHeight      // a long description gets up to three lines
        {
            get
            {
                if (Item.Description.Length == 0) return MenuLook.RowHeight;
                if (lines == 0) lines = Mathf.Clamp((int)Mathf.Round(Win.Measure(Item.Description, NameSpace(Start), MenuLook.SmallSize) / (MenuLook.SmallSize * 1.15f)), 1, 3);
                return MenuLook.TallRow + 15 * (lines - 1);
            }
        }

        protected void Glow(float dt)
        {
            if (MenuLook.Glide(ref glow, Hot.Over || Win.Grabs(Hot) ? 1 : 0, dt, 18)) Over.Visible = glow;
        }
    }

    internal sealed class HeaderView : MenuView
    {
        public override float Height() { return 32; }
        protected override void Make()
        {
            TextMeshProUGUI t = MenuMake.Text(Root, Item.Text.ToUpperInvariant(), 2, 7, W - 4, 22, MenuLook.HeaderSize, MenuLook.Light(Win.B), true);
            t.characterSpacing = 5;
            float w = Mathf.Min(W, t.GetPreferredValues(t.text).x + 16);
            if (W - w > 20) MenuMake.Shape("line", Root, w, 18, W - w, 1, 0, MenuLook.Edge).Across(MenuLook.Fade(Win.B, 0.35f), MenuLook.Fade(Win.B, 0));
        }
    }

    internal sealed class TextView : MenuView
    {
        private TextMeshProUGUI label;
        private string measured;
        private float high;

        public override bool NeedsAskAlways { get { return true; } }       // its height is needed to place what is below
        public override void Ask()
        {
            if (Item.AskText == null) return;
            DynValue r = Item.AskText.Call();
            string s = r == null ? Item.Text : r.CastToString() ?? "";
            if (s.Length > 2000) s = s.Substring(0, 2000);
            if (s == Item.Text) return;
            Item.Text = s;
            if (label) label.text = s;
            if (Height() != H) Win.Relayout();
        }
        public override float Height()
        {
            if (measured != Item.Text)
            {
                measured = Item.Text;
                high = Mathf.Ceil(Win.Measure(measured, W - 4, MenuLook.TextSize)) + 6;
                if (label) label.rectTransform.sizeDelta = new Vector2(W - 4, high);
            }
            return high;
        }
        protected override void Make()
        {
            label = MenuMake.Text(Root, Item.Text, 2, 0, W - 4, high, MenuLook.TextSize, MenuLook.Grey);
            label.enableWordWrapping = true;
            label.overflowMode = TextOverflowModes.Overflow;
        }
    }

    internal sealed class ButtonView : MenuView
    {
        private MenuShape flash;
        private float flashed;

        protected override float NameSpace(float x) { return W - x - 40; }
        public override float Height() { return NamedHeight; }
        protected override void Make()
        {
            Plate(() => { MenuWindow.Sound(); flashed = 1; Win.Run(Item.Press); });
            flash = MenuMake.Shape("flash", Root, 0, 0, W, H, MenuLook.ItemCorner, Tint).Across(MenuLook.Fade(Tint, 0.5f), MenuLook.Fade(Second, 0.3f));
            flash.Visible = 0;
            MenuMake.Stroke(Root, W - 20, H / 2 - 3, 9, 2, -45, MenuLook.Dim);
            MenuMake.Stroke(Root, W - 20, H / 2 + 3, 9, 2, 45, MenuLook.Dim);
        }
        protected override void Move(float dt)
        {
            Glow(dt);
            if (MenuLook.Glide(ref flashed, 0, dt, 7) || flash.Visible != flashed) flash.Visible = flashed;
        }
    }

    internal sealed class ToggleView : MenuView
    {
        private MenuShape on;
        private RectTransform knob;
        private float at;

        protected override float NameSpace(float x) { return W - x - MenuLook.SwitchWidth - 26; }
        public override float Height() { return NamedHeight; }
        public override void Ask() { Item.On = Item.Get.Yes(Item.On); }
        protected override void Make()
        {
            float w = MenuLook.SwitchWidth, h = MenuLook.SwitchHeight, left = W - w - 14, top = (H - h) / 2;
            Plate(Flip);
            MenuMake.Shape("off", Root, left, top, w, h, h / 2, MenuLook.Off);
            on = MenuMake.Shape("on", Root, left, top, w, h, h / 2, Tint).Across(Tint, Second);
            knob = MenuMake.Shape("knob", Root, left, top + (h - MenuLook.Knob) / 2, MenuLook.Knob, MenuLook.Knob, MenuLook.Knob / 2, Color.white).rectTransform;
            at = -1;
        }
        private void Flip()
        {
            MenuWindow.Sound();
            Item.On = !Item.On;
            Win.Run(Item.Set, DynValue.NewBoolean(Item.On));
            Ask();                      // the truth: the mod may have refused
        }
        protected override void Move(float dt)
        {
            Glow(dt);
            if (!MenuLook.Glide(ref at, Item.On ? 1 : 0, dt, 20)) return;
            on.Visible = at;
            float room = (MenuLook.SwitchHeight - MenuLook.Knob) / 2;
            knob.anchoredPosition = new Vector2(W - MenuLook.SwitchWidth - 14 + room + (MenuLook.SwitchWidth - MenuLook.Knob - 2 * room) * at, knob.anchoredPosition.y);
        }
    }

    internal sealed class SliderView : MenuView
    {
        private RectTransform fill, knob;
        private MenuShape ring;
        private TextMeshProUGUI value;
        private float left, wide, at, ringed;
        private double drawn = double.NaN;
        private static float nextSound;

        protected override float NameSpace(float x) { return Mathf.Round((W - x) * MenuLook.SliderLabel) - 2; }
        public override float Height() { return NamedHeight; }
        public override void Ask()
        {
            if (Hot && Win.Grabs(Hot)) return;
            DynValue r = Item.Get.Call();
            if (r != null && r.Type == DataType.Number && !double.IsNaN(r.Number)) Item.Number = r.Number;
        }
        protected override void Make()
        {
            float x = Plate(null);
            Hot.Drag = Drag;
            left = x + NameSpace(x) + 16;
            wide = W - left - MenuLook.SliderValue - 14;
            MenuMake.Shape("track", Root, left, (H - MenuLook.Track) / 2, wide, MenuLook.Track, MenuLook.Track / 2, MenuLook.Off);
            fill = MenuMake.Shape("fill", Root, left, (H - MenuLook.Track) / 2, MenuLook.Track, MenuLook.Track, MenuLook.Track / 2, Tint).Across(Tint, Second).rectTransform;
            float k = MenuLook.SliderKnob;
            ring = MenuMake.Shape("ring", Root, left, (H - k) / 2 - 5, k + 10, k + 10, k / 2 + 5, MenuLook.Fade(Second, 0.3f));
            ring.Visible = 0;
            knob = MenuMake.Shape("knob", Root, left, (H - k) / 2, k, k, k / 2, Color.white).rectTransform;
            value = MenuMake.Text(Root, "", W - MenuLook.SliderValue - 4, 0, MenuLook.SliderValue - 8, H, MenuLook.LabelSize, MenuLook.Light(Second), true, TextAlignmentOptions.MidlineRight);
            at = -1;
        }
        private void Drag(Vector2 mouse)
        {
            Vector2 p;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(Root, mouse, null, out p)) return;
            double v = Item.Min + Mathf.Clamp01((p.x - left) / wide) * (Item.Max - Item.Min);
            if (Item.Step > 0) v = Item.Min + Math.Round((v - Item.Min) / Item.Step) * Item.Step;
            v = Math.Round(Math.Max(Item.Min, Math.Min(Item.Max, v)), 6);
            if (v == Item.Number) return;
            Item.Number = v;
            if (Item.Step > 0 && UISoundBehaviour.Main && Time.unscaledTime >= nextSound) { nextSound = Time.unscaledTime + 0.06f; UISoundBehaviour.Main.Scroll(); }
            Win.Run(Item.Set, DynValue.NewNumber(v));
        }
        protected override void Move(float dt)
        {
            Glow(dt);
            bool held = Win.Grabs(Hot);
            if (MenuLook.Glide(ref ringed, held ? 1 : 0, dt, 18)) ring.Visible = ringed;
            if (MenuLook.Glide(ref at, Mathf.Clamp01((float)((Item.Number - Item.Min) / (Item.Max - Item.Min))), dt, held ? 45 : 20))
            {
                float x = left + at * (wide - MenuLook.SliderKnob);
                knob.anchoredPosition = new Vector2(x, knob.anchoredPosition.y);
                ring.rectTransform.anchoredPosition = new Vector2(x - 5, ring.rectTransform.anchoredPosition.y);
                fill.sizeDelta = new Vector2(x - left + MenuLook.SliderKnob / 2, MenuLook.Track);
            }
            if (drawn == Item.Number) return;
            drawn = Item.Number;
            value.text = Item.Format.Show(drawn);
        }
    }

    internal sealed class ChoiceView : MenuView
    {
        private TextMeshProUGUI value;
        private readonly MenuHot[] arrows = new MenuHot[2];
        private readonly MenuShape[] lights = new MenuShape[2];
        private readonly float[] lit = new float[2];
        private int drawn = -1;

        protected override float NameSpace(float x) { return W - x - MenuLook.ChoiceWidth - 20; }
        public override float Height() { return NamedHeight; }
        public override void Ask()
        {
            if (Item.Get == null) return;
            DynValue r = Item.Get.Call();
            if (r != null && r.Type == DataType.Number && !double.IsNaN(r.Number)) Item.Index = (int)Math.Max(0, Math.Min(Item.Options.Length - 1, Math.Round(r.Number) - 1));
        }
        protected override void Make()
        {
            float w = MenuLook.ChoiceWidth, h = 30, left = W - w - 8, top = (H - h) / 2;
            Plate(null);
            MenuMake.Shape("well", Root, left, top, w, h, 8, MenuLook.Well);
            value = MenuMake.Text(Root, "", left + 34, top, w - 68, h, MenuLook.CardSize, MenuLook.White, true, TextAlignmentOptions.Center);
            for (int i = 0; i < 2; i++)
            {
                int step = i == 0 ? -1 : 1;
                float ax = i == 0 ? left : left + w - 32;
                MenuShape b = MenuMake.Shape("arrow", Root, ax, top, 32, h, 8, new Color(1, 1, 1, 0.03f));
                arrows[i] = MenuMake.Hot(Win, b, () => Step(step));
                lights[i] = MenuMake.Shape("light", b.transform, 0, 0, 32, h, 8, MenuLook.Fade(Tint, 0.55f));
                lights[i].Visible = 0;
                MenuMake.Stroke(b.transform, 16, h / 2 - 3, 9, 2.2f, i == 0 ? 45 : -45, MenuLook.White);
                MenuMake.Stroke(b.transform, 16, h / 2 + 3, 9, 2.2f, i == 0 ? -45 : 45, MenuLook.White);
            }
        }
        private void Step(int by)
        {
            MenuWindow.Sound();
            int n = Item.Options.Length;
            Item.Index = ((Item.Index + by) % n + n) % n;
            Win.Run(Item.Set, DynValue.NewNumber(Item.Index + 1));
            Ask();
        }
        protected override void Move(float dt)
        {
            Glow(dt);
            for (int i = 0; i < 2; i++) if (MenuLook.Glide(ref lit[i], arrows[i].Over ? 1 : 0, dt, 18)) lights[i].Visible = lit[i];
            if (drawn == Item.Index) return;
            drawn = Item.Index;
            value.text = Item.Options[drawn];
        }
    }

    internal sealed class RowView : MenuView
    {
        private sealed class Piece { public MenuPart Part; public MenuHot Hot; public MenuShape Over, Lit, Ring; public float Glow, At, Flash; }
        private Piece[] pieces = new Piece[0];

        public override float Height() { return MenuLook.ButtonHeight; }
        public override void Ask()
        {
            foreach (MenuPart p in Item.Parts) if (p.Active != null) p.On = p.Active.Yes(p.On);
        }
        protected override void Make()
        {
            int n = Item.Parts.Count;
            float gap = MenuLook.ButtonGap, w = (W - (n - 1) * gap) / n, r = MenuLook.ItemCorner;
            pieces = new Piece[n];
            for (int i = 0; i < n; i++)
            {
                MenuPart part = Item.Parts[i];
                if (part.Text.Length == 0) continue;        // an empty place
                var p = pieces[i] = new Piece { Part = part };
                float x = i * (w + gap);
                Color c = part.Tint ?? MenuLook.Mix(Color.white, Win.A, 0.25f);
                MenuShape back = MenuMake.Shape("button", Root, x, 0, w, H, r, MenuLook.Fade(c, part.Tint == null ? 0.1f : 0.24f));
                p.Hot = MenuMake.Hot(Win, back, () => { MenuWindow.Sound(); p.Flash = 1; Win.Run(part.Press); });
                p.Over = MenuMake.Shape("over", back.transform, 0, 0, w, H, r, MenuLook.Fade(c, 0.2f));
                p.Lit = MenuMake.Shape("lit", back.transform, 0, 0, w, H, r, MenuLook.Fade(part.Tint ?? Win.A, 0.5f));
                MenuMake.Shape("edge", back.transform, 0, 0, w, H, r, MenuLook.Fade(c, part.Tint == null ? 0.16f : 0.42f)).Outline(1);
                p.Ring = MenuMake.Shape("ring", back.transform, 0, 0, w, H, r, MenuLook.Light(part.Tint ?? Win.A)).Outline(2);
                p.Over.Visible = p.Lit.Visible = p.Ring.Visible = 0;
                Shrink(MenuMake.Text(back.transform, part.Text, 8, 0, w - 16, H, MenuLook.TextSize, MenuLook.White, false, TextAlignmentOptions.Center));
            }
        }
        internal static void Shrink(TextMeshProUGUI t)
        {
            t.fontSizeMax = t.fontSize;
            t.fontSizeMin = 11;
            t.enableAutoSizing = true;
        }
        protected override void Move(float dt)
        {
            foreach (Piece p in pieces)
            {
                if (p == null) continue;
                if (MenuLook.Glide(ref p.Glow, p.Hot.Over ? 1 : 0, dt, 18)) p.Over.Visible = p.Glow;
                bool flashing = MenuLook.Glide(ref p.Flash, 0, dt, 7);
                if (!MenuLook.Glide(ref p.At, p.Part.On ? 1 : 0, dt, 16) && !flashing) continue;
                p.Lit.Visible = Mathf.Max(p.At, p.Flash);
                p.Ring.Visible = p.At;
            }
        }
    }

    /// <summary>Small buttons in columns. Those that are not shown leave no gap.</summary>
    internal sealed class GridView : MenuView
    {
        private sealed class Piece
        {
            public MenuPart Part;
            public RectTransform Root;
            public MenuHot Hot;
            public MenuShape Over, Lit, Ring;
            public Vector2 Place, Drawn;
            public float Glow, At, Flash;
        }
        private Piece[] pieces;
        private float w;

        public override bool NeedsAskAlways { get { return true; } }       // which ones are shown decides about the height

        public override float Height()
        {
            if (pieces == null)
            {
                pieces = new Piece[Item.Parts.Count];
                for (int i = 0; i < pieces.Length; i++) pieces[i] = new Piece { Part = Item.Parts[i] };
            }
            float gap = MenuLook.ButtonGap;
            w = (W - (Item.Columns - 1) * gap) / Item.Columns;
            int n = 0;
            foreach (Piece p in pieces)
            {
                if (!p.Part.Shown || !p.Part.Fits) continue;
                p.Place = new Vector2(n % Item.Columns * (w + gap), n / Item.Columns * (MenuLook.ButtonHeight + gap));
                n++;
            }
            int rows = (n + Item.Columns - 1) / Item.Columns;
            return rows == 0 ? 0 : rows * (MenuLook.ButtonHeight + gap) - gap;
        }

        protected override void Make() { }          // button by button, when they come into view

        public override void Ask()
        {
            bool moved = false;
            foreach (MenuPart p in Item.Parts)
            {
                if (p.Show != null)
                {
                    bool now = p.Show.Yes(false);
                    if (now != p.Shown) { p.Shown = now; moved = true; }
                }
                if (p.Shown && p.Active != null) p.On = p.Active.Yes(p.On);
            }
            if (moved) Win.Relayout();
        }

        private void Build(Piece p)
        {
            MenuPart part = p.Part;
            float h = MenuLook.ButtonHeight, r = MenuLook.ItemCorner;
            Color c = part.Tint ?? MenuLook.Mix(Color.white, Win.A, 0.25f);
            MenuShape back = MenuMake.Shape("button", Root, p.Place.x, p.Place.y, w, h, r, MenuLook.Fade(c, part.Tint == null ? 0.1f : 0.16f));
            p.Root = back.rectTransform;
            p.Drawn = p.Place;
            p.Hot = MenuMake.Hot(Win, back, () => { MenuWindow.Sound(); p.Flash = 1; Win.Run(part.Press); }, part.Text, part.Description);
            p.Over = MenuMake.Shape("over", back.transform, 0, 0, w, h, r, MenuLook.Fade(c, 0.2f));
            p.Lit = MenuMake.Shape("lit", back.transform, 0, 0, w, h, r, MenuLook.Fade(part.Tint ?? Win.A, 0.5f));
            MenuMake.Shape("edge", back.transform, 0, 0, w, h, r, MenuLook.Fade(c, part.Tint == null ? 0.16f : 0.3f)).Outline(1);
            p.Ring = MenuMake.Shape("ring", back.transform, 0, 0, w, h, r, MenuLook.Light(part.Tint ?? Win.A)).Outline(2);
            p.Over.Visible = p.Lit.Visible = p.Ring.Visible = 0;
            Texture t = Win.Pictures.Get(part.Image);
            float x = 8;
            if (t) { MenuMake.Shape("picture", back.transform, 4, 3, h - 6, h - 6, 5, Color.white).Picture(t); x = h + 3; }
            RowView.Shrink(MenuMake.Text(back.transform, part.Text, x, 0, w - x - 8, h, MenuLook.TextSize, MenuLook.White, false, t ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.Center));
        }

        protected override void Move(float dt)
        {
            bool made = false;
            foreach (Piece p in pieces)
            {
                bool near = p.Part.Shown && p.Part.Fits && Win.Near(this, p.Place.y, p.Place.y + MenuLook.ButtonHeight);
                if (!p.Root)
                {
                    if (!near) continue;
                    Build(p);
                    made = true;
                }
                if (p.Root.gameObject.activeSelf != near) p.Root.gameObject.SetActive(near);
                if (!near) continue;
                if (p.Drawn != p.Place) { p.Drawn = p.Place; p.Root.anchoredPosition = new Vector2(p.Place.x, -p.Place.y); }
                if (MenuLook.Glide(ref p.Glow, p.Hot.Over ? 1 : 0, dt, 18)) p.Over.Visible = p.Glow;
                bool flashing = MenuLook.Glide(ref p.Flash, 0, dt, 7);
                if (!MenuLook.Glide(ref p.At, p.Part.On ? 1 : 0, dt, 16) && !flashing) continue;
                p.Lit.Visible = Mathf.Max(p.At, p.Flash);
                p.Ring.Visible = p.At;
            }
            if (made) NextAsk = 0;
        }
    }

    internal sealed class CardsView : MenuView
    {
        private sealed class Card
        {
            public MenuPart Part;
            public RectTransform Root;
            public MenuHot Hot;
            public MenuShape Over, Ring, Halo, Mark, Pill;
            public TextMeshProUGUI Said;
            public Vector2 Place;
            public float Glow, At, Flash;
            public string Badge = "";
        }
        private Card[] cards;
        private int columns;
        private float w, h;

        public override float Height()
        {
            float gap = MenuLook.CardGap;
            columns = Mathf.Max(1, Mathf.FloorToInt((W + gap) / (MenuLook.CardWidth + gap)));
            w = (W - (columns - 1) * gap) / columns;
            h = Mathf.Round(w * MenuLook.CardPicture) + MenuLook.CardName;
            if (cards == null)
            {
                cards = new Card[Item.Parts.Count];
                for (int i = 0; i < cards.Length; i++) cards[i] = new Card { Part = Item.Parts[i] };
            }
            int n = 0;
            foreach (Card c in cards)
            {
                if (!c.Part.Fits) continue;
                c.Place = new Vector2(n % columns * (w + gap), n / columns * (h + gap));
                n++;
            }
            int rows = (n + columns - 1) / columns;
            return rows == 0 ? 0 : rows * (h + gap) - gap + 4;
        }

        protected override void Make() { }          // card by card, when they come into view

        public override void Ask()
        {
            foreach (Card c in cards)
            {
                if (!c.Root || !c.Part.Fits || !Win.Near(this, c.Place.y, c.Place.y + h)) continue;
                if (c.Part.Active != null) c.Part.On = c.Part.Active.Yes(c.Part.On);
                if (c.Part.AskBadge == null) continue;
                DynValue r = c.Part.AskBadge.Call();
                if (r != null) c.Part.Badge = r.Type == DataType.Boolean ? "" : r.CastToString() ?? "";
            }
        }

        private void Build(Card c)
        {
            float r = MenuLook.CardCorner, ph = h - MenuLook.CardName;
            MenuPart part = c.Part;
            c.Root = MenuMake.Centred(MenuMake.Box("card", Root, c.Place.x, c.Place.y, w, h));
            c.Halo = MenuMake.Shape("halo", c.Root, -12, -12, w + 24, h + 24, r + 10, MenuLook.Fade(Win.A, 0.75f)).Shadow(18);
            MenuShape back = MenuMake.Shape("back", c.Root, 0, 0, w, h, r, Color.white).Down(MenuLook.Mix(MenuLook.Top, Color.white, 0.09f), MenuLook.Mix(MenuLook.Top, Color.white, 0.03f));
            c.Hot = MenuMake.Hot(Win, back, () => { MenuWindow.Sound(); c.Flash = 1; Win.Run(part.Press); }, part.Text, part.Description);
            Texture t = Win.Pictures.Get(part.Image);
            MenuShape picture = MenuMake.Shape("picture", c.Root, 0, 0, w, ph, r, Color.white).Square(false, false, true, true);
            if (t) picture.Picture(t);
            else
            {
                picture.Across(MenuLook.Mix(MenuLook.Bottom, Win.A, 0.5f), MenuLook.Mix(MenuLook.Bottom, Win.B, 0.5f));
                MenuMake.Text(c.Root, part.Text.Substring(0, 1).ToUpperInvariant(), 0, 0, w, ph, 44, MenuLook.Fade(Color.white, 0.8f), true, TextAlignmentOptions.Center);
            }
            c.Over = MenuMake.Shape("over", c.Root, 0, 0, w, h, r, MenuLook.Fade(Color.white, 0.1f));
            RowView.Shrink(MenuMake.Text(c.Root, part.Text, 7, ph, w - 14, MenuLook.CardName, MenuLook.CardSize, MenuLook.White, true, TextAlignmentOptions.Center));
            MenuMake.Shape("edge", c.Root, 0, 0, w, h, r, MenuLook.Edge).Outline(1);
            c.Ring = MenuMake.Shape("ring", c.Root, 0, 0, w, h, r, Win.A).Across(MenuLook.Light(Win.A), MenuLook.Light(Win.B)).Outline(2.5f);

            c.Mark = MenuMake.Shape("mark", c.Root, 7, 7, 20, 20, 10, Win.A).Across(Win.A, Win.B);      // a tick
            MenuMake.Stroke(c.Mark.transform, 7.2f, 11.4f, 6.5f, 2, -45, Color.white);
            MenuMake.Stroke(c.Mark.transform, 11.8f, 9.6f, 10.5f, 2, 52, Color.white);
            c.Mark.gameObject.SetActive(false);

            c.Pill = MenuMake.Shape("badge", c.Root, 0, 7, 20, 20, 10, MenuLook.Fade(MenuLook.Bottom, 0.85f));
            c.Said = MenuMake.Text(c.Pill.transform, "", 0, 0, 20, 20, 12, MenuLook.Light(Win.B), true, TextAlignmentOptions.Center);
            c.Pill.gameObject.SetActive(false);
            c.Over.Visible = c.Ring.Visible = c.Halo.Visible = 0;
        }

        protected override void Move(float dt)
        {
            bool made = false;
            foreach (Card c in cards)
            {
                bool near = c.Part.Fits && Win.Near(this, c.Place.y, c.Place.y + h);
                if (!c.Root)
                {
                    if (!near) continue;
                    Build(c);
                    made = true;
                }
                if (c.Root.gameObject.activeSelf != near) c.Root.gameObject.SetActive(near);
                if (!near) continue;

                MenuLook.Glide(ref c.Glow, c.Hot.Over ? 1 : 0, dt, 16);
                MenuLook.Glide(ref c.At, c.Part.On ? 1 : 0, dt, 16);
                MenuLook.Glide(ref c.Flash, 0, dt, 7);
                c.Root.anchoredPosition = new Vector2(c.Place.x + w / 2, -c.Place.y - h / 2 + 4 * c.Glow);
                c.Root.localScale = Vector3.one * (1 + 0.025f * c.Glow);
                c.Over.Visible = Mathf.Max(0.6f * c.Glow, c.Flash);
                c.Ring.Visible = Mathf.Max(c.At, 0.5f * c.Glow);
                c.Halo.Visible = Mathf.Max(c.At, 0.6f * c.Glow);
                if (c.Mark.gameObject.activeSelf != c.Part.On) c.Mark.gameObject.SetActive(c.Part.On);
                if (c.Badge == c.Part.Badge) continue;
                c.Badge = c.Part.Badge;
                c.Said.text = c.Badge;
                float wide = Mathf.Clamp(c.Said.GetPreferredValues(c.Badge).x + 16, 24, w - 36);
                MenuMake.Place(c.Pill.rectTransform, w - wide - 7, 7, wide, 20);
                MenuMake.Place(c.Said.rectTransform, 0, 0, wide, 20);
                c.Pill.gameObject.SetActive(c.Badge.Length > 0);
            }
            if (made) NextAsk = 0;
        }
    }

    internal sealed class SearchView : MenuView
    {
        private TMP_InputField field;
        private MenuShape ring, clear;
        private float ringed;

        public override float Height() { return 38; }
        protected override void Make()
        {
            MenuTab tab = Win.Tab;
            MenuShape back = MenuMake.Shape("field", Root, 0, 0, W, H, MenuLook.ItemCorner, MenuLook.Well);
            GameObject g = back.gameObject;
            g.SetActive(false);                     // the field looks at its parts as soon as it is switched on
            back.raycastTarget = true;
            MenuMake.Shape("edge", g.transform, 0, 0, W, H, MenuLook.ItemCorner, MenuLook.Edge).Outline(1);
            ring = MenuMake.Shape("ring", g.transform, 0, 0, W, H, MenuLook.ItemCorner, Win.A).Across(Win.A, Win.B).Outline(1.5f);
            ring.Visible = 0;
            MenuMake.Shape("glass", g.transform, 13, H / 2 - 8, 12, 12, 6, MenuLook.Grey).Outline(2);
            MenuMake.Stroke(g.transform, 26, H / 2 + 5.5f, 7, 2, -45, MenuLook.Grey);

            RectTransform port = MenuMake.Box("port", g.transform, 38, 4, W - 76, H - 8);
            port.gameObject.AddComponent<RectMask2D>();
            TextMeshProUGUI hint = Line(port, Item.Text, MenuLook.Dim), text = Line(port, "", MenuLook.White);

            field = g.AddComponent<TMP_InputField>();
            field.transition = Selectable.Transition.None;
            field.navigation = new Navigation { mode = Navigation.Mode.None };
            field.targetGraphic = back;
            field.textViewport = port;
            field.textComponent = text;
            field.placeholder = hint;
            field.fontAsset = text.font;
            field.pointSize = MenuLook.LabelSize;
            field.lineType = TMP_InputField.LineType.SingleLine;
            field.richText = false;
            field.characterLimit = 40;
            field.restoreOriginalTextOnEscape = false;
            field.customCaretColor = true;
            field.caretColor = MenuLook.White;
            field.caretWidth = 2;
            field.selectionColor = MenuLook.Fade(Win.A, 0.5f);
            field.text = tab.Query;
            UnityAction<string> typed = s => tab.Query = s ?? "";       // the window filters in its own frame
            field.onValueChanged.AddListener(typed);

            clear = MenuMake.Shape("clear", g.transform, W - 32, H / 2 - 11, 22, 22, 11, new Color(1, 1, 1, 0.08f));
            MenuMake.Hot(Win, clear, () => { MenuWindow.Sound(); tab.Query = ""; field.text = ""; });
            MenuMake.Stroke(clear.transform, 11, 11, 10, 1.8f, 45, MenuLook.Grey);
            MenuMake.Stroke(clear.transform, 11, 11, 10, 1.8f, -45, MenuLook.Grey);
            clear.gameObject.SetActive(tab.Query.Length > 0);
            g.SetActive(true);
        }
        private static TextMeshProUGUI Line(RectTransform port, string s, Color c)
        {
            TextMeshProUGUI t = MenuMake.Text(port, s, 0, 0, 10, 10, MenuLook.LabelSize, c);
            t.overflowMode = TextOverflowModes.Overflow;
            RectTransform r = t.rectTransform;
            r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one;
            r.pivot = new Vector2(0.5f, 0.5f);
            r.offsetMin = r.offsetMax = Vector2.zero;
            return t;
        }
        protected override void Move(float dt)
        {
            if (MenuLook.Glide(ref ringed, field.isFocused ? 1 : 0, dt, 18)) ring.Visible = ringed;
            if (Win.Tab != null && !field.isFocused && field.text != Win.Tab.Query) field.text = Win.Tab.Query;
            bool some = Win.Tab != null && Win.Tab.Query.Length > 0;
            if (clear.gameObject.activeSelf != some) clear.gameObject.SetActive(some);
        }
    }
}
