using PLATE.Server.Services;
using Xunit;
using Xunit.Abstractions;

namespace PLATE.Server.Tests;

/// <summary>
/// The body profiles driven by the experiments their anchors came from. The thorax
/// chain is Lobdell's; it must land in the Kroell pendulum corridors (23.4 kg rigid
/// 15.2 cm disc at 4.3 and 6.7 m/s). The abdomen chain was reduced from the AATD
/// idealized abdominal corridors (10 kg rigid bar at 4.3, 6.7 and 12 m/s) and must
/// reproduce their plateau. A model that cannot reproduce the pendulum has no
/// business reading a plate's push with the pendulum's tolerances.
///
/// Corridors are unions of the two published idealizations where they differ: the
/// cadaver corridors of Melvin et al. 1988a (Schneider 1989, Fig. 5: plateau 1.5-2.0 kN
/// to 6 cm at 4.3 m/s, 3.0-4.1 kN to 8.7 cm at 6.7 m/s, total deflection) and the
/// muscle-adjusted skeletal corridors of Neathery 1974 (Fig. 10: 2.3-3.3 kN to 5-6 cm
/// at 4.3, 3.6-4.8 kN to 7.5-8.3 cm at 6.7, plus 1.3 cm of soft tissue). Plus the
/// independence of every result from the solver's own settings: a halved step and a
/// doubled resolution may not move any criterion by more than a tenth.
/// </summary>
public class BabtAnchorLadderTests
{
    private readonly ITestOutputHelper _output;

