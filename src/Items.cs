using System;
using System.Collections.Generic;
using System.Linq;
using MoonSharp.Interpreter;
using UnityEngine;

namespace Luaground
{
    /// <summary>The Lua table "mod", and the methods of a person that belong to characters.</summary>
    public static class Items
    {
        public static void Install(ModHost host)
        {
            var m = new ModItems(host, Loader.InfoOf(host.Id));
            var t = new Table(host.Box.Script);
            host.Box.Script.Globals["mod"] = t;
            t["id"] = host.Id;
            t["name"] = host.Name;
            t["version"] = m.Info == null ? "" : m.Info.Version ?? "";

            host.Box.Add(t, "log", a =>
            {
                var words = new string[a.Count];
                for (int i = 0; i < words.Length; i++) words[i] = a[i].ToPrintString();
                host.Log(string.Join("\t", words));
                return null;
            });
            host.Box.Add(t, "after", a => m.AddTimer(Args.Num(a, 0, "seconds", 0, 1e6f), Args.Func(a, 1, "mod.after: the second argument"), 1, false));
            host.Box.Add(t, "every", a => m.AddTimer(Args.Num(a, 0, "seconds", 0, 1e6f), Args.Func(a, 1, "mod.every: the second argument"), (int)Args.Num(a, 2, "times", 0, 0, 1e9f), true));
            host.Box.Add(t, "cancel", a => { if (a.Count > 0 && a[0].Type == DataType.Number) m.Cancel(a[0].Number); return null; });
            host.Box.Add(t, "on", a => { m.Listen(Args.Text(a, 0, "mod.on: the event"), Args.Func(a, 1, "mod.on: the second argument")); return null; });
            host.Box.Add(t, "category", a => { m.DefineCategory(Given(a, "mod.category", "name", "description", "icon")); return null; });
            host.Box.Add(t, "key", a => { Keys.Define(m, Given(a, "mod.key", "id", "name", "default", "press")); return null; });
            host.Box.Add(t, "character", a => { CharacterDef.Define(m, Given(a, "mod.character", CharacterDef.Options)); return null; });
            host.Box.Add(t, "weapon", a => { WeaponDef.Define(m, Given(a, "mod.weapon", WeaponDef.Options)); return null; });
            host.Box.Add(t, "power", a => { PowerDef.Define(m, Given(a, "mod.power", PowerDef.Options)); return null; });

            host.Box.Add(t, "characters", a =>
            {
                var list = new Table(host.Box.Script);
                for (int i = m.People.Count - 1; i >= 0; i--) if (m.People[i] && m.People[i].Dressed) list.Append(host.Wrap(m.People[i].Body));
                return DynValue.NewTable(list);
            });
            host.Box.Add(t, "active", a =>
            {
                if (a.Count > 0 && !a[0].IsNil())
                {
                    Handle h = Args.ToHandle(a[0]);
                    LuaCharacter c = h == null ? null : m.Mine(h);
                    if (c)
                    {
                        LuaCharacter.Last = c;
                        // what the player had clicked before would get the keys back
                        if (!GameEvents.IsSelected(c.Body) && SelectionController.Main != null) SelectionController.Main.ClearSelection();
                    }
                    return DynValue.NewBoolean(c);
                }
                LuaCharacter last = LuaCharacter.Last;
                if (!last || last.Host != host || !last.Body) last = LuaCharacter.Newest(host);
                return last ? host.Wrap(last.Body) : DynValue.Nil;
            });
            host.Box.Add(t, "selected", a =>
            {
                bool clicked;
                PhysicalBehaviour b = GameEvents.Pointed(out clicked);
                return DynValue.NewTuple(host.Wrap(b), DynValue.NewBoolean(clicked));
            });
            host.Box.Add(t, "pick", a =>
            {
                string name = Args.Text(a, 0, "mod.pick: the item");
                CatalogBehaviour c = CatalogBehaviour.Main;
                SpawnableAsset s = c ? c.GetSpawnable(name) : null;
                if (!s) return DynValue.False;
                c.SetItem(s);
                return DynValue.NewBoolean(c.SelectedItem == s);
            });
            host.Box.Add(t, "tuning", a =>
            {
                Table o = Given(a, "mod.tuning", "effects", "shake", "damage", "shouts");
                host.Effects = Args.Num(o, "effects", 1, 0, 2); host.Shake = Args.Num(o, "shake", 1, 0, 3);
                host.Damage = Args.Num(o, "damage", 1, 0, 10); host.Shouts = Args.Flag(o, "shouts", true);
                return null;
            });

            host.Method("person", "toggle", (h, a) =>
            {
                LuaCharacter c = m.Mine(h);
                string id = Args.Text(a, 1, "toggle: the id");
                if (!c) return DynValue.False;
                return DynValue.NewBoolean(a.Count < 3 ? c.IsOn(id) : c.SetToggle(id, Args.Flag(a, 2, true)));
            });
            host.Method("person", "toggles", (h, a) =>
            {
                LuaCharacter c = m.Mine(h);
                var list = new Table(host.Box.Script);
                if (c) foreach (string id in c.Switched) list.Append(DynValue.NewString(id));
                return DynValue.NewTable(list);
            });
            host.Method("person", "fights", (h, a) =>
            {
                LuaCharacter c = m.Mine(h);
                if (c && a.Count > 1) c.SetAlone(Args.Flag(a, 1, true));
                return DynValue.NewBoolean(c && c.FightsAlone);
            });

            host.Method("person limb object", "name", (h, a) =>
            {
                string n = Catalogue.NameOf(h.Target as Component);
                return n == null ? DynValue.Nil : DynValue.NewString(n);
            });
            host.Method("person", "selected", (h, a) => DynValue.NewBoolean(GameEvents.IsSelected(h.Person)));
            host.Method("person", "cooldown", (h, a) => DynValue.NewBoolean(m.Cooldown(h.Person, Args.Text(a, 1, "cooldown: the name"), Args.Num(a, 2, "seconds", 0, 1e6f))));
            host.Method("person", "form", (h, a) =>
            {
                LuaCharacter c = m.Mine(h);
                if (a.Count < 2) return c && c.Form.Length > 0 ? DynValue.NewString(c.Form) : DynValue.Nil;
                return DynValue.NewBoolean(c && c.SetForm(a[1].IsNil() ? "" : Args.Text(a, 1, "form: the id")));
            });
            host.Method("person", "technique", (h, a) =>
            {
                LuaCharacter c = m.Mine(h);
                if (a.Count < 2) return c && c.Technique.Length > 0 ? DynValue.NewString(c.Technique) : DynValue.Nil;
                return DynValue.NewBoolean(c && c.SetTechnique(Args.Text(a, 1, "technique: the id")));
            });
            host.Method("person", "use", (h, a) =>
            {
                LuaCharacter c = m.Mine(h);
                return DynValue.NewBoolean(c && c.Use(Args.Text(a, 1, "use: the id"), Args.Point(a, 2)));
            });
        }

