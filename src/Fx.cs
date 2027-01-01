/*
  BRIGHTNESS TABLE. Tuned on pictures from a small copy of the game's light, bloom and tone maths, never in the game itself.
  Tune them here and nowhere else.

  What reaches the eye = shape x brightness x light at that place.
    brightness  is linear. 1 = a white wall in full light; the bloom starts at 1; the tone mapper bleaches strong colours to white,
                so coloured parts should stay near 1..5 and only thin cores go to 6 and more.
    light       is the sum of all lamps there (+ 0.025). In a dark room a shining thing is only as bright as the lamp that it brings along.
                Above 1 it also lifts ordinary pictures into the bloom: too many strong lamps in one place look washed out.
  brightness = power (1..8, from Lua) x factor below. So `power=3` with factor 0.9 gives 2.7.

    too dark in a dark room      -> Lamp... up          everything white when effects overlap -> AuraFlame, GlowHeart, Lamp... down
    no bloom around a beam       -> BeamBody up         bodies vanish in their aura           -> AuraHalo, AuraFlame down
    colours pale                 -> ...Halo / ...Body down, or LampWhite down
*/
using System;
using MoonSharp.Interpreter;
using UnityEngine;

namespace Luaground
{
    internal static class FxTune
    {
        // factors for power
        public const float Picture = 1f;                                                    // fx.sprite with glow, shining overlays, Glow.Material
        public const float GlowHalo = 0.3f, GlowBall = 0.22f, GlowHeart = 0.35f;            // fx.glow: wide halo, coloured ball, white heart ...
        public const float GlowBallCurve = 1.4f, GlowHeartCurve = 1.8f;                     // ... with power to this exponent: weak ones stay soft, strong ones get a hard white middle
        public const float RingWave = 0.9f, RingEdge = 1.6f, RingRim = 0.3f;                // fx.ring: coloured band, thin edge, veil inside
        public const float SlashHalo = 0.6f, SlashBlade = 2f;
        public const float BeamHalo = 0.3f, BeamBody = 0.5f, BeamCore = 1.8f, BeamStrand = 0.55f;
        public const float BoltHalo = 0.35f, BoltCore = 2.5f;
        public const float TrailHalo = 0.7f, TrailCore = 1.5f;
        public const float Dot = 1.5f;                                                      // one particle of fx.burst and fx.stream
        public const float AuraFlame = 0.5f, AuraMist = 0.45f, AuraDot = 1.5f, AuraHalo = 0.14f;   // flames overlap 5 to 10 times
        public const float SmokeAlpha = 0.9f;

        // lamps: light given to the surroundings = LampFull x the factor of the effect, not depending on power
        public const float LampFull = 1.5f;
        public const float LampGlow = 0.5f, LampPicture = 0.35f, LampRing = 0.45f, LampBeam = 0.6f, LampBolt = 0.6f, LampBurst = 0.5f, LampAura = 0.35f;
        public const float LampWhite = 0.45f;               // 0 = light in the pure colour, 1 = white light

        // particles
        public const float SparkLength = 2.2f, SparkSpeedLength = 0.04f;    // sparks are drawn out: times their width + seconds of flight
        public const float BeamFlow = 16f, BeamSparks = 45f;                // speed of the pattern in units per second; sparks per second
        public const float SmoothFrame = 1f / 45f, SlowFrame = 1f / 14f, LeastParticles = 0.3f;    // fewer particles between these frame times

        // whole screen
        public const float FlashMost = 0.9f, FlashPlain = 0.35f;            // strongest flash; factor if the player switched fancy effects off
    }

    /// <summary>Base of everything that Lua sees as an "fx" handle, also of projectiles.</summary>
    public abstract class FxItem : MonoBehaviour, IGone
    {
        public ModHost Host;
        private Vector2 last;
        /// <summary>true once it is finished. Its object is destroyed at the end of that frame.</summary>
        public bool Gone { get; set; }
        /// <summary>Where it is; still answers with the last place after it is gone.</summary>
        public virtual Vector2 Position { get { if (this) last = transform.position; return last; } }
        public virtual void Move(Vector2 p) { if (this) transform.position = p; }
        public virtual void Turn(float deg) { if (this) transform.rotation = Quaternion.Euler(0f, 0f, deg); }
        public virtual void Size(float s) { }
        public virtual void Tint(Color c) { }
        public virtual void Alpha(float a) { }
        public virtual void Stop(float fade)
        {
            if (Gone) return;
            last = Position;
            Gone = true;
            if (this) Destroy(gameObject);
        }
    }

