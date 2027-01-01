using System;
using System.Collections.Generic;
using MoonSharp.Interpreter;
using UnityEngine;

namespace Luaground
{
    /// <summary>
    /// What mods have changed about one person, and how it was before. Sits on the person. The public fields are saved by the game
    /// with a contraption, so that a copy still knows the original numbers instead of taking the strengthened ones for its own.
    /// </summary>
    public sealed class BodyState : MonoBehaviour
    {
        // columns of Originals, one row per limb
        private const int Full = 0, Regen = 1, Strength = 2, Breaking = 3, Upright = 4, Shot = 5, Impact = 6, Pain = 7, Vital = 8, Blood = 9,
            Flammable = 10, Immune = 11, BloodImmune = 12, CanVanish = 13, NoCharge = 14, Glows = 15, GlowMax = 16, Gravity = 17, Columns = 18;
        private const float Extra = 100000f;            // health on top while nothing may hurt: no single blow gets through before the next step

        public float[] Originals = new float[0];
        public float[] Factors = { 1f, 1f, 1f, 1f, 1f };    // health, strength, regen, speed, armor
        public float Rigidity = 1f;
        public bool Floating;

        private static readonly Dictionary<PersonBehaviour, BodyState> all = new Dictionary<PersonBehaviour, BodyState>();
        private static readonly List<BodyState> some = new List<BodyState>();

        private PersonBehaviour person;
        private Anatomy anatomy;
        private bool begun;
        private ModHost by;                             // the mod that touched it last; when that stops, everything temporary ends

        private readonly float[] ownFactors = { 1f, 1f, 1f, 1f, 1f };
        private Texture2D ownSkin, lentSkin;
        private float ownScale = 1f, lentScale = 1f;
        private Sprite[] pictures;                      // the limbs' first pictures
        private Color tint = Color.white;
        private bool hidden, glowing, tinted;

        private readonly List<Overlay> overlays = new List<Overlay>();

        private bool safe;
        private float guardUntil, dashSafeUntil, mind;
        private float[] kept;                           // share of health before it became safe

        private float stunUntil;
        private string steady, timed;
        private float timedUntil;
        public bool Posing;                             // public, so that a copy knows it: "sit" is a pose of the game itself and would stay for good
        private Vector2 aimAt;
        private Dictionary<string, RagdollPose> poses;
        private int pendingFace;

        private readonly PhysicalBehaviour[] weightless = new PhysicalBehaviour[2];     // what it holds while it floats
        private readonly float[] weights = new float[2];

        // ------------------------------------------------------------------ finding it

        public static BodyState Find(PersonBehaviour p)
        {
            BodyState s;
            return !ReferenceEquals(p, null) && all.TryGetValue(p, out s) && s ? s : null;
        }
        /// <summary>Finds or adds it. host: the mod on whose behalf something temporary is about to change, or null.</summary>
        internal static BodyState Of(PersonBehaviour p, ModHost host = null)
        {
            BodyState s = Find(p);
            if (!s) s = p.gameObject.AddComponent<BodyState>();
            s.Begin();
            if (host != null) s.by = host;
            return s;
        }
        internal static void AllowSaving()
        {
            if (!ObjectStateTypeList.AllowedComponentTypes.Contains(typeof(BodyState))) ObjectStateTypeList.AllowedComponentTypes.Add(typeof(BodyState));
            if (!HappyTypeBinder.Assemblies.Contains(typeof(BodyState).Assembly)) HappyTypeBinder.Assemblies.Add(typeof(BodyState).Assembly);
        }

        private void Awake() { try { person = GetComponent<PersonBehaviour>(); if (person) all[person] = this; } catch (Exception e) { LogFile.Problem("BodyState", e); } }
        private void Start() { try { Begin(); } catch (Exception e) { LogFile.Problem("BodyState", e); } }
        private void OnDestroy()
        {
            BodyState s;
            if (!ReferenceEquals(person, null) && all.TryGetValue(person, out s) && ReferenceEquals(s, this)) all.Remove(person);
            DropDash();
        }

        private float O(int limb, int column) { return Originals[limb * Columns + column]; }

        private void Begin()
        {
            if (begun || !person || person.Limbs == null) return;
            begun = true;
            anatomy = Anatomy.Of(person);
            LimbBehaviour[] limbs = person.Limbs;
            bool copy = Originals != null && Originals.Length == limbs.Length * Columns && Factors != null && Factors.Length == 5;
            if (!copy)
            {
                Originals = new float[limbs.Length * Columns];
                Factors = new[] { 1f, 1f, 1f, 1f, 1f };
                Rigidity = person.GlobalRigidityMultiplier;
                Floating = false;
                for (int i = 0; i < limbs.Length; i++) if (limbs[i]) Note(limbs[i], i * Columns);
                return;
            }
            // A copy or a loaded contraption: numbers were kept, but not pictures, poses or whatever was going on.
            Factors.CopyTo(ownFactors, 0);
            if (Floating) { Floating = false; for (int i = 0; i < limbs.Length; i++) if (Anatomy.Usable(limbs[i])) limbs[i].PhysicalBehaviour.rigidbody.gravityScale = O(i, Gravity); }
            if (Posing || person.OverridePoseIndex >= person.Poses.Count) { Posing = false; EndOverride(); }
            for (int i = 0; i < limbs.Length; i++)
            {
                if (!limbs[i]) continue;
                SkinMaterialHandler s = limbs[i].SkinMaterialHandler;
                if (!s) continue;
                s.ShouldGlowWhenHot = O(i, Glows) > 0f;
                s.MaxGlowTemperature = (int)O(i, GlowMax);
                if (s.renderer && !limbs[i].PhysicalBehaviour.isDisintegrated) s.renderer.enabled = true;
            }
            Apply();
        }

