using System;
using System.Collections.Generic;
using System.Linq;
using MoonSharp.Interpreter;
using TMPro;
using UnityEngine;

namespace Luaground
{
    /// <summary>Factors of the original body.</summary>
    internal struct StatSet
    {
        public float Health, Strength, Regen, Speed, Armor;
        public static readonly StatSet Normal = new StatSet { Health = 1, Strength = 1, Regen = 1, Speed = 1, Armor = 1 };

        /// <summary>What the table does not mention stays as in "others".</summary>
        public static StatSet Read(Table owner, StatSet others, string what)
        {
            DynValue v = owner.Get("stats");
            if (v.IsNil()) return others;
            if (v.Type != DataType.Table) throw new ScriptRuntimeException(what + ": stats must be a { name = value } table");
            Table t = v.Table;
            Args.Only(t, what + " stats", "health", "strength", "regen", "speed", "armor");
            return new StatSet
            {
                Health = Args.Num(t, "health", others.Health, 0.05f, 1000), Strength = Args.Num(t, "strength", others.Strength, 0, 100),
                Regen = Args.Num(t, "regen", others.Regen, 0, 1000), Speed = Args.Num(t, "speed", others.Speed, 0.05f, 20), Armor = Args.Num(t, "armor", others.Armor, 0.05f, 1000)
            };
        }
    }

    internal sealed class TechniqueDef
    {
        public string Id, Name, Description;
        public float Cooldown;
        public bool Listed = true, Extra;       // in the right-click menu; not in the N round and not for fighting alone
        public Hook Use, Allowed;
    }

    /// <summary>Something that is on or off, any number at once.</summary>
    internal sealed class ToggleDef
    {
        public string Id, Name, Description, Group;
        public bool Start;
        public Hook On, Off, Update;
    }

    /// <summary>A mod's own entry in the right-click menu.</summary>
    internal sealed class ActionDef
    {
        public string Id, Name, Description;
        public Hook Press;
    }

    /// <summary>How a body looks: the character's own or one of its forms.</summary>
    internal class LookDef
    {
        public Texture2D Skin;
        public float Scale = 4;
        public readonly Dictionary<string, OverlaySpec> Overlays = new Dictionary<string, OverlaySpec>();
        public StatSet Stats = StatSet.Normal;

        protected void ReadLook(ModItems m, Table t, string what, StatSet others)
        {
            Scale = Args.Num(t, "scale", 4, 1, 32);
            string skin = Args.Text(t, "skin", null);
            if (skin != null)
            {
                Skin = Assets.Texture(m.Host, skin);
                int w = Mathf.RoundToInt(18 * Scale), h = Mathf.RoundToInt(79 * Scale);
                if (Skin && (Skin.width != w || Skin.height != h))
                    throw new ScriptRuntimeException(what + ": " + skin + " must be " + w + " x " + h + " pixels for scale=" + Scale + ", it is " + Skin.width + " x " + Skin.height);
            }
            DynValue o = t.Get("overlays");
            if (!o.IsNil())
            {
                if (o.Type != DataType.Table) throw new ScriptRuntimeException(what + ": overlays must be a { slot = { ... } } table");
                foreach (TablePair p in o.Table.Pairs)
                {
                    if (p.Key.Type != DataType.String || p.Value.Type != DataType.Table) throw new ScriptRuntimeException(what + ": overlays must look like { hair = { image = ... } }");
                    Overlays[p.Key.String] = OverlaySpec.Read(m.Host, p.Value.Table);
                }
            }
            Stats = StatSet.Read(t, others, what);
        }
    }

    internal sealed class FormDef : LookDef
    {
        public string Id, Name, Description;
        public Hook Enter, Leave, Update;

        public static FormDef Read(ModItems m, Table t, CharacterDef owner, string what)
        {
            Args.Only(t, what, "id", "name", "description", "enter", "leave", "update", "skin", "scale", "overlays", "stats");
            var f = new FormDef { Id = Items.Id(t, what), Name = Items.Label(t, what), Description = Args.Text(t, "description", "") };
            what += " " + f.Id;
            f.Enter = Hook.From(m.Host, t, "enter", what);
            f.Leave = Hook.From(m.Host, t, "leave", what);
            f.Update = Hook.From(m.Host, t, "update", what);
            f.ReadLook(m, t, what, owner.Stats);
            return f;
        }
    }

    /// <summary>mod.character{...}</summary>
    internal sealed class CharacterDef : LookDef
    {
        public static readonly string[] Options = { "id", "name", "description", "thumbnail", "skin", "scale", "overlays", "stats", "techniques", "forms", "toggles", "actions", "spawn", "update", "death", "hurt", "ai" };
        private static readonly Dictionary<string, CharacterDef> All = new Dictionary<string, CharacterDef>();
        // People of the game differ in size. Heroes are all equally tall: the average of the game's people.
        private const float BodyScale = 1.08f;

        public ModItems Owner;
        public string Key, Name;
        public bool Ai;
        public Hook Spawn, Update, Death, Hurt;
        public readonly List<TechniqueDef> Techniques = new List<TechniqueDef>();
        public readonly List<FormDef> Forms = new List<FormDef>();
        public readonly List<ToggleDef> Toggles = new List<ToggleDef>();
        public readonly List<ActionDef> Actions = new List<ActionDef>();

