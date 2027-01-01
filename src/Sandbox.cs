using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection.Emit;
using System.Text;
using MoonSharp.Interpreter;
using MoonSharp.Interpreter.Debugging;
using MoonSharp.Interpreter.Loaders;

namespace Luaground
{
    /// <summary>
    /// One mod's private Lua world. It has no file, network, process or .NET access: everything a mod
    /// can touch is a function that the loader puts in here on purpose. Main thread only.
    /// Once Dead is set the object must be thrown away, because its Lua state can no longer be trusted.
    /// </summary>
    public sealed class Sandbox : IDebugger
    {
        // Not an InterpreterException, so a mod's pcall cannot swallow it.
        private sealed class Stop : Exception { public Stop(string why) : base(why) { } }

        private const long LoadBudget = 40000000;   // Lua instructions while the mod is starting
        private const long CallBudget = 4000000;    // Lua instructions for one callback and all it sets off
        private const double LoadSeconds = 15, CallSeconds = 4;     // endless loops end earlier, at the number of instructions
        private const double SlowCall = 0.25, MaxStrain = 20;       // seconds: calls that are always slow add up
        private const long MaxMemory = 400L * 1024 * 1024;          // more than this in one call is a mistake
        private const int MaxStack = 300 * 1024;    // bytes of the real stack; the game has 1 MB, and is gone when that is full
        private const int MaxNesting = 16;          // game -> Lua -> game -> Lua ... and sort/gsub callbacks
        private const int MaxFileBytes = 2 * 1024 * 1024;
        private const int MaxString = 1 << 20;
        private const int MaxErrors = 500;
        private const int MaxUnpack = 100000;
        private const double MaxSearch = 100000;    // length of a text x length of the pattern; ten times as much without special characters

        public readonly Script Script;
        public readonly string Root;
        public Action<string> Log = delegate { };
        /// <summary>Called once if the mod has to be switched off. Must not run Lua.</summary>
        public Action<string> OnKilled = delegate { };
        public string Dead { get; private set; }

        private readonly DynValue runner;
        private readonly Dictionary<string, DynValue> modules = new Dictionary<string, DynValue>(StringComparer.Ordinal);
        private readonly HashSet<string> loading = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> seen = new Dictionary<string, int>();
        private readonly Stopwatch clock = new Stopwatch();
        private bool starting;
        private long used;
        private int nesting, errors, calls;
        private long memory, top;
        private double strain;

        private sealed class NoFiles : ScriptLoaderBase
        {
            public override bool ScriptFileExists(string name) { return false; }
            public override object LoadFile(string file, Table globals) { throw new ScriptRuntimeException("Lua mods cannot open files"); }
        }

        public Sandbox(string root)
        {
            Root = Path.GetFullPath(root);
            // Coroutines are left out on purpose: each one costs about 2 MB. Use mod.after / mod.every instead.
            Script = new Script(CoreModules.Preset_HardSandbox | CoreModules.ErrorHandling | CoreModules.Metatables | CoreModules.OS_Time);
            Script.Options.ScriptLoader = new NoFiles();
            Script.Options.DebugPrint = s => Log(s);
            Script.Options.DebugInput = s => null;
            Script.Options.Stdin = Script.Options.Stdout = Script.Options.Stderr = Stream.Null;

            Table g = Script.Globals;
            g.Remove("package");
            g.Remove("collectgarbage");
            Table str = g.Get("string").Table;
            str.Remove("dump");
            foreach (string library in new[] { "string", "table", "math", "bit32", "os" }) Guard(g.Get(library).Table);
            Guard(g);
            CallbackFunction format = str.Get("format").Callback;
            Add(str, "rep", a =>
            {
                string s = a.AsType(0, "rep", DataType.String).String;
                double n = a.AsType(1, "rep", DataType.Number).Number;
                string sep = a.Count > 2 && a[2].Type == DataType.String ? a[2].String : "";
                if (!(n >= 1)) return DynValue.NewString("");
                if (((double)s.Length + sep.Length + 1) * n > MaxString) throw new ScriptRuntimeException("string.rep: result is too long");
                var sb = new StringBuilder();
                for (int i = 0; i < (int)n; i++) { if (i > 0) sb.Append(sep); sb.Append(s); }
                return DynValue.NewString(sb.ToString());
            });
            str["format"] = DynValue.NewCallback((c, a) =>
            {
                int run = 0;
                foreach (char ch in a.AsType(0, "format", DataType.String).String)
                    if ((run = ch >= '0' && ch <= '9' ? run + 1 : 0) > 3) throw new ScriptRuntimeException("string.format: width is too large");
                return format.ClrCallback(c, a);
            }, "format");
            Nest(g.Get("table").Table, "sort");
            Nest(str, "gsub");
            Add(g, "require", a => Require(a.AsType(0, "require", DataType.String).String));

            // Errors caught inside Lua are unwound cleanly; errors that reach C# would leak stack slots for ever.
            runner = Script.DoString("local p = pcall return function(f, ...) return p(f, ...) end", null, "loader");
            // the built-in xpcall calls itself until the game crashes if its error handler has an error
            g["xpcall"] = Script.DoString("local p = pcall return function(f, h, ...) local function done(ok, ...) if ok then return true, ... end local _, m = p(h, (...)) return false, m end return done(p(f, ...)) end", null, "loader");
            Script.AttachDebugger(this);
        }

