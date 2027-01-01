using System;
using UnityEngine;

namespace Luaground
{
    internal static class FxEase
    {
        public static float Out(float p) { p = 1f - p; return 1f - p * p * p; }
        public static float Soft(float p) { return p * (1.5f - 0.5f * p); }
    }

    /// <summary>A picture of the mod. Shining pictures bring their own light.</summary>
    internal sealed class FxPicture : FxEffect
    {
        internal Sprite Image;
        internal Color Hue;
        internal float High, HighEnd, Angle, Spin, Stretch, Shine;
        internal bool Flip;
        private FxSpritePart picture, lamp;

        protected override void Begin()
        {
            picture = W.Sprite(Layer, 5, Image);       // above the glow that often goes with it
            if (Shine > 0f && High * Stretch >= 0.35f && !Glow.IsDark(Hue)) lamp = W.Lamp(Hue, Mathf.Max(High, HighEnd) < 1.5f);
            Paint();
        }
        private void Paint()
        {
            if (picture == null) return;
            if (Shine > 0f) picture.Shine(Hue, Shine * FxTune.Picture); else picture.Plain(Hue);
            if (lamp != null) lamp.Shine(FxWorld.LampHue(Hue), FxTune.LampFull);
        }
        protected override void Draw(float dt, float shown)
        {
            Angle += Spin * dt;
            float h = Mathf.Lerp(High, HighEnd, FxEase.Soft(Progress()));
            shown *= Hue.a;
            picture.Set(At, Flip ? -h * Stretch : h * Stretch, h, Angle, shown);   // 1 unit high by itself; flipX needs a shader that knows it
            if (lamp != null)
            {
                float reach = h * Mathf.Max(1f, Stretch) * 1.8f + 1.5f;
                lamp.Set(At, reach, reach, 0f, shown * FxTune.LampPicture);
            }
        }
        protected override void Drop() { W.Free(ref picture); W.FreeLamp(ref lamp); }
        public override void Turn(float deg) { Angle = deg; }
        public override void Size(float s) { High = HighEnd = Mathf.Clamp(s, 0.01f, 200f); }
        public override void Tint(Color c) { Hue = c; Paint(); }
    }

    /// <summary>A shining ball: wide halo, coloured body, almost white heart, a small star when it is strong.</summary>
    internal sealed class FxGlow : FxEffect
    {
        internal Color Hue;
        internal float Wide, WideEnd, Power, Stretch, Angle;
        internal bool Light;
        private FxSpritePart halo, ball, heart, star, lamp;

