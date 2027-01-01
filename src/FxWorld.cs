using System;
using System.Collections.Generic;
using UnityEngine;

namespace Luaground
{
    /// <summary>Everything that one mod is showing: the list of effects, their limits and the pieces that are used again.</summary>
    internal sealed class FxWorld
    {
        public const int MaxEffects = 400, MaxLamps = 60, MaxParticles = 3000;
        // bursts and small lights stop here, so that a beam or an aura still gets its place in a big fight
        private const int SmallEffects = 300, SmallLamps = 40;
        public const int ScreenLayer = 16;      // drawn last by its own camera: always bright, no bloom
        private const int LampLayer = 15;       // drawn into the light buffer that the picture is multiplied with

        private static readonly Dictionary<ModHost, FxWorld> worlds = new Dictionary<ModHost, FxWorld>();

        public readonly ModHost Host;
        public readonly FxEmitters Particles;
        private readonly List<FxEffect> items = new List<FxEffect>();
        private readonly Stack<FxSpritePart> sprites = new Stack<FxSpritePart>();
        private readonly Stack<FxLinePart> lines = new Stack<FxLinePart>();
        private readonly Stack<FxTrailPart> trails = new Stack<FxTrailPart>();
        private readonly Stack<FxTextPart> texts = new Stack<FxTextPart>();
        private GameObject root;
        private int lamps, problems;

        public FxWorld(ModHost host)
        {
            Host = host;
            Particles = new FxEmitters(this);
            worlds[host] = this;
            host.Frame += Frame;
            host.MapChanged += Clear;
            host.Stopped += () => { Clear(); Particles.Free(); worlds.Remove(host); };
        }

        public static FxWorld Of(ModHost host)
        {
            FxWorld w;
            return host != null && worlds.TryGetValue(host, out w) ? w : null;
        }

        public Transform Root
        {
            get
            {
                if (!root)
                {
                    root = new GameObject("Luaground effects");
                    root.AddComponent<Optout>();
                }
                return root.transform;
            }
        }

        public static void Simple(Renderer r)
        {
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            r.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
        }

        public bool Room(bool small) { return !Host.IsStopped && Global.main && items.Count < (small ? SmallEffects : MaxEffects); }

        /// <summary>Starts an effect whose values have been filled in and shows its first picture at once.</summary>
        public void Run(FxEffect e)
        {
            FxLoad.Refresh();
            items.Add(e);
            Tick(e, 0f);
        }

        private void Frame(float dt)
        {
            FxLoad.Refresh();
            Particles.Count();
            for (int i = items.Count - 1; i >= 0; i--)
            {
                if (i >= items.Count) continue;         // an effect may clear the list
                FxEffect e = items[i];
                if (e && !e.Gone) Tick(e, dt);
                if (i < items.Count && ReferenceEquals(items[i], e) && (!e || e.Gone))
                {
                    items[i] = items[items.Count - 1];
                    items.RemoveAt(items.Count - 1);
                }
            }
        }

        private void Tick(FxEffect e, float dt)
        {
            try { e.Tick(dt); }
            catch (Exception x)
            {
                if (problems++ < 5) Host.Log("problem in an effect (" + e.GetType().Name + "): " + x);
                e.Finish();
            }
        }

        /// <summary>New words of the same speaker push the older ones up.</summary>
        public void LiftShouts(object speaker, float by)
        {
            for (int i = 0; i < items.Count; i++)
            {
                var s = items[i] as FxShout;
                if (s && !s.Gone && ReferenceEquals(s.Speaker, speaker)) s.LiftTo += by;
            }
        }

        public void Clear()
        {
            for (int i = items.Count - 1; i >= 0; i--)
                try { if ((object)items[i] != null) items[i].Finish(); } catch (Exception x) { Host.Log("problem while clearing effects: " + x.Message); }
            items.Clear();
            Particles.Forget();
            sprites.Clear(); lines.Clear(); trails.Clear(); texts.Clear();
            lamps = 0;
            if (root) UnityEngine.Object.Destroy(root);
            root = null;
        }