        private void Note(LimbBehaviour l, int k)
        {
            PhysicalBehaviour b = l.PhysicalBehaviour;
            CirculationBehaviour c = l.CirculationBehaviour;
            SkinMaterialHandler s = l.SkinMaterialHandler;
            Originals[k + Full] = l.InitialHealth;
            bool cut = l.HasJoint && l.BreakingThreshold <= 0f;         // on its way off already: note what a human has instead
            Originals[k + Regen] = cut ? 0.1f : l.RegenerationSpeed;
            Originals[k + Strength] = l.BaseStrength;
            Originals[k + Breaking] = cut ? 4f : l.BreakingThreshold;
            Originals[k + Upright] = l.FakeUprightForce;
            Originals[k + Shot] = l.ShotDamageMultiplier;
            Originals[k + Impact] = l.ImpactDamageMultiplier;
            Originals[k + Pain] = l.ImpactPainMultiplier;
            Originals[k + Vital] = l.Vitality;
            Originals[k + Immune] = l.ImmuneToDamage ? 1f : 0f;
            if (c) { Originals[k + Blood] = c.BloodRegenerationPerSecond; Originals[k + BloodImmune] = c.ImmuneToDamage ? 1f : 0f; }
            if (b)
            {
                Originals[k + Flammable] = b.FlammabilityAddition;
                Originals[k + CanVanish] = b.Disintegratable ? 1f : 0f;
                Originals[k + NoCharge] = b.ForceNoCharge ? 1f : 0f;
                Originals[k + Gravity] = b.rigidbody ? b.rigidbody.gravityScale : 1f;
            }
            if (s) { Originals[k + Glows] = s.ShouldGlowWhenHot ? 1f : 0f; Originals[k + GlowMax] = s.MaxGlowTemperature; }
        }

        // ------------------------------------------------------------------ strength and safety

        internal static float ArmorOf(PersonBehaviour p) { BodyState s = Find(p); return s ? Mathf.Max(0.05f, s.Factors[4]) : 1f; }
        internal bool Safe { get { return safe; } }

        /// <summary>The character's own factors. What a mod lends with person:stats() ends with this.</summary>
        internal void OwnStats(float health, float strength, float regen, float speed, float armor)
        {
            ownFactors[0] = health; ownFactors[1] = strength; ownFactors[2] = regen; ownFactors[3] = speed; ownFactors[4] = armor;
            OwnStats();
        }
        internal void OwnStats() { LendStats(ownFactors[0], ownFactors[1], ownFactors[2], ownFactors[3], ownFactors[4]); }
        internal void LendStats(float health, float strength, float regen, float speed, float armor)
        {
            Factors[0] = Mathf.Clamp(health, 0.05f, 1000f);
            Factors[1] = Mathf.Clamp(strength, 0f, 10f);
            Factors[2] = Mathf.Clamp(regen, 0f, 1000f);
            Factors[3] = Mathf.Clamp(speed, 0.1f, 5f);
            Factors[4] = Mathf.Clamp(armor, 0.05f, 1000f);
            Apply();
        }

