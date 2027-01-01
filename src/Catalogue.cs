using System;
using System.Collections.Generic;
using System.Linq;
using MoonSharp.Interpreter;
using UnityEngine;
using UnityEngine.UI;

namespace Luaground
{
    /// <summary>
    /// Puts items and categories of mods into the toolbox. The game rebuilds its catalogue on every map start,
    /// so everything is kept here and entered again when it is missing.
    /// </summary>
    internal static class Catalogue
    {
        private sealed class Listing
        {
            public SpawnableAsset Asset;    // the same object for ever: placed things and undo refer to it
            public ModItems Owner;          // null while the mod is off
            public Category Category;       // null = the mod's category, or else the one below
            public Category Fallback;
        }

        private static readonly Dictionary<string, Listing> Items = new Dictionary<string, Listing>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<Category> Categories = new List<Category>();
        private static CatalogBehaviour done;
        private static bool dirty;
        private static Transform vault;

        /// <summary>An inactive place for templates. Nothing in it is ever woken, drawn or cleared with the map.</summary>
        public static Transform Vault
        {
            get
            {
                if (!vault)
                {
                    var g = new GameObject("Luaground templates");
                    g.SetActive(false);
                    UnityEngine.Object.DontDestroyOnLoad(g);
                    vault = g.transform;
                }
                return vault;
            }
        }

        /// <summary>A map is open and all items of the running mods are in its catalogue.</summary>
        public static bool Ready { get { return done && ReferenceEquals(CatalogBehaviour.Main, done) && Global.main; } }

        public static SpawnableAsset Vanilla(string name) { return Resources.Load<SpawnableAsset>("SpawnableAssets/" + name); }

        // ------------------------------------------------------------------ defining

