namespace PLATE.Client.Blood
{
    /// <summary>
    /// Where the excess of a hit goes once it has emptied the part it struck: the pure
    /// half of "Damage overflow" (config section 3). No Unity and no health controller,
    /// so every route is checked arithmetically; SurvivabilityPatches applies it.
    ///
    /// Vanilla takes the damage beyond the part's remaining HP, multiplies it by a factor
    /// of the source (arms 0.7, legs 1.0, stomach 1.5) and spreads it over every surviving
    /// part in proportion to its maximum, each receiving part taking its own multiplier
    /// (0.7 on every part). A belly that is already black therefore passes every later
    /// hit on to the head and the limbs whole. The modes decide which parts receive the
    /// excess and how much of it lands. A share is what lands in total, so the stomach's
    /// vanilla 1.5 × 0.7 reads as 105%, and the defaults reproduce vanilla exactly.
    ///
    /// Only arms, legs and stomach are governed — they are the parts that can be
    /// destroyed without killing. Destroying the head or the thorax ends the body, so
    /// their excess exists only under Prevent death: the full modes leave it as the game
    /// has it, the routed ones drop it (it has no single neighbour to go to).
    /// </summary>
    internal static class DamageOverflow
    {
        /// <summary>What the share settings are written in.</summary>
        internal const float PercentPerUnit = 100f;

        internal enum Action
        {
            /// <summary>Leave the game's own value.</summary>
            Vanilla,

            /// <summary>This part receives nothing.</summary>
            Drop,

            /// <summary>Vanilla's distribution over every surviving part, with our share in
            /// total (<see cref="SpreadLoss"/>).</summary>
            Spread,

            /// <summary>This part is the only receiver and takes the whole share
            /// (<see cref="DirectLoss"/>).</summary>
            Direct,
        }

        internal readonly struct Route
        {
            public readonly Action Action;

            /// <summary>Fraction of the excess that lands: over all receivers for Spread,
            /// on this one for Direct. Zero otherwise.</summary>
            public readonly float Share;

            public Route(Action action, float share = 0f)
            {
                Action = action;
                Share = share;
            }
        }

        /// <summary>The three per-source shares, as fractions of the excess.</summary>
        internal readonly struct Shares
        {
            public readonly float Arms;
            public readonly float Legs;
            public readonly float Stomach;

            public Shares(float arms, float legs, float stomach)
            {
                Arms = arms;
                Legs = legs;
                Stomach = stomach;
            }

            public static Shares FromPercent(float arms, float legs, float stomach)
            {
                return new Shares(arms / PercentPerUnit, legs / PercentPerUnit,
                    stomach / PercentPerUnit);
            }
        }

        private static bool IsArm(EBodyPart part)
        {
            return part == EBodyPart.LeftArm || part == EBodyPart.RightArm;
        }

        private static bool IsLeg(EBodyPart part)
        {
            return part == EBodyPart.LeftLeg || part == EBodyPart.RightLeg;
        }

        /// <summary>The share a source sends at all; null for a part the modes do not
        /// govern (head, thorax).</summary>
        internal static float? SourceShare(EBodyPart source, Shares shares)
        {
            if (IsArm(source))
            {
                return shares.Arms;
            }

            if (IsLeg(source))
            {
                return shares.Legs;
            }

            return source == EBodyPart.Stomach ? shares.Stomach : (float?)null;
        }

        /// <summary>The part a source is attached to: arm to thorax, leg to the pelvis
        /// (which the game counts as stomach), stomach to thorax.</summary>
        internal static EBodyPart? Neighbour(EBodyPart source)
        {
            if (IsArm(source) || source == EBodyPart.Stomach)
            {
                return EBodyPart.Chest;
            }

            return IsLeg(source) ? EBodyPart.Stomach : (EBodyPart?)null;
        }

        /// <summary>
        /// What the excess from <paramref name="source"/> does to <paramref name="receiver"/>.
        /// <paramref name="stomachDestroyed"/> is the stomach's state when the hit landed,
        /// read once by the caller: the game destroys parts in the middle of spreading, and
        /// a route that changed halfway through would charge the thorax as well.
        ///
        /// Nearest stops at the attached part. When a leg's attached part, the stomach, is
        /// already destroyed, Nearest stops the excess there — the thorax never feels a
        /// leg — and NearestCascade passes it on to the thorax at both shares, the same
        /// thing a hit on the destroyed stomach itself does.
        /// </summary>
        internal static Route Decide(DamageOverflowMode mode, EBodyPart source,
            EBodyPart receiver, bool stomachDestroyed, Shares shares)
        {
            switch (mode)
            {
                case DamageOverflowMode.FullVanilla:
                    return new Route(Action.Vanilla);

                case DamageOverflowMode.FullCustom:
                    var spread = SourceShare(source, shares);
                    return spread.HasValue
                        ? new Route(Action.Spread, spread.Value)
                        : new Route(Action.Vanilla);

                case DamageOverflowMode.Nearest:
                case DamageOverflowMode.NearestCascade:
                    var share = SourceShare(source, shares);
                    var target = Neighbour(source);
                    if (!share.HasValue || !target.HasValue)
                    {
                        return new Route(Action.Drop);
                    }

                    var landing = share.Value;
                    if (target.Value == EBodyPart.Stomach && stomachDestroyed)
                    {
                        if (mode != DamageOverflowMode.NearestCascade)
                        {
                            return new Route(Action.Drop);
                        }

                        target = EBodyPart.Chest;
                        landing *= shares.Stomach;
                    }

                    return receiver == target.Value
                        ? new Route(Action.Direct, landing)
                        : new Route(Action.Drop);

                case DamageOverflowMode.Torso:
                    return source == EBodyPart.Stomach && receiver == EBodyPart.Chest
                        ? new Route(Action.Direct, shares.Stomach)
                        : new Route(Action.Drop);

                default:
                    return new Route(Action.Drop);
            }
        }

        /// <summary>
        /// One receiver's loss under Spread: vanilla's distribution — the receiver's weight
        /// (maximum × its received multiplier) over the weight of every surviving part
        /// except the source — carrying <paramref name="share"/> of the excess in total.
        /// </summary>
        internal static float SpreadLoss(float excess, float share, float weight,
            float totalWeight)
        {
            return totalWeight > 0f ? excess * share * weight / totalWeight : 0f;
        }

        /// <summary>The single receiver's loss under Direct.</summary>
        internal static float DirectLoss(float excess, float share)
        {
            return excess * share;
        }

        /// <summary>
        /// One receiver's loss under the game's own spread, as ApplyDamage computes it:
        /// the excess times the source's OverDamageFactor, shared by maximum over the
        /// maxima of every surviving part but the source, times what the receiver takes
        /// of what spills into it. For the spill the game never got to compute — a part
        /// whose health was still waiting on a delayed hit when the next one arrived.
        /// </summary>
        internal static float VanillaLoss(float excess, float sourceFactor, float receiverMax,
            float receiverMultiplier, float sumMax)
        {
            return sumMax > 0f ? excess * sourceFactor * receiverMax / sumMax * receiverMultiplier : 0f;
        }
    }
}
