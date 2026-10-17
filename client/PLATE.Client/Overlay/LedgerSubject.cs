using EFT;
using PLATE.Client.Blood;

namespace PLATE.Client.Overlay
{
    /// <summary>
    /// Whose health a widget shows, as the ledger's screen half needs it: the profile id the
    /// ledger is keyed by, a name for the diagnostics, whether the body is alive, and its
    /// blood. In raid that is a player — the player's own tab, a corpse being searched; after
    /// the raid there is no player left, and a body on the kill list is its
    /// <see cref="Aftermath.Card"/>.
    /// </summary>
    internal sealed class LedgerSubject
    {
        public readonly string Id;
        public readonly string Name;

        /// <summary>The player in raid; null after it.</summary>
        public readonly Player Player;

        /// <summary>The after-raid card; null in raid.</summary>
        public readonly Aftermath.Card Card;

        private LedgerSubject(string id, string name, Player player, Aftermath.Card card)
        {
            Id = id;
            Name = name;
            Player = player;
            Card = card;
        }

        public static LedgerSubject Of(Player player)
        {
            return player?.ProfileId == null
                ? null
                : new LedgerSubject(player.ProfileId, OverlayHud.NameOf(player), player, null);
        }

        public static LedgerSubject Of(Aftermath.Card card)
        {
            return card?.Id == null ? null : new LedgerSubject(card.Id, card.Name, null, card);
        }

        /// <summary>A card is a dead body; a player is alive as long as its controller says so.</summary>
        public bool Alive => Card == null && Player != null && Player.HealthController != null &&
                             Player.HealthController.IsAlive;

        /// <summary>The blood as it is now (a player) or as it was at death (a card); null when untracked.</summary>
        public BloodSnapshot Blood => Card != null ? Card.Blood : BloodSnapshot.Of(PlateBloodManager.Get(Id));
    }
}
