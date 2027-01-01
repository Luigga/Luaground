using System;
using System.Collections.Generic;
using MoonSharp.Interpreter;
using UnityEngine;

namespace Luaground
{
    /// <summary>The Lua methods of persons, limbs and objects, and the same things for the other source files.</summary>
    public static class Bodies
    {
        // ------------------------------------------------------------------ for the other files

        /// <summary>The character's own skin; null = the game's. person:skin() of a mod comes back to this one.</summary>
        public static void SetSkin(PersonBehaviour p, Texture2D skin, float scale)
        {
            if (!p) return;
            string needed;
            if (skin && !BodyState.SkinFits(p, skin, scale, out needed))
            {
                LogFile.Write("loader", "the skin \"" + skin.name + "\" is " + skin.width + " x " + skin.height + " pixels, but scale=" + scale + " needs " + needed, true);
                return;
            }
            if (skin || BodyState.Find(p)) BodyState.Of(p).OwnSkin(skin, scale);
        }
        public static void SetOverlay(ModHost h, PersonBehaviour p, string slot, OverlaySpec spec)
        {
            if (p && (spec != null || BodyState.Find(p))) BodyState.Of(p).Wear(h, slot, spec);
        }
        /// <summary>The character's own strength, as factors of the original body. All 1 = the original body.</summary>
        public static void SetStats(PersonBehaviour p, float health, float strength, float regen, float speed, float armor)
        {
            if (p) BodyState.Of(p).OwnStats(health, strength, regen, speed, armor);
        }
        /// <summary>The palm. n: 1 = front hand, 2 = back hand. If it is gone: the other one, or the chest.</summary>
        public static Vector2 Hand(PersonBehaviour p, int n)
        {
            if (!p) return Vector2.zero;
            LimbBehaviour[] hands = Anatomy.Of(p).Hands;
            LimbBehaviour l = hands[n == 2 ? 1 : 0];
            if (!Anatomy.Usable(l)) l = hands[n == 2 ? 0 : 1];
            if (!Anatomy.Usable(l)) return Chest(p);
            return l.GripBehaviour ? (Vector2)l.transform.TransformPoint((Vector2)l.GripBehaviour.GripPosition) : (Vector2)l.transform.position;
        }
        public static int Facing(PersonBehaviour p)
        {
            if (!p) return 1;
            BodyState s = BodyState.Find(p);
            return s ? s.Facing : Anatomy.Left(p) ? -1 : 1;
        }
        public static Vector2 Chest(PersonBehaviour p)
        {
            if (!p) return Vector2.zero;
            LimbBehaviour l = Anatomy.Of(p).Core;
            return l ? l.transform.position : p.transform.position;
        }
        /// <summary>Who has this in a hand, or is being given it right now.</summary>
        public static PersonBehaviour Holder(PhysicalBehaviour item)
        {
            if (!item) return null;
            List<LimbBehaviour> limbs = LimbBehaviourManager.Limbs;
            for (int i = 0; i < limbs.Count; i++)
            {
                LimbBehaviour l = limbs[i];
                GripBehaviour g = l ? l.GripBehaviour : null;
                if (!g || !l.Person) continue;
                if (g.isHolding && g.CurrentlyHolding == item) return l.Person;
                BodyState s = BodyState.Find(l.Person);
                if (s && (s.Gift(1) == item || s.Gift(2) == item)) return l.Person;
            }
            return null;
        }
        /// <summary>Undoes everything that was changed about this person.</summary>
        public static void Forget(PersonBehaviour p)
        {
            BodyState s = BodyState.Find(p);
            if (s) s.Forget();
        }

        // ------------------------------------------------------------------ Lua

        private static readonly string[] dashNames = { "hit", "done", "ghost" }, statNames = { "health", "strength", "regen", "speed", "armor" };
        private static DynValue Yes(bool b) { return DynValue.NewBoolean(b); }
        private static DynValue Number(double d) { return DynValue.NewNumber(d); }

        public static void Install(ModHost host)
        {
            BodyState.AllowSaving();
            var peace = new Peace();
            var shines = new Shines();
            Persons(host, peace);
            Things(host, peace, shines);
            host.MapChanged += () => { peace.Clear(); shines.Clear(); Anatomy.Forget(); };
            host.Stopped += () =>
            {
                BodyState.Release(host);
                peace.Clear();
                shines.Clear();
            };
        }

