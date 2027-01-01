using System;
using System.Collections.Generic;
using UnityEngine;

namespace Luaground
{
    /// <summary>
    /// Shared materials that shine. The colour goes into the material, because only a material can be brighter than 1.
    /// They are copies of the game's own "VeryBright" material and are kept until the game closes: whoever uses one never owns it.
    /// </summary>
    public static class Glow
    {
        private const int MaxMaterials = 512;
        private static readonly Dictionary<int, Material> cache = new Dictionary<int, Material>();
        private static readonly Material[] plain = new Material[FxTextures.Count];
        private static Material source;

        /// <summary>Additive HDR material for pictures, lines, trails and meshes. Power 1..8 as in Lua; do not change or destroy it.</summary>
        public static Material Material(Color c, float power) { return Hot(c, power * FxTune.Picture, FxTex.White); }

        /// <summary>linear: wanted brightness of the white parts, 1 = a white wall in full light.</summary>
        internal static Material Hot(Color hue, float linear, FxTex tex)
        {
            int r = Five(hue.r), g = Five(hue.g), b = Five(hue.b);
            int level = Mathf.Clamp(Mathf.RoundToInt(Mathf.Log(Mathf.Max(linear, 0.02f) / 0.02f, 2f) * 5f), 0, 63);
            int key = (int)tex << 21 | level << 15 | r << 10 | g << 5 | b;
            Material m;
            if (cache.TryGetValue(key, out m) && m) return m;
            if (cache.Count >= MaxMaterials && (m = Nearest(key)) != null) return m;
            m = new Material(Source());
            m.name = "fx shine";
            m.hideFlags = HideFlags.DontSave;
            if (tex != FxTex.White) m.mainTexture = FxTextures.Get(tex);
            float strength = 0.02f * Mathf.Pow(2f, level / 5f);
            SetColor(m, new Color(r / 31f, g / 31f, b / 31f), strength);
            cache[key] = m;
            return m;
        }

        /// <summary>Unity treats this colour property as sRGB, also above 1, so the linear value has to be encoded first.</summary>
        internal static void SetColor(Material m, Color hue, float linear)
        {
            var c = new Color(Encode(Decode(hue.r) * linear), Encode(Decode(hue.g) * linear), Encode(Decode(hue.b) * linear), 1f);
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            else m.SetColor("_TintColor", new Color(c.r * 0.73f, c.g * 0.73f, c.b * 0.73f, 0.5f));    // the older particle shader doubles it
        }
        private static float Encode(float l)
        {
            if (l <= 0.0031308f) return Mathf.Max(0f, l) * 12.92f;
            return l < 1f ? 1.055f * Mathf.Pow(l, 1f / 2.4f) - 0.055f : Mathf.Pow(l, 1f / 2.2f);
        }
        private static float Decode(float s) { return s <= 0.04045f ? s / 12.92f : Mathf.Pow((s + 0.055f) / 1.055f, 2.4f); }
        private static int Five(float x) { return Mathf.Clamp(Mathf.RoundToInt(x * 31f), 0, 31); }

        private static Material Nearest(int key)
        {
            Material best = null;
            int bestGap = int.MaxValue;
            foreach (KeyValuePair<int, Material> kv in cache)
            {
                if (kv.Key >> 21 != key >> 21 || !kv.Value) continue;
                int gap = Math.Abs((kv.Key >> 15 & 63) - (key >> 15 & 63)) * 2;
                for (int s = 0; s <= 10; s += 5) gap += Math.Abs((kv.Key >> s & 31) - (key >> s & 31));
                if (gap < bestGap) { bestGap = gap; best = kv.Value; }
            }
            return best;
        }

        internal static Material Source()
        {
            if (source) return source;
            try { source = ModAPI.FindMaterial("VeryBright"); } catch (Exception) { source = null; }
            if (!source)
            {
                var prefab = Resources.Load<GameObject>("Prefabs/LightningToolEntity");
                var line = prefab ? prefab.GetComponent<LineRenderer>() : null;
                if (line) source = line.sharedMaterial;
            }
            if (!source)
            {
                Shader s = Shader.Find("Legacy Shaders/Particles/Additive");
                Debug.LogWarning("Luaground: the game's VeryBright material was not found, effects will look different");
                source = new Material(s ? s : Shader.Find("Sprites/Default"));
            }
            return source;
        }

