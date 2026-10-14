using System.Globalization;
using System.Threading;
using PLATE.Client.Overlay;
using Xunit;

namespace PLATE.Tests
{
    /// <summary>
    /// The ledger is one static record shared by everything that reads it, so every class
    /// touching it runs in one collection: a Clear() in one test must not land in the
    /// middle of another.
    /// </summary>
    [CollectionDefinition(Name)]
    public class LedgerCollection
    {
        public const string Name = "VictimLedger";
    }

    /// <summary>
    /// The hit ledger behind the corpse health tab: what it keeps, what it drops, how a
    /// death is recorded, and how a hit reads. Pure arithmetic and strings — no game.
    /// </summary>
    [Collection(LedgerCollection.Name)]
    public class VictimLedgerTests
    {
        private static VictimLedger.Hit Shot(string part, float applied, float raw = -1f)
        {
            return new VictimLedger.Hit
            {
                Part = part,
                Label = "5.45x39mm BP gs",
                SourceId = "56dfef82d2720bbd668b4567",
                AppliedHp = applied,
                RawHp = raw < 0f ? applied : raw,
            };
        }

        [Fact]
        public void Hits_are_kept_in_order_and_numbered_from_one()
        {
            VictimLedger.Clear();
            VictimLedger.Add("bot", Shot("Chest", 10f), 64);
            VictimLedger.Add("bot", Shot("Head", 20f), 64);
            VictimLedger.Add("bot", Shot("LeftLeg", 30f), 64);

            var hits = VictimLedger.HitsOf("bot");
            Assert.Equal(3, hits.Count);
            Assert.Equal(new[] { "Chest", "Head", "LeftLeg" },
                new[] { hits[0].Part, hits[1].Part, hits[2].Part });
            Assert.Equal(new[] { 1, 2, 3 }, new[] { hits[0].Seq, hits[1].Seq, hits[2].Seq });
        }

        [Fact]
        public void Victims_are_kept_apart()
        {
            VictimLedger.Clear();
            VictimLedger.Add("a", Shot("Chest", 10f), 64);
            VictimLedger.Add("b", Shot("Head", 20f), 64);

            Assert.Single(VictimLedger.HitsOf("a"));
            Assert.Single(VictimLedger.HitsOf("b"));
            Assert.Empty(VictimLedger.HitsOf("nobody"));
            Assert.Equal(1, VictimLedger.HitsOf("b")[0].Seq);
        }

        /// <summary>
        /// The cap bounds memory in a long raid; it drops from the front, says how many it
        /// dropped, and never renumbers what is left — "#41" means the same hit in the
        /// tooltip and in the summary whatever the cap did in between.
        /// </summary>
        [Fact]
        public void The_cap_drops_the_oldest_and_keeps_the_numbers()
        {
            VictimLedger.Clear();
            for (var i = 0; i < 10; i++)
            {
                VictimLedger.Add("bot", Shot("Chest", i), 4);
            }

            var v = VictimLedger.Get("bot");
            Assert.Equal(4, v.Hits.Count);
            Assert.Equal(6, v.Dropped);
            Assert.Equal(7, v.Hits[0].Seq);
            Assert.Equal(10, v.Hits[3].Seq);
            Assert.Contains("6 earlier not kept", VictimLedger.Summary("bot")[0]);
        }

        [Fact]
        public void The_lethal_mark_goes_on_the_last_hit_once()
        {
            VictimLedger.Clear();
            VictimLedger.Add("bot", Shot("LeftArm", 15f), 64);
            VictimLedger.Add("bot", Shot("Chest", 40f), 64);

            Assert.True(VictimLedger.MarkLethal("bot"));
            // the game reports a death twice; the second report changes nothing
            VictimLedger.Add("bot", Shot("Head", 0f), 64);
            Assert.False(VictimLedger.MarkLethal("bot"));

            var hits = VictimLedger.HitsOf("bot");
            Assert.False(hits[0].Lethal);
            Assert.True(hits[1].Lethal);
            Assert.False(hits[2].Lethal);
            Assert.Same(hits[1], VictimLedger.Get("bot").LethalHit);
        }

