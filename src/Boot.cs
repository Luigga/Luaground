using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Luaground
{
    /// <summary>The game starts us here, before its first scene (an entry in RuntimeInitializeOnLoads.json).</summary>
    public static class Boot
    {
        public const string Title = "Luaground 1.1 (unofficial)";
        private static bool started;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]      // like the game's own methods in that list
        public static void Init()
        {
            if (started) return;
            started = true;
            // Run is a method of its own: if a game update removed a class that it uses, the error still ends up here
            try { Run(); }
            catch (Exception e)
            {
                try { Debug.LogError("[Luaground] could not start: " + e); } catch { }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Run()
        {
            LogFile.Open();
            LogFile.Write(null, Title + ", game version " + GameInfo.Version, false);
            string official = OfficialLoader();
            if (official != null)
            {
                LogFile.Write(null, "not starting: " + official, true);
                LogFile.Flush(true);
                return;
            }
            Settings.Load();
            Game.Check();
            try { LuaCharacter.AllowSaving(); } catch (Exception e) { LogFile.Problem("allowing contraptions to keep Lua items", e); }
            ModLoaderRegistry.AddLoader(new Loader());
            Driver.Ensure();
            LogFile.Flush(true);
        }

        /// <summary>Null while the game only has its empty placeholder, otherwise the reason to leave the field to the official loader.</summary>
        private static string OfficialLoader()
        {
            Type t = typeof(IModLoader).Assembly.GetType("Modding.Lua.LuaModLoader");
            if (t == null) return "this version of the game handles Lua mods in a way this loader does not know.";
            const string here = "the game now has its own Lua mod loader.";
            if (t.BaseType == null || t.BaseType.FullName != "EmptyModLoader") return here;
            var named = Activator.CreateInstance(t) as INamed;
            return named != null && named.Name != null && named.Name.IndexOf("inactive", StringComparison.OrdinalIgnoreCase) >= 0 ? null : here;
        }
    }

    /// <summary>The few non-public members of the game that are needed. Each may be missing after an update; its feature is then left out.</summary>
    internal static class Game
    {
        private const BindingFlags Mine = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private const BindingFlags Shared = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

        private static readonly FieldInfo Set = Field(typeof(CatalogBehaviour), "spawnableSet", Mine, typeof(HashSet<SpawnableAsset>));
        private static readonly FieldInfo ByName = Field(typeof(CatalogBehaviour), "spawnableByName", Mine, typeof(Dictionary<string, SpawnableAsset>));
        private static readonly FieldInfo ByMod = Field(typeof(CatalogBehaviour), "spawnableByMod", Mine, typeof(Dictionary<SpawnableAsset, IModInfo>));
        private static readonly FieldInfo Origin = Field(typeof(SpawnableAsset), "RelevantModMetadata", Mine, typeof(IModInfo));
        private static readonly FieldInfo Inputs = Field(typeof(InputSystem), "Modded", Shared, typeof(Dictionary<string, InputAction>));
        private static readonly FieldInfo Redraw = Field(typeof(ControlSchemeEditorBehaviour), "ShouldReinitialise", Shared, typeof(bool));
        private static readonly MethodInfo Grip = typeof(GripBehaviour).GetMethod("Attach", Mine, null, new[] { typeof(PhysicalBehaviour), typeof(Vector2) }, null);

        private static FieldInfo Field(Type owner, string name, BindingFlags flags, Type type)
        {
            FieldInfo f = owner.GetField(name, flags);
            return f != null && f.FieldType == type ? f : null;
        }

        public static bool HasCatalogue { get { return Set != null && ByName != null; } }

        public static void Check()
        {
            Missing(Set, "CatalogBehaviour.spawnableSet", "characters and weapons cannot be added");
            Missing(ByName, "CatalogBehaviour.spawnableByName", "characters and weapons cannot be added");
            Missing(ByMod, "CatalogBehaviour.spawnableByMod", "saved contraptions will not name the mods they need");
            Missing(Origin, "SpawnableAsset.RelevantModMetadata", "items do not know their mod");
            Missing(Inputs, "InputSystem.Modded", "changed keys of mods may be forgotten");
            Missing(Redraw, "ControlSchemeEditorBehaviour.ShouldReinitialise", "new keys show up in the Controls menu only after a restart");
            Missing(Grip, "GripBehaviour.Attach", "using a held weapon with F drops it");
        }

        private static void Missing(MemberInfo m, string name, string effect)
        {
            if (m == null) LogFile.Write(null, "this game version has no " + name + ": " + effect + ".", true);
        }

        public static HashSet<SpawnableAsset> Spawnables(CatalogBehaviour c) { return Set == null ? null : Set.GetValue(c) as HashSet<SpawnableAsset>; }
        public static Dictionary<string, SpawnableAsset> SpawnableNames(CatalogBehaviour c) { return ByName == null ? null : ByName.GetValue(c) as Dictionary<string, SpawnableAsset>; }
        public static Dictionary<SpawnableAsset, IModInfo> SpawnableMods(CatalogBehaviour c) { return ByMod == null ? null : ByMod.GetValue(c) as Dictionary<SpawnableAsset, IModInfo>; }
        public static void SetMod(SpawnableAsset a, IModInfo mod) { if (Origin != null) Origin.SetValue(a, mod); }
        public static Dictionary<string, InputAction> ModdedInputs { get { return Inputs == null ? null : Inputs.GetValue(null) as Dictionary<string, InputAction>; } }
        public static void RedrawControls() { if (Redraw != null) Redraw.SetValue(null, true); }

        /// <summary>True while Hold runs, so that a weapon can tell it from F.</summary>
        public static bool Giving;

        /// <summary>Puts a thing into a hand at the point where it touches the palm now. The thing keeps its angle.</summary>
        public static bool Hold(GripBehaviour hand, PhysicalBehaviour thing)
        {
            if (Grip == null || !hand || !thing || hand.isHolding || thing.HoldingPositions == null || thing.HoldingPositions.Length == 0) return false;
            float distance;
            Vector2 point = thing.GetNearestLocalHoldingPoint(hand.transform.TransformPoint(hand.GripPosition), out distance);
            Giving = true;
            try { Grip.Invoke(hand, new object[] { thing, point }); } finally { Giving = false; }
            hand.NearestHoldingPos = point;
            return true;
        }
    }
}
