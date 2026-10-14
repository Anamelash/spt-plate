using PLATE.Server.Services;
using Xunit;
using Xunit.Abstractions;

namespace PLATE.Server.Tests;

/// <summary>
/// The witness a woven panel's cone is read against: the rigid-plastic clay of the
/// backface-signature standard, its yield pressure derived from the standard's own
/// calibration drop, charging that pressure per volume the cone displaces and giving
/// nothing back. The crater depth is the backface signature. A plate's pendulum chain
/// reads a load the width of a face; a cone a few centimetres wide is read here.
/// </summary>
public class BabtWitnessTests
{
    private readonly ITestOutputHelper _output;

    public BabtWitnessTests(ITestOutputHelper output)
    {
        _output = output;
    }

    /// <summary>
    /// The calibration drop closes on itself: the pressure derived from it times the
    /// spherical cap the sphere displaced is exactly the energy the sphere arrived with,
    /// and it lands where clay does — about a megapascal.
    /// </summary>
    [Fact]
    public void The_yield_pressure_reproduces_the_calibration_drop()
    {
        const double mass = 1.0, diameter = 0.0445, height = 2.0, dent = 0.019;
        var pressure = BabtModel.WitnessYieldPressurePa(mass, diameter, height, dent);
        var cap = System.Math.PI * dent * dent * (3.0 * diameter / 2.0 - dent) / 3.0;

        Assert.Equal(mass * BabtModel.StandardGravityMps2 * height, pressure * cap, 9);
        Assert.InRange(pressure, 0.5e6, 3e6);
        Assert.Equal(0.0, BabtModel.WitnessYieldPressurePa(mass, diameter, height, 0.0));
        Assert.Equal(0.0, BabtModel.WitnessYieldPressurePa(mass, diameter, height, diameter * 2));
    }

    /// <summary>
    /// The standard's own shot: 9 mm FMJ, 8.0 g at 436 m/s, on a panel of the areal mass
    /// the raid's class-2 vests carry (0.376 kg over 0.30 by 0.25 m, about 5 kg/m²,
    /// the IIIA class). The signature lands where the standard sees these shots: well
    /// under its 44 mm limit and above the depth below which the field cases it was
    /// checked against left no mark worth a report.
    /// </summary>
    [Fact]
    public void The_standards_9_mm_shot_leaves_the_signature_the_standard_sees()
    {
        var response = Stop(0.0080, 0.0090, 436, 0.376, Numerics(), out _);

        _output.WriteLine(Describe("NIJ IIIA 9 mm 8.0 g at 436 m/s on 0.376 kg", response));
        Assert.True(response.IsValid && response.BodyWorkConverged, response.Reason);
        Assert.InRange(response.BackfaceSignatureMm, 15, 44);
    }

    /// <summary>
    /// The rounds the raid capped: 9x19 at 415-465 m/s stopped by class-2 woven panels of
    /// 0.15 and 0.38 kg, and .45 ACP AP at 293 m/s. Each leaves a crater, all of the
    /// witness's work is plastic, and both ledgers close — momentum into the witness is
    /// the panel's momentum that is gone.
    /// </summary>
    [Theory]
    [InlineData(0.0054, 0.0090, 435, 0.376)]
    [InlineData(0.00518, 0.0090, 465, 0.15)]
    [InlineData(0.0138, 0.01151, 293, 0.339)]
    [InlineData(0.0036, 0.00562, 197, 0.15)]
    public void A_stopped_round_leaves_its_signature_in_the_witness(double massKg, double diameterM,
        double speedMps, double panelMassKg)
    {
        var response = Stop(massKg, diameterM, speedMps, panelMassKg, Numerics(), out var impulse);

        _output.WriteLine(Describe($"{massKg * 1000:0.##} g at {speedMps} m/s on {panelMassKg} kg", response));
        Assert.True(response.IsValid && response.BodyWorkConverged, response.Reason);
        Assert.Equal(BabtModel.Kinematics.Cone, response.Kinematics);
        Assert.True(response.BackfaceSignatureMm > 0, "the cone left no crater");
        Assert.Equal(response.BackfaceSignatureMm, response.BodyCompressionMaxMm, 9);
        Assert.True(response.WitnessDissipationJ > 0, "the witness took no work");
        Assert.Equal(0.0, response.ViscousCriterionMps);
        Assert.Equal(0.0, response.BodyRetainedMechanicalEnergyJ);
        Assert.InRange(System.Math.Abs(response.MomentumBalanceErrorNs), 0, RoundOff * impulse);
        // the panel bounces off the witness on its membrane, so the witness may take more
        // than the round's impulse — a ball off a wall takes up to twice its own
        Assert.True(response.FoundationImpulseNs > 0, "the witness took no impulse");
        Assert.InRange(response.FoundationImpulseNs, 0, 2 * impulse * (1 + RoundOff));
    }