        protected override void Begin()
        {
            halo = W.Sprite(Layer, 0, FxTex.Soft);
            ball = W.Sprite(Layer, 1, FxTex.Ball);
            heart = W.Sprite(Layer, 2, FxTex.Soft);
            if (Power >= 3.5f && FxLoad.Fancy && !Glow.IsDark(Hue)) star = W.Sprite(Layer, 3, FxTex.Star);
            if (Light && !Glow.IsDark(Hue)) lamp = W.Lamp(Hue, Mathf.Max(Wide, WideEnd) < 1.5f);
            Paint();
        }
        private void Paint()
        {
            if (halo == null) return;
            bool dark = Glow.IsDark(Hue);
            halo.Shine(Hue, Power * FxTune.GlowHalo);
            ball.Shine(dark ? Hue : Glow.Whiter(Hue, 0.2f), Mathf.Pow(Power, FxTune.GlowBallCurve) * FxTune.GlowBall);
            heart.Shine(dark ? Hue : Glow.Whiter(Hue, 0.8f), Mathf.Pow(Power, FxTune.GlowHeartCurve) * FxTune.GlowHeart);
            if (star != null) star.Shine(Glow.Whiter(Hue, 0.6f), Mathf.Pow(Power, FxTune.GlowBallCurve) * FxTune.GlowBall);
            if (lamp != null) lamp.Shine(FxWorld.LampHue(Hue), FxTune.LampFull);
        }
        protected override void Draw(float dt, float shown)
        {
            float s = Mathf.Lerp(Wide, WideEnd, FxEase.Soft(Progress()));
            float breath = 1f + 0.05f * Mathf.Sin(Age * 31f) + 0.03f * Mathf.Sin(Age * 73f);
            shown *= Hue.a;
            halo.Set(At, s * 2.1f * Stretch * breath, s * 2.1f * breath, Angle, shown * 0.85f);
            ball.Set(At, s * 1.05f * Stretch, s * 1.05f, Angle, shown * 0.8f);
            heart.Set(At, s * 0.85f * Stretch * breath, s * 0.85f * breath, Angle, shown);
            if (star != null) star.Set(At, s * 2.6f * breath, s * 2.6f * breath, Angle + Age * 40f, shown * 0.7f);
            if (lamp != null)
            {
                float reach = s * Mathf.Max(1f, Stretch) * 2.4f + 2f;
                lamp.Set(At, reach, reach, 0f, shown * breath * FxTune.LampGlow);
            }
        }
        protected override void Drop() { W.Free(ref halo); W.Free(ref ball); W.Free(ref heart); W.Free(ref star); W.FreeLamp(ref lamp); }
        public override void Turn(float deg) { Angle = deg; }
        public override void Size(float s) { Wide = WideEnd = Mathf.Clamp(s, 0.01f, 100f); }
        public override void Tint(Color c) { Hue = c; Paint(); }
    }

    /// <summary>A shock wave. from and to are radii.</summary>
    internal sealed class FxRing : FxEffect
    {
        private const int Corners = 64;
        private static readonly Vector3[] buffer = new Vector3[Corners];
        internal Color Hue;
        internal float From, To, Thick, Power;
        private FxLinePart wave, edge;
        private FxSpritePart rim, lamp;

        protected override void Begin()
        {
            wave = W.Line(Layer, 1, 0, FxCurves.Flat, true);
            edge = W.Line(Layer, 2, 0, FxCurves.Flat, true);
            rim = W.Sprite(Layer, 0, FxTex.Rim);
            if (!Glow.IsDark(Hue)) lamp = W.Lamp(Hue);
            Paint();
        }
        private void Paint()
        {
            if (wave == null) return;
            wave.Shine(Hue, Power * FxTune.RingWave, FxTex.Line);
            edge.Shine(Glow.IsDark(Hue) ? Hue : Glow.Whiter(Hue, 0.6f), Power * FxTune.RingEdge, FxTex.Line);
            rim.Shine(Hue, Power * FxTune.RingRim);
            if (lamp != null) lamp.Shine(FxWorld.LampHue(Hue), FxTune.LampFull);
        }
        protected override void Draw(float dt, float shown)
        {
            float p = Progress(0.5f), r, thin, a;
            if (To >= From) { r = Mathf.Lerp(From, To, FxEase.Out(p)); thin = 1f - 0.7f * p; a = Life > 0f ? 1f - p * p : 1f; }
            else { r = Mathf.Lerp(From, To, p * p); thin = 0.5f + 0.5f * p; a = Mathf.Clamp01(p * 5f); }      // closing in
            if (Life <= 0f) thin = Mathf.Max(thin, 0.6f) + 0.08f * Mathf.Sin(Age * 6f);
            a *= shown * Hue.a;
            for (int i = 0; i < Corners; i++)
            {
                float t = i * (Mathf.PI * 2f / Corners);
                buffer[i] = new Vector3(At.x + Mathf.Cos(t) * r, At.y + Mathf.Sin(t) * r, 0f);
            }
            wave.Points(buffer, Corners);
            wave.Look(Thick * 2.6f * thin, a, a);
            edge.Points(buffer, Corners);
            edge.Look(Thick * 0.8f * thin, a, a);
            rim.Set(At, r * 2.15f, r * 2.15f, 0f, a * 0.6f);
            if (lamp != null) { float reach = r * 2.6f + 1.5f; lamp.Set(At, reach, reach, 0f, a * FxTune.LampRing); }
        }
        protected override void Drop() { W.Free(ref wave); W.Free(ref edge); W.Free(ref rim); W.FreeLamp(ref lamp); }
        public override void Size(float s) { To = Mathf.Clamp(s, 0.01f, 200f); From = Mathf.Min(From, To); }
        public override void Tint(Color c) { Hue = c; Paint(); }
    }

