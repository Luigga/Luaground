using System;
using System.Collections.Generic;
using UnityEngine;

namespace Luaground
{
    internal static class FxRandom
    {
        private static uint state = 2463534242u;
        public static float Value
        {
            get
            {
                state ^= state << 13; state ^= state >> 17; state ^= state << 5;
                return (state & 0xffffff) / 16777216f;
            }
        }
        public static float Range(float a, float b) { return a + (b - a) * Value; }
        public static float Signed { get { return Value * 2f - 1f; } }
        public static int Index(int count) { return Mathf.Min(count - 1, (int)(Value * count)); }
    }

    internal enum FxShape { Dot, Spark, Smoke, Shard, Flame, Image }

    /// <summary>What a particle system can only do for all of its particles together. Equal looks share one system.</summary>
    internal struct FxLook
    {
        public FxShape Shape;
        public Texture2D Image;
        public float Light;             // linear brightness; 0 = a normal picture that needs light
        public FxLayer Layer;
        public float Gravity, Drag;
        public bool Inward;

        public void Round()
        {
            Light = Light <= 0f ? 0f : Mathf.Max(0.2f, Mathf.Round(Light * 5f) / 5f);
            Gravity = Mathf.Round(Gravity * 10f) / 10f;
            Drag = Mathf.Round(Drag * 5f) / 5f;
        }
        public bool Same(ref FxLook o)
        {
            return Shape == o.Shape && Light == o.Light && Layer == o.Layer && Gravity == o.Gravity && Drag == o.Drag && Inward == o.Inward && ReferenceEquals(Image, o.Image);
        }
    }

    internal sealed class FxEmitter
    {
        private static Gradient fade, smoke, flame, gather;
        private static AnimationCurve shrink, hold, grow, tongue, arrive;
        private static ParticleSystem.EmitParams next;

        public readonly ParticleSystem System;
        private readonly ParticleSystemRenderer renderer;
        public FxLook Look;
        public int Users;               // streams that still need it

        public FxEmitter(Transform root)
        {
            var go = new GameObject("fx particles");
            go.SetActive(false);        // some settings are refused while a system is playing
            go.transform.SetParent(root, false);
            System = go.AddComponent<ParticleSystem>();
            renderer = go.GetComponent<ParticleSystemRenderer>();

            ParticleSystem.MainModule main = System.main;
            main.loop = true;
            main.playOnAwake = true;
            main.startSpeed = 0f;
            main.startLifetime = 1f;
            main.startSize3D = true;
            main.maxParticles = FxWorld.MaxParticles;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
            ParticleSystem.EmissionModule emission = System.emission;
            emission.enabled = false;   // only Emit() makes particles
            ParticleSystem.ShapeModule shape = System.shape;
            shape.enabled = false;

            FxWorld.Simple(renderer);
            renderer.alignment = ParticleSystemRenderSpace.View;
            renderer.sortMode = ParticleSystemSortMode.None;
            renderer.minParticleSize = 0f;
            renderer.maxParticleSize = 20f;     // share of the screen height; the default 0.5 shrinks big ones when zoomed in
            renderer.cameraVelocityScale = 0f;
            go.SetActive(true);
            System.Play();
        }

