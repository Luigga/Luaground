using System.Collections.Generic;
using MoonSharp.Interpreter;
using UnityEngine;

namespace Luaground
{
    /// <summary>world.projectile: an invisible flying circle. Effects that follow it make it visible.</summary>
    internal sealed class Projectile : FxItem
    {
        private const int Most = 40;
        private static readonly List<Projectile> all = new List<Projectile>();
        private static readonly Stack<List<Touch>> spare = new Stack<List<Touch>>();

        private Vector2 at, speed;
        private float radius, left, gravity, turn;
        private int pierce;
        private bool moved, inWall;
        private Handle home;
        private Filter skip;
        private DynValue hit, step, done;
        private readonly HashSet<Transform> met = new HashSet<Transform>();     // every person and every object is hit once

        public static DynValue Launch(ModHost host, Table t)
        {
            var at = new Vector2(Args.Need(t, "x"), Args.Need(t, "y"));
            var speed = Vector2.ClampMagnitude(new Vector2(Args.Need(t, "vx"), Args.Need(t, "vy")), 400f);
            float radius = Args.Num(t, "radius", 0.15f, 0.02f, 20f), life = Args.Num(t, "life", 4f, 0.02f, 120f);
            float gravity = Args.Num(t, "gravity", 0f, -20f, 20f), turn = Args.Num(t, "turn", 180f, 0f, 36000f);
            int pierce = (int)Args.Num(t, "pierce", 0f, 0f, 10000f);
            Handle home = Args.Thing(t, "home"), exclude = Args.Thing(t, "exclude");
            DynValue hit = Args.Func(t, "hit"), step = Args.Func(t, "step"), done = Args.Func(t, "done");

            int count = 0;
            for (int i = 0; i < all.Count; i++) if (all[i].Host == host && !all[i].Gone) count++;

            var go = new GameObject("Luaground projectile");
            go.transform.position = at;
            go.AddComponent<Optout>();
            Projectile p = go.AddComponent<Projectile>();
            p.Host = host;
            p.at = at; p.speed = speed; p.radius = radius; p.left = life; p.gravity = gravity; p.turn = turn; p.pierce = pierce;
            p.home = home; p.skip = new Filter(exclude); p.hit = hit; p.step = step; p.done = done;
            p.inWall = Reach.InWall(at, 0.01f);         // one that starts in the ground may fly out of it
            p.Aim();
            DynValue handle = host.Wrap(p, "fx");
            if (count >= Most || !Global.main) { p.done = null; p.End(); }      // dropped: it never flew, so nothing ends either
            else all.Add(p);
            return handle;
        }

        public override Vector2 Position { get { return at; } }
        public override void Move(Vector2 p)
        {
            if (Gone) return;
            at = p; moved = true;
            inWall = Reach.InWall(at, 0.01f);
            if (this) transform.position = at;
        }
        public override void Turn(float deg)
        {
            float v = speed.magnitude;
            speed = new Vector2(Mathf.Cos(deg * Mathf.Deg2Rad), Mathf.Sin(deg * Mathf.Deg2Rad)) * v;
            Aim();
        }
        public override void Size(float s) { radius = Mathf.Clamp(s * 0.5f, 0.02f, 20f); }
        public override void Stop(float fade) { End(); }

        private float Angle { get { return Mathf.Atan2(speed.y, speed.x) * Mathf.Rad2Deg; } }
        private void Aim() { if (this && speed.sqrMagnitude > 0.0001f) transform.rotation = Quaternion.Euler(0f, 0f, Angle); }

        /// <summary>The only way to end. Gone is set first, so that done() runs once even if it stops the projectile itself.</summary>
        private void End()
        {
            if (Gone) return;
            Gone = true;
            DynValue f = done;
            hit = step = done = null;
            home = null;
            if (this) Destroy(gameObject);
            if (f != null) Host.Call(f, DynValue.NewNumber(at.x), DynValue.NewNumber(at.y));
        }

        public static void EndAll(ModHost host, bool callDone)
        {
            for (int i = all.Count - 1; i >= 0; i--)
            {
                if (i >= all.Count) continue;           // a done() may have changed the list
                Projectile p = all[i];
                if (p.Host != host) continue;
                if (!callDone) p.done = null;
                p.End();
            }
            all.RemoveAll(p => p.Gone);
        }