    /// <summary>A cut: a crescent, thick in the middle, that is drawn from one end to the other and then closes up behind itself.</summary>
    internal sealed class FxSlash : FxEffect
    {
        private const int Corners = 28;
        private static readonly Vector3[] buffer = new Vector3[Corners];
        internal Color Hue;
        internal float Angle, High, Thick, Sweep, Power;
        internal bool Flip;
        private FxLinePart halo, blade;
        private FxSpritePart lamp;

        protected override void Begin()
        {
            halo = W.Line(Layer, 1, 2, FxCurves.Crescent, false);
            blade = W.Line(Layer, 2, 2, FxCurves.Crescent, false);
            if (High >= 0.8f && !Glow.IsDark(Hue)) lamp = W.Lamp(Hue);
            Paint();
        }
        private void Paint()
        {
            if (halo == null) return;
            halo.Shine(Hue, Power * FxTune.SlashHalo, FxTex.Line);
            blade.Shine(Glow.IsDark(Hue) ? Hue : Glow.Whiter(Hue, 0.75f), Power * FxTune.SlashBlade, FxTex.Line);
            if (lamp != null) lamp.Shine(FxWorld.LampHue(Hue), FxTune.LampFull);
        }
        protected override void Draw(float dt, float shown)
        {
            float p = Progress(0.3f);
            float lead = FxEase.Out(Mathf.Clamp01(p / 0.45f)), tail = Life > 0f ? Mathf.Clamp01((p - 0.35f) / 0.65f) : 0f;
            tail = tail * tail * 0.9f;
            // size is the distance between the tips; the middle of the crescent is at At
            float half = Sweep * 0.5f * Mathf.Deg2Rad;
            float r = High * 0.5f / Mathf.Sin(Mathf.Min(half, Mathf.PI * 0.5f));
            float turn = Angle * Mathf.Deg2Rad, back = r * (1f + Mathf.Cos(half)) * 0.5f;
            var middle = new Vector2(At.x - Mathf.Cos(turn) * back, At.y - Mathf.Sin(turn) * back);
            Arc(middle, r, turn, half, tail, lead);
            shown *= Hue.a;
            halo.Points(buffer, Corners);
            halo.Look(Thick * 2.4f * (1f - 0.5f * p), shown, shown);
            Arc(middle, r + Thick * 0.12f, turn, half, tail, lead);
            blade.Points(buffer, Corners);
            blade.Look(Thick * 0.95f * (1f - 0.65f * p), shown, shown);
            if (lamp != null) { float reach = High * 1.4f + 1.5f; lamp.Set(At, reach, reach, 0f, shown * (1f - p * 0.7f) * FxTune.LampPicture); }
        }
        private void Arc(Vector2 m, float r, float turn, float half, float from, float to)
        {
            for (int i = 0; i < Corners; i++)
            {
                float t = Mathf.Lerp(from, to, i / (Corners - 1f)) * 2f - 1f;      // -1..1 along the sweep
                float a = turn + half * (Flip ? t : -t);
                buffer[i] = new Vector3(m.x + Mathf.Cos(a) * r, m.y + Mathf.Sin(a) * r, 0f);
            }
        }
        protected override void Drop() { W.Free(ref halo); W.Free(ref blade); W.FreeLamp(ref lamp); }
        public override void Turn(float deg) { Angle = deg; }
        public override void Size(float s) { High = Mathf.Clamp(s, 0.05f, 100f); }
        public override void Tint(Color c) { Hue = c; Paint(); }
    }

