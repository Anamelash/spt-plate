using System.Linq;
using PLATE.Client.Ballistics;
using PLATE.Client.Overlay;
using Xunit;

namespace PLATE.Tests
{
    /// <summary>
    /// The ledger's word table and the two slots that carry a hit's organ and stamina from
    /// the wound model to the recorder. Pure — no game.
    /// </summary>
    public class LedgerLocaleTests
    {
        /// <summary>
        /// English is the table every other one falls back on, so it has every key; a
        /// translation may lag behind it but never carries a key English does not know —
        /// that would be a word nothing ever asks for, or a typo hiding the real one.
        /// </summary>
        [Fact]
        public void Every_table_speaks_only_english_keys()
        {
            var en = LedgerLocale.Tables[LedgerLocale.Fallback];
            foreach (var kv in LedgerLocale.Tables)
            {
                var extra = kv.Value.Keys.Where(k => !en.ContainsKey(k)).ToArray();
                Assert.True(extra.Length == 0,
                    $"{kv.Key} has keys English does not: {string.Join(", ", extra)}");
            }
        }

        [Fact]
        public void Russian_translates_every_key()
        {
            var en = LedgerLocale.Tables[LedgerLocale.Fallback];
            var ru = LedgerLocale.Tables["ru"];
            var missing = en.Keys.Where(k => !ru.ContainsKey(k)).ToArray();
            Assert.True(missing.Length == 0, "ru lacks: " + string.Join(", ", missing));
        }

        /// <summary>
        /// The ledger names the organ by <c>organ.</c> + the zone's lower-case name; a
        /// zone added without its word would print the key in the tooltip.
        /// </summary>
        [Fact]
        public void Every_organ_zone_has_a_word()
        {
            var en = LedgerLocale.Tables[LedgerLocale.Fallback];
            foreach (OrganZone zone in System.Enum.GetValues(typeof(OrganZone)))
            {
                if (zone != OrganZone.None)
                {
                    Assert.True(en.ContainsKey("organ." + zone.ToString().ToLowerInvariant()),
                        zone.ToString());
                }
            }
        }

        /// <summary>
        /// The organ is printed in red, and "поясница" or "шейный отдел" read as soft
        /// tissue: the words name the nerve structure, short enough not to widen the
        /// column past what it already is.
        /// </summary>
        [Fact]
        public void Russian_names_the_spine_zones_as_the_nerve_they_are()
        {
            Assert.Equal("поясн. отдел", LedgerLocale.Get("organ.lumbar", "ru"));
            Assert.Equal("спинной мозг", LedgerLocale.Get("organ.cord", "ru"));
            Assert.Equal("позвоночник", LedgerLocale.Get("organ.spine", "ru"));
        }

        [Fact]
        public void A_language_without_a_table_reads_english_and_an_unknown_key_reads_itself()
        {
            Assert.Equal("wound", LedgerLocale.Get("col.wound", "ge"));
            Assert.Equal("wound", LedgerLocale.Get("col.wound", null));
            Assert.Equal("рана", LedgerLocale.Get("col.wound", "ru"));
            Assert.Equal("no.such.key", LedgerLocale.Get("no.such.key", "ru"));
        }

        [Theory]
        [InlineData(1, "попадание")]
        [InlineData(2, "попадания")]
        [InlineData(4, "попадания")]
        [InlineData(5, "попаданий")]
        [InlineData(11, "попаданий")]
        [InlineData(12, "попаданий")]
        [InlineData(21, "попадание")]
        [InlineData(22, "попадания")]
        [InlineData(111, "попаданий")]
        [InlineData(0, "попаданий")]
        public void Russian_counts_in_three_forms(int n, string form)
        {
            Assert.Equal(form, LedgerLocale.Plural(n, "hits", "ru"));
        }

        [Theory]
        [InlineData(1, "hit")]
        [InlineData(2, "hits")]
        [InlineData(0, "hits")]
        public void English_counts_in_two(int n, string form)
        {
            Assert.Equal(form, LedgerLocale.Plural(n, "hits", "en"));
            Assert.Equal(form, LedgerLocale.Plural(n, "hits", "ge"));
        }

        // ------------------------------------------------------------------ slots