    /// <summary>fx.* for Lua. See API.md.</summary>
    public static class Fx
    {
        private sealed class Nothing : IGone { public bool Gone { get { return true; } } }

        private static readonly string[] Common = { "x", "y", "life", "follow", "layer", "delay" };
        private static readonly string[] Lines = { "x1", "y1", "x2", "y2", "width", "color", "power", "life", "layer" };
        private static readonly string[] SprayNames = { "count", "color", "color2", "size", "speed", "spread", "angle", "gravity", "drag", "glow", "image", "spin", "shape", "inward" };

        private static string[] And(string[] a, params string[] b)
        {
            var r = new string[a.Length + b.Length];
            a.CopyTo(r, 0);
            b.CopyTo(r, a.Length);
            return r;
        }

        public static void Install(ModHost host)
        {
            Assets.Install(host);
            var w = new FxWorld(host);
            try { for (int i = 0; i < FxTextures.Count; i++) FxTextures.Get((FxTex)i); }      // now, not in the middle of a fight
            catch (Exception e) { host.Log("the effect pictures could not be drawn: " + e.Message); }

            var fx = new Table(host.Box.Script);
            host.Box.Script.Globals["fx"] = fx;
            Pictures(host, w, fx);
            Light(host, w, fx);
            Particles(host, w, fx);
            Screen(host, w, fx);
            Methods(host);
        }

        // ------------------------------------------------------------------ creating

        /// <summary>Call it after all options were read, because reading may fail. null = not allowed now or nothing left to follow.</summary>
        private static T New<T>(FxWorld w, Table t, float life) where T : FxEffect
        {
            Handle h = Target(t);
            FxFollow follow = FxFollow.Make(h);
            if (h != null && follow == null) return null;       // it belongs to an effect that was left out
            return New<T>(w, follow, new Vector2(Args.Num(t, "x", 0f, -Args.FarAway, Args.FarAway), Args.Num(t, "y", 0f, -Args.FarAway, Args.FarAway)),
                life, Args.Num(t, "delay", 0f, 0f, 600f), Layer(t));
        }
        private static T New<T>(FxWorld w, FxFollow follow, Vector2 offset, float life, float wait, FxLayer layer) where T : FxEffect
        {
            if (!w.Room(typeof(T) == typeof(FxBurst))) return null;
            Vector2 at;
            int facing;
            if (follow != null && !follow.Find(out at, out facing)) return null;
            var go = new GameObject("fx");
            go.AddComponent<Optout>();
            T e = go.AddComponent<T>();
            e.Host = w.Host;
            e.W = w;
            e.Follow = follow;
            e.Offset = offset;
            e.Life = life;
            e.Wait = wait;
            e.Layer = layer;
            return e;
        }

        private static DynValue Show(FxWorld w, FxEffect e)
        {
            w.Run(e);
            return w.Host.Wrap(e, "fx");
        }
        /// <summary>The handle of an effect that was left out: already gone, never nil.</summary>
        private static DynValue None(FxWorld w, Vector2 at)
        {
            DynValue v = w.Host.Wrap(new Nothing(), "fx");
            Args.ToHandle(v).LastPosition = at;
            return v;
        }
        private static DynValue None(FxWorld w, Table t)
        {
            Handle h = Target(t);
            return None(w, h != null ? h.LastPosition : new Vector2(Args.Num(t, "x", 0f, -Args.FarAway, Args.FarAway), Args.Num(t, "y", 0f, -Args.FarAway, Args.FarAway)));
        }

        private static Handle Target(Table t)
        {
            Handle h = Args.Thing(t, "follow");
            if (h != null && h.Kind == "sound") throw new ScriptRuntimeException("follow must be a person, limb, object or effect");
            return h;
        }
        private static FxLayer Layer(Table t)
        {
            switch (Args.Text(t, "layer", "front"))
            {
                case "front": return FxLayer.Front;
                case "back": return FxLayer.Back;
                case "middle": return FxLayer.Middle;
                case "top": return FxLayer.Top;
                default: throw new ScriptRuntimeException("layer must be \"front\", \"back\", \"middle\" or \"top\"");
            }
        }
        private static float Life(Table t, float def) { return Args.Num(t, "life", def, 0f, 3600f); }