    /// <summary>A beam: light around it, wide halo, flowing body, white core, two strands that wind around it, balls at both ends.</summary>
    internal sealed class FxBeam : FxEffect
    {
        private const float MaxLength = 400f;
        private const int MaxPoints = 100;
        private static readonly Vector3[] buffer = new Vector3[MaxPoints];
        private static MaterialPropertyBlock block;
        private static int scaleOffset;
        internal Vector2 A, B;              // where it should be; the picture follows a moment later and looks smooth
        internal Color Hue, Core;
        internal float Thick, Power, Wobble;
        private Vector2 a, b;
        private FxLinePart halo, body, core, strand1, strand2, lamp;
        private FxSpritePart muzzle, impact, star;
        private FxEmitter sparks;
        private float due;

        public override Vector2 Position { get { return Gone ? At : a; } }

        protected override void Begin()
        {
            if (block == null) { block = new MaterialPropertyBlock(); scaleOffset = Shader.PropertyToID("_MainTex_ST"); }
            a = A; b = B;
            halo = W.Line(Layer, 0, 8, FxCurves.Flat, false);
            body = W.Line(Layer, 1, 6, FxCurves.Flat, false);
            core = W.Line(Layer, 3, 8, FxCurves.Flat, false);
            muzzle = W.Sprite(Layer, 2, FxTex.Ball);
            impact = W.Sprite(Layer, 2, FxTex.Soft);
            star = W.Sprite(Layer, 4, FxTex.Star);
            if (FxLoad.Fancy)
            {
                strand1 = W.Line(Layer, 2, 0, FxCurves.Flat, false);
                strand2 = W.Line(Layer, 2, 0, FxCurves.Flat, false);
            }
            Color light = Glow.IsDark(Hue) ? Core : Hue;
            if (!Glow.IsDark(light)) lamp = W.LampLine(light, 6);
            sparks = W.Particles.Find(new FxLook { Shape = FxShape.Spark, Light = Glow.IsDark(light) ? 0f : Power * FxTune.Dot, Layer = Layer, Drag = 1f });
            if (sparks != null) sparks.Users++;
            Paint();
        }
        private void Paint()
        {
            if (halo == null) return;
            bool darkCore = Glow.IsDark(Core);
            halo.Shine(Hue, Power * FxTune.BeamHalo, FxTex.Line);
            body.Shine(Hue, Power * FxTune.BeamBody, FxTex.LineFlow);
            core.Shine(Core, Power * FxTune.BeamCore, darkCore ? FxTex.LineCore : FxTex.Line);
            Color strand = Glow.IsDark(Hue) ? Hue : Glow.Whiter(Hue, 0.35f);
            if (strand1 != null) strand1.Shine(strand, Power * FxTune.BeamStrand, FxTex.Line);
            if (strand2 != null) strand2.Shine(strand, Power * FxTune.BeamStrand, FxTex.Line);
            muzzle.Shine(darkCore ? Hue : Color.Lerp(Hue, Core, 0.6f), Power * FxTune.BeamBody);
            impact.Shine(Hue, Power * FxTune.BeamBody);
            star.Shine(darkCore ? Hue : Color.Lerp(Hue, Core, 0.7f), Power * FxTune.BeamCore);
            if (lamp != null) lamp.Shine(FxWorld.LampHue(Glow.IsDark(Hue) ? Core : Hue), FxTune.LampFull, FxTex.Line);
        }