        // ------------------------------------------------------------------ pieces. A change of scene destroys them, so each is tested before use.

        private FxSpritePart NextSprite()
        {
            while (sprites.Count > 0)
            {
                FxSpritePart p = sprites.Pop();
                if (p.R) return p;
            }
            return new FxSpritePart(Root);
        }
        public FxSpritePart Sprite(FxLayer layer, int sub, Sprite picture)
        {
            FxSpritePart p = NextSprite();
            p.Use(0, layer, sub, picture);
            return p;
        }
        public FxSpritePart Sprite(FxLayer layer, int sub, FxTex shape) { return Sprite(layer, sub, FxTextures.Sprite(shape)); }

        /// <summary>A sprite that covers the whole view: on the screen itself or right in front of the map's background.</summary>
        public FxSpritePart Screen(bool inFront)
        {
            FxSpritePart p = NextSprite();
            p.Use(inFront ? ScreenLayer : 0, inFront ? FxLayer.Top : FxLayer.Back, 0, FxTextures.Sprite(FxTex.White));
            p.R.sortingOrder = inFront ? 30000 : FxOrder.Shade;
            return p;
        }

        /// <summary>Light for the surroundings; null if there are too many or the player switched lighting off.</summary>
        public FxSpritePart Lamp(Color hue, bool small = false)
        {
            if (!FxLoad.Lighting || lamps >= (small ? SmallLamps : MaxLamps)) return null;
            lamps++;
            FxSpritePart p = NextSprite();
            p.Use(LampLayer, FxLayer.Front, 0, FxTextures.Sprite(FxTex.Lamp));
            p.Shine(LampHue(hue), FxTune.LampFull);
            return p;
        }
        public FxLinePart LampLine(Color hue, int caps)
        {
            if (!FxLoad.Lighting || lamps >= MaxLamps) return null;
            lamps++;
            FxLinePart p = Line(FxLayer.Front, 0, caps, FxCurves.Flat, false);
            p.Go.layer = LampLayer;
            p.Shine(LampHue(hue), FxTune.LampFull, FxTex.Line);
            return p;
        }
        public static Color LampHue(Color hue) { return Glow.Whiter(hue, FxTune.LampWhite); }

        public FxLinePart Line(FxLayer layer, int sub, int caps, AnimationCurve curve, bool loop)
        {
            FxLinePart p = null;
            while (p == null && lines.Count > 0)
            {
                p = lines.Pop();
                if (!p.R) p = null;
            }
            if (p == null) p = new FxLinePart(Root);
            p.Use(0, layer, sub, caps, curve, loop);
            return p;
        }

        public FxTrailPart Trail(FxLayer layer, int sub, Vector2 at, float seconds)
        {
            FxTrailPart p = null;
            while (p == null && trails.Count > 0)
            {
                p = trails.Pop();
                if (!p.R) p = null;
            }
            if (p == null) p = new FxTrailPart(Root);
            p.Use(layer, sub, at, seconds);
            return p;
        }

        public FxTextPart Text(string text, Color color)
        {
            FxTextPart p = null;
            while (p == null && texts.Count > 0)
            {
                p = texts.Pop();
                if (!p.Go) p = null;
            }
            if (p == null) p = new FxTextPart(Root);
            p.Use(text, color);
            return p;
        }

