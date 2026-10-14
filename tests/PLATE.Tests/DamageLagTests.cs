using System;
using PLATE.Client.Ballistics;
using PLATE.Client.Overlay;
using Xunit;

namespace PLATE.Tests
{
    /// <summary>
    /// Stopping-power latency (docs/MODEL.md, "Stopping power latency"): the cap on the
    /// delay falls log-linearly with the projectile's energy between two anchors, the
    /// delay is a draw of it, and what is not a wound someone fights on through — a
    /// running condition, a fall, a self-inflicted harm, a hit the organ zones decided
    /// cannot wait — does not lag at all. Pure.
    /// </summary>
    public class DamageLagTests
    {
        private static readonly DamageLag.Anchors Shipped = new DamageLag.Anchors
        {
            LowEnergyJ = 500f,
            CapMaxS = 5f,
            HighEnergyJ = 17000f,
            CapMinS = 0.2f,
        };

        [Fact]
        public void The_anchors_are_exact()
        {
            Assert.Equal(5f, DamageLag.CapSeconds(500f, Shipped), 4);
            Assert.Equal(0.2f, DamageLag.CapSeconds(17000f, Shipped), 4);
        }

        /// <summary>Log-linear: the geometric mean of the energies is the geometric mean of the caps.</summary>
        [Fact]
        public void Between_the_anchors_the_cap_falls_log_linearly()
        {
            var mid = (float)Math.Sqrt(500.0 * 17000.0);
            Assert.Equal((float)Math.Sqrt(5.0 * 0.2), DamageLag.CapSeconds(mid, Shipped), 3);

            var last = float.MaxValue;
            foreach (var e in new[] { 500f, 800f, 1500f, 3000f, 6000f, 12000f, 17000f })
            {
                var cap = DamageLag.CapSeconds(e, Shipped);
                Assert.True(cap < last, $"{e} J");
                last = cap;
            }
        }

        [Fact]
        public void Outside_the_anchors_the_cap_holds()
        {
            Assert.Equal(5f, DamageLag.CapSeconds(150f, Shipped), 4); // a .22
            Assert.Equal(0.2f, DamageLag.CapSeconds(40000f, Shipped), 4); // past .50 BMG
        }

        /// <summary>No projectile — a blast, a blow — takes the longest cap.</summary>
        [Fact]
        public void No_energy_is_the_longest_cap()
        {
            Assert.Equal(5f, DamageLag.CapSeconds(0f, Shipped), 4);
            Assert.Equal(5f, DamageLag.CapSeconds(float.NaN, Shipped), 4);
        }

        [Fact]
        public void The_delay_is_the_draw_of_the_cap()
        {
            Assert.Equal(0f, DamageLag.DelaySeconds(500f, 0f, Shipped));
            Assert.Equal(5f, DamageLag.DelaySeconds(500f, 1f, Shipped), 4);
            Assert.Equal(2.5f, DamageLag.DelaySeconds(500f, 0.5f, Shipped), 4);
            Assert.Equal(5f, DamageLag.DelaySeconds(500f, 3f, Shipped), 4);
            Assert.Equal(0f, DamageLag.DelaySeconds(500f, -1f, Shipped));
            Assert.Equal(0f, DamageLag.DelaySeconds(500f, float.NaN, Shipped));
        }

        [Fact]
        public void Broken_anchors_lag_nothing()
        {
            var backwards = Shipped;
            backwards.HighEnergyJ = 100f;
            Assert.Equal(0f, DamageLag.CapSeconds(500f, backwards));

            var inverted = Shipped;
            inverted.CapMinS = 10f;
            Assert.Equal(0f, DamageLag.CapSeconds(500f, inverted));

            var zero = Shipped;
            zero.LowEnergyJ = 0f;
            Assert.Equal(0f, DamageLag.DelaySeconds(500f, 1f, zero));
        }

        [Fact]
        public void Only_a_wound_lags()
        {
            Assert.True(DamageLag.Applies(chronic: false, fall: false, selfInflicted: false));
            Assert.False(DamageLag.Applies(chronic: true, fall: false, selfInflicted: false));
            Assert.False(DamageLag.Applies(chronic: false, fall: true, selfInflicted: false));
            Assert.False(DamageLag.Applies(chronic: false, fall: false, selfInflicted: true));

            // the ledger's own rule for what a running condition is
            Assert.True(VictimLedger.IsChronic("HeavyBleeding"));
            Assert.False(VictimLedger.IsChronic("Bullet"));
            Assert.False(VictimLedger.IsChronic("GrenadeFragment"));
        }

        /// <summary>
        /// The zones' verdict is the decision's own flag (see CriticalZoneDecisionTests:
        /// a heart run through, a channel through any zone, a roll that fired), and the
        /// chest half of a lethal cavity wound belongs to a hit already exempt.
        /// </summary>
        [Fact]
        public void A_hit_the_zones_called_grave_does_not_lag()
        {
            Assert.False(DamageLag.Exempt(zoneNoLag: false, centralWound: false));
            Assert.True(DamageLag.Exempt(zoneNoLag: true, centralWound: false));
            Assert.True(DamageLag.Exempt(zoneNoLag: false, centralWound: true));
        }
    }
}
