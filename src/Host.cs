using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using MoonSharp.Interpreter;
using MoonSharp.Interpreter.Interop;
using UnityEngine;

namespace Luaground
{
    /// <summary>
    /// Something in the game that Lua may hold on to. Lua never sees the Unity object itself.
    /// Kinds: "person", "limb", "object", "fx", "sound".
    /// </summary>
    public sealed class Handle
    {
        public readonly ModHost Host;
        public readonly string Kind;
        public readonly object Target;      // PersonBehaviour / PhysicalBehaviour / an effect or voice class of the loader
        public readonly DynValue Value;     // the same Lua value every time, so == works in Lua
        public Vector2 LastPosition;        // pos() keeps answering after the thing is gone
        private Table data;

        internal Handle(ModHost host, string kind, object target)
        {
            Host = host; Kind = kind; Target = target;
            Value = UserData.Create(this, HandleDescriptor.Instance);
        }

        /// <summary>handle.data: a free table for the mod's own notes about this thing.</summary>
        public Table Data { get { return data ?? (data = new Table(Host.Box.Script)); } }

        /// <summary>The person, or null if it is gone or this is something else. A limb answers with its owner.</summary>
        public PersonBehaviour Person
        {
            get
            {
                var p = Target as PersonBehaviour;
                if (p) return p;
                var l = Limb;
                return l && l.Person ? l.Person : null;
            }
        }
        /// <summary>The physical thing, or null if destroyed or disintegrated (the game only deactivates those).</summary>
        public PhysicalBehaviour Body { get { var b = Target as PhysicalBehaviour; return b && !b.isDisintegrated ? b : null; } }
        public LimbBehaviour Limb { get { var b = Body; return b ? b.GetComponent<LimbBehaviour>() : null; } }
    }

    /// <summary>Makes handle:method(...) and handle.data work, and nothing else.</summary>
    public sealed class HandleDescriptor : IUserDataDescriptor
    {
        public static readonly HandleDescriptor Instance = new HandleDescriptor();
        public string Name { get { return "handle"; } }
        public Type Type { get { return typeof(Handle); } }
        public string AsString(object obj) { return ((Handle)obj).Kind; }
        public DynValue MetaIndex(Script script, object obj, string metaname) { return null; }
        public bool IsTypeCompatible(Type type, object obj) { return type.IsInstanceOfType(obj); }
        public bool SetIndex(Script script, object obj, DynValue index, DynValue value, bool isDirectIndexing)
        {
            throw new ScriptRuntimeException("store your own values in .data, for example x.data.name = value");
        }
        public DynValue Index(Script script, object obj, DynValue index, bool isDirectIndexing)
        {
            var h = (Handle)obj;
            string key = index.Type == DataType.String ? index.String : "?";
            if (key == "data") return DynValue.NewTable(h.Data);
            if (key == "kind") return DynValue.NewString(h.Kind);
            DynValue m;
            if (h.Host.Methods[h.Kind].TryGetValue(key, out m)) return m;
            throw new ScriptRuntimeException("a " + h.Kind + " has no '" + key + "'");
        }
    }

    /// <summary>Everything that belongs to one running mod. Stop() undoes all of it.</summary>
    public sealed class ModHost
    {
        public static readonly List<ModHost> Running = new List<ModHost>();

        public readonly string Id, Name, Root;
        public readonly Sandbox Box;
        /// <summary>handle kind -> method name -> function</summary>
        public readonly Dictionary<string, Dictionary<string, DynValue>> Methods = new Dictionary<string, Dictionary<string, DynValue>>();
        private readonly Dictionary<object, Handle> handles = new Dictionary<object, Handle>(new ByReference());
        private readonly Action<string> log;
        private float nextSweep;

        /// <summary>dt is game time; 0 while paused. Frame runs every frame, Step every physics step.</summary>
        public event Action<float> Frame { add { frames = With(frames, value); } remove { frames = Without(frames, value); } }
        public event Action<float> Step { add { steps = With(steps, value); } remove { steps = Without(steps, value); } }
        private static readonly Action<float>[] nobody = new Action<float>[0];
        private Action<float>[] frames = nobody, steps = nobody;    // plain lists, because asking an event for its listeners costs memory every frame
        /// <summary>The map was loaded or cleared: throw away everything that lives in the scene.</summary>
        public event Action MapChanged;
        /// <summary>The mod is being switched off: undo everything.</summary>
        public event Action Stopped;
        public bool IsStopped { get; private set; }
        /// <summary>mod.tuning: the player's taste. Factors of particles, screen shake and damage, and whether fighters shout.</summary>
        public float Effects = 1, Shake = 1, Damage = 1;
        public bool Shouts = true;

        private sealed class ByReference : IEqualityComparer<object>
        {
            bool IEqualityComparer<object>.Equals(object a, object b) { return ReferenceEquals(a, b); }
            int IEqualityComparer<object>.GetHashCode(object o) { return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o); }
        }

