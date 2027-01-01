using System;
using System.Collections.Generic;
using System.IO;
using MoonSharp.Interpreter;
using UnityEngine;

namespace Luaground
{
    /// <summary>sound.* for Lua. See API.md.</summary>
    public static class Sound
    {
        private sealed class Silence : IGone { public bool Gone { get { return true; } } }

        public static void Install(ModHost host)
        {
            Assets.Install(host);
            var w = new SoundWorld(host);
            var sound = new Table(host.Box.Script);
            host.Box.Script.Globals["sound"] = sound;

            host.Box.Add(sound, "play", a =>
            {
                string name = Args.Text(a, 0, "the name of the sound", 100);
                return Start(w, name, Args.Options(a, 1, "sound.play", "x", "y", "follow", "volume", "pitch", "vary"), false);
            });
            host.Box.Add(sound, "loop", a =>
            {
                string name = Args.Text(a, 0, "the name of the sound", 100);
                return Start(w, name, Args.Options(a, 1, "sound.loop", "x", "y", "follow", "volume", "pitch", "vary", "fade", "life"), true);
            });

            host.Method("sound", "stop", (h, a) =>
            {
                var v = h.Target as SoundVoice;
                float fade = Args.Num(a, 1, "fade", v != null ? v.Fade : 0f, 0f, 60f);
                if (v != null) v.Stop(fade);
                return DynValue.Nil;
            });
            host.Method("sound", "volume", (h, a) => { float x = Args.Num(a, 1, "volume", 0f, 4f); var v = h.Target as SoundVoice; if (v != null) v.Volume = x; return DynValue.Nil; });
            host.Method("sound", "pitch", (h, a) => { float x = Args.Num(a, 1, "pitch", 0.05f, 3f); var v = h.Target as SoundVoice; if (v != null) v.Pitch = x; return DynValue.Nil; });
            host.Method("sound", "alive", (h, a) => { var v = h.Target as SoundVoice; return DynValue.NewBoolean(v != null && !v.Gone && !v.Stopping); });
        }

        private static DynValue Start(SoundWorld w, string name, Table t, bool loop)
        {
            AudioClip clip = Assets.Clip(w.Host, name);
            Handle h = Args.Thing(t, "follow");
            FxFollow follow = FxFollow.Make(h);
            if (h != null && h.Kind == "sound") throw new ScriptRuntimeException("follow must be a person, limb, object or effect");
            if (h != null && follow == null) return w.Host.Wrap(new Silence(), "sound");        // it belongs to an effect that was left out
            var v = new SoundVoice(w, clip, loop);
            v.Follow = follow;
            v.Placed = follow != null || t != null && (!t.Get("x").IsNil() || !t.Get("y").IsNil());
            v.Offset = new Vector2(Args.Num(t, "x", 0f, -Args.FarAway, Args.FarAway), Args.Num(t, "y", 0f, -Args.FarAway, Args.FarAway));
            v.Volume = Args.Num(t, "volume", 1f, 0f, 4f);
            v.Pitch = Args.Num(t, "pitch", 1f, 0.05f, 3f);
            float vary = Args.Num(t, "vary", 0.05f, 0f, 0.9f);
            v.Variation = 1f + vary * FxRandom.Signed;
            v.Fade = loop ? Args.Num(t, "fade", 0.2f, 0f, 60f) : 0.06f;
            v.Life = loop ? Args.Num(t, "life", 0f, 0f, 3600f) : 0f;
            return w.Host.Wrap(w.Play(v) ? (object)v : new Silence(), "sound");
        }
    }

    /// <summary>One sound that is being heard. Plain object: the AudioSource behind it is used again for others.</summary>
    internal sealed class SoundVoice : IGone
    {
        private const float Near = 12f, Far = 120f;     // the listener hangs 10 units in front of the map

        private readonly SoundWorld world;
        public readonly AudioClip Clip;
        public readonly bool Loop;
        internal FxFollow Follow;
        internal bool Placed;
        internal Vector2 Offset;
        internal float Volume, Pitch, Variation, Fade, Life;
        internal float Age;
        private AudioSource source;
        private float played, heard = -1f, stopTime, stopLeft, again;

        public bool Gone { get; private set; }
        public bool Stopping { get; private set; }

        public SoundVoice(SoundWorld w, AudioClip clip, bool loop) { world = w; Clip = clip; Loop = loop; }

        /// <summary>false if what it should follow is already gone.</summary>
        public bool Begin(AudioSource s)
        {
            source = s;
            Vector2 at;
            if (!Place(out at)) return false;
            s.transform.localPosition = at;
            s.clip = Clip;
            s.loop = Loop;
            s.spatialBlend = Placed ? 1f : 0f;
            s.outputAudioMixerGroup = Global.main.SoundEffects;
            Sing(0f);
            s.Play();
            return true;
        }

        public static void Setup(AudioSource s)
        {
            s.playOnAwake = false;
            s.dopplerLevel = 0f;
            s.rolloffMode = AudioRolloffMode.Linear;
            s.minDistance = Near;
            s.maxDistance = Far;
            s.spread = 50f;
            s.priority = 100;
        }

        private bool Place(out Vector2 at)
        {
            at = Offset;
            if (Follow == null) return true;
            Vector2 p;
            int facing;
            if (!Follow.Find(out p, out facing)) return false;
            at = p + new Vector2(Offset.x * facing, Offset.y);
            return true;
        }

