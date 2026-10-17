using System.Collections.Generic;
using EFT;
using PLATE.Client.Blood;

namespace PLATE.Client.Overlay
{
    /// <summary>
    /// The blood books of one body, copied: what the blood tooltip reads. A dead body's
    /// blood no longer changes, and the live state is cleared with the raid — which may
    /// happen before or after anything else notices the raid is over — so a body shown
    /// after the raid is shown from a copy taken while it was still there.
    /// </summary>
    internal sealed class BloodSnapshot
    {
        public readonly float Cur;
        public readonly float Max;
        public readonly float DrainMlSec;
        public readonly bool Dead;
        public readonly float[] LostExternalMl;
        public readonly float[] LostInternalMl;
        public readonly float[] BleedSince;
        public readonly float[] BleedLast;
        public readonly float[] PartRateAtLast;

        /// <summary>Mean arterial pressure over the resting one — the second resource beside the volume.</summary>
        public readonly float Pressure;

        public BloodSnapshot(float cur, float max, float drainMlSec, bool dead,
            float[] lostExternalMl, float[] lostInternalMl, float[] bleedSince,
            float[] bleedLast, float[] partRateAtLast, float pressure = 1f)
        {
            Pressure = pressure;
            Cur = cur;
            Max = max;
            DrainMlSec = drainMlSec;
            Dead = dead;
            LostExternalMl = Copy(lostExternalMl);
            LostInternalMl = Copy(lostInternalMl);
            BleedSince = Copy(bleedSince);
            BleedLast = Copy(bleedLast);
            PartRateAtLast = Copy(partRateAtLast);
        }

        /// <summary>The state as it is now; null when there is none (blood off, never tracked).</summary>
        public static BloodSnapshot Of(BloodState s)
        {
            return s == null
                ? null
                : new BloodSnapshot(s.Cur, s.Max, s.DrainMlSec, s.Dead, s.LostExternalMl,
                    s.LostInternalMl, s.BleedSince, s.BleedLast, s.PartRateAtLast, s.Pressure);
        }

        private static float[] Copy(float[] source)
        {
            return source == null ? new float[0] : (float[])source.Clone();
        }
    }

    /// <summary>
    /// A body as it was when it died, kept past the raid for the after-raid kill list: the
    /// health in the game's own profile form (<see cref="Profile.HealthInfo"/> — the form the
    /// game builds its own after-raid health from), which parts were destroyed (the profile
    /// form does not say), and the blood. The hits stay in <see cref="VictimLedger"/>, which
    /// keeps the victims that have a card here (<see cref="VictimLedger.Retain"/>).
    ///
    /// The player has a card too (<see cref="Card.IsPlayer"/>), retaken through the raid:
    /// the game builds the player's after-raid health itself, and the card only adds what
    /// the game drops — the mod's statuses, the blood books, the ledger kept for it — once
    /// it is bound to that controller (<see cref="BindPlayer"/>).
    ///
    /// Pure data: nothing here holds the body, the world or a widget. Keyed by profile id —
    /// the kill list names its victims by it. Lives until the next raid starts.
    /// </summary>
    internal static class Aftermath
    {
        internal sealed class Card
        {
            public string Id;
            public string Name;
            public string Side;
            public Profile.HealthInfo Health;

            /// <summary>Destroyed, by <see cref="EBodyPart"/>; a part outside it was not.</summary>
            public bool[] Destroyed;

            /// <summary>Null when the blood system did not track this body.</summary>
            public BloodSnapshot Blood;

            /// <summary>What the game's after-raid health controller is built with; opaque here.</summary>
            public object Skills;

            /// <summary>When it died, game time — for the diagnostics.</summary>
            public float DiedAt;

            /// <summary>
            /// The mod's statuses it carried, as after-raid effect names by part: the profile
            /// form keeps only restorable effects, and none of these is one.
            /// </summary>
            public List<KeyValuePair<EBodyPart, string>> ModEffects;

            /// <summary>
            /// The player's own card: no health of its own (the game builds the player's
            /// after-raid health itself, and that is the one shown) — only what the game does
            /// not carry over: the statuses, the blood, the ledger kept for it.
            /// </summary>
            public bool IsPlayer;

            /// <summary>
            /// The health controller the screen built from this card, while one is shown: by
            /// it the widget's hooks know whose card a widget is showing.
            /// </summary>
            public object Controller;

            public bool IsDestroyed(EBodyPart part)
            {
                var i = (int)part;
                return Destroyed != null && i >= 0 && i < Destroyed.Length && Destroyed[i];
            }
        }

        private static readonly Dictionary<string, Card> Cards = new Dictionary<string, Card>();

        /// <summary>Takes (or retakes — a death is captured again a frame later) the card of <paramref name="card"/>.Id.</summary>
        public static Card Capture(Card card)
        {
            if (card?.Id == null)
            {
                return null;
            }

            if (Cards.TryGetValue(card.Id, out var old) && old.Controller != null)
            {
                card.Controller = old.Controller;
            }

            Cards[card.Id] = card;
            return card;
        }

        public static Card Get(string id)
        {
            return id != null && Cards.TryGetValue(id, out var card) ? card : null;
        }

        /// <summary>The card a controller was built from, by reference; null for any other controller.</summary>
        public static Card ByController(object controller)
        {
            if (controller == null)
            {
                return null;
            }

            foreach (var card in Cards.Values)
            {
                if (ReferenceEquals(card.Controller, controller))
                {
                    return card;
                }
            }

            return null;
        }

        public static IEnumerable<string> Ids => Cards.Keys;

        public static int Count => Cards.Count;

        /// <summary>The player's own card of the raid just over, if one was taken.</summary>
        public static Card Player
        {
            get
            {
                foreach (var card in Cards.Values)
                {
                    if (card.IsPlayer)
                    {
                        return card;
                    }
                }

                return null;
            }
        }

        /// <summary>
        /// The raid is over and the game is about to build the player's after-raid health:
        /// the next controller it hands its item context belongs to the player's card
        /// (<see cref="BindPlayer"/>). Set at the raid's end, used once.
        /// </summary>
        public static bool AwaitingPlayerController { get; private set; }

        public static void AwaitPlayerController()
        {
            AwaitingPlayerController = Player != null;
        }

        /// <summary>
        /// The player's after-raid controller is <paramref name="controller"/>; the card
        /// answers for it from now on. Null when nothing was awaited.
        /// </summary>
        public static Card BindPlayer(object controller)
        {
            var card = AwaitingPlayerController && controller != null ? Player : null;
            AwaitingPlayerController = false;
            if (card != null)
            {
                card.Controller = controller;
            }

            return card;
        }

        /// <summary>A raid starts: the last one's dead are no longer anyone's to look at.</summary>
        public static void Clear()
        {
            Cards.Clear();
            AwaitingPlayerController = false;
        }
    }
}
