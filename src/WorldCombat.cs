using System;
using System.Collections.Generic;
using UnityEngine;

namespace Luaground
{
    /// <summary>What a blast or a line does to everything it reaches.</summary>
    internal struct Blow { public float Force, Damage, Heat, Fire, Shock, Slice, Destroy; }

    /// <summary>
    /// Hurting people and things.
    ///
    /// People: the game's "Shot" and "Stabbed" are not used. Both roll dice that ignore the strength of the hit (a shot in the
    /// head kills nine times out of ten whatever its damage, a stab halves the health), so 20 and 100 damage would look the same.
    /// Instead the hit is put together from the same parts the game uses: Damage, a wound, bleeding, blood, pain, shock and lost
    /// consciousness, each in proportion. 100 on the head or the body takes all the health an ordinary human has there, and losing
    /// that is always death. Arms and legs give out instead. Tougher bodies (stats, androids) need accordingly more.
    ///
    /// Things: damage adds up per thing. From 15 on it is passed on as "OnFragmentHit", the message of the game's own explosions,
    /// which crates, glass, lamps, tyres, machines and bombs all understand; each still decides by its own limits. From 60 on
    /// "Break" follows, which also breaks what shrugs off fragments. "Shot" would add ricochets and a break chance of its own.
    /// </summary>
    public static class Combat
    {
        private const float VitalHealth = 0.505f, LegHealth = 0.25f, ArmHealth = 0.15f;     // health points per point of damage
        private const float ThingLimit = 15f, BreakLimit = 60f;
        private const int MaxSplashes = 12;                                                 // blood and dust clouds per frame

        private static readonly Dictionary<PhysicalBehaviour, float> wear = new Dictionary<PhysicalBehaviour, float>();
        private static readonly List<PhysicalBehaviour> gone = new List<PhysicalBehaviour>();
        private static int splashFrame, splashes;

        /// <summary>normal points out of the body, towards the attacker. Damage: 20 hurts, 100 kills an ordinary human.</summary>
        public static void Hit(PhysicalBehaviour b, Vector2 point, Vector2 normal, float damage) { Hit(b, point, normal, damage, DamageType.Blunt); }

        internal static void Hit(PhysicalBehaviour b, Vector2 point, Vector2 normal, float damage, DamageType wound)
        {
            if (!Reach.Alive(b) || !(damage > 0f)) return;
            if (normal.sqrMagnitude < 0.0001f) normal = Vector2.up;
            LimbBehaviour limb = b.GetComponent<LimbBehaviour>();
            if (limb) HitLimb(limb, point, normal, damage, wound);
            else HitThing(b, point, normal, damage);
        }

        private static void HitLimb(LimbBehaviour l, Vector2 point, Vector2 normal, float damage, DamageType wound)
        {
            PersonBehaviour p = l.Person;
            if (l.ImmuneToDamage || !p) return;
            damage *= Mathf.Clamp(UserPreferenceManager.Current.FragilityMultiplier, 0.1f, 10f) / BodyState.ArmorOf(p);
            bool head = l.HasBrain, body = l.RoughClassification == LimbBehaviour.BodyPart.Torso, arm = l.RoughClassification == LimbBehaviour.BodyPart.Arms;
            bool awake = l.IsConsideredAlive;

            l.Damage(damage * (head || body ? VitalHealth : arm ? ArmHealth : LegHealth));
            if (awake && (head || body) && l.Health <= 0.02f) Die(p);

            // A limb remembers 128 wounds at most, and a beam comes back twenty times a second: small hits leave a mark only now and then.
            if (damage >= 6f || Dice.Chance(damage / 6f))
                l.SkinMaterialHandler.AddDamagePoint(wound, point, Mathf.Clamp(damage * 1.2f, 6f, 90f));
            if (damage >= 12f && wound != DamageType.Burn) Bleed(l.CirculationBehaviour, point, normal, damage);
            if (damage >= 12f) Splash(l.PhysicalBehaviour, point, normal, damage);
            if (damage >= 15f) l.BruiseCount++;
            if (damage >= 80f && !head && !body) l.BreakBone();

            if (!awake || l.IsZombie) return;
            float share = Mathf.Min(damage, 200f) / 100f;
            p.AddPain(share * (head || body ? 1.2f : 0.6f));
            p.AdrenalineLevel += share * 0.5f;
            if (head || body) p.ShockLevel += share * 0.4f;
            if (head) p.Consciousness -= share * 0.8f;              // 20 is survived standing, 50 brings down
            else if (body) p.Consciousness -= share * 0.15f;
            if (damage >= 5f) p.Wince(Mathf.Clamp(damage * 5f, 60f, 300f));
        }

