using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace Luaground
{
    /// <summary>Moves a person together with what it holds.</summary>
    internal static class Carrier
    {
        private static readonly MethodInfo attach = typeof(GripBehaviour).GetMethod("Attach", BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(PhysicalBehaviour), typeof(Vector2) }, null);
        private static readonly MethodInfo pullOut = typeof(PhysicalBehaviour).GetMethod("DestroyStabJoint", BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(PhysicalBehaviour.Penetration) }, null);
        private static readonly object[] attachArguments = new object[2], pullOutArguments = new object[1];
        private static readonly List<PhysicalBehaviour.Penetration> stuck = new List<PhysicalBehaviour.Penetration>();
        private static bool complained;
        private static readonly List<Transform> roots = new List<Transform>();
        private static readonly List<KeyValuePair<Transform, Pose>> leftBehind = new List<KeyValuePair<Transform, Pose>>();

        private static void HeldRoots(Anatomy a)
        {
            roots.Clear();
            for (int n = 1; n <= 2; n++)
            {
                PhysicalBehaviour b = a.Held(n);
                if (!b) continue;
                Transform t = b.transform.root;
                if (t != a.Person.transform && !roots.Contains(t) && !t.GetComponent<PersonBehaviour>()) roots.Add(t);
            }
        }
        // Cut-off limbs are still children of the person, but they stay where they lie.
        private static void NoteLost(Anatomy a)
        {
            leftBehind.Clear();
            List<LimbBehaviour> body = a.Body;
            foreach (LimbBehaviour l in a.Limbs)
                if (l && !body.Contains(l)) leftBehind.Add(new KeyValuePair<Transform, Pose>(l.transform, new Pose(l.transform.position, l.transform.rotation)));
        }
        private static void PutBackLost()
        {
            foreach (KeyValuePair<Transform, Pose> x in leftBehind) x.Key.SetPositionAndRotation(x.Value.position, x.Value.rotation);
            leftBehind.Clear();
        }

        /// <summary>
        /// Call it before the body jumps, when roots is complete. The joint of a stuck blade never breaks, however far its ends are apart:
        /// whoever stays behind would be dragged along. So the blade comes out first.
        /// </summary>
        private static void LetGo(Anatomy a)
        {
            if (pullOut == null) return;
            stuck.Clear();
            foreach (LimbBehaviour l in a.Body) NoteStuck(a, l.PhysicalBehaviour);
            foreach (Transform t in roots)
                if (t != a.Person.transform) foreach (PhysicalBehaviour b in t.GetComponentsInChildren<PhysicalBehaviour>()) NoteStuck(a, b);
            try
            {
                foreach (PhysicalBehaviour.Penetration w in stuck)
                {
                    if (!w.Active || !w.Joint) continue;
                    pullOutArguments[0] = w;
                    pullOut.Invoke(w.Stabber, pullOutArguments);
                    // the game does the rest when the joint breaks in the next step, which would be one step too late
                    w.Victim.stabWoundCount--;
                    w.Victim.beingStabbedBy.Remove(w.Stabber);
                    w.Victim.victimPenetrations.Remove(w);
                    w.Stabber.penetrations.Remove(w);
                    w.Joint.enabled = false;
                    UnityEngine.Object.Destroy(w.Joint);
                }
            }
            finally { pullOutArguments[0] = null; stuck.Clear(); }
        }
        private static void NoteStuck(Anatomy a, PhysicalBehaviour b)
        {
            foreach (PhysicalBehaviour.Penetration w in b.penetrations) if (w.Active && w.Victim && !Comes(a, w.Victim)) stuck.Add(w);
            foreach (PhysicalBehaviour.Penetration w in b.victimPenetrations) if (w.Active && w.Stabber && !Comes(a, w.Stabber)) stuck.Add(w);
        }
        private static bool Comes(Anatomy a, PhysicalBehaviour b) { Transform t = b.transform.root; return t == a.Person.transform || roots.Contains(t); }

        /// <summary>The same steps as the game's own flip key.</summary>
        public static void Flip(Anatomy a)
        {
            LimbBehaviour core = a.Core;
            if (!core) return;
            Vector3 centre = core.transform.position;
            HeldRoots(a);
            foreach (LimbBehaviour l in a.Body)         // a blade that sticks in the body turns with it, unless somebody else holds it
            {
                List<PhysicalBehaviour.Penetration> wounds = l.PhysicalBehaviour.victimPenetrations;
                if (wounds == null) continue;
                foreach (PhysicalBehaviour.Penetration w in wounds)
                {
                    if (!w.Active || !w.Stabber) continue;
                    Transform t = w.Stabber.transform.root;
                    if (t != a.Person.transform && !roots.Contains(t) && !t.GetComponent<PersonBehaviour>() && !Bodies.Holder(w.Stabber)) roots.Add(t);
                }
            }
            LetGo(a);
            roots.Add(a.Person.transform);
            NoteLost(a);
            var pivot = new GameObject("Luaground pivot");
            try
            {
                foreach (Transform t in roots) t.gameObject.BroadcastMessage("OnPreFlip", centre, SendMessageOptions.DontRequireReceiver);
                pivot.transform.position = centre;
                foreach (Transform t in roots) t.SetParent(pivot.transform, true);
                pivot.transform.localScale = new Vector3(-1f, 1f, 1f);
                foreach (Transform t in roots) t.SetParent(null, true);
                PutBackLost();
                foreach (Transform t in roots) t.gameObject.BroadcastMessage("OnFlip", centre, SendMessageOptions.DontRequireReceiver);
            }
            finally
            {
                foreach (Transform t in roots) if (t && t.parent == pivot.transform) t.SetParent(null, true);    // never lose anybody with the pivot
                UnityEngine.Object.Destroy(pivot);
                roots.Clear();
            }
            Physics2D.SyncTransforms();
        }

        public static void Move(Anatomy a, Vector2 delta)
        {
            HeldRoots(a);
            LetGo(a);
            NoteLost(a);
            a.Person.transform.position += (Vector3)delta;
            PutBackLost();
            foreach (Transform t in roots) t.position += (Vector3)delta;
            roots.Clear();
            Physics2D.SyncTransforms();
        }

        public static void SetVelocity(Anatomy a, Vector2 v)
        {
            Grace.Give(a.Person, 0.5f);
            List<LimbBehaviour> body = a.Body;
            for (int i = 0; i < body.Count; i++) Motion.Set(body[i].PhysicalBehaviour, v);
            for (int n = 1; n <= 2; n++) { PhysicalBehaviour b = a.Held(n); if (b) Motion.Set(b, v); }
        }
        public static void AddVelocity(Anatomy a, Vector2 v)
        {
            Grace.Give(a.Person, 0.5f);
            List<LimbBehaviour> body = a.Body;
            for (int i = 0; i < body.Count; i++) Motion.Add(body[i].PhysicalBehaviour, v);
            PhysicalBehaviour one = a.Held(1), two = a.Held(2);
            if (one) Motion.Add(one, v);
            if (two && two != one) Motion.Add(two, v);
        }

        /// <summary>Is there room for the whole body if it is moved by this much?</summary>
        public static bool Fits(Anatomy a, Vector2 delta)
        {
            float r = 0.09f * Mathf.Abs(a.Person.transform.localScale.y);
            List<LimbBehaviour> body = a.Body;
            for (int i = 0; i < body.Count; i++) if (Reach.InWall((Vector2)body[i].transform.position + delta, r)) return false;
            return true;
        }

        /// <summary>Turns the item the way it is carried and closes the hand around it.</summary>
        public static void PutInHand(Anatomy a, int n, PhysicalBehaviour item)
        {
            LimbBehaviour arm = a.Hands[n - 1];
            GripBehaviour g = Anatomy.Usable(arm) ? arm.GripBehaviour : null;
            if (!g) return;
            if (attach == null)
            {
                if (!complained) LogFile.Write("loader", "person:give() cannot close the hand, because this version of the game works differently", true);
                complained = true;
                return;
            }
            if (g.isHolding) g.DropObject();
            Vector2 hold = item.HoldingPositions != null && item.HoldingPositions.Length > 0 ? (Vector2)item.HoldingPositions[0] : Vector2.zero;
            Vector2 along = Vector2.right;
            bool gun = item.GetComponentInChildren<CanShoot>();
            if (!gun)
            {
                SpriteRenderer picture = item.spriteRenderer;
                Vector2 middle = picture && picture.sprite ? (Vector2)picture.sprite.bounds.center : Vector2.zero;
                along = middle - hold;                  // from the grip to the middle of the picture: that way is the blade
                if (along.sqrMagnitude < 0.0025f) along = Vector2.up;
            }
            Vector2 forearm = -arm.transform.up;
            Vector2 wanted = gun ? forearm : (Vector2)(Quaternion.Euler(0f, 0f, Anatomy.Left(a.Person) ? -90f : 90f) * forearm);      // forward while the arm hangs, up while it points forward
            item.transform.rotation = Quaternion.identity;
            Vector2 now = item.transform.TransformVector(along);
            item.transform.rotation = Quaternion.Euler(0f, 0f, Vector2.SignedAngle(now, wanted));
            Physics2D.SyncTransforms();
            attachArguments[0] = item; attachArguments[1] = hold;
            try { attach.Invoke(g, attachArguments); }
            finally { attachArguments[0] = null; }
            g.NearestHoldingPos = hold;
            item.rigidbody.velocity = arm.PhysicalBehaviour.rigidbody.velocity;
            item.rigidbody.angularVelocity = 0f;
        }
    }
}