        /// <summary>Normal, unlit-by-itself material: smoke, shade, plain pictures. Colour and alpha come from the renderer.</summary>
        internal static Material Plain(FxTex tex)
        {
            Material m = plain[(int)tex];
            if (m) return m;
            m = NewPlain();
            if (tex != FxTex.White) m.mainTexture = FxTextures.Get(tex);
            return plain[(int)tex] = m;
        }
        internal static Material NewPlain()
        {
            Shader s = Shader.Find("Sprites/Default");
            Material m = s ? new Material(s) : new Material(ModAPI.FindMaterial("Sprites-Default"));
            m.name = "fx plain";
            m.hideFlags = HideFlags.DontSave;
            return m;
        }

        /// <summary>Light cannot be black. Such colours are painted normally instead, which gives black flames and black beams.</summary>
        internal static bool IsDark(Color c) { return c.maxColorComponent < 0.13f; }

        internal static Color Whiter(Color c, float amount) { return new Color(c.r + (1f - c.r) * amount, c.g + (1f - c.g) * amount, c.b + (1f - c.b) * amount, c.a); }
    }

    /// <summary>How much the computer and the player's settings allow right now. Shared by all mods, refreshed once per frame.</summary>
    internal static class FxLoad
    {
        private static int frame = -1;
        private static float average = 1f / 60f;
        public static float Amount = 1f;        // factor for the number of particles
        public static bool Fancy = true, Lighting = true;

        public static void Refresh()
        {
            if (Time.frameCount == frame) return;
            frame = Time.frameCount;
            // real time: in slow motion Time.smoothDeltaTime is small although the computer is just as busy
            average += (Mathf.Min(Time.unscaledDeltaTime, 0.2f) - average) * 0.06f;
            Preferences p = UserPreferenceManager.Current;
            Fancy = p == null || p.FancyEffects;
            Lighting = p == null || p.Lighting;
            Amount = Mathf.Lerp(1f, FxTune.LeastParticles, Mathf.InverseLerp(FxTune.SmoothFrame, FxTune.SlowFrame, average)) * (Fancy ? 1f : 0.5f);
        }
    }

    internal enum FxLayer { Back, Middle, Front, Top }

    internal static class FxOrder
    {
        private static bool ready;
        private static readonly int[] ids = new int[4];
        // People: back arm and leg = Background 0, trunk = Default 0, head, front leg and arm = Foreground 0 and 1. Walls = Top 0, map background = Bottom.
        private static readonly int[] orders = { -100, 50, 100, 100 };
        public const int Shade = -32000;

        public static void Of(FxLayer layer, int sub, out int id, out int order)
        {
            if (!ready)
            {
                ids[0] = SortingLayer.NameToID("Background"); ids[1] = SortingLayer.NameToID("Default");
                ids[2] = SortingLayer.NameToID("Foreground"); ids[3] = SortingLayer.NameToID("Top");
                ready = true;
            }
            id = ids[(int)layer];
            order = orders[(int)layer] + sub;
        }
    }

    // ---------------------------------------------------------------------- reusable pieces

    internal sealed class FxSpritePart
    {
        public readonly GameObject Go;
        public readonly Transform T;
        public readonly SpriteRenderer R;
        private Color tint;
        private float alpha, angle, w, h;

        public FxSpritePart(Transform root)
        {
            Go = new GameObject("fx sprite");
            T = Go.transform;
            T.SetParent(root, false);
            R = Go.AddComponent<SpriteRenderer>();
            FxWorld.Simple(R);
        }

        public void Use(int unityLayer, FxLayer layer, int sub, Sprite sprite)
        {
            int id, order;
            FxOrder.Of(layer, sub, out id, out order);
            if (Go.layer != unityLayer) Go.layer = unityLayer;
            R.sortingLayerID = id;
            R.sortingOrder = order;
            R.sprite = sprite;
            R.flipX = false;
            tint = Color.white;
            alpha = -1f; angle = 0f; w = h = 1f;
            T.localRotation = Quaternion.identity;
            T.localScale = Vector3.one;
            R.enabled = true;
        }

