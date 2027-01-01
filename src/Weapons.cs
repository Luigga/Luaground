using System;
using System.Collections.Generic;
using System.Linq;
using MoonSharp.Interpreter;
using UnityEngine;

namespace Luaground
{
    /// <summary>mod.weapon{...}</summary>
    internal sealed class WeaponDef
    {
        public static readonly string[] Options = { "id", "name", "description", "thumbnail", "image", "length", "grip", "guard", "sharp", "mass", "cut", "glow", "power", "trail", "use", "cooldown", "hit", "update" };
        private static readonly Dictionary<string, WeaponDef> All = new Dictionary<string, WeaponDef>();
        private const float SwordMass = 0.171f;     // the game's own Sword; an arm weighs 0.12

        public ModItems Owner;
        public string Key, Name;
        public float Guard, Tip, Cut, Cooldown;     // heights are measured from the middle of the picture
        public Hook Use, Hit, Update;
        public Sprite Picture;
        public Color GlowColor, TrailColor;
        public float Power;
        public bool HasTrail;
        private PhysicalProperties material;

        public static WeaponDef Find(string key) { WeaponDef d; return key != null && All.TryGetValue(key, out d) ? d : null; }

        public static void Define(ModItems m, Table t)
        {
            string id = Items.Id(t, "mod.weapon"), what = "mod.weapon " + id;
            var d = new WeaponDef { Owner = m, Key = m.Host.Id + "/" + id };
            if (All.ContainsKey(d.Key)) throw new ScriptRuntimeException(what + ": the id is used twice");
            d.Name = Catalogue.FreeName(Args.Text(t, "name", ""), what);
            string image = Args.Text(t, "image", null);
            if (image == null) throw new ScriptRuntimeException(what + ": image is needed");
            float length = Args.Num(t, "length", 2.2f, 0.2f, 12);
            float grip = (Args.Num(t, "grip", 0.12f, 0, 1) - 0.5f) * length;
            d.Tip = 0.5f * length;
            d.Guard = Mathf.Min((Args.Num(t, "guard", 0.25f, 0, 1) - 0.5f) * length, d.Tip - 0.05f);
            float sharp = Args.Num(t, "sharp", 1, 0, 20), mass = Args.Num(t, "mass", 1, 0.05f, 50);
            d.Cut = Args.Num(t, "cut", 0.5f, 0, 1);
            d.Cooldown = Args.Num(t, "cooldown", 1, 0, 1e5f);
            d.GlowColor = Args.Color(t, "glow", "#ffffff");
            d.Power = Args.Num(t, "power", 0, 0, 8);
            d.HasTrail = !t.Get("trail").IsNil();
            d.TrailColor = Args.Color(t, "trail", "#ffffff");
            d.Use = Hook.From(m.Host, t, "use", what);
            d.Hit = Hook.From(m.Host, t, "hit", what);
            d.Update = Hook.From(m.Host, t, "update", what);

            Texture2D pixels = Assets.Texture(m.Host, image);
            if (!pixels) throw new ScriptRuntimeException(what + ": " + image + " could not be read");
            float perUnit = pixels.height / length;
            d.Picture = Assets.Sprite(m.Host, image, perUnit, new Vector2(0.5f, 0.5f));
            string thumb = Args.Text(t, "thumbnail", null);
            Sprite picture = thumb == null ? d.Picture : Assets.Sprite(m.Host, thumb, 100f, new Vector2(0.5f, 0.5f));

            d.material = ModAPI.FindPhysicalProperties("Metal");        // a copy, ours to change
            if (!d.material) throw new ScriptRuntimeException("this version of the game has no material called Metal");
            d.material.hideFlags = HideFlags.DontUnloadUnusedAsset;
            d.material.Sharp = sharp > 0;
            d.material.SharpForceThresholdMultiplier = Mathf.Clamp(0.5f / Mathf.Max(0.01f, sharp), 0.05f, 20);      // the speed that is needed to pierce
            d.material.SharpAxes = new[] { new SharpAxis(Vector2.up, d.Guard, d.Tip, true, false) };

            GameObject g = new GameObject(d.Name);
            try
            {
                g.transform.SetParent(Catalogue.Vault, false);      // before anything is added: nothing may wake up here
                g.layer = LayerMask.NameToLayer("Objects");
                g.AddComponent<SpriteRenderer>().sprite = d.Picture;
                Rigidbody2D body = g.AddComponent<Rigidbody2D>();
                body.mass = SwordMass * mass;
                PolygonCollider2D blade = g.AddComponent<PolygonCollider2D>();
                blade.pathCount = 1;
                blade.SetPath(0, Outline(pixels, perUnit));
                PhysicalBehaviour p = g.AddComponent<PhysicalBehaviour>();
                p.Properties = d.material;
                p.HoldingPositions = new[] { new Vector3(0, grip, 0) };
                p.OverrideImpactSounds = p.OverrideShotSounds = new AudioClip[0];
                if (sharp > 0) p.SlashColliders = new Collider2D[] { blade };
                g.AddComponent<LuaWeapon>().Weapon = d.Key;
                SpawnableAsset sword = Catalogue.Vanilla("Sword");
                Catalogue.Add(m, d.Name, Args.Text(t, "description", ""), picture, sword ? sword.Category : null, g, m.Defined++);
            }
            catch { UnityEngine.Object.Destroy(g); UnityEngine.Object.Destroy(d.material); throw; }
            All[d.Key] = d;
        }