        public void Free(ref FxSpritePart p)
        {
            FxSpritePart x = p;
            p = null;
            if (x == null || !x.R) return;
            x.R.enabled = false;
            sprites.Push(x);
        }
        public void FreeLamp(ref FxSpritePart p)
        {
            if (p == null) return;
            lamps = Math.Max(0, lamps - 1);
            Free(ref p);
        }
        public void Free(ref FxLinePart p)
        {
            FxLinePart x = p;
            p = null;
            if (x == null || !x.R) return;
            x.R.enabled = false;
            x.R.SetPropertyBlock(null);
            lines.Push(x);
        }
        public void FreeLamp(ref FxLinePart p)
        {
            if (p == null) return;
            lamps = Math.Max(0, lamps - 1);
            Free(ref p);
        }
        public void Free(ref FxTrailPart p)
        {
            FxTrailPart x = p;
            p = null;
            if (x == null || !x.R) return;
            x.R.emitting = false;
            x.R.Clear();
            x.R.enabled = false;
            trails.Push(x);
        }
        public void Free(ref FxTextPart p)
        {
            FxTextPart x = p;
            p = null;
            if (x == null || !x.Go) return;
            x.Hide();
            texts.Push(x);
        }
    }

    internal static class FxCurves
    {
        public static readonly AnimationCurve Flat = AnimationCurve.Constant(0f, 1f, 1f);
        public static readonly AnimationCurve Taper = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.35f, 0.72f), new Keyframe(1f, 0f));
        public static readonly AnimationCurve Crescent = new AnimationCurve(new Keyframe(0f, 0f, 3f, 3f), new Keyframe(0.6f, 1f, 0f, 0f), new Keyframe(1f, 0f, -4f, -4f));
        public static readonly AnimationCurve Bolt = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.5f, 0.75f), new Keyframe(1f, 0.45f));
    }

    /// <summary>Something that effects and sounds can stick to. x is mirrored when a person looks to the left.</summary>
    internal sealed class FxFollow
    {
        private readonly PersonBehaviour person;
        private readonly PhysicalBehaviour body;
        private readonly FxItem item;
        private readonly LimbBehaviour limb;
        private PhysicalBehaviour chest;
        private Transform spot;

        private FxFollow(PersonBehaviour p, PhysicalBehaviour b, FxItem i)
        {
            person = p; body = b; item = i;
            if (b) { limb = b.GetComponent<LimbBehaviour>(); spot = b.transform; }
        }

        /// <summary>null if the handle is something that has no place.</summary>
        public static FxFollow Make(Handle h)
        {
            if (h == null) return null;
            var p = h.Target as PersonBehaviour;
            var b = h.Target as PhysicalBehaviour;
            var i = h.Target as FxItem;
            if ((object)p == null && (object)b == null && (object)i == null) return null;
            return new FxFollow(p, b, i);
        }

        public static FxFollow On(PersonBehaviour p) { return new FxFollow(p, null, null); }

        public bool IsPerson { get { return (object)person != null; } }
        public object Key { get { return (object)person ?? (object)body ?? item; } }

        public static bool Usable(PhysicalBehaviour b) { return b && !b.isDisintegrated && b.gameObject.activeInHierarchy; }

        /// <summary>false once the thing is destroyed, disintegrated or finished.</summary>
        public bool Find(out Vector2 at, out int facing)
        {
            at = Vector2.zero;
            facing = 1;
            if ((object)item != null)
            {
                if (!item || item.Gone) return false;
                at = item.Position;
                return true;
            }
            if ((object)body != null)
            {
                if (!Usable(body)) return false;
                at = spot.position;
                if (limb && limb.Person) facing = limb.Person.transform.localScale.x < 0f ? -1 : 1;
                return true;
            }
            if (!person) return false;
            if (!Usable(chest) && !FindChest()) return false;
            at = spot.position;
            facing = person.transform.localScale.x < 0f ? -1 : 1;
            return true;
        }

        private bool FindChest()
        {
            LimbBehaviour[] limbs = person.Limbs;
            if (limbs == null) return false;
            LimbBehaviour best = null;
            foreach (LimbBehaviour l in limbs)
            {
                if (!l || !Usable(l.PhysicalBehaviour)) continue;
                if (l.name == "UpperBody") { best = l; break; }
                if (!best) best = l;
            }
            if (!best) return false;
            chest = best.PhysicalBehaviour;
            spot = chest.transform;
            return true;
        }
    }

    /// <summary>What all drawn effects share: place, following, delay, life and fading.</summary>
    internal abstract class FxEffect : FxItem
    {
        internal FxWorld W;
        internal Vector2 Offset, Drift;         // Offset is the place itself, or relative to what is followed
        internal FxFollow Follow;
        internal FxLayer Layer = FxLayer.Front;
        internal float Life, Wait, FadeOut, FadeIn;
        protected Vector2 At;
        protected float Age, UserAlpha = 1f;
        protected int Facing = 1;
        private bool begun, dropped;
        private float stopTime, stopLeft;

        internal bool Stopping { get; private set; }
        public override Vector2 Position { get { return At; } }

        /// <summary>0 at the start, 1 at the end; for effects without an end it reaches 1 after `seconds`.</summary>
        protected float Progress(float seconds = 1f) { return Life > 0f ? Mathf.Clamp01(Age / Life) : Mathf.Clamp01(Age / seconds); }

        /// <summary>Take the pieces that are needed.</summary>
        protected abstract void Begin();
        /// <summary>Show the effect at At; `shown` is its visibility 0..1.</summary>
        protected abstract void Draw(float dt, float shown);
        /// <summary>Give all pieces back. Also runs if Begin failed half way.</summary>
        protected abstract void Drop();

        internal void Tick(float dt)
        {
            if (Gone) return;
            if (Drift.x != 0f || Drift.y != 0f) { if (begun) Offset += Drift * dt; }
            if (Follow != null)
            {
                Vector2 p;
                int facing;
                if (Follow.Find(out p, out facing))
                {
                    Facing = facing;
                    At = p + new Vector2(Offset.x * facing, Offset.y);
                }
                else
                {
                    Follow = null;
                    Offset = At;                // stay at the last place while fading out
                    Drift = Vector2.zero;
                    Lost();
                    if (Gone) return;
                }
            }
            else At = Offset;

            if (!begun)
            {
                if (Wait > 0f && (Wait -= dt) > 0f) return;
                begun = true;
                Begin();
            }
            else Age += dt;

            float shown = UserAlpha;
            if (FadeIn > 0f) shown *= Mathf.Clamp01(Age / FadeIn);
            if (Life > 0f)
            {
                float left = Life - Age;
                if (left <= 0f) { Finish(); return; }
                float fade = Mathf.Min(FadeOut, Life);
                if (left < fade) shown *= left / fade;
            }
            if (Stopping)
            {
                stopLeft -= dt;
                if (stopLeft <= 0f) { Finish(); return; }
                shown *= stopLeft / stopTime;
            }
            Draw(dt, shown);
        }

        /// <summary>What was followed is gone.</summary>
        protected virtual void Lost() { Stop(Mathf.Max(0.15f, Mathf.Min(FadeOut, 0.6f))); }

        public override void Stop(float fade)
        {
            if (Gone) return;
            if (!begun || fade <= 0.001f) { Finish(); return; }
            if (Stopping) { if (fade < stopLeft) { stopTime *= fade / stopLeft; stopLeft = fade; } return; }
            Stopping = true;
            stopTime = stopLeft = fade;
        }

        internal void Finish()
        {
            if (!Gone)
            {
                Gone = true;
                Release();
            }
            if (this) Destroy(gameObject);
        }
        private void Release()
        {
            if (dropped) return;
            dropped = true;
            try { Drop(); } catch (Exception e) { if (W != null) W.Host.Log("problem while ending an effect: " + e.Message); }
        }
        private void OnDestroy()        // also when the scene goes away
        {
            Gone = true;
            Release();
        }

        public override void Move(Vector2 p) { Offset = p; }
        public override void Turn(float deg) { }
        public override void Alpha(float a) { UserAlpha = Mathf.Clamp01(a); }
    }
}
