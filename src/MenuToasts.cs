using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace Luaground
{
    /// <summary>Short messages that slide in at the top of the screen. They wait while there is no map, and never take the mouse.</summary>
    internal sealed class MenuToasts
    {
        private sealed class Toast
        {
            public string Text;
            public Color Tint;
            public float Age, Life, Y;
            public RectTransform Root;
            public CanvasGroup Group;
        }

        private const int Most = 5;
        private const float In = 0.18f, Out = 0.25f;
        private readonly List<Toast> live = new List<Toast>();
        private readonly List<Toast> waiting = new List<Toast>();
        private RectTransform root;

        public void Add(string text, Color tint)
        {
            text = text.Trim();
            if (text.Length == 0) return;
            float life = 2.6f + Mathf.Min(3, text.Length * 0.03f);
            foreach (Toast t in live)
                if (t.Text == text && t.Age < t.Life - Out) { t.Age = Mathf.Min(t.Age, In); return; }       // the same again: it only stays longer
            foreach (Toast t in waiting) if (t.Text == text) return;
            if (waiting.Count >= Most) waiting.RemoveAt(0);
            waiting.Add(new Toast { Text = text, Tint = tint, Life = life });
        }

        /// <summary>The map is going away: what was on the screen is gone, what still waits is shown in the next map.</summary>
        public void Clear()
        {
            live.Clear();
            if (root) Object.Destroy(root.gameObject);
            root = null;
        }

        public void Frame(float dt)
        {
            if (live.Count == 0 && waiting.Count == 0) return;
            Canvas canvas = MenuWindow.GameCanvas();
            if (!canvas) return;
            float scale = Mathf.Clamp(Screen.height / 1080f, 0.85f, 4), unit = Mathf.Max(0.01f, canvas.scaleFactor);
            if (!root)
            {
                live.Clear();
                MenuShape.Pixel = 1 / scale;
                MenuMake.Fonts();
                root = MenuMake.Box("messages of a mod", canvas.transform, 0, 0, 10, 10);
                root.anchorMin = root.anchorMax = root.pivot = new Vector2(0.5f, 1);
                root.anchoredPosition = Vector2.zero;
                var g = root.gameObject.AddComponent<CanvasGroup>();
                g.blocksRaycasts = false; g.interactable = false;
            }
            root.localScale = Vector3.one * (scale / unit);

            while (waiting.Count > 0)
            {
                Toast t = waiting[0];
                waiting.RemoveAt(0);
                if (live.Count >= Most) { Object.Destroy(live[0].Root.gameObject); live.RemoveAt(0); }
                Make(t);
                live.Add(t);
                MenuWindow.BelowPauseMenu(root);        // above the window, which may have been built in between
            }
            for (int i = live.Count - 1; i >= 0; i--)
            {
                Toast t = live[i];
                t.Age += dt;
                if (t.Age < t.Life) continue;
                Object.Destroy(t.Root.gameObject);
                live.RemoveAt(i);
            }
            if (live.Count == 0) { Clear(); return; }
            for (int i = 0; i < live.Count; i++)
            {
                Toast t = live[i];
                float aim = MenuLook.ToastTop + i * (MenuLook.ToastHeight + MenuLook.ToastGap), a = Mathf.Clamp01(Mathf.Min(t.Age / In, (t.Life - t.Age) / Out));
                MenuLook.Glide(ref t.Y, aim, dt, 14);
                a = 1 - (1 - a) * (1 - a);
                t.Group.alpha = a;
                t.Root.anchoredPosition = new Vector2(t.Root.anchoredPosition.x, -t.Y + 16 * (1 - a));
            }
        }

        private void Make(Toast t)
        {
            float h = MenuLook.ToastHeight;
            t.Root = MenuMake.Box("message", root, 0, 0, 100, h);
            t.Group = t.Root.gameObject.AddComponent<CanvasGroup>();
            TextMeshProUGUI label = MenuMake.Text(t.Root, t.Text, 30, 0, 700, h, MenuLook.ToastSize, MenuLook.White);
            float wide = Mathf.Clamp(Mathf.Ceil(label.GetPreferredValues(t.Text).x) + 2, 60, 760), w = wide + 52;
            MenuMake.Place(t.Root, 5 - w / 2, 0, w, h);
            MenuMake.Place(label.rectTransform, 30, 0, wide, h);
            MenuMake.Shape("shadow", t.Root, -14, -10, w + 28, h + 28, h / 2 + 12, new Color(0, 0, 0, 0.5f)).Shadow(18);
            MenuMake.Shape("back", t.Root, 0, 0, w, h, h / 2, MenuLook.Top).Down(MenuLook.Top, MenuLook.Bottom);
            MenuMake.Shape("color", t.Root, 0, 0, w, h, h / 2, t.Tint).Across(MenuLook.Fade(t.Tint, 0.34f), MenuLook.Fade(t.Tint, 0.04f));
            MenuMake.Shape("edge", t.Root, 0, 0, w, h, h / 2, MenuLook.Fade(t.Tint, 0.6f)).Outline(1.2f);
            MenuMake.Shape("dot", t.Root, 15, h / 2 - 4, 8, 8, 4, MenuLook.Light(t.Tint));
            label.transform.SetAsLastSibling();
            t.Y = MenuLook.ToastTop + live.Count * (h + MenuLook.ToastGap);
        }
    }
}