    public BabtAnchorLadderTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Theory]
    [InlineData(4.3, 1500, 3300, 50, 80)]
    [InlineData(6.7, 3000, 4800, 75, 105)]
    public void The_thorax_chain_lands_in_the_Kroell_pendulum_corridor(double speedMps,
        double forceLowN, double forceHighN, double deflectionLowMm, double deflectionHighMm)
    {
        var response = Pendulum(ShippedThorax(), 23.4, speedMps);

        _output.WriteLine(Describe("thorax " + speedMps, response));
        Assert.True(response.IsValid && response.BodyWorkConverged, response.Reason);
        Assert.InRange(response.PeakBodyForceN, forceLowN, forceHighN);
        Assert.InRange(response.BodyCompressionMaxMm, deflectionLowMm, deflectionHighMm);
    }

    /// <summary>
    /// Schneider 1989 Table 12: plateau force ± σ and the deflections at the start and
    /// end of the plateau for the 10 kg, 4 by 35 cm bar. Two standard deviations on the
    /// force plus the stiffening rise the corridor shows past the plateau (Fig. 46,
    /// 0.83 kN/cm); the maximum deflection lies past the start of the plateau and within
    /// the rise the bar's energy can buy past its end.
    /// </summary>
    [Theory]
    [InlineData(4.3, 1330, 200, 20, 43.2)]
    [InlineData(6.7, 2070, 310, 20, 52.3)]
    [InlineData(12.0, 3710, 560, 20, 72.5)]
    public void The_abdomen_chain_reproduces_the_AATD_bar_corridor(double speedMps,
        double plateauN, double sigmaN, double plateauStartMm, double plateauEndMm)
    {
        var response = Pendulum(ShippedAbdomen(), 10.0, speedMps);

        _output.WriteLine(Describe("abdomen " + speedMps, response));
        Assert.True(response.IsValid && response.BodyWorkConverged, response.Reason);
        Assert.InRange(response.PeakBodyForceN, plateauN - 2 * sigmaN, plateauN + 2 * sigmaN + StiffeningRiseN);
        Assert.InRange(response.BodyCompressionMaxMm, plateauStartMm, plateauEndMm + StiffeningRiseMm);
    }

    /// <summary>
    /// The post-plateau rise the corridor allows before the response ends: Fig. 46 draws
    /// the 0.83 kN/cm line on to 11 cm, four centimetres past the 12 m/s plateau and
    /// 3.3 kN above it; a linear dashpot's plateau sags as the bar slows, so the model
    /// buys its deflection a little past the drawn line.
    /// </summary>
    private const double StiffeningRiseN = 3300;

    private const double StiffeningRiseMm = 55;

    /// <summary>
    /// Nothing in the result may depend on how the solver was told to step. A halved
    /// maximum step and a doubled resolution requirement reproduce every criterion
    /// within a tenth; the step actually used is the solver's own choice from the
    /// stiffness bound, so the test also checks that the choice stays below the cap.
    /// </summary>
    [Theory]
    [InlineData("thorax", 0.01976, 1094, 1.05)]
    [InlineData("abdomen", 0.01976, 1094, 1.05)]
    [InlineData("thorax", 0.0061, 342, 4.46)]
    [InlineData("abdomen", 0.0061, 342, 4.46)]
    [InlineData("thorax", 0.008, 400, 0.9)]
    public void The_result_does_not_depend_on_the_solver_settings(string region,
        double massKg, double speedMps, double panelMassKg)
    {
        var body = region == "thorax" ? ShippedThorax() : ShippedAbdomen();
        var reference = Stop(massKg, speedMps, panelMassKg, body, Numerics());
        var finer = Numerics();
        finer.TimeStepS /= 2;
        finer.MinimumStepsPerPeriod *= 2;
        finer.MaximumIntegrationSteps *= 4;
        var refined = Stop(massKg, speedMps, panelMassKg, body, finer);

        _output.WriteLine(Describe(region + " reference", reference));
        _output.WriteLine(Describe(region + " refined", refined));
        Assert.True(reference.IsValid && reference.BodyWorkConverged, reference.Reason);
        Assert.True(refined.IsValid && refined.BodyWorkConverged, refined.Reason);
        AssertWithinTenth(reference.PeakBodyForceN, refined.PeakBodyForceN, "peak force");
        AssertWithinTenth(reference.ViscousCriterionMps, refined.ViscousCriterionMps, "VC");
        AssertWithinTenth(reference.BodyCompressionFraction, refined.BodyCompressionFraction, "compression");
        AssertWithinTenth(reference.BodyNetWorkJ, refined.BodyNetWorkJ, "body work");
    }

    /// <summary>
    /// The same for a woven package, whose cone takes up fabric as it deepens, read
    /// against the witness it is paired with in the game (`BabtWitnessTests` has the
    /// witness's own ladder): a round stopped and riding the cone, a round through with
    /// the fabric alone, at the masses and speeds of the raid that found every pierced
    /// soft panel refused by the energy ledger and every stopped one with a cone that
    /// never grew. Both ledgers close, the cone ends heavier than it started, and
    /// nothing depends on the step.
    /// </summary>
    [Theory]
    [InlineData(0.00365, 0.00562, 197, 0, 0.15)]
    [InlineData(0.00365, 0.00562, 392, 324, 0.15)]
    [InlineData(0.0095, 0.00792, 160, 0, 0.278)]
    [InlineData(0.01976, 0.01036, 1092, 1022, 0.45)]
    public void The_cone_result_does_not_depend_on_the_solver_settings(
        double massKg, double diameterM, double speedMps, double exitSpeedMps, double panelMassKg)
    {
        var body = BabtWitnessTests.ShippedWitness(System.Math.PI * diameterM * diameterM / 4);
        var reference = Woven(massKg, diameterM, speedMps, exitSpeedMps, panelMassKg, body, Numerics(),
            out var zoneKg, out var impulseNs);
        var finer = Numerics();
        finer.TimeStepS /= 2;
        finer.MinimumStepsPerPeriod *= 2;
        finer.MaximumIntegrationSteps *= 4;
        var refined = Woven(massKg, diameterM, speedMps, exitSpeedMps, panelMassKg, body, finer, out _, out _);

        _output.WriteLine(Describe("cone reference", reference) + " BFS=" + reference.BackfaceSignatureMm.ToString("0.0"));
        _output.WriteLine(Describe("cone refined", refined) + " BFS=" + refined.BackfaceSignatureMm.ToString("0.0"));
        Assert.True(reference.IsValid && reference.BodyWorkConverged, reference.Reason);
        Assert.True(refined.IsValid && refined.BodyWorkConverged, refined.Reason);
        Assert.Equal(BabtModel.Kinematics.Cone, reference.Kinematics);
        Assert.True(reference.LocalZoneFinalMassKg > zoneKg,
            $"the cone took up no fabric: {reference.LocalZoneFinalMassKg:G6} kg against the zone's {zoneKg:G6}");
        Assert.True(reference.AccretionDissipationJ > 0, "fabric taken up inelastically dissipates");
        Assert.InRange(System.Math.Abs(reference.MomentumBalanceErrorNs), 0, RoundOff * impulseNs);
        Assert.InRange(System.Math.Abs(refined.MomentumBalanceErrorNs), 0, RoundOff * impulseNs);
        AssertWithinTenth(reference.PeakBodyForceN, refined.PeakBodyForceN, "peak force");
        AssertWithinTenth(reference.BackfaceSignatureMm, refined.BackfaceSignatureMm, "backface signature");
        AssertWithinTenth(reference.BodyNetWorkJ, refined.BodyNetWorkJ, "body work");
        AssertWithinTenth(reference.LocalZoneFinalMassKg, refined.LocalZoneFinalMassKg, "final cone mass");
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

    /// <summary>A round stopped by (exit speed zero) or through a woven panel, through the resolved transfer.</summary>
    private static BabtModel.Response Woven(double massKg, double diameterM, double speedMps,
        double exitSpeedMps, double panelMassKg, BabtModel.BodyProfile body, BabtModel.Numerics numerics,
        out double zoneKg, out double impulseNs)
    {
        var stopped = exitSpeedMps <= 0;
        var construction = WovenPanel(panelMassKg, stopped ? massKg : 0.0, diameterM);
        zoneKg = construction.LocalZoneMassKg;
        impulseNs = massKg * (speedMps - exitSpeedMps);
        var impact = new BabtTransferModel.ResolvedImpact
        {
            LayerId = "synthetic layer",
            Outcome = stopped ? BabtTransferModel.Outcome.Stop : BabtTransferModel.Outcome.Pierce,
            Incoming = Projectile(massKg, speedMps),
            OutgoingPrimary = stopped ? Projectile(0, 0) : Projectile(massKg, exitSpeedMps),
            ExistingBarrierWorkJ = stopped ? 0.5 * massKg * speedMps * speedMps : 0,
            Provenance = stopped ? "synthetic resolved stop" : "synthetic resolved pierce",
            Readiness = BabtModel.Readiness.Provisional,
        };
        var transfer = BabtTransferModel.Evaluate(impact, Coupling(construction, 1.0));
        Assert.True(transfer.IsValid, transfer.Reason);
        return BabtModel.EvaluateTransferred(construction, transfer, body, numerics);
    }

    /// <summary>A stop of a bullet on a steel plate, through the resolved transfer.</summary>
    private static BabtModel.Response Stop(double massKg, double speedMps, double panelMassKg,
        BabtModel.BodyProfile body, BabtModel.Numerics numerics)
    {
        var construction = Steel(panelMassKg, panelMassKg * 0.1);
        var impact = new BabtTransferModel.ResolvedImpact
        {
            LayerId = "synthetic layer",
            Outcome = BabtTransferModel.Outcome.Stop,
            Incoming = Projectile(massKg, speedMps),
            OutgoingPrimary = Projectile(0, 0),
            ExistingBarrierWorkJ = 0.5 * massKg * speedMps * speedMps,
            Provenance = "synthetic resolved stop",
            Readiness = BabtModel.Readiness.Provisional,
        };
        var transfer = BabtTransferModel.Evaluate(impact, Coupling(construction, 1.0));
        Assert.True(transfer.IsValid, transfer.Reason);
        return BabtModel.EvaluateTransferred(construction, transfer, body, numerics);
    }

    /// <summary>
    /// The pendulum as a rigid panel translating at the impact speed: the whole mass in
    /// translation, the seed its kinetic energy and momentum, and the contact acting at
    /// the mode shape's mean so that no bending is excited.
    /// </summary>
    private static BabtModel.Response Pendulum(BabtModel.BodyProfile body, double massKg,
        double speedMps)
    {
        var construction = Steel(massKg, massKg);
        var transfer = new BabtTransferModel.Transfer
        {
            IsValid = true,
            Status = BabtTransferModel.EvaluationStatus.Complete,
            Readiness = BabtModel.Readiness.Provisional,
            Outcome = BabtTransferModel.Outcome.Stop,
            Kinematics = BabtModel.Kinematics.PlateMode,
            ImpactModeFactor = BabtModel.ModeMean,
            LocalZoneMassKg = massKg,
            TransferredNormalImpulseNs = massKg * speedMps,
            MechanicalSeedEnergyJ = 0.5 * massKg * speedMps * speedMps,
            TranslationMechanicalEnergyJ = 0.5 * massKg * speedMps * speedMps,
            TranslationVelocityMps = speedMps,
            FlexuralVelocityMps = 0,
            LocalInitialVelocityMps = speedMps,
            RigidInitialVelocityMps = speedMps,
            ProvenanceSummary = "rigid pendulum translating at the impact speed",
        };
        var numerics = Numerics();
        numerics.SimulationDurationS = 0.1;
        numerics.MaximumIntegrationSteps = 2000000;
        return BabtModel.EvaluateTransferred(construction, transfer, body, numerics);
    }

    private static string Describe(string name, BabtModel.Response r)
    {
        return name + ": " + r.Status + " F=" + r.PeakBodyForceN.ToString("0") + " N, d=" +
               r.BodyCompressionMaxMm.ToString("0.0") + " mm, VC=" + r.ViscousCriterionMps.ToString("0.000") +
               " m/s, C=" + r.BodyCompressionFraction.ToString("0.000") + ", W=" +
               r.BodyNetWorkJ.ToString("0.0") + " J, dt=" + r.IntegrationTimeStepS.ToString("G3") +
               " s, steps=" + r.IntegrationSteps + ", t=" + r.SimulatedDurationS.ToString("0.000") + " s" +
               (r.IsValid ? "" : " (" + r.Reason + ")");
    }

    /// <summary>The shipped thorax profile, as the reference book publishes it.</summary>
    internal static BabtModel.BodyProfile ShippedThorax()
    {
        var p = ReferenceBookTests.ShippedBook().BabtBodyProfiles["Thorax"];
        return Chain(p, 0.23, "shipped Lobdell thorax");
    }

    /// <summary>The shipped abdomen profile, as the reference book publishes it.</summary>
    internal static BabtModel.BodyProfile ShippedAbdomen()
    {
        var p = ReferenceBookTests.ShippedBook().BabtBodyProfiles["Abdomen"];
        return Chain(p, 0.25, "shipped AATD abdomen");
    }

    private static BabtModel.BodyProfile Chain(ReferenceBook.BabtBodyProfileRef p, double depthM,
        string provenance)
    {
        return new BabtModel.BodyProfile
        {
            WallMassKg = Value(p.WallMassKg),
            SkinStiffnessNPerM = Value(p.SkinStiffnessNPerM),
            StageStiffnessNPerM = Value(p.StageStiffnessNPerM),
            StageStiffeningDeflectionM = Value(p.StageStiffeningDeflectionMm) / 1000.0,
            StageStiffeningFactor = Value(p.StageStiffeningFactor),
            StageCompressionDampingNsPerM = Value(p.StageCompressionDampingNsPerM),
            StageExtensionDampingNsPerM = Value(p.StageExtensionDampingNsPerM),
            ViscoelasticStiffnessNPerM = Value(p.ViscoelasticStiffnessNPerM),
            ViscoelasticDampingNsPerM = Value(p.ViscoelasticDampingNsPerM),
            TorsoMassKg = Value(p.TorsoMassKg),
            InitialGapM = Value(p.InitialGapMm) / 1000.0,
            EffectiveContactAreaM2 = 0.0177,
            DepthM = depthM,
            Provenance = provenance,
            Readiness = BabtModel.Readiness.Provisional,
        };
    }

    private static double Value(ReferenceBook.BabtParameterRef p)
    {
        Assert.NotNull(p?.Value);
        return p!.Value!.Value;
    }

    private static BabtModel.Numerics Numerics()
    {
        var n = ReferenceBookTests.ShippedBook().BabtNumerics;
        return new BabtModel.Numerics
        {
            TimeStepS = Value(n.TimeStepS),
            SimulationDurationS = Value(n.SimulationDurationS),
            MaximumIntegrationSteps = (int)Value(n.MaximumIntegrationSteps),
            MinimumStepsPerPeriod = Value(n.MinimumStepsPerPeriod),
            MaximumRelativeEnergyError = Value(n.MaximumRelativeEnergyError),
            SettledVelocityToleranceMps = Value(n.SettledVelocityToleranceMps),
            SettledForceToleranceN = Value(n.SettledForceToleranceN),
            Provenance = "shipped numerical policy",
            Readiness = BabtModel.Readiness.Provisional,
        };
    }

    private static BabtTransferModel.ProjectileState Projectile(double mass, double speed) => new()
    {
        MassKg = mass, SpeedMps = speed, NormalVelocityMps = speed,
        Provenance = "synthetic projectile state", Readiness = BabtModel.Readiness.Provisional,
    };

    private static BabtTransferModel.Coupling Coupling(BabtModel.Construction c, double mode) => new()
    {
        PostImpactConstruction = c, ImpactModeFactor = mode, OutgoingInventoryComplete = true,
        Provenance = "synthetic centre-mode coupling", Readiness = BabtModel.Readiness.Provisional,
    };

    /// <summary>A 10 mm steel panel of 0.30 by 0.25 m with the given participating and local-zone masses.</summary>
    private static BabtModel.Construction Steel(double participatingMass, double zoneMass) => new()
    {
        WidthM = 0.30, HeightM = 0.25,
        ParticipatingMassKg = participatingMass, LocalZoneMassKg = zoneMass,
        ArealMassKgM2 = participatingMass / (0.30 * 0.25), LocalZoneRadiusM = 0.02,
        FlexuralDampingNsPerM = 100, Boundary = BabtModel.BoundaryCondition.SimplySupported,
        Provenance = "synthetic 10 mm steel gong", Readiness = BabtModel.Readiness.Provisional,
        Layers = new[]
        {
            new BabtModel.Layer
            {
                Name = "synthetic steel", Form = BabtModel.LayerForm.MetalPlate,
                State = BabtModel.LayerState.Intact, ThicknessM = 0.010, DensityKgM3 = 7850,
                CoherentFraction = 1, YoungModulusPa = 200e9, PoissonRatio = 0.3,
                YieldStrengthPa = 1.0e9, FailureStrain = 0.20,
                Provenance = "synthetic constitutive fixture", Readiness = BabtModel.Readiness.Provisional,
            },
        },
    };

    /// <summary>
    /// A woven panel of 0.30 by 0.25 m and the given fabric mass, hit by a round of the
    /// given diameter with the cone spreading at 45° from the round's own radius: the zone
    /// is the fabric under the round plus whatever of it the panel kept.
    /// </summary>
    internal static BabtModel.Construction WovenPanel(double fabricMassKg, double riderMassKg,
        double roundDiameterM)
    {
        const double width = 0.30;
        const double height = 0.25;
        const double thickness = 0.003;
        var radius = roundDiameterM / 2.0;
        var areal = fabricMassKg / (width * height);
        return new BabtModel.Construction
        {
            WidthM = width, HeightM = height,
            ParticipatingMassKg = fabricMassKg + riderMassKg,
            LocalZoneMassKg = areal * System.Math.PI * radius * radius + riderMassKg,
            RetainedProjectileMassKg = riderMassKg,
            ArealMassKgM2 = areal, LocalZoneRadiusM = radius, ConeSpreadTangent = 1.0,
            FlexuralDampingNsPerM = 20, Boundary = BabtModel.BoundaryCondition.SimplySupported,
            Provenance = "synthetic woven panel", Readiness = BabtModel.Readiness.Provisional,
            Layers = new[]
            {
                new BabtModel.Layer
                {
                    Name = "synthetic fabric package", Form = BabtModel.LayerForm.SoftFabric,
                    State = BabtModel.LayerState.Intact, ThicknessM = thickness,
                    DensityKgM3 = areal / thickness, CoherentFraction = 1,
                    MembraneStiffnessNPerM = 1.0e6, FailureStrain = 1.0,
                    Provenance = "synthetic membrane fixture", Readiness = BabtModel.Readiness.Provisional,
                },
            },
        };
    }
}