        private static Table Given(CallbackArguments a, string what, params string[] allowed)
        {
            Table t = Args.Options(a, 0, what, allowed);
            if (t == null) throw new ScriptRuntimeException(what + " needs a { name = value } table");
            return t;
        }

        /// <summary>A short id: letters, numbers, . _ and -</summary>
        public static string Id(Table t, string what)
        {
            string id = Args.Text(t, "id", "");
            if (id.Length == 0 || id.Length > 40 || !id.All(c => c < 128 && char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == '.'))
                throw new ScriptRuntimeException(what + ": id is needed (letters, numbers, . _ and -)");
            return id;
        }

        /// <summary>A name that is shown to the player.</summary>
        public static string Label(Table t, string what)
        {
            string n = Args.Text(t, "name", "").Trim();
            if (n.Length == 0 || n.Length > 40 || n.IndexOf('<') >= 0) throw new ScriptRuntimeException(what + ": name is needed (up to 40 letters, without <)");
            return n;
        }

        /// <summary>The { ... } entries of a list of tables.</summary>
        public static List<Table> Tables(Table t, string key, string what, int most)
        {
            var all = new List<Table>();
            DynValue v = t.Get(key);
            if (v.IsNil()) return all;
            if (v.Type != DataType.Table) throw new ScriptRuntimeException(what + ": " + key + " must be a list of { ... } tables");
            for (int i = 1; i <= v.Table.Length; i++)
            {
                DynValue e = v.Table.Get(i);
                if (e.Type != DataType.Table) throw new ScriptRuntimeException(what + ": entry " + i + " of " + key + " must be a { ... } table");
                all.Add(e.Table);
            }
            if (all.Count > most) throw new ScriptRuntimeException(what + ": at most " + most + " " + key);
            return all;
        }
    }