        /// <summary>Writes every number anew from the originals. Health keeps its share of the full amount.</summary>
        private void Apply()
        {
            float strength = Factors[1], regen = Factors[2], armor = Factors[4];
            LimbBehaviour[] limbs = person.Limbs;
            for (int i = 0; i < limbs.Length; i++)
            {
                LimbBehaviour l = limbs[i];
                if (!l) continue;
                float share = kept != null ? kept[i] : l.InitialHealth > 0f ? Mathf.Clamp01(l.Health / l.InitialHealth) : 1f;
                float full = Mathf.Max(0.01f, O(i, Full) * Factors[0]);
                if (safe) full += Extra;
                l.InitialHealth = full;
                l.Health = safe && share > 0f ? full : full * share;

                // a limb that is being cut off has lost both; giving them back would glue it on again
                bool cut = l.HasJoint && l.BreakingThreshold <= 0f;
                if (!cut) l.BreakingThreshold = safe ? float.PositiveInfinity : O(i, Breaking) * Mathf.Max(1f, armor);
                // The body's own 0.1 points per second cannot be noticed, so more than normal also means a share of the full health.
                if (!cut && !l.IsDismembered) l.RegenerationSpeed = O(i, Regen) * regen + Mathf.Max(0f, regen - 1f) * 0.01f * O(i, Full) * Factors[0];
                l.BaseStrength = O(i, Strength) * strength;
                // grows with the muscles by itself; beyond about twice the normal force people bounce off the ground
                l.FakeUprightForce = strength > 1.9f ? O(i, Upright) * 1.9f / strength : O(i, Upright);
                l.ShotDamageMultiplier = O(i, Shot) / armor;
                l.ImpactDamageMultiplier = O(i, Impact) / armor;
                l.ImpactPainMultiplier = O(i, Pain) / armor;
                l.Vitality = O(i, Vital) / armor;
                l.ImmuneToDamage = safe || O(i, Immune) > 0f;
                CirculationBehaviour c = l.CirculationBehaviour;
                if (c) { c.BloodRegenerationPerSecond = O(i, Blood) * Mathf.Max(1f, regen); c.ImmuneToDamage = safe || O(i, BloodImmune) > 0f; }
                PhysicalBehaviour b = l.PhysicalBehaviour;
                if (!b) continue;
                b.Disintegratable = !safe && O(i, CanVanish) > 0f;
                b.ForceNoCharge = safe || O(i, NoCharge) > 0f;
                b.FlammabilityAddition = safe ? -100f : O(i, Flammable);
                if (safe && b.OnFire) b.Extinguish();
            }
            person.GlobalRigidityMultiplier = Rigidity * Factors[3];
            RagdollPose walk;
            if (person.LinkedPoses != null && person.LinkedPoses.TryGetValue(PoseState.Walking, out walk) && walk != null)
            {
                if (walkSpeed <= 0f) walkSpeed = walk.AnimationSpeedMultiplier;
                walk.AnimationSpeedMultiplier = walkSpeed * Factors[3];
            }
        }
        private float walkSpeed;

        /// <summary>0 = end, below 0 = until ended.</summary>
        internal void Guard(float seconds)
        {
            guardUntil = seconds < 0f ? float.PositiveInfinity : seconds == 0f ? 0f : Time.time + seconds;
            if (seconds == 0f) dashSafeUntil = 0f;
            CheckSafe();
        }
        private void CheckSafe()
        {
            float now = Time.time;
            bool want = (guardUntil > now || dashSafeUntil > now || dash != null) && person.IsAlive();
            if (want == safe) return;
            if (want)
            {
                LimbBehaviour[] limbs = person.Limbs;
                var shares = new float[limbs.Length];
                for (int i = 0; i < limbs.Length; i++) if (limbs[i] && limbs[i].InitialHealth > 0f) shares[i] = Mathf.Clamp01(limbs[i].Health / limbs[i].InitialHealth);
                kept = shares;
                mind = person.Consciousness;
                safe = true;
                Apply();
                TopUp();
                return;
            }
            safe = false;
            Apply();
            kept = null;
        }

        /// <summary>Direct damage, drowning, bleeding and heat do not ask whether somebody is immune, so the body is filled up again every step.</summary>
        private void TopUp()
        {
            person.Braindead = false;
            person.OxygenLevel = 1f; person.PainLevel = 0f; person.ShockLevel = 0f;
            if (!Stunned) { mind = Mathf.Max(mind, person.Consciousness); person.Consciousness = mind; }
            LimbBehaviour[] limbs = person.Limbs;
            for (int i = 0; i < limbs.Length; i++)
            {
                LimbBehaviour l = limbs[i];
                if (!Anatomy.Usable(l) || kept[i] <= 0f) continue;
                l.Health = l.InitialHealth;
                l.Numbness = 0f;
                l.LungsPunctured = false;               // hurts anew every frame
                CirculationBehaviour c = l.CirculationBehaviour;
                c.InternalBleedingIntensity = 0f;
                c.IsPump = c.WasInitiallyPumping;
                if (c.BleedingRate > 0f && c.TotalLiquidAmount < 0.5f) c.HealBleeding();
                PhysicalBehaviour b = l.PhysicalBehaviour;
                if (b.Temperature > 60f) b.Temperature = l.BodyTemperature;
                if (b.OnFire) b.Extinguish();
            }
        }

        /// <summary>0..1, also while guard() fills everything up.</summary>
        internal static float HealthOf(PersonBehaviour p)
        {
            BodyState s = Find(p);
            return Share(p.Limbs, s && s.safe ? s.kept : null);
        }
        private static float Share(LimbBehaviour[] limbs, float[] kept)
        {
            float sum = 0f;
            for (int i = 0; i < limbs.Length; i++)
                if (Anatomy.Usable(limbs[i])) sum += kept != null ? kept[i] : Mathf.Clamp01(limbs[i].Health / Mathf.Max(0.01f, limbs[i].InitialHealth));
            return limbs.Length > 0 ? sum / limbs.Length : 0f;
        }

        // ------------------------------------------------------------------ healing