        public static CharacterDef Find(string key) { CharacterDef d; return key != null && All.TryGetValue(key, out d) ? d : null; }
        public TechniqueDef Technique(string id) { foreach (TechniqueDef t in Techniques) if (t.Id == id) return t; return null; }
        public ToggleDef Toggle(string id) { foreach (ToggleDef t in Toggles) if (t.Id == id) return t; return null; }
        public FormDef Form(string id) { foreach (FormDef f in Forms) if (f.Id == id) return f; return null; }

        public static void Define(ModItems m, Table t)
        {
            string id = Items.Id(t, "mod.character"), what = "mod.character " + id;
            var d = new CharacterDef { Owner = m, Key = m.Host.Id + "/" + id, Ai = Args.Flag(t, "ai", false) };
            if (All.ContainsKey(d.Key)) throw new ScriptRuntimeException(what + ": the id is used twice");
            d.Name = Catalogue.FreeName(Args.Text(t, "name", ""), what);
            d.ReadLook(m, t, what, StatSet.Normal);
            foreach (Table e in Items.Tables(t, "techniques", what, 60))
            {
                string w = what + " technique";
                Args.Only(e, w, "id", "name", "description", "cooldown", "use", "listed", "extra", "allowed");
                var k = new TechniqueDef { Id = Items.Id(e, w), Name = Items.Label(e, w), Description = Args.Text(e, "description", ""), Cooldown = Args.Num(e, "cooldown", 0, 0, 1e5f) };
                k.Use = Hook.From(m.Host, e, "use", w + " " + k.Id);
                k.Allowed = Hook.From(m.Host, e, "allowed", w + " " + k.Id);
                k.Extra = Args.Flag(e, "extra", false);
                k.Listed = Args.Flag(e, "listed", !k.Extra);
                if (k.Use == null) throw new ScriptRuntimeException(w + " " + k.Id + ": use is needed");
                if (d.Technique(k.Id) != null) throw new ScriptRuntimeException(w + " " + k.Id + ": the id is used twice");
                d.Techniques.Add(k);
            }
            foreach (Table e in Items.Tables(t, "forms", what, 20))
            {
                FormDef f = FormDef.Read(m, e, d, what + " form");
                if (d.Form(f.Id) != null) throw new ScriptRuntimeException(what + " form " + f.Id + ": the id is used twice");
                d.Forms.Add(f);
            }
            foreach (Table e in Items.Tables(t, "toggles", what, 60))
            {
                string w = what + " toggle";
                Args.Only(e, w, "id", "name", "description", "group", "start", "on", "off", "update");
                var k = new ToggleDef { Id = Items.Id(e, w), Name = Items.Label(e, w), Description = Args.Text(e, "description", ""), Group = Args.Text(e, "group", ""), Start = Args.Flag(e, "start", false) };
                w += " " + k.Id;
                if (d.Toggle(k.Id) != null) throw new ScriptRuntimeException(w + ": the id is used twice");
                k.On = Hook.From(m.Host, e, "on", w); k.Off = Hook.From(m.Host, e, "off", w); k.Update = Hook.From(m.Host, e, "update", w);
                d.Toggles.Add(k);
            }
            foreach (Table e in Items.Tables(t, "actions", what, 20))
            {
                string w = what + " action";
                Args.Only(e, w, "id", "name", "description", "press");
                var k = new ActionDef { Id = Items.Id(e, w), Name = Items.Label(e, w), Description = Args.Text(e, "description", "") };
                k.Press = Hook.From(m.Host, e, "press", w + " " + k.Id);
                if (k.Press == null) throw new ScriptRuntimeException(w + " " + k.Id + ": press is needed");
                d.Actions.Add(k);
            }
            d.Spawn = Hook.From(m.Host, t, "spawn", what);
            d.Update = Hook.From(m.Host, t, "update", what);
            d.Death = Hook.From(m.Host, t, "death", what);
            d.Hurt = Hook.From(m.Host, t, "hurt", what);

            SpawnableAsset human = Catalogue.Vanilla("Human");
            if (!human || !human.Prefab) throw new ScriptRuntimeException("this version of the game has no item called Human");
            string thumb = Args.Text(t, "thumbnail", null);
            Sprite picture = thumb == null ? human.ViewSprite : Assets.Sprite(m.Host, thumb, 100f, new Vector2(0.5f, 0.5f));

            GameObject body = UnityEngine.Object.Instantiate(human.Prefab, Catalogue.Vault);
            try
            {
                body.name = d.Name;
                PersonBehaviour p = body.GetComponent<PersonBehaviour>();
                if (!p) throw new ScriptRuntimeException("the game's Human has no body");
                p.RandomisedSize = false;
                body.transform.localScale = new Vector3(BodyScale, BodyScale, 0f);      // z = 0 like the game's own people
                LuaCharacter c = body.AddComponent<LuaCharacter>();
                c.Character = d.Key;
                if (d.Techniques.Count > 0) c.Technique = d.Techniques[0].Id;
                c.Toggles = string.Join(",", d.Toggles.Where(k => k.Start).Select(k => k.Id).ToArray());
                Catalogue.Add(m, d.Name, Args.Text(t, "description", ""), picture, human.Category, body, m.Defined++);
            }
            catch { UnityEngine.Object.Destroy(body); throw; }
            All[d.Key] = d;
            if (d.Techniques.Count > 0)
            {
                Keys.Own("lua.technique.use", "Lua hero: use technique", KeyCode.B);
                Keys.Own("lua.technique.next", "Lua hero: next technique", KeyCode.N);
            }
            if (d.Forms.Count > 0) Keys.Own("lua.form.next", "Lua hero: next form", KeyCode.U);
        }