        public static void Remove(ModItems m)
        {
            foreach (WeaponDef d in All.Values.Where(x => x.Owner == m).ToArray())
            {
                All.Remove(d.Key);
                UnityEngine.Object.Destroy(d.material, 1f);     // the weapons on the map still use it until the end of this frame
            }
        }

        /// <summary>A simple shape around the picture: its left and right edge at 13 heights.</summary>
        private static Vector2[] Outline(Texture2D t, float perUnit)
        {
            const int bands = 12;
            Color32[] px = t.GetPixels32();
            int w = t.width, h = t.height, bottom = -1, top = -1;
            var left = new int[h];
            var right = new int[h];
            for (int y = 0; y < h; y++)
            {
                left[y] = -1;
                for (int x = 0; x < w; x++) if (px[y * w + x].a > 60) { if (left[y] < 0) left[y] = x; right[y] = x + 1; }
                if (left[y] >= 0) { if (bottom < 0) bottom = y; top = y; }
            }
            if (bottom < 0) throw new ScriptRuntimeException("the picture is empty");
            var up = new List<Vector2>();
            var down = new List<Vector2>();
            for (int i = 0; i <= bands; i++)
            {
                float at = Mathf.Lerp(bottom, top, i / (float)bands);
                float half = (top - bottom) / (float)bands * (i == 0 || i == bands ? 0.05f : 0.5f);
                int l = int.MaxValue, r = -1;
                for (int y = Mathf.Max(bottom, Mathf.FloorToInt(at - half)); y <= Mathf.Min(top, Mathf.CeilToInt(at + half)); y++)
                    if (left[y] >= 0) { l = Mathf.Min(l, left[y]); r = Mathf.Max(r, right[y]); }
                if (r < 0) continue;            // a gap in the picture
                float middle = (l + r) * 0.5f, reach = Mathf.Max((r - l) * 0.5f, 0.02f * perUnit);
                float height = (i == bands ? top + 1 : at) - h * 0.5f;
                up.Add(new Vector2(middle + reach - w * 0.5f, height) / perUnit);
                down.Add(new Vector2(middle - reach - w * 0.5f, height) / perUnit);
            }
            down.Reverse();
            up.AddRange(down);
            return up.ToArray();
        }
    }

    /// <summary>A mod's weapon. Stabbing and slashing are the game's own; this adds the use function, hits, cutting, shine and trail.</summary>
    public sealed class LuaWeapon : MonoBehaviour
    {
        public string Weapon = "";      // saved in contraptions

        private struct Blow { public PhysicalBehaviour Thing; public Vector2 Point; public float Speed; }
        private const float HitSpeed = 3, CutSpeed = 9, TrailSpeed = 7;

        private static readonly Dictionary<PhysicalBehaviour, LuaWeapon> All = new Dictionary<PhysicalBehaviour, LuaWeapon>();

        [NonSerialized] private WeaponDef def;
        [NonSerialized] private ModItems items;
        [NonSerialized] private PhysicalBehaviour body;
        [NonSerialized] private GripBehaviour hand;     // the game's own "held" mark is never set
        private readonly List<Blow> blows = new List<Blow>();
        private readonly Dictionary<PhysicalBehaviour, float> lastHit = new Dictionary<PhysicalBehaviour, float>(), lastCut = new Dictionary<PhysicalBehaviour, float>();
        private SpriteRenderer picture, shine;
        private TrailRenderer trail;
        private int born = -1, dropped = -1;
        private GripBehaviour droppedBy;
        private bool ready, pressed;
        private double readyAgain;