        private bool Whole { get { LimbBehaviour brain = anatomy.Brain, chest = anatomy[Anatomy.Chest]; anatomy.Changed(); return Anatomy.Usable(brain) && anatomy.Body.Contains(brain) && (!anatomy.Human || chest); } }

        /// <summary>Everything, and back to life if head and chest still belong together.</summary>
        internal void HealAll()
        {
            if (!person.IsAlive() && !Whole) return;
            PersonBehaviour p = person;
            p.Braindead = false; p.BrainDamaged = false; p.BrainDamagedTime = 0f; p.SeizureTime = 0f;
            p.PainLevel = 0f; p.ShockLevel = 0f; p.OxygenLevel = 1f; p.AdrenalineLevel = 1f;
            if (!Stunned) p.Consciousness = 1f;
            anatomy.Changed();
            List<LimbBehaviour> body = anatomy.Body;
            for (int i = 0; i < body.Count; i++) HealLimb(body[i]);
        }

        internal void HealLimb(LimbBehaviour l)
        {
            if (!Anatomy.Usable(l)) return;
            int k = Array.IndexOf(person.Limbs, l);
            PhysicalBehaviour b = l.PhysicalBehaviour;
            CirculationBehaviour c = l.CirculationBehaviour;
            SkinMaterialHandler s = l.SkinMaterialHandler;
            if (b.OnFire) b.Extinguish();
            b.BurnIntensity = 0f; b.Charge = 0f; b.BurnProgress = 0f;
            l.InternalTemperature = l.BodyTemperature; b.Temperature = l.BodyTemperature;
            l.Frozen = false; l.LungsPunctured = false; l.Numbness = 0f; l.BruiseCount = 0;
            bool cut = l.HasJoint && l.BreakingThreshold <= 0f && k >= 0;       // a cut that has not gone through yet
            if (cut) l.BreakingThreshold = O(k, Breaking);
            if (LimbBehaviourManager.Limbs.Contains(l)) l.HealBone();       // before Start the limb does not know its joint's limits yet and would stay stiff
            l.Health = l.InitialHealth;
            if (kept != null && k >= 0) kept[k] = 1f;
            c.HealBleeding();
            c.InternalBleedingIntensity = 0f;
            if (!c.NewlySpawned) { c.ClearLiquid(); c.AddLiquid(l.GetOriginalBloodType(), 1f); }        // poisons go too; before Start it fills itself
            c.IsPump = c.WasInitiallyPumping; c.BloodFlow = 1f;
            c.GunshotWoundCount = 0; c.StabWoundCount = 0;
            s.currentDamagePointCount = 0;              // the game's own function forgets this one
            s.ClearAllDamage();
            b.ClearAllDecals();
            if (cut) Apply();
        }

        internal void HealSome(float amount)
        {
            if (!person.IsAlive()) return;
            float share = amount / 100f;
            List<LimbBehaviour> body = anatomy.Body;
            for (int i = 0; i < body.Count; i++)
            {
                LimbBehaviour l = body[i];
                int k = Array.IndexOf(person.Limbs, l);
                if (kept != null && k >= 0) kept[k] = Mathf.Min(1f, kept[k] + share);
                l.Health = Mathf.Max(l.Health, Mathf.Min(l.InitialHealth, l.Health + l.InitialHealth * share));
                CirculationBehaviour c = l.CirculationBehaviour;
                if (amount >= 50f) c.HealBleeding(); else c.BleedingRate *= 1f - share;
            }
            person.PainLevel = Mathf.Max(0f, person.PainLevel - share);
            person.ShockLevel = Mathf.Max(0f, person.ShockLevel - share);
        }

        internal void Kill()
        {
            DropDash();                                 // first this: it still protects for a moment
            guardUntil = dashSafeUntil = 0f;
            CheckSafe();
            Combat.Die(person);
        }

        // ------------------------------------------------------------------ mind

        internal bool Stunned { get { return stunUntil > Time.time; } }
        internal void Stun(float seconds)
        {
            if (seconds <= 0f) { if (Stunned) Wake(); return; }
            stunUntil = Mathf.Max(stunUntil, Time.time + seconds);
            Faint();
        }
        private void Faint() { person.Consciousness = Mathf.Min(person.Consciousness, 0.05f); person.AdrenalineLevel = 0f; }
        internal void Wake()
        {
            stunUntil = 0f;
            if (!person.IsAlive()) return;
            person.Consciousness = 1f; person.ShockLevel = 0f; person.PainLevel = 0f;
            foreach (LimbBehaviour l in person.Limbs) if (l) l.Numbness = 0f;
        }

        // ------------------------------------------------------------------ poses

        /// <summary>name null = no pose. seconds below 0 = until another one; a pose with an end is laid over one without.</summary>
        internal void Pose(string name, float seconds)
        {
            timed = null;
            if (name == null || seconds < 0f) steady = name;
            else if (seconds > 0f) { timed = name; timedUntil = Time.time + seconds; }
            HoldPose();
        }
        internal void Aim(Vector2 at, float seconds)
        {
            aimAt = at;
            Pose(Poses.Targeted, seconds);
            FollowTarget();
        }
        private void FollowTarget()
        {
            RagdollPose pose;
            if (Posing && poses != null && poses.TryGetValue(Poses.Targeted, out pose) && pose != null) Poses.Point(anatomy, pose, aimAt);
        }