        [Fact]
        public void A_victim_with_no_hits_has_nothing_to_mark()
        {
            VictimLedger.Clear();
            Assert.False(VictimLedger.MarkLethal("bot"));
            Assert.Null(VictimLedger.Get("bot"));
        }

        /// <summary>
        /// Bleeding out is its own kind of death: no hit is to blame, so none is marked,
        /// and what is kept is the volume it came at. Someone nobody shot can bleed out
        /// too, so the record is created if it was not there.
        /// </summary>
        [Fact]
        public void Bleeding_out_is_recorded_apart_from_the_hits()
        {
            VictimLedger.Clear();
            VictimLedger.Add("bot", Shot("LeftLeg", 25f), 64);
            VictimLedger.MarkExsanguination("bot", 2410f, 5000f);

            Assert.False(VictimLedger.MarkLethal("bot"));
            Assert.Null(VictimLedger.Get("bot").LethalHit);
            var summary = VictimLedger.Summary("bot");
            Assert.Equal(2, summary.Count);
            Assert.Equal("Bled out at 2410/5000 ml", summary[1]);

            VictimLedger.MarkExsanguination("blast victim", 2500f, 5000f);
            Assert.Equal(new[] { "Bled out at 2500/5000 ml" },
                VictimLedger.Summary("blast victim").ToArray());
        }

        [Fact]
        public void A_hit_reads_its_health_cost_against_what_was_asked()
        {
            var line = VictimLedger.Line(new VictimLedger.Hit
            {
                Seq = 3, Label = "7.62x39mm PS gzh", AppliedHp = 31.24f, RawHp = 40.5f,
            });

            Assert.Equal("#3 7.62x39mm PS gzh: -31.2 HP (raw 40.5) | -", line);
        }

        [Fact]
        public void A_blocked_hit_with_BABT_shows_the_split_and_the_armour()
        {
            var line = VictimLedger.Line(new VictimLedger.Hit
            {
                Seq = 5, Label = "5.45x39mm BP gs", AppliedHp = 4.4f, RawHp = 4.4f,
                Blocked = true, HasBabt = true, WoundHp = 0f, BabtHp = 4.4f, ArmorLoss = 3.1f,
                HasImpact = true, EnergyJ = 1480.4f, SpeedMs = 847.3f, PenPower = 45f,
            });

            Assert.Equal("#5 5.45x39mm BP gs: -4.4 HP (raw 4.4) BLUNT | wound 0 + BABT 4.4 | " +
                         "armor -3.1 | 1480 J 847 m/s pen 45", line);
        }

        /// <summary>
        /// A block that cost the plate nothing (a metal plate below its wear depth) is
        /// still the armour's doing, so the armour field is there with a zero rather than
        /// missing as if no armour had been involved.
        /// </summary>
        [Fact]
        public void A_free_block_still_names_the_armour()
        {
            var line = VictimLedger.Line(new VictimLedger.Hit
            {
                Seq = 1, Label = "9x19mm PST gzh", AppliedHp = 0f, RawHp = 0f, Blocked = true,
            });

            Assert.Equal("#1 9x19mm PST gzh: 0 HP (raw 0) BLUNT | armor 0 | -", line);
        }

        [Fact]
        public void An_unarmoured_hit_has_no_armour_field_and_the_killing_one_says_so()
        {
            var line = VictimLedger.Line(new VictimLedger.Hit
            {
                Seq = 9, Label = "12/70 buckshot", AppliedHp = 120f, RawHp = 260f,
                HasImpact = true, EnergyJ = 210f, SpeedMs = 390f, PenPower = 1f, Lethal = true,
            });

            Assert.Equal("#9 12/70 buckshot: -120 HP (raw 260) | 210 J 390 m/s pen 1 | LETHAL",
                line);
        }

