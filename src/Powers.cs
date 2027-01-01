using System;
using System.Collections.Generic;
using System.Linq;
using MoonSharp.Interpreter;
using UnityEngine;

namespace Luaground
{
    /// <summary>mod.power{...}</summary>
    internal sealed class PowerDef
    {
        public static readonly string[] Options = { "id", "name", "description", "icon", "start", "hold", "stop" };

        public ModItems Owner;
        public string Id, Name, Description;
        public Sprite Icon;
        public Hook Start, Hold, Stop;
        public int Slot;

        public static void Define(ModItems m, Table t)
        {
            string id = Items.Id(t, "mod.power"), what = "mod.power " + id;
            var d = new PowerDef { Owner = m, Id = id, Name = Items.Label(t, what), Description = Args.Text(t, "description", "") };
            // the toolbar would nest a power that is called like its own fold-out without end
            if (d.Name.EndsWith(" powers", StringComparison.OrdinalIgnoreCase)) throw new ScriptRuntimeException(what + ": name must not end with \" powers\"");
            d.Start = Hook.From(m.Host, t, "start", what);
            d.Hold = Hook.From(m.Host, t, "hold", what);
            d.Stop = Hook.From(m.Host, t, "stop", what);
            if (d.Start == null && d.Hold == null) throw new ScriptRuntimeException(what + ": start or hold is needed");
            string icon = Args.Text(t, "icon", null);
            d.Icon = icon == null ? Catalogue.PlainPicture(154) : Assets.Sprite(m.Host, icon, 100f, new Vector2(0.5f, 0.5f));
            Powers.Add(d, what);
        }
    }

    /// <summary>
    /// A tool of the game that hands everything over to Lua. The game finds tools by the name of their class,
    /// so there is one class per power, further down.
    /// </summary>
    public abstract class LuaPower : ToolBehaviour
    {
        [NonSerialized] internal bool Down;

        // The game stops handling the mouse for a whole frame if one of these fails, so they only take notes.
        public override void OnToolChosen() { Down = false; }
        public override void OnToolUnchosen() { Down = false; }
        public override void OnSelect() { Down = true; Powers.Pressed(this); }
        public override void OnHold() { }
        public override void OnFixedHold() { }
        public override void OnDeselect() { Down = false; }
    }

    internal static class Powers
    {
        private sealed class Group { public ModItems Owner; public string Name; public PowerDef Last; }

        private const int MaxPowers = 32, MaxGroups = 8;
        private static readonly PowerDef[] Slots = new PowerDef[MaxPowers];
        private static readonly Group[] Groups = new Group[MaxGroups];
        private static readonly Type[] PowerTypes = {
            typeof(LuaPower00), typeof(LuaPower01), typeof(LuaPower02), typeof(LuaPower03), typeof(LuaPower04), typeof(LuaPower05), typeof(LuaPower06), typeof(LuaPower07),
            typeof(LuaPower08), typeof(LuaPower09), typeof(LuaPower10), typeof(LuaPower11), typeof(LuaPower12), typeof(LuaPower13), typeof(LuaPower14), typeof(LuaPower15),
            typeof(LuaPower16), typeof(LuaPower17), typeof(LuaPower18), typeof(LuaPower19), typeof(LuaPower20), typeof(LuaPower21), typeof(LuaPower22), typeof(LuaPower23),
            typeof(LuaPower24), typeof(LuaPower25), typeof(LuaPower26), typeof(LuaPower27), typeof(LuaPower28), typeof(LuaPower29), typeof(LuaPower30), typeof(LuaPower31)
        };
        private static readonly Type[] GroupTypes = {
            typeof(LuaPowerGroup0), typeof(LuaPowerGroup1), typeof(LuaPowerGroup2), typeof(LuaPowerGroup3),
            typeof(LuaPowerGroup4), typeof(LuaPowerGroup5), typeof(LuaPowerGroup6), typeof(LuaPowerGroup7)
        };
        private static ToolLibrary done;
        private static bool dirty, any;

        private static PowerDef pressed, running;
        private static LuaPower pressedBy, tool;
        private static Vector2 pressedAt, from;

        // ------------------------------------------------------------------ the toolbar

