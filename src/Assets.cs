using System;
using System.Collections.Generic;
using System.IO;
using MoonSharp.Interpreter;
using UnityEngine;

namespace Luaground
{
    /// <summary>
    /// Pictures and sounds from a mod's own folder. Each file is read once per mod and freed when the mod stops.
    /// Every problem is a Lua error that names the file. Main thread only.
    /// </summary>
    public static class Assets
    {
        private const int MaxPixels = 4096;
        private const long MaxPictureBytes = 32L * 1024 * 1024;
        private const long MaxSoundBytes = 24L * 1024 * 1024;

        private struct SpriteKey : IEquatable<SpriteKey>
        {
            public string Path;
            public float PixelsPerUnit;
            public Vector2 Pivot;
            public bool Equals(SpriteKey o) { return Path == o.Path && PixelsPerUnit == o.PixelsPerUnit && Pivot.x == o.Pivot.x && Pivot.y == o.Pivot.y; }
            public override bool Equals(object o) { return o is SpriteKey && Equals((SpriteKey)o); }
            public override int GetHashCode() { return Path.GetHashCode() ^ PixelsPerUnit.GetHashCode() * 31 ^ Pivot.GetHashCode(); }
        }

        private sealed class Store
        {
            public readonly Dictionary<string, Texture2D> Textures = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
            public readonly Dictionary<SpriteKey, Sprite> Sprites = new Dictionary<SpriteKey, Sprite>();
            public readonly Dictionary<string, AudioClip> Clips = new Dictionary<string, AudioClip>(StringComparer.Ordinal);
        }

        private static readonly Dictionary<ModHost, Store> stores = new Dictionary<ModHost, Store>();

        /// <summary>Optional: the first use does the same.</summary>
        public static void Install(ModHost host) { Of(host); }

        private static Store Of(ModHost h)
        {
            Store s;
            if (stores.TryGetValue(h, out s)) return s;
            if (h.IsStopped) throw new ScriptRuntimeException("the mod has been switched off");
            stores[h] = s = new Store();
            h.Stopped += () => Free(h);
            return s;
        }

        private static void Free(ModHost h)
        {
            Store s;
            if (!stores.TryGetValue(h, out s)) return;
            stores.Remove(h);
            foreach (Sprite x in s.Sprites.Values) if (x) UnityEngine.Object.Destroy(x);
            foreach (Texture2D x in s.Textures.Values) if (x) UnityEngine.Object.Destroy(x);
            foreach (AudioClip x in s.Clips.Values) if (x) UnityEngine.Object.Destroy(x);
        }

        private static byte[] ReadFile(ModHost h, string relative, long maxBytes)
        {
            var file = new FileInfo(h.Box.Resolve(relative));
            if (!file.Exists) throw new ScriptRuntimeException("there is no file " + relative);
            if (file.Length > maxBytes) throw new ScriptRuntimeException(relative + " is too large (at most " + maxBytes / 1048576 + " MB)");
            try { return File.ReadAllBytes(file.FullName); }
            catch (Exception e) { throw new ScriptRuntimeException(relative + " cannot be read: " + e.Message); }
        }

        /// <summary>A PNG picture: sharp pixels, readable from code.</summary>
        public static Texture2D Texture(ModHost h, string relativePath)
        {
            Store s = Of(h);
            Texture2D t;
            if (relativePath != null && s.Textures.TryGetValue(relativePath, out t) && t) return t;
            byte[] bytes = ReadFile(h, relativePath, MaxPictureBytes);
            int w, hgt;
            if (!PngSize(bytes, out w, out hgt)) throw new ScriptRuntimeException(relativePath + " is not a PNG picture");
            if (w < 1 || hgt < 1 || w > MaxPixels || hgt > MaxPixels)
                throw new ScriptRuntimeException(relativePath + " is " + w + " x " + hgt + " pixels, at most " + MaxPixels + " x " + MaxPixels + " is allowed");
            t = new Texture2D(2, 2, TextureFormat.RGBA32, true);
            if (!t.LoadImage(bytes, false))
            {
                UnityEngine.Object.Destroy(t);
                throw new ScriptRuntimeException(relativePath + " is a damaged picture");
            }
            t.name = relativePath;
            t.hideFlags = HideFlags.DontUnloadUnusedAsset;
            t.filterMode = FilterMode.Point;
            t.wrapMode = TextureWrapMode.Clamp;
            s.Textures[relativePath] = t;
            return t;
        }

        /// <summary>The size is checked before decoding, so a small file cannot unpack into gigabytes.</summary>
        internal static bool PngSize(byte[] b, out int w, out int h)
        {
            w = h = 0;
            if (b.Length < 33 || b[0] != 0x89 || b[1] != 0x50 || b[2] != 0x4E || b[3] != 0x47 || b[12] != 0x49 || b[13] != 0x48 || b[14] != 0x44 || b[15] != 0x52) return false;
            w = b[16] << 24 | b[17] << 16 | b[18] << 8 | b[19];
            h = b[20] << 24 | b[21] << 16 | b[22] << 8 | b[23];
            return true;
        }

