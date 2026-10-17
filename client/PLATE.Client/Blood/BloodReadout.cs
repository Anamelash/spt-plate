using System;
using System.Collections.Generic;
using System.Globalization;

namespace PLATE.Client.Blood
{
    /// <summary>How the volume is written out.</summary>
    public enum BloodUnits
    {
        /// <summary>Absolute volume: "4500/5000 ml".</summary>
        Milliliters,

        /// <summary>Share of the range: "90%".</summary>
        Percent,

        /// <summary>Absolute volume in litres, three digits: "4.50/5.00 L".</summary>
        Liters,
    }

    /// <summary>What the readout's zero means.</summary>
    public enum BloodRange
    {
        /// <summary>
        /// The whole body. Zero is an empty body — a state that never arrives, because
        /// death comes at the threshold around half of it.
        /// </summary>
        FullVolume,

        /// <summary>
        /// Only the part that can be lost. Zero is the death point, so the reading is
        /// what is left to lose rather than what is in there.
        /// </summary>
        UsableVolume,
    }

    /// <summary>
    /// What the blood panel says, worked out from numbers alone.
    ///
    /// No Unity types and no EFT types on purpose — same reason as
    /// <see cref="Ballistics.Anatomy"/>. Everything here is decidable at a desk: whether
    /// a rate counts as bleeding, how long is left at that rate, how the volume reads.
    /// The view below it only positions the strings this returns and picks the colours,
    /// so a wrong countdown is a failing test rather than something noticed in a raid.
    ///
    /// Formatting is invariant-culture throughout. The game runs on whatever locale the
    /// machine has, and a decimal comma in "3,2 ml/s" would be a locale-dependent HUD.
    /// </summary>
    internal static class BloodReadout
    {
        /// <summary>
        /// Below this the rate would print as "0 ml/s", so there is nothing to say: no
        /// rate, no countdown. Tied to the one-decimal format used for it.
        /// </summary>
        public const float RateEpsilon = 0.05f;

        /// <summary>Where the readout stands, as fractions of maximum volume.</summary>
        internal struct Thresholds
        {
            /// <summary>Below this the volume reads as a warning.</summary>
            public float Warning;

            /// <summary>The death point — the floor of the usable range.</summary>
            public float Death;

            /// <summary>The next boundary below the current tier — what the countdown runs to.</summary>
            public float Next;

            /// <summary>What that boundary is called: "T1".."T3", or "OUT" for the death point.</summary>
            public string NextLabel;
        }

        /// <summary>How the player asked for it to be written.</summary>
        internal struct Format
        {
            public BloodUnits Units;
            public BloodRange Range;
        }

        /// <summary>
        /// One frame of the panel, in the pieces it is printed in. Kept apart rather than
        /// pre-joined because the view colours them differently — the volume carries the
        /// warning colour, the rest is muted behind it.
        /// </summary>
        internal struct Lines
        {
            /// <summary>The reading itself: "4500", "4.50" or "90%".</summary>
            public string Volume;

            /// <summary>What it is out of: "5000 ml" or "5.00 L". Empty when the units are a share already.</summary>
            public string Capacity;

            /// <summary>The ATLS tier: "T2".</summary>
            public string Tag;

            /// <summary>Loss rate: "3.2 ml/s". Empty when nothing is draining.</summary>
            public string Rate;

            /// <summary>Countdown: "T3 in 41s". Empty when there is nothing to count to.</summary>
            public string Estimate;

            /// <summary>Blood is measurably leaving the body.</summary>
            public bool Bleeding;

            /// <summary>Volume is under the warning threshold.</summary>
            public bool Warning;

            /// <summary>The mean pressure in percent of the resting one: "93". Empty when none
            /// was given.</summary>
            public string Pressure;

            /// <summary>What the pressure is out of: "100". Empty with the pressure.</summary>
            public string PressureMax;

            /// <summary>The pressure is under the shock line.</summary>
            public bool Shock;
        }

        /// <summary>The pressure's full scale: percent of the resting pressure.</summary>
        private const float Percent = 100f;