        public static void Remove(ModItems m)
        {
            foreach (string key in All.Where(p => p.Value.Owner == m).Select(p => p.Key).ToArray()) All.Remove(key);
        }
    }

    /// <summary>
    /// Makes an ordinary person of the game into a mod's character. Sits on the root of the template, so that the
    /// toolbox, paste, contraptions and world.spawn all bring it along.
    /// </summary>
    public sealed class LuaCharacter : MonoBehaviour
    {
        // Saved in contraptions. Only plain types here: a save with a type of ours could not be opened without this loader.
        public string Character = "";
        public string Form = "";
        public string Technique = "";
        public string Toggles = ""; // the ids of everything that is switched on, with commas between them
        public bool Worn;           // dressed before, so this is a copy
        public bool FightsAlone;

        private static readonly Dictionary<PersonBehaviour, LuaCharacter> All = new Dictionary<PersonBehaviour, LuaCharacter>();
        /// <summary>The one the technique keys are for when no character is selected.</summary>
        internal static LuaCharacter Last;

        [NonSerialized] private CharacterDef def;
        [NonSerialized] private ModItems items;
        [NonSerialized] private PersonBehaviour person;
        private readonly Dictionary<string, double> cooldowns = new Dictionary<string, double>();
        private readonly HashSet<string> worn = new HashSet<string>();
        private readonly List<ToggleDef> on = new List<ToggleDef>();    // those that are running now, in the order they were switched on
        private bool switching;
        private int born = -1, clickFrame = -1, pressFrame = -1;
        private string clicked, formWhenReady;
        private bool dressed, changing, pressed, ownSkin;
        private float[] healthBefore, fullBefore;
        private readonly bool[] held = new bool[2];
        private LimbBehaviour[] arms;
        private double nextThought, walkUntil;
        private PersonBehaviour enemy;

        // ------------------------------------------------------------------ for the other files

        public static LuaCharacter Of(PersonBehaviour p)
        {
            LuaCharacter c;
            return !ReferenceEquals(p, null) && All.TryGetValue(p, out c) && c ? c : null;
        }
        internal static LuaCharacter OfBody(PhysicalBehaviour b)
        {
            LimbBehaviour l;
            return b && !b.isDisintegrated && b.TryGetComponent(out l) ? Of(l.Person) : null;
        }

        /// <summary>The mod it belongs to, null if that mod is off.</summary>
        [SkipSerialisation] public ModHost Host { get { return items == null ? null : items.Host; } }
        [SkipSerialisation] internal PersonBehaviour Body { get { return person ? person : null; } }
        /// <summary>Skin, overlays and strength are on.</summary>
        [SkipSerialisation] public bool Dressed { get { return dressed; } }

        internal static void AllowSaving()
        {
            HappyTypeBinder.Assemblies.Add(typeof(LuaCharacter).Assembly);
            ObjectStateTypeList.AllowedComponentTypes.Add(typeof(LuaCharacter));
            ObjectStateTypeList.AllowedComponentTypes.Add(typeof(LuaWeapon));
        }

        // ------------------------------------------------------------------ life

        private void Awake()
        {
            try
            {
                person = GetComponent<PersonBehaviour>();
                if (person) All[person] = this;
                Attach();
            }
            catch (Exception e) { LogFile.Problem("a new character", e); }
        }

        private void Attach()
        {
            if (items != null) return;
            def = CharacterDef.Find(Character);
            if (def == null) return;
            items = def.Owner;
            items.People.Add(this);
        }

        // Only remembers the frame. While a contraption is saved the game makes copies, calls their Start and deletes them
        // again at once; those never get to Frame.
        private void Start() { if (born < 0) born = Time.frameCount; }

        private void OnDestroy()
        {
            if (!ReferenceEquals(person, null)) All.Remove(person);
            if (items != null) items.People.Remove(this);
            if (ReferenceEquals(Last, this)) Last = null;
        }

        private bool Alive { get { return person && person.IsHeadAlive; } }
        /// <summary>Alive, not knocked out and not caught in a time stop.</summary>
        private bool CanAct { get { return Alive && person.Consciousness > 0.5f && !TimeStop.Holds(person); } }
        private DynValue Self { get { return items.Host.Wrap(person); } }