        /// <summary>Checks a name for a new item. Names are also the keys in saved contraptions, so each may exist only once.</summary>
        public static string FreeName(string name, string what)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0 || name.Length > 40 || name.Any(c => char.IsControl(c) || "<>/\\".IndexOf(c) >= 0))
                throw new ScriptRuntimeException(what + ": name must have 1 to 40 letters, without < > / \\");
            Listing old;
            if (Vanilla(name) || Items.TryGetValue(name, out old) && old.Owner != null)
                throw new ScriptRuntimeException(what + ": there already is an item called \"" + name + "\"");
            return name;
        }

        public static void Add(ModItems owner, string name, string description, Sprite picture, Category fallback, GameObject template, int order)
        {
            Listing l;
            if (!Items.TryGetValue(name, out l)) Items[name] = l = new Listing();
            if (!l.Asset)
            {
                l.Asset = ScriptableObject.CreateInstance<SpawnableAsset>();
                l.Asset.hideFlags = HideFlags.DontUnloadUnusedAsset;
            }
            l.Owner = owner;
            l.Category = owner.Category;
            l.Fallback = fallback;
            SpawnableAsset a = l.Asset;
            a.name = name;
            a.Description = description ?? "";
            a.NameToOrderBy = "lua " + owner.Host.Id + " " + order.ToString("000");
            a.Prefab = template;
            a.ViewSprite = picture;
            a.VisibleInCatalog = true;
            Game.SetMod(a, owner.Info);
            dirty = true;
        }

        public static void AddCategory(Category c) { Categories.Add(c); dirty = true; }

        public static void Remove(ModItems owner)
        {
            CatalogBehaviour cb = CatalogBehaviour.Main;
            bool redraw = false;
            foreach (Listing l in Items.Values)
            {
                if (l.Owner != owner) continue;
                l.Owner = null;
                if (cb) redraw |= Unlist(cb, l.Asset);
                if (l.Asset.Prefab) UnityEngine.Object.Destroy(l.Asset.Prefab);
                l.Asset.Prefab = null; l.Asset.ViewSprite = null; l.Asset.Category = null;
                l.Asset.VisibleInCatalog = false;
            }
            foreach (Category c in owner.Categories)
            {
                Categories.Remove(c);
                if (cb) DropButton(cb, c);
                UnityEngine.Object.Destroy(c);
            }
            if (redraw && Ready) cb.CreateItemButtons();
        }

        private static bool Unlist(CatalogBehaviour cb, SpawnableAsset a)
        {
            HashSet<SpawnableAsset> set = Game.Spawnables(cb);
            Dictionary<string, SpawnableAsset> names = Game.SpawnableNames(cb);
            Dictionary<SpawnableAsset, IModInfo> mods = Game.SpawnableMods(cb);
            bool was = set != null && set.Remove(a);
            SpawnableAsset named;
            if (names != null && names.TryGetValue(a.name, out named) && ReferenceEquals(named, a)) names.Remove(a.name);
            if (mods != null) mods.Remove(a);
            if (cb.SelectedItem == a) cb.SelectedItem = null;       // CreateItemButtons then selects another one
            return was;
        }

        // ------------------------------------------------------------------ entering into the game's catalogue

        private static bool Started(CatalogBehaviour cb) { return cb.Items.Any(); }

        /// <summary>Runs before the catalogue starts: categories that are known now get their button from the game.</summary>
        public static void OnLoadMap()
        {
            CatalogBehaviour cb = CatalogBehaviour.Main;
            if (!cb || Started(cb)) return;
            foreach (Category c in Categories) if (c && !cb.ModdedCatalog.Contains(c)) cb.ModdedCatalog.Add(c);
        }

        /// <summary>Called every frame. True when a map is open and everything is entered.</summary>
        public static bool Sync()
        {
            CatalogBehaviour cb = CatalogBehaviour.Main;
            if (!cb || !Global.main) return false;
            if (!ReferenceEquals(cb, done) || dirty)
            {
                if (!Started(cb)) return false;
                done = cb; dirty = false;       // first, so that a failure is not repeated every frame
                try { Enter(cb); } catch (Exception e) { LogFile.Problem("adding items to the toolbox", e); }
            }
            Powers.Sync();
            return true;
        }

        private static void Enter(CatalogBehaviour cb)
        {
            foreach (Category c in Categories) if (c && !cb.ModdedCatalog.Contains(c)) LateButton(cb, c);
            HashSet<SpawnableAsset> set = Game.Spawnables(cb);
            Dictionary<string, SpawnableAsset> names = Game.SpawnableNames(cb);
            Dictionary<SpawnableAsset, IModInfo> mods = Game.SpawnableMods(cb);
            if (set == null || names == null) return;
            bool changed = false;
            foreach (Listing l in Items.Values)
            {
                if (l.Owner == null) continue;
                SpawnableAsset clash;
                if (names.TryGetValue(l.Asset.name, out clash) && !ReferenceEquals(clash, l.Asset))
                {
                    l.Owner.Host.Log("error: an item called \"" + l.Asset.name + "\" already exists, this one is left out");
                    continue;
                }
                Category category = l.Category ? l.Category : l.Owner.Category ? l.Owner.Category : l.Fallback;
                if (l.Asset.Category != category) { l.Asset.Category = category; changed = true; }
                names[l.Asset.name] = l.Asset;
                if (mods != null && l.Owner.Info != null) mods[l.Asset] = l.Owner.Info;
                changed |= set.Add(l.Asset);
            }
            if (changed) cb.CreateItemButtons();        // slow, so once for all
        }

        /// <summary>A category that comes while the map is already open: the same button the game would have made.</summary>
        private static void LateButton(CatalogBehaviour cb, Category c)
        {
            cb.ModdedCatalog.Add(c);
            CatalogDropdownBehaviour drop = cb.CategoryContainer.GetComponentInChildren<CatalogDropdownBehaviour>(true);
            if (!drop) drop = UnityEngine.Object.Instantiate(cb.CustomDropDownPrefab, cb.CategoryContainer).GetComponent<CatalogDropdownBehaviour>();
            List<GameObject> rows = drop.CategoryContainers;
            GameObject row = rows.Count > 0 ? rows[rows.Count - 1] : null;
            if (!row || row.GetComponentsInChildren<CategoryButtonBehaviour>(true).Count(b => b.Category) >= 10)
            {
                Transform t = UnityEngine.Object.Instantiate(cb.CategoryContainerPrefab, cb.CategoryContainer.parent).transform;
                t.SetSiblingIndex(t.parent.childCount - 2);
                t.gameObject.SetActive(false);
                rows.Add(t.gameObject);
                row = t.gameObject;
            }
            GameObject button = UnityEngine.Object.Instantiate(cb.CategoryButtonPrefab, row.transform);
            button.GetComponent<Image>().sprite = c.Icon;
            HasTooltipBehaviour tip = button.AddComponent<HasTooltipBehaviour>();
            tip.LockYToRectTransform = HasTooltipBehaviour.AxisLock.Max;
            tip.Text = "<b>" + c.name + "</b>" + Environment.NewLine + c.Description;
            CategoryButtonBehaviour link = button.GetComponentInChildren<CategoryButtonBehaviour>();
            link.CatalogBehaviour = cb;
            link.Category = c;
            UISoundBehaviour.Refresh();
        }

        private static void DropButton(CatalogBehaviour cb, Category c)
        {
            cb.ModdedCatalog.Remove(c);
            CatalogDropdownBehaviour drop = cb.CategoryContainer.GetComponentInChildren<CatalogDropdownBehaviour>(true);
            if (drop && drop.CategoryContainers != null)
                foreach (GameObject row in drop.CategoryContainers)
                    if (row) foreach (CategoryButtonBehaviour b in row.GetComponentsInChildren<CategoryButtonBehaviour>(true))
                        if (ReferenceEquals(b.Category, c)) UnityEngine.Object.Destroy(b.gameObject);
            if (ReferenceEquals(cb.SelectedCategory, c)) cb.SetCategory(cb.Catalog.Categories[0]);
        }

        // ------------------------------------------------------------------ things

        /// <summary>The name a person or thing has in the toolbox.</summary>
        public static string NameOf(Component c)
        {
            if (!c) return null;
            SerialiseInstructions s = c.GetComponentInParent<SerialiseInstructions>();
            if (!s) s = c.transform.root.GetComponent<SerialiseInstructions>();
            string name = s && s.OriginalSpawnableAsset ? s.OriginalSpawnableAsset.name : c.gameObject.name;
            return name.Replace("(Clone)", "").Trim();
        }

        // ------------------------------------------------------------------ pictures

        /// <summary>A picture from PNG or JPG data, for the Mods menu only. Mods' own pictures go through Assets.</summary>
        public static Sprite ReadPicture(byte[] data)
        {
            // look at the size in the PNG header before anything is unpacked
            bool png = data.Length > 24 && data[0] == 0x89 && data[1] == 'P' && data[2] == 'N' && data[3] == 'G';
            if (!png || data[16] != 0 || data[17] != 0 || data[20] != 0 || data[21] != 0 || data[18] > 8 || data[22] > 8) return null;
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false) { hideFlags = HideFlags.DontUnloadUnusedAsset };
            if (!ImageConversion.LoadImage(t, data, true)) { UnityEngine.Object.Destroy(t); return null; }
            return ToSprite(t);
        }

        /// <summary>A plain tile with a moon, where a mod brings no picture of its own.</summary>
        public static Sprite PlainPicture(int size)
        {
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size - 0.5f, v = (y + 0.5f) / size - 0.5f;
                    bool disc = u * u + v * v < 0.1f, bite = (u - 0.13f) * (u - 0.13f) + (v - 0.13f) * (v - 0.13f) < 0.022f;
                    px[y * size + x] = disc && !bite ? new Color32(235, 238, 255, 255) : new Color32(38, 44, 84, 255);
                }
            var t = new Texture2D(size, size, TextureFormat.RGBA32, false) { hideFlags = HideFlags.DontUnloadUnusedAsset };
            t.SetPixels32(px);
            t.Apply(false, true);
            return ToSprite(t);
        }

        private static Sprite ToSprite(Texture2D t)
        {
            Sprite s = Sprite.Create(t, new Rect(0, 0, t.width, t.height), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
            s.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return s;
        }
    }
}
