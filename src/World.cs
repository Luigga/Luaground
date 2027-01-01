using System;
using System.Collections.Generic;
using MoonSharp.Interpreter;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Luaground
{
    /// <summary>The mouse, and whether the mod may react to it right now.</summary>
    public static class Pointer
    {
        private static Vector2 last;

        /// <summary>Where the mouse points on the map. Computed fresh, because the game's own value is a frame old for us.</summary>
        public static Vector2 World()
        {
            Camera cam = Global.main ? Global.main.camera : null;
            if (!cam) return last;
            Vector3 p = Input.mousePosition;
            p.z = -cam.transform.position.z;
            return last = cam.ScreenToWorldPoint(p);
        }

        /// <summary>True while keys (and with mouseAction also clicks) belong to a menu, a dialog or a text field.</summary>
        public static bool Blocked(bool mouseAction)
        {
            if (!Global.main || !Global.main.camera || Global.main.GetPausedMenu()) return true;
            if (DialogBox.IsAnyDialogboxOpen || Global.ActiveUiBlock || TriggerEditorBehaviour.IsBeingEdited) return true;
            if (mouseAction && Global.main.UILock) return true;
            EventSystem events = EventSystem.current;
            GameObject chosen = events ? events.currentSelectedGameObject : null;
            return chosen && (chosen.GetComponent<TMP_InputField>() || chosen.GetComponent<InputField>());
        }
    }

    /// <summary>
    /// What an attack leaves alone. A person covers all limbs, cut-off ones too, and whatever it holds or is being given;
    /// an object covers everything it is built of; a limb covers only itself.
    /// </summary>
    public sealed class Filter
    {
        private readonly PersonBehaviour person;
        private readonly PhysicalBehaviour only;
        private readonly Transform root;
        private readonly Transform[] held = new Transform[4];
        private int count;

        public Filter(Handle exclude)
        {
            if (exclude == null) return;
            if (exclude.Kind == "person") person = exclude.Person;
            else
            {
                PhysicalBehaviour b = exclude.Body;
                if (!b) return;
                if (exclude.Kind == "limb" || b.transform.root.GetComponent<PersonBehaviour>()) only = b;
                else root = b.transform.root;
            }
            Refresh();
        }
        public Filter(PersonBehaviour p) { person = p; Refresh(); }

        /// <summary>Looks again at what the person holds. Call it once per tick if the filter is kept.</summary>
        public void Refresh()
        {
            count = 0;
            if (!person) return;
            foreach (LimbBehaviour hand in Anatomy.Of(person).Hands)
            {
                GripBehaviour g = hand ? hand.GripBehaviour : null;
                if (g && g.isHolding && g.CurrentlyHolding) Hold(g.CurrentlyHolding);
            }
            BodyState s = BodyState.Find(person);
            if (s) { Hold(s.Gift(1)); Hold(s.Gift(2)); }
        }
        private void Hold(PhysicalBehaviour b)
        {
            if (!b || count >= held.Length) return;
            Transform t = b.transform.root;
            if (t != person.transform && !t.GetComponent<PersonBehaviour>()) held[count++] = t;      // somebody held by the arm is no shield
        }

        public bool Skips(PhysicalBehaviour b)
        {
            if (!b) return true;
            if (only) return b == only;
            if (!person && !root) return false;
            Transform t = b.transform.root;
            if (person && t == person.transform || root && t == root) return true;
            for (int i = 0; i < count; i++) if (held[i] == t) return true;
            return false;
        }
        /// <summary>For searches that only look for people: excluding a limb or a held thing means its person.</summary>
        internal bool Skips(PersonBehaviour p)
        {
            if (person) return p == person;
            if (!only) return false;
            LimbBehaviour l = only.GetComponent<LimbBehaviour>();
            return l && l.Person == p;
        }
    }

    /// <summary>One thing that a ray, a projectile or a dash has met. Thing is null for walls and ground.</summary>
    internal struct Touch
    {
        public Vector2 Point, Normal;
        public PhysicalBehaviour Thing;
        public float Distance;
    }

    /// <summary>Searches in the physics world without garbage. The buffers are shared, so results are copied out before anything else runs.</summary>
    internal static class Reach
    {
        public static readonly int Things = LayerMask.GetMask("Objects", "CollidingDebris", "Debris");
        public static readonly int Walls = LayerMask.GetMask("Bounds");
        public static readonly int Solid = LayerMask.GetMask("Objects", "Bounds", "CollidingDebris");
        /// <summary>What stops something that flies. Splinters do not.</summary>
        private static readonly int Targets = LayerMask.GetMask("Objects");
        private const int WallLayer = 11;

        private static readonly Collider2D[] found = new Collider2D[1024];
        private static readonly RaycastHit2D[] hits = new RaycastHit2D[256];
        private static readonly HashSet<PhysicalBehaviour> seen = new HashSet<PhysicalBehaviour>();
        private static readonly Stack<List<PhysicalBehaviour>> spare = new Stack<List<PhysicalBehaviour>>();

        public static bool IsWall(Collider2D c) { return c.gameObject.layer == WallLayer; }

        /// <summary>The living game object behind a collider, or null.</summary>
        public static PhysicalBehaviour Body(Collider2D c)
        {
            if (!c || !Global.main) return null;
            PhysicalBehaviour b;
            if (!Global.main.PhysicalObjectsInWorldByTransform.TryGetValue(c.transform, out b))
            {
                Rigidbody2D rb = c.attachedRigidbody;
                if (!rb || !Global.main.PhysicalObjectsInWorldByTransform.TryGetValue(rb.transform, out b)) return null;
            }
            return Alive(b) ? b : null;
        }
        public static bool Alive(PhysicalBehaviour b) { return b && !b.isDisintegrated && b.rigidbody; }

        // A list is taken for the time of one call; a mod function that runs meanwhile gets another one.
        public static List<PhysicalBehaviour> Take() { return spare.Count > 0 ? spare.Pop() : new List<PhysicalBehaviour>(64); }
        public static void Return(List<PhysicalBehaviour> list) { list.Clear(); if (spare.Count < 16) spare.Push(list); }

        public static void Circle(Vector2 centre, float radius, Filter f, List<PhysicalBehaviour> into)
        {
            Collect(Physics2D.OverlapCircleNonAlloc(centre, radius, found, Things), f, into);
        }
        /// <summary>Everything that touches a thick line. An area, not a cast: a cast forgets what it starts in.</summary>
        public static void Line(Vector2 a, Vector2 b, float width, Filter f, List<PhysicalBehaviour> into)
        {
            Vector2 d = b - a;
            float angle = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;
            Collect(Physics2D.OverlapBoxNonAlloc((a + b) * 0.5f, new Vector2(Mathf.Max(d.magnitude, width), width), angle, found, Things), f, into);
        }
        public static void Box(Vector2 centre, Vector2 size, Filter f, List<PhysicalBehaviour> into)
        {
            Collect(Physics2D.OverlapBoxNonAlloc(centre, size, 0f, found, Things), f, into);
        }
        private static void Collect(int n, Filter f, List<PhysicalBehaviour> into)
        {
            seen.Clear();
            for (int i = 0; i < n; i++)
            {
                PhysicalBehaviour b = Body(found[i]);
                found[i] = null;
                if (b && seen.Add(b) && (f == null || !f.Skips(b))) into.Add(b);
            }
            seen.Clear();
        }

        public static bool InWall(Vector2 p, float radius) { return Physics2D.OverlapCircle(p, radius, Walls); }

        /// <summary>Is there a wall between two points? Touching it at either end does not count.</summary>
        public static bool Blocked(Vector2 from, Vector2 to)
        {
            Vector2 d = to - from;
            float length = d.magnitude;
            if (length < 0.25f) return false;
            d /= length;
            return Physics2D.Linecast(from + d * 0.1f, to - d * 0.05f, Walls);
        }

        public static bool Wall(Vector2 from, Vector2 direction, float distance, out RaycastHit2D hit)
        {
            hit = Physics2D.Raycast(from, direction, distance, Walls);
            return hit.collider;
        }

        /// <summary>The nearest thing or wall on a line. A thing that covers the start counts, a wall there does not.</summary>
        public static bool Ray(Vector2 from, Vector2 to, Filter f, out Touch touch)
        {
            touch = new Touch();
            Vector2 d = to - from;
            float length = d.magnitude;
            Vector2 dir = length > 0.0001f ? d / length : Vector2.right;
            int n = Physics2D.OverlapPointNonAlloc(from, found, Solid & ~Walls);
            for (int i = 0; i < n; i++)
            {
                PhysicalBehaviour b = Body(found[i]);
                found[i] = null;
                if (!b || f != null && f.Skips(b)) continue;
                touch = new Touch { Point = from, Normal = -dir, Thing = b };
                return true;
            }
            if (length <= 0.0001f) return false;
            n = Physics2D.RaycastNonAlloc(from, dir, hits, length, Solid);
            bool any = false;
            for (int i = 0; i < n; i++)
            {
                RaycastHit2D h = hits[i];
                if (any && h.distance >= touch.Distance) continue;
                PhysicalBehaviour b = null;
                if (!IsWall(h.collider))
                {
                    b = Body(h.collider);               // null for something that is not in the game yet, or not any more
                    if (!b || f != null && f.Skips(b)) continue;
                }
                touch = new Touch { Point = h.point, Normal = h.normal, Thing = b, Distance = h.distance };
                any = true;
            }
            return any;
        }

        /// <summary>Walks a circle along a line and reports every thing on the way, the ones it starts in too. Walls are not included.</summary>
        public static void Sweep(Vector2 from, Vector2 dir, float distance, float radius, Filter f, List<Touch> into)
        {
            int n = Physics2D.OverlapCircleNonAlloc(from, radius, found, Targets);
            for (int i = 0; i < n; i++)
            {
                PhysicalBehaviour b = Body(found[i]);
                found[i] = null;
                if (b && !f.Skips(b)) Insert(into, new Touch { Point = b.GetClosestPointTo(from), Normal = -dir, Thing = b });
            }
            if (distance <= 0f) return;
            n = Physics2D.CircleCastNonAlloc(from, radius, dir, hits, distance, Targets);
            for (int i = 0; i < n; i++)
            {
                PhysicalBehaviour b = Body(hits[i].collider);
                if (b && !f.Skips(b)) Insert(into, new Touch { Point = hits[i].point, Normal = hits[i].normal, Thing = b, Distance = hits[i].distance });
            }
        }
        private static void Insert(List<Touch> list, Touch t)
        {
            int i = list.Count;
            while (i > 0 && list[i - 1].Distance > t.Distance) i--;
            list.Insert(i, t);
        }

        /// <summary>Nearest first. Insertion sort: short lists, no garbage.</summary>
        public static void Sort(List<PhysicalBehaviour> list, Vector2 centre)
        {
            EnsureKeys(list.Count);
            for (int i = 0; i < list.Count; i++)
            {
                PhysicalBehaviour b = list[i];
                float d = (b.GetClosestPointTo(centre) - centre).sqrMagnitude;
                int j = i;
                for (; j > 0 && keys[j - 1] > d; j--) { keys[j] = keys[j - 1]; list[j] = list[j - 1]; }
                keys[j] = d; list[j] = b;
            }
        }
        private static float[] keys = new float[256];
        private static void EnsureKeys(int n) { if (keys.Length < n) keys = new float[n * 2]; }
    }

    /// <summary>Own dice: the game restarts Unity's random numbers with every object it creates.</summary>
    internal static class Dice
    {
        private static readonly System.Random random = new System.Random();
        public static float Value { get { return (float)random.NextDouble(); } }
        public static double Between(double a, double b) { return a + (b - a) * random.NextDouble(); }
        public static bool Chance(float p) { return p > 0f && (p >= 1f || Value < p); }
    }

    /// <summary>Puts items on the map the way the toolbox does, so undo, copy and save work with them.</summary>
    internal static class Spawner
    {
        /// <param name="with">undo takes the thing away together with this person, instead of on its own</param>
        public static GameObject Spawn(string item, Vector2 at, bool flipped, PersonBehaviour with = null)
        {
            if (!Global.main || !CatalogBehaviour.Main) return null;
            SpawnableAsset asset = ModdingApi.FindSpawnable(item);
            if (!asset) asset = Resources.Load<SpawnableAsset>("SpawnableAssets/" + item);
            if (!asset) return null;
            GameObject go;
            if (asset.InstantiateOverride != null) go = asset.InstantiateOverride(at, ref flipped);
            else go = asset.Prefab ? UnityEngine.Object.Instantiate(asset.Prefab, at, Quaternion.identity) : null;
            if (!go) return null;
            if (flipped)
            {
                Vector3 s = go.transform.localScale;
                s.x = -s.x;
                go.transform.localScale = s;
            }
            bool joined = with && Join(with, go);
            if (!joined) go.AddComponent<DeregisterBehaviour>();        // on a joined thing it would delete the person's entry
            go.AddComponent<TexturePackApplier>();
            go.AddComponent<AudioSourceTimeScaleBehaviour>();
            go.AddComponent<SerialiseInstructions>().OriginalSpawnableAsset = asset;
            go.name = asset.name;
            CatalogBehaviour.SpawnedGameObjects.Add(go);
            if (!joined) UndoControllerBehaviour.RegisterAction(new ObjectCreationAction(go));
            try { ModdingApi.Events.OnItemSpawned.Invoke(new UserSpawnEventArgs(go, asset)); }
            catch (Exception e) { LogFile.Problem("a listener of the spawn event", e); }
            return go;
        }

        private static bool Join(PersonBehaviour with, GameObject go)
        {
            if (go.GetComponentInChildren<DestroyableBehaviour>()) return false;        // when it breaks, the game puts the pieces in place of the whole entry
            IUndoableAction a;
            if (!UndoControllerBehaviour.FindRelevantAction(with.gameObject, out a)) return false;
            var made = a as ObjectCreationAction;
            var pasted = a as PasteLoadAction;
            if (made != null) made.RelevantObjects.Add(go);
            else if (pasted != null) pasted.RelevantObjects.Add(go);
            else return false;
            return true;
        }

        public static PhysicalBehaviour MainBody(GameObject go)
        {
            PhysicalBehaviour b = go.GetComponent<PhysicalBehaviour>();
            return b ? b : go.GetComponentInChildren<PhysicalBehaviour>();
        }
    }

    /// <summary>The Lua table "world".</summary>
    public static class World
    {
        private static readonly string[] strike = { "force", "damage", "heat", "fire", "shock", "slice", "destroy", "exclude", "walls" };
        private static readonly string[] blastNames = Join("x", "y", "radius"), lineNames = Join("x1", "y1", "x2", "y2", "width");
        private static string[] Join(params string[] own)
        {
            var all = new List<string>(own);
            all.AddRange(strike);
            return all.ToArray();
        }

        public static void Install(ModHost host)
        {
            Keeper.Ensure();
            var w = new Table(host.Box.Script);
            host.Box.Script.Globals["world"] = w;
            Action<string, Func<CallbackArguments, DynValue>> add = (name, f) => host.Box.Add(w, name, f);

            // ---- questions
            add("mouse", a => ModHost.XY(Pointer.World()));
            add("time", a => DynValue.NewNumber(Time.time));
            add("paused", a => DynValue.NewBoolean(!Global.main || Global.main.Paused || Global.main.GetPausedMenu()));
            add("random", a =>
            {
                float lo = Args.Num(a, 0, "a", 0f, float.MinValue, float.MaxValue), hi = Args.Num(a, 1, "b", 1f, float.MinValue, float.MaxValue);
                return DynValue.NewNumber(Dice.Between(lo, hi));
            });
            add("view", a =>
            {
                Camera cam = Global.main ? Global.main.camera : null;
                if (!cam) return Numbers(0, 0, 0, 0);
                Vector3 c = cam.transform.position;
                float high = cam.orthographicSize * 2f;
                return Numbers(c.x, c.y, high * cam.aspect, high);
            });
            add("people", a => People(host, Args.Point(a, 0), Args.Num(a, 2, "radius", 0f, Args.FarAway), new Filter(Exclude(a, 3))));
            add("objects", a => Objects(host, Args.Point(a, 0), Args.Num(a, 2, "radius", 0f, Args.FarAway), new Filter(Exclude(a, 3))));
            add("at", a => Give(host, At(Args.Point(a, 0))));
            add("ray", a =>
            {
                Touch t;
                return Reach.Ray(Args.Point(a, 0), Args.Point(a, 2), new Filter(Exclude(a, 4)), out t) ? Table(host, t) : DynValue.Nil;
            });
            add("ground", a => Ground(Args.Point(a, 0)));

            // ---- attacks
            add("blast", a => Blast(host, Needed(a, "world.blast", blastNames)));
            add("line", a => Line(host, Needed(a, "world.line", lineNames)));
            add("pull", a => { Pull(Needed(a, "world.pull", "x", "y", "radius", "force", "spin", "hold", "exclude")); return DynValue.Nil; });
            add("projectile", a => Projectile.Launch(host, Needed(a, "world.projectile", "x", "y", "vx", "vy", "radius", "life", "gravity", "pierce",
                "home", "turn", "exclude", "hit", "step", "done")));
            add("explode", a => { Explode(Args.Point(a, 0), Args.Num(a, 2, "size", 0.5f, 0f, 1f)); return DynValue.Nil; });
            add("lightning", a => { Lightning(host, Needed(a, "world.lightning", "x1", "y1", "x2", "y2", "color", "width", "damage", "exclude")); return DynValue.Nil; });

            // ---- time
            add("freeze", a =>
            {
                Table t = Args.Options(a, 0, "world.freeze", "seconds", "x", "y", "radius", "exclude");
                bool area = t != null && !t.Get("radius").IsNil();
                TimeStop.Begin(host, Args.Num(t, "seconds", 5f, 0f, 3600f), area ? new Vector2(Args.Need(t, "x"), Args.Need(t, "y")) : Vector2.zero,
                    area ? Args.Need(t, "radius", 0f) : float.PositiveInfinity, new Filter(t == null ? null : Args.Thing(t, "exclude")));
                return DynValue.Nil;
            });
            add("unfreeze", a => { TimeStop.End(host); return DynValue.Nil; });
            add("slowmo", a => { SlowMotion.Begin(host, Args.Num(a, 0, "scale", 0.05f, 1f), Args.Num(a, 1, "seconds", 1f, 0f, 600f)); return DynValue.Nil; });

            // ---- the rest
            add("shake", a =>
            {
                float strength = Args.Num(a, 0, "strength", 0f, 5f) * host.Shake;
                CameraShakeBehaviour shaker = CameraShakeBehaviour.main;
                if (!shaker || !Global.main) return DynValue.Nil;
                bool somewhere = a.Count > 2 && !a[1].IsNil();
                shaker.Shake(strength, somewhere ? Args.Point(a, 1) : (Vector2)shaker.transform.position, somewhere ? 0.25f : 0f);
                return DynValue.Nil;
            });
            add("spawn", a =>
            {
                string item = Args.Text(a, 0, "itemName");
                GameObject go = Spawner.Spawn(item, Args.Point(a, 1), Args.Flag(a, 3, false));
                if (!go) { if (Global.main) host.Log("world.spawn: there is no item called \"" + item + "\""); return DynValue.Nil; }
                PersonBehaviour p = go.GetComponent<PersonBehaviour>();
                return p ? Give(host, p) : Give(host, Spawner.MainBody(go));
            });
            add("notify", a => { if (Global.main) ModdingApi.Notify(Args.Text(a, 0, "text", 200)); return DynValue.Nil; });

            host.Step += dt => Projectile.Tick(host, dt);
            host.MapChanged += () =>
            {
                Projectile.EndAll(host, true);
                TimeStop.End(host);
                SlowMotion.End(host);
                Combat.Forget();
            };
            host.Stopped += () =>
            {
                Projectile.EndAll(host, false);
                TimeStop.End(host);
                SlowMotion.End(host);
            };
        }

        // ------------------------------------------------------------------ helpers for this and other files

        /// <summary>Lua value for a thing that was just found; its place is noted, so that pos() works after it is gone.</summary>
        internal static DynValue Give(ModHost host, UnityEngine.Object thing)
        {
            DynValue v = host.Wrap(thing);
            Handle h = Args.ToHandle(v);
            if (h == null) return v;
            if (h.Target is PersonBehaviour) h.LastPosition = Bodies.Chest((PersonBehaviour)h.Target);
            else if (h.Target is PhysicalBehaviour) h.LastPosition = ((PhysicalBehaviour)h.Target).transform.position;
            return v;
        }

        /// <summary>{ x, y, nx, ny, thing, distance }</summary>
        internal static DynValue Table(ModHost host, Touch t)
        {
            var hit = new Table(host.Box.Script);
            hit["x"] = (double)t.Point.x; hit["y"] = (double)t.Point.y;
            hit["nx"] = (double)t.Normal.x; hit["ny"] = (double)t.Normal.y;
            hit["distance"] = (double)t.Distance;
            if (t.Thing) hit["thing"] = Give(host, t.Thing);
            return DynValue.NewTable(hit);
        }

        internal static Table Needed(CallbackArguments a, string what, params string[] allowed)
        {
            Table t = Args.Options(a, 0, what, allowed);
            if (t == null) throw new ScriptRuntimeException(what + " needs a { name = value } table");
            return t;
        }

        private static DynValue Numbers(double a, double b, double c, double d)
        {
            return DynValue.NewTuple(DynValue.NewNumber(a), DynValue.NewNumber(b), DynValue.NewNumber(c), DynValue.NewNumber(d));
        }

        private static Handle Exclude(CallbackArguments a, int i)
        {
            if (a.Count <= i || a[i].IsNil()) return null;
            Handle h = Args.ToHandle(a[i]);
            if (h == null) throw new ScriptRuntimeException("exclude must be a person, limb or object");
            return h;
        }

        // ------------------------------------------------------------------ questions

        private static DynValue People(ModHost host, Vector2 at, float radius, Filter spare)
        {
            var list = new List<DynValue>();
            var far = new List<float>();
            foreach (AliveBehaviour living in AliveBehaviour.AliveByTransform.Values)
            {
                var p = living as PersonBehaviour;
                if (!p || spare.Skips(p)) continue;
                float d = float.PositiveInfinity;
                foreach (LimbBehaviour l in p.Limbs)
                    if (Anatomy.Usable(l)) d = Mathf.Min(d, ((Vector2)l.transform.position - at).sqrMagnitude);
                if (!(d <= radius * radius)) continue;
                int i = far.Count;
                while (i > 0 && far[i - 1] > d) i--;
                far.Insert(i, d);
                list.Insert(i, Give(host, p));
            }
            return host.List(list);
        }

        private static DynValue Objects(ModHost host, Vector2 at, float radius, Filter spare)
        {
            var bodies = Reach.Take();
            try
            {
                Reach.Circle(at, radius, spare, bodies);
                Reach.Sort(bodies, at);
                var list = new List<DynValue>(Mathf.Min(bodies.Count, 100));
                for (int i = 0; i < bodies.Count && i < 100; i++) list.Add(Give(host, bodies[i]));
                return host.List(list);
            }
            finally { Reach.Return(bodies); }
        }

        private static PhysicalBehaviour At(Vector2 p)
        {
            var bodies = Reach.Take();
            try
            {
                Reach.Circle(p, 0.01f, null, bodies);
                if (bodies.Count == 0) Reach.Circle(p, 0.25f, null, bodies);
                Reach.Sort(bodies, p);
                return bodies.Count > 0 ? bodies[0] : null;
            }
            finally { Reach.Return(bodies); }
        }

        private static DynValue Ground(Vector2 p)
        {
            for (int i = 0; i < 40 && Physics2D.OverlapPoint(p, Reach.Walls); i++) p.y += 0.5f;     // starts inside the ground: climb out first
            RaycastHit2D hit;
            return Reach.Wall(p, Vector2.down, 100f, out hit) ? DynValue.NewNumber(hit.point.y) : DynValue.Nil;
        }

        // ------------------------------------------------------------------ attacks

        private static Blow ReadBlow(ModHost host, Table t)
        {
            float less = Mathf.Min(1f, host.Damage);            // a player who wants weaker techniques also loses fewer limbs
            return new Blow
            {
                Force = Args.Num(t, "force", 8f, -95f, 95f),
                Damage = Args.Num(t, "damage", 20f, 0f, 1000f) * host.Damage,
                Heat = Args.Num(t, "heat", 0f, -300f, 3000f),
                Fire = Args.Num(t, "fire", 0f, 0f, 1f),
                Shock = Args.Num(t, "shock", 0f, 0f, 500f),
                Slice = Args.Num(t, "slice", 0f, 0f, 1f) * less,
                Destroy = Args.Num(t, "destroy", 0f, 0f, 1f) * less,
            };
        }

        private static DynValue Blast(ModHost host, Table t)
        {
            var centre = new Vector2(Args.Need(t, "x"), Args.Need(t, "y"));
            float radius = Args.Num(t, "radius", 3f, 0.05f, 500f);
            Blow blow = ReadBlow(host, t);
            bool walls = Args.Flag(t, "walls", true);
            var spare = new Filter(Args.Thing(t, "exclude"));
            var bodies = Reach.Take();
            try
            {
                int count = 0;
                Reach.Circle(centre, radius, spare, bodies);
                foreach (PhysicalBehaviour b in bodies)
                {
                    if (!Reach.Alive(b)) continue;              // an earlier hit may have taken it along
                    Vector2 near = b.GetClosestPointTo(centre), middle = b.rigidbody.worldCenterOfMass;
                    if (walls && Reach.Blocked(centre, near) && Reach.Blocked(centre, middle)) continue;
                    Vector2 away = middle - centre;
                    away = away.sqrMagnitude > 0.0001f ? away.normalized : Vector2.up;
                    Combat.Strike(b, near, away, 1f - Mathf.Clamp01(Vector2.Distance(near, centre) / radius), ref blow);
                    count++;
                }
                return DynValue.NewNumber(count);
            }
            finally { Reach.Return(bodies); }
        }

        private static DynValue Line(ModHost host, Table t)
        {
            var from = new Vector2(Args.Need(t, "x1"), Args.Need(t, "y1"));
            var to = new Vector2(Args.Need(t, "x2"), Args.Need(t, "y2"));
            float width = Args.Num(t, "width", 0.5f, 0.02f, 100f);
            Blow blow = ReadBlow(host, t);
            bool walls = Args.Flag(t, "walls", true);
            var spare = new Filter(Args.Thing(t, "exclude"));
            Vector2 dir = to - from;
            float length = dir.magnitude;
            dir = length > 0.0001f ? dir / length : Vector2.right;
            RaycastHit2D wall;
            if (walls && length > 0.0001f && Reach.Wall(from, dir, length, out wall)) length = wall.distance;
            to = from + dir * length;
            var bodies = Reach.Take();
            try
            {
                int count = 0;
                Reach.Line(from, to, width, spare, bodies);
                foreach (PhysicalBehaviour b in bodies)
                {
                    if (!Reach.Alive(b)) continue;
                    float along = Mathf.Clamp(Vector2.Dot(b.rigidbody.worldCenterOfMass - from, dir), 0f, length);
                    Combat.Strike(b, b.GetClosestPointTo(from + dir * along), dir, 1f, ref blow);
                    count++;
                }
                return DynValue.NewNumber(count);
            }
            finally { Reach.Return(bodies); }
        }

        private static void Pull(Table t)
        {
            const float step = 0.02f;
            var centre = new Vector2(Args.Need(t, "x"), Args.Need(t, "y"));
            float radius = Args.Num(t, "radius", 6f, 0.05f, 500f);
            float force = Args.Num(t, "force", 20f, -2000f, 2000f) * step, spin = Args.Num(t, "spin", 0f, -2000f, 2000f) * step;
            bool hold = Args.Flag(t, "hold", false);
            var spare = new Filter(Args.Thing(t, "exclude"));
            var bodies = Reach.Take();
            try
            {
                Reach.Circle(centre, radius, spare, bodies);
                foreach (PhysicalBehaviour b in bodies)
                {
                    Rigidbody2D rb = b.rigidbody;
                    if (rb.bodyType != RigidbodyType2D.Dynamic) continue;
                    Vector2 to = centre - rb.worldCenterOfMass;
                    float d = to.magnitude;
                    Vector2 dv = Vector2.zero;
                    if (d > 0.001f)
                    {
                        to /= d;
                        float near = Mathf.Clamp01(d / 0.6f);           // no trembling in the middle
                        dv = to * (force * (force > 0f ? near : 1f)) + new Vector2(-to.y, to.x) * (spin * near);
                    }
                    if (hold) dv += rb.velocity * -0.08f - Physics2D.gravity * (rb.gravityScale * step);
                    Motion.Add(b, dv);
                }
            }
            finally { Reach.Return(bodies); }
        }

        private static void Explode(Vector2 at, float size)
        {
            if (!Global.main) return;
            var big = size < 0.34f ? ExplosionCreator.EffectSize.Small : size < 0.67f ? ExplosionCreator.EffectSize.Medium : ExplosionCreator.EffectSize.Large;
            ExplosionCreator.Explode(new ExplosionCreator.ExplosionParameters((uint)Mathf.RoundToInt(Mathf.Lerp(12f, 48f, size)), at,
                Mathf.Lerp(3f, 24f, size), Mathf.Lerp(1.5f, 12f, size), true, big, Mathf.Lerp(0f, 0.15f, size)));
        }

        private static void Lightning(ModHost host, Table t)
        {
            var from = new Vector2(Args.Need(t, "x1"), Args.Need(t, "y1"));
            var to = new Vector2(Args.Need(t, "x2"), Args.Need(t, "y2"));
            Color color = Args.Color(t, "color", "#aaddff");
            float width = Args.Num(t, "width", 1f, 0.05f, 20f), damage = Args.Num(t, "damage", 0f, 0f, 1000f) * host.Damage;
            var spare = new Filter(Args.Thing(t, "exclude"));
            if (!Global.main) return;
            DrawBolt(from, to, color, 0.12f * width);
            if (damage <= 0f) return;
            var bodies = Reach.Take();
            try
            {
                Reach.Circle(to, 0.6f, spare, bodies);
                if (bodies.Count == 0) return;
                Reach.Sort(bodies, to);
                PhysicalBehaviour struck = bodies[0];
                Combat.Hit(struck, struck.GetClosestPointTo(to), from - to, damage, DamageType.Burn);
                if (Reach.Alive(struck)) Combat.Charge(struck, Mathf.Min(damage * 0.3f, 40f));
            }
            finally { Reach.Return(bodies); }
        }

        /// <summary>Borrows the game's bolt from its pool, but not its path: that one wanders and would rarely end where the mod wants it.</summary>
        private static void DrawBolt(Vector2 from, Vector2 to, Color color, float width)
        {
            SimpleLightningEmitterBehaviour emitter = SimpleLightningEmitterBehaviour.Instance;
            if (!emitter || !emitter.PoolableLightningPrefab || !PoolGenerator.Instance) return;
            GameObject go = PoolGenerator.Instance.RequestPrefab(emitter.PoolableLightningPrefab, from);
            LineRenderer line;
            if (!go || !go.TryGetComponent(out line)) return;
            bolt[0] = from;
            bolt[bolt.Length - 1] = to;
            Split(0, bolt.Length - 1, Mathf.Clamp(Vector2.Distance(from, to) * 0.12f, 0.05f, 1.2f));
            line.positionCount = bolt.Length;
            line.SetPositions(bolt);
            line.widthMultiplier = width;
            line.startColor = line.endColor = color;
        }
        private static readonly Vector3[] bolt = new Vector3[64];
        private static void Split(int a, int b, float bend)
        {
            if (b - a < 2) return;
            int m = (a + b) / 2;
            Vector3 way = bolt[b] - bolt[a];
            bolt[m] = Vector3.Lerp(bolt[a], bolt[b], (m - a) / (float)(b - a)) + new Vector3(-way.y, way.x, 0f).normalized * (float)Dice.Between(-bend, bend);
            Split(a, m, bend * 0.55f);
            Split(m, b, bend * 0.55f);
        }
    }
}
