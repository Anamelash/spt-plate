namespace PLATE.Client.Ballistics
{
    /// <summary>
    /// The smallest damage a hit deals — docs/MODEL.md, "Ceiling and the contact case".
    /// A hit's health is the sum of two components, the wound and the behind-armour
    /// blow, and each is judged on its own: below the threshold (one HP by default, the
    /// game's own unit) it is no damage at all. The hit still happens — it is recorded,
    /// it rolls its bleeding, it winds — only the fraction of a health point it would
    /// have taken is not taken. A lethal wound is never cut: when an organ zone floors
    /// the damage to what the part had left, that is a death, whatever the remainder.
    ///
    /// Pure: no game types.
    /// </summary>
    internal static class HitDamageFloor
    {
        /// <summary>One component after the threshold.</summary>
        public static float Apply(float hp, float minimumHp, bool lethal = false)
        {
            if (lethal || !(minimumHp > 0f))
            {
                return hp;
            }

            return hp < minimumHp ? 0f : hp;
        }
    }
}
