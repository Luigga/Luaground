using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;
using Path = System.IO.Path;

[assembly: AssemblyTitle("Luaground Installer")]
[assembly: AssemblyProduct("Luaground")]
[assembly: AssemblyDescription("Installs the unofficial Lua mod loader for People Playground")]
[assembly: AssemblyVersion("1.1.0.0")]

namespace LuagroundInstaller
{
    /// <summary>A problem that the player can understand and solve.</summary>
    internal sealed class Trouble : Exception { public Trouble(string text) : base(text) { } }

    /// <summary>The work itself: one dll, and one entry in each of the two lists of what the game loads at the start.</summary>
    internal sealed class Setup
    {
        private const string DllName = "Luaground.dll";
        private const string Entry = "{\"assemblyName\":\"Luaground\",\"nameSpace\":\"Luaground\",\"className\":\"Boot\",\"methodName\":\"Init\",\"loadTypes\":1,\"isUnityClass\":false}";
        private const string Damaged = "One of the game's start lists is damaged. In Steam, right-click the game, then Properties, Installed Files, Verify. Then try again.";
        private static readonly Encoding Utf8 = new UTF8Encoding(false);

        public readonly string Game;
        private readonly string listA, listB, managed, dll;

        public Setup(string game)
        {
            Game = game;
            string data = Path.Combine(game, "People Playground_Data");
            managed = Path.Combine(data, "Managed");
            listA = Path.Combine(data, "ScriptingAssemblies.json");
            listB = Path.Combine(data, "RuntimeInitializeOnLoads.json");
            dll = Path.Combine(managed, DllName);
        }

