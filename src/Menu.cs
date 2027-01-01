using System;
using System.Collections.Generic;
using System.Globalization;
using MoonSharp.Interpreter;
using UnityEngine;

namespace Luaground
{
    /// <summary>mod.menu: a mod's own window. This file holds what Lua says about it; MenuWindow.cs draws it.</summary>
    public static class Menus
    {
        private const int MaxTabs = 12, MaxElements = 400;
        private const string KeyName = "menu_window";

        public static void Install(ModHost host)
        {
            MenuWindow window = null;
            Table mod = Storage.ModTable(host);
            host.Box.Add(mod, "menu", a =>
            {
                if (window != null) throw new ScriptRuntimeException("mod.menu: a mod can have one window only");
                Table t = Args.Options(a, 0, "mod.menu", "id", "title", "subtitle", "key", "color", "color2", "image", "width", "height", "open", "close", "start");
                if (t == null) throw new ScriptRuntimeException("mod.menu needs a { name = value } table");
                string key = Args.Text(t, "key", null, 40);
                KeyCode code;
                if (key != null && (!Enum.TryParse(key, true, out code) || !Enum.IsDefined(typeof(KeyCode), code) || code == KeyCode.None))
                    throw new ScriptRuntimeException("mod.menu: unknown key \"" + key + "\" (Unity KeyCode names, for example P, F5, Insert)");
                Args.Text(t, "id", "main", 40);
                Color first = MenuLook.Fade(Args.Color(t, "color", "#8a4dff"), 1);
                var w = new MenuWindow(host)
                {
                    Title = Args.Text(t, "title", host.Name, 60),
                    Subtitle = Args.Text(t, "subtitle", "", 80),
                    Image = Args.Text(t, "image", null, 200),
                    A = first,
                    B = t.Get("color2").IsNil() ? MenuLook.Mix(first, Color.white, 0.3f) : MenuLook.Fade(Args.Color(t, "color2", null), 1),
                    W = Mathf.Round(Args.Num(t, "width", 820, 560, 1500)),
                    H = Mathf.Round(Args.Num(t, "height", 560, 360, 960)),
                    OnOpen = MenuAsk.From(host, t, "open", "mod.menu"),
                    OnClose = MenuAsk.From(host, t, "close", "mod.menu"),
                    OnKey = MenuAsk.From(host, t, "start", "mod.menu")
                };
                if (key != null) Register(host, mod, w, key);
                w.Start();
                window = w;
                return DynValue.NewTable(MenuTable(host, w));
            });
        }

        /// <summary>The key is an ordinary mod.key, so that the player finds it in the Controls menu.</summary>
        private static void Register(ModHost host, Table mod, MenuWindow w, string key)
        {
            DynValue define = mod.Get("key");
            if (define.Type != DataType.ClrFunction) throw new ScriptRuntimeException("mod.menu: mod.key is missing");
            var t = new Table(host.Box.Script);
            t["id"] = KeyName; t["name"] = "Menu"; t["default"] = key;
            t["press"] = host.Box.Function("menu key", a => { w.KeyPressed = true; return null; });
            if (host.Call(define, DynValue.NewTable(t)) == null) throw new ScriptRuntimeException("mod.menu: the key could not be set up");
            w.KeyId = "lua." + host.Id + "." + KeyName;
        }

        private static void Colon(CallbackArguments a, Table self, string what)
        {
            if (a.Count == 0 || a[0].Type != DataType.Table || !ReferenceEquals(a[0].Table, self)) throw new ScriptRuntimeException("call it with a colon: " + what + "(...)");
        }

