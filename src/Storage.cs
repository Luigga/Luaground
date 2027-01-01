using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using MoonSharp.Interpreter;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Luaground
{
    /// <summary>mod.save and mod.load: a few plain values per mod that outlive the game, in ./Luaground/data/(mod id).json.</summary>
    public static class Storage
    {
        private const int MaxNames = 200, MaxNameLength = 80, MaxBytes = 32 * 1024, Overhead = 256;
        private const float Pause = 2f;             // seconds between two writes

        /// <summary>Everything that is kept for one mod.</summary>
        internal sealed class Box
        {
            private readonly ModHost host;
            private readonly string path;
            private readonly Dictionary<string, DynValue> values = new Dictionary<string, DynValue>(StringComparer.Ordinal);
            private int size = Overhead;
            private bool unsaved;
            private float nextWrite;
            private int failures;

            /// <summary>Where the player left the mod's window: its middle as a part of the screen.</summary>
            public Vector2? Window { get; private set; }

            public Box(ModHost host, string path)
            {
                this.host = host; this.path = path;
                try { Read(); }
                catch (Exception e)
                {
                    values.Clear(); size = Overhead; Window = null;
                    host.Log("error: the saved values could not be read, starting without them: " + e.Message);
                    try { if (File.Exists(path)) File.Copy(path, path + ".broken", true); } catch (Exception) { }
                }
            }

            public DynValue Get(string name) { DynValue v; return values.TryGetValue(name, out v) ? v : null; }

            public void Set(string name, DynValue v)
            {
                DynValue old;
                bool known = values.TryGetValue(name, out old);
                if (v.IsNil())
                {
                    if (!known) return;
                    values.Remove(name);
                    size -= SizeOf(name, old);
                    unsaved = true;
                    return;
                }
                if (known && old.Equals(v)) return;
                if (!known && values.Count >= MaxNames) throw new ScriptRuntimeException("mod.save: at most " + MaxNames + " names");
                int now = size + SizeOf(name, v) - (known ? SizeOf(name, old) : 0);
                if (now > MaxBytes) throw new ScriptRuntimeException("mod.save: at most " + MaxBytes / 1024 + " KB for all values together");
                values[name] = v;
                size = now;
                unsaved = true;
            }

            public void SetWindow(Vector2 middle)
            {
                if (float.IsNaN(middle.x) || float.IsNaN(middle.y) || Window == middle) return;
                Window = middle;
                unsaved = true;
            }

            private static int SizeOf(string name, DynValue v)
            {
                string s = v.Type == DataType.String ? JsonConvert.ToString(v.String) : v.Type == DataType.Number ? JsonConvert.ToString(v.Number) : "false";
                return Encoding.UTF8.GetByteCount(JsonConvert.ToString(name)) + Encoding.UTF8.GetByteCount(s) + 8;
            }

            private void Read()
            {
                var f = new FileInfo(path);
                if (!f.Exists) return;
                if (f.Length > 4 * MaxBytes) throw new InvalidDataException("the file is too large");
                JObject json;
                using (var r = new JsonTextReader(new StringReader(File.ReadAllText(path))) { MaxDepth = 8, DateParseHandling = DateParseHandling.None })
                {
                    json = JObject.Load(r);
                }
                var saved = json["values"] as JObject;
                if (saved == null) throw new InvalidDataException("there is no list of values in it");
                foreach (JProperty p in saved.Properties())
                {
                    var one = p.Value as JValue;
                    DynValue v = one == null ? null : FromJson(one);
                    if (v != null && p.Name.Length > 0 && p.Name.Length <= MaxNameLength) Set(p.Name, v);
                }
                var w = json["window"] as JObject;
                if (w != null) Window = new Vector2(Part(w["x"]), Part(w["y"]));
                unsaved = false;
            }

            private static DynValue FromJson(JValue v)
            {
                switch (v.Type)
                {
                    case JTokenType.String: return DynValue.NewString((string)v.Value);
                    case JTokenType.Boolean: return DynValue.NewBoolean((bool)v.Value);
                    case JTokenType.Integer:
                    case JTokenType.Float:
                        double d = Convert.ToDouble(v.Value, CultureInfo.InvariantCulture);
                        return double.IsNaN(d) || double.IsInfinity(d) ? null : DynValue.NewNumber(d);
                    default: return null;
                }
            }
            private static float Part(JToken t)
            {
                var v = t as JValue;
                if (v == null || v.Type != JTokenType.Float && v.Type != JTokenType.Integer) return 0.5f;
                return Mathf.Clamp01(Convert.ToSingle(v.Value, CultureInfo.InvariantCulture));
            }

            public void Tick()
            {
                if (unsaved && Time.unscaledTime >= nextWrite) Write();
            }

            public void Write()
            {
                if (!unsaved) return;
                unsaved = false;
                nextWrite = Time.unscaledTime + Pause;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    string temp = path + ".new";
                    using (var w = new JsonTextWriter(new StreamWriter(temp, false, new UTF8Encoding(false))) { Formatting = Formatting.Indented })
                    {
                        w.WriteStartObject();
                        w.WritePropertyName("values");
                        w.WriteStartObject();
                        foreach (KeyValuePair<string, DynValue> kv in values)
                        {
                            w.WritePropertyName(kv.Key);
                            if (kv.Value.Type == DataType.String) w.WriteValue(kv.Value.String);
                            else if (kv.Value.Type == DataType.Number) w.WriteValue(kv.Value.Number);
                            else w.WriteValue(kv.Value.Boolean);
                        }
                        w.WriteEndObject();
                        if (Window != null)
                        {
                            w.WritePropertyName("window");
                            w.WriteStartObject();
                            w.WritePropertyName("x"); w.WriteValue(Window.Value.x);
                            w.WritePropertyName("y"); w.WriteValue(Window.Value.y);
                            w.WriteEndObject();
                        }
                        w.WriteEndObject();
                    }
                    Swap(temp);
                    failures = 0;
                }
                catch (Exception e)
                {
                    if (++failures <= 3) host.Log("error: the saved values could not be written: " + e.Message);
                    if (failures < 20) { unsaved = true; nextWrite = Time.unscaledTime + 10f; }     // perhaps another program has the file open
                }
            }

            private void Swap(string temp)      // the old file stays whole until the new one is complete
            {
                if (!File.Exists(path)) { File.Move(temp, path); return; }
                try { File.Replace(temp, path, null); }
                catch (Exception)
                {
                    File.Copy(temp, path, true);
                    File.Delete(temp);
                }
            }
        }

        private static readonly Dictionary<ModHost, Box> boxes = new Dictionary<ModHost, Box>();
        private static bool watching;

        public static void Install(ModHost host)
        {
            Table t = ModTable(host);
            host.Box.Add(t, "save", a =>
            {
                string name = Name(a, "mod.save");
                DynValue v = a.Count > 1 ? a[1].ToScalar() : DynValue.Nil;
                if (v.Type == DataType.Void) v = DynValue.Nil;
                if (v.Type != DataType.Nil && v.Type != DataType.String && v.Type != DataType.Number && v.Type != DataType.Boolean)
                    throw new ScriptRuntimeException("mod.save: only text, numbers, true, false and nil can be saved, not a " + v.Type.ToString().ToLowerInvariant());
                if (v.Type == DataType.Number && (double.IsNaN(v.Number) || double.IsInfinity(v.Number))) throw new ScriptRuntimeException("mod.save: " + name + " is not a valid number");
                Of(host).Set(name, v.AsReadOnly());
                return null;
            });
            host.Box.Add(t, "load", a => Of(host).Get(Name(a, "mod.load")) ?? (a.Count > 1 ? a[1].ToScalar() : DynValue.Nil));
            Of(host);
        }

        private static string Name(CallbackArguments a, string what)
        {
            string name = Args.Text(a, 0, what + ": the name", MaxNameLength + 1);
            if (name.Length == 0 || name.Length > MaxNameLength) throw new ScriptRuntimeException(what + ": the name must have 1 to " + MaxNameLength + " letters");
            return name;
        }

        /// <summary>The table "mod", made if nobody did so yet.</summary>
        internal static Table ModTable(ModHost host)
        {
            DynValue v = host.Box.Script.Globals.Get("mod");
            if (v.Type == DataType.Table) return v.Table;
            var t = new Table(host.Box.Script);
            host.Box.Script.Globals["mod"] = t;
            return t;
        }

        internal static Box Of(ModHost host)
        {
            Box b;
            if (boxes.TryGetValue(host, out b)) return b;
            boxes[host] = b = new Box(host, PathOf(host.Id));
            if (host.IsStopped) { boxes.Remove(host); return b; }
            host.Frame += dt => b.Tick();
            host.Stopped += () => { boxes.Remove(host); b.Write(); };
            if (!watching) { watching = true; Application.quitting += Quit; }      // the game closes without stopping the mods
            return b;
        }

        private static void Quit()
        {
            foreach (Box b in boxes.Values) try { b.Write(); } catch (Exception) { }
        }

        internal static string PathOf(string id)
        {
            var s = new StringBuilder();
            foreach (char c in id ?? "") if (s.Length < 80 && (c < 128 && char.IsLetterOrDigit(c) || c == '.' || c == '-' || c == '_')) s.Append(c);
            string name = s.ToString().Trim('.');
            string first = name.Split('.')[0].ToUpperInvariant();       // Windows keeps these names for devices, with any ending
            bool device = first == "CON" || first == "PRN" || first == "AUX" || first == "NUL" || first.Length == 4 && (first.StartsWith("COM") || first.StartsWith("LPT")) && char.IsDigit(first[3]);
            if (name.Length == 0 || device) name = "_" + name;
            return Path.Combine(Path.GetFullPath("Luaground"), "data", name + ".json");
        }
    }
}