        [Fact]
        public void A_hit_reads_the_same_on_a_decimal_comma_locale()
        {
            var saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("ru-RU");
                var line = VictimLedger.Line(new VictimLedger.Hit
                {
                    Seq = 1, Label = "x", AppliedHp = 31.24f, RawHp = 40.5f, HasImpact = true,
                    EnergyJ = 1480f, SpeedMs = 847f, PenPower = 45.5f,
                });

                Assert.Equal("#1 x: -31.2 HP (raw 40.5) | 1480 J 847 m/s pen 45.5", line);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [Fact]
        public void The_summary_totals_the_hits_and_names_the_killer()
        {
            VictimLedger.Clear();
            VictimLedger.Add("bot", new VictimLedger.Hit
            {
                Part = "Chest", Label = "BP", AppliedHp = 4f, Blocked = true, HasBabt = true,
                BabtHp = 4f, ArmorLoss = 3f,
            }, 64);
            VictimLedger.Add("bot", new VictimLedger.Hit
            {
                Part = "Head", Label = "BP", AppliedHp = 35f, ArmorLoss = 1.5f,
            }, 64);
            VictimLedger.MarkLethal("bot");

            var summary = VictimLedger.Summary("bot");
            Assert.Equal("2 hits | -39 HP | 1 blocked | BABT 4 HP | armor -4.5", summary[0]);
            Assert.Equal("Killed by #2 Head: BP (-35 HP)", summary[1]);
            Assert.Empty(VictimLedger.Summary("nobody"));
        }

        /// <summary>
        /// A lethal cavity wound reaches the chest as a second delivery from the wound
        /// model. The recorder writes the hit first, then this half — tied to the hit,
        /// carrying the lethal mark, and without the projectile's numbers, which stay with
        /// the hit that brought them.
        /// </summary>
        [Fact]
        public void A_central_wound_follows_its_hit_and_takes_the_lethal_mark()
        {
            VictimLedger.Clear();
            VictimLedger.Add("bot", new VictimLedger.Hit
            {
                Part = "Stomach", Label = "BP", AppliedHp = 102.8f, RawHp = 97.9f,
                HasImpact = true, EnergyJ = 386f, SpeedMs = 553f, PenPower = 30.8f,
            }, 64);
            var central = VictimLedger.AddCentral("bot", new VictimLedger.Hit
            {
                Part = "Chest", Label = "BP", AppliedHp = 10.8f, RawHp = 10.8f,
            }, 64);
            VictimLedger.MarkLethal("bot");

            var hits = VictimLedger.HitsOf("bot");
            Assert.Equal(new[] { "Stomach", "Chest" }, new[] { hits[0].Part, hits[1].Part });
            Assert.Equal(1, central.CentralOf);
            Assert.False(hits[0].Lethal);
            Assert.True(hits[1].Lethal);
            Assert.Equal("#2 BP: -10.8 HP (raw 10.8) | central wound of #1 | - | LETHAL",
                VictimLedger.Line(hits[1]));
            Assert.Equal("Killed by #2 Chest: BP (-10.8 HP), central wound of #1",
                VictimLedger.Summary("bot")[1]);
        }

        [Fact]
        public void A_central_wound_with_nothing_before_it_is_kept_as_it_is()
        {
            VictimLedger.Clear();
            var hit = VictimLedger.AddCentral("bot",
                new VictimLedger.Hit { Part = "Chest", Label = "BP", AppliedHp = 5f }, 64);

            Assert.Equal(0, hit.CentralOf);
            Assert.Single(VictimLedger.HitsOf("bot"));
        }

        [Fact]
        public void The_summary_names_parts_the_way_the_screen_does()
        {
            VictimLedger.Clear();
            VictimLedger.Add("bot", Shot("Head", 35f), 64);
            VictimLedger.MarkLethal("bot");

            var summary = VictimLedger.Summary("bot", part => part == "Head" ? "ГОЛОВА" : part);

            Assert.StartsWith("Killed by #1 ГОЛОВА:", summary[1]);
        }

        [Fact]
        public void Clear_forgets_everyone()
        {
            VictimLedger.Add("bot", Shot("Chest", 10f), 64);
            VictimLedger.MarkExsanguination("other", 1f, 2f);

            VictimLedger.Clear();

            Assert.Null(VictimLedger.Get("bot"));
            Assert.Null(VictimLedger.Get("other"));
            Assert.Empty(VictimLedger.HitsOf("bot"));
        }

        [Theory]
        [InlineData("LightBleeding", true)]
        [InlineData("HeavyBleeding", true)]
        [InlineData("Dehydration", true)]
        [InlineData("Exhaustion", true)]
        [InlineData("Poison", true)]
        [InlineData("Radiation", true)]
        [InlineData("LethalToxin", true)]
        [InlineData("Intoxication", true)]
        [InlineData("Bullet", false)]
        [InlineData("Explosion", false)]
        [InlineData("Fall", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void Running_conditions_are_not_hits(string damageType, bool chronic)
        {
            Assert.Equal(chronic, VictimLedger.IsChronic(damageType));
        }

        // --- The damage lag: a row written with nothing taken, filled in as it lands ---

        [Fact]
        public void A_delayed_hit_s_health_lands_on_its_own_row()
        {
            VictimLedger.Clear();
            var first = VictimLedger.Add("bot", Shot("Chest", 0f, 30f), 64);
            first.PendingHp = 30f;
            var second = VictimLedger.Add("bot", Shot("LeftArm", 12f), 64);

            var landed = VictimLedger.Deliver("bot", first.Seq, 30f);
            Assert.Same(first, landed);
            Assert.Equal(30f, first.AppliedHp);
            Assert.Equal(0f, first.PendingHp);
            Assert.Equal(12f, second.AppliedHp);

            // a delivery past what was pending (its spill, found at delivery) still counts
            VictimLedger.Deliver("bot", first.Seq, 5f);
            Assert.Equal(35f, first.AppliedHp);
            Assert.Equal(0f, first.PendingHp);

            Assert.Null(VictimLedger.Deliver("bot", 99, 1f));
            Assert.Null(VictimLedger.Deliver("nobody", 1, 1f));
        }

        /// <summary>
        /// A delivery to a part already destroyed takes nothing, and is over all the same:
        /// what was parked stops being pending (raid 2026-10-14: "0…" rows on an arm shot
        /// away, pending for ever).
        /// </summary>
        [Fact]
        public void A_delivery_that_took_nothing_is_no_longer_pending()
        {
            VictimLedger.Clear();
            var hit = VictimLedger.Add("bot", Shot("LeftArm", 0f, 20f), 64);
            hit.PendingHp = 20f;

            VictimLedger.Deliver("bot", hit.Seq, 0f, 20f);

            Assert.Equal(0f, hit.AppliedHp);
            Assert.Equal(0f, hit.PendingHp);
        }

        /// <summary>
        /// With the lag the death arrives when a hit's health lands, and by then later hits
        /// may be on record — the mark goes on the hit that killed, by its number, not on
        /// the last row.
        /// </summary>
        [Fact]
        public void A_delayed_death_marks_the_hit_that_landed_it()
        {
            VictimLedger.Clear();
            var killer = VictimLedger.Add("bot", Shot("Chest", 0f, 85f), 64);
            VictimLedger.Add("bot", Shot("LeftLeg", 0f, 20f), 64);

            Assert.True(VictimLedger.MarkLethal("bot", killer.Seq));
            Assert.True(killer.Lethal);
            Assert.Same(killer, VictimLedger.Get("bot").LethalHit);

            // once per victim, by number or by order
            Assert.False(VictimLedger.MarkLethal("bot", 2));
            Assert.False(VictimLedger.MarkLethal("bot"));
            Assert.False(VictimLedger.MarkLethal("bot", 99));
        }

        [Fact]
        public void Health_that_never_landed_stops_pending_and_the_line_says_lag()
        {
            VictimLedger.Clear();
            var hit = VictimLedger.Add("bot", Shot("Stomach", 0f, 40f), 64);
            hit.PendingHp = 40f;
            Assert.Contains(" LAG 40", VictimLedger.Line(hit));

            VictimLedger.Abandon("bot", hit.Seq);
            Assert.Equal(0f, hit.PendingHp);
            Assert.Equal(0f, hit.AppliedHp);
            Assert.DoesNotContain("LAG", VictimLedger.Line(hit));
        }
    }
}