        public ModHost(string id, string name, string root, Action<string> log)
        {
            Id = id; Name = name; this.log = log;
            Box = new Sandbox(root);
            Root = Box.Root;
            Box.Log = Log;
            foreach (string k in new[] { "person", "limb", "object", "fx", "sound" }) Methods[k] = new Dictionary<string, DynValue>();
        }

        public void Log(string text) { log(text); }

        /// <summary>Adds a method to one or more handle kinds, e.g. Method("limb object", "pos", a => ...). a[0] is the handle itself.</summary>
        public void Method(string kinds, string name, Func<Handle, CallbackArguments, DynValue> f)
        {
            foreach (string kind in kinds.Split(' '))
            {
                string k = kind;
                Methods[k][name] = Box.Function(name, a =>
                {
                    Handle h = Args.ToHandle(a.Count > 0 ? a[0] : null);
                    if (h == null || h.Kind != k) throw new ScriptRuntimeException("call it with a colon: " + k + ":" + name + "(...)");
                    return f(h, a);
                });
            }
        }

        /// <summary>The Lua value for a game object; nil for null. Limbs become "limb", other bodies "object".</summary>
        public DynValue Wrap(object target, string kind = null)
        {
            var u = target as UnityEngine.Object;
            if (target == null || target is UnityEngine.Object && !u) return DynValue.Nil;
            var limb = target as LimbBehaviour;
            if (limb) target = limb.PhysicalBehaviour;
            Handle h;
            if (!handles.TryGetValue(target, out h))
            {
                if (kind == null)
                {
                    var b = target as PhysicalBehaviour;
                    if (target is PersonBehaviour) kind = "person";
                    else if (b) kind = b.GetComponent<LimbBehaviour>() ? "limb" : "object";
                    else throw new InvalidOperationException("no handle kind for " + target.GetType().Name);
                }
                handles[target] = h = new Handle(this, kind, target);
            }
            return h.Value;
        }

        public DynValue Call(DynValue f, params DynValue[] args) { return IsStopped ? null : Box.Call(f, args); }

        public DynValue List(List<DynValue> items)
        {
            var t = new Table(Box.Script);
            for (int i = 0; i < items.Count; i++) t[i + 1] = items[i];
            return DynValue.NewTable(t);
        }

        public static DynValue XY(Vector2 v) { return DynValue.NewTuple(DynValue.NewNumber(v.x), DynValue.NewNumber(v.y)); }

        // The driver calls these. Each listener is guarded, so one failure never stops the game or the other listeners.
        internal void RunFrame(float dt)
        {
            Guard(frames, dt);
            if (Time.unscaledTime > nextSweep) { nextSweep = Time.unscaledTime + 10f; Sweep(); }
        }
        internal void RunStep(float dt) { Guard(steps, dt); }
        internal void RunMapChanged() { GuardAll(MapChanged); Sweep(); }

        private static Action<float>[] With(Action<float>[] list, Action<float> f) { return new List<Action<float>>(list) { f }.ToArray(); }
        private static Action<float>[] Without(Action<float>[] list, Action<float> f) { var l = new List<Action<float>>(list); l.Remove(f); return l.ToArray(); }

        private void Guard(Action<float>[] list, float dt)
        {
            foreach (Action<float> f in list) try { f(dt); } catch (Exception x) { Log("problem in the loader: " + x); }
        }
        private void GuardAll(Action e)
        {
            if (e == null) return;
            foreach (Action f in e.GetInvocationList()) try { f(); } catch (Exception x) { Log("problem in the loader: " + x); }
        }

        private void Sweep()    // forget handles of destroyed objects
        {
            var gone = new List<object>();
            foreach (var kv in handles)
            {
                var u = kv.Key as UnityEngine.Object;
                var g = kv.Key as IGone;
                if (kv.Key is UnityEngine.Object && !u || g != null && g.Gone) gone.Add(kv.Key);
            }
            foreach (object o in gone) handles.Remove(o);
        }