        // ------------------------------------------------------------------ calling in and out

        /// <summary>Puts a game function into a table. Every one goes through here: a raw .NET exception would corrupt the Lua stack.</summary>
        public void Add(Table t, string name, Func<CallbackArguments, DynValue> f) { t[name] = Function(name, f); }

        public DynValue Function(string name, Func<CallbackArguments, DynValue> f)
        {
            return DynValue.NewCallback((c, a) =>
            {
                if (Dead != null) throw new Stop(Dead);
                try { DynValue r = f(a) ?? DynValue.Nil; Tock(); return r; }
                catch (Stop) { throw; }
                catch (StackOverflowException) { throw; }
                catch (InterpreterException) { throw; }
                catch (Exception e)
                {
                    Log("problem inside " + name + ": " + e);
                    throw new ScriptRuntimeException(name + ": " + e.Message);
                }
            }, name);
        }

        /// <summary>Library functions get the same care: errors of .NET become Lua errors, and nothing may run for minutes inside one instruction.</summary>
        private void Guard(Table t)
        {
            foreach (TablePair p in new List<TablePair>(t.Pairs))
            {
                if (p.Value.Type != DataType.ClrFunction) continue;
                string name = p.Key.String;
                CallbackFunction f = p.Value.Callback;
                bool search = name == "find" || name == "match" || name == "gmatch" || name == "gsub";
                bool list = name == "unpack" || name == "insert" || name == "remove" || name == "concat" || name == "sort";
                t[name] = DynValue.NewCallback((c, a) =>
                {
                    if (search) CheckSearch(name, a); else if (list) CheckList(name, a); else if (name == "setmetatable") CheckMeta(a);
                    CheckStack();       // __tostring = tostring comes back here for ever, without one Lua instruction
                    try { DynValue r = f.ClrCallback(c, a); Tock(); return r; }
                    catch (Exception e) when (!(e is InterpreterException || e is Stop || e is IndexOutOfRangeException || e is OutOfMemoryException || e is StackOverflowException))
                    {
                        throw new ScriptRuntimeException(name + ": " + e.Message);
                    }
                }, name);
            }
        }
        private static void CheckSearch(string name, CallbackArguments a)
        {
            if (a.Count < 2 || a[0].Type != DataType.String || a[1].Type != DataType.String) return;
            string text = a[0].String, pattern = a[1].String;
            bool plain = name == "find" && a.Count > 3 && a[3].CastToBool();
            if ((double)text.Length * pattern.Length > (plain ? MaxSearch * 10 : MaxSearch) || text.Length > 2000 && pattern.Contains("%b"))
                throw new ScriptRuntimeException("string." + name + ": the text is too long for this pattern");
        }
        private static void CheckList(string name, CallbackArguments a)
        {
            if (a.Count < 1 || a[0].Type != DataType.Table) return;
            Table t = a[0].Table;
            if (t.MetaTable != null && t.MetaTable.RawGet("__len") != null) throw new ScriptRuntimeException("table." + name + " does not work with __len");
            if (name != "unpack") return;
            double from = a.Count > 1 && a[1].Type == DataType.Number ? a[1].Number : 1, to = a.Count > 2 && a[2].Type == DataType.Number ? a[2].Number : t.Length;
            if (!(to - from < MaxUnpack)) throw new ScriptRuntimeException("unpack: too many values");
        }
        private static void CheckMeta(CallbackArguments a)
        {
            DynValue call = a.Count > 1 && a[1].Type == DataType.Table ? a[1].Table.RawGet("__call") : null;
            if (call != null && call.IsNotNil() && call.Type != DataType.Function && call.Type != DataType.ClrFunction)
                throw new ScriptRuntimeException("setmetatable: __call must be a function");
        }

        private void Nest(Table t, string name)     // library functions that call Lua back use the real stack
        {
            CallbackFunction f = t.Get(name).Callback;
            t[name] = DynValue.NewCallback((c, a) => { Enter(); try { return f.ClrCallback(c, a); } finally { nesting--; } }, name);
        }