        public static bool IsGame(string folder)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(folder)) return false;
                string data = Path.Combine(folder, "People Playground_Data");
                return File.Exists(Path.Combine(data, "ScriptingAssemblies.json")) && File.Exists(Path.Combine(data, "RuntimeInitializeOnLoads.json"))
                    && File.Exists(Path.Combine(data, "Managed", "Assembly-CSharp.dll"));
            }
            catch (ArgumentException) { return false; }
        }

        /// <summary>Looks in all Steam libraries.</summary>
        public static string Find()
        {
            var steam = new List<string>();
            foreach (string key in new[] { @"HKEY_CURRENT_USER\Software\Valve\Steam|SteamPath", @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam|InstallPath" })
            {
                string[] k = key.Split('|');
                string path = Registry.GetValue(k[0], k[1], null) as string;
                if (!string.IsNullOrEmpty(path)) steam.Add(path.Replace('/', '\\'));
            }
            steam.Add(@"C:\Program Files (x86)\Steam");
            foreach (string s in steam.ToArray())
            {
                string libraries = s + @"\steamapps\libraryfolders.vdf";
                if (!File.Exists(libraries)) continue;
                try { foreach (Match m in Regex.Matches(File.ReadAllText(libraries), "\"path\"\\s*\"([^\"]+)\"")) steam.Add(m.Groups[1].Value.Replace(@"\\", @"\")); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }     // then the player picks the folder
            }
            steam.Reverse();        // the library list spells the folders properly, the registry has them in small letters
            return steam.Select(s => s + @"\steamapps\common\People Playground").FirstOrDefault(IsGame);      // not Path.Combine, which throws on a damaged path
        }

        private static byte[] Packed()
        {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(DllName))
            {
                if (s == null) throw new Trouble("This installer is incomplete. Please download it again.");
                var m = new MemoryStream();
                s.CopyTo(m);
                return m.ToArray();
            }
        }

        public enum State { Missing, Installed, Other }
        /// <summary>Other = another version, or a game update has replaced the lists.</summary>
        public State Look()
        {
            string a, b;
            Clean(out a, out b);        // says so right away if a list is damaged
            bool inA = Names(Read(listA)).Contains(DllName), inB = Read(listB).Contains("\"Luaground\"");
            if (!File.Exists(dll)) return inA || inB ? State.Other : State.Missing;
            return inA && inB && File.ReadAllBytes(dll).SequenceEqual(Packed()) ? State.Installed : State.Other;
        }

        public void Install()
        {
            NotRunning();
            byte[] file = Packed();
            string a, b;
            Clean(out a, out b);
            string newA = Insert(Insert(a, "names", "\"" + DllName + "\""), "types", "16");
            int end = b.LastIndexOf(']');
            if (end < 0) throw new Trouble(Damaged);
            string newB = b.Substring(0, end) + (Roots(b).Length > 0 ? "," : "") + Entry + b.Substring(end);
            Check(newA, newB, 1);
            Ready();

            string backup = Path.Combine(Game, "Luaground", "backup");
            Directory.CreateDirectory(backup);
            File.WriteAllText(Path.Combine(backup, "ScriptingAssemblies.json"), a, Utf8);
            File.WriteAllText(Path.Combine(backup, "RuntimeInitializeOnLoads.json"), b, Utf8);
            File.WriteAllBytes(dll, file);      // first the dll, so that the lists never name a file that is not there
            Write(listA, newA);
            Write(listB, newB);
        }

        public void Remove()
        {
            NotRunning();
            string a, b;
            Clean(out a, out b);
            Ready();
            Write(listB, b);        // the start entry first, so that it never names a dll that is not listed
            Write(listA, a);
            if (File.Exists(dll)) File.Delete(dll);
        }

        private static void NotRunning()
        {
            if (Process.GetProcessesByName("People Playground").Length > 0) throw new Trouble("Please close People Playground first.");
        }

        /// <summary>Tries everything that will be changed, so that a locked file stops it before the start and not in the middle.</summary>
        private void Ready()
        {
            string backup = Path.Combine(Game, "Luaground", "backup");
            foreach (string f in new[] { listA, listB, dll, listA + ".new", listB + ".new", Path.Combine(backup, "ScriptingAssemblies.json"), Path.Combine(backup, "RuntimeInitializeOnLoads.json") })
            {
                if (!File.Exists(Path.GetFullPath(f))) continue;        // GetFullPath complains if the path is too long
                File.SetAttributes(f, File.GetAttributes(f) & ~FileAttributes.ReadOnly);
                using (File.Open(f, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete)) { }
            }
        }

        /// <summary>Both lists without our entry, whatever state they were in.</summary>
        private void Clean(out string a, out string b)
        {
            a = Read(listA); b = Read(listB);
            List<string> names = Names(a), types = Inside(a, "types").Split(',').ToList();
            for (int i; (i = names.IndexOf(DllName)) >= 0;)
            {
                if (types.Count != names.Count) throw new Trouble(Damaged);
                names.RemoveAt(i); types.RemoveAt(i);
                a = Put(Put(a, "names", string.Join(",", names.Select(n => "\"" + n + "\""))), "types", string.Join(",", types));
            }
            const string ours = "\\{[^{}]*\"assemblyName\"\\s*:\\s*\"Luaground\"[^{}]*\\}";       // also if another program has written the list again with other spaces
            b = Regex.Replace(Regex.Replace(Regex.Replace(b, ",\\s*" + ours, ""), ours + "\\s*,\\s*", ""), ours, "");
            Check(a, b, 0);
        }

        private static void Check(string a, string b, int ours)
        {
            bool good;
            try
            {
                var x = (Dictionary<string, object>)Json().DeserializeObject(a);
                var names = (object[])x["names"];
                good = names.Length == ((object[])x["types"]).Length && names.Count(n => (string)n == DllName) == ours
                    && Roots(b).Count(r => (string)((Dictionary<string, object>)r)["assemblyName"] == "Luaground") == ours;
            }
            catch (Exception e) when (!(e is Trouble)) { good = false; }
            if (!good) throw new Trouble(Damaged);
        }

        private static JavaScriptSerializer Json() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; }
        private static object[] Roots(string b) { return (object[])((Dictionary<string, object>)Json().DeserializeObject(b))["root"]; }
        private static Match List(string json, string name)
        {
            Match m = Regex.Match(json, "(\"" + name + "\"\\s*:\\s*\\[)(.*?)(\\])", RegexOptions.Singleline);
            if (!m.Success) throw new Trouble(Damaged);
            return m;
        }
        private static string Inside(string json, string name) { return List(json, name).Groups[2].Value; }
        private static List<string> Names(string json) { return Regex.Matches(Inside(json, "names"), "\"([^\"]*)\"").Cast<Match>().Select(m => m.Groups[1].Value).ToList(); }
        private static string Put(string json, string name, string inside)
        {
            Group g = List(json, name).Groups[2];
            return json.Substring(0, g.Index) + inside + json.Substring(g.Index + g.Length);
        }
        private static string Insert(string json, string name, string item)
        {
            string old = Inside(json, name);
            return Put(json, name, old.Trim().Length == 0 ? item : old + "," + item);
        }

        private static string Read(string path) { return File.ReadAllText(path, Utf8); }
        private static void Write(string path, string text)     // next to it first, then swapped: a crash never leaves half a file
        {
            string next = path + ".new";
            File.WriteAllText(next, text, Utf8);
            File.Replace(next, path, null);
        }
    }

    /// <summary>The window. What it looks like is in Window.xaml.</summary>
    internal sealed class Screen
    {
        private enum Mood { Ready, Good, Problem }

        public readonly Window Window;
        private readonly TextBox folder;
        private readonly TextBlock headline, detail;
        private readonly Button install, remove, mods, browse;
        private readonly Image stander, floater;
        private bool said;          // the text is about what was just done, so keep it until something changes

        public Screen()
        {
            using (Stream s = Resource("Window.xaml")) Window = (Window)XamlReader.Load(s);
            folder = Find<TextBox>("Folder"); headline = Find<TextBlock>("Headline"); detail = Find<TextBlock>("Detail");
            install = Find<Button>("Install"); remove = Find<Button>("Remove"); mods = Find<Button>("Mods"); browse = Find<Button>("Browse");
            stander = Find<Image>("Stander"); floater = Find<Image>("Floater");
            stander.Source = Picture("stand.png"); floater.Source = Picture("float.png");
            Find<Image>("Back").Source = Picture("scene.png"); Find<Image>("Logo").Source = Picture("logo.png");
            Window.Icon = Picture("icon.ico");
            Version v = Assembly.GetExecutingAssembly().GetName().Version;
            Find<TextBlock>("Version").Text = "v" + v.Major + "." + v.Minor;

            Find<Button>("Exit").Click += (s, e) => Window.Close();
            Find<Button>("Minimize").Click += (s, e) => Window.WindowState = WindowState.Minimized;
            browse.Click += (s, e) => Browse();
            install.Click += (s, e) => Do(x => x.Install(), "Done!", "Start the game, open the Mods menu and press Enable on the mods you want.");
            remove.Click += (s, e) => Do(x => x.Remove(), "Uninstalled", "Your mods are still in the Mods folder.");
            mods.Click += (s, e) => OpenMods();
            folder.TextChanged += (s, e) => { if (folder.Text.Contains("\"")) folder.Text = folder.Text.Replace("\"", ""); else Look(); };      // "Copy as path" puts quotes around it
            Window.Activated += (s, e) => { if (!said) Look(); };
            Window.SourceInitialized += (s, e) => RoundCorners();
            Window.PreviewKeyDown += (s, e) => { if (e.IsRepeat && e.Key == Key.Enter) e.Handled = true; };      // a held Enter must not press the next button too
            Window.Loaded += (s, e) => { (install.IsEnabled ? install : browse).Focus(); if (SystemParameters.ClientAreaAnimation) Animate(); };
            folder.Text = Setup.Find() ?? "";
            Look();
        }

        private T Find<T>(string name) where T : class { return (T)Window.FindName(name); }
        private static Stream Resource(string name) { return Assembly.GetExecutingAssembly().GetManifestResourceStream(name); }
        private static ImageSource Picture(string name)
        {
            using (Stream s = Resource(name)) return BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        }

        // ---------------------------------------------------------------- what it says

        private void Say(Mood mood, string title, string text)
        {
            headline.Text = title; detail.Text = text;
            Color c = mood == Mood.Good ? Color.FromRgb(104, 219, 152) : mood == Mood.Problem ? Color.FromRgb(255, 184, 92) : Color.FromRgb(183, 156, 255);
            var brush = new SolidColorBrush(c);
            Find<Ellipse>("Badge").Fill = brush;
            var sign = Find<System.Windows.Shapes.Path>("Sign");
            sign.Stroke = brush;
            sign.Data = Geometry.Parse(mood == Mood.Good ? "M0,6 L5,11 L14,1" : mood == Mood.Problem ? "M0,0 L0,8 M0,13.5 L0,13.6" : "M7,0 L7,11 M2,6.5 L7,11.5 L12,6.5 M0,16 L14,16");
        }

        private void Look()
        {
            said = false;
            bool good = Setup.IsGame(folder.Text);
            install.IsEnabled = mods.IsEnabled = good;
            remove.IsEnabled = false;
            install.Content = "Install";
            browse.Tag = good ? null : "Next";      // purple: the only way on from here
            if (!good)
            {
                if (folder.Text.Length == 0) Say(Mood.Problem, "Where is the game?", "I couldn't find it. Press Change and pick People Playground.exe. To see where it is, right-click the game in Steam, then Manage, then Browse local files.");
                else Say(Mood.Problem, "That's not the game", "This folder doesn't have People Playground in it. Press Change and pick People Playground.exe.");
                return;
            }
            try
            {
                Setup.State s = new Setup(folder.Text).Look();
                remove.IsEnabled = s != Setup.State.Missing;
                install.Content = s == Setup.State.Missing ? "Install" : s == Setup.State.Installed ? "Install again" : "Update or repair";
                if (s == Setup.State.Missing) Say(Mood.Ready, "Ready to install", "Found your game. Close it first if it's running.");
                else if (s == Setup.State.Installed) Say(Mood.Good, "Installed", "Everything is up to date.");
                else Say(Mood.Problem, "Needs an update", "This is another version, or a game update got in the way. One click fixes it.");
            }
            catch (Exception e) { Say(Mood.Problem, "Something's wrong", Words(e)); }
        }

        private static string Words(Exception e)
        {
            if (e is UnauthorizedAccessException) return "Windows doesn't let me change the game folder. Right-click this installer and choose \"Run as administrator\".";
            int code = e.HResult & 0xFFFF;
            if (e is IOException && (code == 32 || code == 33)) return "Another program is using one of the game's files. Close it and try again.";       // Windows' own text is too long for the window
            return e.Message;
        }

        private void Do(Action<Setup> work, string title, string text)
        {
            try
            {
                work(new Setup(folder.Text));
                Look();
                if (!remove.IsEnabled) install.Focus();     // the button that was just pressed is off now
                Say(Mood.Good, title, text);
                if (SystemParameters.ClientAreaAnimation) Hop();
            }
            catch (Exception e)
            {
                Look();
                Say(Mood.Problem, "That didn't work", Words(e));
            }
            said = true;
        }

        private void Browse()
        {
            var d = new OpenFileDialog { Title = "Pick People Playground.exe", Filter = "People Playground|People Playground.exe", CheckFileExists = true };
            if (Setup.IsGame(folder.Text)) d.InitialDirectory = folder.Text;
            if (d.ShowDialog(Window) == true) folder.Text = Path.GetDirectoryName(d.FileName);
        }

        private void OpenMods()
        {
            try
            {
                string mine = Path.Combine(folder.Text, "Mods");
                Directory.CreateDirectory(mine);
                Process.Start("explorer.exe", "\"" + mine + "\"");
            }
            catch (Exception e) { Say(Mood.Problem, "That didn't work", e.Message); said = true; }
        }

        // ---------------------------------------------------------------- what moves

        private static DoubleAnimationUsingKeyFrames Steps(double seconds, params double[] values)     // jumps from value to value, like the pixels do
        {
            var a = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(seconds) };
            for (int i = 0; i < values.Length; i++) a.KeyFrames.Add(new DiscreteDoubleKeyFrame(values[i], KeyTime.FromPercent((double)i / values.Length)));
            Timeline.SetDesiredFrameRate(a, 15);
            return a;
        }

        private void Animate()
        {
            DoubleAnimationUsingKeyFrames drift = Steps(6, 12, 16, 20, 24, 20, 16);
            drift.RepeatBehavior = RepeatBehavior.Forever;
            floater.BeginAnimation(Canvas.TopProperty, drift);
            var stars = Find<Canvas>("Stars");
            int[] at = { 300, 32, 580, 24, 612, 104, 348, 52, 176, 28, 48, 132, 268, 136, 420, 124 };
            for (int i = 0; i < at.Length; i += 2)
            {
                var star = new Rectangle { Width = 4, Height = 4, Fill = Brushes.White, Opacity = 0 };
                Canvas.SetLeft(star, at[i]); Canvas.SetTop(star, at[i + 1]);
                stars.Children.Add(star);
                DoubleAnimationUsingKeyFrames blink = Steps(4 + i % 5, 0, 0, .35, .9, .35, 0, 0, 0);
                blink.BeginTime = TimeSpan.FromSeconds(i * .45);
                blink.RepeatBehavior = RepeatBehavior.Forever;
                star.BeginAnimation(UIElement.OpacityProperty, blink);
            }
        }

        private void Hop()
        {
            DoubleAnimationUsingKeyFrames a = Steps(.9, 80, 68, 60, 56, 60, 68, 80, 72, 68, 72, 80);
            a.FillBehavior = FillBehavior.Stop;
            stander.BeginAnimation(Canvas.TopProperty, a);
        }

        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
        private void RoundCorners()     // Windows 11; older ones answer with an error code and keep the square corners
        {
            int round = 2;
            try { DwmSetWindowAttribute(new WindowInteropHelper(Window).Handle, 33, ref round, 4); } catch (Exception) { }
        }
    }

    internal static class Program
    {
        /// <summary>Without a window: --install or --uninstall, and --game "folder". Exit code 0 = good.</summary>
        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length == 0)
            {
                try { return new Application().Run(new Screen().Window); }
                catch (Exception e) { MessageBox.Show(e.Message, "Luaground Installer", MessageBoxButton.OK, MessageBoxImage.Error); return 1; }
            }
            try
            {
                int g = Array.IndexOf(args, "--game");
                string game = g < 0 ? Setup.Find() : g + 1 < args.Length ? args[g + 1] : null;
                if (!Setup.IsGame(game)) return 2;
                if (args.Contains("--install")) new Setup(game).Install();
                else if (args.Contains("--uninstall")) new Setup(game).Remove();
                else return 2;
                return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e.Message); return 1; }
        }
    }
}
