using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace Luaground
{
    /// <summary>What the player has chosen, kept in ./Luaground/settings.json. Main thread only.</summary>
    public sealed class Settings
    {
        public sealed class Choice
        {
            public bool enabled;
            public string hash = "";    // the .lua files as they were when the player switched the mod on
        }

        public bool developer;          // true: changed files do not switch a mod off, and the Mods menu has a Reload button
        public Dictionary<string, Choice> mods = new Dictionary<string, Choice>();

        public static Settings Current = new Settings();
        public static string Folder = Path.GetFullPath("Luaground");    // next to the game's own Mods folder

        private static string FilePath { get { return Path.Combine(Folder, "settings.json"); } }

        private static JsonSerializer Json()    // Create ignores defaults that somebody else may have set
        {
            return JsonSerializer.Create(new JsonSerializerSettings { TypeNameHandling = TypeNameHandling.None, MaxDepth = 16, Formatting = Formatting.Indented });
        }

        public static void Load()
        {
            try
            {
                var f = new FileInfo(FilePath);
                if (!f.Exists) { Current.Save(); return; }
                if (f.Length > 1 << 20) throw new InvalidDataException("it is too large");
                Settings s;
                using (var r = new JsonTextReader(new StreamReader(f.FullName))) s = Json().Deserialize<Settings>(r);
                if (s == null) throw new InvalidDataException("it is empty");
                if (s.mods == null) s.mods = new Dictionary<string, Choice>();
                Current = s;
            }
            catch (Exception e)
            {
                LogFile.Write(null, "settings.json could not be read, all mods start switched off: " + e.Message, true);
                try { if (File.Exists(FilePath)) File.Copy(FilePath, FilePath + ".broken", true); } catch { }
            }
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Folder);
                string temp = FilePath + ".new";
                using (var w = new StreamWriter(temp, false, new UTF8Encoding(false))) Json().Serialize(w, this);
                File.Copy(temp, FilePath, true);
                File.Delete(temp);
            }
            catch (Exception e) { LogFile.Write(null, "settings.json could not be saved: " + e.Message, true); }
        }

        public Choice For(string id) { Choice c; return mods.TryGetValue(id, out c) ? c : null; }
    }

    /// <summary>./Luaground/log.txt, started afresh with the game and never larger than 2 MB. Any thread.</summary>
    public static class LogFile
    {
        private const int MaxBytes = 2 * 1024 * 1024, KeptForErrors = 200 * 1024, MaxLine = 4000;
        private static readonly object Gate = new object();
        private static readonly Stopwatch Clock = Stopwatch.StartNew();
        private static readonly Dictionary<string, int> Seen = new Dictionary<string, int>();
        private static StreamWriter file;
        private static int size;
        private static bool fullSaid, unsaved;
        private static double nextFlush, credit = 8, creditTime;

        public static void Open()
        {
            lock (Gate)
            {
                try
                {
                    Directory.CreateDirectory(Settings.Folder);
                    var s = new FileStream(Path.Combine(Settings.Folder, "log.txt"), FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                    file = new StreamWriter(s, new UTF8Encoding(false));
                }
                catch (Exception) { file = null; }      // for example a read-only folder: play on without a log
            }
        }

        public static void Write(string mod, string text, bool error)
        {
            if (text == null) text = "";
            if (text.Length > MaxLine) text = text.Substring(0, MaxLine) + " ...";
            bool tell = false;
            lock (Gate)
            {
                try
                {
                    string line = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + " [" + (mod ?? "Luaground") + "] " + text.Replace("\r", "").Replace("\n", "\r\n    ");
                    int bytes = Encoding.UTF8.GetByteCount(line) + 2;
                    if (file != null && size + bytes <= (error ? MaxBytes - 200 : MaxBytes - KeptForErrors))
                    {
                        file.WriteLine(line);
                        size += bytes;
                        unsaved = true;
                        if (error) { file.Flush(); unsaved = false; }
                    }
                    else if (file != null && !fullSaid) { fullSaid = true; file.WriteLine("The log is full, only errors are still written."); unsaved = true; }
                }
                catch (Exception) { file = null; }

                // the game's own log gets the errors only, at most one every 3 seconds after the first few
                double now = Clock.Elapsed.TotalSeconds;
                credit = Math.Min(8, credit + (now - creditTime) / 3);
                creditTime = now;
                if (error && credit >= 1) { credit--; tell = true; }
            }
            if (tell) UnityEngine.Debug.LogError("[" + (mod ?? "Luaground") + "] " + text);
        }

        /// <summary>A failure inside the loader itself. The same one is written three times at most.</summary>
        public static void Problem(string where, Exception e)
        {
            string key = where + e.GetType().Name + e.Message;
            int n;
            lock (Gate)
            {
                if (Seen.Count > 500) Seen.Clear();
                Seen.TryGetValue(key, out n);
                Seen[key] = ++n;
            }
            if (n <= 3) Write(null, "problem in " + where + ": " + e, true);
        }

        public static void Flush(bool now)
        {
            lock (Gate)
            {
                if (!unsaved || file == null || !now && Clock.Elapsed.TotalSeconds < nextFlush) return;
                nextFlush = Clock.Elapsed.TotalSeconds + 1;
                unsaved = false;
                try { file.Flush(); } catch (Exception) { file = null; }
            }
        }
    }
}
