using PLATE.Client.Blood;
using Xunit;

namespace PLATE.Tests
{
    /// <summary>
    /// The two deaths of a failing circulation: the collapse under the vasomotor line and
    /// the oxygen debt of irreversible shock (Dunham 1991; Rixen &amp; Siegel 2005).
    /// </summary>
    public class ShockDebtTests
    {
        internal static ShockTuning Shipped() => new ShockTuning
        {
            RestingVo2MlKgMin = 3.5f,
            CriticalDeliveryShare = 0.5f,
            LethalDebtMlKg = 113.5f,
            CoagulopathyDebtShare = 0.5f,
            CollapsePressure = 0.32f,
            CollapseTimeSec = 10f,
        };

        /// <summary>
        /// Rixen &amp; Siegel: swine bled of 25 ml/kg (some 36% at 70 ml/kg) ran up
        /// 122 ± 23 ml/kg of debt in an hour. The same body, held at that loss.
        /// </summary>
        [Fact]
        public void A_body_held_at_a_third_lost_runs_up_the_measured_debt_in_an_hour()
        {
            var output = Circulation.Steady(1f - 25f / 70f, CirculationTests.Shipped()).Output;
            var debt = 0f;
            for (var s = 0; s < 3600; s++)
            {
                debt = ShockDebt.Accrue(debt, output, 1f, Shipped());
            }

            Assert.InRange(debt, 122f - 23f, 122f + 23f);
        }

        [Fact]
        public void Nothing_is_owed_while_the_delivery_is_above_the_critical_share()
        {
            Assert.Equal(0f, ShockDebt.Accrue(0f, 0.5f, 60f, Shipped()));
            Assert.Equal(0f, ShockDebt.Accrue(0f, 1f, 60f, Shipped()));
        }

        [Fact]
        public void With_no_delivery_the_whole_resting_use_is_owed()
        {
            Assert.Equal(3.5f, ShockDebt.Accrue(0f, 0f, 60f, Shipped()), 4);
            Assert.Equal(1.75f, ShockDebt.Accrue(0f, 0.25f, 60f, Shipped()), 4);
        }

        /// <summary>
        /// The debt follows the output, which falls before the pressure: a body at 20% loss,
        /// its pressure held, is not yet in debt; at 35%, on the 45 mmHg line, it is.
        /// </summary>
        [Fact]
        public void The_debt_starts_where_the_output_halves_not_where_the_pressure_does()
        {
            var circ = CirculationTests.Shipped();
            Assert.Equal(0f, ShockDebt.Accrue(0f, Circulation.Steady(0.80f, circ).Output, 60f,
                Shipped()));
            Assert.True(ShockDebt.Accrue(0f, Circulation.Steady(0.65f, circ).Output, 60f,
                Shipped()) > 0f);
        }

        [Fact]
        public void The_coagulopathy_acts_from_half_the_lethal_debt()
        {
            Assert.False(ShockDebt.Coagulopathic(56f, Shipped()));
            Assert.True(ShockDebt.Coagulopathic(56.75f, Shipped()));
        }

        [Fact]
        public void The_collapse_clock_runs_under_the_line_and_starts_over_above_it()
        {
            var clock = 0f;
            for (var i = 0; i < 9; i++)
            {
                clock = ShockDebt.CollapseClock(clock, 0.3f, 1f, Shipped());
            }

            Assert.Equal(9f, clock);
            Assert.Equal(BloodDeath.None, ShockDebt.Verdict(0.62f, 0.5f, clock, 0f, Shipped()));
            Assert.Equal(0f, ShockDebt.CollapseClock(clock, 0.33f, 1f, Shipped()));
            clock = ShockDebt.CollapseClock(clock, 0.3f, 1f, Shipped());
            Assert.Equal(BloodDeath.Collapse, ShockDebt.Verdict(0.62f, 0.5f, clock, 0f, Shipped()));
        }

        [Fact]
        public void The_verdict_names_each_death_and_the_backstop_last()
        {
            var t = Shipped();
            Assert.Equal(BloodDeath.OxygenDebt, ShockDebt.Verdict(0.7f, 0.5f, 0f, 113.5f, t));
            Assert.Equal(BloodDeath.Volume, ShockDebt.Verdict(0.5f, 0.5f, 0f, 0f, t));
            Assert.Equal(BloodDeath.Collapse, ShockDebt.Verdict(0.5f, 0.5f, 10f, 200f, t));
            Assert.Equal(BloodDeath.None, ShockDebt.Verdict(0.9f, 0.5f, 0f, 0f, t));
        }
    }
}