        public static void Tick(ModHost host, float dt)
        {
            int n = all.Count;                          // what is launched meanwhile starts with the next step
            if (n == 0) return;
            bool gone = false;
            for (int i = 0; i < n && i < all.Count; i++)
            {
                Projectile p = all[i];
                if (p.Host != host) continue;
                if (!p.Gone && !p) p.End();             // something destroyed its object
                if (!p.Gone && !TimeStop.Stops(host, p.at)) p.Fly(dt);
                gone |= p.Gone;
            }
            if (gone) all.RemoveAll(IsGone);
        }
        private static readonly System.Predicate<Projectile> IsGone = p => p.Gone;

        private bool HomeAt(out Vector2 p)
        {
            p = Vector2.zero;
            if (home == null) return false;
            var item = home.Target as FxItem;
            if (item) { p = item.Position; return !item.Gone; }
            if (home.Kind == "person")
            {
                PersonBehaviour who = home.Person;
                if (!who || !Anatomy.Of(who).Core) return false;
                p = Bodies.Chest(who);
                return true;
            }
            PhysicalBehaviour b = home.Body;
            if (!b) return false;
            p = b.transform.position;
            return true;
        }

        private void Fly(float dt)
        {
            left -= dt;
            if (left <= 0f) { End(); return; }

            speed += Physics2D.gravity * (gravity * dt);
            Vector2 goal;
            if (HomeAt(out goal) && (goal - at).sqrMagnitude > 0.01f && speed.sqrMagnitude > 0.0001f)
            {
                float now = Angle, want = Mathf.Atan2(goal.y - at.y, goal.x - at.x) * Mathf.Rad2Deg;
                float a = Mathf.MoveTowardsAngle(now, want, turn * dt) * Mathf.Deg2Rad;
                speed = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * speed.magnitude;
            }

            float way = speed.magnitude * dt;
            Vector2 dir = way > 0.00001f ? speed.normalized : Vector2.right;
            if (inWall && !Reach.InWall(at, 0.01f)) inWall = false;

            // Walls count for the middle only, so that a big one can skim over the ground; it stops when its edge gets there.
            RaycastHit2D wall = new RaycastHit2D();
            bool blocked = !inWall && way > 0f && Reach.Wall(at, dir, way + radius, out wall);
            float free = blocked ? Mathf.Clamp(wall.distance - radius, 0f, way) : way;

            moved = false;
            List<Touch> touches = spare.Count > 0 ? spare.Pop() : new List<Touch>(16);
            try
            {
                skip.Refresh();
                Reach.Sweep(at, dir, free, radius, skip, touches);
                Vector2 start = at;
                for (int i = 0; i < touches.Count; i++)
                {
                    Touch t = touches[i];
                    if (!Reach.Alive(t.Thing) || !met.Add(t.Thing.transform.root)) continue;
                    at = start + dir * t.Distance;
                    if (Ask(t)) { if (Gone || moved) break; continue; }
                    if (Gone || moved) break;
                    if (pierce-- > 0) continue;
                    End();
                    break;
                }
                if (Gone) return;
                if (!moved)
                {
                    at = start + dir * free;
                    if (blocked)
                    {
                        bool on = Ask(new Touch { Point = wall.point, Normal = wall.normal, Distance = wall.distance });
                        if (Gone) return;
                        if (!on) { End(); return; }
                        if (!moved) { at = wall.point + dir * 0.05f; inWall = true; }
                    }
                }
            }
            finally { touches.Clear(); spare.Push(touches); }

            if (!this) { End(); return; }
            transform.position = at;
            Aim();
            if (step == null) return;
            if (Host.Call(step, DynValue.NewNumber(at.x), DynValue.NewNumber(at.y), DynValue.NewNumber(Angle), DynValue.NewNumber(dt)) == null) step = null;
        }

        /// <summary>true = the mod wants it to fly on. Without a hit function every touch ends it, or uses up one "pierce".</summary>
        private bool Ask(Touch t)
        {
            if (hit == null) return false;
            DynValue r = Host.Call(hit, World.Table(Host, t));
            return r != null && r.CastToBool();
        }
    }
}