    /// <summary>A faster round of the same mass goes deeper; the same round on a heavier panel, shallower.</summary>
    [Fact]
    public void Deeper_for_a_faster_round_and_shallower_behind_a_heavier_panel()
    {
        var slow = Stop(0.0054, 0.0090, 350, 0.376, Numerics(), out _);
        var fast = Stop(0.0054, 0.0090, 435, 0.376, Numerics(), out _);
        var heavy = Stop(0.0054, 0.0090, 435, 0.60, Numerics(), out _);

        Assert.True(slow.IsValid && fast.IsValid && heavy.IsValid);
        Assert.True(fast.BackfaceSignatureMm > slow.BackfaceSignatureMm,
            $"{fast.BackfaceSignatureMm:G6} against {slow.BackfaceSignatureMm:G6}");
        Assert.True(heavy.BackfaceSignatureMm < fast.BackfaceSignatureMm,
            $"{heavy.BackfaceSignatureMm:G6} against {fast.BackfaceSignatureMm:G6}");
    }

    /// <summary>
    /// A round through the panel marks the witness with what the fabric kept of it — the
    /// 5.45 through a class-0 panel that the raid refused for want of integration steps
    /// included: the cone starts at the round and cannot outrun it.
    /// </summary>
    [Theory]
    [InlineData(0.00365, 0.00562, 392, 324, 0.15)]
    [InlineData(0.00385, 0.00562, 383, 306, 0.138)]
    public void A_pierced_woven_panel_marks_the_witness_too(double massKg, double diameterM,
        double speedMps, double exitMps, double panelMassKg)
    {
        var construction = BabtAnchorLadderTests.WovenPanel(panelMassKg, 0.0, diameterM);
        var transfer = BabtTransferModel.Evaluate(Pierce(massKg, speedMps, exitMps), Coupling(construction));
        Assert.True(transfer.IsValid, transfer.Reason);
        var response = BabtModel.EvaluateTransferred(construction, transfer,
            ShippedWitness(System.Math.PI * diameterM * diameterM / 4), Numerics());

        _output.WriteLine(Describe($"{massKg * 1000:0.##} g {speedMps}->{exitMps} m/s through {panelMassKg} kg", response));
        Assert.True(response.IsValid && response.BodyWorkConverged, response.Reason);
        Assert.True(response.BackfaceSignatureMm > 0);
        Assert.InRange(System.Math.Abs(response.MomentumBalanceErrorNs), 0,
            RoundOff * transfer.TransferredNormalImpulseNs);
    }