        /// <summary>Every frame while the mod runs; dt is 0 while the game is paused.</summary>
        internal void Frame(float dt)
        {
            if (!person || def == null) return;
            if (!dressed)
            {
                if (born >= 0 && Time.frameCount > born) Dress();
                return;
            }
            if (pressed) { pressed = false; UseChosen(); }
            bool alive = Alive;
            if (dt > 0 && alive)
            {
                WatchHealth();
                FormDef f = def.Form(Form);
                if (def.Update != null || f != null && f.Update != null)
                {
                    DynValue time = DynValue.NewNumber(dt);
                    if (def.Update != null) def.Update.Call(Self, time);
                    if (f != null && f.Update != null && Form == f.Id) f.Update.Call(Self, time);
                }
                if (def != null && on.Count == 0 && Toggles.Length > 0) Resume();      // healed back to life
                for (int i = 0; i < on.Count && person && def != null; i++)
                    if (on[i].Update != null) on[i].Update.Call(Self, DynValue.NewNumber(dt));
                if (FightsAlone && person && def != null) Think();
            }
            if (arms != null) for (int i = 0; i < 2; i++) held[i] = arms[i] && arms[i].GripBehaviour && arms[i].GripBehaviour.isHolding;
        }

        /// <summary>One frame after Start: the body has all its parts now.</summary>
        private void Dress()
        {
            dressed = true;
            // The copy's strength is set right by Bodies, but a tint stays behind in the limbs.
            if (Worn) foreach (LimbBehaviour l in person.Limbs) if (l && !l.Frozen) l.Color = Color.white;
            Worn = true;
            if (def.Technique(Technique) == null) Technique = def.Techniques.Count > 0 ? def.Techniques[0].Id : "";
            string form = formWhenReady ?? Form;
            Form = "";
            formWhenReady = null;
            ApplyLook();
            arms = person.Limbs.Where(l => l && l.GripBehaviour).Take(2).ToArray();
            if (arms.Length < 2) arms = null;
            foreach (LimbBehaviour l in person.Limbs) if (l) LimbUse.On(l).Character = this;
            AddButtons();
            if (def.Spawn != null) def.Spawn.Call(Self);
            if (form.Length > 0 && def != null && def.Form(form) != null && person) SetForm(form);
            if (def != null && person && Alive) Resume();
        }

        // ------------------------------------------------------------------ switches

        internal bool IsOn(string id) { Known(id); foreach (ToggleDef t in on) if (t.Id == id) return true; return false; }
        [SkipSerialisation] internal IEnumerable<string> Switched { get { return on.Select(t => t.Id).ToArray(); } }

        private ToggleDef Known(string id)
        {
            ToggleDef t = def == null ? null : def.Toggle(id);
            if (t == null && def != null) throw new ScriptRuntimeException(def.Name + " has no toggle \"" + id + "\" (known: " + string.Join(", ", def.Toggles.Select(x => x.Id).ToArray()) + ")");
            return t;
        }

        internal bool SetToggle(string id, bool yes)
        {
            ToggleDef t = Known(id);
            if (t == null || !dressed || switching || yes && !Alive) return false;
            if (!yes && !Alive) Toggles = string.Join(",", Toggles.Split(',').Where(x => x != id).ToArray());     // it does not come back either
            if (on.Contains(t) == yes) return true;
            switching = true;
            try
            {
                if (yes) on.Add(t); else on.Remove(t);      // first, so that the function sees the new state
                Remember();
                Hook h = yes ? t.On : t.Off;
                if (h != null) h.Call(Self);
            }
            finally { switching = false; }
            return true;
        }
        private void Remember() { Toggles = string.Join(",", on.Select(t => t.Id).ToArray()); }

        /// <summary>After spawning, pasting or coming back to life.</summary>
        private void Resume()
        {
            string[] ids = Toggles.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            Toggles = "";
            foreach (string id in ids) if (def != null && person && def.Toggle(id) != null) SetToggle(id, true);
        }

        /// <summary>Puts on the skin, overlays and strength of the current form, or the character's own.</summary>
        private void ApplyLook() { ApplySkin(); ApplyOverlays(); ApplyStats(); }

        private void ApplySkin()
        {
            FormDef f = def.Form(Form);
            LookDef l = f != null && f.Skin ? (LookDef)f : def;
            if (!l.Skin && !ownSkin) return;
            ownSkin = l.Skin;
            Bodies.SetSkin(person, l.Skin, l.Scale);
        }

        private void ApplyOverlays()
        {
            FormDef f = def.Form(Form);
            foreach (string slot in worn.ToArray())
                if (!def.Overlays.ContainsKey(slot) && (f == null || !f.Overlays.ContainsKey(slot))) { Bodies.SetOverlay(items.Host, person, slot, null); worn.Remove(slot); }
            foreach (KeyValuePair<string, OverlaySpec> o in def.Overlays)
                if (f == null || !f.Overlays.ContainsKey(o.Key)) { Bodies.SetOverlay(items.Host, person, o.Key, o.Value); worn.Add(o.Key); }
            if (f != null) foreach (KeyValuePair<string, OverlaySpec> o in f.Overlays) { Bodies.SetOverlay(items.Host, person, o.Key, o.Value); worn.Add(o.Key); }
        }