        private static void Bleed(CirculationBehaviour c, Vector2 point, Vector2 normal, float damage)
        {
            if (!c || c.ImmuneToDamage) return;
            // From a rate of 1 on a wound never closes by itself. Only heavy hits may do that.
            float most = damage >= 60f ? 4f : 0.9f;
            c.BleedingRate = Mathf.Max(c.BleedingRate, Mathf.Min(c.BleedingRate + damage * 0.01f, most));
            c.CreateBleedingParticle(point, normal);
        }

        private static void Splash(PhysicalBehaviour b, Vector2 point, Vector2 normal, float damage)
        {
            if (splashFrame != Time.frameCount) { splashFrame = Time.frameCount; splashes = 0; }
            if (splashes >= MaxSplashes || !b.Properties || !b.Properties.ShotImpact) return;
            splashes++;
            b.CreateImpactEffect(point, normal, Mathf.Clamp(damage / 50f, 0.5f, 2f));
        }

        private static void HitThing(PhysicalBehaviour b, Vector2 point, Vector2 normal, float damage)
        {
            if (damage >= 8f) Splash(b, point, normal, damage);
            float total;
            wear.TryGetValue(b, out total);
            total += damage;
            if (total < ThingLimit)
            {
                if (wear.Count > 400) Prune();
                wear[b] = total;
                return;
            }
            wear.Remove(b);
            b.SendMessage("OnFragmentHit", Mathf.Clamp(total * 0.1f, 2f, 40f), SendMessageOptions.DontRequireReceiver);
            if (total >= BreakLimit && Reach.Alive(b)) b.SendMessage("Break", normal * -4f, SendMessageOptions.DontRequireReceiver);
        }

        private static void Prune()
        {
            foreach (PhysicalBehaviour b in wear.Keys) if (!Reach.Alive(b)) gone.Add(b);
            foreach (PhysicalBehaviour b in gone) wear.Remove(b);
            gone.Clear();
            if (wear.Count > 400) wear.Clear();
        }
        internal static void Forget() { wear.Clear(); }

        /// <summary>Certain death. The heart alone would let the head live on for a quarter of a minute.</summary>
        internal static void Die(PersonBehaviour p)
        {
            foreach (LimbBehaviour l in p.Limbs)
            {
                if (!l) continue;
                if (l.HasBrain) l.Health = 0f;
                CirculationBehaviour c = l.CirculationBehaviour;
                if (!c) continue;
                c.IsPump = false;
                c.BloodFlow = 0f;
            }
            p.Consciousness = 0f;
        }

        /// <summary>One thing that was reached by a blast or a line. dir: where it is pushed; k: how near it was, 0..1.</summary>
        internal static void Strike(PhysicalBehaviour b, Vector2 point, Vector2 dir, float k, ref Blow blow)
        {
            if (blow.Force != 0f) Motion.Add(b, dir * (blow.Force * k));
            LimbBehaviour l = b.GetComponent<LimbBehaviour>();
            if (l && l.ImmuneToDamage) return;
            if (blow.Damage > 0f) Hit(b, point, -dir, blow.Damage * k, blow.Heat > 0f || blow.Fire > 0f ? DamageType.Burn : DamageType.Blunt);
            if (!Reach.Alive(b)) return;
            if (blow.Heat != 0f) Heat(b, blow.Heat * k);
            if (blow.Shock > 0f) Charge(b, blow.Shock * k);
            if (Dice.Chance(blow.Fire)) Ignite(b, point);
            float tough = l ? Mathf.Max(1f, BodyState.ArmorOf(l.Person)) : 1f;
            if (Dice.Chance(blow.Slice / tough)) Slice(b);
            if (Dice.Chance(blow.Destroy / tough) && Reach.Alive(b)) Vanish(b);
        }