        // ------------------------------------------------------------------ pictures, glow, ring, slash

        private static void Pictures(ModHost host, FxWorld w, Table fx)
        {
            string[] spriteNames = And(Common, "image", "size", "to", "angle", "spin", "color", "alpha", "fade", "fadein", "glow", "vx", "vy", "flip", "stretch");
            host.Box.Add(fx, "sprite", a =>
            {
                Table t = Args.Options(a, 0, "fx.sprite", spriteNames);
                string file = Args.Text(t, "image", null, 200);
                if (file == null) throw new ScriptRuntimeException("fx.sprite needs an image, for example image=\"art/disc.png\"");
                Texture2D texture = Assets.Texture(host, file);
                Sprite image = Assets.Sprite(host, file, texture.height, new Vector2(0.5f, 0.5f));
                float size = Args.Num(t, "size", 1f, 0.01f, 200f), to = Args.Num(t, "to", size, 0.01f, 200f);
                float angle = Args.Num(t, "angle", 0f, -100000f, 100000f), spin = Args.Num(t, "spin", 0f, -7200f, 7200f);
                Color color = Args.Color(t, "color", "#ffffff");
                float alpha = Args.Num(t, "alpha", 1f, 0f, 1f), fade = Args.Num(t, "fade", 0.3f, 0f, 60f), fadein = Args.Num(t, "fadein", 0f, 0f, 60f);
                float glow = Args.Num(t, "glow", 0f, 0f, 8f), stretch = Args.Num(t, "stretch", 1f, 0.01f, 50f);
                var drift = new Vector2(Args.Num(t, "vx", 0f, -500f, 500f), Args.Num(t, "vy", 0f, -500f, 500f));
                var e = New<FxPicture>(w, t, Life(t, 1f));
                if (!e) return None(w, t);
                e.Image = image; e.High = size; e.HighEnd = to; e.Angle = angle; e.Spin = spin; e.Hue = color; e.Alpha(alpha);
                e.FadeOut = fade; e.FadeIn = fadein; e.Shine = glow; e.Stretch = stretch; e.Drift = drift; e.Flip = Args.Flag(t, "flip", false);
                return Show(w, e);
            });

            string[] glowNames = And(Common, "size", "to", "color", "power", "fade", "fadein", "light", "stretch", "angle");
            host.Box.Add(fx, "glow", a =>
            {
                Table t = Args.Options(a, 0, "fx.glow", glowNames);
                float size = Args.Num(t, "size", 1f, 0.01f, 100f), to = Args.Num(t, "to", size, 0.01f, 100f);
                Color color = Args.Color(t, "color", "#88ccff");
                float power = Args.Num(t, "power", 2f, 0f, 8f), fade = Args.Num(t, "fade", 0.3f, 0f, 60f), fadein = Args.Num(t, "fadein", 0f, 0f, 60f);
                float stretch = Args.Num(t, "stretch", 1f, 0.01f, 50f), angle = Args.Num(t, "angle", 0f, -100000f, 100000f);
                var e = New<FxGlow>(w, t, Life(t, 1f));
                if (!e) return None(w, t);
                e.Wide = size; e.WideEnd = to; e.Hue = color; e.Power = power; e.FadeOut = fade; e.FadeIn = fadein;
                e.Stretch = stretch; e.Angle = angle; e.Light = Args.Flag(t, "light", true);
                return Show(w, e);
            });

            string[] ringNames = And(Common, "from", "to", "width", "color", "power");
            host.Box.Add(fx, "ring", a =>
            {
                Table t = Args.Options(a, 0, "fx.ring", ringNames);
                float from = Args.Num(t, "from", 0.2f, 0f, 200f), to = Args.Num(t, "to", 3f, 0f, 200f), width = Args.Num(t, "width", 0.15f, 0.005f, 20f);
                Color color = Args.Color(t, "color", "#88ccff");
                float power = Args.Num(t, "power", 2f, 0f, 8f);
                var e = New<FxRing>(w, t, Life(t, 1f));
                if (!e) return None(w, t);
                e.From = from; e.To = to; e.Thick = width; e.Hue = color; e.Power = power; e.FadeOut = 0.08f;
                return Show(w, e);
            });

            string[] slashNames = And(Common, "angle", "size", "width", "sweep", "color", "power", "flip");
            host.Box.Add(fx, "slash", a =>
            {
                Table t = Args.Options(a, 0, "fx.slash", slashNames);
                float angle = Args.Num(t, "angle", 0f, -100000f, 100000f), size = Args.Num(t, "size", 2f, 0.05f, 100f), width = Args.Num(t, "width", 0.35f, 0.005f, 20f);
                float sweep = Args.Num(t, "sweep", 140f, 5f, 360f), power = Args.Num(t, "power", 3f, 0f, 8f);
                Color color = Args.Color(t, "color", "#ffffff");
                var e = New<FxSlash>(w, t, Life(t, 0.18f));
                if (!e) return None(w, t);
                e.Angle = angle; e.High = size; e.Thick = width; e.Sweep = sweep; e.Power = power; e.Hue = color; e.FadeOut = 0.07f;
                e.Flip = Args.Flag(t, "flip", false);
                return Show(w, e);
            });
        }

