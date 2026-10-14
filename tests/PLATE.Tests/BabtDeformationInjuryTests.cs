using PLATE.Client.Ballistics;
using Xunit;

namespace PLATE.Tests
{
    /// <summary>
    /// Blunt injury from deformation criteria: the anchors are stated at AIS 4, the hit
    /// points follow the AIS squares. Pure arithmetic, no game.
    /// </summary>
    public class BabtDeformationInjuryTests
    {
        private const double HpPerSquare = 5.3;
        private const double Cap = 5.0;

        private static BabtInjuryModel.Anchors Anchors() => new BabtInjuryModel.Anchors
        {
            ThoraxVcAis4 = 1.0,
            ThoraxCompressionAis4 = 0.40,
            AbdomenVcAis4 = 1.98,
            AbdomenCompressionAis4 = 0.437,
            AbdomenForceAis4N = 6730,
        };

        [Fact]
        public void The_anchor_values_read_as_AIS_4_and_a_full_chest()
        {
            var byViscous = BabtInjuryModel.Deformation(true, 1.0, 0.0, 0.0, Anchors(), HpPerSquare, Cap);
            var byCompression = BabtInjuryModel.Deformation(true, 0.0, 0.40, 0.0, Anchors(), HpPerSquare, Cap);
            var byForce = BabtInjuryModel.Deformation(false, 0.0, 0.0, 6730, Anchors(), HpPerSquare, Cap);

            Assert.Equal(4.0, byViscous.Ais, 9);
            Assert.Equal("VC", byViscous.Criterion);
            Assert.Equal(4.0, byCompression.Ais, 9);
            Assert.Equal("C", byCompression.Criterion);
            Assert.Equal(4.0, byForce.Ais, 9);
            Assert.Equal("F", byForce.Criterion);
            Assert.Equal(HpPerSquare * 16.0, byViscous.DamageHp, 9);
            Assert.Equal(1.0, byViscous.Severity, 9);
        }

        [Fact]
        public void Hit_points_follow_the_AIS_squares()
        {
            var ais2 = BabtInjuryModel.Deformation(true, 0.5, 0.0, 0.0, Anchors(), HpPerSquare, Cap);
            var ais1 = BabtInjuryModel.Deformation(true, 0.25, 0.0, 0.0, Anchors(), HpPerSquare, Cap);

            Assert.Equal(2.0, ais2.Ais, 9);
            Assert.Equal(HpPerSquare * 4.0, ais2.DamageHp, 9);
            Assert.Equal(1.0, ais1.Ais, 9);
            Assert.Equal(HpPerSquare, ais1.DamageHp, 9);
            Assert.Equal(0.5, ais2.Severity, 9);
        }

        [Fact]
        public void The_worse_thoracic_criterion_decides()
        {
            var slowDeep = BabtInjuryModel.Deformation(true, 0.1, 0.30, 0.0, Anchors(), HpPerSquare, Cap);
            var fastShallow = BabtInjuryModel.Deformation(true, 0.8, 0.05, 0.0, Anchors(), HpPerSquare, Cap);

            Assert.Equal("C", slowDeep.Criterion);
            Assert.Equal(3.0, slowDeep.Ais, 9);
            Assert.Equal("VC", fastShallow.Criterion);
            Assert.Equal(3.2, fastShallow.Ais, 9);
        }

        /// <summary>The chest does not read force; the abdomen reads all three at its own anchors.</summary>
        [Fact]
        public void The_abdomen_reads_its_own_anchors_and_the_force()
        {
            var chest = BabtInjuryModel.Deformation(true, 0.0, 0.0, 20000, Anchors(), HpPerSquare, Cap);
            var abdomenByVc = BabtInjuryModel.Deformation(false, 0.99, 0.1, 0.0, Anchors(), HpPerSquare, Cap);
            var abdomenByForce = BabtInjuryModel.Deformation(false, 0.2, 0.1, 3365, Anchors(), HpPerSquare, Cap);

            Assert.False(chest.HasLoad);
            Assert.Equal(2.0, abdomenByVc.Ais, 9);
            Assert.Equal("VC", abdomenByVc.Criterion);
            Assert.Equal(2.0, abdomenByForce.Ais, 9);
            Assert.Equal("F", abdomenByForce.Criterion);
        }

        [Fact]
        public void AIS_is_capped_and_nothing_moving_is_no_load()
        {
            var extreme = BabtInjuryModel.Deformation(true, 10.0, 2.0, 0.0, Anchors(), HpPerSquare, Cap);
            var still = BabtInjuryModel.Deformation(true, 0.0, 0.0, 0.0, Anchors(), HpPerSquare, Cap);

            Assert.Equal(Cap, extreme.Ais, 9);
            Assert.Equal(HpPerSquare * Cap * Cap, extreme.DamageHp, 9);
            Assert.True(still.IsValid);
            Assert.False(still.HasLoad);
            Assert.Equal(0.0, still.DamageHp);
        }

        [Fact]
        public void Bad_anchors_are_refused()
        {
            var noVc = Anchors();
            noVc.ThoraxVcAis4 = 0.0;
            Assert.False(BabtInjuryModel.Deformation(true, 0.5, 0.1, 0.0, noVc, HpPerSquare, Cap).IsValid);
            Assert.False(BabtInjuryModel.Deformation(true, double.NaN, 0.1, 0.0, Anchors(), HpPerSquare, Cap).IsValid);
        }
    }
}
