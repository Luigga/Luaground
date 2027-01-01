using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Luaground
{
    /// <summary>
    /// Finds Lua mods in ./Mods, shows them in the game's Mods menu and starts and stops them.
    /// Everything runs on the main thread except TryLoadAsync, which only reads files.
    /// </summary>
    public sealed class Loader : IModLoader, INamed
    {
        public const string Runtime = "luaground";
        private const int MaxInfoBytes = 256 * 1024, MaxFiles = 20000, MaxLuaFiles = 1000;
        private const long MaxLuaBytes = 32L * 1024 * 1024;

        /// <summary>What was read from one mod folder.</summary>
        private sealed class Found
        {
            public string Dir, Stamp, Hash = "", Error;
            public LuaModInfo Info;
            public IModSource Source;
            public FileInfo File;
        }

        private sealed class Entry
        {
            public string Dir, Hash;
            public Mod Mod;
            public IModSource Source;
            public ModHost Host;            // null unless running
            public bool Wanted;             // switched on by the player and unchanged since
            public bool Changed;            // switched on once, but the files are different now
            public string Failure;          // why it was stopped
            public string Killed;           // set from inside a Lua call; the stop follows in the next frame
            public string LastError;
            public readonly Queue<string> Lines = new Queue<string>();
            public Sprite Thumb;
            public string Id { get { return Mod.Info.Identifier; } }
        }

        private static Loader instance;
        private readonly object gate = new object();
        private readonly Dictionary<string, string> stamps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // folder -> stamp, under the gate
        private readonly ConcurrentQueue<Found> found = new ConcurrentQueue<Found>();
        private readonly List<Entry> entries = new List<Entry>();
        private bool refresh;
        private float nextFolderCheck;
        private Sprite plain;

        public Loader() { instance = this; }

        public string Name { get { return Boot.Title; } }

        /// <summary>mod.json of a running mod.</summary>
        internal static IModInfo InfoOf(string id)
        {
            Entry e = instance == null ? null : instance.entries.FirstOrDefault(x => x.Host != null && x.Id == id);
            return e == null ? null : e.Mod.Info;
        }

        // ------------------------------------------------------------------ reading folders (thread pool)

        public Task<bool> TryLoadAsync(IModSource source, DirectoryInfo directory)
        {
            bool ours = false;
            try { ours = source is ModFolderSource && Look(source, directory); }
            catch (Exception e) { LogFile.Problem("reading the folder " + directory.Name, e); }
            return Task.FromResult(ours);
        }

        private bool Look(IModSource source, DirectoryInfo directory)
        {
            string dir = Path.GetFullPath(directory.FullName).TrimEnd('\\', '/');
            var file = new FileInfo(Path.Combine(dir, ModLoaderRegistry.ModInfoFilename));
            if (!file.Exists || file.Length > MaxInfoBytes) return false;
            string text = File.ReadAllText(file.FullName);
            if (text.IndexOf(Runtime, StringComparison.Ordinal) < 0) return false;
            var f = new Found { Dir = dir, Source = source, File = file };
            try
            {
                JObject json;
                using (var r = new JsonTextReader(new StringReader(text)) { MaxDepth = 16, DateParseHandling = DateParseHandling.None }) json = JObject.Load(r);
                if (Text(json, "Runtime", 60) != Runtime) return false;
                f.Info = ReadInfo(json, directory.Name);
                if (f.Info.Identifier.Length == 0) f.Error = "mod.json needs an \"Identifier\" made of letters, numbers, . _ and -";
                else if (!File.Exists(Path.Combine(dir, "main.lua"))) f.Error = "main.lua is missing";
                f.Stamp = StampOf(dir);
                lock (gate)
                {
                    string old;
                    if (stamps.TryGetValue(dir, out old) && old == f.Stamp) return true;
                }
                f.Hash = HashOf(dir);
            }
            catch (Exception e)     // most of all a typing mistake in mod.json
            {
                f.Error = e is JsonException ? "mod.json: " + e.Message : e.Message;
                if (f.Info == null) f.Info = ReadInfo(new JObject(), directory.Name);
                if (f.Stamp == null) f.Stamp = "broken " + file.Length + " " + file.LastWriteTimeUtc.Ticks;
            }
            lock (gate)
            {
                string old;
                if (stamps.TryGetValue(dir, out old) && old == f.Stamp) return true;
                stamps[dir] = f.Stamp;
            }
            found.Enqueue(f);
            return true;
        }

        private static LuaModInfo ReadInfo(JObject json, string folder)
        {
            string id = Text(json, "Identifier", 80).Trim();
            if (!id.All(c => c < 128 && char.IsLetterOrDigit(c) || c == '.' || c == '_' || c == '-')) id = "";
            string name = Text(json, "Name", 60).Trim();
            return new LuaModInfo
            {
                Identifier = id,
                Name = name.Length > 0 ? name : folder,
                Summary = Text(json, "Summary", 600),
                Version = Text(json, "Version", 40),
                GameVersion = Text(json, "GameVersion", 40),
                Authors = Texts(json, "Authors"),
                Tags = Texts(json, "Tags"),
                Dependencies = Texts(json, "Dependencies"),
                LoadBefore = Texts(json, "LoadBefore"),
                LoadAfter = Texts(json, "LoadAfter")
            };
        }
        private static string Text(JObject json, string key, int max)
        {
            var v = json.GetValue(key, StringComparison.OrdinalIgnoreCase) as JValue;
            string s = v == null || v.Value == null ? "" : Convert.ToString(v.Value, System.Globalization.CultureInfo.InvariantCulture);
            return s.Length > max ? s.Substring(0, max) : s;
        }
        private static string[] Texts(JObject json, string key)
        {
            JToken t = json.GetValue(key, StringComparison.OrdinalIgnoreCase);
            var one = t as JValue;
            if (one != null && one.Value is string) return new[] { (string)one.Value };
            var list = t as JArray;
            return list == null ? new string[0] : list.OfType<JValue>().Where(v => v.Value is string).Select(v => (string)v.Value).Take(50).ToArray();
        }

        private static List<FileInfo> FilesIn(string dir, string pattern)     // does not follow links
        {
            var all = new List<FileInfo>();
            var open = new Stack<DirectoryInfo>();
            open.Push(new DirectoryInfo(dir));
            while (open.Count > 0 && all.Count < MaxFiles)
            {
                DirectoryInfo d = open.Pop();
                all.AddRange(d.GetFiles(pattern));
                foreach (DirectoryInfo sub in d.GetDirectories())
                    if ((sub.Attributes & FileAttributes.ReparsePoint) == 0) open.Push(sub);
            }
            all.Sort((a, b) => string.CompareOrdinal(a.FullName, b.FullName));
            return all;
        }

        private static string StampOf(string dir)
        {
            var b = new StringBuilder();
            foreach (FileInfo f in FilesIn(dir, "*")) b.Append(f.FullName).Append('|').Append(f.Length).Append('|').Append(f.LastWriteTimeUtc.Ticks).Append('\n');
            return Digest(Encoding.UTF8.GetBytes(b.ToString()));
        }

        /// <summary>The contents of all .lua files. The player's "Enable" counts for exactly these.</summary>
        private static string HashOf(string dir)
        {
            long total = 0;
            var b = new StringBuilder();
            List<FileInfo> files = FilesIn(dir, "*.lua");
            if (files.Count > MaxLuaFiles) throw new InvalidDataException("more than " + MaxLuaFiles + " Lua files");
            foreach (FileInfo f in files)
            {
                if ((total += f.Length) > MaxLuaBytes) throw new InvalidDataException("the Lua files are too large");
                b.Append(f.FullName.Substring(dir.Length).Replace('\\', '/')).Append('|').Append(Digest(File.ReadAllBytes(f.FullName))).Append('\n');
            }
            return Digest(Encoding.UTF8.GetBytes(b.ToString()));
        }
        private static string Digest(byte[] data)
        {
            using (SHA256 sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
        }

        // ------------------------------------------------------------------ deciding (main thread from here on)

        private void Drain()
        {
            Found f;
            while (found.TryDequeue(out f))
                try { Take(f); } catch (Exception e) { LogFile.Problem("taking over the folder " + f.Dir, e); }
        }

        private void Take(Found f)
        {
            Entry e = entries.FirstOrDefault(x => string.Equals(x.Dir, f.Dir, StringComparison.OrdinalIgnoreCase));
            bool known = e != null;
            if (!known)
            {
                e = new Entry { Dir = f.Dir, Mod = new Mod(f.Info, this, f.Source, f.File) };
                entries.Add(e);
            }
            else if (e.Host != null && e.Host.Id != f.Info.Identifier) Stop(e);
            e.Mod.Info = f.Info;
            e.Mod.File = f.File;
            e.Source = f.Source;
            e.Hash = f.Hash;
            if (e.Thumb) { UnityEngine.Object.Destroy(e.Thumb.texture); UnityEngine.Object.Destroy(e.Thumb); }
            e.Thumb = null;

            string error = f.Error;
            if (error == null)
            {
                Entry twin = entries.FirstOrDefault(x => x != e && !x.Mod.HasErrors && x.Id == e.Id);
                if (twin != null) error = "the folder \"" + Path.GetFileName(twin.Dir) + "\" already contains a mod with this Identifier";
            }
            e.Mod.Errors = error == null ? new string[0] : new[] { error };
            if (error != null) Line(e, "error: " + error);

            Settings.Choice c = error == null ? Settings.Current.For(e.Id) : null;
            bool on = c != null && c.enabled;
            bool same = on && (Settings.Current.developer || c.hash == e.Hash);
            e.Changed = on && !same;
            e.Wanted = same;
            if (e.Changed)
            {
                Line(e, "files changed, enable it again in the Mods menu");
                if (e.Host != null) Notify(e.Mod.Info.Name + ": files changed, enable it again in the Mods menu");
            }
            if (known)
            {
                if (e.Host != null && (!same || Settings.Current.developer)) Stop(e);    // a developer's mod starts afresh in the next frame
                if (same) e.Failure = null;
                refresh = true;
            }
        }

        private void Start(Entry e)
        {
            try
            {
                string hash = HashOf(e.Dir);    // again, because the files may have changed since they were found
                if (hash != e.Hash && !Settings.Current.developer)
                {
                    e.Hash = hash; e.Wanted = false; e.Changed = true; refresh = true;
                    Line(e, "files changed, enable it again in the Mods menu");
                    return;
                }
                e.Killed = e.LastError = e.Failure = null;
                e.Host = new ModHost(e.Id, e.Mod.Info.Name, e.Dir, s => Line(e, s));
                e.Host.Box.OnKilled = why => e.Killed = why;
                ModHost.Running.Add(e.Host);
                Items.Install(e.Host);          // first, so that characters are undone before their pictures are freed
                Storage.Install(e.Host);
                Menus.Install(e.Host);
                World.Install(e.Host);
                Bodies.Install(e.Host);
                Fx.Install(e.Host);
                Sound.Install(e.Host);
                if (!e.Host.Box.Start()) Fail(e, e.Killed ?? e.LastError ?? "main.lua did not run");
                else Line(e, "started, version " + e.Mod.Info.Version);
            }
            catch (Exception x)
            {
                LogFile.Problem("starting " + e.Mod.Info.Name, x);
                Fail(e, x.Message);
            }
        }

        private void Fail(Entry e, string why)
        {
            Stop(e);
            why = (why ?? "unknown error").Trim();
            if (why.StartsWith("error: ", StringComparison.Ordinal)) why = why.Substring(7);
            e.Failure = why;
            refresh = true;
            Notify(e.Mod.Info.Name + " was stopped: " + why);
        }

        private static void Stop(Entry e)
        {
            ModHost h = e.Host;
            e.Host = null; e.Killed = null;
            if (h == null) return;
            try { h.Stop(); } catch (Exception x) { LogFile.Problem("stopping " + h.Name, x); }
            ModHost.Running.Remove(h);
        }

        private static void Notify(string text)
        {
            if (text.Length > 180) text = text.Substring(0, 180) + "...";
            try { ModdingApi.Notify(Utils.EscapeRichText(text)); } catch (Exception e) { LogFile.Problem("showing a message", e); }
        }

        private static void Line(Entry e, string text)
        {
            if (text == null) return;
            bool error = text.StartsWith("error: ", StringComparison.Ordinal) || text.StartsWith("problem i", StringComparison.Ordinal) || text.StartsWith("switched off: ", StringComparison.Ordinal);
            if (error) e.LastError = text;
            e.Lines.Enqueue(text.Length > 300 ? text.Substring(0, 300) + "..." : text);
            while (e.Lines.Count > 40) e.Lines.Dequeue();
            LogFile.Write(e.Mod.Info.Name, text, error);
        }

        // ------------------------------------------------------------------ what the game calls

        public void OnUpdate()
        {
            try
            {
                Driver.Ensure();
                Drain();
                for (int i = entries.Count - 1; i >= 0; i--) if (entries[i].Host != null && entries[i].Killed != null) Fail(entries[i], entries[i].Killed);
                for (int i = 0; i < entries.Count; i++)
                    if (entries[i].Wanted && entries[i].Host == null && entries[i].Failure == null) { Start(entries[i]); break; }     // one per frame
                Keys.Sync();
                LogFile.Flush(false);
                if (Global.main) return;
                if (Time.unscaledTime >= nextFolderCheck) { nextFolderCheck = Time.unscaledTime + 3; DropMissing(); }
                if (refresh) { refresh = false; ModLoaderRegistry.OnModLoaded.Invoke(); }       // redraws the Mods menu
            }
            catch (Exception e) { LogFile.Problem("OnUpdate", e); }
        }

        private void DropMissing()      // the game does not report folders that were deleted
        {
            for (int i = entries.Count - 1; i >= 0; i--)
                if (!Directory.Exists(entries[i].Dir)) Forget(entries[i]);
        }
        private void Forget(Entry e)
        {
            Stop(e);
            entries.Remove(e);
            lock (gate) stamps.Remove(e.Dir);
            refresh = true;
        }

        public void OnLoadMap(Map map)
        {
            try { Catalogue.OnLoadMap(); } catch (Exception e) { LogFile.Problem("OnLoadMap", e); }
            try { GameEvents.Subscribe(); } catch (Exception e) { LogFile.Problem("OnLoadMap", e); }
            for (int i = 0; i < ModHost.Running.Count; i++)
                try { ModHost.Running[i].RunMapChanged(); } catch (Exception e) { LogFile.Problem("OnLoadMap", e); }
        }

        public IEnumerable<Mod> GetMods() { Drain(); return entries.Select(e => e.Mod).ToArray(); }
        public bool HasModWithId(string id) { Mod m; return TryGetModById(id, out m); }
        public bool TryGetModById(string id, out Mod mod)
        {
            Entry e = entries.FirstOrDefault(x => !x.Mod.HasErrors && x.Id == id);
            mod = e == null ? null : e.Mod;
            return e != null;
        }
        private Entry Find(Mod mod) { return entries.FirstOrDefault(e => e.Mod == mod); }

        public bool IsEnabled(Mod mod) { Entry e = Find(mod); return e != null && e.Wanted && e.Failure == null; }

        public void Enable(Mod mod)
        {
            Entry e = Find(mod);
            if (e == null || e.Mod.HasErrors) return;
            try
            {
                e.Hash = HashOf(e.Dir);
                Settings.Current.mods[e.Id] = new Settings.Choice { enabled = true, hash = e.Hash };
                Settings.Current.Save();
                e.Changed = false; e.Failure = null; e.Wanted = true;
                if (e.Host == null) Start(e);
            }
            catch (Exception x) { LogFile.Problem("switching on " + mod.Info.Name, x); e.Failure = x.Message; }
            refresh = false;        // the button that was pressed redraws its entry itself
        }

        public void Disable(Mod mod)
        {
            Entry e = Find(mod);
            if (e == null) return;
            e.Wanted = e.Changed = false; e.Failure = null;
            Stop(e);
            if (e.Mod.HasErrors) return;
            Settings.Current.mods[e.Id] = new Settings.Choice { enabled = false, hash = e.Hash ?? "" };
            Settings.Current.Save();
        }

        public void Reload(Mod mod)
        {
            Entry e = Find(mod);
            if (e == null) return;
            try
            {
                lock (gate) stamps.Remove(e.Dir);
                Look(e.Source, new DirectoryInfo(e.Dir));
                Drain();
            }
            catch (Exception x) { LogFile.Problem("reloading " + mod.Info.Name, x); }
        }

        public void Unload(Mod mod) { Entry e = Find(mod); if (e != null) Forget(e); }

        public void Dispose() { LogFile.Flush(true); }      // the game is closing

        // ------------------------------------------------------------------ the Mods menu

        public Sprite GetThumbnail(Mod mod)
        {
            Entry e = Find(mod);
            try
            {
                if (e != null && !e.Thumb)
                {
                    var f = new FileInfo(Path.Combine(e.Dir, "thumb.png"));
                    if (f.Exists && f.Length < 4 * 1024 * 1024) e.Thumb = Catalogue.ReadPicture(File.ReadAllBytes(f.FullName));
                }
            }
            catch (Exception x) { LogFile.Problem("reading thumb.png of " + mod.Info.Name, x); }
            if (e != null && e.Thumb) return e.Thumb;
            return plain ? plain : plain = Catalogue.PlainPicture(128);
        }

        public void OnCreateModEntryUi(Mod mod, ModEntryUiBehaviour ui)
        {
            try
            {
                Entry e = Find(mod);
                if (e == null) return;
                string wrong = e.Mod.HasErrors ? e.Mod.Errors[0] : e.Failure;
                ui.DescriptionText.text = Utils.EscapeRichText(wrong ?? (e.Changed ? "Files changed, enable again. " + mod.Info.Summary : mod.Info.Summary));
                if (wrong != null) { ui.StatusText.text = e.Mod.HasErrors ? "ERROR" : "STOPPED"; ui.StatusText.color = Color.red; }
                else if (e.Changed) { ui.StatusText.text = "FILES CHANGED"; ui.StatusText.color = new Color(1f, 0.7f, 0.2f); }
                if (!UISoundBehaviour.Main) return;         // AddButton needs it
                if (wrong != null || e.Lines.Count > 0) ui.AddButton(wrong != null ? "Errors" : "Show log", () => ShowLog(e, wrong));
                if (Settings.Current.developer) ui.AddButton("Reload", () => { Reload(mod); ui.UpdateUi(); });
            }
            catch (Exception x) { LogFile.Problem("drawing the Mods menu", x); }
        }

        private static void ShowLog(Entry e, string wrong)
        {
            try
            {
                if (!DialogBoxManager.Main) return;
                var lines = new List<string>();
                if (wrong != null) { lines.Add(wrong); lines.Add(""); }
                lines.AddRange(e.Lines.Skip(Math.Max(0, e.Lines.Count - 14)));
                lines.Add(""); lines.Add("Everything is in Luaground\\log.txt in the game's folder.");
                int rows = lines.Sum(l => 1 + l.Length / 110);
                DialogBox d = DialogBoxManager.Notification("<size=18>" + e.Mod.Info.Name.Replace("<", "") + "\n\n" + Utils.EscapeRichText(string.Join("\n", lines)) + "</size>");
                d.SetWidth(1200);
                d.SetHeight(Mathf.Min(940, 240 + rows * 24));
            }
            catch (Exception x) { LogFile.Problem("showing the log", x); }
        }
    }

    /// <summary>Gives every running mod its frames and physics steps while a map is open.</summary>
    public sealed class Driver : MonoBehaviour
    {
        public static Driver Instance { get; private set; }

        /// <summary>Paused by the player, by the menu, or no map at all.</summary>
        public static bool Paused { get { return !Global.main || Global.main.Paused || Global.main.GetPausedMenu(); } }

        internal static void Ensure()
        {
            if (Instance) return;
            var g = new GameObject("Luaground");       // layer Default, so that clearing the map leaves it alone
            DontDestroyOnLoad(g);
            Instance = g.AddComponent<Driver>();
        }

        private void Update()
        {
            try
            {
                if (!Catalogue.Sync()) return;
                GameEvents.Watch();
                Keys.Allowed = !Pointer.Blocked(false);
                LuaCharacter.PollKeys();
                LuaWeapon.PollKeys();
                float dt = Paused ? 0 : Time.deltaTime;
                for (int i = 0; i < ModHost.Running.Count; i++) ModHost.Running[i].RunFrame(dt);
            }
            catch (Exception e) { LogFile.Problem("Update", e); }
        }

        private void FixedUpdate()
        {
            try
            {
                if (!Catalogue.Ready || Paused) return;
                for (int i = 0; i < ModHost.Running.Count; i++) ModHost.Running[i].RunStep(Time.fixedDeltaTime);
            }
            catch (Exception e) { LogFile.Problem("FixedUpdate", e); }
        }
    }
}