        // ------------------------------------------------------------------ beams, bolts, trails

        private static void Light(ModHost host, FxWorld w, Table fx)
        {
            string[] beamNames = And(Lines, "core", "wobble");
            host.Box.Add(fx, "beam", a =>
            {
                Table t = Args.Options(a, 0, "fx.beam", beamNames);
                var from = new Vector2(Args.Need(t, "x1"), Args.Need(t, "y1"));
                var to = new Vector2(Args.Need(t, "x2"), Args.Need(t, "y2"));
                float width = Args.Num(t, "width", 0.5f, 0.01f, 30f), power = Args.Num(t, "power", 3f, 0f, 8f), wobble = Args.Num(t, "wobble", 0.1f, 0f, 2f);
                Color color = Args.Color(t, "color", "#66ccff"), core = Args.Color(t, "core", "#ffffff");
                var e = New<FxBeam>(w, null, from, Life(t, 0f), 0f, Layer(t));
                if (!e) return None(w, from);
                e.Set(from, to);
                e.Thick = width; e.Power = power; e.Wobble = wobble; e.Hue = color; e.Core = core; e.FadeOut = 0.15f;
                return Show(w, e);
            });

            string[] boltNames = And(Lines, "jag", "branches");
            host.Box.Add(fx, "bolt", a =>
            {
                Table t = Args.Options(a, 0, "fx.bolt", boltNames);
                var from = new Vector2(Args.Need(t, "x1"), Args.Need(t, "y1"));
                var to = new Vector2(Args.Need(t, "x2"), Args.Need(t, "y2"));
                float width = Args.Num(t, "width", 0.08f, 0.005f, 5f), power = Args.Num(t, "power", 4f, 0f, 8f), jag = Args.Num(t, "jag", 0.35f, 0f, 2f);
                int branches = (int)Args.Num(t, "branches", 2f, 0f, FxBolt.MaxBranches);
                Color color = Args.Color(t, "color", "#aaddff");
                var e = New<FxBolt>(w, null, from, Life(t, 0.15f), 0f, Layer(t));
                if (!e) return None(w, from);
                e.Set(from, to);
                e.Thick = width; e.Power = power; e.Jag = jag; e.Branches = FxLoad.Fancy ? branches : Mathf.Min(1, branches); e.Hue = color; e.FadeOut = 0.07f;
                return Show(w, e);
            });

            string[] trailNames = { "follow", "width", "time", "color", "power", "x", "y", "life" };
            host.Box.Add(fx, "trail", a =>
            {
                Table t = Args.Options(a, 0, "fx.trail", trailNames);
                if (Target(t) == null) throw new ScriptRuntimeException("fx.trail needs something to follow: follow=...");
                float width = Args.Num(t, "width", 0.2f, 0.005f, 20f), time = Args.Num(t, "time", 0.3f, 0.02f, 10f), power = Args.Num(t, "power", 2f, 0f, 8f);
                Color color = Args.Color(t, "color", "#ffffff");
                var e = New<FxTrail>(w, t, Life(t, 0f));
                if (!e) return None(w, t);
                e.Thick = width; e.Seconds = time; e.Power = power; e.Hue = color; e.FadeOut = Mathf.Min(0.3f, time);
                return Show(w, e);
            });
        }

