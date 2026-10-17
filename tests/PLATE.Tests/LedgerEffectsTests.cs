using System.Collections.Generic;
using System.Linq;
using PLATE.Client.Overlay;
using Xunit;

namespace PLATE.Tests
{
    /// <summary>
    /// Which debuffs a hit added, from the effect list before and after it, and which row
    /// they go on. Pure — ids, type names and parts by hand; the attaching half runs on
    /// the shared ledger, so it is in the ledger's collection.
    /// </summary>
    [Collection(LedgerCollection.Name)]
    public class LedgerEffectsTests
    {
        private static LedgerEffects.Seen E(int id, string type, string part = "Chest")
        {
            return new LedgerEffects.Seen { Id = id, Type = type, Part = part };
        }

        [Fact]
        public void An_effect_that_was_there_before_is_not_the_hit_s()
        {
            var before = new HashSet<int> { 1, 2 };
            var after = new[] { E(1, "Pain"), E(2, "LightBleeding"), E(3, "HeavyBleeding", "LeftLeg") };

            var found = LedgerEffects.Diff(before, after, new HashSet<int>());

            Assert.Single(found);
            Assert.Equal(HitEffect.HeavyBleeding, found[0].Effect);
            Assert.Equal("LeftLeg", found[0].Part);
        }

        /// <summary>
        /// The game renews pain on every blow by making a new one. A debuff the part already
        /// carried is not the hit's, whatever its id — so a burst of pellets into a limb
        /// already shot away is a run of rows that did nothing, and folds. On another part,
        /// or after the old one is over, it is the hit's. A renewal is still claimed.
        /// </summary>
        [Fact]
        public void A_debuff_renewed_on_a_part_that_had_it_is_not_the_hit_s()
        {
            var before = new[] { E(1, "Pain", "LeftArm"), E(2, "LightBleeding", "Chest") };
            var after = new[]
            {
                E(2, "LightBleeding", "Chest"), E(7, "Pain", "LeftArm"), E(8, "Pain", "RightArm"),
            };
            var claimed = new HashSet<int>();

            var found = LedgerEffects.Diff(before, after, claimed);

            Assert.Single(found);
            Assert.Equal(HitEffect.Pain, found[0].Effect);
            Assert.Equal("RightArm", found[0].Part);
            Assert.Contains(7, claimed);

            var over = new[] { new LedgerEffects.Seen { Id = 1, Type = "Pain", Part = "LeftArm", Over = true } };
            var again = LedgerEffects.Diff(over, new[] { E(9, "Pain", "LeftArm") }, new HashSet<int>());
            Assert.Equal("LeftArm", again.Single().Part);
        }

        /// <summary>
        /// A light bleed rolled on a part that already bleeds heavily is not the hit's: the
        /// arm shot away keeps taking rounds, each with a light bleed of its own, and those
        /// rows must fold. On a part without a heavy bleed, or after it is over, it is the
        /// hit's. Still claimed either way.
        /// </summary>
        [Fact]
        public void A_light_bleed_under_a_heavy_one_on_the_same_part_is_not_the_hit_s()
        {
            var before = new[] { E(1, "HeavyBleeding", "LeftArm") };
            var after = new[]
            {
                E(1, "HeavyBleeding", "LeftArm"), E(5, "LightBleeding", "LeftArm"),
                E(6, "LightBleeding", "Stomach"),
            };
            var claimed = new HashSet<int>();

            var found = LedgerEffects.Diff(before, after, claimed);

            Assert.Equal("Stomach", found.Single().Part);
            Assert.Contains(5, claimed);

            var over = new[]
            {
                new LedgerEffects.Seen { Id = 1, Type = "HeavyBleeding", Part = "LeftArm", Over = true },
            };
            var again = LedgerEffects.Diff(over, new[] { E(9, "LightBleeding", "LeftArm") }, new HashSet<int>());
            Assert.Equal(HitEffect.LightBleeding, again.Single().Effect);
        }

        /// <summary>Only the debuffs the ledger shows: buffs, the wound marker, a
        /// stimulant are not.</summary>
        [Fact]
        public void Only_the_debuffs_the_ledger_shows_count()
        {
            var after = new[]
            {
                E(5, "Wound"), E(6, "MedEffect"), E(7, "Stimulator"), E(8, "Fracture", "RightArm"),
                E(9, "Contusion", "Head"), E(10, "Tremor", "Head"), E(11, "Pain"),
            };

            var found = LedgerEffects.Diff(new HashSet<int>(), after, new HashSet<int>())
                .Select(p => p.Effect).ToArray();

            Assert.Equal(new[] { HitEffect.Fracture, HitEffect.Contusion, HitEffect.Tremor, HitEffect.Pain },
                found);
        }