        private static Table MenuTable(ModHost host, MenuWindow w)
        {
            var m = new Table(host.Box.Script);
            Action<string, Func<CallbackArguments, DynValue>> add = (name, f) => host.Box.Add(m, name, a => { Colon(a, m, "menu:" + name); return f(a); });
            add("open", a => { w.Open(a.Count > 1 && !a[1].IsNil() ? Args.Text(a, 1, "menu:open: the tab", 60) : null); return null; });
            add("close", a => { w.Close(); return null; });
            add("toggle", a => { w.Toggle(); return null; });
            add("isOpen", a => DynValue.NewBoolean(w.IsOpen));
            add("toast", a =>
            {
                string text = a.Count > 1 ? a[1].CastToString() : null;
                if (text == null) throw new ScriptRuntimeException("menu:toast: the text is missing");
                w.Toasts.Add(text.Length > 200 ? text.Substring(0, 200) : text, a.Count > 2 && !a[2].IsNil() ? MenuLook.Fade(Args.ParseColor(Args.Text(a, 2, "menu:toast: the color"), "menu:toast: the color"), 1) : w.A);
                return null;
            });
            add("tab", a =>
            {
                Table t = Args.Options(a, 1, "menu:tab", "name", "icon");
                string name = Args.Text(t, "name", "", 30).Trim();
                if (name.Length == 0) throw new ScriptRuntimeException("menu:tab: name is needed");
                if (w.Tabs.Count >= MaxTabs) throw new ScriptRuntimeException("menu:tab: at most " + MaxTabs + " tabs");
                var tab = new MenuTab { Name = name, Icon = Args.Text(t, "icon", null, 200) };
                w.Tabs.Add(tab);
                return DynValue.NewTable(TabTable(host, tab));
            });
            return m;
        }

        // ------------------------------------------------------------------ the elements of a tab