    /// <summary>A Lua function that the loader calls again and again. Switched off after 20 failures in a row, so that one mistake does not stop the whole mod.</summary>
    internal sealed class Hook
    {
        private readonly ModHost host;
        private readonly DynValue f;
        private readonly string what;
        private int failures;

        public Hook(ModHost host, DynValue f, string what) { this.host = host; this.f = f; this.what = what; }

        /// <summary>Null if there is no such function in the table.</summary>
        public static Hook From(ModHost host, Table t, string key, string what)
        {
            DynValue f = Args.Func(t, key);
            return f == null ? null : new Hook(host, f, what + "." + key);
        }

        public bool Off { get { return failures >= 20; } }

        public DynValue Call(params DynValue[] args)
        {
            if (Off) return null;
            DynValue r = host.Call(f, args);
            if (r != null) failures = 0;
            else if (++failures == 20 && host.Box.Dead == null) host.Log("error: " + what + " failed 20 times in a row and is not called any more");
            return r;
        }
    }

    /// <summary>What one running mod has defined: timers, events, items. Gone when the mod stops.</summary>
    internal sealed class ModItems
    {
        private sealed class Timer
        {
            public double Id, Next, Every;
            public int Count, Times;        // Times 0 = without end
            public bool Repeats, Gone;
            public Hook Run;
        }

        private const int MaxTimers = 5000, MaxWaiting = 2000;
        public static readonly List<ModItems> All = new List<ModItems>();

        public readonly ModHost Host;
        public readonly IModInfo Info;
        public readonly List<Category> Categories = new List<Category>();
        public readonly List<LuaCharacter> People = new List<LuaCharacter>();
        public readonly List<LuaWeapon> Weapons = new List<LuaWeapon>();
        /// <summary>Game time since the mod was started.</summary>
        public double Clock;
        public int Defined;

        private readonly Dictionary<string, List<Hook>> events = new Dictionary<string, List<Hook>>
        {
            { "update", new List<Hook>() }, { "step", new List<Hook>() }, { "map", new List<Hook>() },
            { "death", new List<Hook>() }, { "spawn", new List<Hook>() }, { "remove", new List<Hook>() }
        };
        private readonly List<Hook> update, step;
        private readonly List<Timer> timers = new List<Timer>(), due = new List<Timer>();
        private readonly Queue<Action> waiting = new Queue<Action>();
        private readonly Dictionary<PersonBehaviour, Dictionary<string, double>> cooldowns = new Dictionary<PersonBehaviour, Dictionary<string, double>>();
        private double lastId;
        private bool newMap = true, cleared;

        public ModItems(ModHost host, IModInfo info)
        {
            Host = host; Info = info;
            update = events["update"]; step = events["step"];
            All.Add(this);
            host.Frame += Timers;
            host.Frame += Things;
            host.Step += dt => Fire(step, dt);
            host.MapChanged += MapChanged;
            host.Stopped += Stopped;
        }

        /// <summary>The character behind a handle, if it is one of this mod.</summary>
        public LuaCharacter Mine(Handle h)
        {
            LuaCharacter c = LuaCharacter.Of(h.Person);
            return c && c.Host == Host ? c : null;
        }