        private void HoldPose()
        {
            if (timed != null && Time.time >= timedUntil) timed = null;
            string want = timed ?? steady ?? (Floating ? "fly" : null);
            if (want == null || !person.IsAlive()) { if (Posing) { Posing = false; EndOverride(); } return; }
            if (poses == null) poses = new Dictionary<string, RagdollPose>();
            RagdollPose pose;
            if (!poses.TryGetValue(want, out pose)) poses[want] = pose = Poses.Make(anatomy, want);
            if (pose == null) return;
            int i = person.Poses.IndexOf(pose);
            if (i < 0) { i = person.Poses.Count; person.Poses.Add(pose); }
            person.OverridePoseIndex = i;
            Posing = true;
        }
        private void EndOverride() { person.OverridePoseIndex = -1; person.DesiredWalkingDirection = 0f; }      // or it would walk off for half a second

        // ------------------------------------------------------------------ facing

        internal int Facing { get { return pendingFace != 0 ? pendingFace : Anatomy.Left(person) ? -1 : 1; } }
        internal void Face(int side)
        {
            pendingFace = side == (Anatomy.Left(person) ? -1 : 1) ? 0 : side;
            TurnRound();
        }
        /// <summary>Has every limb gone through its Start? Before that the game would mirror the joints a second time.</summary>
        internal bool Settled { get { return person.AverageHealth != 0f; } }
        private void TurnRound()
        {
            if (pendingFace == 0 || !Settled) return;
            pendingFace = 0;
            Carrier.Flip(anatomy);
        }

        // ------------------------------------------------------------------ floating

        internal void Float(bool on)
        {
            floatWhenReady = on && !Settled;            // before that the limbs would take "no weight" for their normal state
            if (floatWhenReady || on == Floating || on && !person.IsAlive()) return;
            LimbBehaviour[] limbs = person.Limbs;
            for (int i = 0; i < limbs.Length; i++)
            {
                if (!Anatomy.Usable(limbs[i])) continue;
                Rigidbody2D rb = limbs[i].PhysicalBehaviour.rigidbody;
                if (on) { Originals[i * Columns + Gravity] = rb.gravityScale; rb.gravityScale = 0f; }
                else rb.gravityScale = O(i, Gravity);
            }
            Floating = on;
            if (!on) { Ground(0); Ground(1); }
            HoldPose();
        }
        private bool floatWhenReady;
        private void Ground(int i)
        {
            if (Reach.Alive(weightless[i])) weightless[i].rigidbody.gravityScale = weights[i];
            weightless[i] = null;
        }
        private void Hover()
        {
            for (int i = 0; i < 2; i++)
            {
                PhysicalBehaviour b = anatomy.Held(i + 1);
                if (b == weightless[i]) continue;
                Ground(i);
                if (!b || b == weightless[1 - i]) continue;
                weightless[i] = b; weights[i] = b.rigidbody.gravityScale;
                b.rigidbody.gravityScale = 0f;
            }
            LimbBehaviour[] limbs = person.Limbs;
            for (int i = 0; i < limbs.Length; i++)          // what has been cut off falls down
            {
                if (!Anatomy.Usable(limbs[i]) || anatomy.Body.Contains(limbs[i])) continue;
                Rigidbody2D rb = limbs[i].PhysicalBehaviour.rigidbody;
                if (rb.gravityScale == 0f) rb.gravityScale = O(i, Gravity);
            }
            Steady(dash == null ? 0.97f : 1f);
        }
        private void Steady(float damping)
        {
            List<LimbBehaviour> body = anatomy.Body;
            for (int i = 0; i < body.Count; i++)
            {
                Rigidbody2D rb = body[i].PhysicalBehaviour.rigidbody;
                if (rb.bodyType != RigidbodyType2D.Dynamic) continue;
                if (damping < 1f) rb.velocity *= damping;
                if (body[i].RoughClassification == LimbBehaviour.BodyPart.Torso)
                    rb.angularVelocity = Mathf.Lerp(rb.angularVelocity, Mathf.Clamp(Mathf.DeltaAngle(rb.rotation, 0f) * 8f, -500f, 500f), 0.35f);
            }
        }

        // ------------------------------------------------------------------ dash

        private sealed class Dash
        {
            public ModHost Host;
            public Vector2 Target, Direction, Last;
            public float Speed, Until;
            public int Stuck;
            public DynValue Hit, Done;
            public Filter Own;
            public readonly HashSet<Transform> Met = new HashSet<Transform>();
            public readonly List<KeyValuePair<GameObject, int>> Layers = new List<KeyValuePair<GameObject, int>>();
        }
        private Dash dash;
        private const int GhostLayer = 10;              // "Debris" touches nothing but walls and ground