        /// <summary>
        /// A hit delivered from inside another (the chest half of a cavity wound) closes its
        /// window first; what it took is not the outer hit's as well.
        /// </summary>
        [Fact]
        public void What_an_inner_hit_claimed_is_not_the_outer_one_s()
        {
            var claimed = new HashSet<int>();
            var inner = LedgerEffects.Diff(new HashSet<int> { 1, 2 },
                new[] { E(1, "Pain"), E(2, "Pain"), E(3, "Contusion", "Head") }, claimed);
            var outer = LedgerEffects.Diff(new HashSet<int> { 1 },
                new[] { E(1, "Pain"), E(2, "HeavyBleeding"), E(3, "Contusion", "Head") }, claimed);

            Assert.Equal(HitEffect.Contusion, inner.Single().Effect);
            Assert.Equal(HitEffect.HeavyBleeding, outer.Single().Effect);
        }

        [Fact]
        public void A_part_is_destroyed_by_the_hit_that_blacked_it_out()
        {
            var claimed = 0;
            var found = LedgerEffects.Destroyed(0b0001000, 0b0101001, ref claimed,
                i => "part" + i);

            Assert.Equal(new[] { "part0", "part5" }, found.Select(p => p.Part).ToArray());
            Assert.All(found, p => Assert.Equal(HitEffect.PartDestroyed, p.Effect));

            // already claimed by an inner window
            Assert.Empty(LedgerEffects.Destroyed(0, 0b0000001, ref claimed, i => "part" + i));
        }

        // ------------------------------------------------------------------ attaching

        private static VictimLedger.Hit Hit(string part)
        {
            return new VictimLedger.Hit { Part = part, Label = "BP", AppliedHp = 10f };
        }

        /// <summary>
        /// A debuff goes on the record of its own part when the delivery left one there —
        /// an overflow row of a part the spill destroyed — and otherwise on the hit itself:
        /// a contusion of the head from a blow to the chest is still that blow's.
        /// </summary>
        [Fact]
        public void A_debuff_goes_on_its_part_s_record_or_on_the_hit()
        {
            VictimLedger.Clear();
            var earlier = VictimLedger.Add("bot", Hit("Head"), 64);
            var hit = VictimLedger.Add("bot", Hit("Stomach"), 64);
            var spill = VictimLedger.AddOverflow("bot", hit, "Chest", 20f, 64);

            var placed = new List<LedgerEffects.Placed>
            {
                new LedgerEffects.Placed { Effect = HitEffect.Contusion, Part = "Head" },
                new LedgerEffects.Placed { Effect = HitEffect.PartDestroyed, Part = "Chest" },
                new LedgerEffects.Placed { Effect = HitEffect.HeavyBleeding, Part = "Stomach" },
            };
            var first = VictimLedger.AttachEffects("bot", hit.Seq, placed, HitEffect.InternalBleeding);

            Assert.Same(hit, first);
            Assert.Equal(HitEffect.None, earlier.Effects); // before the window: not this hit's
            Assert.Equal(HitEffect.Contusion | HitEffect.HeavyBleeding | HitEffect.InternalBleeding,
                hit.Effects);
            Assert.Equal(HitEffect.PartDestroyed, spill.Effects);
        }

        [Fact]
        public void A_delivery_that_left_no_record_takes_nothing()
        {
            VictimLedger.Clear();
            var hit = VictimLedger.Add("bot", Hit("Chest"), 64);

            Assert.Null(VictimLedger.AttachEffects("bot", hit.Seq + 1, null, HitEffect.Pain));
            Assert.Null(VictimLedger.AttachEffects("nobody", 1, null, HitEffect.Pain));
            Assert.Equal(HitEffect.None, hit.Effects);
        }

        [Fact]
        public void An_overflow_marks_the_hit_it_spilled_from()
        {
            VictimLedger.Clear();
            var hit = VictimLedger.Add("bot", Hit("Stomach"), 64);
            Assert.False(hit.OverflowOut);

            var spill = VictimLedger.AddOverflow("bot", hit, "Chest", 12f, 64);

            Assert.True(hit.OverflowOut);
            Assert.False(spill.OverflowOut);
            Assert.True(VictimLedger.IsOverflow(spill));
            Assert.False(VictimLedger.IsOverflow(hit));

            // nothing spilled, nothing marked
            var dry = VictimLedger.Add("bot", Hit("Stomach"), 64);
            Assert.Null(VictimLedger.AddOverflow("bot", dry, "Chest", 0f, 64));
            Assert.False(dry.OverflowOut);
        }
    }
}