        // A question: answers "gone" (or the last known place) when the person is no more.
        private static void Ask(ModHost host, string name, DynValue gone, Func<PersonBehaviour, CallbackArguments, DynValue> f)
        {
            host.Method("person", name, (h, a) => { PersonBehaviour p = h.Person; return p ? f(p, a) : gone; });
        }
        private static void Place(ModHost host, string name, Func<PersonBehaviour, CallbackArguments, Vector2> f)
        {
            host.Method("person", name, (h, a) => { PersonBehaviour p = h.Person; if (p) h.LastPosition = f(p, a); return ModHost.XY(h.LastPosition); });
        }

        private static int HandNumber(CallbackArguments a, int i) { return Args.Num(a, i, "hand", 1f, 1f, 2f) >= 1.5f ? 2 : 1; }

        private static void Persons(ModHost host, Peace peace)
        {
            // ---- questions
            Ask(host, "exists", DynValue.False, (p, a) => Yes(Anatomy.Of(p).Core));
            Ask(host, "alive", DynValue.False, (p, a) => Yes(p.IsAlive()));
            Ask(host, "awake", DynValue.False, (p, a) => Yes(Awake(p)));
            Place(host, "pos", (p, a) => Chest(p));
            Place(host, "head", (p, a) => { LimbBehaviour l = Anatomy.Of(p)[Anatomy.Head]; return l ? (Vector2)l.transform.position : Chest(p); });
            Place(host, "hand", (p, a) => Hand(p, HandNumber(a, 1)));
            Place(host, "feet", (p, a) => Feet(p));
            Ask(host, "facing", Number(1), (p, a) => Number(Facing(p)));
            host.Method("person", "velocity", (h, a) =>
            {
                PersonBehaviour p = h.Person;
                if (a.Count > 1)
                {
                    Vector2 v = Args.Point(a, 1);
                    if (p) Carrier.SetVelocity(Anatomy.Of(p), v);
                    return DynValue.Nil;
                }
                LimbBehaviour core = p ? Anatomy.Of(p).Core : null;
                return ModHost.XY(core ? Speed(core.PhysicalBehaviour) : Vector2.zero);
            });
            Ask(host, "scale", Number(1), (p, a) => Number(Mathf.Abs(p.transform.localScale.y)));
            Ask(host, "health", Number(0), (p, a) => Number(p.IsAlive() ? BodyState.HealthOf(p) : 0f));
            host.Method("person", "limbs", (h, a) =>
            {
                var list = new List<DynValue>(14);
                PersonBehaviour p = h.Person;
                if (p) foreach (LimbBehaviour l in Anatomy.Of(p).Limbs) if (Anatomy.Usable(l)) list.Add(World.Give(host, l.PhysicalBehaviour));
                return host.List(list);
            });
            Ask(host, "limb", DynValue.Nil, (p, a) => { LimbBehaviour l = Anatomy.Of(p).Find(Args.Text(a, 1, "limb")); return l ? World.Give(host, l.PhysicalBehaviour) : DynValue.Nil; });

            // ---- bearing
            Do(host, "face", (p, a) =>
            {
                float dx = Args.Num(a, 1, "x") - Chest(p).x;
                if (Mathf.Abs(dx) > 0.02f && p.IsAlive()) BodyState.Of(p).Face(dx < 0f ? -1 : 1);
            });
            Do(host, "pose", (p, a) =>
            {
                string name = a.Count < 2 || a[1].IsNil() ? null : Args.Text(a, 1, "pose");
                if (name != null && !Poses.Known(name)) throw new ScriptRuntimeException("there is no pose \"" + name + "\" (known: " + Poses.Names + ")");
                BodyState.Of(p, host).Pose(name, Args.Num(a, 2, "seconds", -1f, 0f, 3600f));
            });
            Do(host, "aim", (p, a) => BodyState.Of(p, host).Aim(Args.Point(a, 1), Args.Num(a, 3, "seconds", -1f, 0f, 3600f)));

            // ---- moving
            Do(host, "push", (p, a) => Carrier.AddVelocity(Anatomy.Of(p), Args.Point(a, 1)));
            host.Method("person", "teleport", (h, a) =>
            {
                Vector2 to = Args.Point(a, 1);
                bool keep = Args.Flag(a, 3, false);
                PersonBehaviour p = h.Person;
                return Yes(p && Teleport(p, to, keep));
            });
            Do(host, "dash", (p, a) =>
            {
                Vector2 to = Args.Point(a, 1);
                float speed = Args.Num(a, 3, "speed", 1f, 90f);
                Table t = Args.Options(a, 4, "dash", dashNames);
                DynValue hit = Args.Func(t, "hit"), done = Args.Func(t, "done");
                BodyState.Of(p, host).StartDash(host, to, speed, hit, done, Args.Flag(t, "ghost", false));
            });
            Do(host, "float", (p, a) => BodyState.Of(p, host).Float(Args.Flag(a, 1, true)));

            // ---- harm and healing
            Do(host, "stun", (p, a) => BodyState.Of(p, host).Stun(Args.Num(a, 1, "seconds", 0f, 3600f)));
            Do(host, "wake", (p, a) => BodyState.Of(p).Wake());
            Do(host, "damage", (p, a) =>
            {
                float amount = Args.Num(a, 1, "amount", 0f, 100000f) * host.Damage;
                bool somewhere = a.Count > 2 && !a[2].IsNil();
                Hurt(p, amount, somewhere ? Args.Point(a, 2) : Chest(p), somewhere);
            });
            Do(host, "heal", (p, a) =>
            {
                if (a.Count < 2 || a[1].IsNil()) BodyState.Of(p).HealAll();
                else BodyState.Of(p).HealSome(Args.Num(a, 1, "amount", 0f, 100000f));
            });
            Do(host, "kill", (p, a) => BodyState.Of(p).Kill());
            Do(host, "remove", (p, a) => { Drop(p); UnityEngine.Object.Destroy(p.gameObject); });
            Do(host, "guard", (p, a) => BodyState.Of(p, host).Guard(Args.Num(a, 1, "seconds", -1f, 36000f)));
            Do(host, "stats", (p, a) =>
            {
                Table t = Args.Options(a, 1, "stats", statNames);
                BodyState s = BodyState.Of(p, host);
                if (t == null) s.OwnStats();
                else s.LendStats(Args.Num(t, "health", 1f, 0.05f, 1000f), Args.Num(t, "strength", 1f, 0f, 10f), Args.Num(t, "regen", 1f, 0f, 1000f),
                    Args.Num(t, "speed", 1f, 0.1f, 5f), Args.Num(t, "armor", 1f, 0.05f, 1000f));
            });

            // ---- looks
            Do(host, "skin", (p, a) =>
            {
                Texture2D t = a.Count < 2 || a[1].IsNil() ? null : Assets.Texture(host, Args.Text(a, 1, "image"));
                float scale = Args.Num(a, 2, "scale", 4f, 0.1f, 64f);
                string needed;
                if (t && !BodyState.SkinFits(p, t, scale, out needed))
                {
                    if (!Anatomy.Of(p).Human) return;           // a spider cannot wear it
                    throw new ScriptRuntimeException("skin: " + a[1].String + " is " + t.width + " x " + t.height + " pixels, but scale=" + scale + " needs " + needed);
                }
                BodyState.Of(p, host).LendSkin(t, scale);
            });
            Do(host, "overlay", (p, a) =>
            {
                string slot = Args.Text(a, 1, "slot", 60);
                if (a.Count < 3 || a[2].IsNil()) { SetOverlay(host, p, slot, null); return; }
                if (a[2].Type != DataType.Table) throw new ScriptRuntimeException("overlay: the second argument must be a { name = value } table or nil");
                SetOverlay(host, p, slot, OverlaySpec.Read(host, a[2].Table));
            });
            Do(host, "tint", (p, a) => BodyState.Of(p, host).Tint(a.Count < 2 || a[1].IsNil() ? Color.white : Args.ParseColor(Args.Text(a, 1, "color"), "color")));
            Do(host, "glow", (p, a) =>
            {
                float power = Args.Num(a, 2, "power", 2f, 0f, 8f);
                BodyState.Of(p, host).Shine(a.Count < 2 || a[1].IsNil() ? Color.white : Args.ParseColor(Args.Text(a, 1, "color"), "color"), a.Count < 2 || a[1].IsNil() ? 0f : power);
            });
            Do(host, "hide", (p, a) => BodyState.Of(p, host).Hide(Args.Flag(a, 1, true)));

            // ---- hands
            host.Method("person", "give", (h, a) =>
            {
                string item = Args.Text(a, 1, "itemName");
                int n = HandNumber(a, 2);
                PersonBehaviour p = h.Person;
                if (!p || !Anatomy.Usable(Anatomy.Of(p).Hands[n - 1])) return DynValue.Nil;
                GameObject go = Spawner.Spawn(item, Hand(p, n), Facing(p) < 0, Args.Flag(a, 3, false) ? p : null);
                PhysicalBehaviour b = go ? Spawner.MainBody(go) : null;
                if (!b)
                {
                    if (!go && Global.main) host.Log("give: there is no item called \"" + item + "\"");
                    return DynValue.Nil;
                }
                if (!go.GetComponent<PersonBehaviour>() && b.rigidbody) BodyState.Of(p, host).Give(b, n);
                return World.Give(host, b);
            });
            Ask(host, "held", DynValue.Nil, (p, a) =>
            {
                BodyState s = BodyState.Find(p);
                Anatomy body = Anatomy.Of(p);
                if (a.Count > 1 && !a[1].IsNil()) { int n = HandNumber(a, 1); return World.Give(host, InHand(body, s, n)); }
                PhysicalBehaviour b = InHand(body, s, 1);
                return World.Give(host, b ? b : InHand(body, s, 2));
            });
            Do(host, "drop", (p, a) => Drop(p));
            host.Method("person limb object", "ignore", (h, a) =>
            {
                Handle other = a.Count > 1 ? Args.ToHandle(a[1]) : null;
                if (other == null) throw new ScriptRuntimeException("ignore: the first argument must be a person, limb or object");
                peace.Set(h, other, Args.Flag(a, 2, true));
                return DynValue.Nil;
            });
            host.Method("person", "say", (h, a) =>
            {
                string text = Args.Text(a, 1, "text", 200);
                string color = a.Count > 2 && !a[2].IsNil() ? Args.Text(a, 2, "color") : "#ffffff";
                PersonBehaviour p = h.Person;
                DynValue fx = host.Box.Script.Globals.Get("fx"), shout = fx.Type == DataType.Table ? fx.Table.Get("shout") : DynValue.Nil;
                if (!p || shout.IsNil()) return DynValue.Nil;
                var t = new Table(host.Box.Script);
                t["text"] = text; t["color"] = color; t["follow"] = h.Value;
                t["y"] = 1.05 * Mathf.Abs(p.transform.localScale.y);        // above the head, seen from the chest
                host.Call(shout, DynValue.NewTable(t));
                return DynValue.Nil;
            });
        }
        private static void Do(ModHost host, string name, Action<PersonBehaviour, CallbackArguments> f)
        {
            host.Method("person", name, (h, a) => { PersonBehaviour p = h.Person; if (p) f(p, a); return DynValue.Nil; });
        }

