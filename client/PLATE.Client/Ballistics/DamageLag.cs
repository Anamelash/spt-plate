using System;

namespace PLATE.Client.Ballistics
{
    /// <summary>
    /// Stopping-power latency — docs/MODEL.md, "Blood and trauma", "Stopping power
    /// latency". Outside the central nervous system there is no instant incapacitation:
    /// a man shot through the heart has seconds of purposeful activity left (DiMaio), and
    /// one shot through the lung or the gut has more. The game takes a hit's health at
    /// once, so the mod lets the hit happen — the wound, the bleeding, the pain, the
    /// reaction — and delays only the moment the body gives the health up.
    ///
    /// The delay is a draw between zero and a cap, and the cap falls with the energy the
    /// projectile brought, log-linearly between two anchors: a service pistol's few
    /// hundred joules leave the most time, a heavy rifle's thousands almost none. The
    /// anchors are a deliberate simplification — there is no published curve of
    /// incapacitation time against energy — and are config. A hit that reached the brain,
    /// the cord or the heart, or crossed any organ zone, is not delayed at all.
    ///
    /// Pure: no Unity, no game types. The patch layer hands in the energy, the draw and
    /// what the hit was.
    /// </summary>
    internal static class DamageLag
    {
        /// <summary>The two anchors of the cap, from config.</summary>
        internal struct Anchors
        {
            /// <summary>Energy at which the cap is longest, J (a service pistol).</summary>
            public float LowEnergyJ;

            /// <summary>The cap there, s — also the cap of a hit with no projectile.</summary>
            public float CapMaxS;

            /// <summary>Energy at which the cap is shortest, J (a heavy rifle).</summary>
            public float HighEnergyJ;

            /// <summary>The cap there, s.</summary>
            public float CapMinS;

            public bool Valid => LowEnergyJ > 0f && HighEnergyJ > LowEnergyJ &&
                                 CapMaxS > 0f && CapMinS > 0f && CapMinS <= CapMaxS;
        }

        /// <summary>
        /// The longest delay a hit of this energy can have, s:
        /// <c>cap = CapMax · (CapMin/CapMax)^clamp01(ln(E/E_lo) / ln(E_hi/E_lo))</c>.
        /// No energy (a blast, a blow) takes the longest cap; invalid anchors take none.
        /// </summary>
        public static float CapSeconds(float energyJ, in Anchors a)
        {
            if (!a.Valid)
            {
                return 0f;
            }

            if (!(energyJ > 0f))
            {
                return a.CapMaxS;
            }

            var t = (float)(Math.Log(energyJ / a.LowEnergyJ) / Math.Log(a.HighEnergyJ / a.LowEnergyJ));
            t = Math.Max(0f, Math.Min(1f, t));
            return a.CapMaxS * (float)Math.Pow(a.CapMinS / a.CapMaxS, t);
        }

        /// <summary>The delay of one hit, s: its draw <paramref name="u"/> (0..1) of the cap.</summary>
        public static float DelaySeconds(float energyJ, float u, in Anchors a)
        {
            var draw = float.IsNaN(u) ? 0f : Math.Max(0f, Math.Min(1f, u));
            return draw * CapSeconds(energyJ, a);
        }

        /// <summary>
        /// Whether a hit of this kind can lag at all. A running condition's tick
        /// (bleeding, dehydration) is not a hit; a fall and a self-inflicted harm are not
        /// a wound someone fights on through — they land as the game lands them.
        /// </summary>
        public static bool Applies(bool chronic, bool fall, bool selfInflicted)
        {
            return !chronic && !fall && !selfInflicted;
        }

        /// <summary>
        /// Whether this particular hit is exempt: the organ zones decided something that
        /// cannot wait (death, a channel through a zone, a roll that fired), or it is the
        /// chest half of a lethal cavity wound, which belongs to a hit already exempt.
        /// </summary>
        public static bool Exempt(bool zoneNoLag, bool centralWound)
        {
            return zoneNoLag || centralWound;
        }
    }
}