        protected override void Draw(float dt, float shown)
        {
            if (dt > 0f)
            {
                float k = 1f - Mathf.Exp(-dt * 38f);
                a = Vector2.Lerp(a, A, k);
                b = Vector2.Lerp(b, B, k);
            }
            At = a;
            Vector2 way = b - a;
            float length = way.magnitude;
            Vector2 dir = length > 0.01f ? way / length : Vector2.right;
            if (length > MaxLength) { length = MaxLength; b = a + dir * length; }
            if (length < 0.02f) { length = 0.02f; b = a + dir * length; }

            // opens quickly, and gets thin before it goes out
            float w = Thick * (1f - Mathf.Exp(-(Age + 0.02f) * 24f)) * (0.15f + 0.85f * shown);
            float beat = 1f + 0.07f * Mathf.Sin(Age * 57f) + Wobble * 0.5f * Mathf.Sin(Age * 91f + 1f);
            float alpha = Mathf.Clamp01(shown * 1.6f) * Hue.a;
            halo.Ends(a, b);
            halo.Look(w * 3.2f * beat, alpha * 0.8f, alpha * 0.8f);
            core.Ends(a, b);
            core.Look(w * (Glow.IsDark(Core) ? 0.55f : 0.7f) * (2f - beat), alpha, alpha);

            float wave = Mathf.Max(0.6f, Mathf.Max(Thick * 3.2f, length / 9f));       // never more waves than the points can show
            int n = Mathf.Clamp((int)(length / wave * 10f) + 2, 4, MaxPoints);
            Wave(n, length, dir, wave, w * Wobble * 0.5f, 0f, 7f);
            body.Points(buffer, n);
            body.Look(w * 1.6f * beat, alpha, alpha);
            float tile = Mathf.Max(1f, Thick * 5f);
            block.Clear();
            block.SetVector(scaleOffset, new Vector4(length / tile, 1f, -Mathf.Repeat(Age * FxTune.BeamFlow / tile, 1f), 0f));
            body.R.SetPropertyBlock(block);
            if (strand1 != null)
            {
                float swing = w * (0.42f + Wobble * 0.8f);
                Wave(n, length, dir, wave, swing, 0f, 16f);
                strand1.Points(buffer, n);
                strand1.Look(w * 0.28f, alpha * 0.8f, alpha * 0.8f);
                Wave(n, length, dir, wave, swing, Mathf.PI, 16f);
                strand2.Points(buffer, n);
                strand2.Look(w * 0.28f, alpha * 0.8f, alpha * 0.8f);
            }

            muzzle.Set(a, w * 1.5f * beat, w * 1.5f * beat, 0f, alpha);
            impact.Set(b, w * 4f * beat, w * 4f * beat, 0f, alpha * 0.9f);
            star.Set(b, w * 4.5f * beat, w * 4.5f * beat, Age * 130f, alpha * 0.6f);
            if (lamp != null)
            {
                lamp.Ends(a, b);
                lamp.Look(w * 5f + 3f, alpha * FxTune.LampBeam, alpha * FxTune.LampBeam);
            }
            if (!Stopping) Sparks(dt, dir, w, alpha);
        }

        /// <summary>Points from a to b that swing from side to side; both ends stay where they are.</summary>
        private void Wave(int n, float length, Vector2 dir, float wave, float swing, float phase, float speed)
        {
            float waves = Mathf.PI * 2f / wave;
            for (int i = 0; i < n; i++)
            {
                float t = i / (n - 1f), along = t * length;
                float s = swing * Mathf.Min(1f, Mathf.Min(along, length - along) / Mathf.Max(0.1f, Thick)) * Mathf.Sin(along * waves - Age * speed + phase);
                buffer[i] = new Vector3(a.x + dir.x * along - dir.y * s, a.y + dir.y * along + dir.x * s, 0f);
            }
        }

