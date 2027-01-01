using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace Luaground
{
    /// <summary>
    /// Runs what must go on, and must be undone, whatever happens to a mod or to the map: slow motion, time stops and fires with a time limit.
    /// It survives a change of map; if it is destroyed, everything is released.
    /// </summary>
    internal sealed class Keeper : MonoBehaviour
    {
        private static Keeper instance;

        public static void Ensure()
        {
            if (instance) return;
            var go = new GameObject("Luaground keeper");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<Keeper>();
        }

        private void Update()
        {
            try { SlowMotion.Tick(); } catch (Exception e) { LogFile.Problem("slow motion", e); }
        }
        private void FixedUpdate()
        {
            try { TimeStop.Tick(); } catch (Exception e) { LogFile.Problem("time stop", e); }
            try { Fires.Tick(); } catch (Exception e) { LogFile.Problem("fires", e); }
        }
        private void OnDestroy()
        {
            try { TimeStop.EndAll(); } catch (Exception e) { LogFile.Problem("time stop", e); }
            try { SlowMotion.End(); } catch (Exception e) { LogFile.Problem("slow motion", e); }
        }
    }

    /// <summary>world.slowmo. The game moves its clock towards a private target value, so that is what has to be changed; pausing still works.</summary>
    internal static class SlowMotion
    {
        private static readonly FieldInfo target = typeof(Global).GetField("timeScaleTarget", BindingFlags.Instance | BindingFlags.NonPublic);
        private static ModHost owner;
        private static float scale, left;
        private static float under, underLeft;      // a longer one that goes on when a short one in the middle of it is over
        private static bool on, complained;

        public static void Begin(ModHost h, float s, float seconds)
        {
            if (!Global.main) return;
            if (target == null)
            {
                if (!complained) h.Log("slow motion does not work with this version of the game");
                complained = true;
                return;
            }
            if (on && owner == h && s < 1f && seconds > 0f && left > seconds)
            {
                if (left > underLeft) { under = scale; underLeft = left; }
            }
            else if (owner != h || s >= 1f || seconds <= 0f || seconds >= underLeft) underLeft = 0f;
            owner = h; scale = s; left = seconds; on = true;
            if (seconds <= 0f) End(); else Write(Now);
        }
        public static void End(ModHost h) { if (on && owner == h) End(); }
        public static void End()
        {
            if (!on) return;
            on = false; owner = null; underLeft = 0f;
            if (Global.main) Write(1f);
            else Time.timeScale = 1f;               // the map is gone and nobody else would put it back
        }

        public static void Tick()
        {
            if (!on) return;
            if (!Global.main) { End(); return; }
            if (!Global.main.Paused && !Global.main.GetPausedMenu())
            {
                float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
                left -= dt; underLeft -= dt;
            }
            if (left <= 0f && underLeft > 0f) { scale = under; left = underLeft; underLeft = 0f; }
            if (left <= 0f) End(); else Write(Now);     // again and again: the player's slow motion key overwrites it
        }
        private static float Now { get { return underLeft > 0f ? Mathf.Min(scale, under) : scale; } }

        private static void Write(float s)
        {
            float own = Global.main.SlowMotion ? Mathf.Clamp(UserPreferenceManager.Current.SlowMotionSpeed / 100f, 0.01f, 1f) : 1f;
            target.SetValue(Global.main, Mathf.Min(s, own));
        }
    }

    /// <summary>world.freeze and thing:freeze. Frozen things are made static through the game's own counter and get their speed back afterwards.</summary>
    internal static class TimeStop
    {
        private sealed class Request
        {
            public ModHost Host;
            public Vector2 Centre;
            public float Radius, Until;
            public Filter Spare;                    // null for a single thing
            public PhysicalBehaviour Only;
        }
        private struct Held { public Vector2 V; public float W; public PhysicalBehaviour Body; }

        private static readonly List<Request> requests = new List<Request>();
        private static readonly Dictionary<Rigidbody2D, Held> held = new Dictionary<Rigidbody2D, Held>();
        private static readonly List<Rigidbody2D> free = new List<Rigidbody2D>();

        public static void Begin(ModHost h, float seconds, Vector2 centre, float radius, Filter spare)
        {
            if (seconds <= 0f) return;
            requests.Add(new Request { Host = h, Centre = centre, Radius = radius, Until = Time.time + seconds, Spare = spare });
            Tick();
        }
        public static void Begin(ModHost h, float seconds, PhysicalBehaviour only)
        {
            requests.RemoveAll(r => r.Only == only && r.Host == h);
            if (seconds > 0f) requests.Add(new Request { Host = h, Until = Time.time + seconds, Only = only });
            Tick();
        }
        public static void End(ModHost h) { if (requests.RemoveAll(r => r.Host == h) > 0) Tick(); }
        public static void EndAll() { requests.Clear(); Tick(); }

        /// <summary>Do this mod's projectiles stand still here?</summary>
        public static bool Stops(ModHost h, Vector2 p)
        {
            foreach (Request r in requests) if (r.Host == h && r.Spare != null && Inside(r, p)) return true;
            return false;
        }

        /// <summary>Is this person standing still? Nobody thinks or fights then.</summary>
        public static bool Holds(PersonBehaviour p)
        {
            if (held.Count == 0 || !p) return false;
            foreach (LimbBehaviour l in p.Limbs)
                if (l && l.HasBrain && l.PhysicalBehaviour && l.PhysicalBehaviour.rigidbody && held.ContainsKey(l.PhysicalBehaviour.rigidbody)) return true;
            return false;
        }

        /// <summary>A push on a frozen thing takes effect when time goes on.</summary>
        public static void Change(Rigidbody2D rb, Vector2 v, bool add)
        {
            Held s;
            if (!held.TryGetValue(rb, out s)) return;
            s.V = Vector2.ClampMagnitude(add ? s.V + v : v, 95f);
            held[rb] = s;
        }
        public static bool Speed(Rigidbody2D rb, out Vector2 v)
        {
            Held s;
            bool yes = held.TryGetValue(rb, out s);
            v = s.V;
            return yes;
        }

        private static bool Inside(Request r, Vector2 p) { return float.IsInfinity(r.Radius) || (p - r.Centre).sqrMagnitude <= r.Radius * r.Radius; }

        private static bool Wanted(PhysicalBehaviour b)
        {
            for (int i = 0; i < requests.Count; i++)
            {
                Request r = requests[i];
                if (r.Spare == null ? r.Only == b : Inside(r, b.transform.position) && !r.Spare.Skips(b)) return true;
            }
            return false;
        }

        /// <summary>Every physics step: things that appear or are thrown into a stopped place stop too, and what the exempt person picks up moves again.</summary>
        public static void Tick()
        {
            if (requests.Count == 0 && held.Count == 0) return;
            for (int i = requests.Count - 1; i >= 0; i--)
            {
                Request r = requests[i];
                if (Time.time >= r.Until || r.Spare == null && !Reach.Alive(r.Only)) requests.RemoveAt(i);
                else if (r.Spare != null) r.Spare.Refresh();
            }

            foreach (KeyValuePair<Rigidbody2D, Held> kv in held)
                if (!kv.Key || !Reach.Alive(kv.Value.Body) || !Wanted(kv.Value.Body)) free.Add(kv.Key);
            for (int i = 0; i < free.Count; i++) Release(free[i]);
            free.Clear();

            if (requests.Count == 0 || !Global.main) return;
            List<PhysicalBehaviour> all = Global.main.PhysicalObjectsInWorld;
            for (int i = 0; i < all.Count; i++)
            {
                PhysicalBehaviour b = all[i];
                if (!Reach.Alive(b)) continue;
                Rigidbody2D rb = b.rigidbody;
                // never anything that is static already: releasing it later would set it loose
                if (rb.bodyType != RigidbodyType2D.Dynamic || !rb.simulated || held.ContainsKey(rb) || !Wanted(b)) continue;
                held[rb] = new Held { V = rb.velocity, W = rb.angularVelocity, Body = b };
                FreezeStackController.RequestFreeze(rb);
            }
        }

        private static void Release(Rigidbody2D rb)
        {
            Held s;
            if (!held.TryGetValue(rb, out s)) return;
            held.Remove(rb);
            if (!rb) return;
            FreezeStackController.RequestUnfreeze(rb);
            if (rb.bodyType != RigidbodyType2D.Dynamic) return;     // the player froze it as well
            LimbBehaviour l = s.Body ? s.Body.GetComponent<LimbBehaviour>() : null;
            if (l) Grace.Give(l.Person, 0.5f);
            rb.velocity = s.V;
            rb.angularVelocity = s.W;
        }
    }

    /// <summary>thing:burn(seconds)</summary>
    internal static class Fires
    {
        private struct Fire { public PhysicalBehaviour Body; public float Until; }
        private static readonly List<Fire> list = new List<Fire>();

        public static void Light(PhysicalBehaviour b, float seconds)
        {
            list.RemoveAll(f => f.Body == b);
            if (seconds <= 0f) { PutOut(b); return; }
            Combat.Ignite(b, b.transform.position);
            list.Add(new Fire { Body = b, Until = Time.time + seconds });
        }
        private static void PutOut(PhysicalBehaviour b)
        {
            if (!Reach.Alive(b)) return;
            if (b.OnFire) b.Extinguish();
            b.BurnIntensity = 0f;
        }
        public static void Tick()
        {
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (Time.time < list[i].Until && list[i].Body) continue;
                PhysicalBehaviour b = list[i].Body;
                list.RemoveAt(i);
                PutOut(b);
            }
        }
    }
}