        // ------------------------------------------------------------------ particles

        private static FxSpray Spray(ModHost host, Table t)
        {
            var s = new FxSpray();
            string shape = Args.Text(t, "shape", "dot"), file = Args.Text(t, "image", null, 200);
            switch (shape)
            {
                case "dot": s.Look.Shape = FxShape.Dot; break;
                case "spark": s.Look.Shape = FxShape.Spark; break;
                case "smoke": s.Look.Shape = FxShape.Smoke; break;
                case "shard": s.Look.Shape = FxShape.Shard; break;
                default: throw new ScriptRuntimeException("shape must be \"dot\", \"spark\", \"smoke\" or \"shard\"");
            }
            if (file != null)
            {
                s.Look.Image = Assets.Texture(host, file);
                s.Look.Shape = FxShape.Image;
                s.Aspect = (float)s.Look.Image.width / s.Look.Image.height;
            }
            s.Color = Args.Color(t, "color", "#ffffff");
            s.Color2 = Args.Text(t, "color2", null) == null ? s.Color : Args.Color(t, "color2", "#ffffff");
            s.Size = Args.Num(t, "size", 0.12f, 0.005f, 10f);
            s.Speed = Args.Num(t, "speed", 4f, 0f, 200f);
            s.Spread = Args.Num(t, "spread", 360f, 0f, 360f);
            s.Angle = Args.Num(t, "angle", 90f, -100000f, 100000f);
            s.Life = Args.Num(t, "life", 0.6f, 0.02f, 20f);
            s.Spin = Args.Num(t, "spin", 0f, -7200f, 7200f);
            s.Look.Inward = Args.Flag(t, "inward", false);
            s.Look.Gravity = s.Look.Inward ? 0f : Args.Num(t, "gravity", 0f, -20f, 20f);
            s.Look.Drag = s.Look.Inward ? 0f : Args.Num(t, "drag", 1f, 0f, 30f);
            // smoke is a normal picture unless somebody asks for shining smoke
            float glow = Args.Num(t, "glow", s.Look.Shape == FxShape.Smoke ? 0f : 2f, 0f, 8f);
            s.Look.Light = Glow.IsDark(s.Color) ? 0f : glow * (file != null ? FxTune.Picture : FxTune.Dot);
            s.Look.Layer = Layer(t);
            s.Look.Round();
            return s;
        }