    /// <summary>Nothing in the signature depends on how the solver was told to step.</summary>
    [Theory]
    [InlineData(0.0054, 0.0090, 435, 0.376)]
    [InlineData(0.00518, 0.0090, 465, 0.15)]
    public void The_witness_result_does_not_depend_on_the_solver_settings(double massKg,
        double diameterM, double speedMps, double panelMassKg)
    {
        var reference = Stop(massKg, diameterM, speedMps, panelMassKg, Numerics(), out _);
        var finer = Numerics();
        finer.TimeStepS /= 2;
        finer.MinimumStepsPerPeriod *= 2;
        finer.MaximumIntegrationSteps *= 4;
        var refined = Stop(massKg, diameterM, speedMps, panelMassKg, finer, out _);

        _output.WriteLine(Describe("reference", reference));
        _output.WriteLine(Describe("refined", refined));
        Assert.True(reference.IsValid && reference.BodyWorkConverged, reference.Reason);
        Assert.True(refined.IsValid && refined.BodyWorkConverged, refined.Reason);
        AssertWithinTenth(reference.BackfaceSignatureMm, refined.BackfaceSignatureMm, "backface signature");
        AssertWithinTenth(reference.WitnessDissipationJ, refined.WitnessDissipationJ, "witness work");
        AssertWithinTenth(reference.PeakBodyForceN, refined.PeakBodyForceN, "peak force");
    }

    [Fact]
    public void A_witness_takes_no_pad_and_needs_a_footprint()
    {
        var construction = BabtAnchorLadderTests.WovenPanel(0.376, 0.0054, 0.0090);
        var transfer = BabtTransferModel.Evaluate(StopImpact(0.0054, 435), Coupling(construction));
        Assert.True(transfer.IsValid, transfer.Reason);

        var padded = ShippedWitness(0.0016);
        padded.PadThicknessM = 0.007;
        padded.PadStiffnessNPerM = 1e5;
        padded.PadPlateauForceN = 1e3;
        padded.PadDensificationStrain = 0.5;
        var refused = BabtModel.EvaluateTransferred(construction, transfer, padded, Numerics());
        Assert.False(refused.IsValid);
        Assert.Equal(BabtModel.EvaluationStatus.InvalidInput, refused.Status);

        var noPressure = ShippedWitness(0.0016);
        noPressure.WitnessYieldPressurePa = 0;
        var chainless = BabtModel.EvaluateTransferred(construction, transfer, noPressure, Numerics());
        Assert.False(chainless.IsValid);
        Assert.Equal(BabtModel.EvaluationStatus.InvalidInput, chainless.Status);
    }

    /// <summary>Momentum is conserved by construction; only round-off may remain.</summary>
    private const double RoundOff = 1e-9;

    private static void AssertWithinTenth(double reference, double refined, string what)
    {
        var scale = System.Math.Max(System.Math.Abs(reference), System.Math.Abs(refined));
        if (scale < 1e-9) return;
        Assert.True(System.Math.Abs(reference - refined) <= 0.1 * scale,
            $"{what}: {reference:G6} against {refined:G6}");
    }

    private static BabtModel.Response Stop(double massKg, double diameterM, double speedMps,
        double panelMassKg, BabtModel.Numerics numerics, out double impulseNs)
    {
        var construction = BabtAnchorLadderTests.WovenPanel(panelMassKg, massKg, diameterM);
        var transfer = BabtTransferModel.Evaluate(StopImpact(massKg, speedMps), Coupling(construction));
        Assert.True(transfer.IsValid, transfer.Reason);
        impulseNs = transfer.TransferredNormalImpulseNs;
        return BabtModel.EvaluateTransferred(construction, transfer,
            ShippedWitness(System.Math.PI * diameterM * diameterM / 4), numerics);
    }

    /// <summary>The shipped witness, as the book publishes its calibration drop.</summary>
    internal static BabtModel.BodyProfile ShippedWitness(double contactAreaM2)
    {
        var w = ReferenceBookTests.ShippedBook().BabtWitness;
        var pressure = BabtModel.WitnessYieldPressurePa(Value(w.DropMassKg), Value(w.SphereDiameterMm) / 1000.0,
            Value(w.DropHeightM), Value(w.IndentationMm) / 1000.0);
        return new BabtModel.BodyProfile
        {
            WitnessYieldPressurePa = pressure,
            EffectiveContactAreaM2 = contactAreaM2,
            Provenance = "shipped witness: " + w.Source,
            Readiness = BabtModel.Readiness.Provisional,
        };
    }

