using System.Collections.Generic;
using System.Linq;
using EFT;
using PLATE.Client.Ballistics;
using Xunit;

namespace PLATE.Tests
{
    /// <summary>
    /// The decision the zones of one hit make (docs/MODEL.md, "Hitbox anatomy",
    /// "Organs"), on hand-built zone results: what kills, what multiplies, what bleeds,
    /// what is decided once per shot, and what makes a hit too grave to lag. The rules
    /// moved here from the patch unchanged; these pin them down.
    /// </summary>
    public class CriticalZoneDecisionTests
    {
        /// <summary>A shot's memory with a fixed draw for every roll.</summary>
        private sealed class Memory : IZoneMemory
        {
            private readonly bool[] _touch = new bool[OrganZones.Count * 2];
            private readonly bool[] _through = new bool[OrganZones.Count * 2];
            private readonly bool[] _lethal = new bool[OrganZones.Count * 2];
            private readonly float[] _bleed = new float[OrganZones.Count * 2];
            private readonly bool[] _drawn = new bool[OrganZones.Count * 2];
            private readonly float _roll;

            public Memory(float roll = 0.99f)
            {
                _roll = roll;
            }

            private static bool First(bool[] a, int i)
            {
                if (i <= 0 || i >= a.Length || a[i])
                {
                    return false;
                }

                a[i] = true;
                return true;
            }

            public bool FirstTouch(int zone) => First(_touch, zone);

            public bool FirstThrough(int zone) => First(_through, zone);

            public bool FirstLethal(int zone) => First(_lethal, zone);

            public float RollFor(int zone, out bool fresh)
            {
                fresh = !_drawn[zone];
                _drawn[zone] = true;
                return _roll;
            }

            public float BleedTopUp(int zone, float mlSec)
            {
                if (mlSec <= _bleed[zone])
                {
                    return 0f;
                }

                var extra = mlSec - _bleed[zone];
                _bleed[zone] = mlSec;
                return extra;
            }
        }

        private static OrganZones.Tuning Tuning() => new OrganZones.Tuning
        {
            TissueStrengthMPa = 1f,
            KHeart = 2.8f,
            KLiver = 1.8f,
            KSpine = 2.3f,
            KBrain = 3.0f,
            KSpleen = 1.8f,
            BrainLethalMm = 20f,
            ArrestChance = 0.15f,
            AvulsionChance = 0.35f,
            LiverRadiusMm = 70f,
            SpleenRadiusMm = 60f,
            VelocityCenter = 600f,
            VelocityWidth = 80f,
        };

        private static CriticalZoneDecision.Options Options(EBodyPart pool = EBodyPart.Stomach,
            bool crits = true, bool blood = true, float velocity = 900f,
            bool paralysis = true) => new CriticalZoneDecision.Options
        {
            CritsOn = crits,
            BloodOn = blood,
            ParalysisOn = paralysis,
            Pool = pool,
            Velocity = velocity,
            OrganBleedMlSec = 80f,
            SpleenHilumMlSec = 17.5f,
            SpleenBleedShare = 0.15f,
            AortaBleedMlSec = 85f,
            ToEmptyMl = 2500f,
        };

        /// <summary>A zone the channel went through.</summary>
        private static OrganZones.Result Through(OrganZone kind, EBodyPart part,
            float multiplier = 1f, float tcRadius = 0f)
        {
            var lethal = kind == OrganZone.Heart || kind == OrganZone.Spine ||
                         kind == OrganZone.Brain || kind == OrganZone.Cord;
            return new OrganZones.Result
            {
                Kind = kind,
                Part = part,
                Where = "test",
                PathMm = 50f,
                NeedMm = kind == OrganZone.Femoral || kind == OrganZone.Aorta ? 0f : 20f,
                Through = true,
                Lethal = lethal,
                Cripples = kind == OrganZone.Lumbar,
                Multiplier = lethal ? 1f : multiplier,
                Involvement = 1f,
                TcRadiusMm = tcRadius,
            };
        }

        /// <summary>A zone only the cavity reached.</summary>
        private static OrganZones.Result Grazed(OrganZone kind, EBodyPart part, float overlap,
            float multiplier = 1f)
        {
            return new OrganZones.Result
            {
                Kind = kind,
                Part = part,
                Where = "test",
                Overlap = overlap,
                DistanceMm = 5f,
                TcRadiusMm = 40f,
                Multiplier = multiplier,
                Involvement = overlap,
            };
        }