        private static Table TabTable(ModHost host, MenuTab tab)
        {
            var m = new Table(host.Box.Script);
            Action<string, Func<CallbackArguments, string, MenuItem>> add = (name, f) => host.Box.Add(m, name, a =>
            {
                string what = "tab:" + name;
                Colon(a, m, what);
                MenuItem i = f(a, what);
                int more = i.Kind == MenuKind.Cards || i.Kind == MenuKind.Grid ? Math.Max(1, i.Parts.Count) : 1;
                if (tab.Count + more > MaxElements) throw new ScriptRuntimeException(what + ": at most " + MaxElements + " elements in a tab (every card and every button of a grid counts)");
                tab.Count += more;
                tab.Items.Add(i);
                tab.Revision++;
                return null;
            });

            add("header", (a, what) => Plain(host, a, what, MenuKind.Header));
            add("text", (a, what) => Plain(host, a, what, MenuKind.Text));
            add("search", (a, what) =>
            {
                if (tab.Items.Exists(x => x.Kind == MenuKind.Search)) throw new ScriptRuntimeException(what + ": a tab can have one search field only");
                return Plain(host, a, what, MenuKind.Search);
            });
            add("button", (a, what) =>
            {
                Table t = Given(a, what, "text", "description", "icon", "color", "press", "show");
                MenuItem i = Named(host, t, what, MenuKind.Button);
                i.Press = Needed(t, "press", what);
                return i;
            });
            add("toggle", (a, what) =>
            {
                Table t = Given(a, what, "text", "description", "icon", "color", "get", "set", "show");
                MenuItem i = Named(host, t, what, MenuKind.Toggle);
                Needed(t, "get", what);
                i.Get = MenuAsk.From(host, t, "get", what + " \"" + i.Text + "\"");
                i.Set = Needed(t, "set", what);
                return i;
            });
            add("slider", (a, what) =>
            {
                Table t = Given(a, what, "text", "description", "icon", "color", "min", "max", "step", "get", "set", "format", "show");
                MenuItem i = Named(host, t, what, MenuKind.Slider);
                i.Min = Exact(t, "min"); i.Max = Exact(t, "max");
                if (i.Max <= i.Min) throw new ScriptRuntimeException(what + ": max must be larger than min");
                i.Step = t.Get("step").IsNil() ? 0 : Math.Max(0, Exact(t, "step"));
                i.Number = i.Min;
                Needed(t, "get", what);
                i.Get = MenuAsk.From(host, t, "get", what + " \"" + i.Text + "\"");
                i.Set = Needed(t, "set", what);
                i.Format = MenuFormat.Read(Args.Text(t, "format", "%.0f", 40), what);
                return i;
            });
            add("choice", (a, what) =>
            {
                Table t = Given(a, what, "text", "description", "icon", "color", "options", "get", "set", "show");
                MenuItem i = Named(host, t, what, MenuKind.Choice);
                DynValue o = t.Get("options");
                if (o.Type != DataType.Table || o.Table.Length == 0) throw new ScriptRuntimeException(what + ": options must be a list of texts");
                i.Options = new string[Math.Min(200, o.Table.Length)];
                for (int k = 0; k < i.Options.Length; k++)
                {
                    i.Options[k] = o.Table.Get(k + 1).CastToString();
                    if (i.Options[k] == null) throw new ScriptRuntimeException(what + ": options must be a list of texts");
                }
                i.Get = MenuAsk.From(host, t, "get", what + " \"" + i.Text + "\"");
                i.Set = Args.Func(t, "set");
                return i;
            });
            add("row", (a, what) =>
            {
                var i = new MenuItem { Kind = MenuKind.Row };
                Table t = Listed(host, a, what, i, 5);
                foreach (Table p in Entries(t))
                {
                    Args.Only(p, what, "text", "press", "color", "active");
                    string text = Args.Text(p, "text", null, 60);
                    if (text == null) throw new ScriptRuntimeException(what + ": every button needs a text (\"\" for an empty place)");
                    i.Parts.Add(new MenuPart
                    {
                        Text = text,
                        Press = text.Length == 0 ? null : Needed(p, "press", what),
                        Tint = Tint(p),
                        Active = MenuAsk.From(host, p, "active", what + " \"" + text + "\"")
                    });
                }
                if (i.Parts.Count == 0) throw new ScriptRuntimeException(what + ": 1 to 5 buttons are needed");
                return i;
            });
            add("grid", (a, what) =>
            {
                var i = new MenuItem { Kind = MenuKind.Grid };
                Table t = Listed(host, a, what, i, MaxElements);
                i.Columns = (int)Args.Num(t, "columns", 4, 1, 8);
                foreach (Table p in Entries(t))
                {
                    Args.Only(p, what, "text", "description", "image", "press", "color", "active", "show");
                    string text = Args.Text(p, "text", "", 60);
                    if (text.Length == 0) throw new ScriptRuntimeException(what + ": every button needs a text");
                    i.Parts.Add(new MenuPart
                    {
                        Text = text,
                        Image = Args.Text(p, "image", null, 200),
                        Description = Args.Text(p, "description", ""),
                        Press = Needed(p, "press", what),
                        Tint = Tint(p),
                        Active = MenuAsk.From(host, p, "active", what + " \"" + text + "\""),
                        Show = MenuAsk.From(host, p, "show", what + " \"" + text + "\"")
                    });
                }
                return i;
            });
            add("cards", (a, what) =>
            {
                var i = new MenuItem { Kind = MenuKind.Cards };
                Table t = Listed(host, a, what, i, MaxElements);
                foreach (Table p in Entries(t))
                {
                    Args.Only(p, what, "name", "image", "description", "press", "badge", "active");
                    string text = Args.Text(p, "name", "", 60);
                    if (text.Length == 0) throw new ScriptRuntimeException(what + ": every card needs a name");
                    DynValue badge = p.Get("badge");
                    i.Parts.Add(new MenuPart
                    {
                        Text = text,
                        Image = Args.Text(p, "image", null, 200),
                        Description = Args.Text(p, "description", ""),
                        Press = Needed(p, "press", what),
                        Badge = badge.Type == DataType.String || badge.Type == DataType.Number ? badge.CastToString() : "",
                        AskBadge = badge.IsNil() || badge.Type == DataType.String || badge.Type == DataType.Number ? null : MenuAsk.From(host, p, "badge", what + " \"" + text + "\""),
                        Active = MenuAsk.From(host, p, "active", what + " \"" + text + "\"")
                    });
                }
                return i;
            });
            host.Box.Add(m, "clear", a =>
            {
                Colon(a, m, "tab:clear");
                tab.Items.Clear();
                tab.Count = 0; tab.Query = ""; tab.Scroll = 0;
                tab.Revision++;
                return null;
            });
            return m;
        }

