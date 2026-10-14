using System;

namespace PLATE.Client.Ballistics
{
    /// <summary>
    /// Adapts net work on the body to the existing game's contact-bruise HP scale.
    /// This is a gameplay mapping, not a clinically calibrated injury criterion.
    /// Projectile energy lost in armor must not be supplied as body work.
    /// </summary>
    internal static class BabtInjuryModel
    {
        internal struct Result
        {
            public bool IsValid;
            public bool HasLoad;
            public double DamageHp;
            public double BodyWorkJ;
            public double BluntCriterion;
            public double Severity;
            public double EffectiveDiameterCm;
            public string Diagnostic;
        }

        /// <summary>
        /// Uses the same E / EnergyCapPerHp law as ClientWoundModel's sub-threshold
        /// contact branch. There is no permanent wound channel, 2 HP floor or 40 HP
        /// ceiling. Area affects the legacy effects criterion; the mechanical body
        /// calculation has already accounted for area when obtaining net body work.
        /// Net work excludes armor dissipation and energy returned to the plate.
        /// </summary>
        internal static Result Evaluate(double bodyWorkJ, double contactAreaM2,
            double bodyMassKg, double wallThicknessCm, double energyPerHp,
            double bc1, double bc2)
        {
            if (!Finite(bodyWorkJ) || bodyWorkJ < 0 ||
                !Positive(contactAreaM2) || !Positive(bodyMassKg) ||
                !Positive(wallThicknessCm) || !Positive(energyPerHp) ||
                !Finite(bc1) || !Finite(bc2) || bc2 <= bc1)
            {
                return new Result { Diagnostic = "invalid body-work or injury-scale input" };
            }

            var diameterCm = 200.0 * Math.Sqrt(contactAreaM2 / Math.PI);
            var damage = bodyWorkJ / energyPerHp;
            if (!Positive(diameterCm) || !Finite(damage))
            {
                return new Result { Diagnostic = "injury-scale input exceeds numeric range" };
            }

            // BC is undefined at zero work. HasLoad=false makes that explicit and
            // prevents an otherwise valid zero-energy event from producing effects.
            var bc = bodyWorkJ > 0
                ? Math.Log(bodyWorkJ) - Math.Log(bodyMassKg) / 3.0 -
                  Math.Log(wallThicknessCm) - Math.Log(diameterCm)
                : 0.0;
            var severity = bodyWorkJ > 0
                ? Math.Max(0.0, Math.Min(1.0, (bc - bc1) / (bc2 - bc1)))
                : 0.0;

            return new Result
            {
                IsValid = true,
                HasLoad = bodyWorkJ > 0,
                DamageHp = damage,
                BodyWorkJ = bodyWorkJ,
                BluntCriterion = bc,
                Severity = severity,
                EffectiveDiameterCm = diameterCm,
                Diagnostic = "estimated mechanics; existing contact-bruise HP scale; " +
                             "legacy BC effects are not a clinical BABT calibration",
            };
        }

        internal struct DeformationResult
        {
            public bool IsValid;
            public bool HasLoad;

            /// <summary>Estimated Abbreviated Injury Scale of the blunt injury, continuous.</summary>
            public double Ais;

            /// <summary>AIS over the anchor AIS, clamped to one: where the hit sits in the effects band.</summary>
            public double Severity;

            public double DamageHp;

            /// <summary>Which criterion decided: VC, C or F.</summary>
            public string Criterion;

            public string Diagnostic;
        }

        /// <summary>The values each criterion reads as AIS 4, per region.</summary>
        internal struct Anchors
        {
            /// <summary>Thoracic Viscous Criterion at AIS 4, m/s (Viano &amp; Lau 1988: 1.0).</summary>
            public double ThoraxVcAis4;

            /// <summary>Thoracic compression fraction at AIS 4 (Kroell: 0.40).</summary>
            public double ThoraxCompressionAis4;

            /// <summary>Abdominal Viscous Criterion at AIS 4, m/s (Viano et al. 1989: 1.98).</summary>
            public double AbdomenVcAis4;

            /// <summary>Abdominal compression fraction at AIS 4 (Viano et al. 1989: 0.437).</summary>
            public double AbdomenCompressionAis4;

            /// <summary>Peak force on the abdomen at AIS 4, N (Viano et al. 1989: 6730).</summary>
            public double AbdomenForceAis4N;

            public bool IsValid =>
                Positive(ThoraxVcAis4) && Positive(ThoraxCompressionAis4) &&
                Positive(AbdomenVcAis4) && Positive(AbdomenCompressionAis4) &&
                Positive(AbdomenForceAis4N);
        }