        private void ApplyStats()
        {
            FormDef f = def.Form(Form);
            StatSet s = f != null ? f.Stats : def.Stats;
            healthBefore = null;            // the numbers jump now, which is not an injury
            Bodies.SetStats(person, s.Health, s.Strength, s.Regen, s.Speed, s.Armor);
        }

        private void WatchHealth()
        {
            if (def.Hurt == null) return;
            LimbBehaviour[] limbs = person.Limbs;
            bool first = healthBefore == null || healthBefore.Length != limbs.Length;
            if (first) { healthBefore = new float[limbs.Length]; fullBefore = new float[limbs.Length]; }
            LimbBehaviour worst = null;
            float most = 1f;                // percent of a limb; bleeding and the like stay below this in one frame
            for (int i = 0; i < limbs.Length; i++)
            {
                LimbBehaviour l = limbs[i];
                if (!l || l.PhysicalBehaviour.isDisintegrated) continue;
                float lost = (healthBefore[i] - l.Health) / Mathf.Max(0.01f, l.InitialHealth) * 100;
                bool same = Mathf.Approximately(fullBefore[i], l.InitialHealth);    // not if the scale itself was changed, as by guard() and stats()
                healthBefore[i] = l.Health; fullBefore[i] = l.InitialHealth;
                if (!first && same && lost >= most) { most = lost; worst = l; }
            }
            if (worst) def.Hurt.Call(Self, items.Host.Wrap(worst), DynValue.NewNumber(Mathf.Min(most, 1000)));
        }

        internal void Died()
        {
            if (!person || def == null || !dressed) return;
            if (def.Death != null) def.Death.Call(Self);
            if (!person || def == null || on.Count == 0) return;
            AllOff();                       // "Toggles" stays: they come back if the person is healed
        }
        private void AllOff()
        {
            switching = true;
            try
            {
                foreach (ToggleDef t in Enumerable.Reverse(on).ToArray())
                {
                    on.Remove(t);
                    if (t.Off != null && person) t.Off.Call(Self);
                }
            }
            finally { switching = false; }
        }

        /// <summary>The mod is being switched off: what is on the map goes on living as an ordinary person.</summary>
        internal void BecomeOrdinary()
        {
            if (person)
            {
                foreach (LimbBehaviour l in person.Limbs)
                {
                    if (!l) continue;
                    LimbUse u = l.GetComponent<LimbUse>();
                    if (u) u.Character = null;
                }
                RemoveButtons();
                if (dressed) { AllOff(); Bodies.Forget(person); }
                SerialiseInstructions s = GetComponent<SerialiseInstructions>();
                SpawnableAsset human = Catalogue.Vanilla("Human");
                if (s && human) s.OriginalSpawnableAsset = human;
                gameObject.name = "Human";
            }
            dressed = false;
            def = null; items = null;
            Destroy(this);
        }

        // ------------------------------------------------------------------ techniques and forms

        internal bool SetTechnique(string id)
        {
            if (def == null) return false;
            if (def.Technique(id) == null) throw new ScriptRuntimeException(def.Name + " has no technique \"" + id + "\" (known: " + string.Join(", ", def.Techniques.Select(t => t.Id).ToArray()) + ")");
            if (Technique == id) return true;
            Technique = id;
            if (dressed) AddButtons();
            return true;
        }

        internal bool Use(string id, Vector2 at)
        {
            if (def == null) return false;
            TechniqueDef t = def.Technique(id);
            if (t == null) throw new ScriptRuntimeException(def.Name + " has no technique \"" + id + "\" (known: " + string.Join(", ", def.Techniques.Select(x => x.Id).ToArray()) + ")");
            if (!dressed || !CanAct || Wait(t) > 0 || !Allowed(t)) return false;
            cooldowns[t.Id] = items.Clock + t.Cooldown;
            t.Use.Call(Self, DynValue.NewNumber(at.x), DynValue.NewNumber(at.y));
            return true;
        }

        private bool Allowed(TechniqueDef t)
        {
            if (t.Allowed == null) return true;
            DynValue r = t.Allowed.Call(Self);
            return r != null && r.ToScalar().CastToBool();
        }

        private double Wait(TechniqueDef t)
        {
            double until;
            return cooldowns.TryGetValue(t.Id, out until) ? until - items.Clock : 0;
        }

        private void UseChosen()
        {
            TechniqueDef t = def.Technique(Technique);
            if (t == null || !CanAct) return;
            if (!Last || !GameEvents.IsSelected(Last.person)) Last = this;      // F on an opponent does not hand the keys over to him
            double wait = Wait(t);
            if (!Allowed(t)) Caption.Show(person, t.Name + " is switched off", 0.8f);
            else if (wait <= 0) Use(t.Id, Pointer.World());
            else if (wait > 0.3) Caption.Show(person, t.Name + " in " + wait.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " s", 0.6f);
        }