        private static CriticalZoneDecision Decide(IZoneMemory memory,
            CriticalZoneDecision.Options options, params OrganZones.Result[] hits)
        {
            return CriticalZoneDecision.Decide(hits, memory, Tuning(), options);
        }

        [Fact]
        public void A_heart_run_through_kills_and_ends_the_walk()
        {
            var d = Decide(new Memory(), Options(EBodyPart.Chest),
                Through(OrganZone.Heart, EBodyPart.Chest),
                Through(OrganZone.Liver, EBodyPart.Stomach, 1.8f));

            Assert.True(d.Lethal);
            Assert.Equal(LethalCause.Geometry, d.Cause);
            Assert.Equal(OrganZone.Heart, d.LethalHit.Kind);
            Assert.Equal(OrganZone.Heart, d.Organ);
            Assert.True(d.NoLag);
            Assert.EndsWith(" -> LETHAL", d.Log[0]);
            // what lies behind a fatal wound changes nothing: the liver never opened
            Assert.Empty(d.Bleeds);
            Assert.Equal(1f, d.Multiplier);
        }

        [Fact]
        public void A_liver_run_through_bleeds_multiplies_and_does_not_kill()
        {
            var d = Decide(new Memory(), Options(EBodyPart.Stomach, velocity: 360f),
                Through(OrganZone.Liver, EBodyPart.Stomach, 1.8f, tcRadius: 20f));

            Assert.False(d.Lethal);
            Assert.Equal(1.8f, d.Multiplier, 3);
            Assert.Equal(OrganZone.Liver, d.MultiplierZone);
            Assert.Equal(OrganZone.Liver, d.Organ);
            var bleed = Assert.Single(d.Bleeds);
            Assert.Equal(80f, bleed.ExtraMlSec, 3);
            Assert.Equal(PLATE.Client.Blood.WoundClass.Parenchyma, bleed.Class);
            Assert.False(bleed.External);
            Assert.True(d.NoLag);
        }

        [Fact]
        public void A_multiplier_of_another_pool_is_reported_and_not_applied()
        {
            var d = Decide(new Memory(), Options(EBodyPart.Chest, velocity: 360f),
                Through(OrganZone.Liver, EBodyPart.Stomach, 1.8f, tcRadius: 20f));

            Assert.Equal(1f, d.Multiplier);
            Assert.Contains(d.Log, l => l.Contains("not applied"));
        }

        /// <summary>
        /// Colliders overlap: a channel along the neck's chord (the chest's pool) can already
        /// be inside the skull's brain core. The death is the head's — the decision says so
        /// — and the chest row does not get the brain: raid 2026-10-14 showed a chest at
        /// zero, a whole head and "brain" on the chest.
        /// </summary>
        [Fact]
        public void A_lethal_zone_of_another_part_kills_there_and_leaves_the_wound_its_own()
        {
            var d = Decide(new Memory(), Options(EBodyPart.Chest),
                Through(OrganZone.Brain, EBodyPart.Head));

            Assert.True(d.Lethal);
            Assert.True(d.LethalElsewhere);
            Assert.Equal(EBodyPart.Head, d.LethalHit.Part);
            Assert.Equal(OrganZone.None, d.Organ);

            var own = Decide(new Memory(), Options(EBodyPart.Head),
                Through(OrganZone.Brain, EBodyPart.Head));
            Assert.False(own.LethalElsewhere);
            Assert.Equal(OrganZone.Brain, own.Organ);
        }

        /// <summary>An organ of another part opened along this part's chord bleeds into its
        /// own pool, and is not this row's organ either.</summary>
        [Fact]
        public void An_organ_of_another_part_is_not_this_rows()
        {
            var d = Decide(new Memory(), Options(EBodyPart.Chest, velocity: 360f),
                Through(OrganZone.Liver, EBodyPart.Stomach, 1.8f, tcRadius: 20f));

            Assert.Equal(OrganZone.None, d.Organ);
            Assert.Equal(EBodyPart.Stomach, Assert.Single(d.Bleeds).Part);
        }