        internal static void Heat(PhysicalBehaviour b, float degrees)   // the game has no upper limit of its own
        {
            if (b.SimulateTemperature) b.Temperature = Mathf.Clamp(b.Temperature + degrees, -270f, Mathf.Max(3000f, b.Temperature));
        }
        internal static void Charge(PhysicalBehaviour b, float amount) { b.Charge = Mathf.Clamp(b.Charge + amount, 0f, Mathf.Max(500f, b.Charge)); }

        internal static void Ignite(PhysicalBehaviour b, Vector2 point)
        {
            b.Ignite(true, point);
            if (b.OnFire) b.BurnIntensity = 1f;
        }

        internal static void Slice(PhysicalBehaviour b) { b.SendMessage("Slice", SendMessageOptions.DontRequireReceiver); }

        internal static void Vanish(PhysicalBehaviour b) { if (Reach.Alive(b)) b.Disintegrate(); }
    }

    /// <summary>Speed changes that work on frozen things too and never knock anybody out.</summary>
    internal static class Motion
    {
        private const float Most = 95f;         // the game's physics stop at 100
        private const float Gentle = 4f;        // smaller changes cannot reach the limit for a blackout

        public static void Add(PhysicalBehaviour b, Vector2 dv)
        {
            Rigidbody2D rb = b.rigidbody;
            if (!rb) return;
            if (rb.bodyType == RigidbodyType2D.Dynamic)
            {
                if (dv.sqrMagnitude > Gentle * Gentle) Spare(b);
                rb.velocity = Vector2.ClampMagnitude(rb.velocity + dv, Most);
            }
            else TimeStop.Change(rb, dv, true);
        }

        public static void Set(PhysicalBehaviour b, Vector2 v)
        {
            Rigidbody2D rb = b.rigidbody;
            if (!rb) return;
            v = Vector2.ClampMagnitude(v, Most);
            if (rb.bodyType == RigidbodyType2D.Dynamic)
            {
                if ((v - rb.velocity).sqrMagnitude > Gentle * Gentle) Spare(b);
                rb.velocity = v;
            }
            else TimeStop.Change(rb, v, false);
        }

        private static void Spare(PhysicalBehaviour b)
        {
            LimbBehaviour l = b.GetComponent<LimbBehaviour>();
            if (l) Grace.Give(l.Person, 0.5f);
        }
    }

    /// <summary>
    /// The game knocks people out when their speed jumps. This switches that off for a moment when the jump is our doing.
    /// The only place that touches the limit, so pushes, dashes and the end of a time stop cannot lose the original value.
    /// </summary>
    internal sealed class Grace : MonoBehaviour
    {
        private PersonBehaviour person;
        private float[] limits;
        private float until;
        private bool on;

        public static void Give(PersonBehaviour p, float seconds)
        {
            if (!p) return;
            Grace g = p.GetComponent<Grace>();
            if (!g) { g = p.gameObject.AddComponent<Grace>(); g.person = p; }
            g.until = Mathf.Max(g.until, Time.time + seconds);
            if (!g.on) g.Switch(true);
        }

        private void Switch(bool value)
        {
            on = enabled = value;
            if (!person) return;
            LimbBehaviour[] limbs = person.Limbs;
            if (value) limits = new float[limbs.Length];
            for (int i = 0; i < limbs.Length && i < limits.Length; i++)
            {
                if (!limbs[i]) continue;
                if (value) { limits[i] = limbs[i].GForcePassoutThreshold; limbs[i].GForcePassoutThreshold = 0f; }   // 0 = no check at all
                else limbs[i].GForcePassoutThreshold = limits[i];
            }
        }

        private void FixedUpdate()
        {
            try { if (on && Time.time >= until) Switch(false); }
            catch (Exception e) { enabled = false; LogFile.Problem("Grace", e); }
        }
    }
}