        internal bool SetForm(string id)
        {
            if (def == null || changing) return false;
            FormDef to = id.Length == 0 ? null : def.Form(id), from = def.Form(Form);
            if (id.Length > 0 && to == null) throw new ScriptRuntimeException(def.Name + " has no form \"" + id + "\" (known: " + string.Join(", ", def.Forms.Select(f => f.Id).ToArray()) + ")");
            if (!dressed) { formWhenReady = id; return true; }
            if (to == from) return true;
            if (to != null && !Alive) return false;
            changing = true;
            try
            {
                Form = "";
                if (from != null)
                {
                    if (to == null) ApplyLook();
                    if (from.Leave != null) from.Leave.Call(Self);
                }
                if (to != null && person)
                {
                    Form = to.Id;
                    ApplyLook();
                    if (to.Enter != null) to.Enter.Call(Self);
                }
            }
            finally { changing = false; }
            if (person) AddButtons();
            return true;
        }

        /// <summary>F on a limb. Lua runs in the next frame, because the game is still going through the selected things.</summary>
        internal void Pressed(LimbBehaviour limb)
        {
            if (!dressed || pressFrame == Time.frameCount) return;
            GripBehaviour g = limb.GripBehaviour;
            if (g)
            {
                // F on a hand also picks up or drops something, and then it was meant for that
                if (g.isHolding) return;
                for (int i = 0; arms != null && i < 2; i++) if (arms[i] == limb && held[i]) return;
            }
            pressFrame = Time.frameCount;
            pressed = true;
        }
        /// <summary>This character got F in the last frame or so; a weapon in its hand then stays quiet.</summary>
        internal bool JustPressed { get { return pressFrame >= Time.frameCount - 1; } }

        // ------------------------------------------------------------------ keys

        internal static void PollKeys()
        {
            if (!Keys.Allowed || ModItems.All.Count == 0) return;
            bool use = InputSystem.Down("lua.technique.use"), next = InputSystem.Down("lua.technique.next"), form = InputSystem.Down("lua.form.next");
            if (!use && !next && !form) return;
            var chosen = new List<LuaCharacter>();
            if (SelectionController.Main != null)
                foreach (PhysicalBehaviour b in SelectionController.Main.SelectedObjects)
                {
                    LuaCharacter c = OfBody(b);
                    if (c && !chosen.Contains(c)) chosen.Add(c);
                }
            if (Last && Last.Alive && !chosen.Contains(Last)) { chosen.Clear(); chosen.Add(Last); }     // chosen with mod.active() after the selection
            if (chosen.Count == 0) { LuaCharacter c = Newest(null); if (c) chosen.Add(c); }
            foreach (LuaCharacter c in chosen)
            {
                if (!c.dressed || c.def == null) continue;
                Last = c;
                if (use) c.pressed = true;
                if (next) c.items.Later(() => { if (c) c.NextTechnique(); });
                if (form) c.items.Later(() => { if (c) c.NextForm(); });
            }
        }

        /// <summary>Whom the player means as long as nobody was selected: the newest living one, if possible no copy and nobody who fights alone.</summary>
        internal static LuaCharacter Newest(ModHost host)
        {
            LuaCharacter other = null;
            foreach (ModItems m in ModItems.All)
            {
                if (host != null && m.Host != host) continue;
                for (int i = m.People.Count - 1; i >= 0; i--)
                {
                    LuaCharacter c = m.People[i];
                    if (!c || !c.Alive) continue;
                    if (!c.FightsAlone && !c.IsClone(c.person)) return c;
                    if (!other) other = c;
                }
            }
            return other;
        }

        private void NextTechnique()
        {
            if (def == null || def.Techniques.Count == 0) return;
            int i = def.Techniques.FindIndex(t => t.Id == Technique), n = def.Techniques.Count;
            for (int k = 1; k <= n && def != null; k++)
            {
                TechniqueDef t = def.Techniques[(i + k) % n];
                if (!t.Extra && Allowed(t)) { Choose(t.Id); return; }
            }
            Caption.Show(person, "No technique is switched on", 1.2f);
        }
        private void Choose(string id)
        {
            if (def == null) return;
            SetTechnique(id);
            TechniqueDef t = def.Technique(Technique);
            if (t != null) Caption.Show(person, t.Name, 1.2f);
        }
        private void NextForm()
        {
            if (def == null) return;
            if (def.Forms.Count == 0) { Caption.Show(person, def.Name + " has no forms", 1.2f); return; }
            int i = def.Forms.FindIndex(f => f.Id == Form);     // normal, first, second ... normal
            Turn(i + 1 < def.Forms.Count ? def.Forms[i + 1].Id : "");
        }
        private void Turn(string id)
        {
            if (def == null || !SetForm(id) || !person) return;
            FormDef f = def.Form(Form);
            Caption.Show(person, f == null ? "Normal" : f.Name, 1.2f);
        }

        // ------------------------------------------------------------------ right-click menu

        private string Prefix { get { return "lua." + Character + "."; } }