        private void Sparks(float dt, Vector2 dir, float w, float alpha)
        {
            if (sparks == null || !sparks.System) return;
            due += FxTune.BeamSparks * dt * FxLoad.Amount * W.Host.Effects;
            int n = Mathf.Min((int)due, 12);
            if (n <= 0) return;
            due = Mathf.Min(due - n, 1f);
            n = W.Particles.Allow(n);
            for (int i = 0; i < n; i++)
            {
                Color c = Color.Lerp(Hue, Core, FxRandom.Value * 0.7f);
                c.a = alpha;
                var side = new Vector2(-dir.y, dir.x) * FxRandom.Signed;
                float size = Mathf.Clamp(Thick * 0.14f, 0.04f, 0.3f) * FxRandom.Range(0.6f, 1.2f);
                if (FxRandom.Value < 0.55f)     // thrown back from the end
                    sparks.Emit(b + side * w * 0.5f, (side * 1.3f - dir) * FxRandom.Range(3f, 9f), size, size, FxRandom.Range(0.12f, 0.35f), c, 0f, 0f);
                else                            // running along the beam
                    sparks.Emit(Vector2.Lerp(a, b, FxRandom.Value) + side * w * 0.6f, dir * FxRandom.Range(9f, 18f) + side * 1.5f, size, size, FxRandom.Range(0.12f, 0.3f), c, 0f, 0f);
            }
        }

        protected override void Drop()
        {
            W.Free(ref halo); W.Free(ref body); W.Free(ref core); W.Free(ref strand1); W.Free(ref strand2); W.FreeLamp(ref lamp);
            W.Free(ref muzzle); W.Free(ref impact); W.Free(ref star);
            if (sparks != null) sparks.Users = Math.Max(0, sparks.Users - 1);
            sparks = null;
        }

        public void Set(Vector2 from, Vector2 to) { A = from; B = to; }
        public override void Move(Vector2 p) { B += p - A; A = p; }
        public override void Turn(float deg)
        {
            float far = (B - A).magnitude, t = deg * Mathf.Deg2Rad;
            B = A + new Vector2(Mathf.Cos(t), Mathf.Sin(t)) * far;
        }
        public override void Size(float s) { Thick = Mathf.Clamp(s, 0.01f, 30f); }
        public override void Tint(Color c) { Hue = c; Paint(); }
    }

    /// <summary>A drawn lightning that takes a new path every few hundredths of a second.</summary>
    internal sealed class FxBolt : FxEffect
    {
        public const int MaxBranches = 6;
        public static readonly Vector3[] Buffer = new Vector3[65];
        private static readonly Vector3[] main = new Vector3[65];
        internal Vector2 A, B;
        internal Color Hue;
        internal float Thick, Power, Jag;
        internal int Branches;
        private FxLinePart halo, core, lamp;
        private FxLinePart[] side;
        private float again, strength = 1f;

        public override Vector2 Position { get { return At; } }

        protected override void Begin()
        {
            halo = W.Line(Layer, 1, 1, FxCurves.Flat, false);
            core = W.Line(Layer, 2, 1, FxCurves.Flat, false);
            side = new FxLinePart[Branches];
            for (int i = 0; i < side.Length; i++) side[i] = W.Line(Layer, 2, 0, FxCurves.Bolt, false);
            if (!Glow.IsDark(Hue)) lamp = W.LampLine(Hue, 4);
            Paint();
            again = 0f;
        }
        private void Paint()
        {
            if (halo == null) return;
            Color hot = Glow.IsDark(Hue) ? Hue : Glow.Whiter(Hue, 0.65f);
            halo.Shine(Hue, Power * FxTune.BoltHalo, FxTex.Line);
            core.Shine(hot, Power * FxTune.BoltCore, FxTex.LineCore);
            foreach (FxLinePart p in side) p.Shine(hot, Power * FxTune.BoltCore, FxTex.Line);
            if (lamp != null) lamp.Shine(FxWorld.LampHue(Hue), FxTune.LampFull, FxTex.Line);
        }

        protected override void Draw(float dt, float shown)
        {
            At = A;
            again -= dt;
            if (again <= 0f)
            {
                again = FxRandom.Range(0.03f, 0.06f);
                strength = Age <= 0f ? 1f : FxRandom.Range(0.55f, 1f);
                Roll();
            }
            float a = shown * strength * Hue.a, w = Thick * (0.7f + 0.3f * strength);
            halo.Look(w * 6f, a * 0.8f, a * 0.65f);
            core.Look(w * 1.1f, a, a * 0.85f);
            foreach (FxLinePart p in side) p.Look(w * 1.3f, a * 0.9f, 0f);
            if (lamp != null) lamp.Look(3.2f + w * 8f, a * FxTune.LampBolt, a * FxTune.LampBolt);
        }