        public static LuaWeapon Of(PhysicalBehaviour b)
        {
            LuaWeapon w;
            return !ReferenceEquals(b, null) && All.TryGetValue(b, out w) && w ? w : null;
        }

        /// <summary>Who holds it, or null.</summary>
        [SkipSerialisation] public PersonBehaviour Holder
        {
            get
            {
                if (!hand || !hand.isHolding || hand.CurrentlyHolding != body) return null;
                LimbBehaviour l;
                return hand.TryGetComponent(out l) ? l.Person : null;
            }
        }

        private void Awake()
        {
            try
            {
                body = GetComponent<PhysicalBehaviour>();
                picture = GetComponent<SpriteRenderer>();
                if (body) All[body] = this;
                def = WeaponDef.Find(Weapon);
                if (def == null) return;
                items = def.Owner;
                items.Weapons.Add(this);
            }
            catch (Exception e) { LogFile.Problem("a new weapon", e); }
        }

        private void Start() { if (born < 0) born = Time.frameCount; }      // see LuaCharacter.Start

        private void OnDestroy()
        {
            if (!ReferenceEquals(body, null)) All.Remove(body);
            if (items != null) items.Weapons.Remove(this);
        }

        // ------------------------------------------------------------------ messages of the game

        private void OnGripped(GripBehaviour g)
        {
            try
            {
                hand = g;
                LimbBehaviour l = g.GetComponent<LimbBehaviour>();
                if (l) LimbUse.On(l);               // any person can use it, not only characters
                SpriteRenderer arm = g.GetComponent<SpriteRenderer>();
                if (arm && picture) Sort(arm.sortingLayerID, arm.sortingOrder - 1);
            }
            catch (Exception e) { LogFile.Problem("taking a weapon", e); }
        }

        private void OnDrop(GripBehaviour g)
        {
            try
            {
                dropped = Time.frameCount; droppedBy = g;
                if (hand == g) hand = null;
                if (picture) Sort(0, 0);
            }
            catch (Exception e) { LogFile.Problem("dropping a weapon", e); }
        }

        private void Sort(int layer, int order)
        {
            picture.sortingLayerID = layer; picture.sortingOrder = order;
            if (shine) { shine.sortingLayerID = layer; shine.sortingOrder = order; }
        }

        private void Use(ActivationPropagation activation) { pressed = true; }      // F on the weapon itself

        private void OnCollisionEnter2D(Collision2D c)
        {
            try
            {
                if (!ready || def == null || def.Hit == null && def.Cut <= 0 || blows.Count >= 16 || c.contactCount == 0) return;
                float speed = c.relativeVelocity.magnitude;
                if (speed < HitSpeed || !Global.main) return;
                PhysicalBehaviour other;
                if (!Global.main.PhysicalObjectsInWorldByTransform.TryGetValue(c.transform, out other) || !other) return;
                blows.Add(new Blow { Thing = other, Point = c.GetContact(0).point, Speed = speed });
            }
            catch (Exception e) { LogFile.Problem("a weapon's hit", e); }
        }