        public static void Add(PowerDef d, string what)
        {
            int slot = Array.IndexOf(Slots, null);
            if (slot < 0) throw new ScriptRuntimeException(what + ": all mods together can have at most " + MaxPowers + " powers");
            if (Slots.Any(s => s != null && s.Owner == d.Owner && (s.Id == d.Id || s.Name == d.Name))) throw new ScriptRuntimeException(what + ": the id or name is used twice");
            if (!Groups.Any(g => g != null && g.Owner == d.Owner))
            {
                int free = Array.IndexOf(Groups, null);
                if (free < 0) throw new ScriptRuntimeException(what + ": at most " + MaxGroups + " mods with powers can run at once");
                string name = d.Owner.Host.Name.Replace("<", "") + " powers";
                if (Groups.Any(g => g != null && g.Name == name)) name = d.Owner.Host.Id + " powers";
                Groups[free] = new Group { Owner = d.Owner, Name = name };
            }
            d.Slot = slot;
            Slots[slot] = d;
            dirty = any = true;
        }

        public static void Remove(ModItems m)
        {
            Release(m);
            if (!Groups.Any(g => g != null && g.Owner == m)) return;
            ToolControllerBehaviour tools = Global.main ? Global.main.ToolControllerBehaviour : null;
            LuaPower current = tools ? tools.CurrentTool as LuaPower : null;
            if (current && OwnerOf(current) == m) tools.SetTool(0);     // before its entry goes
            for (int i = 0; i < MaxPowers; i++) if (Slots[i] != null && Slots[i].Owner == m) Slots[i] = null;
            for (int i = 0; i < MaxGroups; i++) if (Groups[i] != null && Groups[i].Owner == m) Groups[i] = null;
            any = Slots.Any(s => s != null);
            dirty = true;
            Sync();
        }

        /// <summary>Called every frame: a new map has a new toolbar, and the game forgets our classes while it starts.</summary>
        public static void Sync()
        {
            ToolLibrary lib = ToolLibrary.Instance;
            if (!lib || !dirty && (!any || ReferenceEquals(lib, done))) return;
            if (!Global.main || !Global.main.ToolControllerBehaviour || !Global.main.ToolControllerBehaviour.CurrentTool) return;
            done = lib; dirty = false;
            lib.Powers.RemoveAll(e => e.Type != null && e.Type.StartsWith("LuaPower", StringComparison.Ordinal));
            foreach (Type t in PowerTypes) ToolLibrary.ModdedTypes.Add(t);
            foreach (Type t in GroupTypes) ToolLibrary.ModdedTypes.Add(t);
            for (int g = 0; g < MaxGroups; g++)
            {
                if (Groups[g] == null) continue;
                ModItems m = Groups[g].Owner;
                PowerDef[] own = Slots.Where(s => s != null && s.Owner == m).ToArray();
                if (own.Length == 1) { lib.Powers.Add(new ToolLibrary.Tool(own[0].Name, own[0].Description, own[0].Icon, PowerTypes[own[0].Slot].Name)); continue; }
                Sprite icon = m.Category ? m.Category.Icon : own[0].Icon;
                lib.Powers.Add(new ToolLibrary.Tool(Groups[g].Name, "Hold the mouse over it for the list. A click takes the one used last.", icon, GroupTypes[g].Name));
                foreach (PowerDef d in own) lib.Powers.Add(new ToolLibrary.Tool(d.Name, d.Description, d.Icon, PowerTypes[d.Slot].Name, Groups[g].Name));
            }
            lib.BroadcastCollectionChange();
            UISoundBehaviour.Refresh();
        }

        // ------------------------------------------------------------------ using them

        private static Group GroupOf(LuaPower p) { int i = Array.IndexOf(GroupTypes, p.GetType()); return i < 0 ? null : Groups[i]; }
        private static PowerDef DefOf(LuaPower p)
        {
            int i = Array.IndexOf(PowerTypes, p.GetType());
            if (i >= 0) return Slots[i];
            Group g = GroupOf(p);
            return g == null ? null : g.Last ?? Slots.FirstOrDefault(s => s != null && s.Owner == g.Owner);
        }
        private static ModItems OwnerOf(LuaPower p) { PowerDef d = DefOf(p); return d == null ? null : d.Owner; }