        public void Shine(Color hue, float linear)
        {
            bool dark = Glow.IsDark(hue);
            R.sharedMaterial = dark ? Glow.Plain(FxTex.White) : Glow.Hot(hue, linear, FxTex.White);
            tint = dark ? hue : Color.white;
            alpha = -1f;
        }
        public void Plain(Color c)
        {
            R.sharedMaterial = Glow.Plain(FxTex.White);
            tint = c;
            alpha = -1f;
        }

        public void Set(Vector2 at, float width, float height, float degrees, float a)
        {
            T.localPosition = new Vector3(at.x, at.y, 0f);
            if (degrees != angle) { angle = degrees; T.localRotation = Quaternion.Euler(0f, 0f, degrees); }
            if (width != w || height != h) { w = width; h = height; T.localScale = new Vector3(width, height, 1f); }
            a = Mathf.Clamp01(a);
            if (a != alpha) { alpha = a; R.color = new Color(tint.r, tint.g, tint.b, a); }
        }
    }

    internal sealed class FxLinePart
    {
        public readonly GameObject Go;
        public readonly LineRenderer R;
        private Color tint;
        private int count;

        public FxLinePart(Transform root)
        {
            Go = new GameObject("fx line");
            Go.transform.SetParent(root, false);
            R = Go.AddComponent<LineRenderer>();
            FxWorld.Simple(R);
            R.useWorldSpace = true;
            R.textureMode = LineTextureMode.Stretch;
            R.alignment = LineAlignment.View;
            R.generateLightingData = false;
        }

        public void Use(int unityLayer, FxLayer layer, int sub, int caps, AnimationCurve curve, bool loop)
        {
            int id, order;
            FxOrder.Of(layer, sub, out id, out order);
            if (Go.layer != unityLayer) Go.layer = unityLayer;
            R.sortingLayerID = id;
            R.sortingOrder = order;
            R.numCapVertices = caps;
            R.numCornerVertices = loop ? 0 : 1;
            R.loop = loop;
            R.widthCurve = curve;
            R.widthMultiplier = 0f;
            R.positionCount = count = 0;
            tint = Color.white;
            R.enabled = true;
        }

        public void Shine(Color hue, float linear, FxTex tex)
        {
            bool dark = Glow.IsDark(hue);
            R.sharedMaterial = dark ? Glow.Plain(tex) : Glow.Hot(hue, linear, tex);
            tint = dark ? hue : Color.white;
        }

        public void Points(Vector3[] p, int n)
        {
            if (count != n) R.positionCount = count = n;
            R.SetPositions(p);
        }
        public void Ends(Vector2 a, Vector2 b)
        {
            if (count != 2) R.positionCount = count = 2;
            R.SetPosition(0, a);
            R.SetPosition(1, b);
        }
        public void Look(float width, float a0, float a1)
        {
            R.widthMultiplier = width;
            R.startColor = new Color(tint.r, tint.g, tint.b, Mathf.Clamp01(a0));
            R.endColor = new Color(tint.r, tint.g, tint.b, Mathf.Clamp01(a1));
        }
    }

    internal sealed class FxTrailPart
    {
        public readonly GameObject Go;
        public readonly Transform T;
        public readonly TrailRenderer R;
        private Color tint;

        public FxTrailPart(Transform root)
        {
            Go = new GameObject("fx trail");
            T = Go.transform;
            T.SetParent(root, false);
            R = Go.AddComponent<TrailRenderer>();
            FxWorld.Simple(R);
            R.textureMode = LineTextureMode.Stretch;
            R.alignment = LineAlignment.View;
            R.generateLightingData = false;
            R.autodestruct = false;
            R.numCapVertices = 3;
            R.minVertexDistance = 0.06f;
            R.widthCurve = FxCurves.Taper;
        }

        public void Use(FxLayer layer, int sub, Vector2 at, float seconds)
        {
            int id, order;
            FxOrder.Of(layer, sub, out id, out order);
            R.sortingLayerID = id;
            R.sortingOrder = order;
            R.time = seconds;
            T.localPosition = new Vector3(at.x, at.y, 0f);
            R.enabled = true;
            R.Clear();
            R.emitting = true;
        }
        public void Shine(Color hue, float linear)
        {
            bool dark = Glow.IsDark(hue);
            R.sharedMaterial = dark ? Glow.Plain(FxTex.Line) : Glow.Hot(hue, linear, FxTex.Line);
            tint = dark ? hue : Color.white;
        }
        public void Look(float width, float a)
        {
            R.widthMultiplier = width;
            R.startColor = new Color(tint.r, tint.g, tint.b, Mathf.Clamp01(a));
            R.endColor = new Color(tint.r, tint.g, tint.b, 0f);
        }
    }