        private static bool Awake(PersonBehaviour p)
        {
            if (!p.IsAlive() || TimeStop.Holds(p)) return false;
            BodyState s = BodyState.Find(p);
            if (s && s.Stunned) return false;
            return p.Consciousness >= Mathf.Max(0.3f, 0.8f - Mathf.Clamp01(p.AdrenalineLevel)) - 0.01f;     // the game's own limit for working muscles
        }

        private static Vector2 Feet(PersonBehaviour p)
        {
            Anatomy a = Anatomy.Of(p);
            LimbBehaviour one = a[Anatomy.FootFront], two = a[Anatomy.Foot];
            if (one && two) return new Vector2((one.transform.position.x + two.transform.position.x) * 0.5f, Mathf.Min(one.transform.position.y, two.transform.position.y));
            if (one || two) return (one ? one : two).transform.position;
            Vector2 lowest = Chest(p);
            foreach (LimbBehaviour l in a.Body) if (l.transform.position.y < lowest.y) lowest = l.transform.position;
            return lowest;
        }

        private static Vector2 Speed(PhysicalBehaviour b)
        {
            Vector2 v;
            return TimeStop.Speed(b.rigidbody, out v) ? v : b.rigidbody.velocity;
        }

        private static PhysicalBehaviour InHand(Anatomy a, BodyState s, int n)
        {
            PhysicalBehaviour b = s ? s.Gift(n) : null;
            return b ? b : a.Held(n);
        }