        private void AddButtons()
        {
            RemoveButtons();
            if (def == null) return;
            foreach (LimbBehaviour l in person.Limbs)
            {
                if (!l || !l.PhysicalBehaviour || l.PhysicalBehaviour.isDisintegrated || !l.PhysicalBehaviour.ContextMenuOptions) continue;
                List<ContextMenuButton> list = l.PhysicalBehaviour.ContextMenuOptions.Buttons;
                foreach (ActionDef k in def.Actions)
                {
                    ActionDef one = k;
                    list.Add(Button(l, "a." + k.Id, k.Name, k.Description, null, () => one.Press.Call(Self)));
                }
                foreach (TechniqueDef t in def.Techniques)
                {
                    if (!t.Listed) continue;
                    string id = t.Id;
                    list.Add(Button(l, "t." + id, (Technique == id ? "> " : "") + "Technique: " + t.Name, t.Description, null, () => Choose(id)));
                }
                foreach (FormDef f in def.Forms)
                {
                    string id = f.Id;
                    list.Add(Button(l, "f." + id, (Form == id ? "> " : "") + "Form: " + f.Name, f.Description, null, () => Turn(id)));
                }
                if (def.Forms.Count > 0) list.Add(Button(l, "normal", "Back to normal", "Leave the form", () => Form.Length > 0, () => Turn("")));
                if (def.Ai) list.Add(Button(l, "alone", FightsAlone ? "Fight on its own: on" : "Fight on its own: off", "Attacks everybody near who is not on its side", null, ToggleAlone));
            }
        }

        private ContextMenuButton Button(LimbBehaviour limb, string id, string label, string description, Func<bool> condition, Action action)
        {
            id = Prefix + id;
            var b = new ContextMenuButton(
                () => { try { return this && dressed && limb && limb.NodeBehaviour && limb.NodeBehaviour.IsConnectedToRoot && Alive && (condition == null || condition()); } catch (Exception) { return false; } },
                id, label, description, () =>
                {
                    try
                    {
                        // once per click, although the game calls this for every selected limb
                        if (!this || !dressed || items == null || clickFrame == Time.frameCount && clicked == id) return;
                        clickFrame = Time.frameCount; clicked = id;
                        Last = this;
                        items.Later(() => { if (this && dressed) action(); });
                    }
                    catch (Exception e) { LogFile.Problem("the right-click menu", e); }
                });
            b.LabelWhenMultipleAreSelected = label;
            if (string.IsNullOrEmpty(description)) b.Description = label;
            return b;
        }

        private void RemoveButtons()
        {
            string prefix = Prefix;
            foreach (LimbBehaviour l in person.Limbs)
                if (l && l.PhysicalBehaviour && l.PhysicalBehaviour.ContextMenuOptions)
                    l.PhysicalBehaviour.ContextMenuOptions.Buttons.RemoveAll(b => b.Identity != null && b.Identity.StartsWith(prefix, StringComparison.Ordinal));
        }

        private void ToggleAlone() { SetAlone(!FightsAlone); }
        internal void SetAlone(bool yes)
        {
            if (FightsAlone == yes || def == null) return;
            FightsAlone = yes;
            if (!yes && walkUntil > 0 && person) { walkUntil = 0; person.DesiredWalkingDirection = 0; }
            if (!dressed) return;
            nextThought = items.Clock + 0.5;
            AddButtons();
        }

        // ------------------------------------------------------------------ fighting on its own

        private void Think()
        {
            double now = items.Clock;
            if (walkUntil > now)
            {
                if (enemy && enemy.IsHeadAlive && Mathf.Abs(Where(enemy).x - Where(person).x) > 1.5f) person.DesiredWalkingDirection = 2;   // forwards
                else { walkUntil = 0; person.DesiredWalkingDirection = 0; }
            }
            if (now < nextThought || !CanAct) return;
            nextThought = now + UnityEngine.Random.Range(1.5f, 3.5f);
            enemy = NearestEnemy(14);
            if (!enemy) return;
            Vector2 me = Where(person), there = Where(enemy);
            Do("face", there.x);
            if (Form.Length == 0 && def.Forms.Count > 0 && Health < 0.5f) { Turn(def.Forms[UnityEngine.Random.Range(0, def.Forms.Count)].Id); return; }
            float far = Vector2.Distance(me, there);
            if (far > 4)
            {
                if (UnityEngine.Random.value < 0.6f) walkUntil = now + 1.5;
                else Do("push", Mathf.Sign(there.x - me.x) * 4, 3.5f);
                if (far > 9) return;
            }
            int ready = 0;
            foreach (TechniqueDef t in def.Techniques) if (!t.Extra && Wait(t) <= 0 && Allowed(t)) ready++;
            if (ready == 0) return;
            int pick = UnityEngine.Random.Range(0, ready);
            foreach (TechniqueDef t in def.Techniques)
                if (!t.Extra && Wait(t) <= 0 && Allowed(t) && pick-- == 0) { Use(t.Id, there); return; }
        }

        private void Do(string method, float a, float b = float.NaN)        // one of the person's own Lua methods
        {
            DynValue f;
            if (!items.Host.Methods["person"].TryGetValue(method, out f) || !person) return;
            if (float.IsNaN(b)) items.Host.Call(f, Self, DynValue.NewNumber(a));
            else items.Host.Call(f, Self, DynValue.NewNumber(a), DynValue.NewNumber(b));
        }

