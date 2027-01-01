using System;
using System.Collections.Generic;
using UnityEngine;

namespace Luaground
{
    /// <summary>The limbs of one person by name, and which of them still hang together.</summary>
    internal sealed class Anatomy
    {
        public const int Head = 0, Chest = 1, Belly = 2, Hips = 3, ThighFront = 4, ShinFront = 5, FootFront = 6, Thigh = 7, Shin = 8, Foot = 9,
            UpperArmFront = 10, LowerArmFront = 11, UpperArm = 12, LowerArm = 13;
        public static readonly string[] Names = { "Head", "UpperBody", "MiddleBody", "LowerBody", "UpperLegFront", "LowerLegFront", "FootFront",
            "UpperLeg", "LowerLeg", "Foot", "UpperArmFront", "LowerArmFront", "UpperArm", "LowerArm" };

        private static readonly Dictionary<PersonBehaviour, Anatomy> known = new Dictionary<PersonBehaviour, Anatomy>();
        private static readonly LimbBehaviour[] none = new LimbBehaviour[0];

        public readonly PersonBehaviour Person;
        public readonly LimbBehaviour[] Limbs;
        /// <summary>The names of Limbs, in the same order. Asking Unity for a name costs a new string every time.</summary>
        public readonly string[] LimbNames;
        /// <summary>The limbs that can hold something: front, back. Either may be null.</summary>
        public readonly LimbBehaviour[] Hands = new LimbBehaviour[2];
        /// <summary>Built like the game's human: custom poses fit only these.</summary>
        public readonly bool Human;
        public readonly LimbBehaviour Brain;
        private readonly LimbBehaviour[] standard = new LimbBehaviour[14];
        private readonly List<LimbBehaviour> body = new List<LimbBehaviour>(14);
        private int bodyFrame = -1;

        public static Anatomy Of(PersonBehaviour p)
        {
            Anatomy a;
            if (known.TryGetValue(p, out a) && ReferenceEquals(a.Limbs, p.Limbs ?? none)) return a;
            if (known.Count > 150)
            {
                var gone = new List<PersonBehaviour>();
                foreach (PersonBehaviour k in known.Keys) if (!k) gone.Add(k);
                foreach (PersonBehaviour k in gone) known.Remove(k);
            }
            return known[p] = new Anatomy(p);
        }
        public static void Forget() { known.Clear(); }

        private Anatomy(PersonBehaviour p)
        {
            Person = p;
            Limbs = p.Limbs ?? none;
            LimbNames = new string[Limbs.Length];
            int found = 0;
            for (int i = 0; i < Limbs.Length; i++)
            {
                LimbBehaviour l = Limbs[i];
                LimbNames[i] = l ? l.name : "";
                if (!l) continue;
                if (l.HasBrain && !Brain) Brain = l;
                int k = Array.IndexOf(Names, LimbNames[i]);
                if (k >= 0 && !standard[k]) { standard[k] = l; found++; }
            }
            Human = found == 14 && Limbs.Length == 14;
            Hands[0] = standard[LowerArmFront];
            Hands[1] = standard[LowerArm];
            foreach (LimbBehaviour l in Limbs)
            {
                if (!l || !l.GripBehaviour || l == Hands[0] || l == Hands[1]) continue;
                if (!Hands[0]) Hands[0] = l; else if (!Hands[1]) Hands[1] = l;
            }
        }

        public static bool Usable(LimbBehaviour l) { return l && Reach.Alive(l.PhysicalBehaviour); }
        public static bool Left(PersonBehaviour p) { return p.transform.localScale.x < 0f; }

        /// <summary>One of the 14 standard limbs, or null if this body has none or it is gone.</summary>
        public LimbBehaviour this[int i] { get { LimbBehaviour l = standard[i]; return Usable(l) ? l : null; } }

        public LimbBehaviour Find(string name)
        {
            for (int i = 0; i < LimbNames.Length; i++) if (LimbNames[i] == name) return Usable(Limbs[i]) ? Limbs[i] : null;
            return null;
        }
        public string NameOf(LimbBehaviour l)
        {
            int i = Array.IndexOf(Limbs, l);
            return i >= 0 ? LimbNames[i] : l.name;
        }

        /// <summary>Where the person "is": the chest, or the best of what is left. Null if nothing is.</summary>
        public LimbBehaviour Core
        {
            get
            {
                LimbBehaviour l = this[Chest] ?? this[Belly] ?? this[Hips];
                if (l) return l;
                if (Usable(Brain)) return Brain;
                foreach (LimbBehaviour x in Limbs) if (Usable(x)) return x;
                return null;
            }
        }

        /// <summary>Everything that still hangs on the chest. The game's own flag asks for the head instead, which would leave a headless body lying around.</summary>
        public List<LimbBehaviour> Body
        {
            get
            {
                if (bodyFrame == Time.frameCount) return body;
                bodyFrame = Time.frameCount;
                body.Clear();
                LimbBehaviour core = Core;
                if (!core) return body;
                body.Add(core);
                for (int i = 0; i < body.Count; i++)
                {
                    LimbBehaviour l = body[i];
                    if (l.ConnectedLimbs == null || !l.NodeBehaviour) continue;
                    for (int j = 0; j < l.ConnectedLimbs.Count; j++)
                    {
                        LimbBehaviour n = l.ConnectedLimbs[j];
                        if (Usable(n) && !body.Contains(n) && l.NodeBehaviour.IsConnectedTo(n.NodeBehaviour)) body.Add(n);
                    }
                }
                return body;
            }
        }
        /// <summary>After a cut or a revival within the same frame.</summary>
        public void Changed() { bodyFrame = -1; }

        public PhysicalBehaviour Held(int n)
        {
            LimbBehaviour hand = Hands[n - 1];
            GripBehaviour g = Usable(hand) ? hand.GripBehaviour : null;
            return g && g.isHolding && Reach.Alive(g.CurrentlyHolding) ? g.CurrentlyHolding : null;
        }
    }
}