        /// <summary>The AIS the anchor thresholds are stated at.</summary>
        internal const double AnchorAis = 4.0;

        /// <summary>
        /// Blunt injury from how the body wall actually moved, not from how much energy
        /// was spent somewhere near it. The thorax is read by the Viscous Criterion
        /// (compression velocity times compression fraction, Lau and Viano) and by the
        /// compression fraction itself (Kroell), whichever says worse — a fast shallow
        /// blow and a slow deep one are both injuries. The abdomen is read by the same two
        /// at their own anchors and by the peak force on the body, the three Viano et al.
        /// (1989) correlated their lateral abdominal injuries with. Each criterion is
        /// scaled by the value its literature reads as AIS 4, so an estimated AIS comes
        /// out linearly and the hit points follow the AIS squares the organ zones are
        /// scored on.
        /// </summary>
        internal static DeformationResult Deformation(bool thorax, double viscousCriterionMps,
            double compressionFraction, double peakForceN, Anchors anchors,
            double hpPerAisSquare, double aisCap)
        {
            if (!Finite(viscousCriterionMps) || !Finite(compressionFraction) ||
                !Finite(peakForceN) || !anchors.IsValid ||
                !Positive(hpPerAisSquare) || !Positive(aisCap))
            {
                return new DeformationResult { Diagnostic = "invalid deformation or anchor input" };
            }

            var byViscous = Math.Max(0.0, viscousCriterionMps) /
                            (thorax ? anchors.ThoraxVcAis4 : anchors.AbdomenVcAis4);
            var byCompression = Math.Max(0.0, compressionFraction) /
                                (thorax ? anchors.ThoraxCompressionAis4 : anchors.AbdomenCompressionAis4);
            var byForce = thorax ? 0.0 : Math.Max(0.0, peakForceN) / anchors.AbdomenForceAis4N;
            var ratio = Math.Max(byViscous, Math.Max(byCompression, byForce));
            var criterion = ratio == byViscous ? "VC" : ratio == byCompression ? "C" : "F";

            var ais = Math.Min(aisCap, AnchorAis * ratio);
            return new DeformationResult
            {
                IsValid = true,
                HasLoad = ais > 0,
                Ais = ais,
                Severity = Math.Max(0.0, Math.Min(1.0, ais / AnchorAis)),
                DamageHp = hpPerAisSquare * ais * ais,
                Criterion = criterion,
                Diagnostic = thorax
                    ? "thorax: max(VC, compression) against their AIS 4 anchors; HP from AIS squares"
                    : "abdomen: max(VC, compression, force) against their AIS 4 anchors; HP from AIS squares",
            };
        }

        /// <summary>
        /// Blunt injury behind a woven panel from the backface signature its cone left in
        /// the witness — the measure the soft-armour standard is written in, because the
        /// pendulum chain and its criteria read a load the width of a face, not of a cone.
        /// Linear in the depth: the mean depth of the field cases that bruised reads as
        /// AIS 1, the mean depth of those that injured more as AIS 4 — the standard's own
        /// limit, where Prather's goats put a few per cent of lethality.
        /// </summary>
        internal static DeformationResult Backface(double backfaceSignatureM, double bfsAis1M,
            double bfsAis4M, double hpPerAisSquare, double aisCap)
        {
            if (!Finite(backfaceSignatureM) || !Positive(bfsAis1M) || !Positive(bfsAis4M) ||
                bfsAis4M <= bfsAis1M || !Positive(hpPerAisSquare) || !Positive(aisCap))
            {
                return new DeformationResult { Diagnostic = "invalid backface signature or anchor input" };
            }

            var depth = Math.Max(0.0, backfaceSignatureM);
            var ais = depth <= bfsAis1M
                ? depth / bfsAis1M
                : 1.0 + (AnchorAis - 1.0) * (depth - bfsAis1M) / (bfsAis4M - bfsAis1M);
            ais = Math.Min(aisCap, ais);
            return new DeformationResult
            {
                IsValid = true,
                HasLoad = ais > 0,
                Ais = ais,
                Severity = Math.Max(0.0, Math.Min(1.0, ais / AnchorAis)),
                DamageHp = hpPerAisSquare * ais * ais,
                Criterion = "BFS",
                Diagnostic = "witness: backface signature against the bruise and standard-limit depths; HP from AIS squares",
            };
        }

        private static bool Positive(double value) => Finite(value) && value > 0;
        private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
