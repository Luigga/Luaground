using System;
using UnityEngine;

namespace Luaground
{
    /// <summary>The soft shapes that all effects are made of. White (or grey) with the shape in the alpha channel.</summary>
    internal enum FxTex { White, Soft, Ball, Lamp, Rim, Spark, Star, Puff, Flame, Shard, Line, LineCore, LineFlow }

    /// <summary>Draws those shapes in code, once per game start.</summary>
    internal static class FxTextures
    {
        public const int Count = 13;
        private static readonly Texture2D[] textures = new Texture2D[Count];
        private static readonly Sprite[] sprites = new Sprite[Count];

        public static Texture2D Get(FxTex kind)
        {
            Texture2D t = textures[(int)kind];
            if (t) return t;
            int w, h;
            Color32[] px = Draw(kind, out w, out h);
            bool line = kind == FxTex.Line || kind == FxTex.LineCore || kind == FxTex.LineFlow;
            t = new Texture2D(w, h, TextureFormat.RGBA32, true);
            t.name = "fx " + kind;
            t.hideFlags = HideFlags.DontSave;                   // survives a change of scene without being referenced there
            t.filterMode = FilterMode.Bilinear;
            t.wrapModeU = line ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
            t.wrapModeV = TextureWrapMode.Clamp;
            t.SetPixels32(px);
            t.Apply(true, true);
            return textures[(int)kind] = t;
        }

        /// <summary>The same as a sprite that is exactly 1 x 1 unit large.</summary>
        public static Sprite Sprite(FxTex kind)
        {
            Sprite s = sprites[(int)kind];
            if (s) return s;
            Texture2D t = Get(kind);
            s = UnityEngine.Sprite.Create(t, new Rect(0, 0, t.width, t.height), new Vector2(0.5f, 0.5f), t.width, 0, SpriteMeshType.FullRect);
            s.hideFlags = HideFlags.DontSave;
            return sprites[(int)kind] = s;
        }

        // ------------------------------------------------------------------ drawing (plain arithmetic, no engine calls)

        public static Color32[] Draw(FxTex kind, out int w, out int h)
        {
            w = h = 128;
            if (kind == FxTex.White) w = h = 4;
            else if (kind == FxTex.Line || kind == FxTex.LineCore) { w = 4; h = 64; }
            else if (kind == FxTex.LineFlow) { w = 256; h = 64; }
            var px = new Color32[w * h];
            for (int j = 0; j < h; j++)
                for (int i = 0; i < w; i++)
                {
                    float u = (i + 0.5f) / w, v = (j + 0.5f) / h;   // 0..1, v upwards
                    float grey = 1f;
                    float a = Shape(kind, u, v, ref grey);
                    byte g = Byte(grey);
                    px[j * w + i] = new Color32(g, g, g, Byte(a));
                }
            return px;
        }