        [Fact]
        public void An_organ_is_read_once_per_reader_and_only_in_its_frame()
        {
            LedgerSlots.Clear();
            LedgerSlots.SetOrgan("bot", OrganZone.Heart, 10);

            Assert.False(LedgerSlots.TakeOrgan("bot", HitReader.Ledger, 11, out _));
            Assert.True(LedgerSlots.TakeOrgan("bot", HitReader.Ledger, 10, out var organ));
            Assert.Equal(OrganZone.Heart, organ);
            Assert.False(LedgerSlots.TakeOrgan("bot", HitReader.Ledger, 10, out _));
            Assert.True(LedgerSlots.TakeOrgan("bot", HitReader.Overlay, 10, out _));
            Assert.False(LedgerSlots.TakeOrgan("other", HitReader.Ledger, 10, out _));
        }

        /// <summary>
        /// Every hit the wound model handles writes the slot, "no organ" included, so the
        /// next hit in the same frame — a pellet beside the one that found the heart —
        /// cannot pick the heart up.
        /// </summary>
        [Fact]
        public void A_hit_without_an_organ_clears_the_one_before_it()
        {
            LedgerSlots.Clear();
            LedgerSlots.SetOrgan("bot", OrganZone.Heart, 10);
            LedgerSlots.SetOrgan("bot", OrganZone.None, 10);

            Assert.False(LedgerSlots.TakeOrgan("bot", HitReader.Ledger, 10, out var organ));
            Assert.Equal(OrganZone.None, organ);
        }

        /// <summary>
        /// A volley is one blow upgraded pellet by pellet: before a read the upgrades add up,
        /// after one the next upgrade is the next hit's own.
        /// </summary>
        [Fact]
        public void Stamina_adds_up_until_read_and_starts_again_after()
        {
            LedgerSlots.Clear();
            LedgerSlots.AddStamina("bot", 20f, 5);
            LedgerSlots.AddStamina("bot", 10f, 5);

            Assert.True(LedgerSlots.TakeStamina("bot", HitReader.Ledger, 5, out var first));
            Assert.Equal(30f, first);
            Assert.False(LedgerSlots.TakeStamina("bot", HitReader.Ledger, 5, out _));

            LedgerSlots.AddStamina("bot", 7f, 5);
            Assert.True(LedgerSlots.TakeStamina("bot", HitReader.Ledger, 5, out var second));
            Assert.Equal(7f, second);

            LedgerSlots.AddStamina("bot", 4f, 6);
            Assert.False(LedgerSlots.TakeStamina("bot", HitReader.Ledger, 7, out _));
        }

        /// <summary>
        /// The mod's own debuffs of a hit — an internal bleed, the fracture of a lumbar
        /// channel — add up within the frame until read; after a read they are the next
        /// hit's; another frame's are never read.
        /// </summary>
        [Fact]
        public void Own_debuffs_add_up_until_read_and_start_again_after()
        {
            LedgerSlots.Clear();
            LedgerSlots.AddEffect("bot", HitEffect.InternalBleeding, 5);
            LedgerSlots.AddEffect("bot", HitEffect.Fracture, 5);
            LedgerSlots.AddEffect("bot", HitEffect.None, 5);

            Assert.False(LedgerSlots.TakeEffects("bot", HitReader.Ledger, 6, out _));
            Assert.True(LedgerSlots.TakeEffects("bot", HitReader.Ledger, 5, out var first));
            Assert.Equal(HitEffect.InternalBleeding | HitEffect.Fracture, first);
            Assert.False(LedgerSlots.TakeEffects("bot", HitReader.Ledger, 5, out _));

            LedgerSlots.AddEffect("bot", HitEffect.InternalBleeding, 5);
            Assert.True(LedgerSlots.TakeEffects("bot", HitReader.Ledger, 5, out var second));
            Assert.Equal(HitEffect.InternalBleeding, second);
            Assert.False(LedgerSlots.TakeEffects("other", HitReader.Ledger, 5, out _));
        }

        [Fact]
        public void Nothing_lost_is_not_a_stamina_figure()
        {
            LedgerSlots.Clear();
            LedgerSlots.AddStamina("bot", 0f, 5);
            LedgerSlots.AddStamina("bot", float.NaN, 5);
            Assert.False(LedgerSlots.TakeStamina("bot", HitReader.Ledger, 5, out _));
        }
    }
}