        /// <summary>Runs something in the next frame. For everything that comes from inside the game's own loops.</summary>
        public void Later(Action a) { if (waiting.Count < MaxWaiting) waiting.Enqueue(a); }

        // ------------------------------------------------------------------ events

        public void Listen(string name, DynValue f)
        {
            List<Hook> list;
            if (!events.TryGetValue(name, out list)) throw new ScriptRuntimeException("mod.on: unknown event \"" + name + "\" (known: " + string.Join(", ", events.Keys.ToArray()) + ")");
            if (list.Count >= 200) throw new ScriptRuntimeException("mod.on: too many functions for \"" + name + "\"");
            list.Add(new Hook(Host, f, "the \"" + name + "\" function"));
        }

        public bool Hears(string name) { return events[name].Count > 0; }

        public void Fire(string name, params DynValue[] args)
        {
            List<Hook> list = events[name];
            int n = list.Count;             // one that is added meanwhile waits for the next time
            for (int i = 0; i < n; i++) list[i].Call(args);
        }
        private static void Fire(List<Hook> list, float dt)
        {
            int n = list.Count;
            if (n == 0) return;
            DynValue v = DynValue.NewNumber(dt);
            for (int i = 0; i < n; i++) list[i].Call(v);
        }

        // ------------------------------------------------------------------ timers

        public DynValue AddTimer(float seconds, DynValue f, int times, bool repeats)
        {
            if (timers.Count >= MaxTimers) throw new ScriptRuntimeException("more than " + MaxTimers + " timers at once: does something start timers without end?");
            var t = new Timer { Id = ++lastId, Every = seconds, Next = Clock + seconds, Times = times, Repeats = repeats, Run = new Hook(Host, f, repeats ? "a mod.every function" : "a mod.after function") };
            timers.Add(t);
            return DynValue.NewNumber(t.Id);
        }

        public void Cancel(double id)
        {
            for (int i = 0; i < timers.Count; i++) if (timers[i].Id == id) { timers[i].Gone = true; timers.RemoveAt(i); return; }
        }

        private void Timers(float dt)
        {
            if (cleared)        // also what the last functions of the old map have started while it was being cleared
            {
                cleared = false;
                foreach (Timer t in timers) t.Gone = true;
                timers.Clear();
            }
            if (newMap) { newMap = false; Fire("map"); }
            for (int n = waiting.Count; n > 0 && waiting.Count > 0; n--)
            {
                Action a = waiting.Dequeue();
                try { a(); } catch (Exception e) { LogFile.Problem("a delayed action of " + Host.Name, e); }
            }
            if (dt <= 0) return;
            Clock += dt;

            due.Clear();
            for (int i = 0; i < timers.Count; i++) if (!timers[i].Gone && timers[i].Next <= Clock) due.Add(timers[i]);
            if (due.Count > 1) due.Sort(Earlier);
            for (int i = 0; i < due.Count; i++) Run(due[i]);
            if (due.Count > 0) timers.RemoveAll(IsGone);
            due.Clear();

            Fire(update, dt);
        }
        private static readonly Comparison<Timer> Earlier = (a, b) => a.Next != b.Next ? a.Next.CompareTo(b.Next) : a.Id.CompareTo(b.Id);
        private static readonly Predicate<Timer> IsGone = t => t.Gone;

        private void Run(Timer t)
        {
            if (!t.Repeats) { if (!t.Gone) { t.Gone = true; t.Run.Call(); } return; }
            // a short interval may be due several times in one frame; what is further behind is left out
            for (int i = 0; i < 6 && !t.Gone && t.Next <= Clock; i++)
            {
                t.Next += t.Every;
                DynValue r = t.Run.Call(DynValue.NewNumber(++t.Count));
                if (r != null && r.Type == DataType.Boolean && !r.Boolean || t.Times > 0 && t.Count >= t.Times || t.Run.Off) t.Gone = true;
                if (t.Every < 0.001) break;
            }
            if (t.Next <= Clock) t.Next = Clock + (t.Every < 0.001 ? 0 : t.Every);
        }