        [Fact]
        public void Liver_avulsion_kills_and_spleen_avulsion_bleeds_at_the_full_rate()
        {
            var liver = Decide(new Memory(roll: 0f), Options(),
                Through(OrganZone.Liver, EBodyPart.Stomach, 1.8f, tcRadius: 70f));
            Assert.True(liver.Lethal);
            Assert.Equal(LethalCause.Avulsion, liver.Cause);

            var spleen = Decide(new Memory(roll: 0f), Options(),
                Through(OrganZone.Spleen, EBodyPart.Stomach, 1.8f, tcRadius: 60f));
            Assert.False(spleen.Lethal);
            Assert.Equal(17.5f, Assert.Single(spleen.Bleeds).ExtraMlSec, 3);

            // not avulsed, the spleen bleeds at its share
            var held = Decide(new Memory(roll: 0.99f), Options(),
                Through(OrganZone.Spleen, EBodyPart.Stomach, 1.8f, tcRadius: 60f));
            Assert.Equal(17.5f * 0.15f, Assert.Single(held.Bleeds).ExtraMlSec, 3);
        }

        [Fact]
        public void A_rifle_cavity_beside_the_heart_can_stop_it()
        {
            var d = Decide(new Memory(roll: 0f), Options(EBodyPart.Chest, velocity: 900f),
                Grazed(OrganZone.Heart, EBodyPart.Chest, 0.5f, 1.9f));

            Assert.True(d.Lethal);
            Assert.Equal(LethalCause.Arrest, d.Cause);
            Assert.True(d.NoLag);

            var missed = Decide(new Memory(roll: 0.99f), Options(EBodyPart.Chest, velocity: 900f),
                Grazed(OrganZone.Heart, EBodyPart.Chest, 0.5f, 1.9f));
            Assert.False(missed.Lethal);
            Assert.Equal(1.9f, missed.Multiplier, 3);
            // a graze whose roll did not fire is nothing that cannot wait
            Assert.False(missed.NoLag);
        }

        /// <summary>
        /// The ledger shows an organ the channel struck apart from one only the temporary
        /// cavity reached: a run through, a geometric death and an opened vessel are direct;
        /// a multiplier by overlap and an arrest beside the heart are not.
        /// </summary>
        [Fact]
        public void An_organ_is_direct_only_when_the_channel_struck_it()
        {
            var through = Decide(new Memory(), Options(EBodyPart.Stomach, velocity: 360f),
                Through(OrganZone.Liver, EBodyPart.Stomach, 1.8f, tcRadius: 20f));
            Assert.Equal(OrganZone.Liver, through.Organ);
            Assert.True(through.OrganDirect);

            var heart = Decide(new Memory(), Options(EBodyPart.Chest), Through(OrganZone.Heart, EBodyPart.Chest));
            Assert.True(heart.OrganDirect);

            var grazed = Decide(new Memory(roll: 0.99f), Options(EBodyPart.Chest, velocity: 900f),
                Grazed(OrganZone.Heart, EBodyPart.Chest, 0.5f, 1.9f));
            Assert.Equal(OrganZone.Heart, grazed.Organ);
            Assert.False(grazed.OrganDirect);

            var arrest = Decide(new Memory(roll: 0f), Options(EBodyPart.Chest, velocity: 900f),
                Grazed(OrganZone.Heart, EBodyPart.Chest, 0.5f, 1.9f));
            Assert.Equal(LethalCause.Arrest, arrest.Cause);
            Assert.Equal(OrganZone.Heart, arrest.Organ);
            Assert.False(arrest.OrganDirect);

            var aorta = Decide(new Memory(), Options(EBodyPart.Chest), Through(OrganZone.Aorta, EBodyPart.Chest));
            Assert.True(aorta.OrganDirect);
        }

        /// <summary>
        /// The lumbar spine crossed: the legs are paralysed, once per shot, and nothing
        /// kills. There is no fracture to decide — the decision has no such answer at
        /// all, because the bone broken here is the spine, and a fracture comes only from
        /// a hit on a limb (BloodPatches' bone roll, which a torso hit never reaches).
        /// </summary>
        [Fact]
        public void The_lumbar_spine_paralyses_once_per_shot_and_never_kills()
        {
            var memory = new Memory();
            var first = Decide(memory, Options(), Through(OrganZone.Lumbar, EBodyPart.Stomach));
            Assert.False(first.Lethal);
            Assert.True(first.Paralyse);
            Assert.True(first.NoLag);
            Assert.Equal(1f, first.Multiplier, 3);
            Assert.Contains(first.Log, l => l.EndsWith("lumbar spine crossed: paralysed"));
            Assert.Empty(first.Bleeds);

            var again = Decide(memory, Options(), Through(OrganZone.Lumbar, EBodyPart.Stomach));
            Assert.False(again.Paralyse);

            Assert.Equal(0, typeof(CriticalZoneDecision).GetFields()
                .Count(f => f.Name.IndexOf("Fracture", System.StringComparison.OrdinalIgnoreCase) >= 0));
        }