    /// <summary>Comic lettering: one text in front and nine dark copies behind it that form the outline and a shadow.</summary>
    internal sealed class FxTextPart
    {
        public const int Copies = 10;
        private const int FontPixels = 80;
        private static Font font;
        private static float unitsPerHeight = 1f;

        public readonly GameObject Go;
        public readonly Transform T;
        private readonly TextMesh[] texts = new TextMesh[Copies];
        private readonly MeshRenderer[] renderers = new MeshRenderer[Copies];
        private float alpha = -1f;
        private Color fill, outline;

        public FxTextPart(Transform root)
        {
            Go = new GameObject("fx text");
            T = Go.transform;
            T.SetParent(root, false);
            if (!font)
            {
                font = Font.CreateDynamicFontFromOSFont(new[] { "Impact", "Arial Black", "Arial" }, FontPixels);
                if (font) font.hideFlags = HideFlags.DontSave;
                else font = Resources.GetBuiltinResource<Font>("Arial.ttf");
            }
            for (int i = 0; i < Copies; i++)
            {
                var go = new GameObject("letters");
                go.layer = FxWorld.ScreenLayer;
                go.transform.SetParent(T, false);
                MeshRenderer r = go.AddComponent<MeshRenderer>();
                FxWorld.Simple(r);
                TextMesh t = go.AddComponent<TextMesh>();
                t.font = font;
                t.fontSize = FontPixels;
                t.fontStyle = FontStyle.Italic;
                t.richText = false;
                t.anchor = TextAnchor.LowerCenter;
                t.alignment = TextAlignment.Center;
                t.characterSize = 1f;
                if (font) r.sharedMaterial = font.material;
                int id, order;
                FxOrder.Of(FxLayer.Top, i == 0 ? 21 : 20, out id, out order);
                r.sortingLayerID = id;
                r.sortingOrder = order;
                texts[i] = t;
                renderers[i] = r;
            }
            Measure();
        }

        /// <summary>How large one capital letter comes out, so that `size` is the height of the letters in units.</summary>
        private void Measure()
        {
            unitsPerHeight = FontPixels * 0.079f;
            if (!font) return;
            T.localPosition = Vector3.zero; T.localRotation = Quaternion.identity; T.localScale = Vector3.one;
            texts[0].text = "H";
            float high = renderers[0].bounds.size.y;
            if (high > 0.5f && high < 50f) unitsPerHeight = high;
        }

        public void Use(string text, Color color)
        {
            fill = color;
            float light = color.r * 0.3f + color.g * 0.59f + color.b * 0.11f;
            outline = light < 0.22f ? Color.white : new Color(color.r * 0.1f, color.g * 0.1f, color.b * 0.1f + 0.02f);
            float far = 0.11f * unitsPerHeight;
            for (int i = 0; i < Copies; i++)
            {
                texts[i].text = text;
                float turn = (i - 1) * Mathf.PI / 4f;
                texts[i].transform.localPosition = i == 0 ? Vector3.zero
                    : i == 9 ? new Vector3(far * 1.4f, -far * 1.9f, 0f)
                    : new Vector3(Mathf.Cos(turn) * far, Mathf.Sin(turn) * far, 0f);
                renderers[i].enabled = true;
            }
            alpha = -1f;
        }

        public void Set(Vector2 at, float size, float degrees, float a)
        {
            float s = size / unitsPerHeight;
            T.localPosition = new Vector3(at.x, at.y, 0f);
            T.localRotation = Quaternion.Euler(0f, 0f, degrees);
            T.localScale = new Vector3(s, s, 1f);
            a = Mathf.Round(Mathf.Clamp01(a) * 12f) / 12f;      // every new colour rebuilds the text
            if (a == alpha) return;
            alpha = a;
            texts[0].color = new Color(fill.r, fill.g, fill.b, a);
            var o = new Color(outline.r, outline.g, outline.b, a * a);
            for (int i = 1; i < Copies; i++) texts[i].color = o;
        }

        public void Hide() { for (int i = 0; i < Copies; i++) if (renderers[i]) renderers[i].enabled = false; }
    }
}
