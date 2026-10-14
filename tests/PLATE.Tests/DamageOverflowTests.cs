using System;
using System.Collections.Generic;
using System.Linq;
using PLATE.Client;
using PLATE.Client.Blood;
using Xunit;
using Action = PLATE.Client.Blood.DamageOverflow.Action;

namespace PLATE.Tests
{
    /// <summary>
    /// Where the excess of a hit goes once it has emptied a part — every mode of "Damage
    /// overflow", routed by hand.
    ///
    /// The anchor is a real body from a raid: a bot shot nine times in the stomach whose
    /// head was never hit and blacked out from the stomach's spill alone. The first hit
    /// left 82.1 HP past the stomach's 70, and the HP lines in the journal recorded what
    /// every part lost from it; vanilla's formula, written out below, reproduces them,
    /// and FullCustom at its defaults has to reproduce vanilla.
    /// </summary>
    public class DamageOverflowTests : IClassFixture<GameFixture>
    {
        // the game's own numbers (globals.json)
        private const float HandsFactor = 0.7f;
        private const float LegsFactor = 1.0f;
        private const float StomachFactor = 1.5f;
        private const float Received = 0.7f;

        private static readonly Dictionary<EBodyPart, float> Maximum =
            new Dictionary<EBodyPart, float>
            {
                [EBodyPart.Head] = 35f,
                [EBodyPart.Chest] = 85f,
                [EBodyPart.Stomach] = 70f,
                [EBodyPart.LeftArm] = 60f,
                [EBodyPart.RightArm] = 60f,
                [EBodyPart.LeftLeg] = 65f,
                [EBodyPart.RightLeg] = 65f,
            };

        private static readonly EBodyPart[] Parts = Maximum.Keys.ToArray();

        private static readonly DamageOverflow.Shares Vanilla = new DamageOverflow.Shares(
            HandsFactor * Received, LegsFactor * Received, StomachFactor * Received);

        private static readonly DamageOverflow.Shares Custom =
            DamageOverflow.Shares.FromPercent(20f, 40f, 60f);

        private readonly GameFixture _game;

        public DamageOverflowTests(GameFixture game)
        {
            _game = game;
        }

        private bool Skip => !_game.Available;

        /// <summary>
        /// ActiveHealthController.ApplyDamage: excess × OverDamageFactor[source] spread over
        /// every surviving part but the source by maximum, times the receiver's multiplier.
        /// </summary>
        private static float VanillaLoss(float excess, float factor, EBodyPart source,
            EBodyPart receiver)
        {
            var total = Maximum.Where(kv => kv.Key != source).Sum(kv => kv.Value);
            return excess * factor * Maximum[receiver] / total * Received;
        }

        private static float SpreadLoss(float excess, float share, EBodyPart source,
            EBodyPart receiver)
        {
            var total = Maximum.Where(kv => kv.Key != source)
                .Sum(kv => kv.Value * Received);
            return DamageOverflow.SpreadLoss(excess, share, Maximum[receiver] * Received,
                total);
        }

        /// <summary>
        /// The damage lag spills, at delivery, what the game could not see at the hit;
        /// its formula has to be the game's, written out above.
        /// </summary>
        [Fact]
        public void The_lag_s_spill_is_the_game_s_formula()
        {
            if (Skip) return;

            const float excess = 37f;
            var sumMax = Maximum.Where(kv => kv.Key != EBodyPart.LeftArm).Sum(kv => kv.Value);
            foreach (var receiver in Parts.Where(p => p != EBodyPart.LeftArm))
            {
                Assert.Equal(VanillaLoss(excess, HandsFactor, EBodyPart.LeftArm, receiver),
                    DamageOverflow.VanillaLoss(excess, HandsFactor, Maximum[receiver], Received, sumMax), 4);
            }

            Assert.Equal(0f, DamageOverflow.VanillaLoss(excess, HandsFactor, 60f, Received, 0f));
        }

