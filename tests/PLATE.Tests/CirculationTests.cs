using System;
using PLATE.Client.Blood;
using Xunit;

namespace PLATE.Tests
{
    /// <summary>
    /// The circulation against Guyton's loss curve (Textbook of Medical Physiology, ch. 24,
    /// fig. 24-1) and the times the whole blood model gives for the wounds it was re-anchored
    /// on. Pure arithmetic — no game needed. The tuning is the shipped default, written out:
    /// the two fitted constants (gain, saturation) are fitted to exactly the two anchors below.
    /// </summary>
    public class CirculationTests
    {
        internal static CirculationTuning Shipped() => new CirculationTuning
        {
            StressedShare = 0.30f,
            CollapseLoss = 0.425f,
            ReflexTimeSec = 30f,
            VasoGain = 1.0f,
            BaroSaturation = 0.08f,
            CollapsePressure = 0.32f,
        };

        private static CirculationReading SteadyAtLoss(float loss) =>
            Circulation.Steady(1f - loss, Shipped());

        [Fact]
        public void A_full_body_at_rest_has_its_whole_output_and_pressure_and_no_tone()
        {
            var r = SteadyAtLoss(0f);
            Assert.Equal(1f, r.Output, 4);
            Assert.Equal(1f, r.Pressure, 4);
            Assert.Equal(0f, Circulation.SteadyTone(1f, Shipped()), 3);
        }

        /// <summary>Guyton: a tenth of the volume does almost nothing to the pressure.</summary>
        [Fact]
        public void Ten_percent_is_almost_without_effect_on_the_pressure()
        {
            Assert.True(SteadyAtLoss(0.10f).Pressure >= 0.97f);
        }

        /// <summary>The first fitted anchor: the reflexes hold the pressure to 20% (Pulse, Guyton).</summary>
        [Fact]
        public void The_pressure_is_held_to_twenty_percent()
        {
            Assert.True(SteadyAtLoss(0.20f).Pressure >= 0.95f);
        }

        /// <summary>
        /// The output falls first, the pressure after it — the reflexes are tuned to the
        /// pressure, not the output.
        /// </summary>
        [Fact]
        public void The_output_falls_before_the_pressure()
        {
            var r = SteadyAtLoss(0.20f);
            Assert.True(r.Output < 0.7f);
            Assert.True(r.Pressure > r.Output + 0.25f);
        }

        /// <summary>The second fitted anchor: half the pressure at 35% (the 45 mmHg line).</summary>
        [Fact]
        public void Half_the_pressure_is_gone_at_thirty_five_percent()
        {
            Assert.InRange(SteadyAtLoss(0.35f).Pressure, 0.45f, 0.55f);
        }

        /// <summary>Guyton: output and pressure reach nothing at 40-45% under full reflexes.</summary>
        [Fact]
        public void The_output_reaches_nothing_at_the_collapse_loss_under_full_tone()
        {
            var r = Circulation.Read(1f - 0.425f, 1f, Shipped());
            Assert.Equal(0f, r.Output, 4);
            Assert.Equal(0f, r.Pressure, 4);
        }

        /// <summary>Without the reflex the stressed volume is all there is: 30% empties it.</summary>
        [Fact]
        public void Without_the_reflex_thirty_percent_empties_the_circulation()
        {
            Assert.Equal(0f, Circulation.Read(0.70f, 0f, Shipped()).Output, 4);
            Assert.True(Circulation.Read(0.71f, 0f, Shipped()).Output > 0f);
        }

        [Fact]
        public void The_collapse_volume_is_where_full_tone_meets_the_collapse_line()
        {
            var share = Circulation.CollapseVolumeShare(Shipped());
            Assert.Equal(0.32f, Circulation.Read(share, 1f, Shipped()).Pressure, 4);
            Assert.InRange(1f - share, 0.37f, 0.39f);
        }

        /// <summary>The reflex settles where the steady tone is, at any step, and never overshoots 0..1.</summary>
        [Fact]
        public void The_reflex_settles_at_the_steady_tone_at_any_step()
        {
            foreach (var dt in new[] { 0.02f, 1f, 30f })
            {
                var tone = 0f;
                for (var t = 0f; t < 600f; t += dt)
                {
                    Circulation.Step(ref tone, 0.8f, dt, Shipped());
                    Assert.InRange(tone, 0f, 1f);
                }

                Assert.Equal(Circulation.SteadyTone(0.8f, Shipped()), tone, 2);
            }
        }

        [Fact]
        public void The_tone_lags_the_reflex_by_its_time_constant()
        {
            var tone = 0f;
            Circulation.Step(ref tone, 0.6f, 30f, Shipped()); // target is full tone here
            Assert.InRange(tone, 0.6f, 0.66f); // 1 - 1/e
        }

        [Fact]
        public void A_wound_flows_with_the_pressure_and_not_without_it()
        {
            Assert.Equal(1f, Circulation.FlowFactor(1f, 1f), 5);
            Assert.Equal(0.5f, Circulation.FlowFactor(0.5f, 1f), 5);
            Assert.Equal((float)Math.Sqrt(0.5), Circulation.FlowFactor(0.5f, 0.5f), 5);
            Assert.Equal(0f, Circulation.FlowFactor(0f, 1f));
            Assert.Equal(0f, Circulation.FlowFactor(-0.1f, 1f));
        }