        /// <summary>A text, or { text =, show = }. Only tab:text takes a function for the text.</summary>
        private static MenuItem Plain(ModHost host, CallbackArguments a, string what, MenuKind kind)
        {
            var i = new MenuItem { Kind = kind };
            DynValue v = a.Count > 1 ? a[1] : DynValue.Nil;
            if (v.Type == DataType.Table)
            {
                Args.Only(v.Table, what, "text", "show");
                i.Show = MenuAsk.From(host, v.Table, "show", what);
                v = v.Table.Get("text");
            }
            if (kind == MenuKind.Text && (v.Type == DataType.Function || v.Type == DataType.ClrFunction)) { i.AskText = new MenuAsk(host, v, what); i.Text = ""; return i; }
            if (kind == MenuKind.Search && v.IsNil()) { i.Text = "Search"; return i; }
            i.Text = v.CastToString();
            if (i.Text == null) throw new ScriptRuntimeException(what + ": the text is missing");
            int most = kind == MenuKind.Text ? 2000 : 80;
            if (i.Text.Length > most) i.Text = i.Text.Substring(0, most);
            return i;
        }

        private static MenuItem Named(ModHost host, Table t, string what, MenuKind kind)
        {
            string text = Args.Text(t, "text", "", 80);
            if (text.Length == 0) throw new ScriptRuntimeException(what + ": text is needed");
            return new MenuItem { Kind = kind, Text = text, Description = Args.Text(t, "description", ""), Icon = Args.Text(t, "icon", null, 200), Tint = Tint(t), Show = MenuAsk.From(host, t, "show", what + " \"" + text + "\"") };
        }

        private static Color? Tint(Table t) { return t.Get("color").IsNil() ? (Color?)null : MenuLook.Fade(Args.Color(t, "color", null), 1); }

        private static Table Given(CallbackArguments a, string what, params string[] allowed)
        {
            Table t = Args.Options(a, 1, what, allowed);
            if (t == null) throw new ScriptRuntimeException(what + " needs a { name = value } table");
            return t;
        }
        private static DynValue Needed(Table t, string key, string what)
        {
            DynValue f = Args.Func(t, key);
            if (f == null) throw new ScriptRuntimeException(what + ": " + key + " is needed");
            return f;
        }
        private static double Exact(Table t, string key)       // not rounded to a float, so that steps of 0.05 stay 0.05
        {
            Args.Need(t, key);
            return Math.Max(-1e9, Math.Min(1e9, t.Get(key).Number));
        }

        /// <summary>A list of tables that may also have show = function.</summary>
        private static Table Listed(ModHost host, CallbackArguments a, string what, MenuItem i, int most)
        {
            DynValue v = a.Count > 1 ? a[1] : DynValue.Nil;
            if (v.Type != DataType.Table) throw new ScriptRuntimeException(what + " needs a list of { ... } tables");
            int n = v.Table.Length;
            if (n > most) throw new ScriptRuntimeException(what + ": at most " + most + (i.Kind == MenuKind.Row ? " buttons" : i.Kind == MenuKind.Grid ? " elements" : " cards"));
            foreach (TablePair p in v.Table.Pairs)
            {
                if (p.Value.IsNil()) continue;
                if (p.Key.Type == DataType.String && (p.Key.String == "show" || p.Key.String == "columns" && i.Kind == MenuKind.Grid)) continue;
                if (p.Key.Type != DataType.Number || p.Key.Number < 1 || p.Key.Number > n || p.Value.Type != DataType.Table)
                    throw new ScriptRuntimeException(what + ": '" + p.Key.ToPrintString() + "' does not belong here (a list of { ... } tables, " + (i.Kind == MenuKind.Grid ? "columns " : "") + "and show)");
            }
            i.Parts = new List<MenuPart>(n);
            i.Show = MenuAsk.From(host, v.Table, "show", what);
            return v.Table;
        }
        private static IEnumerable<Table> Entries(Table t) { for (int k = 1, n = t.Length; k <= n; k++) yield return t.Get(k).Table; }
    }