        [Fact]
        public void Vanilla_formula_reproduces_the_bot_whose_head_died_of_its_stomach()
        {
            if (Skip) return;

            // after hit #1, from the journal: Head 27/35 Chest 65/85 Arms 46/60 Legs 50/65
            const float excess = 152.1f - 70f;
            var lost = new Dictionary<EBodyPart, float>
            {
                [EBodyPart.Head] = 8f,
                [EBodyPart.Chest] = 20f,
                [EBodyPart.LeftArm] = 14f,
                [EBodyPart.LeftLeg] = 15f,
            };

            foreach (var kv in lost)
            {
                // the journal prints whole HP
                Assert.InRange(VanillaLoss(excess, StomachFactor, EBodyPart.Stomach, kv.Key),
                    kv.Value - 1f, kv.Value + 1f);
            }
        }

        [Fact]
        public void Full_custom_at_the_default_shares_is_vanilla()
        {
            if (Skip) return;

            const float excess = 82.1f;
            var factors = new Dictionary<EBodyPart, float>
            {
                [EBodyPart.LeftArm] = HandsFactor,
                [EBodyPart.RightArm] = HandsFactor,
                [EBodyPart.LeftLeg] = LegsFactor,
                [EBodyPart.RightLeg] = LegsFactor,
                [EBodyPart.Stomach] = StomachFactor,
            };

            foreach (var source in factors.Keys)
            {
                foreach (var receiver in Parts.Where(p => p != source))
                {
                    var route = DamageOverflow.Decide(DamageOverflowMode.FullCustom, source,
                        receiver, false, Vanilla);
                    Assert.Equal(Action.Spread, route.Action);
                    Assert.Equal(VanillaLoss(excess, factors[source], source, receiver),
                        SpreadLoss(excess, route.Share, source, receiver), 3);
                }
            }
        }

        [Fact]
        public void Full_custom_lands_its_share_in_total()
        {
            if (Skip) return;

            const float excess = 50f;
            foreach (var (source, share) in new[]
            {
                (EBodyPart.RightArm, Custom.Arms),
                (EBodyPart.LeftLeg, Custom.Legs),
                (EBodyPart.Stomach, Custom.Stomach),
            })
            {
                var landed = Parts.Where(p => p != source)
                    .Select(p => DamageOverflow.Decide(DamageOverflowMode.FullCustom, source,
                        p, false, Custom))
                    .Zip(Parts.Where(p => p != source), (route, p) =>
                        SpreadLoss(excess, route.Share, source, p))
                    .Sum();
                Assert.Equal(excess * share, landed, 3);
            }
        }

        [Fact]
        public void Full_vanilla_touches_nothing_and_none_drops_everything()
        {
            if (Skip) return;

            foreach (var source in Parts)
            {
                foreach (var receiver in Parts.Where(p => p != source))
                {
                    foreach (var stomachDestroyed in new[] { false, true })
                    {
                        Assert.Equal(Action.Vanilla, DamageOverflow.Decide(
                            DamageOverflowMode.FullVanilla, source, receiver,
                            stomachDestroyed, Custom).Action);
                        Assert.Equal(Action.Drop, DamageOverflow.Decide(
                            DamageOverflowMode.None, source, receiver, stomachDestroyed,
                            Custom).Action);
                    }
                }
            }
        }

        /// <summary>Head and thorax are not governed: Full modes leave their excess to
        /// the game, the routed ones have nowhere single to send it.</summary>
        [Fact]
        public void Head_and_thorax_spill_only_in_the_full_modes()
        {
            if (Skip) return;

            foreach (var source in new[] { EBodyPart.Head, EBodyPart.Chest })
            {
                foreach (var receiver in Parts.Where(p => p != source))
                {
                    Assert.Equal(Action.Vanilla, DamageOverflow.Decide(
                        DamageOverflowMode.FullCustom, source, receiver, false,
                        Custom).Action);
                    foreach (var mode in new[]
                             {
                                 DamageOverflowMode.Nearest,
                                 DamageOverflowMode.NearestCascade,
                                 DamageOverflowMode.Torso,
                             })
                    {
                        Assert.Equal(Action.Drop, DamageOverflow.Decide(mode, source,
                            receiver, false, Custom).Action);
                    }
                }
            }
        }

        private static void AssertOnlyReceiver(DamageOverflowMode mode, EBodyPart source,
            bool stomachDestroyed, EBodyPart expected, float share)
        {
            foreach (var receiver in Parts.Where(p => p != source))
            {
                var route = DamageOverflow.Decide(mode, source, receiver, stomachDestroyed,
                    Custom);
                if (receiver == expected)
                {
                    Assert.Equal(Action.Direct, route.Action);
                    Assert.Equal(share, route.Share, 5);
                }
                else
                {
                    Assert.Equal(Action.Drop, route.Action);
                }
            }
        }

