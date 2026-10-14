using System;
using System.Linq;
using EFT;
using PLATE.Client.Ballistics;
using PLATE.Client.Blood;
using Xunit;

namespace PLATE.Tests
{
    /// <summary>
    /// Where the blood went, per body part, checked against what left the body.
    ///
    /// The per-part books are bookkeeping laid over the drain step, not part of it, so
    /// two things have to hold: they add up to the volume that was lost (nothing invented,
    /// nothing missing), and the step itself — the rate, the cap, the region tally the
    /// whole zone design is accepted against — comes out exactly as it did before they
    /// existed. The second is checked against the old formula written out here.
    /// </summary>
    public class BloodAccountingTests : IClassFixture<GameFixture>
    {
        private const float Mult = 1f;
        private const float Dt = 0.02f;

        private readonly GameFixture _game;

        public BloodAccountingTests(GameFixture game)
        {
            _game = game;
        }

        private bool Skip => !_game.Available;

        private static BloodState Full()
        {
            return new BloodState { Max = 5000f, Cur = 5000f };
        }

        private static void Internal(BloodState s, float mlSec, EBodyPart? part,
            EBodyPartColliderType? collider)
        {
            s.InternalBleeds.Add(new InternalBleed
            {
                Source = EInternalBleedSource.Babt,
                Part = part,
                Collider = collider,
                MlSec = mlSec,
            });
            s.InternalMlSec += mlSec;
        }

        private static float Lost(BloodState s)
        {
            return s.LostExternalMl.Sum() + s.LostInternalMl.Sum();
        }

        /// <summary>
        /// One frame as the tick runs it: external bleeds queued per part and region,
        /// the open internal ones, a cap.
        /// </summary>
        private static float Frame(BloodState s, float capMl, float[] regions)
        {
            // a thigh bleeds into the junction region, a calf into the limb one — both
            // are the left leg
            PlateBloodManager.QueueExternal(s, 3f, BleedRegion.Junction, EBodyPart.LeftLeg);
            PlateBloodManager.QueueExternal(s, 1.5f, BleedRegion.Limb, EBodyPart.LeftLeg);
            PlateBloodManager.QueueExternal(s, 2f, BleedRegion.Torso, EBodyPart.Chest);
            return PlateBloodManager.Drain(s, Mult, s.InternalMlSec * Mult, 1f, capMl, Dt,
                regions);
        }

        [Fact]
        public void What_the_parts_lost_is_what_the_body_lost()
        {
            if (Skip) return;

            var s = Full();
            Internal(s, 40f, EBodyPart.Chest, EBodyPartColliderType.RibcageUp);
            Internal(s, 20f, EBodyPart.Stomach, null);
            var regions = new float[4];

            for (var i = 0; i < 500; i++)
            {
                Frame(s, float.MaxValue, regions);
            }

            Assert.Equal(s.Max - s.Cur, Lost(s), 1);
            Assert.Equal(regions.Sum(), Lost(s), 1);
        }

        /// <summary>
        /// Under the cardiac-output cap every source is throttled by the same factor: the
        /// books still add up to the capped loss, not to what the wounds asked for.
        /// </summary>
        [Fact]
        public void Under_the_cap_the_parts_add_up_to_the_capped_loss()
        {
            if (Skip) return;

            var s = Full();
            Internal(s, 300f, EBodyPart.Stomach, null);
            var regions = new float[4];

            var applied = 0f;
            for (var i = 0; i < 200; i++)
            {
                applied += Frame(s, 1f, regions);
            }

            Assert.Equal(200f, applied, 2);
            Assert.Equal(s.Max - s.Cur, Lost(s), 1);
        }

        [Fact]
        public void A_thigh_and_a_calf_are_one_leg_and_two_regions()
        {
            if (Skip) return;

            var s = Full();
            var regions = new float[4];
            Frame(s, float.MaxValue, regions);

            var leg = (int)EBodyPart.LeftLeg;
            Assert.Equal(4.5f, s.LostExternalMl[leg], 4);
            Assert.Equal(2f, s.LostExternalMl[(int)EBodyPart.Chest], 4);
            Assert.Equal(3f, regions[(int)BleedRegion.Junction], 4);
            Assert.Equal(1.5f, regions[(int)BleedRegion.Limb], 4);
            Assert.All(s.PendingExternalByPart, ml => Assert.Equal(0f, ml));
            Assert.All(s.PendingExternalMl, ml => Assert.Equal(0f, ml));
        }

        [Fact]
        public void Internal_bleeding_is_booked_to_its_part_and_kept_apart_from_external()
        {
            if (Skip) return;

            var s = Full();
            Internal(s, 30f, EBodyPart.Chest, EBodyPartColliderType.RibcageLow);
            Internal(s, 10f, EBodyPart.Stomach, null);
            var regions = new float[4];
            PlateBloodManager.Drain(s, Mult, s.InternalMlSec, 1f, float.MaxValue, 1f, regions);

            Assert.Equal(30f, s.LostInternalMl[(int)EBodyPart.Chest], 3);
            Assert.Equal(10f, s.LostInternalMl[(int)EBodyPart.Stomach], 3);
            Assert.Equal(0f, s.LostExternalMl.Sum());
        }

        /// <summary>
        /// A source that could not name a part is not lost from the books: it lands in the
        /// unattributed slot, and the total still matches.
        /// </summary>
        [Fact]
        public void A_bleed_without_a_part_is_booked_as_unattributed()
        {
            if (Skip) return;

            var s = Full();
            Internal(s, 12f, null, EBodyPartColliderType.RibcageUp);
            var regions = new float[4];
            PlateBloodManager.Drain(s, Mult, s.InternalMlSec, 1f, float.MaxValue, 1f, regions);

            Assert.Equal(12f, s.LostInternalMl[(int)EBodyPart.Common], 3);
            Assert.Equal(s.Max - s.Cur, Lost(s), 3);
        }