        public void Stop()
        {
            if (IsStopped) return;
            GuardAll(Stopped);
            IsStopped = true;
            Running.Remove(this);
            frames = steps = nobody; MapChanged = null; Stopped = null;
            handles.Clear();
        }
    }

    /// <summary>Effects and voices report when they are finished, so that their handles can be dropped.</summary>
    public interface IGone { bool Gone { get; } }

    /// <summary>Reading values that come from Lua: always checked, clamped and never NaN.</summary>
    public static class Args
    {
        public const float FarAway = 20000f;

        public static Handle ToHandle(DynValue v) { return v != null && v.Type == DataType.UserData ? v.UserData.Object as Handle : null; }

        /// <summary>An optional { name = value } argument. Any name that is not in the list is reported, which catches typing mistakes.</summary>
        public static Table Options(CallbackArguments a, int i, string what, params string[] allowed)
        {
            DynValue v = a.Count > i ? a[i] : DynValue.Nil;
            if (v.IsNil() || v.Type == DataType.Void) return null;
            if (v.Type != DataType.Table) throw new ScriptRuntimeException(what + ": argument " + (i + 1) + " must be a { name = value } table");
            Only(v.Table, what, allowed);
            return v.Table;
        }
        public static void Only(Table t, string what, params string[] allowed)
        {
            foreach (TablePair p in t.Pairs)
                if (p.Key.Type != DataType.String || Array.IndexOf(allowed, p.Key.String) < 0)
                    throw new ScriptRuntimeException(what + ": unknown option '" + p.Key.ToPrintString() + "' (known: " + string.Join(", ", allowed) + ")");
        }

        private static float Check(DynValue v, string what, float min, float max)
        {
            if (v.Type != DataType.Number) throw new ScriptRuntimeException(what + " must be a number, not " + v.Type.ToString().ToLowerInvariant());
            if (double.IsNaN(v.Number)) throw new ScriptRuntimeException(what + " is not a valid number (0/0?)");
            return (float)Math.Max(min, Math.Min(max, v.Number));
        }
        public static float Num(CallbackArguments a, int i, string what, float min = -FarAway, float max = FarAway)
        {
            return Check(a.Count > i ? a[i] : DynValue.Nil, what, min, max);
        }
        public static float Num(CallbackArguments a, int i, string what, float def, float min, float max)
        {
            return a.Count <= i || a[i].IsNil() ? def : Check(a[i], what, min, max);
        }
        public static float Num(Table t, string key, float def, float min, float max)
        {
            DynValue v = t == null ? DynValue.Nil : t.Get(key);
            return v.IsNil() ? def : Check(v, key, min, max);
        }
        /// <summary>A number that has to be there.</summary>
        public static float Need(Table t, string key, float min = -FarAway, float max = FarAway)
        {
            return Check(t == null ? DynValue.Nil : t.Get(key), key, min, max);
        }
        public static Vector2 Point(CallbackArguments a, int i) { return new Vector2(Num(a, i, "x"), Num(a, i + 1, "y")); }

        public static bool Flag(Table t, string key, bool def)
        {
            DynValue v = t == null ? DynValue.Nil : t.Get(key);
            return v.IsNil() ? def : v.CastToBool();
        }
        public static bool Flag(CallbackArguments a, int i, bool def) { return a.Count <= i || a[i].IsNil() ? def : a[i].CastToBool(); }

        public static string Text(Table t, string key, string def, int maxLength = 400)
        {
            DynValue v = t == null ? DynValue.Nil : t.Get(key);
            if (v.IsNil()) return def;
            if (v.Type != DataType.String) throw new ScriptRuntimeException(key + " must be a text");
            return v.String.Length > maxLength ? v.String.Substring(0, maxLength) : v.String;
        }
        public static string Text(CallbackArguments a, int i, string what, int maxLength = 400)
        {
            DynValue v = a.Count > i ? a[i] : DynValue.Nil;
            if (v.Type != DataType.String) throw new ScriptRuntimeException(what + " must be a text");
            return v.String.Length > maxLength ? v.String.Substring(0, maxLength) : v.String;
        }

        /// <summary>A Lua function, or null if it is missing.</summary>
        public static DynValue Func(Table t, string key)
        {
            DynValue v = t == null ? DynValue.Nil : t.Get(key);
            if (v.IsNil()) return null;
            if (v.Type != DataType.Function && v.Type != DataType.ClrFunction) throw new ScriptRuntimeException(key + " must be a function");
            return v;
        }
        public static DynValue Func(CallbackArguments a, int i, string what)
        {
            DynValue v = a.Count > i ? a[i] : DynValue.Nil;
            if (v.Type != DataType.Function && v.Type != DataType.ClrFunction) throw new ScriptRuntimeException(what + " must be a function");
            return v;
        }

        public static Handle Thing(Table t, string key)
        {
            DynValue v = t == null ? DynValue.Nil : t.Get(key);
            if (v.IsNil()) return null;
            Handle h = ToHandle(v);
            if (h == null) throw new ScriptRuntimeException(key + " must be a person, limb or object");
            return h;
        }

        /// <summary>"#rrggbb" or "#rrggbbaa".</summary>
        public static Color Color(Table t, string key, string def) { return ParseColor(Text(t, key, def), key); }
        public static Color ParseColor(string s, string what)
        {
            uint v;
            if (s == null || s.Length != 7 && s.Length != 9 || s[0] != '#' || !uint.TryParse(s.Substring(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out v))
                throw new ScriptRuntimeException(what + " must look like \"#ffcc33\"");
            if (s.Length == 7) v = v << 8 | 255;
            return new Color32((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
        }
    }
}