        private void Roll()
        {
            float length = (B - A).magnitude;
            int depth = length < 1f ? 3 : length < 4f ? 4 : length < 14f ? 5 : 6;
            int n = Path(A, B, Jag, depth);
            Array.Copy(Buffer, main, n);
            halo.Points(main, n);
            core.Points(main, n);
            if (lamp != null) lamp.Ends(A, B);
            for (int i = 0; i < side.Length; i++)
            {
                Vector2 from = main[1 + FxRandom.Index(Math.Max(1, n * 3 / 4))];
                float turn = Mathf.Atan2(B.y - A.y, B.x - A.x) + (FxRandom.Value < 0.5f ? -1f : 1f) * FxRandom.Range(0.3f, 0.95f);
                float far = length * FxRandom.Range(0.12f, 0.32f);
                int m = Path(from, from + new Vector2(Mathf.Cos(turn), Mathf.Sin(turn)) * far, Jag * 1.2f, 3);
                side[i].Points(Buffer, m);
            }
        }

        /// <summary>Fills Buffer with a jagged line of 2^depth pieces and returns the number of points.</summary>
        public static int Path(Vector2 a, Vector2 b, float jag, int depth)
        {
            int n = 1 << depth;
            Buffer[0] = a;
            Buffer[n] = b;
            for (int step = n; step > 1; step /= 2)
                for (int i = 0; i < n; i += step)
                {
                    Vector2 p = Buffer[i], q = Buffer[i + step], d = q - p;
                    float off = jag * 0.42f * (0.25f + 0.75f * FxRandom.Value) * (FxRandom.Value < 0.5f ? -1f : 1f);
                    Buffer[i + step / 2] = (p + q) * 0.5f + new Vector2(-d.y, d.x) * off + d * (FxRandom.Signed * 0.08f);
                }
            return n + 1;
        }

        protected override void Drop()
        {
            W.Free(ref halo); W.Free(ref core); W.FreeLamp(ref lamp);
            if (side != null) for (int i = 0; i < side.Length; i++) W.Free(ref side[i]);
        }
        public override void Move(Vector2 p) { B += p - A; A = p; again = 0f; }
        public void Set(Vector2 from, Vector2 to) { A = from; B = to; again = 0f; }
        public override void Size(float s) { Thick = Mathf.Clamp(s, 0.005f, 5f); }
        public override void Tint(Color c) { Hue = c; Paint(); }
    }

    internal sealed class FxTrail : FxEffect
    {
        internal Color Hue;
        internal float Thick, Seconds, Power;
        private FxTrailPart halo, core;
        private FxSpritePart lamp;
        private Vector2 before;

        protected override void Begin()
        {
            before = At;
            halo = W.Trail(Layer, 1, At, Seconds);
            core = W.Trail(Layer, 2, At, Seconds * 0.7f);
            if (!Glow.IsDark(Hue) && Thick >= 0.15f) lamp = W.Lamp(Hue);
            Paint();
        }
        private void Paint()
        {
            if (halo == null) return;
            halo.Shine(Hue, Power * FxTune.TrailHalo);
            core.Shine(Glow.IsDark(Hue) ? Hue : Glow.Whiter(Hue, 0.7f), Power * FxTune.TrailCore);
            if (lamp != null) lamp.Shine(FxWorld.LampHue(Hue), FxTune.LampFull);
        }
        protected override void Draw(float dt, float shown)
        {
            var at = new Vector3(At.x, At.y, 0f);
            halo.T.localPosition = at;
            core.T.localPosition = at;
            // a jump and not a fast flight: no streak across the map
            if ((At - before).sqrMagnitude > Mathf.Max(16f, 40000f * dt * dt)) { halo.R.Clear(); core.R.Clear(); }
            before = At;
            shown *= Hue.a;
            halo.Look(Thick * 2.2f, shown);
            core.Look(Thick * 0.9f, shown);
            if (lamp != null) lamp.Set(At, 2.5f + Thick * 3f, 2.5f + Thick * 3f, 0f, shown * FxTune.LampPicture);
        }
        protected override void Lost() { Stop(Seconds); }
        public override void Stop(float fade)
        {
            base.Stop(fade <= 0.001f ? Seconds : Mathf.Min(fade, Seconds));
            if (halo != null && halo.R) halo.R.emitting = false;
            if (core != null && core.R) core.R.emitting = false;
        }
        protected override void Drop() { W.Free(ref halo); W.Free(ref core); W.FreeLamp(ref lamp); }
        public override void Size(float s) { Thick = Mathf.Clamp(s, 0.01f, 20f); }
        public override void Tint(Color c) { Hue = c; Paint(); }
    }