        public bool Cooldown(PersonBehaviour p, string name, float seconds)
        {
            if (!p) return false;
            Dictionary<string, double> own;
            if (!cooldowns.TryGetValue(p, out own))
            {
                foreach (PersonBehaviour gone in cooldowns.Keys.Where(k => !k).ToArray()) cooldowns.Remove(gone);
                cooldowns[p] = own = new Dictionary<string, double>();
            }
            double until;
            if (own.TryGetValue(name, out until) && until > Clock) return false;
            own[name] = Clock + seconds;
            return true;
        }

        // ------------------------------------------------------------------ items

        public Category Category { get { return Categories.Count > 0 ? Categories[Categories.Count - 1] : null; } }

        public void DefineCategory(Table t)
        {
            string name = Items.Label(t, "mod.category");
            if (Categories.Count >= 5) throw new ScriptRuntimeException("mod.category: at most 5");
            string icon = Args.Text(t, "icon", null);
            Sprite picture = icon == null ? Catalogue.PlainPicture(128) : Assets.Sprite(Host, icon, 100f, new Vector2(0.5f, 0.5f));
            Category c = ScriptableObject.CreateInstance<Category>();
            c.hideFlags = HideFlags.DontUnloadUnusedAsset;
            c.name = name;
            c.Description = Args.Text(t, "description", "");
            c.Icon = picture;
            Categories.Add(c);
            Catalogue.AddCategory(c);
        }

        private void Things(float dt)
        {
            Keys.Poll(this);
            for (int i = People.Count - 1; i >= 0; i--)
            {
                LuaCharacter c = People[i];
                if (!c) { People.RemoveAt(i); continue; }
                try { c.Frame(dt); } catch (Exception e) { LogFile.Problem("a character of " + Host.Name, e); }
            }
            for (int i = Weapons.Count - 1; i >= 0; i--)
            {
                LuaWeapon w = Weapons[i];
                if (!w) { Weapons.RemoveAt(i); continue; }
                try { w.Frame(dt); } catch (Exception e) { LogFile.Problem("a weapon of " + Host.Name, e); }
            }
            Powers.Frame(this, dt);
        }

        private void MapChanged()
        {
            Powers.Release(this);
            foreach (Timer t in timers) t.Gone = true;
            timers.Clear();
            waiting.Clear();
            cooldowns.Clear();
            newMap = cleared = true;
        }

        private void Stopped()
        {
            All.Remove(this);
            foreach (Timer t in timers) t.Gone = true;
            timers.Clear();
            waiting.Clear();
            Undo(() => Powers.Remove(this), "powers");
            Undo(() => Keys.Remove(this), "keys");
            foreach (LuaCharacter c in People.ToArray()) Undo(() => { if (c) c.BecomeOrdinary(); }, "a character");
            foreach (LuaWeapon w in Weapons.ToArray()) Undo(() => { if (w) UnityEngine.Object.Destroy(w.gameObject); }, "a weapon");
            People.Clear(); Weapons.Clear();
            Undo(() => CharacterDef.Remove(this), "characters");
            Undo(() => WeaponDef.Remove(this), "weapons");
            Undo(() => Catalogue.Remove(this), "toolbox items");
        }
        private void Undo(Action a, string what) { try { a(); } catch (Exception e) { LogFile.Problem("removing " + what + " of " + Host.Name, e); } }
    }

    /// <summary>Passes the game's events on to the mods, one frame later, so that Lua never runs inside the game's own loops.</summary>
    internal static class GameEvents
    {
        private static readonly Action<PersonBehaviour> Death = OnDeath;
        private static readonly Action<UserSpawnEventArgs> Spawned = OnSpawned;
        private static readonly EventHandler Selected = OnSelected;
        private static SelectionController watched;
        /// <summary>Counts map changes: what belongs to an older map was cleared away, not removed by the player.</summary>
        public static int Map { get; private set; }