        /// <param name="pressureShare">The mean pressure over the resting one; null leaves the line out.</param>
        /// <param name="shockShare">Below this share the pressure reads as shock.</param>
        public static Lines Build(float cur, float max, int tier, float drainMlSec,
            Thresholds thresholds, Format format, float? pressureShare = null, float shockShare = 0f)
        {
            var lines = new Lines
            {
                Tag = "T" + tier.ToString(CultureInfo.InvariantCulture),
                Rate = string.Empty,
                Estimate = string.Empty,
                Capacity = string.Empty,
                Pressure = string.Empty,
                PressureMax = string.Empty,
            };

            if (pressureShare.HasValue)
            {
                var p = NonNegative(pressureShare.Value);
                lines.Pressure = Whole(p * Percent);
                lines.PressureMax = Whole(Percent);
                lines.Shock = p < shockShare;
            }

            // A zero or negative capacity is not a state to render around: no fraction of
            // it means anything, so the panel says what it knows and claims nothing else.
            if (max <= 0f)
            {
                lines.Volume = format.Units == BloodUnits.Percent ? "0%"
                    : format.Units == BloodUnits.Liters ? Liters(0f) : "0";
                return lines;
            }

            // The usable range starts at the death point rather than at an empty body:
            // the blood below that threshold is never available to lose, and counting it
            // makes a lethal reading look like half a tank.
            var death = Clamp01(thresholds.Death);
            var floor = format.Range == BloodRange.UsableVolume ? max * death : 0f;
            var shownMax = max - floor;
            var shownCur = cur - floor;
            if (shownCur < 0f)
            {
                shownCur = 0f;
            }

            if (format.Units == BloodUnits.Percent)
            {
                var share = shownMax > 0f ? shownCur / shownMax * 100f : 0f;
                lines.Volume = Whole(share) + "%";
            }
            else if (format.Units == BloodUnits.Liters)
            {
                lines.Volume = Liters(shownCur);
                lines.Capacity = Liters(shownMax) + " L";
            }
            else
            {
                lines.Volume = Whole(shownCur);
                lines.Capacity = Whole(shownMax) + " ml";
            }

            lines.Warning = cur <= max * thresholds.Warning;
            lines.Bleeding = drainMlSec >= RateEpsilon;

            if (!lines.Bleeding)
            {
                return lines;
            }

            lines.Rate = drainMlSec.ToString("0.#", CultureInfo.InvariantCulture) + " ml/s";

            // Already past the boundary we would be counting to — which happens for a
            // frame or two before the tier catches up. A countdown to something behind
            // you is worse than none.
            var remaining = cur - max * thresholds.Next;
            if (remaining > 0f)
            {
                lines.Estimate = thresholds.NextLabel + " in " + Clock(remaining / drainMlSec);
            }

            return lines;
        }

        /// <summary>
        /// Blood lost per body part, one line each, in the order the names come in:
        /// <c>LeftLeg -850 ml (ext 600, int 250)</c>. Parts that lost nothing a whole
        /// millilitre would show are left out, and so is whichever side of the split is
        /// zero — a leg that only bled outside reads "(ext 850)".
        ///
        /// It is a history, not the current state: a tourniquet stops a line growing and
        /// never takes it away, which is what makes it worth reading after the fight.
        ///
        /// The words are the caller's to give — the ledger's block writes them in the
        /// client's language and puts the unit in its title, so it passes no
        /// <paramref name="unit"/>; the numbers stay invariant either way.
        /// </summary>
        public static List<string> PartLosses(IReadOnlyList<string> names,
            IReadOnlyList<float> externalMl, IReadOnlyList<float> internalMl,
            string extWord = "ext", string intWord = "int", string unit = "ml",
            string splitSeparator = ", ")
        {
            var lines = new List<string>();
            if (names == null || externalMl == null || internalMl == null)
            {
                return lines;
            }

            var n = Math.Min(names.Count, Math.Min(externalMl.Count, internalMl.Count));
            for (var i = 0; i < n; i++)
            {
                var ext = NonNegative(externalMl[i]);
                var inner = NonNegative(internalMl[i]);
                var total = Whole(ext + inner);
                if (total == "0")
                {
                    continue;
                }

                var split = new List<string>(2);
                if (Whole(ext) != "0")
                {
                    split.Add(extWord + " " + Whole(ext));
                }

                if (Whole(inner) != "0")
                {
                    split.Add(intWord + " " + Whole(inner));
                }

                lines.Add(names[i] + " -" + total +
                          (string.IsNullOrEmpty(unit) ? "" : " " + unit) +
                          (split.Count > 0
                              ? " (" + string.Join(splitSeparator, split.ToArray()) + ")"
                              : ""));
            }

            return lines;
        }

        public const float MlPerLiter = 1000f;

        /// <summary>
        /// Millilitres as litres to the hundredth, "d.dd": 5985 → "5.99", 450 → "0.45".
        /// Rounded half up on whole centilitres, so a midpoint does not fall to the float
        /// below it (5.985 L is 5.98499… as a float).
        /// </summary>
        public static string Liters(float ml)
        {
            var cl = (long)Math.Round(NonNegative(ml) / 10.0, MidpointRounding.AwayFromZero);
            return (cl / 100).ToString(CultureInfo.InvariantCulture) + "." +
                   (cl % 100).ToString("00", CultureInfo.InvariantCulture);
        }

        private static float NonNegative(float value)
        {
            return float.IsNaN(value) || float.IsInfinity(value) || value < 0f ? 0f : value;
        }

        /// <summary>Seconds as a countdown: "41s" close in, "2:15" further out.</summary>
        public static string Clock(float seconds)
        {
            if (seconds < 0f)
            {
                seconds = 0f;
            }

            if (seconds < 60f)
            {
                return Whole(seconds) + "s";
            }

            var whole = (int)seconds;
            return (whole / 60).ToString(CultureInfo.InvariantCulture) + ":" +
                   (whole % 60).ToString("00", CultureInfo.InvariantCulture);
        }

        private static float Clamp01(float value)
        {
            return value < 0f ? 0f : value > 1f ? 1f : value;
        }

        private static string Whole(float value)
        {
            return value.ToString("0", CultureInfo.InvariantCulture);
        }
    }
}