    private static double Value(ReferenceBook.BabtParameterRef p)
    {
        Assert.True(p.Value.HasValue, "the book leaves a witness parameter missing");
        return p.Value!.Value;
    }

    private static string Describe(string name, BabtModel.Response r)
    {
        return name + ": " + r.Status + " BFS=" + r.BackfaceSignatureMm.ToString("0.0") + " mm, F=" +
               r.PeakBodyForceN.ToString("0") + " N, Wwit=" + r.WitnessDissipationJ.ToString("0.0") +
               " J, Waccr=" + r.AccretionDissipationJ.ToString("0.0") + " J, J_wit=" +
               r.FoundationImpulseNs.ToString("0.000") + " Ns, cone=" + r.LocalZoneFinalMassKg.ToString("0.0000") +
               " kg, dt=" + r.IntegrationTimeStepS.ToString("G3") + " s, steps=" + r.IntegrationSteps +
               ", t=" + r.SimulatedDurationS.ToString("0.000") + " s" +
               (r.IsValid ? "" : " (" + r.Reason + ")");
    }

    private static BabtModel.Numerics Numerics()
    {
        var n = ReferenceBookTests.ShippedBook().BabtNumerics;
        return new BabtModel.Numerics
        {
            TimeStepS = n.TimeStepS.Value!.Value,
            SimulationDurationS = n.SimulationDurationS.Value!.Value,
            MaximumIntegrationSteps = (int)n.MaximumIntegrationSteps.Value!.Value,
            MinimumStepsPerPeriod = n.MinimumStepsPerPeriod.Value!.Value,
            MaximumRelativeEnergyError = n.MaximumRelativeEnergyError.Value!.Value,
            SettledVelocityToleranceMps = n.SettledVelocityToleranceMps.Value!.Value,
            SettledForceToleranceN = n.SettledForceToleranceN.Value!.Value,
            Provenance = "shipped numerical policy",
            Readiness = BabtModel.Readiness.Provisional,
        };
    }

    private static BabtTransferModel.ResolvedImpact StopImpact(double massKg, double speedMps) => new()
    {
        LayerId = "synthetic layer",
        Outcome = BabtTransferModel.Outcome.Stop,
        Incoming = Projectile(massKg, speedMps),
        OutgoingPrimary = Projectile(0, 0),
        ExistingBarrierWorkJ = 0.5 * massKg * speedMps * speedMps,
        Provenance = "synthetic resolved stop",
        Readiness = BabtModel.Readiness.Provisional,
    };

    private static BabtTransferModel.ResolvedImpact Pierce(double massKg, double speedMps, double exitMps) => new()
    {
        LayerId = "synthetic layer",
        Outcome = BabtTransferModel.Outcome.Pierce,
        Incoming = Projectile(massKg, speedMps),
        OutgoingPrimary = Projectile(massKg, exitMps),
        ExistingBarrierWorkJ = 0,
        Provenance = "synthetic resolved pierce",
        Readiness = BabtModel.Readiness.Provisional,
    };

    private static BabtTransferModel.ProjectileState Projectile(double mass, double speed) => new()
    {
        MassKg = mass, SpeedMps = speed, NormalVelocityMps = speed,
        Provenance = "synthetic projectile state", Readiness = BabtModel.Readiness.Provisional,
    };

    private static BabtTransferModel.Coupling Coupling(BabtModel.Construction c) => new()
    {
        PostImpactConstruction = c, ImpactModeFactor = 1.0, OutgoingInventoryComplete = true,
        Provenance = "synthetic centre coupling", Readiness = BabtModel.Readiness.Provisional,
    };
}