        private static void Drop(PersonBehaviour p)
        {
            foreach (LimbBehaviour l in Anatomy.Of(p).Hands) if (Anatomy.Usable(l) && l.GripBehaviour && l.GripBehaviour.isHolding) l.GripBehaviour.DropObject();
        }

        /// <summary>Hits the limb at the point. Where that is an arm or a leg the body suffers too, so that 100 kills wherever it lands.</summary>
        private static void Hurt(PersonBehaviour p, float amount, Vector2 at, bool somewhere)
        {
            Anatomy a = Anatomy.Of(p);
            LimbBehaviour core = a.Core, hit = core;
            if (!core || amount <= 0f) return;
            if (somewhere)
            {
                float best = float.PositiveInfinity;
                foreach (LimbBehaviour l in a.Body)
                {
                    float d = (l.PhysicalBehaviour.GetClosestPointTo(at) - at).sqrMagnitude;
                    if (d < best) { best = d; hit = l; }
                }
            }
            Vector2 point = hit.PhysicalBehaviour.GetClosestPointTo(at), out_ = at - (Vector2)core.transform.position;
            Combat.Hit(hit.PhysicalBehaviour, point, out_, amount);
            bool vital = hit.HasBrain || hit.RoughClassification == LimbBehaviour.BodyPart.Torso;
            if (!vital && Anatomy.Usable(core)) Combat.Hit(core.PhysicalBehaviour, core.transform.position, out_, amount);
        }