        internal void StartDash(ModHost host, Vector2 target, float speed, DynValue hit, DynValue done, bool ghost)
        {
            DropDash();
            LimbBehaviour core = anatomy.Core;
            if (!core || !person.IsAlive()) return;
            float size = Mathf.Abs(person.transform.localScale.y);
            Vector2 from = core.transform.position, way = target - from;
            RaycastHit2D wall;
            if (way.sqrMagnitude > 0.0001f && Reach.Wall(from, way.normalized, way.magnitude + 0.3f * size, out wall))
                target = from + way.normalized * Mathf.Max(0f, wall.distance - 0.35f * size);
            if (Reach.Wall(target, Vector2.down, 1.65f * size, out wall)) target.y = wall.point.y + 1.65f * size;       // room for the legs, or the feet burn on the ground
            way = target - from;
            var d = new Dash
            {
                Host = host, Target = target, Direction = way.sqrMagnitude > 0.0001f ? way.normalized : Vector2.right * Facing, Last = from, Speed = speed,
                Until = Time.time + way.magnitude / speed * 1.5f + 0.25f, Hit = hit, Done = done, Own = new Filter(person)
            };
            dash = d;
            if (ghost)
            {
                foreach (LimbBehaviour l in anatomy.Body) Lift(d, l.gameObject);
                for (int n = 1; n <= 2; n++)
                {
                    PhysicalBehaviour b = anatomy.Held(n);
                    if (b) foreach (Collider2D c in b.transform.root.GetComponentsInChildren<Collider2D>()) Lift(d, c.gameObject);
                }
            }
            CheckSafe();
        }
        private static void Lift(Dash d, GameObject go)
        {
            if (go.layer == GhostLayer) return;
            d.Layers.Add(new KeyValuePair<GameObject, int>(go, go.layer));
            go.layer = GhostLayer;
        }
        /// <summary>Ends it without telling the mod: another one begins, or the person is gone.</summary>
        private void DropDash()
        {
            Dash d = dash;
            if (d == null) return;
            dash = null;
            foreach (KeyValuePair<GameObject, int> x in d.Layers) if (x.Key) x.Key.layer = x.Value;
            dashSafeUntil = Time.time + 0.25f;
        }
        private void EndDash(float speedLeft)
        {
            Dash d = dash;
            DropDash();
            if (Reach.Alive(anatomy.Core ? anatomy.Core.PhysicalBehaviour : null)) Carrier.SetVelocity(anatomy, d.Direction * speedLeft);
            if (d.Done != null) d.Host.Call(d.Done);
        }

        private void Rush(float dt)
        {
            Dash d = dash;
            LimbBehaviour core = anatomy.Core;
            if (!core || !person.IsAlive() || d.Host.IsStopped) { EndDash(0f); return; }
            Vector2 at = core.transform.position, to = d.Target - at;
            float left = to.magnitude, step = d.Speed * dt;
            if (Vector2.Dot(at - d.Last, d.Direction) < step * 0.2f) d.Stuck++; else d.Stuck = 0;
            d.Last = at;
            if (left <= step * 1.1f || Vector2.Dot(to, d.Direction) <= 0f) { EndDash(Mathf.Min(d.Speed * 0.15f, 3f)); return; }
            if (Time.time >= d.Until || d.Stuck > 6) { EndDash(0f); return; }
            Carrier.SetVelocity(anatomy, to / left * d.Speed);
            Steady(1f);

            if (d.Hit == null) return;
            float size = Mathf.Abs(person.transform.localScale.y);
            Vector2 move = d.Direction * step;
            var found = Reach.Take();
            try
            {
                d.Own.Refresh();
                Reach.Box(at + move * 0.5f + Vector2.down * (0.3f * size), new Vector2(0.7f * size + Mathf.Abs(move.x), 1.7f * size + Mathf.Abs(move.y)), d.Own, found);
                Reach.Sort(found, at);
                for (int i = 0; i < found.Count; i++)
                {
                    PhysicalBehaviour b = found[i];
                    if (!Reach.Alive(b) || !d.Met.Add(b.transform.root)) continue;
                    Vector2 p = b.GetClosestPointTo(at);
                    d.Host.Call(d.Hit, World.Table(d.Host, new Touch { Point = p, Normal = -d.Direction, Thing = b, Distance = Vector2.Distance(at, p) }));
                    if (dash != d || !this || !person) return;      // the mod did something else with the person
                }
            }
            finally { Reach.Return(found); }
        }

        // ------------------------------------------------------------------ things that are put into a hand

        private sealed class Parcel { public PhysicalBehaviour Item; public int Frame; public Collider2D[] Its, Ours; }
        private readonly Parcel[] parcels = new Parcel[2];

        internal PhysicalBehaviour Gift(int n) { return parcels[n - 1] != null && Reach.Alive(parcels[n - 1].Item) ? parcels[n - 1].Item : null; }