        private static void Prepare()
        {
            if (fade != null) return;
            shrink = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.5f, 0.85f), new Keyframe(1f, 0.05f));
            hold = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.7f, 1f), new Keyframe(1f, 0.25f));
            grow = new AnimationCurve(new Keyframe(0f, 0.45f), new Keyframe(0.3f, 0.95f), new Keyframe(1f, 1.5f));
            tongue = new AnimationCurve(new Keyframe(0f, 0.35f), new Keyframe(0.25f, 1f), new Keyframe(1f, 0.1f));
            arrive = new AnimationCurve(new Keyframe(0f, 0.5f), new Keyframe(0.6f, 1f), new Keyframe(1f, 0.3f));
            smoke = Alpha(0f, 0.15f, 0.75f, 0.5f, 0.5f, 0f);
            flame = Alpha(0f, 0.12f, 1f, 0.5f, 0.75f, 0f);
            gather = Alpha(0f, 0.35f, 1f, 0.85f, 1f, 0.5f);
            fade = Alpha(1f, 0.3f, 1f, 0.6f, 0.9f, 0f);
        }
        private static Gradient Alpha(float start, float t1, float a1, float t2, float a2, float end)
        {
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(start, 0f), new GradientAlphaKey(a1, t1), new GradientAlphaKey(a2, t2), new GradientAlphaKey(end, 1f) });
            return g;
        }

        public void Set(ref FxLook look, Material material)
        {
            Prepare();
            Look = look;
            int id, order;
            FxOrder.Of(look.Layer, look.Shape == FxShape.Smoke ? -10 : 10, out id, out order);
            renderer.sortingLayerID = id;
            renderer.sortingOrder = order;
            renderer.sharedMaterial = material;
            bool streak = look.Shape == FxShape.Spark;
            renderer.renderMode = streak ? ParticleSystemRenderMode.Stretch : ParticleSystemRenderMode.Billboard;
            renderer.lengthScale = streak ? FxTune.SparkLength : 1f;
            renderer.velocityScale = streak ? FxTune.SparkSpeedLength : 0f;
            renderer.flip = look.Shape == FxShape.Flame || look.Shape == FxShape.Shard ? new Vector3(0.5f, 0f, 0f) : Vector3.zero;

            ParticleSystem.SizeOverLifetimeModule size = System.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, look.Inward ? arrive : look.Shape == FxShape.Smoke ? grow : look.Shape == FxShape.Flame ? tongue
                : look.Shape == FxShape.Image || look.Shape == FxShape.Shard ? hold : shrink);
            ParticleSystem.ColorOverLifetimeModule color = System.colorOverLifetime;
            color.enabled = true;
            color.color = new ParticleSystem.MinMaxGradient(look.Inward ? gather : look.Shape == FxShape.Smoke ? smoke : look.Shape == FxShape.Flame ? flame : fade);

            ParticleSystem.ForceOverLifetimeModule force = System.forceOverLifetime;
            force.enabled = look.Gravity != 0f;
            force.space = ParticleSystemSimulationSpace.World;
            force.x = new ParticleSystem.MinMaxCurve(0f);
            force.y = new ParticleSystem.MinMaxCurve(-9.81f * look.Gravity);
            force.z = new ParticleSystem.MinMaxCurve(0f);

            ParticleSystem.LimitVelocityOverLifetimeModule limit = System.limitVelocityOverLifetime;
            limit.enabled = look.Drag > 0f;
            limit.separateAxes = false;
            limit.limit = new ParticleSystem.MinMaxCurve(100000f);      // only the drag of this module is wanted
            limit.dampen = 0f;
            limit.multiplyDragByParticleSize = false;
            limit.multiplyDragByParticleVelocity = false;
            limit.drag = new ParticleSystem.MinMaxCurve(look.Drag);

            ParticleSystem.NoiseModule noise = System.noise;
            noise.enabled = look.Shape == FxShape.Smoke || look.Shape == FxShape.Flame;
            noise.quality = ParticleSystemNoiseQuality.Medium;
            noise.strength = look.Shape == FxShape.Flame ? 0.6f : 0.25f;
            noise.frequency = look.Shape == FxShape.Flame ? 1.2f : 0.5f;
            noise.scrollSpeed = 0.5f;
        }

        public void Emit(Vector2 at, Vector2 speed, float width, float height, float life, Color color, float degrees, float spin)
        {
            next.position = new Vector3(at.x, at.y, 0f);
            next.velocity = new Vector3(speed.x, speed.y, 0f);
            next.startSize3D = new Vector3(width, height, 1f);
            next.startLifetime = life;
            next.startColor = color;
            next.rotation = degrees;
            next.angularVelocity = spin;
            System.Emit(next, 1);
        }
    }

    /// <summary>The particle systems of one mod and the limit on how many particles may be alive.</summary>
    internal sealed class FxEmitters
    {
        private const int MaxSystems = 48;
        private readonly FxWorld world;
        private readonly List<FxEmitter> all = new List<FxEmitter>();
        private readonly Dictionary<long, Material> pictures = new Dictionary<long, Material>();
        private int alive;

        public FxEmitters(FxWorld w) { world = w; }

        public void Count()
        {
            alive = 0;
            for (int i = all.Count - 1; i >= 0; i--)
            {
                if (!all[i].System) { all.RemoveAt(i); continue; }
                alive += all[i].System.particleCount;
            }
        }

        /// <summary>How many of the wanted particles are allowed now: fewer on a busy computer, none above the limit.</summary>
        public int Allow(int wanted)
        {
            int n = Mathf.Clamp(wanted, 0, FxWorld.MaxParticles - alive);
            alive += n;
            return n;
        }

        public FxEmitter Find(FxLook look)
        {
            look.Round();
            FxEmitter idle = null, similar = null;
            for (int i = 0; i < all.Count; i++)
            {
                FxEmitter e = all[i];
                if (!e.System) continue;
                if (e.Look.Same(ref look)) return e;
                if (e.Look.Shape == look.Shape && e.Look.Layer == look.Layer && ReferenceEquals(e.Look.Image, look.Image)) similar = e;
                if (idle == null && e.Users == 0 && e.System.particleCount == 0) idle = e;
            }
            if (idle == null || all.Count < 12)
            {
                if (all.Count >= MaxSystems) return similar;
                idle = new FxEmitter(world.Root);
                all.Add(idle);
            }
            idle.Set(ref look, MaterialFor(ref look));
            return idle;
        }

        private Material MaterialFor(ref FxLook look)
        {
            if (look.Shape == FxShape.Image && look.Image)
            {
                long key = (long)look.Image.GetInstanceID() << 16 | (long)(look.Light * 5f);
                Material m;
                if (pictures.TryGetValue(key, out m) && m) return m;
                m = look.Light > 0f ? new Material(Glow.Source()) : Glow.NewPlain();
                if (look.Light > 0f) Glow.SetColor(m, Color.white, look.Light);
                m.hideFlags = HideFlags.DontSave;
                m.mainTexture = look.Image;
                return pictures[key] = m;
            }
            FxTex tex = look.Shape == FxShape.Smoke ? FxTex.Puff : look.Shape == FxShape.Shard ? FxTex.Shard : look.Shape == FxShape.Flame ? FxTex.Flame : FxTex.Spark;
            return look.Light > 0f ? Glow.Hot(Color.white, look.Light, tex) : Glow.Plain(tex);
        }

        public void Forget() { all.Clear(); alive = 0; }        // the objects are destroyed together with the root
        public void Free()
        {
            foreach (Material m in pictures.Values) if (m) UnityEngine.Object.Destroy(m);
            pictures.Clear();
        }
    }

    /// <summary>The options that fx.burst and fx.stream have in common.</summary>
    internal sealed class FxSpray
    {
        public Color Color, Color2;
        public float Size, Speed, Spread, Angle, Life, Spin;
        public float Aspect = 1f;       // width of a picture / its height
        public FxLook Look;

        public void Emit(FxWorld w, FxEmitter e, int n, Vector2 from, Vector2 to, float alpha)
        {
            if (e == null) return;
            n = w.Particles.Allow(n);
            // the shapes are soft at the edge, so they are drawn larger than `size` to look that large
            float drawn = Size * (Look.Shape == FxShape.Dot ? 1.9f : Look.Shape == FxShape.Smoke ? 1.5f : Look.Shape == FxShape.Image ? 1f : 1.35f);
            bool smoke = Look.Shape == FxShape.Smoke, picture = Look.Shape == FxShape.Image, shard = Look.Shape == FxShape.Shard;
            for (int i = 0; i < n; i++)
            {
                float turn = (Angle + Spread * 0.5f * FxRandom.Signed) * Mathf.Deg2Rad;
                var dir = new Vector2(Mathf.Cos(turn), Mathf.Sin(turn));
                float life = Life * FxRandom.Range(0.6f, 1f);
                float size = drawn * FxRandom.Range(0.65f, 1.3f);
                Vector2 at = Vector2.Lerp(from, to, FxRandom.Value), speed;
                if (Look.Inward)
                {
                    float far = Speed * Life * FxRandom.Range(0.6f, 1f);
                    at += dir * far;
                    speed = dir * (-far / life);
                }
                else
                {
                    speed = dir * (Speed * FxRandom.Range(0.12f, 1f));
                    at += dir * (Size * FxRandom.Value);
                }
                Color c = Color.Lerp(Color, Color2, FxRandom.Value);
                c.a *= alpha * (smoke ? FxTune.SmokeAlpha : 1f);
                float degrees = smoke || shard || picture && Spin != 0f ? FxRandom.Range(0f, 360f) : 0f;
                float spin = Spin != 0f ? Spin * FxRandom.Range(0.5f, 1f) * (FxRandom.Value < 0.5f ? -1f : 1f) : smoke ? FxRandom.Signed * 45f : shard ? FxRandom.Signed * 360f : 0f;
                e.Emit(at, speed, size * Aspect, size, life, c, degrees, spin);
            }
        }
    }

    internal sealed class FxBurst : FxEffect
    {
        internal FxSpray Spray;
        internal int Count;
        private FxSpritePart lamp;
        private float reach;

        protected override void Begin()
        {
            FxEmitter e = W.Particles.Find(Spray.Look);
            Spray.Emit(W, e, Mathf.CeilToInt(Count * FxLoad.Amount * W.Host.Effects), At, At, 1f);
            // small puffs of sparks come in dozens and need no light of their own
            if (Spray.Look.Light > 0f && Count >= 10)
            {
                lamp = W.Lamp(Spray.Color, true);
                reach = 1.5f + Mathf.Min(8f, Spray.Speed * Spray.Life * 1.2f);
            }
        }
        protected override void Draw(float dt, float shown)
        {
            if (lamp == null) return;
            float left = 1f - Mathf.Clamp01(Age / Mathf.Min(Life, 0.45f));
            if (left <= 0f) { W.FreeLamp(ref lamp); return; }
            lamp.Set(At, reach, reach, 0f, left * shown * FxTune.LampBurst);
        }
        protected override void Drop() { W.FreeLamp(ref lamp); }
    }

    internal sealed class FxStream : FxEffect
    {
        internal FxSpray Spray;
        internal float Rate;
        private FxEmitter emitter;
        private float due;
        private Vector2 before;

        protected override void Begin()
        {
            before = At;
            Hold();
        }
        private void Hold()
        {
            emitter = W.Particles.Find(Spray.Look);
            if (emitter != null) emitter.Users++;
        }
        protected override void Draw(float dt, float shown)
        {
            if (emitter == null || !emitter.System) { Release(); Hold(); if (emitter == null) return; }
            due += Rate * dt * FxLoad.Amount * W.Host.Effects;
            int n = Mathf.Min((int)due, 60);
            due = Mathf.Min(due - n, 1f);
            if ((At - before).sqrMagnitude > 16f) before = At;      // jumped: do not draw a line of particles across the map
            if (n > 0) Spray.Emit(W, emitter, n, before, At, shown);
            before = At;
        }
        private void Release()
        {
            if (emitter != null) emitter.Users = Math.Max(0, emitter.Users - 1);
            emitter = null;
        }
        protected override void Drop() { Release(); }
        public override void Stop(float fade) { base.Stop(Mathf.Min(fade, 0.3f)); }
        public override void Turn(float deg) { Spray.Angle = deg; }
        public override void Size(float s) { Spray.Size = Mathf.Clamp(s, 0.01f, 10f); }
        public override void Tint(Color c) { Spray.Color = Spray.Color2 = c; }
    }

    internal enum FxAuraStyle { Flame, Glow, Spark, Smoke }

    /// <summary>Energy around a whole body. Particles start at the limbs, most of them behind the body and some in front.</summary>
    internal sealed class FxAura : FxEffect
    {
        internal PersonBehaviour Person;
        internal PhysicalBehaviour Thing;       // or a single object
        internal Color Inner, Outer;
        internal FxAuraStyle Style;
        internal float Scale = 1f, Rate, Power;
        internal bool Light;

        private PhysicalBehaviour[] bodies;
        private LimbBehaviour[] limbs;
        private Transform[] spots;
        private Vector2[] halves;
        private int[] usable;
        private int usableCount, head = -1, hips = -1;
        private FxSpritePart halo, lamp;
        private FxLinePart arc1, arc2, arc3;
        private FxEmitter back, front, extra;
        private float due, check, arcTime;
        private Vector2 before, drift;

        protected override void Begin()
        {
            Collect();
            bool dark = Glow.IsDark(Inner);
            float light = dark ? 0f : Power;
            switch (Style)
            {
                case FxAuraStyle.Flame:
                    back = Hold(FxShape.Flame, light * FxTune.AuraFlame, FxLayer.Back);
                    front = Hold(FxShape.Flame, light * FxTune.AuraFlame, FxLayer.Front);
                    extra = Hold(FxShape.Dot, light * FxTune.AuraDot, FxLayer.Front);
                    break;
                case FxAuraStyle.Glow:
                    back = Hold(FxShape.Dot, light * FxTune.AuraMist, FxLayer.Back);
                    front = back;
                    extra = Hold(FxShape.Dot, light * FxTune.AuraDot, FxLayer.Front);
                    break;
                case FxAuraStyle.Spark:
                    back = Hold(FxShape.Spark, light * FxTune.AuraDot, FxLayer.Back);
                    front = Hold(FxShape.Spark, light * FxTune.AuraDot, FxLayer.Front);
                    arc1 = Arc(); arc2 = Arc(); arc3 = FxLoad.Fancy ? Arc() : null;
                    break;
                case FxAuraStyle.Smoke:
                    back = Hold(FxShape.Smoke, 0f, FxLayer.Back);
                    front = Hold(FxShape.Smoke, 0f, FxLayer.Front);
                    extra = Hold(FxShape.Dot, light * FxTune.AuraDot, FxLayer.Front);
                    break;
            }
            halo = W.Sprite(FxLayer.Back, -5, FxTex.Soft);
            if (Light && !dark) lamp = W.Lamp(Inner);
            Paint();
            before = At;
        }

        private void Paint()
        {
            float weight = Style == FxAuraStyle.Glow ? 1.3f : Style == FxAuraStyle.Flame ? 1f : 0.55f;
            if (halo != null) halo.Shine(Outer, Power * FxTune.AuraHalo * weight);
            if (lamp != null) lamp.Shine(FxWorld.LampHue(Inner), FxTune.LampFull);
            Color hot = Glow.Whiter(Inner, 0.55f);
            if (arc1 != null) arc1.Shine(hot, Power * FxTune.BoltCore, FxTex.Line);
            if (arc2 != null) arc2.Shine(hot, Power * FxTune.BoltCore, FxTex.Line);
            if (arc3 != null) arc3.Shine(hot, Power * FxTune.BoltCore, FxTex.Line);
        }

        private FxEmitter Hold(FxShape shape, float light, FxLayer layer)
        {
            FxEmitter e = W.Particles.Find(new FxLook { Shape = shape, Light = light, Layer = layer });
            if (e != null) e.Users++;
            return e;
        }
        private static void Release(ref FxEmitter e)
        {
            if (e != null) e.Users = Math.Max(0, e.Users - 1);
            e = null;
        }
        private FxLinePart Arc() { return W.Line(FxRandom.Value < 0.4f ? FxLayer.Back : FxLayer.Front, 3, 0, FxCurves.Bolt, false); }

        private void Collect()
        {
            limbs = (object)Person != null ? Person.Limbs : null;
            int n = limbs != null ? limbs.Length : 1;
            bodies = new PhysicalBehaviour[n];
            spots = new Transform[n];
            halves = new Vector2[n];
            usable = new int[n];
            for (int i = 0; i < n; i++)
            {
                PhysicalBehaviour b = limbs != null ? (limbs[i] ? limbs[i].PhysicalBehaviour : null) : Thing;
                bodies[i] = b;
                if (!b) continue;
                spots[i] = b.transform;
                var r = b.GetComponent<SpriteRenderer>();
                halves[i] = r && r.sprite ? (Vector2)r.sprite.bounds.extents : new Vector2(0.1f, 0.15f);
                if (b.name == "Head") head = i;
                else if (b.name == "LowerBody") hips = i;
            }
            Check();
        }

        /// <summary>Limbs that were cut off or vanished do not burn.</summary>
        private void Check()
        {
            check = 0.3f;
            usableCount = 0;
            for (int i = 0; i < bodies.Length; i++)
            {
                if (!FxFollow.Usable(bodies[i])) continue;
                if (limbs != null && limbs[i] && limbs[i].NodeBehaviour && !limbs[i].NodeBehaviour.IsConnectedToRoot) continue;
                usable[usableCount++] = i;
            }
        }

        protected override void Draw(float dt, float shown)
        {
            if (Stopping && Follow == null) usableCount = 0;
            else if ((check -= dt) <= 0f) Check();
            if (dt > 0f)
            {
                Vector2 moved = At - before;
                drift = moved.sqrMagnitude > 9f ? Vector2.zero : Vector2.ClampMagnitude(moved / dt, 18f);
                before = At;
            }

            Vector2 middle = At;
            float lean = 0f, tall = 2.1f, wide = 1.1f;
            if (limbs == null)
            {
                lean = spots[0] ? spots[0].eulerAngles.z : 0f;
                Vector3 s = spots[0] ? spots[0].lossyScale : Vector3.one;
                wide = halves[0].x * 2f * Mathf.Abs(s.x) + 0.35f;
                tall = halves[0].y * 2f * Mathf.Abs(s.y) + 0.35f;
            }
            else if (head >= 0 && hips >= 0 && FxFollow.Usable(bodies[head]) && FxFollow.Usable(bodies[hips]))
            {
                Vector2 h = spots[head].position, l = spots[hips].position, up = h - l;
                middle = l + up * 0.15f;
                lean = Mathf.Atan2(up.y, up.x) * Mathf.Rad2Deg - 90f;
            }
            float breath = 1f + 0.06f * Mathf.Sin(Age * 9f) + 0.04f * Mathf.Sin(Age * 23f);
            halo.Set(middle, wide * 1.9f * Scale * breath, tall * 1.55f * Scale * breath, lean, shown * 0.8f);
            if (lamp != null)
            {
                float reach = 2.2f + 3.2f * Scale;
                lamp.Set(middle, reach, reach, 0f, shown * breath * FxTune.LampAura);
            }
            if (arc1 != null) Arcs(dt, shown);

            float perSecond = Rate * (Style == FxAuraStyle.Flame ? 3.6f : Style == FxAuraStyle.Glow ? 1.2f : Style == FxAuraStyle.Spark ? 0.9f : 1.7f);
            due += perSecond * dt * FxLoad.Amount * W.Host.Effects * (Stopping ? 0f : Mathf.Max(0.3f, Mathf.Sqrt(Scale)));
            int n = Mathf.Min((int)due, 40);
            due = Mathf.Min(due - n, 1f);
            if (n <= 0 || usableCount == 0) return;
            n = W.Particles.Allow(n);
            for (int i = 0; i < n; i++) One(middle, shown);
        }

        private void One(Vector2 middle, float shown)
        {
            int k = usable[FxRandom.Index(usableCount)];
            if (!spots[k]) return;
            Vector2 half = halves[k];
            bool inFront = FxRandom.Value < 0.25f;
            FxEmitter e = inFront ? front : back;
            Vector2 at = spots[k].TransformPoint(half.x * FxRandom.Signed * 1.4f, half.y * FxRandom.Signed, 0f);
            Vector2 away = at - middle;
            // a mantle around the body, not only on its outline
            float side = (away.x < 0f ? -1f : 1f) * FxRandom.Range(0f, 0.28f) * Scale;
            Color c = Color.Lerp(Inner, Outer, FxRandom.Value);
            float mix = FxRandom.Value;
            switch (Style)
            {
                case FxAuraStyle.Flame:
                {
                    if (mix < 0.12f) { Dot(at, shown); return; }
                    if (e == null) return;
                    if (mix > 0.7f) c = Glow.Whiter(c, 0.45f);
                    float size = FxRandom.Range(0.55f, 1.05f) * Scale * (inFront ? 0.5f : 1f);
                    if (!inFront) at.x += side;
                    // tongues lean towards the middle, so that they close above the head
                    var speed = new Vector2(-away.x * 1.1f + FxRandom.Signed * 0.35f, FxRandom.Range(1.5f, 3.4f) * Mathf.Sqrt(Scale)) + drift * 0.55f;
                    c.a *= shown * (inFront ? 0.32f : 0.75f);
                    e.Emit(at, speed, size * 0.85f, size * 1.65f, FxRandom.Range(0.26f, 0.5f), c, FxRandom.Signed * 12f, 0f);
                    return;
                }
                case FxAuraStyle.Glow:
                {
                    if (mix < 0.35f) { Dot(at, shown); return; }
                    if (e == null) return;
                    float size = FxRandom.Range(0.7f, 1.2f) * Scale;
                    at.x += side * 0.6f;
                    c.a *= shown * 0.5f;
                    e.Emit(at, drift * 0.9f + new Vector2(0f, 0.25f), size, size, FxRandom.Range(0.3f, 0.5f), c, 0f, 0f);
                    return;
                }
                case FxAuraStyle.Spark:
                {
                    if (e == null) return;
                    float size = FxRandom.Range(0.04f, 0.09f) * Mathf.Sqrt(Scale);
                    Vector2 speed = (away.normalized + new Vector2(FxRandom.Signed, FxRandom.Signed + 0.3f)) * FxRandom.Range(1f, 3.5f) + drift * 0.5f;
                    c = Glow.Whiter(c, mix * 0.6f);
                    c.a *= shown;
                    e.Emit(at, speed, size, size, FxRandom.Range(0.12f, 0.35f), c, 0f, 0f);
                    return;
                }
                default:
                {
                    if (mix < 0.18f) { Dot(at, shown); return; }
                    if (e == null) return;
                    float size = FxRandom.Range(0.7f, 1.25f) * Scale * (inFront ? 0.6f : 1f);
                    at.x += side;
                    c.a *= shown * FxTune.SmokeAlpha * (inFront ? 0.4f : 1f);
                    e.Emit(at, new Vector2(FxRandom.Signed * 0.3f, FxRandom.Range(0.5f, 1.3f)) + drift * 0.3f, size, size, FxRandom.Range(0.7f, 1.3f), c, FxRandom.Range(0f, 360f), FxRandom.Signed * 50f);
                    return;
                }
            }
        }

        private void Dot(Vector2 at, float shown)       // small motes that rise high
        {
            if (extra == null) return;
            float size = FxRandom.Range(0.04f, 0.09f) * Mathf.Sqrt(Scale);
            Color c = Glow.Whiter(Inner, 0.3f);
            c.a *= shown;
            extra.Emit(at, new Vector2(FxRandom.Signed * 0.5f, FxRandom.Range(0.8f, 2.6f)) + drift * 0.4f, size, size, FxRandom.Range(0.5f, 1.1f), c, 0f, 0f);
        }

        private void Arcs(float dt, float shown)        // little lightnings from limb to limb
        {
            arcTime -= dt;
            if (arcTime > 0f || dt <= 0f) return;
            arcTime = FxRandom.Range(0.04f, 0.11f);
            Jump(arc1, shown); Jump(arc2, shown); Jump(arc3, shown);
        }
        private void Jump(FxLinePart line, float shown)
        {
            if (line == null) return;
            if (usableCount == 0 || FxRandom.Value < 0.4f) { line.Look(0f, 0f, 0f); return; }
            int k = usable[FxRandom.Index(usableCount)], m = usable[FxRandom.Index(usableCount)];
            if (!spots[k] || !spots[m]) return;
            Vector2 a = spots[k].TransformPoint(halves[k].x * FxRandom.Signed * 2f, halves[k].y * FxRandom.Signed, 0f);
            Vector2 b = k == m ? a + new Vector2(FxRandom.Signed, FxRandom.Signed) * 0.5f * Scale : (Vector2)spots[m].TransformPoint(halves[m].x * FxRandom.Signed * 2f, 0f, 0f);
            int n = FxBolt.Path(a, Vector2.Lerp(a, b, 0.8f), 0.9f, 3);
            line.Points(FxBolt.Buffer, n);
            line.Look(0.09f * Mathf.Sqrt(Scale), shown, shown * 0.4f);
        }

        protected override void Drop()
        {
            W.Free(ref halo); W.FreeLamp(ref lamp);
            W.Free(ref arc1); W.Free(ref arc2); W.Free(ref arc3);
            if (ReferenceEquals(front, back)) front = null;
            Release(ref back); Release(ref front); Release(ref extra);
        }

        public override void Move(Vector2 p) { }
        public override void Size(float s) { Scale = Mathf.Clamp(s, 0.1f, 10f); }
        public override void Tint(Color c) { Inner = c; Outer = Deeper(c); if (halo != null) Paint(); }

        /// <summary>A stronger shade of the same colour, for the outer flames.</summary>
        internal static Color Deeper(Color c)
        {
            float top = Mathf.Max(0.01f, c.maxColorComponent);
            return new Color(c.r * c.r / top, c.g * c.g / top, c.b * c.b / top, c.a);
        }
    }
}
