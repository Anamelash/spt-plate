using PLATE.Client;
using PLATE.Client.Ballistics;
using Xunit;

namespace PLATE.Tests
{
    /// <summary>
    /// The smallest damage a hit deals (docs/MODEL.md, "Ceiling and the contact case"):
    /// each component — wound, behind-armour blow — below the threshold is nothing; at
    /// and above it, untouched; a lethal floor is never cut.
    /// </summary>
    public class HitDamageFloorTests : IClassFixture<GameFixture>
    {
        private readonly GameFixture _game;

        public HitDamageFloorTests(GameFixture game)
        {
            _game = game;
        }

        [Theory]
        [InlineData(0.1f, 0f)]
        [InlineData(0.99f, 0f)]
        [InlineData(1f, 1f)]
        [InlineData(1.4f, 1.4f)]
        [InlineData(37f, 37f)]
        [InlineData(0f, 0f)]
        public void Below_one_point_is_no_damage(float asked, float dealt)
        {
            Assert.Equal(dealt, HitDamageFloor.Apply(asked, 1f));
        }

        /// <summary>
        /// The components are judged apart: a 0.3 HP blow does not ride on a 5 HP wound,
        /// and a 0.6 HP wound is not rescued by a 0.6 HP blow beside it.
        /// </summary>
        [Fact]
        public void Wound_and_blow_are_judged_apart()
        {
            Assert.Equal(5f, HitDamageFloor.Apply(5f, 1f) + HitDamageFloor.Apply(0.3f, 1f));
            Assert.Equal(0f, HitDamageFloor.Apply(0.6f, 1f) + HitDamageFloor.Apply(0.6f, 1f));
        }

        /// <summary>A fatal wound to a part with half a point left is still a death.</summary>
        [Fact]
        public void A_lethal_floor_is_never_cut()
        {
            Assert.Equal(0.5f, HitDamageFloor.Apply(0.5f, 1f, lethal: true));
        }

        [Fact]
        public void A_zero_threshold_is_off()
        {
            Assert.Equal(0.2f, HitDamageFloor.Apply(0.2f, 0f));
        }

        [Fact]
        public void The_threshold_ships_at_one_point()
        {
            if (!_game.Available) return;
            Assert.Equal(1f, PlateClientConfig.MinimumHitDamageHp.Value);
        }
    }
}