        private void Enter()
        {
            if (nesting >= MaxNesting) throw new ScriptRuntimeException("too many callbacks inside each other");
            nesting++;
        }

        /// <summary>Calls a Lua function with a hard limit on time. Returns null if it failed (already logged).</summary>
        public DynValue Call(DynValue f, params DynValue[] args)
        {
            string error;
            DynValue r = Invoke(f, args, out error);
            if (error != null) Report(error);
            return r;
        }

        private DynValue Invoke(DynValue f, DynValue[] args, out string error)
        {
            error = null;
            if (Dead != null || f == null || f.IsNil()) return null;
            if (nesting == 0) { used = 0; memory = GC.GetTotalMemory(false); top = Here(); clock.Restart(); }
            try { Enter(); }
            catch (ScriptRuntimeException e) { error = e.Message; return null; }
            try
            {
                var all = new DynValue[args.Length + 1];
                all[0] = f;
                args.CopyTo(all, 1);
                DynValue r = Script.Call(runner, all);
                DynValue[] t = r.Type == DataType.Tuple ? r.Tuple : new[] { r };
                if (!t[0].CastToBool()) { error = t.Length > 1 ? t[1].ToPrintString() : "unknown error"; return null; }
                if (t.Length == 1) return DynValue.Nil;
                if (t.Length == 2) return t[1];
                var rest = new DynValue[t.Length - 1];
                Array.Copy(t, 1, rest, 0, rest.Length);
                return DynValue.NewTuple(rest);
            }
            catch (Stop e) { Kill(e.Message); if (nesting > 1) throw; }          // let the outermost call unwind too
            catch (InterpreterException e) { error = e.DecoratedMessage ?? e.Message; }
            catch (Exception e)
            {
                Kill(e is IndexOutOfRangeException || e is StackOverflowException ? "a function keeps calling itself without end" : e is OutOfMemoryException ? TooMuch : e.ToString());
                if (nesting > 1) throw new Stop(Dead);
            }
            finally { if (--nesting == 0 && !starting) Strain(clock.Elapsed.TotalSeconds); }
            return null;
        }

        /// <summary>A mod that needs a quarter of a second in every frame never hits the limit for one call, but nobody can play with it.</summary>
        private void Strain(double seconds)
        {
            if (seconds < SlowCall) { if (strain > 0) strain -= 0.001; }
            else if ((strain += seconds) > MaxStrain) Kill("it was too slow for a long time");
        }

        /// <summary>Runs main.lua. Returns false if it failed; the reason has been logged.</summary>
        public bool Start()
        {
            starting = true;
            try { Require("main"); return Dead == null; }
            catch (Stop) { return false; }
            catch (Exception e) { Report(e.Message); return false; }
            finally { starting = false; }
        }

        public void Kill(string why)
        {
            if (Dead != null) return;
            Dead = why ?? "stopped";
            Log("switched off: " + Dead);
            OnKilled(Dead);
        }

        private void Report(string msg)
        {
            if (Dead != null) return;
            int n;
            seen.TryGetValue(msg, out n);
            if (seen.Count > 200) seen.Clear();
            seen[msg] = ++n;
            if (n <= 3) Log("error: " + msg + (n == 3 ? "  (not repeating this one again)" : ""));
            if (++errors >= MaxErrors) Kill("too many errors, last one: " + msg);
        }

        // ------------------------------------------------------------------ files

