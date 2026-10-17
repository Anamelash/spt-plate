namespace PLATE.Client.Blood
{
    /// <summary>The constants of <see cref="ShockDebt"/>, read from the config by the caller.</summary>
    internal struct ShockTuning
    {
        /// <summary>Oxygen used at rest, ml/kg/min.</summary>
        public float RestingVo2MlKgMin;

        /// <summary>Share of the resting output below which the oxygen use falls with the delivery.</summary>
        public float CriticalDeliveryShare;

        /// <summary>Oxygen debt that kills, ml/kg.</summary>
        public float LethalDebtMlKg;

        /// <summary>Share of the lethal debt from which the blood stops clotting.</summary>
        public float CoagulopathyDebtShare;

        /// <summary>Pressure share below which the vasomotor centre fails.</summary>
        public float CollapsePressure;

        /// <summary>Seconds below that line before death.</summary>
        public float CollapseTimeSec;
    }

    /// <summary>How the circulation killed.</summary>
    internal enum BloodDeath
    {
        None,

        /// <summary>More than the backstop share of the volume gone.</summary>
        Volume,

        /// <summary>The pressure stayed under the vasomotor line — the quick death.</summary>
        Collapse,

        /// <summary>The oxygen debt reached the lethal one — the slow death of shock.</summary>
        OxygenDebt,
    }

    /// <summary>
    /// What a failing circulation does to the body (docs/MODEL.md, Blood and trauma →
    /// Shock): a pressure under the vasomotor line kills within seconds; an output under
    /// the critical delivery runs up an oxygen debt that kills over the minutes to hours
    /// of irreversible shock. Arithmetic only, checked at a desk.
    /// </summary>
    internal static class ShockDebt
    {
        /// <summary>Seconds in a minute — the debt's rate is per minute, the tick per second.</summary>
        private const float SecondsPerMinute = 60f;

        /// <summary>
        /// The debt one step adds, ml/kg: the resting use times how far the delivery is
        /// below the critical share. Above it the tissues extract what they need and nothing
        /// is owed. A debt is never paid back within a raid.
        /// </summary>
        public static float Accrue(float debtMlKg, float outputShare, float dt, in ShockTuning t)
        {
            var delivery = t.CriticalDeliveryShare > 0f ? outputShare / t.CriticalDeliveryShare : 1f;
            var shortfall = delivery >= 1f ? 0f : 1f - (delivery < 0f ? 0f : delivery);
            return debtMlKg + t.RestingVo2MlKgMin * shortfall * dt / SecondsPerMinute;
        }

        /// <summary>The blood no longer clots as it should: the debt has passed the coagulopathy share.</summary>
        public static bool Coagulopathic(float debtMlKg, in ShockTuning t)
        {
            return debtMlKg >= t.LethalDebtMlKg * t.CoagulopathyDebtShare;
        }

        /// <summary>
        /// One step of the collapse clock: it runs while the pressure is under the line and
        /// starts over the moment it is not. Returns the new clock.
        /// </summary>
        public static float CollapseClock(float clockSec, float pressure, float dt, in ShockTuning t)
        {
            return pressure < t.CollapsePressure ? clockSec + dt : 0f;
        }

        /// <summary>Which death, if any, the circulation has reached.</summary>
        public static BloodDeath Verdict(float volumeShare, float deathShare, float collapseClockSec,
            float debtMlKg, in ShockTuning t)
        {
            if (collapseClockSec >= t.CollapseTimeSec && collapseClockSec > 0f)
            {
                return BloodDeath.Collapse;
            }

            if (debtMlKg >= t.LethalDebtMlKg)
            {
                return BloodDeath.OxygenDebt;
            }

            return volumeShare <= deathShare ? BloodDeath.Volume : BloodDeath.None;
        }
    }
}