        // ------------------------------------------------------------ the whole model

        /// <summary>What one untreated wound does to a body, by the shipped model.</summary>
        internal struct Outcome
        {
            public BloodDeath Death;
            public float Seconds;
            public float VolumeShare;
            public float PressureAtMinute;
            public bool Burst;
        }

        /// <summary>
        /// One wound bleeding into a 5985 ml body, the tick's order: the circulation, the
        /// wound's clot, the drain under the live output, the debt. Death disabled nowhere.
        /// </summary>
        internal static Outcome Bleed(float rateMlSec, WoundClass cls, float maxSeconds,
            Func<float, float> transfuseMlAt = null)
        {
            const float max = 5985f;
            const float output = 85f;
            const float dt = 0.05f;
            var circ = Shipped();
            var hemo = HemostasisTests.Shipped();
            var shock = ShockDebtTests.Shipped();
            var wound = new WoundFlow { Class = cls, RateMlSec = rateMlSec, StopAfterSec = 1e9f };
            var o = new Outcome();
            float cur = max, tone = 0f, clock = 0f, debt = 0f;
            for (var t = 0f; t < maxSeconds; t += dt)
            {
                if (transfuseMlAt != null)
                {
                    cur = Math.Min(max, cur + transfuseMlAt(t));
                }

                var r = Circulation.Step(ref tone, cur / max, dt, circ);
                var coag = ShockDebt.Coagulopathic(debt, shock);
                if (Hemostasis.Step(wound, r.Pressure, dt, hemo, coag) == ClotEvent.Burst)
                {
                    o.Burst = true;
                }

                wound.Share = Hemostasis.Factor(wound, hemo, coag);
                var ml = Math.Min(rateMlSec * wound.Share * Circulation.FlowFactor(r.Pressure, 1f),
                    output * r.Output) * dt;
                cur -= ml;
                clock = ShockDebt.CollapseClock(clock, r.Pressure, dt, shock);
                debt = ShockDebt.Accrue(debt, r.Output, dt, shock);
                if (Math.Abs(t - 60f) < dt / 2f)
                {
                    o.PressureAtMinute = r.Pressure;
                }

                var verdict = ShockDebt.Verdict(cur / max, 0.5f, clock, debt, shock);
                if (verdict != BloodDeath.None)
                {
                    o.Death = verdict;
                    o.Seconds = t;
                    o.VolumeShare = cur / max;
                    return o;
                }
            }

            o.Seconds = maxSeconds;
            o.VolumeShare = cur / max;
            return o;
        }

        /// <summary>
        /// An opened aorta bleeds the whole output: the circulation collapses within about
        /// a minute with two thirds of the volume still in the body — not at half of it.
        /// </summary>
        [Fact]
        public void An_opened_aorta_collapses_the_circulation_with_two_thirds_left()
        {
            var o = Bleed(85f, WoundClass.Vessel, 600f);
            Assert.Equal(BloodDeath.Collapse, o.Death);
            Assert.InRange(o.Seconds, 30f, 90f);
            Assert.InRange(o.VolumeShare, 0.6f, 0.7f);
        }

        /// <summary>The femoral without a tourniquet: the pressure holds the first minute,
        /// the collapse comes in the third.</summary>
        [Fact]
        public void An_opened_femoral_holds_a_minute_and_collapses_within_four()
        {
            var o = Bleed(6.67f * 3.5f, WoundClass.Vessel, 1200f);
            Assert.True(o.PressureAtMinute >= 0.85f, $"MAP at 1 min {o.PressureAtMinute}");
            Assert.Equal(BloodDeath.Collapse, o.Death);
            Assert.InRange(o.Seconds, 120f, 240f);
        }

        /// <summary>
        /// The liver: it falls to the pressure it clots at, closes, and the body dies of the
        /// oxygen debt within the hour (Holcomb: no survivors, mean 43 min) — not in a minute.
        /// </summary>
        [Fact]
        public void An_opened_liver_clots_and_kills_by_the_debt_within_the_hour()
        {
            var o = Bleed(3f, WoundClass.Parenchyma, 7200f);
            Assert.Equal(BloodDeath.OxygenDebt, o.Death);
            Assert.InRange(o.Seconds, 40f * 60f, 75f * 60f);
        }

        /// <summary>Faster is worse: the faster wound leaves no less in the body at death.</summary>
        [Fact]
        public void A_faster_wound_dies_with_no_less_blood_left()
        {
            var aorta = Bleed(85f, WoundClass.Vessel, 600f);
            var femoral = Bleed(23f, WoundClass.Vessel, 1200f);
            Assert.True(aorta.VolumeShare >= femoral.VolumeShare);
        }

        /// <summary>
        /// Raising the pressure of a body whose vessel has clotted tears the clot off —
        /// hypotensive resuscitation follows from the model, nobody wrote it.
        /// </summary>
        [Fact]
        public void A_transfusion_onto_a_clotted_vessel_tears_the_clot()
        {
            // the liver has clotted well before half an hour; four bags in ten seconds then
            var untouched = Bleed(3f, WoundClass.Parenchyma, 2400f);
            Assert.False(untouched.Burst);

            var o = Bleed(3f, WoundClass.Parenchyma, 2400f,
                t => t > 1800f && t < 1810f ? 10f : 0f);
            Assert.True(o.Burst);
        }
    }
}
