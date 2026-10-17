using PLATE.Client.Blood;
using Xunit;

namespace PLATE.Tests
{
    /// <summary>
    /// The clot and the dying light bleed against their anchors: the Ivy bleeding time for
    /// a light bleed, Bickell's untreated aortotomy and Stern's resuscitation pressures for a
    /// vessel. The shipped defaults, written out.
    /// </summary>
    public class HemostasisTests
    {
        internal static HemostasisTuning Shipped() => new HemostasisTuning
        {
            OozeShortestHp = 3f,
            OozeShortestSec = 120f,
            OozeLongestHp = 30f,
            OozeLongestSec = 480f,
            OozeStoppedAt = 0.05f,
            ClotPressure = 0.45f,
            RebleedPressure = 0.75f,
            ClotTimeSec = 180f,
            ClotResidual = 0.1f,
            CoagulopathyFactor = 2f,
        };

        [Fact]
        public void A_light_bleed_stops_linearly_in_the_damage_between_two_and_eight_minutes()
        {
            var t = Shipped();
            Assert.Equal(120f, Hemostasis.OozeStopSeconds(3f, t), 3);
            Assert.Equal(480f, Hemostasis.OozeStopSeconds(30f, t), 3);
            Assert.Equal(300f, Hemostasis.OozeStopSeconds(16.5f, t), 3);
            Assert.Equal(120f, Hemostasis.OozeStopSeconds(0f, t), 3);
            Assert.Equal(480f, Hemostasis.OozeStopSeconds(200f, t), 3);
            Assert.Equal(120f, Hemostasis.OozeStopSeconds(float.NaN, t), 3);
        }

        /// <summary>Lets a light bleed run at resting pressure; returns ml lost and seconds bled.</summary>
        private static (float Ml, float Seconds) Ooze(float damage)
        {
            var t = Shipped();
            var w = new WoundFlow
            {
                Class = WoundClass.Ooze,
                RateMlSec = 0.8f,
                StopAfterSec = Hemostasis.OozeStopSeconds(damage, t),
            };
            const float dt = 0.1f;
            var ml = 0f;
            while (!w.Stopped && w.Age < 3600f)
            {
                Hemostasis.Step(w, 1f, dt, t, false);
                ml += w.RateMlSec * Hemostasis.Factor(w, t, false) * dt;
            }

            return (ml, w.Age);
        }

        /// <summary>Ivy: 1-9 min. It stops on its own, and nobody bleeds out of it.</summary>
        [Fact]
        public void A_light_bleed_stops_by_itself_after_a_few_hundred_millilitres_at_most()
        {
            var graze = Ooze(3f);
            var deep = Ooze(30f);
            Assert.InRange(graze.Seconds, 119f, 121f);
            Assert.InRange(deep.Seconds, 479f, 481f);
            Assert.True(deep.Ml <= 250f, $"{deep.Ml} ml");
            Assert.True(graze.Ml < deep.Ml);
        }

        [Fact]
        public void The_light_bleed_decays_to_the_stopped_share_at_its_stop_time()
        {
            var t = Shipped();
            var w = new WoundFlow { Class = WoundClass.Ooze, StopAfterSec = 200f };
            Assert.Equal(1f, Hemostasis.Factor(w, t, false), 4);
            w.Age = 100f;
            Assert.Equal((float)System.Math.Sqrt(0.05), Hemostasis.Factor(w, t, false), 4);
            w.Age = 200f;
            Assert.Equal(0.05f, Hemostasis.Factor(w, t, false), 4);
            Assert.Equal(ClotEvent.Stopped, Hemostasis.Step(w, 1f, 0.1f, t, false));
            Assert.Equal(0f, Hemostasis.Factor(w, t, false));
        }

        /// <summary>
        /// Bickell: a 4 mm aortotomy held near 40 mmHg without fluids — every animal alive at
        /// 120 min. Under the clot line the vessel closes to the leak and stays closed.
        /// </summary>
        [Fact]
        public void A_vessel_under_the_clot_line_closes_and_holds_for_two_hours()
        {
            var t = Shipped();
            var w = new WoundFlow { Class = WoundClass.Vessel };
            var events = 0;
            for (var s = 0f; s < 7200f; s += 0.5f)
            {
                if (Hemostasis.Step(w, 0.40f, 0.5f, t, false) != ClotEvent.None)
                {
                    events++;
                }
            }

            Assert.Equal(1, events); // forming, once — never burst
            Assert.Equal(1f, w.Clot, 4);
            Assert.Equal(0.1f, Hemostasis.Factor(w, t, false), 4);
        }

        [Fact]
        public void The_clot_takes_its_time_to_close()
        {
            var t = Shipped();
            var w = new WoundFlow { Class = WoundClass.Vessel };
            Assert.Equal(ClotEvent.Forming, Hemostasis.Step(w, 0.4f, 90f, t, false));
            Assert.Equal(0.55f, Hemostasis.Factor(w, t, false), 4); // half way to the leak
        }

        /// <summary>Stern: resuscitation to 80 mmHg tore the clots, 60 did not.</summary>
        [Fact]
        public void A_high_pressure_tears_the_clot_and_a_moderate_one_does_not()
        {
            var t = Shipped();
            var held = new WoundFlow { Class = WoundClass.Vessel, Clot = 1f };
            Assert.Equal(ClotEvent.None, Hemostasis.Step(held, 0.65f, 1f, t, false));
            Assert.Equal(1f, held.Clot);

            var torn = new WoundFlow { Class = WoundClass.Vessel, Clot = 1f };
            Assert.Equal(ClotEvent.Burst, Hemostasis.Step(torn, 0.86f, 1f, t, false));
            Assert.Equal(1f, Hemostasis.Factor(torn, t, false));
        }

        [Fact]
        public void A_vessel_bleeds_in_full_while_the_pressure_is_above_the_clot_line()
        {
            var t = Shipped();
            var w = new WoundFlow { Class = WoundClass.Vessel };
            for (var s = 0; s < 600; s++)
            {
                Hemostasis.Step(w, 0.6f, 1f, t, false);
            }

            Assert.Equal(1f, Hemostasis.Factor(w, t, false));
        }

        [Fact]
        public void A_torn_organ_seals_completely()
        {
            var t = Shipped();
            var w = new WoundFlow { Class = WoundClass.Parenchyma, Clot = 1f };
            Assert.Equal(0f, Hemostasis.Factor(w, t, false));
            Assert.Equal(0f, Hemostasis.Factor(w, t, true)); // even in coagulopathy
        }

        /// <summary>Brohi: in deep shock the clot forms slower and holds worse.</summary>
        [Fact]
        public void The_coagulopathy_doubles_the_clot_time_and_the_leak()
        {
            var t = Shipped();
            var w = new WoundFlow { Class = WoundClass.Vessel };
            Hemostasis.Step(w, 0.4f, 180f, t, true);
            Assert.Equal(0.5f, w.Clot, 4);

            var closed = new WoundFlow { Class = WoundClass.Vessel, Clot = 1f };
            Assert.Equal(0.2f, Hemostasis.Factor(closed, t, true), 4);
        }
    }
}
