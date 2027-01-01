using System;
using System.Collections.Generic;
using UnityEngine;

namespace Luaground
{
    /// <summary>
    /// The poses of person:pose(). Angles are those of the joints, for somebody who looks to the right:
    /// upper arm -90 = forward, -180 = up; lower arm -100 = elbow bent; thigh -90 = forward; shin +90 = knee bent; chest and head + = forward and down.
    /// </summary>
    internal static class Poses
    {
        private struct Look { public bool Stands; public float[] Angles; }

        //                                                 head chest belly hips thighF shinF footF thigh shin foot armF foreF arm fore
        private static readonly Dictionary<string, Look> looks = new Dictionary<string, Look>
        {
            { "guard",  new Look { Stands = true,  Angles = new[] {  8f,  8f, 0f,  0f, -22f,  20f,   0f,  14f,  14f,   0f,  -58f, -108f,  -40f, -115f } } },
            { "aim",    new Look { Stands = true,  Angles = new[] {  0f,  3f, 0f,  0f, -18f,  14f,   0f,  18f,   6f,   0f,  -90f,    0f,  -90f,    0f } } },
            { "aimUp",  new Look { Stands = true,  Angles = new[] { -25f, -5f, 0f,  0f, -18f,  14f,   0f,  18f,   6f,   0f, -138f,    0f, -138f,    0f } } },
            { "cast",   new Look { Stands = true,  Angles = new[] {  0f,  5f, 0f,  0f, -18f,  14f,   0f,  18f,   6f,   0f,  -90f,    0f,   28f,  -30f } } },
            { "raise",  new Look { Stands = true,  Angles = new[] { -15f, -6f, 0f,  0f, -10f,   8f,   0f,  10f,   4f,   0f, -172f,   -4f, -172f,   -4f } } },
            { "charge", new Look { Stands = true,  Angles = new[] { -5f, 16f, 0f,  6f, -38f,  44f,  -6f,   6f,  34f,   0f,   46f, -100f,   46f, -100f } } },
            { "crouch", new Look { Stands = true,  Angles = new[] { -8f, 20f, 0f,  8f, -78f, 108f, -30f, -72f, 105f, -30f,  -30f,  -35f,  -25f,  -35f } } },
            { "fly",    new Look { Stands = false, Angles = new[] { -5f,  6f, 0f,  0f, -18f,  42f,  35f,   8f,  24f,  40f,   18f,  -24f,   26f,  -18f } } },
        };

        /// <summary>"aim" for person:aim(). A pose of its own, because its arms are moved.</summary>
        public const string Targeted = "aim at";
        public const string Names = "guard, aim, aimUp, cast, raise, charge, crouch, fly, sit, flat";
        public static bool Known(string name) { return name == "sit" || name == "flat" || looks.ContainsKey(name); }

        /// <summary>The pose for this person, or null if its body is not made for it.</summary>
        public static RagdollPose Make(Anatomy a, string name)
        {
            PersonBehaviour p = a.Person;
            if (name == "sit" || name == "flat")
            {
                PoseState state = name == "sit" ? PoseState.Sitting : PoseState.Flat;
                foreach (RagdollPose x in p.Poses) if (x != null && x.State == state && x.Name != Mark) return x;
                return null;
            }
            if (!a.Human) return null;
            Look look = looks[name == Targeted ? "aim" : name];
            var pose = new RagdollPose
            {
                Name = Mark, State = PoseState.Flat, Rigidity = 5f, ForceMultiplier = 2f, ShouldStandUpright = look.Stands,
                UprightForceMultiplier = 2f, DragInfluence = 0.5f, Angles = new List<RagdollPose.LimbPose>(14)
            };
            for (int i = 0; i < a.Limbs.Length; i++)
            {
                int k = Array.IndexOf(Anatomy.Names, a.LimbNames[i]);
                pose.Angles.Add(new RagdollPose.LimbPose(a.Limbs[i], k < 0 ? 0f : look.Angles[k]));
            }
            pose.ConstructDictionary();
            return pose;
        }
        private const string Mark = "Luaground";
        /// <summary>Takes one of ours out of the person's list. They are all behind the game's own, whose numbers stay the same.</summary>
        public static void Remove(PersonBehaviour p, RagdollPose pose) { if (pose != null && pose.Name == Mark) p.Poses.Remove(pose); }

        /// <summary>Turns both arms of the targeted pose towards a point, and the head a little.</summary>
        public static void Point(Anatomy a, RagdollPose pose, Vector2 target)
        {
            LimbBehaviour chest = a[Anatomy.Chest];
            if (!chest || pose == null || pose.AngleDictionary == null) return;
            float side = Anatomy.Left(a.Person) ? -1f : 1f;
            Vector2 d = target - (Vector2)chest.transform.position;
            d.x *= side;
            if (d.sqrMagnitude < 0.04f) d = Vector2.right;
            float torso = Mathf.DeltaAngle(0f, chest.transform.eulerAngles.z) * side;
            float arm = torso - Mathf.Atan2(d.x, -d.y) * Mathf.Rad2Deg;
            float look = Mathf.Clamp(torso - Mathf.Atan2(d.y, Mathf.Max(d.x, 0.01f)) * Mathf.Rad2Deg, -40f, 40f);
            Set(pose, a[Anatomy.UpperArmFront], arm);
            Set(pose, a[Anatomy.UpperArm], arm);
            Set(pose, a[Anatomy.Head], look);
        }
        private static void Set(RagdollPose pose, LimbBehaviour l, float angle)
        {
            RagdollPose.LimbPose x;
            if (!l || !pose.AngleDictionary.TryGetValue(l, out x)) return;
            x.Angle = angle;
            pose.AngleDictionary[l] = x;
        }
    }
}