        [Fact]
        public void With_paralysis_off_the_lumbar_spine_costs_the_wound_alone()
        {
            var d = Decide(new Memory(), Options(paralysis: false),
                Through(OrganZone.Lumbar, EBodyPart.Stomach));
            Assert.False(d.Paralyse);
            Assert.Equal(1f, d.Multiplier, 3);
            Assert.Contains(d.Log, l => l.EndsWith("paralysis off for this target"));
        }

        [Fact]
        public void A_channel_across_the_femoral_opens_it_once_and_a_cavity_does_not()
        {
            var memory = new Memory();
            var d = Decide(memory, Options(EBodyPart.RightLeg),
                Through(OrganZone.Femoral, EBodyPart.RightLeg));
            var bleed = Assert.Single(d.Bleeds);
            Assert.True(bleed.External);
            Assert.Equal(EBodyPart.RightLeg, bleed.Part);
            Assert.Equal(OrganZone.Femoral, d.Organ);
            Assert.False(d.Lethal);

            Assert.Empty(Decide(memory, Options(EBodyPart.RightLeg),
                Through(OrganZone.Femoral, EBodyPart.RightLeg)).Bleeds);

            Assert.Empty(Decide(new Memory(), Options(EBodyPart.RightLeg),
                Grazed(OrganZone.Femoral, EBodyPart.RightLeg, 0.8f)).Bleeds);

            // the artery is not the blood system's switch: it is the wound
            Assert.Single(Decide(new Memory(), Options(EBodyPart.RightLeg, blood: false),
                Through(OrganZone.Femoral, EBodyPart.RightLeg)).Bleeds);
        }

        [Fact]
        public void An_opened_aorta_bleeds_at_its_share_and_does_not_kill()
        {
            var d = Decide(new Memory(), Options(EBodyPart.Chest),
                Through(OrganZone.Aorta, EBodyPart.Chest));

            Assert.False(d.Lethal);
            Assert.Equal(1f, d.Multiplier);
            var bleed = Assert.Single(d.Bleeds);
            Assert.Equal(85f, bleed.ExtraMlSec, 3); // the cardiac output, not a share of the liver
            Assert.Equal(PLATE.Client.Blood.WoundClass.Vessel, bleed.Class);
            Assert.Equal(OrganZone.Aorta, d.Organ);
        }

        [Fact]
        public void One_organ_met_twice_by_one_shot_bleeds_at_the_larger_meeting()
        {
            var memory = new Memory();
            var graze = Decide(memory, Options(velocity: 360f),
                Grazed(OrganZone.Liver, EBodyPart.Stomach, 0.25f, 1.2f));
            Assert.Equal(20f, Assert.Single(graze.Bleeds).ExtraMlSec, 3);

            var through = Decide(memory, Options(velocity: 360f),
                Through(OrganZone.Liver, EBodyPart.Stomach, 1.8f, tcRadius: 20f));
            Assert.Equal(60f, Assert.Single(through.Bleeds).ExtraMlSec, 3);
        }

        [Fact]
        public void With_crits_off_nothing_kills_or_multiplies_and_organs_still_bleed()
        {
            var d = Decide(new Memory(roll: 0f), Options(EBodyPart.Chest, crits: false),
                Through(OrganZone.Heart, EBodyPart.Chest),
                Through(OrganZone.Liver, EBodyPart.Stomach, 1.8f, tcRadius: 70f));

            Assert.False(d.Lethal);
            Assert.Equal(1f, d.Multiplier);
            Assert.Equal(2, d.Bleeds.Count);
            Assert.All(d.Log.Where(l => l.StartsWith("  ZONE")),
                l => Assert.EndsWith("crits off for this target", l));
        }

        [Fact]
        public void Untouched_zones_say_nothing_and_decide_nothing()
        {
            var d = Decide(new Memory(), Options(),
                new OrganZones.Result { Kind = OrganZone.Heart, Part = EBodyPart.Chest, Where = "x" });

            Assert.Empty(d.Log);
            Assert.False(d.NoLag);
            Assert.Equal(OrganZone.None, d.Organ);
        }

        [Fact]
        public void Without_blood_an_organ_opens_no_internal_bleed()
        {
            var d = Decide(new Memory(), Options(blood: false, velocity: 360f),
                Through(OrganZone.Liver, EBodyPart.Stomach, 1.8f, tcRadius: 20f));
            Assert.Empty(d.Bleeds);
            Assert.Equal(1.8f, d.Multiplier, 3);
        }
    }
}