        public static Sprite Sprite(ModHost h, string relativePath, float pixelsPerUnit, Vector2 pivot01)
        {
            Store s = Of(h);
            var key = new SpriteKey { Path = relativePath ?? "", PixelsPerUnit = pixelsPerUnit, Pivot = pivot01 };
            Sprite sprite;
            if (s.Sprites.TryGetValue(key, out sprite) && sprite) return sprite;
            Texture2D t = Texture(h, relativePath);
            if (!(pixelsPerUnit > 0.001f)) pixelsPerUnit = 35f;
            sprite = UnityEngine.Sprite.Create(t, new Rect(0, 0, t.width, t.height), pivot01, pixelsPerUnit, 0, SpriteMeshType.FullRect);
            sprite.name = relativePath;
            sprite.hideFlags = HideFlags.DontUnloadUnusedAsset;
            s.Sprites[key] = sprite;
            return sprite;
        }

        /// <summary>sounds/(name).wav</summary>
        public static AudioClip Clip(ModHost h, string name)
        {
            Store s = Of(h);
            AudioClip c;
            if (name != null && s.Clips.TryGetValue(name, out c) && c) return c;
            if (string.IsNullOrEmpty(name)) throw new ScriptRuntimeException("a sound needs a name");
            string file = "sounds/" + name + ".wav";
            byte[] bytes = ReadFile(h, file, MaxSoundBytes);
            int channels, rate;
            float[] samples;
            try { samples = Wav.Read(bytes, out channels, out rate); }
            catch (InvalidDataException e) { throw new ScriptRuntimeException(file + ": " + e.Message); }
            c = AudioClip.Create(name, samples.Length / channels, channels, rate, false);
            c.SetData(samples, 0);
            c.hideFlags = HideFlags.DontUnloadUnusedAsset;
            s.Clips[name] = c;
            return c;
        }
    }

    /// <summary>Uncompressed WAV: 8, 16 or 24 bits, one or two channels, at most 30 seconds.</summary>
    internal static class Wav
    {
        private const int MaxSeconds = 30;

        public static float[] Read(byte[] b, out int channels, out int rate)
        {
            channels = rate = 0;
            int bits = 0, format = 0;
            if (b.Length < 12 || Id(b, 0) != "RIFF" || Id(b, 8) != "WAVE") throw new InvalidDataException("not a WAV file");
            long pos = 12;
            while (pos + 8 <= b.Length)
            {
                string id = Id(b, (int)pos);
                long size = (uint)BitConverter.ToInt32(b, (int)pos + 4);
                int start = (int)pos + 8;
                size = Math.Min(size, b.Length - start);     // some programs write a wrong length for the last block
                if (id == "fmt " && size >= 16)
                {
                    format = BitConverter.ToUInt16(b, start);
                    channels = BitConverter.ToUInt16(b, start + 2);
                    rate = BitConverter.ToInt32(b, start + 4);
                    bits = BitConverter.ToUInt16(b, start + 14);
                    if (format == 0xFFFE && size >= 26) format = BitConverter.ToUInt16(b, start + 24);
                }
                else if (id == "data")
                {
                    if (format == 0) throw new InvalidDataException("the format block is missing");
                    if (format != 1 || bits != 8 && bits != 16 && bits != 24) throw new InvalidDataException("must be uncompressed PCM with 8, 16 or 24 bits");
                    if (channels < 1 || channels > 2) throw new InvalidDataException("must be mono or stereo");
                    if (rate < 4000 || rate > 96000) throw new InvalidDataException("the sample rate must be between 4000 and 96000");
                    return Samples(b, start, size, bits / 8, channels, rate);
                }
                pos = start + size + (size & 1);
            }
            throw new InvalidDataException("there is no sound in it");
        }

        private static float[] Samples(byte[] b, int start, long size, int width, int channels, int rate)
        {
            long frames = size / (width * channels);
            if (frames < 1) throw new InvalidDataException("there is no sound in it");
            if (frames > (long)MaxSeconds * rate) throw new InvalidDataException("longer than " + MaxSeconds + " seconds");
            var s = new float[frames * channels];
            int p = start;
            if (width == 1) for (int i = 0; i < s.Length; i++) s[i] = (b[p++] - 128) / 128f;
            else if (width == 2) for (int i = 0; i < s.Length; i++, p += 2) s[i] = (short)(b[p] | b[p + 1] << 8) / 32768f;
            else for (int i = 0; i < s.Length; i++, p += 3) s[i] = (b[p] << 8 | b[p + 1] << 16 | b[p + 2] << 24) / 2147483648f;
            return s;
        }

        private static string Id(byte[] b, int i) { return new string(new[] { (char)b[i], (char)b[i + 1], (char)b[i + 2], (char)b[i + 3] }); }
    }
}