        /// <summary>The chest goes to the point if the whole body fits there, otherwise as near as possible: first upwards, then sideways.</summary>
        private static bool Teleport(PersonBehaviour p, Vector2 to, bool keepSpeed)
        {
            Anatomy a = Anatomy.Of(p);
            if (!a.Core) return false;
            Vector2 from = a.Core.transform.position;
            for (int side = 0; side < 7; side++)
            {
                float x = (side + 1) / 2 * (side % 2 == 1 ? 0.6f : -0.6f);
                for (int up = 0; up < 8; up++)
                {
                    Vector2 there = to + new Vector2(x, up * 0.3f);
                    if (!Carrier.Fits(a, there - from)) continue;
                    // not through a wall that lies between the wanted place and the one that is free
                    if ((side > 0 || up > 0) && !Reach.InWall(to, 0.01f) && Reach.Blocked(to, there)) continue;
                    Grace.Give(p, 0.5f);
                    Carrier.Move(a, there - from);
                    if (!keepSpeed) Carrier.SetVelocity(a, Vector2.zero);
                    return true;
                }
            }
            return false;
        }

        // ------------------------------------------------------------------ limbs and objects

        private static void Things(ModHost host, Peace peace, Shines shines)
        {
            const string Both = "limb object";
            Action<string, string, Action<PhysicalBehaviour, CallbackArguments>> act = (kinds, name, f) =>
                host.Method(kinds, name, (h, a) => { PhysicalBehaviour b = Body(h); if (b) f(b, a); return DynValue.Nil; });
            Action<string, Action<LimbBehaviour, CallbackArguments>> limb = (name, f) =>
                host.Method("limb", name, (h, a) => { PhysicalBehaviour b = Body(h); LimbBehaviour l = b ? b.GetComponent<LimbBehaviour>() : null; if (l) f(l, a); return DynValue.Nil; });

            host.Method(Both, "exists", (h, a) => Yes(Body(h)));
            host.Method(Both, "pos", (h, a) => { PhysicalBehaviour b = Body(h); if (b) h.LastPosition = b.transform.position; return ModHost.XY(h.LastPosition); });
            host.Method(Both, "angle", (h, a) =>
            {
                PhysicalBehaviour b = Body(h);
                if (a.Count < 2) return Number(b ? Mathf.DeltaAngle(0f, b.transform.eulerAngles.z) : 0f);
                float angle = Args.Num(a, 1, "angle", -100000f, 100000f);
                if (b) { b.transform.rotation = Quaternion.Euler(0f, 0f, angle); Physics2D.SyncTransforms(); }
                return DynValue.Nil;
            });
            host.Method(Both, "velocity", (h, a) =>
            {
                PhysicalBehaviour b = Body(h);
                if (a.Count < 2) return ModHost.XY(b ? Speed(b) : Vector2.zero);
                Vector2 v = Args.Point(a, 1);
                if (b) Motion.Set(b, v);
                return DynValue.Nil;
            });
            act(Both, "push", (b, a) => Push(b, Args.Point(a, 1)));
            act(Both, "spin", (b, a) => { float w = Args.Num(a, 1, "degreesPerSecond", -36000f, 36000f); if (b.rigidbody.bodyType == RigidbodyType2D.Dynamic) b.rigidbody.angularVelocity = w; });
            host.Method(Both, "mass", (h, a) => { PhysicalBehaviour b = Body(h); return Number(b ? b.rigidbody.mass : 0f); });
            host.Method(Both, "person", (h, a) =>
            {
                PhysicalBehaviour b = Body(h);
                if (!b) return DynValue.Nil;
                LimbBehaviour l = b.GetComponent<LimbBehaviour>();
                return World.Give(host, l ? l.Person : Holder(b));
            });
            act(Both, "damage", (b, a) =>
            {
                float amount = Args.Num(a, 1, "amount", 0f, 100000f) * host.Damage;
                Vector2 middle = b.transform.position, at = a.Count > 2 && !a[2].IsNil() ? Args.Point(a, 2) : middle;
                Combat.Hit(b, b.GetClosestPointTo(at), at - middle, amount);
            });
            act(Both, "burn", (b, a) => Fires.Light(b, Args.Num(a, 1, "seconds", 3f, 0f, 3600f)));
            act(Both, "heat", (b, a) => Combat.Heat(b, Args.Num(a, 1, "degrees", -3000f, 3000f)));
            act(Both, "shock", (b, a) => Combat.Charge(b, Args.Num(a, 1, "amount", 0f, 500f)));
            act(Both, "freeze", (b, a) => TimeStop.Begin(host, Args.Num(a, 1, "seconds", 5f, 0f, 3600f), b));
            act(Both, "vanish", (b, a) => Combat.Vanish(b));
            act("object", "break_", (b, a) => Combat.Hit(b, b.transform.position, Vector2.up, 1000f));
            limb("break_", (l, a) => { if (!l.ImmuneToDamage) l.BreakBone(); });
            act(Both, "teleport", (b, a) =>
            {
                Vector2 to = Args.Point(a, 1);
                Transform t = b.GetComponent<LimbBehaviour>() ? b.transform : b.transform.root;      // the parts of a machine stay together
                t.position += (Vector3)(to - (Vector2)b.transform.position);
                Physics2D.SyncTransforms();
            });
            act("object", "remove", (b, a) =>
            {
                if (!b.Deletable) return;
                Transform t = b.transform.root;
                UnityEngine.Object.Destroy(t.GetComponent<PersonBehaviour>() ? b.gameObject : t.gameObject);
            });
            limb("remove", (l, a) => Combat.Vanish(l.PhysicalBehaviour));        // destroying a limb would break the person's own code

            Func<Handle, string> part = h => { LimbBehaviour l = h.Limb; return l ? l.Person ? Anatomy.Of(l.Person).NameOf(l) : l.name : null; };
            host.Method("limb", "part", (h, a) => { string n = part(h); return n == null ? DynValue.Nil : DynValue.NewString(n); });
            host.Method("limb", "alive", (h, a) => { LimbBehaviour l = h.Limb; return Yes(l && l.IsConsideredAlive); });
            limb("slice", (l, a) =>
            {
                if (l.HasJoint || l.ConnectedLimbs == null) { Combat.Slice(l.PhysicalBehaviour); return; }
                foreach (LimbBehaviour n in l.ConnectedLimbs.ToArray()) if (Anatomy.Usable(n)) Combat.Slice(n.PhysicalBehaviour);      // the belly has no joint of its own
            });
            limb("crush", (l, a) => l.Crush());
            limb("breakbone", (l, a) => { if (!l.ImmuneToDamage) l.BreakBone(); });     // the game does not ask, and a broken neck kills
            limb("heal", (l, a) => { if (l.Person) BodyState.Of(l.Person).HealLimb(l); });

            act("object", "glow", (b, a) =>
            {
                bool off = a.Count < 2 || a[1].IsNil();
                Color c = off ? Color.white : Args.ParseColor(Args.Text(a, 1, "color"), "color");
                shines.Set(b, c, off ? 0f : Args.Num(a, 2, "power", 2f, 0f, 8f));
            });
            host.Method("object", "size", (h, a) =>
            {
                PhysicalBehaviour b = Body(h);
                Vector2 s = Vector2.zero;
                if (b)
                {
                    SpriteRenderer r = b.spriteRenderer;
                    Vector3 scale = b.transform.lossyScale;
                    if (r && r.sprite) s = new Vector2(Mathf.Abs(r.sprite.bounds.size.x * scale.x), Mathf.Abs(r.sprite.bounds.size.y * scale.y));
                    else { var c = b.GetComponent<Collider2D>(); if (c) s = c.bounds.size; }
                }
                return ModHost.XY(s);
            });
        }