        /// <summary>Turns "art/hero.png" into a full path, refusing anything outside the mod's own folder.</summary>
        public string Resolve(string relative)
        {
            if (string.IsNullOrEmpty(relative) || relative.Length > 200) throw new ScriptRuntimeException("bad file name");
            foreach (char ch in relative)
                if (!(ch < 128 && char.IsLetterOrDigit(ch) || ch == '/' || ch == '_' || ch == '-' || ch == '.' || ch == ' '))
                    throw new ScriptRuntimeException("file names may only use letters, numbers, spaces and / _ - . : " + relative);
            string full = Path.GetFullPath(Path.Combine(Root, relative));
            string prefix = Root.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            if (relative.Contains("..") || relative[0] == '/' || !full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                throw new ScriptRuntimeException("a mod can only use files in its own folder: " + relative);
            for (var d = new DirectoryInfo(Path.GetDirectoryName(full)); d != null && d.FullName.Length >= prefix.Length - 1; d = d.Parent)
                if (d.Exists && (d.Attributes & FileAttributes.ReparsePoint) != 0) throw new ScriptRuntimeException("linked folders are not allowed: " + relative);
            if (File.Exists(full) && (File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0) throw new ScriptRuntimeException("linked files are not allowed: " + relative);
            return full;
        }

        private DynValue Require(string name)
        {
            DynValue done;
            if (modules.TryGetValue(name, out done)) return done;
            if (name.EndsWith(".lua", StringComparison.OrdinalIgnoreCase)) throw new ScriptRuntimeException("require takes the name without .lua: " + name);
            if (!loading.Add(name)) throw new ScriptRuntimeException("these files require each other in a circle: " + name);
            try
            {
                var fi = new FileInfo(Resolve(name.Replace('.', '/') + ".lua"));
                if (!fi.Exists) throw new ScriptRuntimeException("no such file: " + name + ".lua");
                if (fi.Length > MaxFileBytes) throw new ScriptRuntimeException("file is too large: " + name + ".lua");
                DynValue chunk;
                // pcall only understands runtime errors, so a typo in a file is passed on as one
                try { chunk = Script.LoadString(File.ReadAllText(fi.FullName), null, name + ".lua"); }
                catch (SyntaxErrorException e) { throw new ScriptRuntimeException(e.DecoratedMessage ?? e.Message); }
                string error;
                DynValue r = Invoke(chunk, new DynValue[0], out error);
                if (Dead != null) throw new Stop(Dead);
                if (error != null || r == null) throw new ScriptRuntimeException(error ?? "could not load " + name + ".lua");
                if (r.Type == DataType.Tuple) r = r.Tuple.Length > 0 ? r.Tuple[0] : DynValue.Nil;
                if (r.IsNil() || r.Type == DataType.Void) r = DynValue.True;
                modules[name] = r;
                return r;
            }
            finally { loading.Remove(name); }
        }

        // ------------------------------------------------------------------ the time limit
        // MoonSharp asks this before every instruction, also inside sort, gsub and error handlers.

        bool IDebugger.IsPauseRequested()
        {
            if (Dead != null) throw new Stop(Dead);
            if (++used > (starting ? LoadBudget : CallBudget) ||
                (used & 4095) == 0 && clock.Elapsed.TotalSeconds > (starting ? LoadSeconds : CallSeconds))
                throw new Stop(TooLong);
            if ((used & 7) == 0 && GC.GetTotalMemory(false) - memory > MaxMemory && GC.GetTotalMemory(true) - memory > MaxMemory) throw new Stop(TooMuch);
            if ((used & 63) == 0) CheckStack();
            return false;
        }
        private const string TooLong = "a script ran for too long (endless loop?)", TooMuch = "a script used too much memory";

        // Lua that is called back by a library function uses the real stack. .NET has a question for the room that is left,
        // but in the version of this game the answer is always yes, so the address of a local variable tells.
        private void CheckStack() { if (top - Here() > MaxStack) throw new Stop("functions keep calling each other without end"); }
        private static readonly Func<long> Here = MakeHere();
        private static Func<long> MakeHere()
        {
            try
            {
                var m = new DynamicMethod("here", typeof(long), Type.EmptyTypes, typeof(Sandbox).Module, true);
                ILGenerator il = m.GetILGenerator();
                il.DeclareLocal(typeof(int));
                il.Emit(OpCodes.Ldloca_S, (byte)0);
                il.Emit(OpCodes.Conv_U8);
                il.Emit(OpCodes.Ret);
                var f = (Func<long>)m.CreateDelegate(typeof(Func<long>));
                f();
                return f;
            }
            catch (Exception) { return () => 0; }       // then only this one check is missing
        }
        private void Tock()     // a few instructions can start a lot of work in the library or the game
        {
            if ((++calls & 7) == 0 && nesting > 0 && clock.Elapsed.TotalSeconds > (starting ? LoadSeconds : CallSeconds)) throw new Stop(TooLong);
        }
        DebuggerCaps IDebugger.GetDebuggerCaps() { return 0; }
        DebuggerAction IDebugger.GetAction(int ip, SourceRef s) { return new DebuggerAction { Action = DebuggerAction.ActionType.Run }; }
        bool IDebugger.SignalRuntimeException(ScriptRuntimeException e) { return false; }
        void IDebugger.SetDebugService(DebugService d) { }
        void IDebugger.SetSourceCode(SourceCode c) { }
        void IDebugger.SetByteCode(string[] b) { }
        void IDebugger.SignalExecutionEnded() { }
        void IDebugger.Update(WatchType w, IEnumerable<WatchItem> i) { }
        List<DynamicExpression> IDebugger.GetWatchItems() { return new List<DynamicExpression>(); }
        void IDebugger.RefreshBreakpoints(IEnumerable<SourceRef> r) { }
    }
}