        /// <summary>
        /// F on a hand. The game has just made it drop what it held; if that was one of our weapons, the hand takes it
        /// back at once and the weapon is used instead. Dropping is in the right-click menu.
        /// </summary>
        internal static bool HandPressed(GripBehaviour g)
        {
            if (g.isHolding) return Of(g.CurrentlyHolding);     // it has just been picked up
            foreach (LuaWeapon w in All.Values)
            {
                if (!w || w.dropped != Time.frameCount || w.droppedBy != g) continue;
                w.dropped = -1;
                if (Game.Hold(g, w.body)) w.pressed = true;
                return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ every frame

        internal void Frame(float dt)
        {
            if (!body || body.isDisintegrated || def == null) return;
            if (!ready)
            {
                if (born >= 0 && Time.frameCount > born) Prepare();
                return;
            }
            PersonBehaviour holder = Holder;
            if (pressed) { pressed = false; Act(holder); }
            if (blows.Count > 0) Strike(holder);
            if (def.HasTrail) Trail(dt);
            if (dt > 0 && def.Update != null) def.Update.Call(Self, Wrap(holder), DynValue.NewNumber(dt));
        }

        private DynValue Self { get { return items.Host.Wrap(body); } }
        private DynValue Wrap(PersonBehaviour p) { return items.Host.Wrap(p); }

        private void Prepare()
        {
            ready = true;
            if (def.Power > 0)
            {
                shine = Child("lua shine", Vector3.back * 0.001f).AddComponent<SpriteRenderer>();
                shine.sprite = def.Picture;
                shine.sharedMaterial = Glow.Material(def.GlowColor, def.Power);
                shine.sortingLayerID = picture.sortingLayerID;
                shine.sortingOrder = picture.sortingOrder;
            }
            string id = "lua." + Weapon + ".drop";
            body.ContextMenuOptions.Buttons.Add(new ContextMenuButton(
                () => { try { return this && Holder; } catch (Exception) { return false; } },
                id, "Let go", "Makes the hand drop it. F uses it instead.",
                () => { try { if (this && Holder) hand.DropObject(); } catch (Exception e) { LogFile.Problem("dropping a weapon", e); } }));
        }

        private GameObject Child(string name, Vector3 at)
        {
            var g = new GameObject(name, typeof(Optout));       // left out of saves
            g.transform.SetParent(transform, false);
            g.transform.localPosition = at;
            return g;
        }

        private void Act(PersonBehaviour holder)
        {
            if (def.Use == null || items.Clock < readyAgain) return;
            LuaCharacter c = LuaCharacter.Of(holder);
            if (c && c.JustPressed) return;         // the whole person was selected: that was the technique
            if (holder && (!holder.IsAlive() || holder.Consciousness <= 0.5f)) return;
            readyAgain = items.Clock + def.Cooldown;
            Vector2 at = Pointer.World();
            def.Use.Call(Self, Wrap(holder), DynValue.NewNumber(at.x), DynValue.NewNumber(at.y));
        }

        private void Strike(PersonBehaviour holder)
        {
            float now = Time.time;
            if (lastHit.Count > 60) lastHit.Clear();
            if (lastCut.Count > 60) lastCut.Clear();
            for (int i = 0; i < blows.Count; i++)
            {
                Blow b = blows[i];
                if (!b.Thing || b.Thing.isDisintegrated) continue;
                LimbBehaviour limb;
                if (b.Thing.TryGetComponent(out limb) && holder && limb.Person == holder) continue;
                float last;
                if (limb && def.Cut > 0 && b.Speed >= CutSpeed && (!lastCut.TryGetValue(b.Thing, out last) || now - last > 0.5f))
                {
                    lastCut[b.Thing] = now;
                    if (limb.HasJoint && !limb.ImmuneToDamage && UnityEngine.Random.value < def.Cut) limb.Slice();
                }
                if (def.Hit == null || lastHit.TryGetValue(b.Thing, out last) && now - last < 0.25f) continue;
                lastHit[b.Thing] = now;
                def.Hit.Call(Self, items.Host.Wrap(b.Thing), DynValue.NewNumber(b.Point.x), DynValue.NewNumber(b.Point.y), DynValue.NewNumber(b.Speed));
                if (def == null || !body) return;
            }
            blows.Clear();
        }

        /// <summary>A ribbon as wide as the blade, drawn only while it is swung sideways.</summary>
        private void Trail(float dt)
        {
            float middle = (def.Guard + def.Tip) * 0.5f;
            Vector2 v = body.rigidbody.GetPointVelocity(transform.TransformPoint(0, middle, 0));
            bool fast = dt > 0 && Mathf.Abs(Vector2.Dot(v, transform.right)) > TrailSpeed;
            if (!trail)
            {
                if (!fast) return;
                trail = Child("lua trail", new Vector3(0, middle, 0)).AddComponent<TrailRenderer>();
                trail.sharedMaterial = Glow.Material(def.TrailColor, 1.5f);
                trail.time = 0.12f;
                trail.minVertexDistance = 0.05f;
                trail.widthCurve = AnimationCurve.Linear(0, 1, 1, 0.3f);
                trail.widthMultiplier = (def.Tip - def.Guard) * 0.95f;
                trail.startColor = new Color(1, 1, 1, 0.7f);
                trail.endColor = new Color(1, 1, 1, 0);
                trail.sortingLayerName = "Foreground";
                trail.sortingOrder = 3;
            }
            if (trail.emitting != fast) trail.emitting = fast;
        }
    }
}
