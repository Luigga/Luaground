using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Luaground
{
    /// <summary>Sizes and colours of a mod's window. One unit is one pixel on a 1920 x 1080 screen.</summary>
    internal static class MenuLook
    {
        public const float Corner = 14, Title = 84, Foot = 34, Side = 176, Pad = 16;
        public const float TabHeight = 42, TabGap = 4, TabCorner = 9, TabIcon = 20;
        public const float Gap = 6, ItemCorner = 9, RowHeight = 42, TallRow = 52, ButtonHeight = 38, ButtonGap = 8;
        public const float CardWidth = 128, CardGap = 10, CardName = 32, CardPicture = 0.82f, CardCorner = 10;
        public const float SwitchWidth = 42, SwitchHeight = 22, Knob = 16;
        public const float SliderLabel = 0.36f, SliderValue = 72, Track = 6, SliderKnob = 16;
        public const float ChoiceWidth = 250, Bar = 5, BarZone = 16;
        public const float TitleSize = 25, SubtitleSize = 14, TabSize = 15.5f, LabelSize = 15.5f, SmallSize = 13, TextSize = 14.5f, HeaderSize = 13, CardSize = 14, ToastSize = 16;
        public const float ToastHeight = 42, ToastGap = 8, ToastTop = 26;

        public static readonly Color Top = Hex(0x1b1b28, 0.97f), Bottom = Hex(0x111119, 0.97f), SideBack = Hex(0x000000, 0.22f);
        public static readonly Color White = Hex(0xf4f4fa, 1), Grey = Hex(0xb0b0c2, 1), Dim = Hex(0x8c8ca0, 1);
        public static readonly Color Item = Hex(0xffffff, 0.045f), Over = Hex(0xffffff, 0.065f), Edge = Hex(0xffffff, 0.09f), Off = Hex(0x3b3b4c, 1), Well = Hex(0x000000, 0.34f);

        private static Color Hex(int rgb, float a) { return new Color((rgb >> 16 & 255) / 255f, (rgb >> 8 & 255) / 255f, (rgb & 255) / 255f, a); }
        public static Color Fade(Color c, float a) { c.a = a; return c; }
        public static Color Mix(Color a, Color b, float t) { Color c = Color.Lerp(a, b, t); c.a = 1; return c; }
        /// <summary>A light version of a colour that is easy to read on the dark window.</summary>
        public static Color Light(Color c) { return Mix(c, Color.white, 0.45f); }

        /// <summary>Moves a value smoothly towards its aim. False when it is there already.</summary>
        public static bool Glide(ref float v, float aim, float dt, float speed)
        {
            if (v == aim) return false;
            v = Mathf.Lerp(aim, v, Mathf.Exp(-speed * dt));
            if (Mathf.Abs(v - aim) < 0.004f) v = aim;
            return true;
        }
    }

    /// <summary>A rectangle with round corners, drawn as a mesh, so that it is sharp at every size: filled, outline or soft shadow, one or two colours, or a picture.</summary>
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class MenuShape : MaskableGraphic
    {
        /// <summary>One screen pixel in the units of the window; the width of the smooth edge.</summary>
        public static float Pixel = 1;

        private float radius, line, soft, fade = 1;
        private int square;                             // corners that are not round: 1 top right, 2 top left, 4 bottom left, 8 bottom right
        private Color second;
        private int along;                              // 0 one colour, 1 from left to right, 2 from top to bottom
        private Texture picture;
        private static readonly float[] offset = new float[4], alpha = new float[4];

        public override Texture mainTexture { get { return picture ? picture : base.mainTexture; } }

        public MenuShape Round(float r) { radius = r; SetVerticesDirty(); return this; }
        public MenuShape Square(bool topRight, bool topLeft, bool bottomLeft, bool bottomRight)
        {
            square = (topRight ? 1 : 0) | (topLeft ? 2 : 0) | (bottomLeft ? 4 : 0) | (bottomRight ? 8 : 0);
            SetVerticesDirty();
            return this;
        }
        public MenuShape Outline(float width) { line = width; SetVerticesDirty(); return this; }
        public MenuShape Shadow(float width) { soft = width; SetVerticesDirty(); return this; }
        public MenuShape Across(Color left, Color right) { color = left; second = right; along = 1; SetVerticesDirty(); return this; }
        public MenuShape Down(Color top, Color bottom) { color = top; second = bottom; along = 2; SetVerticesDirty(); return this; }
        public MenuShape Picture(Texture t) { picture = t; SetVerticesDirty(); SetMaterialDirty(); return this; }

        /// <summary>Extra transparency that changes without building the mesh again.</summary>
        public float Visible
        {
            get { return fade; }
            set { if (fade == value) return; fade = value; if (isActiveAndEnabled) canvasRenderer.SetAlpha(value); }
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            canvasRenderer.cullTransparentMesh = !raycastTarget;     // what reacts to the mouse is always drawn
            canvasRenderer.SetAlpha(fade);
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            try { Fill(vh); } catch (Exception) { vh.Clear(); }
        }

        private void Fill(VertexHelper vh)
        {
            Rect r = rectTransform.rect;
            float w = r.width, h = r.height, px = Mathf.Max(Pixel, 0.01f);
            if (w <= 0 || h <= 0) return;
            float rad = Mathf.Clamp(radius, 0, Mathf.Min(w, h) / 2);
            int loops;
            bool filled = line <= 0;
            if (soft > 0)
            {
                loops = 4;
                offset[0] = 0; offset[1] = -soft * 0.35f; offset[2] = -soft * 0.7f; offset[3] = -soft;
                alpha[0] = 0; alpha[1] = 0.18f; alpha[2] = 0.6f; alpha[3] = 1;
            }
            else if (!filled)
            {
                loops = 4;
                offset[0] = px / 2; offset[1] = -px / 2; offset[2] = Mathf.Min(-px / 2, px / 2 - line); offset[3] = -px / 2 - line;
                alpha[0] = 0; alpha[1] = alpha[2] = 1; alpha[3] = 0;
            }
            else
            {
                loops = 2;
                offset[0] = px / 2; offset[1] = -px / 2;
                alpha[0] = 0; alpha[1] = 1;
            }

            int steps = rad < 0.5f ? 1 : Mathf.Clamp(Mathf.CeilToInt(Mathf.Sqrt(rad / px) * 1.6f), 2, 12), n = 4 * (steps + 1);
            Vector2 c = r.center;
            float coverX = 1, coverY = 1;
            if (picture && picture.height > 0)          // fill the shape, cut off what is too much
            {
                float wide = (float)picture.width / picture.height / (w / h);
                if (wide > 1) coverX = 1 / wide; else coverY = wide;
            }
            for (int l = 0; l < loops; l++)
            {
                float hw = Mathf.Max(0, w / 2 + offset[l]), hh = Mathf.Max(0, h / 2 + offset[l]);
                float rr = Mathf.Clamp(rad + offset[l], 0, Mathf.Min(hw, hh));
                for (int k = 0; k < n; k++)
                {
                    int corner = k / (steps + 1);       // top right, top left, bottom left, bottom right
                    float a = (corner + (float)(k % (steps + 1)) / steps) * Mathf.PI / 2;
                    float q = (square >> corner & 1) != 0 ? 0 : rr;
                    float x = (corner == 0 || corner == 3 ? hw - q : q - hw) + q * Mathf.Cos(a), y = (corner < 2 ? hh - q : q - hh) + q * Mathf.Sin(a);
                    Add(vh, c.x + x, c.y + y, r, alpha[l], coverX, coverY);
                }
            }
            for (int l = 0; l + 1 < loops; l++)
                for (int k = 0; k < n; k++)
                {
                    int next = (k + 1) % n, o = l * n, i = o + n;
                    vh.AddTriangle(o + k, o + next, i + next);
                    vh.AddTriangle(i + next, i + k, o + k);
                }
            if (!filled) return;
            Add(vh, c.x, c.y, r, 1, coverX, coverY);
            for (int k = 0; k < n; k++) vh.AddTriangle((loops - 1) * n + k, (loops - 1) * n + (k + 1) % n, loops * n);
        }

        private void Add(VertexHelper vh, float x, float y, Rect r, float a, float coverX, float coverY)
        {
            float u = (x - r.xMin) / r.width, v = (y - r.yMin) / r.height;
            Color c = along == 0 ? color : Color.Lerp(color, second, along == 1 ? u : 1 - v);
            c.a *= a;
            vh.AddVert(new Vector3(x, y), c, new Vector2(0.5f + (u - 0.5f) * coverX, 0.5f + (v - 0.5f) * coverY));
        }
    }

    /// <summary>A place that reacts to the mouse. It only takes notes; the window acts on them in its own frame.</summary>
    internal sealed class MenuHot : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerClickHandler
    {
        [NonSerialized] public MenuWindow Window;
        [NonSerialized] public Action Click;            // pressed and released here
        [NonSerialized] public Action<Vector2> Drag;    // called every frame from the press to the release, with the place of the mouse on the screen
        [NonSerialized] public string Name, Description;
        public bool Over { get; private set; }

        public void OnPointerEnter(PointerEventData e) { Over = true; if (Window != null) Window.Entered(this); }
        public void OnPointerExit(PointerEventData e) { Leave(); }
        public void OnPointerDown(PointerEventData e) { if (Window != null && Drag != null && e.button == PointerEventData.InputButton.Left) Window.Grab(this); }
        public void OnPointerClick(PointerEventData e) { if (Window != null && Click != null && e.button == PointerEventData.InputButton.Left) Window.Later(Click); }
        private void OnDisable() { Leave(); }
        private void Leave() { if (!Over) return; Over = false; if (Window != null) Window.Left(this); }
    }

    /// <summary>Makes the pieces of the window. Places are counted from the top left corner of the parent, downwards.</summary>
    internal static class MenuMake
    {
        private static TMP_FontAsset normal, bold;
        private static bool dots;

        public static void Fonts()
        {
            if (!normal) normal = Resources.Load<TMP_FontAsset>("Fonts & Materials/arial SDF");
            if (!bold) bold = Resources.Load<TMP_FontAsset>("Fonts & Materials/arial SDF bold");
            dots = normal && normal.HasCharacter('\u2026') && (!bold || bold.HasCharacter('\u2026'));
        }

        public static RectTransform Box(string name, Transform parent, float x, float y, float w, float h)
        {
            var g = new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer };
            var r = (RectTransform)g.transform;
            r.SetParent(parent, false);
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0, 1);
            Place(r, x, y, w, h);
            return r;
        }

        public static void Place(RectTransform r, float x, float y, float w, float h)
        {
            r.sizeDelta = new Vector2(w, h);
            r.anchoredPosition = new Vector2(x + r.pivot.x * w, -y - (1 - r.pivot.y) * h);
        }

        /// <summary>Lets it grow and turn around its middle instead of its corner.</summary>
        public static RectTransform Centred(RectTransform r)
        {
            Vector2 size = r.sizeDelta, at = r.anchoredPosition, old = r.pivot;
            r.pivot = new Vector2(0.5f, 0.5f);
            r.anchoredPosition = at + new Vector2((0.5f - old.x) * size.x, (0.5f - old.y) * size.y);
            return r;
        }

        public static MenuShape Shape(string name, Transform parent, float x, float y, float w, float h, float round, Color c)
        {
            var s = Box(name, parent, x, y, w, h).gameObject.AddComponent<MenuShape>();
            s.color = c;
            s.raycastTarget = false;
            return s.Round(round);
        }

        /// <summary>A line with round ends around a point, turned by an angle. All little signs are made of these.</summary>
        public static MenuShape Stroke(Transform parent, float x, float y, float length, float width, float angle, Color c)
        {
            MenuShape s = Shape("stroke", parent, x - length / 2, y - width / 2, length, width, width / 2, c);
            Centred(s.rectTransform).localRotation = Quaternion.Euler(0, 0, angle);
            return s;
        }

        public static TextMeshProUGUI Text(Transform parent, string text, float x, float y, float w, float h, float size, Color c, bool thick = false, TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft)
        {
            var t = Box("text", parent, x, y, w, h).gameObject.AddComponent<TextMeshProUGUI>();
            TMP_FontAsset f = thick && bold ? bold : normal;
            if (f) t.font = f;
            if (thick && !bold) t.fontStyle = FontStyles.Bold;
            t.raycastTarget = false;
            t.richText = false;                 // texts of mods are shown as they are
            t.enableWordWrapping = false;
            t.overflowMode = dots ? TextOverflowModes.Ellipsis : TextOverflowModes.Truncate;
            t.fontSize = size;
            t.color = c;
            t.alignment = align;
            t.text = text ?? "";
            return t;
        }

        public static MenuHot Hot(MenuWindow window, MenuShape place, Action click, string name = null, string description = null)
        {
            place.raycastTarget = true;
            place.canvasRenderer.cullTransparentMesh = false;
            var h = place.gameObject.AddComponent<MenuHot>();
            h.Window = window; h.Click = click; h.Name = name; h.Description = description;
            return h;
        }
    }

    /// <summary>Pictures for the window: smooth copies, because the ones of the mod are made for big sharp pixels.</summary>
    internal sealed class MenuPictures
    {
        private readonly ModHost host;
        private readonly Dictionary<string, Texture> all = new Dictionary<string, Texture>(StringComparer.Ordinal);
        private readonly List<Texture2D> own = new List<Texture2D>();

        public MenuPictures(ModHost host) { this.host = host; }

        /// <summary>Null if there is no such picture; that is logged once.</summary>
        public Texture Get(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            Texture t;
            if (all.TryGetValue(path, out t) && (t || ReferenceEquals(t, null))) return t;
            t = null;
            try
            {
                Sprite s = Assets.Sprite(host, path, 100f, new Vector2(0.5f, 0.5f));
                t = s ? Smooth(s.texture) : null;
            }
            catch (Exception e) { host.Log("error: a picture of the menu is missing: " + e.Message); }
            all[path] = t;
            return t;
        }

        private Texture Smooth(Texture2D from)
        {
            if (!from || from.width > 1024 || from.height > 1024) return from;
            var t = new Texture2D(from.width, from.height, TextureFormat.RGBA32, true) { name = from.name, hideFlags = HideFlags.DontUnloadUnusedAsset, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
            own.Add(t);
            t.SetPixels32(from.GetPixels32());
            t.Apply(true, true);
            return t;
        }

        public void Free()
        {
            foreach (Texture2D t in own) if (t) UnityEngine.Object.Destroy(t);
            own.Clear(); all.Clear();
        }
    }
}