    /// <summary>Colour over the whole view: in front of everything (flash) or only over the map's background (shade).</summary>
    internal sealed class FxCover : FxEffect
    {
        internal Color Hue;
        internal float Strength, Seconds;
        internal bool Flash;
        private FxSpritePart cover;
        private float real;

        protected override void Begin()
        {
            cover = W.Screen(Flash);
            cover.Plain(Hue);
        }
        internal float Now { get { return Strength * Mathf.Clamp01(1f - real / Seconds); } }

        protected override void Draw(float dt, float shown)
        {
            Camera cam = Global.main ? Global.main.camera : null;
            if (!cam) { Finish(); return; }
            float a = Strength * shown;
            if (Flash)
            {
                // real time: a white screen must never stand still because the game is paused or slowed down
                real += Mathf.Min(Time.unscaledDeltaTime, 0.05f);
                if (real >= Seconds) { Finish(); return; }
                a = Now * shown;
            }
            Vector3 eye = cam.transform.position;
            float h = cam.orthographicSize * 2f * 1.7f;     // generous, because the camera moves after this
            cover.Set(eye, h * cam.aspect, h, 0f, a);
        }
        protected override void Drop() { W.Free(ref cover); }
        public override void Move(Vector2 p) { }
        public override void Tint(Color c) { Hue = c; if (cover != null) cover.Plain(c); }
    }

    /// <summary>Big comic lettering that pops up, trembles and goes.</summary>
    internal sealed class FxShout : FxEffect
    {
        internal string Text;
        internal Color Hue;
        internal float High, Shake;
        internal float Lift, LiftTo;            // pushed up by newer words of the same speaker
        internal object Speaker;
        private FxTextPart letters;
        private float tilt, jitter;
        private Vector2 tremble;

        protected override void Begin()
        {
            letters = W.Text(Text, Hue);
            tilt = FxRandom.Signed * 5f;
        }
        protected override void Draw(float dt, float shown)
        {
            float pop = Age < 0.08f ? Mathf.Lerp(1.9f, 0.9f, Age / 0.08f) : Age < 0.15f ? Mathf.Lerp(0.9f, 1f, (Age - 0.08f) / 0.07f) : 1f;
            jitter -= dt;
            if (jitter <= 0f)
            {
                jitter = 0.045f;
                float calm = Mathf.Lerp(1f, 0.35f, Mathf.Clamp01(Age / 0.6f));
                tremble = new Vector2(FxRandom.Signed, FxRandom.Signed) * (Shake * calm);
            }
            Lift = Mathf.Lerp(Lift, LiftTo, 1f - Mathf.Exp(-dt * 16f));
            letters.Set(At + tremble + new Vector2(0f, Lift), High * pop, tilt, shown * Hue.a);
        }
        protected override void Drop() { W.Free(ref letters); }
        public override void Size(float s) { High = Mathf.Clamp(s, 0.05f, 10f); }
        public override void Turn(float deg) { tilt = deg; }
        public override void Tint(Color c) { Hue = c; W.Free(ref letters); letters = W.Text(Text, c); }
    }
}