        internal static void Pressed(LuaPower p)
        {
            try
            {
                pressed = DefOf(p);
                pressedBy = p;
                pressedAt = Pointer.World();
            }
            catch (Exception e) { LogFile.Problem("a power", e); }
        }

        /// <summary>Runs in the frame of the mod, never inside the game's mouse handling.</summary>
        public static void Frame(ModItems m, float dt)
        {
            if (pressed != null && pressed.Owner == m)
            {
                PowerDef d = pressed;
                pressed = null;
                End();
                foreach (Group g in Groups) if (g != null && g.Owner == m) g.Last = d;
                running = d; tool = pressedBy; from = pressedAt;        // before start: stop must follow even if start fails
                if (d.Start != null) d.Start.Call(DynValue.NewNumber(from.x), DynValue.NewNumber(from.y));
            }
            if (running == null || running.Owner != m) return;
            bool held = tool && tool.Down && Global.main && Global.main.ToolControllerBehaviour && Global.main.ToolControllerBehaviour.CurrentTool == tool
                && InputSystem.Held("drag") && !Pointer.Blocked(false);
            if (!held) { End(); return; }
            if (dt <= 0 || running.Hold == null) return;
            Vector2 at = Pointer.World();
            running.Hold.Call(DynValue.NewNumber(at.x), DynValue.NewNumber(at.y), DynValue.NewNumber(dt), DynValue.NewNumber(from.x), DynValue.NewNumber(from.y));
        }

        /// <summary>The map or the mod goes away.</summary>
        public static void Release(ModItems m)
        {
            if (pressed != null && pressed.Owner == m) pressed = null;
            if (running != null && running.Owner == m) End();
        }

        private static void End()
        {
            PowerDef d = running;
            running = null;
            if (d == null || d.Stop == null) return;
            Vector2 at = Pointer.World();
            d.Stop.Call(DynValue.NewNumber(at.x), DynValue.NewNumber(at.y), DynValue.NewNumber(from.x), DynValue.NewNumber(from.y));
        }
    }

    public sealed class LuaPower00 : LuaPower { }
    public sealed class LuaPower01 : LuaPower { }
    public sealed class LuaPower02 : LuaPower { }
    public sealed class LuaPower03 : LuaPower { }
    public sealed class LuaPower04 : LuaPower { }
    public sealed class LuaPower05 : LuaPower { }
    public sealed class LuaPower06 : LuaPower { }
    public sealed class LuaPower07 : LuaPower { }
    public sealed class LuaPower08 : LuaPower { }
    public sealed class LuaPower09 : LuaPower { }
    public sealed class LuaPower10 : LuaPower { }
    public sealed class LuaPower11 : LuaPower { }
    public sealed class LuaPower12 : LuaPower { }
    public sealed class LuaPower13 : LuaPower { }
    public sealed class LuaPower14 : LuaPower { }
    public sealed class LuaPower15 : LuaPower { }
    public sealed class LuaPower16 : LuaPower { }
    public sealed class LuaPower17 : LuaPower { }
    public sealed class LuaPower18 : LuaPower { }
    public sealed class LuaPower19 : LuaPower { }
    public sealed class LuaPower20 : LuaPower { }
    public sealed class LuaPower21 : LuaPower { }
    public sealed class LuaPower22 : LuaPower { }
    public sealed class LuaPower23 : LuaPower { }
    public sealed class LuaPower24 : LuaPower { }
    public sealed class LuaPower25 : LuaPower { }
    public sealed class LuaPower26 : LuaPower { }
    public sealed class LuaPower27 : LuaPower { }
    public sealed class LuaPower28 : LuaPower { }
    public sealed class LuaPower29 : LuaPower { }
    public sealed class LuaPower30 : LuaPower { }
    public sealed class LuaPower31 : LuaPower { }
    public sealed class LuaPowerGroup0 : LuaPower { }
    public sealed class LuaPowerGroup1 : LuaPower { }
    public sealed class LuaPowerGroup2 : LuaPower { }
    public sealed class LuaPowerGroup3 : LuaPower { }
    public sealed class LuaPowerGroup4 : LuaPower { }
    public sealed class LuaPowerGroup5 : LuaPower { }
    public sealed class LuaPowerGroup6 : LuaPower { }
    public sealed class LuaPowerGroup7 : LuaPower { }
}
