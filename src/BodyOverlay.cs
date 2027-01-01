using MoonSharp.Interpreter;
using UnityEngine;

namespace Luaground
{
    /// <summary>A picture that is worn on a limb: hair, a mask, a cape.</summary>
    public sealed class OverlaySpec
    {
        private static readonly string[] names = { "image", "limb", "x", "y", "size", "behind", "glow", "color", "sway" };

        internal Sprite Picture;
        internal string Limb;
        internal Vector2 Offset;
        internal float Size, Glow, Sway;
        internal bool Behind;
        internal Color Color;

        /// <summary>{ image=needed, limb="Head", x=0, y=0, size=needed, behind=false, glow=0, color="#ffffff", sway=0 }</summary>
        public static OverlaySpec Read(ModHost h, Table t)
        {
            Args.Only(t, "overlay", names);
            string image = Args.Text(t, "image", null);
            if (image == null) throw new ScriptRuntimeException("overlay: image is needed");
            var s = new OverlaySpec
            {
                Limb = Args.Text(t, "limb", "Head"),
                Offset = new Vector2(Args.Num(t, "x", 0f, -20f, 20f), Args.Num(t, "y", 0f, -20f, 20f)),
                Size = Args.Need(t, "size", 0.01f, 40f),
                Behind = Args.Flag(t, "behind", false),
                Glow = Args.Num(t, "glow", 0f, 0f, 8f),
                Color = Args.Color(t, "color", "#ffffff"),
                Sway = Args.Num(t, "sway", 0f, 0f, 3f)
            };
            if (System.Array.IndexOf(Anatomy.Names, s.Limb) < 0) throw new ScriptRuntimeException("overlay: there is no limb \"" + s.Limb + "\" (known: " + string.Join(", ", Anatomy.Names) + ")");
            Texture2D picture = Assets.Texture(h, image);
            s.Picture = Assets.Sprite(h, image, picture.height / s.Size, new Vector2(0.5f, 0.5f));
            return s;
        }
    }

    /// <summary>An overlay that is being worn. Child of the limb, so it turns, disappears and falls off with it.</summary>
    internal sealed class Overlay
    {
        public readonly ModHost Host;
        public readonly string Slot;
        private readonly OverlaySpec spec;
        private readonly LimbBehaviour limb;
        private readonly GameObject go;
        private readonly SpriteRenderer picture;
        private float angle;

        public Overlay(ModHost h, string slot, OverlaySpec s, LimbBehaviour l)
        {
            Host = h; Slot = slot; spec = s; limb = l;
            go = new GameObject("Luaground overlay " + h.Id + " " + slot);     // never made before the object was born, so the game does not save it
            go.AddComponent<Optout>();
            go.transform.SetParent(l.transform, false);
            go.transform.localPosition = s.Offset;
            picture = go.AddComponent<SpriteRenderer>();
            picture.sprite = s.Picture;
            SpriteRenderer skin = l.SkinMaterialHandler.renderer;
            if (s.Behind) { picture.sortingLayerName = "Background"; picture.sortingOrder = -5; }       // behind the far arm and leg
            else { picture.sortingLayerID = skin.sortingLayerID; picture.sortingOrder = skin.sortingOrder + 2; }
            if (s.Glow > 0f) picture.sharedMaterial = Glow.Material(s.Color, s.Glow);                    // has the colour in the material
        }

        public void Show(Color tint, bool hidden)
        {
            if (!picture) return;
            picture.color = spec.Glow > 0f ? new Color(1f, 1f, 1f, tint.a) : spec.Color * tint;
            picture.enabled = !hidden;
        }

        /// <summary>Hangs from its upper edge and lags behind the movement.</summary>
        public void Sway(float dt)
        {
            if (spec.Sway <= 0f || !go || dt <= 0f) return;
            Rigidbody2D rb = limb.PhysicalBehaviour ? limb.PhysicalBehaviour.rigidbody : null;
            if (!rb) return;
            Vector2 v = limb.transform.InverseTransformVector(rb.velocity);
            float want = Mathf.Clamp(-v.x * 5f, -45f, 45f) * spec.Sway + Mathf.Sin(Time.time * 2.3f) * 2.5f * spec.Sway;
            angle = Mathf.Lerp(angle, Mathf.Clamp(want, -75f, 75f), 1f - Mathf.Exp(-7f * dt));
            Quaternion turn = Quaternion.Euler(0f, 0f, angle);
            go.transform.localRotation = turn;
            go.transform.localPosition = (Vector3)spec.Offset + new Vector3(0f, spec.Size * 0.5f, 0f) - turn * new Vector3(0f, spec.Size * 0.5f, 0f);
        }

        public void Remove() { if (go) Object.Destroy(go); }
    }
}