        private static void Particles(ModHost host, FxWorld w, Table fx)
        {
            string[] burstNames = And(Common, SprayNames);
            host.Box.Add(fx, "burst", a =>
            {
                Table t = Args.Options(a, 0, "fx.burst", burstNames);
                FxSpray s = Spray(host, t);
                int count = (int)Args.Num(t, "count", 20f, 0f, 400f);
                var e = New<FxBurst>(w, t, s.Life);
                if (!e) return None(w, t);
                e.Spray = s; e.Count = count;
                return Show(w, e);
            });

            string[] streamNames = And(burstNames, "rate", "time");
            host.Box.Add(fx, "stream", a =>
            {
                Table t = Args.Options(a, 0, "fx.stream", streamNames);
                FxSpray s = Spray(host, t);
                float rate = Args.Num(t, "rate", 40f, 0f, 500f), time = Args.Num(t, "time", 0f, 0f, 3600f);
                var e = New<FxStream>(w, t, time);
                if (!e) return None(w, t);
                e.Spray = s; e.Rate = rate;
                return Show(w, e);
            });

            host.Box.Add(fx, "aura", a =>
            {
                Table t = Args.Options(a, 0, "fx.aura", "target", "color", "color2", "style", "size", "rate", "power", "light");
                Handle h = Args.Thing(t, "target");
                if (h == null || h.Kind == "fx" || h.Kind == "sound") throw new ScriptRuntimeException("fx.aura needs a target: target=person");
                FxAuraStyle style;
                switch (Args.Text(t, "style", "flame"))
                {
                    case "flame": style = FxAuraStyle.Flame; break;
                    case "glow": style = FxAuraStyle.Glow; break;
                    case "spark": style = FxAuraStyle.Spark; break;
                    case "smoke": style = FxAuraStyle.Smoke; break;
                    default: throw new ScriptRuntimeException("style must be \"flame\", \"glow\", \"spark\" or \"smoke\"");
                }
                Color color = Args.Color(t, "color", "#ffdd55");
                Color color2 = Args.Text(t, "color2", null) == null ? FxAura.Deeper(color) : Args.Color(t, "color2", "#ffffff");
                float size = Args.Num(t, "size", 1f, 0.1f, 10f), rate = Args.Num(t, "rate", 30f, 0f, 300f), power = Args.Num(t, "power", 2f, 0f, 8f);
                bool light = Args.Flag(t, "light", true);
                PersonBehaviour p = h.Person;
                PhysicalBehaviour thing = p ? null : h.Body;
                FxAura e = p || thing ? New<FxAura>(w, p ? FxFollow.On(p) : FxFollow.Make(h), Vector2.zero, 0f, 0f, FxLayer.Front) : null;
                if (!e) return None(w, h.LastPosition);
                e.Person = p; e.Thing = thing; e.Inner = color; e.Outer = color2; e.Style = style; e.Scale = size; e.Rate = rate; e.Power = power; e.Light = light;
                e.FadeIn = 0.15f; e.FadeOut = 0.35f;
                return Show(w, e);
            });
        }

        // ------------------------------------------------------------------ whole screen and lettering

        private static void Screen(ModHost host, FxWorld w, Table fx)
        {
            FxCover flash = null;
            host.Box.Add(fx, "flash", a =>
            {
                Color color = Args.ParseColor(Args.Text(a, 0, "color"), "color");
                float alpha = Args.Num(a, 1, "alpha", 0.5f, 0f, 1f), seconds = Args.Num(a, 2, "seconds", 0.2f, 0.02f, 5f);
                alpha = Mathf.Min(alpha, FxTune.FlashMost) * color.a * (FxLoad.Fancy ? 1f : FxTune.FlashPlain);
                // flashes do not add up: the stronger one wins
                if (flash && !flash.Gone)
                {
                    if (flash.Now > alpha) return None(w, Vector2.zero);
                    flash.Stop(0f);
                }
                var e = New<FxCover>(w, null, Vector2.zero, 0f, 0f, FxLayer.Top);
                if (!e) return None(w, Vector2.zero);
                e.Hue = color; e.Strength = alpha; e.Seconds = seconds; e.Flash = true;
                flash = e;
                return Show(w, e);
            });

            host.Box.Add(fx, "shade", a =>
            {
                Color color = Args.ParseColor(Args.Text(a, 0, "color"), "color");
                float alpha = Args.Num(a, 1, "alpha", 0.6f, 0f, 1f), seconds = Args.Num(a, 2, "seconds", 0f, 0f, 3600f), fade = Args.Num(a, 3, "fade", 0.4f, 0f, 60f);
                var e = New<FxCover>(w, null, Vector2.zero, seconds, 0f, FxLayer.Back);
                if (!e) return None(w, Vector2.zero);
                e.Hue = color; e.Strength = alpha * color.a; e.FadeIn = e.FadeOut = fade;
                return Show(w, e);
            });

            host.Box.Add(fx, "shout", a =>
            {
                Table t = Args.Options(a, 0, "fx.shout", "text", "x", "y", "color", "size", "life", "follow", "shake");
                string text = Args.Text(t, "text", null, 200);
                if (text == null) throw new ScriptRuntimeException("fx.shout needs a text");
                Color color = Args.Color(t, "color", "#ffffff");
                float size = Args.Num(t, "size", 0.5f, 0.05f, 10f), shake = Args.Num(t, "shake", 0.03f, 0f, 2f), life = Life(t, 1.2f);
                Handle h = Target(t);
                FxFollow follow = FxFollow.Make(h);
                if (h != null && follow == null) return None(w, t);
                float above = follow == null ? 0f : follow.IsPerson ? 1.25f : 0.6f;     // "above something" if no y is given
                var at = new Vector2(Args.Num(t, "x", 0f, -Args.FarAway, Args.FarAway), Args.Num(t, "y", above, -Args.FarAway, Args.FarAway));
                return (host.Shouts ? Shout(w, follow, at, text, color, size, life, shake) : null) ?? None(w, t);
            });
        }