        /// <summary>The two Nearest modes differ only past a destroyed stomach.</summary>
        [Theory]
        [InlineData(DamageOverflowMode.Nearest)]
        [InlineData(DamageOverflowMode.NearestCascade)]
        public void Nearest_goes_into_the_part_the_source_is_attached_to(
            DamageOverflowMode mode)
        {
            if (Skip) return;

            AssertOnlyReceiver(mode, EBodyPart.LeftArm, false, EBodyPart.Chest,
                Custom.Arms);
            AssertOnlyReceiver(mode, EBodyPart.RightArm, true, EBodyPart.Chest,
                Custom.Arms);
            AssertOnlyReceiver(mode, EBodyPart.RightLeg, false, EBodyPart.Stomach,
                Custom.Legs);
            AssertOnlyReceiver(mode, EBodyPart.Stomach, false, EBodyPart.Chest,
                Custom.Stomach);
            AssertOnlyReceiver(mode, EBodyPart.Stomach, true, EBodyPart.Chest,
                Custom.Stomach);
        }

        /// <summary>Plain Nearest: a leg's excess stops at a destroyed stomach, so damage
        /// to a leg never reaches the thorax.</summary>
        [Fact]
        public void Nearest_stops_a_leg_at_a_black_stomach()
        {
            if (Skip) return;

            foreach (var leg in new[] { EBodyPart.LeftLeg, EBodyPart.RightLeg })
            {
                foreach (var receiver in Parts.Where(p => p != leg))
                {
                    Assert.Equal(Action.Drop, DamageOverflow.Decide(
                        DamageOverflowMode.Nearest, leg, receiver, true, Custom).Action);
                }
            }
        }

        /// <summary>NearestCascade: a leg's excess meeting a black stomach goes on to the
        /// thorax at both shares — what a hit on the black stomach itself would do.</summary>
        [Fact]
        public void Nearest_cascade_passes_a_leg_through_a_black_stomach()
        {
            if (Skip) return;

            AssertOnlyReceiver(DamageOverflowMode.NearestCascade, EBodyPart.LeftLeg, true,
                EBodyPart.Chest, Custom.Legs * Custom.Stomach);
        }

        [Fact]
        public void Torso_keeps_only_stomach_into_thorax()
        {
            if (Skip) return;

            foreach (var stomachDestroyed in new[] { false, true })
            {
                AssertOnlyReceiver(DamageOverflowMode.Torso, EBodyPart.Stomach,
                    stomachDestroyed, EBodyPart.Chest, Custom.Stomach);
                foreach (var limb in new[]
                         {
                             EBodyPart.LeftArm, EBodyPart.RightArm,
                             EBodyPart.LeftLeg, EBodyPart.RightLeg,
                         })
                {
                    foreach (var receiver in Parts.Where(p => p != limb))
                    {
                        Assert.Equal(Action.Drop, DamageOverflow.Decide(
                            DamageOverflowMode.Torso, limb, receiver, stomachDestroyed,
                            Custom).Action);
                    }
                }
            }
        }

        [Fact]
        public void Losses_are_the_share_of_the_excess()
        {
            if (Skip) return;

            Assert.Equal(30f, DamageOverflow.DirectLoss(50f, 0.6f), 4);
            Assert.Equal(0f, DamageOverflow.SpreadLoss(50f, 1f, 10f, 0f));
            Assert.Equal(0f, DamageOverflow.DirectLoss(0f, 1f));

            var shares = DamageOverflow.Shares.FromPercent(49f, 70f, 105f);
            Assert.Equal(0.49f, shares.Arms, 5);
            Assert.Equal(0.70f, shares.Legs, 5);
            Assert.Equal(1.05f, shares.Stomach, 5);
        }

        /// <summary>The cfg stores the mode by name; a rename resets everyone's choice to
        /// the default without a word.</summary>
        [Fact]
        public void Mode_names_are_pinned()
        {
            if (Skip) return;

            Assert.Equal(new[]
                {
                    "FullVanilla", "FullCustom", "Nearest", "NearestCascade", "Torso", "None",
                },
                Enum.GetNames(typeof(DamageOverflowMode)));
        }
    }
}