        /// <summary>
        /// The diagnostics' audit at a death sets the books against the volume drop and
        /// prints the difference rather than judging it: regeneration or a transfusion
        /// move the volume without any part losing anything.
        /// </summary>
        [Fact]
        public void The_death_audit_sets_the_books_against_the_volume_drop()
        {
            var line = PLATE.Client.Overlay.LedgerDiagnostics.BloodAudit(
                new[] { 100f, 50f }, new[] { 0f, 25f }, 4800f, 5000f);

            Assert.Equal("4800/5000 ml; lost by part 175.0 (ext 150.0, int 25.0) vs volume " +
                         "drop 200.0, diff 25.0", line);
        }

        /// <summary>
        /// The step is bookkeeping-neutral: the volume, the rate and the region tally are
        /// what the formula gave before the per-part books were laid over it, to the bit.
        /// The old formula is written out here as the reference.
        /// </summary>
        [Fact]
        public void The_drain_and_the_region_tally_are_unchanged_to_the_bit()
        {
            if (Skip) return;

            foreach (var cap in new[] { float.MaxValue, 0.05f })
            {
                var s = Full();
                Internal(s, 25f, EBodyPart.Chest, EBodyPartColliderType.RibcageUp);
                Internal(s, 8f, EBodyPart.Stomach, null);
                var regions = new float[4];

                var cur = s.Cur;
                var reference = new float[4];
                for (var frame = 0; frame < 300; frame++)
                {
                    var selfLimit = (float)Math.Pow(cur / s.Max, 0.5);
                    var pending = new[] { 2f, 0f, 1.25f, 0f };
                    PlateBloodManager.QueueExternal(s, 2f, BleedRegion.Torso, EBodyPart.Chest);
                    PlateBloodManager.QueueExternal(s, 1.25f, BleedRegion.Limb,
                        EBodyPart.RightArm);
                    var applied = PlateBloodManager.Drain(s, Mult, s.InternalMlSec * Mult,
                        selfLimit, cap, Dt, regions);

                    // --- the formula as it stood ---
                    var external = 0f;
                    foreach (var ml in pending)
                    {
                        external += ml * Mult;
                    }

                    var wanted = external + s.InternalMlSec * Mult * selfLimit * Dt;
                    var expected = Math.Min(wanted, cap);
                    cur = Math.Max(0f, cur - expected);
                    var scale = wanted > 1e-6f ? expected / wanted : 0f;
                    var externalWanted = 0f;
                    for (var i = 0; i < pending.Length; i++)
                    {
                        var ml = pending[i] * Mult;
                        externalWanted += ml;
                        reference[i] += ml * scale;
                    }

                    var internalApplied = (wanted - externalWanted) * scale;
                    reference[(int)WoundBleeding.Region(EBodyPartColliderType.RibcageUp)] +=
                        internalApplied * 25f / s.InternalMlSec;
                    reference[(int)BleedRegion.Torso] += internalApplied * 8f / s.InternalMlSec;

                    Assert.Equal(expected, applied);
                    Assert.Equal(cur, s.Cur);
                }

                Assert.Equal(reference, regions);
            }
        }

        /// <summary>
        /// The blood tooltip's per-part view of the drain: the rate a part is losing at
        /// (what left it this frame), when its bleed started, when it last bled, and the
        /// rate it had then — which stays after the bleed stops. A pause within the gap is
        /// the same bleed; a longer one ends it, and the next bleed starts its own clock.
        /// Internal loss counts for its part like external does.
        /// </summary>
        [Fact]
        public void Each_part_keeps_its_bleed_rate_start_and_last()
        {
            if (Skip) return;

            const float dt = 0.5f;
            const float alpha = 1f; // unsmoothed, so every frame reads as itself
            var leg = (int)EBodyPart.LeftLeg;
            var stomach = (int)EBodyPart.Stomach;
            var s = Full();

            void Frame(float now, float externalLeg, float internalStomach)
            {
                PlateBloodManager.SnapshotParts(s);
                s.LostExternalMl[leg] += externalLeg;
                s.LostInternalMl[stomach] += internalStomach;
                PlateBloodManager.TrackParts(s, now, dt, alpha);
            }

            Assert.Equal(PlateBloodManager.Never, s.BleedSince[leg]);

            Frame(10f, 8f, 4f);
            Assert.Equal(16f, s.PartRateMlSec[leg]);
            Assert.Equal(10f, s.BleedSince[leg]);
            Assert.Equal(10f, s.BleedLast[leg]);
            Assert.Equal(8f, s.PartRateMlSec[stomach]);

            // stops: the rate falls, the last rate and the times stay
            Frame(11f, 0f, 0f);
            Assert.Equal(0f, s.PartRateMlSec[leg]);
            Assert.Equal(16f, s.PartRateAtLast[leg]);
            Assert.Equal(10f, s.BleedLast[leg]);

            // again within the gap: the same bleed
            Frame(10f + PlateBloodManager.BleedEpisodeGapSec, 2f, 0f);
            Assert.Equal(10f, s.BleedSince[leg]);
            Assert.Equal(4f, s.PartRateAtLast[leg]);

            // again after a longer pause: a new bleed with its own start
            var later = 10f + 3f * PlateBloodManager.BleedEpisodeGapSec;
            Frame(later, 2f, 0f);
            Assert.Equal(later, s.BleedSince[leg]);
            Assert.Equal(later, s.BleedLast[leg]);
        }
    }
}