        private static float Shape(FxTex kind, float u, float v, ref float grey)
        {
            float x = u * 2f - 1f, y = v * 2f - 1f;
            float r = (float)Math.Sqrt(x * x + y * y);
            switch (kind)
            {
                case FxTex.White: return 1f;
                case FxTex.Soft: return Fall(r, 4.2f);
                case FxTex.Ball: return Step(1f, 0.62f, r) * (0.72f + 0.28f * Step(0.9f, 0f, r));
                case FxTex.Lamp: { float q = Math.Max(0f, 1f - r * r); return q * q * q; }
                case FxTex.Rim: return r >= 1f ? 0f : (float)Math.Pow(Math.Min(1f, r / 0.9f), 6) * Step(1f, 0.9f, r);
                case FxTex.Spark: return Math.Min(1f, Fall(r, 14f) * 1.5f + Fall(r, 4f) * 0.35f);
                case FxTex.Star:
                {
                    float cross = 0.012f / (Math.Abs(x * y) + 0.012f);
                    return Math.Min(1f, Fall(r, 3f) * cross * (float)Math.Pow(Math.Max(0f, 1f - r), 1.2) * 1.6f + Fall(r, 22f));
                }
                case FxTex.Puff:
                {
                    float n = Fbm(u * 4f, v * 4f, 64, 11, 4);
                    float edge = r + (n - 0.5f) * 0.75f;            // the outline is eaten away by the noise
                    float light = Fbm(u * 5f + 7f, v * 5f, 64, 5, 3);
                    grey = Clamp(0.72f + 0.28f * v + (light - 0.5f) * 0.35f);
                    return Step(0.82f, 0.18f, edge) * (0.55f + 0.45f * n) * Step(1f, 0.86f, r);
                }
                case FxTex.Flame:
                {
                    // a tongue: round at the bottom, drawn out to a bent, ragged tip
                    float t = Clamp((v - 0.02f) / 0.96f);
                    float body = (float)Math.Pow(Math.Sin(Math.PI * Math.Pow(t, 0.62)), 0.75) * (1f - 0.45f * t) * 0.7f;
                    float mid = 0.24f * (float)Math.Sin(t * 5.2f) * t;
                    float n = Fbm(u * 5f, v * 3f, 64, 23, 3) - 0.5f;
                    float d = Math.Abs(x - mid + n * 0.5f * t) / Math.Max(0.02f, body);
                    return Step(1f, 0.05f, d) * (1f - 0.5f * t) * Step(0f, 0.45f, t) * Step(1f, 0.9f, v);
                }
                case FxTex.Shard:
                {
                    // an uneven splinter with a brighter half
                    float top = Edge(x, y, -0.18f, 0.95f, 0.42f, -0.1f), right = Edge(x, y, 0.42f, -0.1f, 0.05f, -0.92f);
                    float left = Edge(x, y, 0.05f, -0.92f, -0.36f, 0.1f), back = Edge(x, y, -0.36f, 0.1f, -0.18f, 0.95f);
                    float inside = Math.Min(Math.Min(top, right), Math.Min(left, back));
                    grey = Edge(x, y, -0.18f, 0.95f, 0.05f, -0.92f) > 0f ? 0.66f : 1f;
                    return Step(0f, 0.035f, inside);
                }
                case FxTex.Line: return Fall(Math.Abs(y), 4.2f);
                case FxTex.LineCore: return Step(1f, 0.35f, Math.Abs(y));
                case FxTex.LineFlow:
                {
                    // long streaks; u repeats without a seam
                    float wide = Fbm(u * 8f, v * 3f + 9f, 8, 41, 2), fine = Fbm(u * 16f, v * 14f, 16, 77, 3);
                    float edge = Math.Abs(y) * (1.1f + 0.75f * (wide - 0.35f));
                    return Clamp(Step(1f, 0.3f, edge) * (0.25f + 1.25f * fine * (0.55f + 0.9f * wide)) * Step(1f, 0.86f, Math.Abs(y)));
                }
            }
            return 0f;
        }

        /// <summary>A bell curve that is exactly 0 at r = 1.</summary>
        private static float Fall(float r, float k)
        {
            if (r >= 1f) return 0f;
            double end = Math.Exp(-k);
            return (float)((Math.Exp(-k * r * r) - end) / (1.0 - end));
        }

        /// <summary>Smooth step from 0 at a to 1 at b; a may be the larger one.</summary>
        private static float Step(float a, float b, float x)
        {
            float t = Clamp((x - a) / (b - a));
            return t * t * (3f - 2f * t);
        }

        /// <summary>Signed distance to the line from (ax, ay) to (bx, by); positive on its right.</summary>
        private static float Edge(float x, float y, float ax, float ay, float bx, float by)
        {
            float dx = bx - ax, dy = by - ay;
            return ((x - ax) * dy - (y - ay) * dx) / (float)Math.Sqrt(dx * dx + dy * dy);
        }

        private static float Clamp(float x) { return x < 0f ? 0f : x > 1f ? 1f : x; }
        private static byte Byte(float x) { return (byte)(Clamp(x) * 255f + 0.5f); }

        /// <summary>Layered noise, 0..1, repeating every `period` units along x.</summary>
        private static float Fbm(float x, float y, int period, int seed, int layers)
        {
            float sum = 0f, size = 0.5f, total = 0f;
            for (int i = 0; i < layers; i++)
            {
                sum += Noise(x, y, period, seed + i * 17) * size;
                total += size;
                x *= 2f; y *= 2f; period *= 2; size *= 0.5f;
            }
            return sum / total;
        }

        private static float Noise(float x, float y, int period, int seed)
        {
            int ix = (int)Math.Floor(x), iy = (int)Math.Floor(y);
            float fx = x - ix, fy = y - iy;
            fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy);
            float a = Hash(ix, iy, period, seed), b = Hash(ix + 1, iy, period, seed), c = Hash(ix, iy + 1, period, seed), d = Hash(ix + 1, iy + 1, period, seed);
            return (a + (b - a) * fx) + ((c + (d - c) * fx) - (a + (b - a) * fx)) * fy;
        }

        private static float Hash(int x, int y, int period, int seed)
        {
            x = (x % period + period) % period;
            unchecked
            {
                uint n = (uint)(x * 374761393 + y * 668265263 + seed * 1274126177);
                n = (n ^ n >> 13) * 1274126177u;
                return ((n ^ n >> 16) & 0xffff) / 65535f;
            }
        }
    }
}