        private static PhysicalBehaviour Body(Handle h) { PhysicalBehaviour b = h.Body; return Reach.Alive(b) ? b : null; }

        /// <summary>A limb takes the rest of the body along, or a strong push would tear it off.</summary>
        private static void Push(PhysicalBehaviour b, Vector2 v)
        {
            LimbBehaviour l = b.GetComponent<LimbBehaviour>();
            if (!l || !l.Person) { Motion.Add(b, v); return; }
            Grace.Give(l.Person, 0.5f);
            Motion.Add(b, v);
            List<LimbBehaviour> body = Anatomy.Of(l.Person).Body;
            if (!body.Contains(l)) return;
            for (int i = 0; i < body.Count; i++) if (body[i] != l) Motion.Add(body[i].PhysicalBehaviour, v * 0.6f);
        }

        /// <summary>thing:ignore(other, on). Every pair of colliders is asked for once and given back once, as the game counts them.</summary>
        private sealed class Peace
        {
            private sealed class Pact { public object A, B; public Collider2D[] Mine, Theirs; }
            private readonly List<Pact> pacts = new List<Pact>();

            public void Set(Handle a, Handle b, bool on)
            {
                int i = pacts.FindIndex(p => ReferenceEquals(p.A, a.Target) && ReferenceEquals(p.B, b.Target) || ReferenceEquals(p.A, b.Target) && ReferenceEquals(p.B, a.Target));
                if (!on) { if (i >= 0) { Apply(pacts[i], false); pacts.RemoveAt(i); } return; }
                if (i >= 0) return;
                var x = new Pact { A = a.Target, B = b.Target, Mine = Of(a), Theirs = Of(b) };
                if (x.Mine == null || x.Theirs == null || ReferenceEquals(x.A, x.B)) return;
                if (pacts.Count >= 200)
                {
                    pacts.RemoveAll(p => p.A is UnityEngine.Object && !(UnityEngine.Object)p.A || p.B is UnityEngine.Object && !(UnityEngine.Object)p.B);
                    if (pacts.Count >= 2000) return;
                }
                pacts.Add(x);
                Apply(x, true);
            }
            private static Collider2D[] Of(Handle h)
            {
                if (h.Kind == "person") { PersonBehaviour p = h.Person; return p ? p.GetComponentsInChildren<Collider2D>() : null; }
                PhysicalBehaviour b = Body(h);
                if (!b) return null;
                return b.GetComponent<LimbBehaviour>() ? b.GetComponents<Collider2D>() : b.transform.root.GetComponentsInChildren<Collider2D>();
            }
            private static void Apply(Pact p, bool on)
            {
                foreach (Collider2D a in p.Mine) foreach (Collider2D b in p.Theirs) if (a != b) IgnoreCollisionStackController.IgnoreCollisionSubstituteMethod(a, b, on);
            }
            public void Clear() { foreach (Pact p in pacts) Apply(p, false); pacts.Clear(); }
        }

