using PLATE.Client.Ballistics;
using PLATE.Server.Services;
using Xunit;

namespace PLATE.Tests
{
    /// <summary>
    /// The witness side of BABT on the client: the injury read from the backface
    /// signature a woven panel's cone leaves in the standard's clay, and the witness
    /// resolved from the book's calibration drop. Pure arithmetic, no game.
    /// </summary>
    public class BabtWitnessInjuryTests
    {
        private const double HpPerSquare = 5.3;
        private const double Cap = 5.0;
        private const double BruiseM = 0.0292;
        private const double LimitM = 0.0436;

        [Fact]
        public void The_bruise_depth_reads_as_AIS_1_and_the_standards_limit_as_AIS_4()
        {
            var bruise = BabtInjuryModel.Backface(BruiseM, BruiseM, LimitM, HpPerSquare, Cap);
            var limit = BabtInjuryModel.Backface(LimitM, BruiseM, LimitM, HpPerSquare, Cap);

            Assert.True(bruise.IsValid && limit.IsValid);
            Assert.Equal(1.0, bruise.Ais, 9);
            Assert.Equal(HpPerSquare, bruise.DamageHp, 9);
            Assert.Equal("BFS", bruise.Criterion);
            Assert.Equal(4.0, limit.Ais, 9);
            Assert.Equal(HpPerSquare * 16.0, limit.DamageHp, 9);
            Assert.Equal(1.0, limit.Severity, 9);
        }

        [Fact]
        public void The_reading_is_linear_between_and_below_the_anchors()
        {
            var half = BabtInjuryModel.Backface(BruiseM / 2, BruiseM, LimitM, HpPerSquare, Cap);
            var mid = BabtInjuryModel.Backface((BruiseM + LimitM) / 2, BruiseM, LimitM, HpPerSquare, Cap);

            Assert.Equal(0.5, half.Ais, 9);
            Assert.Equal(2.5, mid.Ais, 9);
            Assert.Equal(HpPerSquare * 6.25, mid.DamageHp, 9);
        }

        [Fact]
        public void AIS_is_capped_and_no_crater_is_no_load()
        {
            var deep = BabtInjuryModel.Backface(0.2, BruiseM, LimitM, HpPerSquare, Cap);
            var none = BabtInjuryModel.Backface(0.0, BruiseM, LimitM, HpPerSquare, Cap);

            Assert.Equal(Cap, deep.Ais, 9);
            Assert.True(none.IsValid);
            Assert.False(none.HasLoad);
            Assert.Equal(0.0, none.DamageHp);
        }

        [Fact]
        public void Bad_anchors_are_refused()
        {
            Assert.False(BabtInjuryModel.Backface(0.03, LimitM, BruiseM, HpPerSquare, Cap).IsValid);
            Assert.False(BabtInjuryModel.Backface(0.03, 0.0, LimitM, HpPerSquare, Cap).IsValid);
            Assert.False(BabtInjuryModel.Backface(double.NaN, BruiseM, LimitM, HpPerSquare, Cap).IsValid);
            Assert.False(BabtInjuryModel.Backface(0.03, BruiseM, LimitM, 0.0, Cap).IsValid);
        }

        [Fact]
        public void The_witness_is_resolved_from_the_calibration_drop_and_nothing_less()
        {
            var drop = Drop();
            Assert.True(BabtConstructionResolver.TryResolveWitness(drop, 0.0016, out var witness, out var diagnostic),
                diagnostic);
            Assert.True(witness.IsWitness);
            Assert.Equal(BabtModel.WitnessYieldPressurePa(1.0, 0.0445, 2.0, 0.019), witness.WitnessYieldPressurePa, 6);
            Assert.Equal(0.0016, witness.EffectiveContactAreaM2, 12);
            Assert.Contains("calibration drop", witness.Provenance);
            Assert.Equal(0.0, witness.WallMassKg);

            var noDent = Drop();
            noDent.IndentationMm = new AmmoDataCache.BabtParameter { Status = "Missing", Reason = "none" };
            Assert.False(BabtConstructionResolver.TryResolveWitness(noDent, 0.0016, out _, out var gap));
            Assert.Contains("indentation", gap);

            Assert.False(BabtConstructionResolver.TryResolveWitness(null, 0.0016, out _, out _));
            Assert.False(BabtConstructionResolver.TryResolveWitness(Drop(), 0.0, out _, out _));
        }

        private static AmmoDataCache.BabtWitnessProfile Drop() => new AmmoDataCache.BabtWitnessProfile
        {
            DropMassKg = Parameter(1.0),
            SphereDiameterMm = Parameter(44.5),
            DropHeightM = Parameter(2.0),
            IndentationMm = Parameter(19.0),
            Source = "synthetic calibration drop",
        };

        private static AmmoDataCache.BabtParameter Parameter(double value) => new AmmoDataCache.BabtParameter
        {
            Value = value, Status = "Estimated", Source = "synthetic",
        };
    }
}