        /// <summary>The hand collects what it must not collide with in its Start, and the item needs its own, so both get a frame first.</summary>
        internal void Give(PhysicalBehaviour item, int n)
        {
            FinishGift(n - 1, false);
            var p = new Parcel { Item = item, Frame = Time.frameCount, Its = item.transform.root.GetComponentsInChildren<Collider2D>(), Ours = GetComponentsInChildren<Collider2D>() };
            parcels[n - 1] = p;
            Touching(p, false);
        }
        private static void Touching(Parcel p, bool on)
        {
            foreach (Collider2D a in p.Its) foreach (Collider2D b in p.Ours) IgnoreCollisionStackController.IgnoreCollisionSubstituteMethod(a, b, !on);
        }
        private void Gifts()
        {
            for (int i = 0; i < 2; i++)
            {
                Parcel p = parcels[i];
                if (p == null) continue;
                if (!Reach.Alive(p.Item) || !Global.main) { parcels[i] = null; continue; }
                p.Item.transform.position = Bodies.Hand(person, i + 1);
                p.Item.rigidbody.velocity = Vector2.zero;
                if (Time.frameCount > p.Frame && Settled && Global.main.PhysicalObjectsInWorldByTransform.ContainsKey(p.Item.transform)) FinishGift(i, true);
            }
        }
        private void FinishGift(int i, bool attach)
        {
            Parcel p = parcels[i];
            parcels[i] = null;
            if (p == null) return;
            if (attach && Reach.Alive(p.Item)) Carrier.PutInHand(anatomy, i + 1, p.Item);      // first this, which asks for the same peace again
            Touching(p, true);
        }

        // ------------------------------------------------------------------ looks

        internal static bool SkinFits(PersonBehaviour p, Texture2D t, float scale, out string needed)
        {
            needed = null;
            BodyState s = Of(p);
            s.Remember();
            for (int i = 0; i < s.pictures.Length; i++)
            {
                Sprite o = s.pictures[i];
                if (!o) continue;
                Rect r = o.rect;
                if (r.xMax * scale <= t.width + 0.01f && r.yMax * scale <= t.height + 0.01f) continue;
                needed = Mathf.RoundToInt(o.texture.width * scale) + " x " + Mathf.RoundToInt(o.texture.height * scale);
                return false;
            }
            return true;
        }
        internal void OwnSkin(Texture2D t, float scale) { ownSkin = t; ownScale = scale; lentSkin = null; Dress(); }
        internal void LendSkin(Texture2D t, float scale) { lentSkin = t; lentScale = scale; Dress(); }

        private void Remember()
        {
            if (pictures != null) return;
            pictures = new Sprite[person.Limbs.Length];
            for (int i = 0; i < pictures.Length; i++)
            {
                LimbBehaviour l = person.Limbs[i];
                if (l && l.SkinMaterialHandler && l.SkinMaterialHandler.renderer) pictures[i] = l.SkinMaterialHandler.renderer.sprite;
            }
        }
        /// <summary>Always starts from the first pictures: the game's function multiplies the size of the picture that is there.</summary>
        private void Dress()
        {
            Remember();
            Texture2D t = lentSkin ? lentSkin : ownSkin;
            float scale = lentSkin ? lentScale : ownScale;
            if (t && !LimbSpriteCache.Instance) return;
            for (int i = 0; i < pictures.Length; i++)
            {
                LimbBehaviour l = person.Limbs[i];
                Sprite o = pictures[i];
                if (!l || !o || !l.SkinMaterialHandler || !l.SkinMaterialHandler.renderer) continue;
                LimbSpriteCache.LimbSprites set = t ? LimbSpriteCache.Instance.LoadFor(o, t, null, null, scale) : new LimbSpriteCache.LimbSprites(o, null, null);
                l.SkinMaterialHandler.renderer.sprite = set.Skin;
                ShatteredObjectSpriteInitialiser pieces;
                if (l.TryGetComponent(out pieces)) pieces.UpdateSprites(in set);
                if (l.PhysicalBehaviour && l.PhysicalBehaviour.selectionOutlineObject) l.PhysicalBehaviour.RefreshOutline();
            }
        }

        internal void Tint(Color c) { tint = c; tinted = c != Color.white; foreach (LimbBehaviour l in person.Limbs) if (l) l.Color = c; ShowOverlays(); }
        internal void Hide(bool on)
        {
            hidden = on;
            foreach (LimbBehaviour l in person.Limbs)
                if (l && l.SkinMaterialHandler && l.SkinMaterialHandler.renderer && !l.PhysicalBehaviour.isDisintegrated) l.SkinMaterialHandler.renderer.enabled = !on;
            ShowOverlays();
        }
        /// <summary>Uses the glow of hot metal: the limb's shader draws it by itself, in the shape of the body.</summary>
        internal void Shine(Color c, float power)
        {
            glowing = power > 0f;
            LimbBehaviour[] limbs = person.Limbs;
            int id = ShaderProperties.Get("_GlowColour");
            for (int i = 0; i < limbs.Length; i++)
            {
                SkinMaterialHandler s = limbs[i] ? limbs[i].SkinMaterialHandler : null;
                if (!s || !s.renderer) continue;
                s.ShouldGlowWhenHot = glowing || O(i, Glows) > 0f;
                s.MaxGlowTemperature = glowing ? 45 : (int)O(i, GlowMax);       // body temperature then counts as two thirds
                Material m = s.renderer.material;
                if (m.HasProperty(id)) m.SetColor(id, glowing ? new Color(c.r * power, c.g * power, c.b * power, 1f) : Color.white);
            }
        }