        public static void Subscribe()      // the game forgets all listeners before every map
        {
            Map++;
            ModdingApi.Events.OnDeath.AddListener(Death);        // a set: adding twice does no harm
            ModdingApi.Events.OnItemSpawned.AddListener(Spawned);
        }

        public static void Watch()
        {
            SelectionController now = SelectionController.Main;
            if (ReferenceEquals(now, watched)) return;
            watched = now;
            if (now != null) now.SelectionChanged += Selected;
        }

        private static void OnDeath(PersonBehaviour p)
        {
            try
            {
                LuaCharacter c = LuaCharacter.Of(p);
                foreach (ModItems m in ModItems.All)
                {
                    bool own = c && c.Host == m.Host;
                    if (!own && !m.Hears("death")) continue;
                    m.Later(() =>
                    {
                        if (!p) return;
                        if (own && c) c.Died();
                        m.Fire("death", m.Host.Wrap(p));
                    });
                }
            }
            catch (Exception e) { LogFile.Problem("a death", e); }
        }

        private static void OnSpawned(UserSpawnEventArgs a)
        {
            try
            {
                if (!a.Instance || ModItems.All.Count == 0) return;
                string name = a.SpawnableAsset ? a.SpawnableAsset.name : a.Instance.name;
                a.Instance.AddComponent<RemoveNotice>().Item = name;
                foreach (ModItems m in ModItems.All) if (m.Hears("spawn")) Tell(m, a.Instance, name, 0);
            }
            catch (Exception e) { LogFile.Problem("a spawn", e); }
        }
        private static void Tell(ModItems m, GameObject thing, string name, int tries)
        {
            m.Later(() =>
            {
                if (!thing) return;
                PersonBehaviour p = thing.GetComponent<PersonBehaviour>();
                LuaCharacter c = LuaCharacter.Of(p);
                if (c && !c.Dressed && tries < 5) { Tell(m, thing, name, tries + 1); return; }     // after the character's own spawn function
                object o = p ? (object)p : thing.GetComponentInChildren<PhysicalBehaviour>();
                DynValue v = m.Host.Wrap(o);
                if (!v.IsNil()) m.Fire("spawn", v, DynValue.NewString(name));
            });
        }

        public static void Removed(string item)
        {
            foreach (ModItems m in ModItems.All)
            {
                if (m.Hears("remove")) m.Later(() => m.Fire("remove", DynValue.NewString(item)));
            }
        }

        private static void OnSelected(object sender, EventArgs e)
        {
            try
            {
                if (SelectionController.Main == null) return;
                foreach (PhysicalBehaviour b in SelectionController.Main.SelectedObjects)
                {
                    LuaCharacter c = LuaCharacter.OfBody(b);
                    if (c) { LuaCharacter.Last = c; return; }
                }
            }
            catch (Exception x) { LogFile.Problem("a selection", x); }
        }

        /// <summary>What the player means: the selected thing (the one closest to the mouse if there are several), or else what the mouse is on.</summary>
        public static PhysicalBehaviour Pointed(out bool clicked)
        {
            clicked = false;
            SelectionController s = SelectionController.Main;
            if (s == null || !Global.main) return null;
            Vector2 mouse = Pointer.World();
            PhysicalBehaviour best = null;
            float nearest = float.PositiveInfinity;
            foreach (PhysicalBehaviour b in s.SelectedObjects)
            {
                if (!b || b.isDisintegrated) continue;
                float d = (b.GetClosestPointTo(mouse) - mouse).sqrMagnitude;
                if (best && d >= nearest) continue;
                nearest = d; best = b;
            }
            if (best) { clicked = true; return best; }
            PhysicalBehaviour under = s.CurrentlyUnderMouse;
            return under && !under.isDisintegrated ? under : null;
        }

