using PLATE.Client.Overlay;
using Xunit;

namespace PLATE.Tests
{
    /// <summary>
    /// The after-raid cards of the dead: the blood is a copy that stays as it was, a widget's
    /// controller finds its card by reference and nothing else does, a card retaken keeps the
    /// controller a shown widget was built with. Pure data — no game.
    /// </summary>
    [Collection(LedgerCollection.Name)]
    public class AftermathTests
    {
        private static BloodSnapshot Blood(float[] ext)
        {
            return new BloodSnapshot(2100f, 5000f, 3.5f, true, ext, new[] { 0f, 40f },
                new[] { 12f, -1f }, new[] { 30f, -1f }, new[] { 4f, 0f });
        }

        [Fact]
        public void The_blood_copy_equals_its_source_and_shares_no_array()
        {
            var ext = new[] { 250f, 0f };
            var snap = Blood(ext);

            Assert.Equal(2100f, snap.Cur);
            Assert.Equal(5000f, snap.Max);
            Assert.Equal(3.5f, snap.DrainMlSec);
            Assert.True(snap.Dead);
            Assert.Equal(new[] { 250f, 0f }, snap.LostExternalMl);
            Assert.Equal(new[] { 0f, 40f }, snap.LostInternalMl);
            Assert.Equal(new[] { 12f, -1f }, snap.BleedSince);
            Assert.Equal(new[] { 30f, -1f }, snap.BleedLast);
            Assert.Equal(new[] { 4f, 0f }, snap.PartRateAtLast);

            ext[0] = 999f;
            Assert.Equal(250f, snap.LostExternalMl[0]);
            Assert.NotSame(ext, snap.LostExternalMl);
        }

        [Fact]
        public void A_missing_array_reads_as_empty()
        {
            var snap = new BloodSnapshot(0f, 0f, 0f, false, null, null, null, null, null);

            Assert.Empty(snap.LostExternalMl);
            Assert.Empty(snap.BleedLast);
            Assert.Null(BloodSnapshot.Of(null));
        }

        [Fact]
        public void A_controller_finds_its_card_by_reference_only()
        {
            Aftermath.Clear();
            var controller = new object();
            var card = Aftermath.Capture(new Aftermath.Card { Id = "bot", Name = "Bot" });
            card.Controller = controller;
            Aftermath.Capture(new Aftermath.Card { Id = "other" });

            Assert.Same(card, Aftermath.ByController(controller));
            Assert.Null(Aftermath.ByController(new object()));
            Assert.Null(Aftermath.ByController(null));
            Assert.Same(card, Aftermath.Get("bot"));
            Assert.Null(Aftermath.Get("nobody"));
            Assert.Null(Aftermath.Get(null));
            Assert.Equal(2, Aftermath.Count);

            Aftermath.Clear();
            Assert.Null(Aftermath.Get("bot"));
            Assert.Null(Aftermath.ByController(controller));
            Assert.Empty(Aftermath.Ids);
        }

        /// <summary>A death is taken twice (at Kill and a frame on); the second must not orphan a shown widget.</summary>
        [Fact]
        public void A_card_retaken_keeps_the_controller_of_a_shown_widget()
        {
            Aftermath.Clear();
            var controller = new object();
            Aftermath.Capture(new Aftermath.Card { Id = "bot" }).Controller = controller;

            var again = Aftermath.Capture(new Aftermath.Card { Id = "bot", Name = "settled" });

            Assert.Same(again, Aftermath.Get("bot"));
            Assert.Same(again, Aftermath.ByController(controller));
            Assert.Null(Aftermath.Capture(new Aftermath.Card()));
            Assert.Null(Aftermath.Capture(null));
            Aftermath.Clear();
        }

        /// <summary>
        /// The player's after-raid health is the game's, built after the raid: the first
        /// controller after the raid's end binds to the player's card, once, and only when
        /// there is a card to bind; a new raid forgets it all.
        /// </summary>
        [Fact]
        public void The_players_card_binds_the_first_controller_after_the_raid_once()
        {
            Aftermath.Clear();
            Aftermath.AwaitPlayerController();
            Assert.False(Aftermath.AwaitingPlayerController); // no card, nothing to wait for
            Assert.Null(Aftermath.BindPlayer(new object()));

            Aftermath.Capture(new Aftermath.Card { Id = "bot" });
            var me = Aftermath.Capture(new Aftermath.Card { Id = "me", IsPlayer = true });
            Assert.Same(me, Aftermath.Player);

            Aftermath.AwaitPlayerController();
            Assert.True(Aftermath.AwaitingPlayerController);
            var afterRaid = new object();
            Assert.Same(me, Aftermath.BindPlayer(afterRaid));
            Assert.Same(me, Aftermath.ByController(afterRaid));

            // the menu's controller later is someone else's business
            Assert.False(Aftermath.AwaitingPlayerController);
            Assert.Null(Aftermath.BindPlayer(new object()));
            Assert.Same(me, Aftermath.ByController(afterRaid));

            Aftermath.Clear();
            Assert.Null(Aftermath.Player);
            Assert.Null(Aftermath.ByController(afterRaid));
        }

        [Fact]
        public void Destroyed_parts_are_read_within_bounds()
        {
            var card = new Aftermath.Card { Destroyed = new[] { false, true } };

            Assert.False(card.IsDestroyed((EBodyPart)0));
            Assert.True(card.IsDestroyed((EBodyPart)1));
            Assert.False(card.IsDestroyed((EBodyPart)7));
            Assert.False(new Aftermath.Card().IsDestroyed((EBodyPart)1));
        }
    }
}