        private float Health
        {
            get
            {
                float sum = 0;
                foreach (LimbBehaviour l in person.Limbs) if (l && !l.PhysicalBehaviour.isDisintegrated) sum += Mathf.Clamp01(l.Health / Mathf.Max(0.01f, l.InitialHealth));
                return sum / Mathf.Max(1, person.Limbs.Length);
            }
        }

        private static Vector2 Where(PersonBehaviour p) { return Bodies.Chest(p); }

        private PersonBehaviour NearestEnemy(float radius)
        {
            PersonBehaviour best = null;
            Vector2 me = Where(person);
            float nearest = radius * radius;
            List<LimbBehaviour> limbs = LimbBehaviourManager.Limbs;
            for (int i = 0; i < limbs.Count; i++)
            {
                LimbBehaviour l = limbs[i];
                if (!l || !l.HasBrain || l.PhysicalBehaviour.isDisintegrated) continue;     // one brain per person
                PersonBehaviour p = l.Person;
                if (!p || p == person) continue;
                float d = ((Vector2)l.transform.position - me).sqrMagnitude;
                if (d >= nearest || !p.IsHeadAlive || SameSide(p)) continue;
                nearest = d; best = p;
            }
            return best;
        }

        /// <summary>A copy made by a technique has data.clone = true, or data.owner = the person that made it.</summary>
        private bool SameSide(PersonBehaviour other)
        {
            PersonBehaviour a = Leader(person), b = Leader(other);
            if (a == b) return true;
            LuaCharacter c = Of(other);
            return c && c.Character == Character && (IsClone(person) || IsClone(other));
        }
        private Table Notes(PersonBehaviour p)
        {
            Handle h = Args.ToHandle(items.Host.Wrap(p));
            return h == null ? null : h.Data;
        }
        private bool IsClone(PersonBehaviour p) { Table t = Notes(p); return t != null && t.Get("clone").CastToBool(); }
        private PersonBehaviour Leader(PersonBehaviour p)
        {
            for (int i = 0; i < 4; i++)
            {
                Table t = Notes(p);
                Handle owner = t == null ? null : Args.ToHandle(t.Get("owner"));
                PersonBehaviour next = owner == null ? null : owner.Person;
                if (!next || next == p) break;
                p = next;
            }
            return p;
        }
    }

    /// <summary>Hears F on one limb. The game sends it to the limb that is clicked, not to the whole person.</summary>
    [SkipSerialisation]
    public sealed class LimbUse : MonoBehaviour
    {
        [NonSerialized] internal LuaCharacter Character;
        private LimbBehaviour limb;

        internal static LimbUse On(LimbBehaviour l)
        {
            LimbUse u = l.GetComponent<LimbUse>();
            if (!u) { u = l.gameObject.AddComponent<LimbUse>(); u.limb = l; }
            return u;
        }

        private void Use(ActivationPropagation activation)
        {
            try
            {
                if (!limb || limb.PhysicalBehaviour.isDisintegrated) return;
                if (limb.GripBehaviour && LuaWeapon.HandPressed(limb.GripBehaviour)) return;
                if (Character && limb.NodeBehaviour.IsConnectedToRoot) Character.Pressed(limb);
            }
            catch (Exception e) { LogFile.Problem("F on a limb", e); }
        }
    }

    /// <summary>A short text above a character, for the player's choices.</summary>
    internal sealed class Caption : MonoBehaviour
    {
        private static Caption only;
        private static TMP_FontAsset font;
        private TextMeshPro text;
        private PersonBehaviour person;
        private Vector3 place;
        private float end;

        public static void Show(PersonBehaviour p, string s, float seconds)
        {
            try
            {
                if (!p || !Global.main) return;
                if (!only)
                {
                    var g = new GameObject("Luaground caption");
                    only = g.AddComponent<Caption>();
                    only.text = g.AddComponent<TextMeshPro>();
                    if (!font) font = Resources.Load<TMP_FontAsset>("Fonts & Materials/VCR_OSD_MONO");
                    if (font) only.text.font = font;
                    only.text.alignment = TextAlignmentOptions.Center;
                    only.text.enableWordWrapping = false;
                    only.text.richText = false;
                    only.text.GetComponent<MeshRenderer>().sortingLayerName = "Top";
                }
                only.person = p;
                only.end = Time.unscaledTime + seconds;
                only.text.text = s;
                only.text.fontSize = Mathf.Clamp(Global.main.camera.orthographicSize * 0.35f, 1.5f, 12f);      // about equally large at every zoom
                only.LateUpdate();
                only.gameObject.SetActive(true);
            }
            catch (Exception e) { LogFile.Problem("a caption", e); }
        }

        private void LateUpdate()
        {
            try
            {
                float left = end - Time.unscaledTime;
                if (left <= 0) { gameObject.SetActive(false); return; }
                LimbBehaviour head = person && person.Limbs.Length > 0 ? person.Limbs[0] : null;
                if (head) place = head.transform.position + new Vector3(0, 0.55f + text.fontSize * 0.05f, 0);
                transform.position = place;
                text.alpha = Mathf.Clamp01(left * 4);
            }
            catch (Exception) { gameObject.SetActive(false); }
        }
    }
}