        public static bool IsSelected(PersonBehaviour p)
        {
            if (!p || SelectionController.Main == null) return false;
            foreach (PhysicalBehaviour b in SelectionController.Main.SelectedObjects)
            {
                LimbBehaviour l;
                if (b && b.TryGetComponent(out l) && l.Person == p) return true;
            }
            return false;
        }
    }

    /// <summary>On everything that comes out of the toolbox: says when it is removed.</summary>
    [SkipSerialisation]
    public sealed class RemoveNotice : MonoBehaviour
    {
        [NonSerialized] internal string Item;
        private int map;
        private bool told;

        private void Awake() { map = GameEvents.Map; }
        private void OnDisable() { if (!gameObject.activeSelf) Tell(); }        // disintegrated things are only switched off
        private void OnDestroy() { Tell(); }
        private void Tell()
        {
            if (told) return;
            told = true;
            try { if (Item != null && map == GameEvents.Map && Global.main && gameObject.scene.isLoaded) GameEvents.Removed(Item); }
            catch (Exception e) { LogFile.Problem("a removal", e); }
        }
    }

    /// <summary>Keys that the player can change in the Controls menu.</summary>
    internal static class Keys
    {
        private sealed class Key
        {
            public string Id;
            public InputAction Action;
            public ModItems Owner;      // null = the loader's own
            public Hook Press;
        }

        private static readonly List<Key> All = new List<Key>();
        private static bool dirty;
        /// <summary>No menu, dialog or text field has the keyboard. Set once per frame.</summary>
        public static bool Allowed;

        public static void Define(ModItems m, Table t)
        {
            string id = Items.Id(t, "mod.key"), name = Items.Label(t, "mod.key"), key = Args.Text(t, "default", "H");
            KeyCode code;
            if (!Enum.TryParse(key, true, out code) || !Enum.IsDefined(typeof(KeyCode), code)) throw new ScriptRuntimeException("mod.key: unknown key \"" + key + "\" (Unity KeyCode names, for example H, F5, LeftShift)");
            Hook press = Hook.From(m.Host, t, "press", "mod.key " + id);
            if (press == null) throw new ScriptRuntimeException("mod.key: press is needed");
            Add("lua." + m.Host.Id + "." + id, m.Host.Name + ": " + name, code, m, press);
        }

        public static void Own(string id, string name, KeyCode code) { Add(id, name, code, null, null); }

        private static void Add(string id, string name, KeyCode code, ModItems owner, Hook press)
        {
            Key old = All.Find(k => k.Id == id);
            if (old != null)
            {
                if (owner == null) return;
                throw new ScriptRuntimeException("mod.key: the id is used twice");
            }
            All.Add(new Key { Id = id, Action = new InputAction(name, ActionCategory.Modded, code), Owner = owner, Press = press });
            dirty = true;
        }

        public static void Remove(ModItems owner)
        {
            Dictionary<string, InputAction> modded = Game.ModdedInputs;
            foreach (Key k in All)
            {
                if (k.Owner != owner) continue;
                if (modded != null) modded.Remove(k.Id);
                InputSystem.Actions.Remove(k.Id);
                dirty = true;
            }
            All.RemoveAll(k => k.Owner == owner);
        }

        /// <summary>In every scene, because the Controls menu is in the main menu too.</summary>
        public static void Sync()
        {
            if (dirty)
            {
                dirty = false;
                Dictionary<string, InputAction> modded = Game.ModdedInputs;
                if (modded != null) foreach (Key k in All) modded[k.Id] = k.Action;
                InputSystem.Load();         // takes over what the player has changed earlier
                Game.RedrawControls();
            }
            for (int i = 0; i < All.Count; i++) if (!InputSystem.Has(All[i].Id)) InputSystem.Actions[All[i].Id] = All[i].Action;
        }

        public static void Poll(ModItems owner)
        {
            if (!Allowed) return;
            for (int i = 0; i < All.Count; i++) if (All[i].Owner == owner && InputSystem.Down(All[i].Id)) All[i].Press.Call();
        }
    }
}