        private static DynValue Shout(FxWorld w, FxFollow follow, Vector2 at, string text, Color color, float size, float life, float shake)
        {
            var e = New<FxShout>(w, follow, at, life, 0f, FxLayer.Top);
            if (!e) return null;
            e.Text = text; e.Hue = color; e.High = size; e.Shake = shake; e.FadeOut = 0.25f;
            if (follow != null) w.LiftShouts(e.Speaker = follow.Key, size * 1.35f);
            return Show(w, e);
        }

        /// <summary>person:say(text, color) without Lua.</summary>
        public static DynValue Say(ModHost host, PersonBehaviour p, string text, Color color)
        {
            FxWorld w = FxWorld.Of(host);
            if (w == null || !p || string.IsNullOrEmpty(text) || !host.Shouts) return DynValue.Nil;
            return Shout(w, FxFollow.On(p), new Vector2(0f, 1.25f), text.Length > 200 ? text.Substring(0, 200) : text, color, 0.5f, 1.2f, 0.03f) ?? None(w, Vector2.zero);
        }

        // ------------------------------------------------------------------ handle methods

        private static FxItem Alive(Handle h)
        {
            var i = h.Target as FxItem;
            return i && !i.Gone ? i : null;
        }

        private static void Methods(ModHost host)
        {
            host.Method("fx", "move", (h, a) => { Vector2 p = Args.Point(a, 1); FxItem i = Alive(h); if (i) i.Move(p); return DynValue.Nil; });
            host.Method("fx", "turn", (h, a) => { float d = Args.Num(a, 1, "angle", -100000f, 100000f); FxItem i = Alive(h); if (i) i.Turn(d); return DynValue.Nil; });
            host.Method("fx", "size", (h, a) => { float s = Args.Num(a, 1, "size", 0.005f, 200f); FxItem i = Alive(h); if (i) i.Size(s); return DynValue.Nil; });
            host.Method("fx", "color", (h, a) => { Color c = Args.ParseColor(Args.Text(a, 1, "color"), "color"); FxItem i = Alive(h); if (i) i.Tint(c); return DynValue.Nil; });
            host.Method("fx", "alpha", (h, a) => { float s = Args.Num(a, 1, "alpha", 0f, 1f); FxItem i = Alive(h); if (i) i.Alpha(s); return DynValue.Nil; });
            host.Method("fx", "stop", (h, a) =>
            {
                FxItem i = Alive(h);
                var e = i as FxEffect;
                float fade = Args.Num(a, 1, "fade", e != null ? Mathf.Min(e.FadeOut, 1f) : 0f, 0f, 60f);
                if (i) i.Stop(fade);
                return DynValue.Nil;
            });
            host.Method("fx", "alive", (h, a) =>
            {
                FxItem i = Alive(h);
                var e = i as FxEffect;
                return DynValue.NewBoolean(i && (e == null || !e.Stopping));
            });
            host.Method("fx", "pos", (h, a) =>
            {
                var i = h.Target as FxItem;
                if ((object)i != null)
                    try { h.LastPosition = i.Position; } catch (Exception) { }      // a destroyed one may not know its place any more
                return ModHost.XY(h.LastPosition);
            });
            host.Method("fx", "set", (h, a) =>
            {
                Vector2 from = Args.Point(a, 1), to = Args.Point(a, 3);
                FxItem i = Alive(h);
                var beam = i as FxBeam;
                var bolt = i as FxBolt;
                if (beam) beam.Set(from, to);
                else if (bolt) bolt.Set(from, to);
                else if (i) throw new ScriptRuntimeException("only beams and bolts have :set(x1, y1, x2, y2); use :move(x, y)");
                return DynValue.Nil;
            });
            host.Method("fx", "width", (h, a) => { float s = Args.Num(a, 1, "width", 0.005f, 30f); FxItem i = Alive(h); if (i) i.Size(s); return DynValue.Nil; });
        }
    }
}