        /// <summary>Returns false when it is over.</summary>
        public bool Tick(float dt)
        {
            if (Gone || !source) return false;
            Age += dt;
            if (Follow != null)
            {
                Vector2 at;
                if (Place(out at)) source.transform.localPosition = at;
                else
                {
                    Follow = null;                          // stays where it was last heard
                    if (Loop) Stop(Mathf.Max(Fade, 0.1f));
                }
            }
            if (Life > 0f && Age >= Life) Stop(Fade);
            if (Stopping && (stopLeft -= dt) <= 0f) return false;

            bool moving = Sing(dt);
            if (!moving) return true;
            played += Mathf.Min(Time.unscaledDeltaTime, 0.1f) * Mathf.Abs(source.pitch);
            if (Loop)
            {
                // the sound device was changed: Unity stops everything then
                if (!source.isPlaying && (again += Time.unscaledDeltaTime) > 1f) { again = 0f; source.Play(); }
                return true;
            }
            return source.isPlaying && played < Clip.length + 0.5f;
        }

        /// <summary>Sets loudness and speed. Returns false while time stands still.</summary>
        private bool Sing(float dt)
        {
            float v = Mathf.Clamp01(Volume);
            if (Loop && Fade > 0f) v *= Mathf.Clamp01(Age / Fade);
            if (Stopping) v *= Mathf.Clamp01(stopLeft / stopTime);
            if (v != heard) source.volume = heard = v;
            // the same as the game does with its own sounds: slow motion lowers the pitch, a pause holds the sound
            float p = Mathf.Clamp(Pitch * Variation * Time.timeScale, 0f, 3f);
            if (source.pitch != p) source.pitch = p;
            return p > 0f;
        }

        public void Stop(float fade)
        {
            if (Gone) return;
            if (fade <= 0.001f) { stopLeft = 0f; stopTime = 1f; Stopping = true; return; }      // ends with the next frame
            if (Stopping) { if (fade < stopLeft) { stopTime *= fade / stopLeft; stopLeft = fade; } return; }
            Stopping = true;
            stopTime = stopLeft = fade;
        }

        /// <summary>Gives the AudioSource back.</summary>
        public AudioSource End()
        {
            AudioSource s = source;
            source = null;
            Gone = true;
            Follow = null;
            if (!s) return null;
            s.Stop();
            s.clip = null;
            return s;
        }
    }

    internal sealed class SoundWorld
    {
        private const int MaxLoops = 20, MaxShort = 26, SameAtOnce = 3;       // counted apart: humming auras must not swallow the hits
        private const long MaxWarm = 48L * 1024 * 1024;

        public readonly ModHost Host;
        private readonly List<SoundVoice> voices = new List<SoundVoice>();
        private readonly Stack<AudioSource> idle = new Stack<AudioSource>();
        private readonly Queue<string> warm = new Queue<string>();
        private GameObject root;
        private int problems;

        public SoundWorld(ModHost host)
        {
            Host = host;
            host.Frame += Frame;
            host.MapChanged += Clear;
            host.Stopped += Clear;
            FindFiles();
        }

        /// <summary>Sounds are decoded beforehand, one per frame, so that the first hit does not stutter.</summary>
        private void FindFiles()
        {
            try
            {
                var folder = new DirectoryInfo(Path.Combine(Host.Root, "sounds"));
                if (!folder.Exists) return;
                long sum = 0;
                foreach (FileInfo f in folder.GetFiles("*.wav"))
                {
                    if ((sum += f.Length) > MaxWarm) break;
                    warm.Enqueue(Path.GetFileNameWithoutExtension(f.Name));
                }
            }
            catch (Exception e) { Host.Log("the sounds folder cannot be read: " + e.Message); }
        }

        public bool Play(SoundVoice v)
        {
            if (Host.IsStopped || !Global.main) return false;
            int same = 0, kind = 0;
            for (int i = 0; i < voices.Count; i++)
            {
                if (voices[i].Loop == v.Loop) kind++;
                if (ReferenceEquals(voices[i].Clip, v.Clip) && voices[i].Age < 0.04f && !voices[i].Loop) same++;
            }
            if (kind >= (v.Loop ? MaxLoops : MaxShort)) return false;
            if (same >= SameAtOnce && !v.Loop) return false;        // more of the same in one moment only gets louder
            AudioSource s = Take();
            bool ok = false;
            try { ok = v.Begin(s); }
            finally { if (!ok) Give(v.End()); }
            if (ok) voices.Add(v);
            return ok;
        }

        private AudioSource Take()
        {
            while (idle.Count > 0)
            {
                AudioSource s = idle.Pop();
                if (s) return s;
            }
            if (!root)
            {
                root = new GameObject("Luaground sounds");
                root.AddComponent<Optout>();
            }
            var go = new GameObject("voice");
            go.transform.SetParent(root.transform, false);
            AudioSource n = go.AddComponent<AudioSource>();
            SoundVoice.Setup(n);
            return n;
        }
        private void Give(AudioSource s) { if (s) idle.Push(s); }

        private void Frame(float dt)
        {
            if (warm.Count > 0)
            {
                string name = warm.Dequeue();
                try { Assets.Clip(Host, name); } catch (InterpreterException) { }       // reported when the mod plays it
            }
            for (int i = voices.Count - 1; i >= 0; i--)
            {
                bool on;
                try { on = voices[i].Tick(dt); }
                catch (Exception e) { on = false; if (problems++ < 5) Host.Log("problem with a sound: " + e); }
                if (on) continue;
                SoundVoice v = voices[i];
                voices[i] = voices[voices.Count - 1];
                voices.RemoveAt(voices.Count - 1);
                Give(v.End());
            }
        }

        private void Clear()
        {
            foreach (SoundVoice v in voices) v.End();
            voices.Clear();
            idle.Clear();
            if (root) UnityEngine.Object.Destroy(root);
            root = null;
        }
    }
}