        /// <summary>object:glow(): a second, shining copy of the picture on top.</summary>
        private sealed class Shines
        {
            private readonly Dictionary<PhysicalBehaviour, SpriteRenderer> copies = new Dictionary<PhysicalBehaviour, SpriteRenderer>();

            public void Set(PhysicalBehaviour b, Color c, float power)
            {
                SpriteRenderer r;
                copies.TryGetValue(b, out r);
                if (power <= 0f)
                {
                    if (r) UnityEngine.Object.Destroy(r.gameObject);
                    copies.Remove(b);
                    return;
                }
                SpriteRenderer own = b.spriteRenderer;
                if (!own || !own.sprite) return;
                if (!r)
                {
                    var go = new GameObject("Luaground glow");
                    go.AddComponent<Optout>();
                    go.transform.SetParent(own.transform, false);
                    r = go.AddComponent<SpriteRenderer>();
                    copies[b] = r;
                }
                r.sprite = own.sprite;
                r.flipX = own.flipX; r.flipY = own.flipY;
                r.sortingLayerID = own.sortingLayerID;
                r.sortingOrder = own.sortingOrder + 1;
                r.sharedMaterial = Glow.Material(c, power);
            }
            public void Clear() { foreach (SpriteRenderer r in copies.Values) if (r) UnityEngine.Object.Destroy(r.gameObject); copies.Clear(); }
        }
    }
}