        internal void Wear(ModHost h, string slot, OverlaySpec spec)
        {
            for (int i = overlays.Count - 1; i >= 0; i--)
                if (overlays[i].Host == h && overlays[i].Slot == slot) { overlays[i].Remove(); overlays.RemoveAt(i); }
            if (spec == null) return;
            LimbBehaviour l = anatomy.Find(spec.Limb);
            if (!l || !l.SkinMaterialHandler || !l.SkinMaterialHandler.renderer) return;
            if (overlays.Count >= 24) throw new ScriptRuntimeException("overlay: at most 24 on one person");
            var o = new Overlay(h, slot, spec, l);
            o.Show(tint, hidden);
            overlays.Add(o);
        }
        private void ShowOverlays() { foreach (Overlay o in overlays) o.Show(tint, hidden); }

        // ------------------------------------------------------------------ the end of a mod

        /// <summary>A mod stops: takes back what it did to anybody.</summary>
        internal static void Release(ModHost host)
        {
            some.Clear();
            foreach (BodyState s in all.Values) if (s && s.person) some.Add(s);
            foreach (BodyState s in some)
            {
                try
                {
                    for (int i = s.overlays.Count - 1; i >= 0; i--) if (s.overlays[i].Host == host) { s.overlays[i].Remove(); s.overlays.RemoveAt(i); }
                    if (s.by == host) s.EndTemporary();
                    if (s.by == null && s.Plain) s.Forget();
                }
                catch (Exception e) { LogFile.Problem("undoing changes of a person", e); }
            }
            some.Clear();
        }
        private void EndTemporary()
        {
            by = null;
            guardUntil = 0f;
            DropDash();
            dashSafeUntil = 0f;
            CheckSafe();
            if (Stunned) Wake();
            Float(false);
            Pose(null, -1f);
            FinishGift(0, true); FinishGift(1, true);
            if (hidden) Hide(false);
            if (tinted) Tint(Color.white);
            if (glowing) Shine(Color.white, 0f);
            if (lentSkin) { lentSkin = null; Dress(); }
            OwnStats();
        }
        private bool Plain
        {
            get
            {
                foreach (float f in ownFactors) if (f != 1f) return false;
                return !ownSkin && overlays.Count == 0;
            }
        }
        /// <summary>Back to the ordinary body, and the component goes away.</summary>
        internal void Forget()
        {
            EndTemporary();
            OwnStats(1f, 1f, 1f, 1f, 1f);
            if (ownSkin) { ownSkin = null; Dress(); }
            foreach (Overlay o in overlays) o.Remove();
            overlays.Clear();
            if (poses != null) foreach (RagdollPose pose in poses.Values) Poses.Remove(person, pose);
            all.Remove(person);
            Destroy(this);
        }

        /// <summary>Nothing left to remember. It then goes away by itself, so that ordinary people are saved as ordinary people.</summary>
        private bool Idle
        {
            get
            {
                if (safe || dash != null || Stunned || Floating || floatWhenReady || Posing || steady != null || timed != null || pendingFace != 0) return false;
                if (parcels[0] != null || parcels[1] != null || hidden || tinted || glowing || lentSkin || !Plain) return false;
                foreach (float f in Factors) if (f != 1f) return false;
                return true;
            }
        }
        private float nextLook;

        // ------------------------------------------------------------------ every frame

        private void Update()
        {
            try
            {
                if (!begun || !person) return;
                TurnRound();
                if (floatWhenReady && Settled) Float(true);
                if (parcels[0] != null || parcels[1] != null) Gifts();
                if (steady != null || timed != null || Posing || Floating) HoldPose();
                for (int i = 0; i < overlays.Count; i++) overlays[i].Sway(Time.deltaTime);
            }
            catch (Exception e) { LogFile.Problem("a person", e); }
        }

        private void FixedUpdate()
        {
            try
            {
                if (!begun || !person) return;
                if (stunUntil > 0f)
                {
                    if (Stunned) Faint();
                    else { stunUntil = 0f; if (person.IsAlive()) person.Consciousness = Mathf.Max(person.Consciousness, 0.9f); }
                }
                CheckSafe();
                if (safe) TopUp();
                if (timed == Poses.Targeted || timed == null && steady == Poses.Targeted) FollowTarget();
                if (Floating) { if (person.IsAlive()) Hover(); else Float(false); }
                if (dash != null) Rush(Time.fixedDeltaTime);
                else if (Time.time > nextLook)
                {
                    if (nextLook > 0f && Idle) Forget();
                    nextLook = Time.time + 5f;
                }
            }
            catch (Exception e) { LogFile.Problem("a person", e); }
        }
    }
}
