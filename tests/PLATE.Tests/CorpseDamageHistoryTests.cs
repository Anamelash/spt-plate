using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using EFT;
using EFT.HealthSystem;
using PLATE.Client;
using PLATE.Client.Overlay;
using Xunit;

namespace PLATE.Tests
{
    /// <summary>
    /// The ledger handed to the game's health widget as its own damage history, checked
    /// against the real assemblies: what the widget will group, which icon the killing
    /// hit lands on, and that an empty ledger is still a history the widget can read.
    /// </summary>
    [Collection(LedgerCollection.Name)]
    public class CorpseDamageHistoryTests : IClassFixture<GameFixture>
    {
        private const string BpId = "56dfef82d2720bbd668b4567";
        private const string PsId = "56dff3afd2720bba668b4567";

        private readonly GameFixture _game;

        public CorpseDamageHistoryTests(GameFixture game)
        {
            _game = game;
        }

        private bool Skip => !_game.Available;

        /// <summary>
        /// The widget's own grouping, run as the widget runs it. Through reflection because
        /// the panel's base class lives in an assembly the tests do not otherwise need;
        /// the method itself touches no Unity state, so an uninitialised instance will do.
        /// </summary>
        private static List<DamageStats> Group(List<DamageStats> history)
        {
            var type = PatchTargets.DamagePanel;
            var panel = FormatterServices.GetUninitializedObject(type);
            var create = type.GetMethod("CreateDamageList");
            Assert.NotNull(create);
            return (List<DamageStats>)create.Invoke(panel,
                new object[] { DamageStats.EDamageResult.Regular, history });
        }

        private static void Hit(string part, float applied, string source = BpId,
            bool blocked = false)
        {
            VictimLedger.Add("bot", new VictimLedger.Hit
            {
                Part = part,
                Label = source,
                SourceId = source,
                DamageType = (int)EDamageType.Bullet,
                AppliedHp = applied,
                RawHp = applied,
                Blocked = blocked,
            }, 64);
        }

        /// <summary>
        /// The grouping is the game's, not ours: three hits by one cartridge in a row are
        /// one line with "(3)" on it, which is the whole reason for building its history
        /// rather than drawing icons of our own.
        /// </summary>
        [Fact]
        public void Three_hits_by_one_cartridge_are_one_grouped_line()
        {
            if (Skip) return;

            VictimLedger.Clear();
            Hit("Chest", 10f);
            Hit("Chest", 12f);
            Hit("Chest", 8f);

            var history = CorpseDamageHistory.Build("bot");
            var grouped = Group(history.BodyParts[EBodyPart.Chest]);

            Assert.Single(grouped);
            Assert.Equal(3f, grouped[0].ImpactsCount);
            Assert.Equal(30f, grouped[0].Amount, 3);
            Assert.Equal(BpId, grouped[0].SourceId);
        }

        [Fact]
        public void A_different_cartridge_in_between_breaks_the_group()
        {
            if (Skip) return;

            VictimLedger.Clear();
            Hit("Chest", 10f);
            Hit("Chest", 10f, PsId);
            Hit("Chest", 10f);

            var history = CorpseDamageHistory.Build("bot");
            var grouped = Group(history.BodyParts[EBodyPart.Chest]);

            Assert.Equal(3, grouped.Count);
        }

        /// <summary>
        /// The killing hit sits in the lethal slot AND in its part's list, as in the game's
        /// own record: the widget reaches the lethal icon only through a part with a
        /// non-empty list.
        /// </summary>
        [Fact]
        public void The_killing_hit_gets_the_lethal_slot_and_stays_in_its_part()
        {
            if (Skip) return;

            VictimLedger.Clear();
            Hit("LeftArm", 15f);
            Hit("Head", 35f);
            VictimLedger.MarkLethal("bot");

            var history = CorpseDamageHistory.Build("bot");

            Assert.Equal(EBodyPart.Head, history.LethalDamagePart);
            Assert.NotNull(history.LethalDamage);
            Assert.Equal(35f, history.LethalDamage.Amount, 3);
            Assert.Single(history.BodyParts[EBodyPart.Head]);
            Assert.Single(history.BodyParts[EBodyPart.LeftArm]);
        }

        [Fact]
        public void A_blocked_hit_is_blunt()
        {
            if (Skip) return;

            VictimLedger.Clear();
            Hit("Chest", 4f, blocked: true);
            Hit("Stomach", 20f);

            var history = CorpseDamageHistory.Build("bot");

            Assert.True(history.BodyParts[EBodyPart.Chest][0].Blunt);
            Assert.False(history.BodyParts[EBodyPart.Stomach][0].Blunt);
        }

        /// <summary>
        /// Nothing on record is still a history: every real part has its (empty) list and
        /// no lethal hit is claimed. The game builds its own dictionary up front the same
        /// way, and the widget looks every part up in it.
        /// </summary>
        [Fact]
        public void An_empty_ledger_is_an_empty_history_with_every_part()
        {
            if (Skip) return;

            VictimLedger.Clear();

            var history = CorpseDamageHistory.Build("nobody");

            foreach (var part in HealthHelper.RealBodyParts)
            {
                Assert.True(history.BodyParts.ContainsKey(part), $"{part} missing");
                Assert.Empty(history.BodyParts[part]);
            }

            Assert.False(history.BodyParts.ContainsKey(EBodyPart.Common));
            Assert.Null(history.LethalDamage);
            Assert.Equal(EBodyPart.Common, history.LethalDamagePart);
        }

        /// <summary>
        /// The history is made without its constructor (which the test runtime cannot
        /// compile), so its fields are filled by hand — and that is only the whole object
        /// while these three are all it has. A field added by a game update would be left
        /// null by the ledger's history and nowhere else; this is where that shows.
        /// </summary>
        [Fact]
        public void A_damage_history_is_still_just_its_three_public_fields()
        {
            if (Skip) return;

            var fields = typeof(DamageHistory)
                .GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Select(f => f.Name)
                .OrderBy(n => n)
                .ToArray();

            Assert.Equal(new[] { "BodyParts", "LethalDamage", "LethalDamagePart" }, fields);
        }

        [Fact]
        public void A_part_the_game_does_not_know_is_skipped_rather_than_thrown()
        {
            if (Skip) return;

            VictimLedger.Clear();
            Hit("Tail", 5f);
            Hit("Common", 5f);
            Hit("Chest", 5f);

            var history = CorpseDamageHistory.Build("bot");

            Assert.Single(history.BodyParts[EBodyPart.Chest]);
        }
    }
}