    internal enum MenuKind { Header, Text, Button, Row, Grid, Cards, Toggle, Slider, Choice, Search }

    internal sealed class MenuTab
    {
        public string Name, Icon, Query = "";
        public readonly List<MenuItem> Items = new List<MenuItem>();
        public int Count, Revision;
        public float Scroll;
    }

    /// <summary>One element as Lua described it, and its latest answers.</summary>
    internal sealed class MenuItem
    {
        public MenuKind Kind;
        public string Text, Description = "", Icon;
        public Color? Tint;
        public MenuAsk Show, Get, AskText;
        public DynValue Press, Set;
        public double Min, Max, Step;
        public MenuFormat Format;
        public string[] Options;
        public List<MenuPart> Parts;

        public bool Shown = true, On;
        public double Number;               // of a slider
        public int Index;                   // of a choice, from 0
        public int Columns;                 // of a grid
    }

    /// <summary>A button of a row or a grid, or a card.</summary>
    internal sealed class MenuPart
    {
        public string Text, Description = "", Image, Badge = "";
        public Color? Tint;
        public DynValue Press;
        public MenuAsk Active, AskBadge, Show;
        public bool On, Fits = true, Shown = true;      // Fits: the search finds it; Shown: its show function says yes
    }

    /// <summary>A Lua function that is called again and again. After 20 failures in a row it is left alone.</summary>
    internal sealed class MenuAsk
    {
        private static readonly DynValue[] nothing = new DynValue[0];
        private readonly ModHost host;
        private readonly DynValue f;
        private readonly string what;
        private int failures;

        public MenuAsk(ModHost host, DynValue f, string what) { this.host = host; this.f = f; this.what = what; }

        public static MenuAsk From(ModHost host, Table t, string key, string what)
        {
            DynValue f = Args.Func(t, key);
            return f == null ? null : new MenuAsk(host, f, what + "." + key);
        }

        /// <summary>The first answer, or null if it failed.</summary>
        public DynValue Call()
        {
            if (failures >= 20) return null;
            DynValue r = host.Call(f, nothing);
            if (r != null) failures = 0;
            else if (++failures == 20 && host.Box.Dead == null) host.Log("error: " + what + " failed 20 times in a row and is not called any more");
            return r == null ? null : r.ToScalar();
        }
        public bool Yes(bool otherwise) { DynValue r = Call(); return r == null ? otherwise : r.CastToBool(); }
    }

    /// <summary>A pattern like "%.1f s" for the number of a slider.</summary>
    internal sealed class MenuFormat
    {
        private string before = "", after = "", number = "0";

        public static MenuFormat Read(string s, string what)
        {
            int p = 0;
            while ((p = s.IndexOf('%', p)) >= 0 && p + 1 < s.Length && s[p + 1] == '%') p += 2;
            int q = p + 1, digits = 0;
            bool good = p >= 0;
            if (good && q < s.Length && s[q] == '.')
            {
                q++;
                if (q < s.Length && s[q] >= '0' && s[q] <= '9') digits = Math.Min(6, s[q++] - '0');
            }
            else if (good && q < s.Length && s[q] == 'f') digits = 6;
            good = good && q < s.Length && (s[q] == 'f' || s[q] == 'd' && q == p + 1);
            string rest = good ? s.Substring(q + 1).Replace("%%", "") : "";
            if (!good || rest.IndexOf('%') >= 0) throw new ScriptRuntimeException(what + ": format must look like \"%.1f s\"");
            return new MenuFormat { before = s.Substring(0, p).Replace("%%", "%"), after = s.Substring(q + 1).Replace("%%", "%"), number = "F" + digits };
        }

        public string Show(double v) { return before + v.ToString(number, CultureInfo.InvariantCulture) + after; }
    }
}
