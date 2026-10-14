using System;
using System.Collections.Generic;

namespace PLATE.Server.Services;

/// <summary>
/// A passive reduced-order model of mechanical load behind an armour panel. Its legacy
/// autonomous contact entry point is limited to non-perforating impacts; the transferred
/// entry point accepts a surviving post-impact construction and a ballistic energy/
/// momentum seed already resolved by <see cref="BabtTransferModel"/>. It deliberately
/// stops before injury: the result is motion, force, impulse and work, never HP.
///
/// The panel has two coordinates. A rigid construction (metal, ceramic, bonded
/// laminate) translates as a whole and bends in one retained mode, the simply-supported
/// sin·sin shape made momentum-free against the translation (<see cref="ModeMean"/>,
/// <see cref="ModalMassFraction"/>); the hit point's value of that shape is the
/// construction's <c>ImpactModeFactor</c>. A woven package has no bending stiffness: its
/// local zone is a cone that carries the impulse and grows as it deepens, accreting
/// fabric from the panel's rest at the configured spread angle (the fabric's energy
/// absorption by inelastic accretion), restrained by the membrane's cubic law.
///
/// The body is a lumped chain of the kind the impact corridors were fitted with: a
/// surface stiffness (Lobdell's k12, the skin/flesh over the loaded wall) between the
/// panel and the wall mass, and a visco-elastic stage (bilinear spring, compression/
/// extension damper and a Maxwell branch) between the wall and a free torso mass. The
/// stage force is what a pendulum's load cell reads; the surface force is the force on
/// the body. There is no numerical penalty contact anywhere: every stiffness is a
/// parameter with a source, so no output scales with a solver setting.
///
/// This is not a finite-element impact calculation. The effective masses, contact laws,
/// laminate ABD result and body parameters must come from measurements or a separately
/// validated model. Brittle fracture, delamination, fibre rupture and perforation are
/// not predicted here; the transferred path requires their surviving structure from the
/// resolved terminal-ballistics/data bridge rather than silently treating it as pristine.
/// Consequently a mechanically complete result from this class is at most
/// <see cref="Readiness.Provisional"/>. The numerical reduction can be verified for
/// passivity and convergence; that does not empirically validate a construction.
///
/// This source is also compiled by the net471 client. Keep it on System.Math and the
/// common runtime surface; do not introduce records, Span or newer BCL helpers.
/// </summary>
public static class BabtModel
{
    private static readonly bool[] NoFailedLayers = new bool[0];

    /// <summary>
    /// Mean of the simply-supported sin(πx/a)·sin(πy/b) shape over its span, 4/π²: the
    /// share of the shape that is rigid translation. Subtracting it makes the retained
    /// mode carry no net momentum, so translation and bending are independent.
    /// </summary>
    public static readonly double ModeMean = 4.0 / (Math.PI * Math.PI);

    /// <summary>
    /// Generalised mass of the momentum-free mode over the panel mass:
    /// ∫ψ² − (∫ψ)² = 1/4 − 16/π⁴ for the sin·sin shape.
    /// </summary>
    public static readonly double ModalMassFraction = 0.25 - ModeMean * ModeMean;

    /// <summary>
    /// The paraboloid membrane shape w = q(1 − r²/R²) has a generalised mass of a third of
    /// the panel: a cone that has grown to this mass is the whole panel's membrane mode
    /// and grows no further.
    /// </summary>
    public static readonly double ConeMassShareCap = 1.0 / 3.0;

    /// <summary>Relative tolerance for identities that hold exactly up to floating-point round-off.</summary>
    private const double RoundOffTolerance = 1e-9;

    /// <summary>How many times the transferred integration may double its resolution to close the energy ledger.</summary>
    private const int MaximumStepRefinements = 3;

    private const string LedgerLimitExceeded =
        "The transferred integration exceeded its caller-supplied energy-ledger error limit";

    /// <summary>The same numerical policy at twice the resolution; the caller's workload ceiling stands.</summary>
    private static Numerics Refined(Numerics n)
    {
        return new Numerics
        {
            TimeStepS = n.TimeStepS / 2.0,
            SimulationDurationS = n.SimulationDurationS,
            MaximumIntegrationSteps = n.MaximumIntegrationSteps,
            MinimumStepsPerPeriod = n.MinimumStepsPerPeriod * 2.0,
            MaximumRelativeEnergyError = n.MaximumRelativeEnergyError,
            SettledVelocityToleranceMps = n.SettledVelocityToleranceMps,
            SettledForceToleranceN = n.SettledForceToleranceN,
            Provenance = n.Provenance,
            Readiness = n.Readiness,
        };
    }

    public enum LayerForm
    {
        MetalPlate,
        RigidLaminate,
        SoftFabric,
        BrittleFace,
    }

    public enum LayerState
    {
        Intact,
        Failed,
    }

    public enum Readiness
    {
        Unsupported = 0,
        Provisional = 1,
        Calibrated = 2,
    }

    public enum BoundaryCondition
    {
        SimplySupported,
    }

    /// <summary>How the panel's local coordinate moves: a bending mode or a fabric cone.</summary>
    public enum Kinematics
    {
        PlateMode,
        Cone,
    }

    public enum EvaluationStatus
    {
        Complete,
        IncompleteTimeHorizon,
        Unsupported,
        InvalidInput,
        NumericalFailure,
    }

    public sealed class Construction
    {
        /// <summary>Effective flexural span in the panel's first direction, m.</summary>
        public double WidthM { get; set; }

        /// <summary>Effective flexural span in the panel's second direction, m.</summary>
        public double HeightM { get; set; }

        /// <summary>
        /// Mass moving with the panel after the hit, kg: the retained stack less known
        /// ejecta plus the retained projectile.
        /// </summary>
        public double ParticipatingMassKg { get; set; }

        /// <summary>
        /// Mass of the stack under the rear-face bulge zone, kg. For a rigid construction
        /// it caps the energy the retained mode may take (the rest of the local kinetic
        /// energy radiates into modes the reduction does not keep); for a woven package it
        /// is the cone's initial mass.
        /// </summary>
        public double LocalZoneMassKg { get; set; }

        /// <summary>
        /// The projectile the panel retained, kg, already counted in both masses above. It
        /// rides a woven package's cone at its apex: it is not fabric, so it neither spreads
        /// with the base nor stands in for fabric the cone has yet to take up.
        /// </summary>
        public double RetainedProjectileMassKg { get; set; }

        /// <summary>Participating areal mass of the panel, kg/m², from which a cone accretes.</summary>
        public double ArealMassKgM2 { get; set; }

        /// <summary>Initial radius of the bulge zone, m, the cone's base before it deepens.</summary>
        public double LocalZoneRadiusM { get; set; }

        /// <summary>Tangent of the cone's half-angle: how much base radius each metre of depth adds.</summary>
        public double ConeSpreadTangent { get; set; }

        /// <summary>Viscous damping of the flexural coordinate, N·s/m.</summary>
        public double FlexuralDampingNsPerM { get; set; }

        public BoundaryCondition Boundary { get; set; }
        public Layer[] Layers { get; set; } = new Layer[0];
        public string Provenance { get; set; } = "";
        public Readiness Readiness { get; set; }
    }

    public sealed class Layer
    {
        public string Name { get; set; } = "";
        public LayerForm Form { get; set; }
        public LayerState State { get; set; }
        public double ThicknessM { get; set; }
        public double DensityKgM3 { get; set; }

        /// <summary>
        /// Fraction of this layer which remains coherent in the retained response mode
        /// after the resolved hit, such as a perforation net-section factor. It scales
        /// A, D and membrane stiffness without changing physical mass.
        /// </summary>
        public double CoherentFraction { get; set; } = 1.0;

        /// <summary>
        /// Retained effective structural thickness fraction after resolved wear. The
        /// reduced constitutive laws use A proportional to f, D proportional to f^3,
        /// and an isolated metal section's yield moment proportional to f^2. Authored
        /// layer centres and physical mass remain unchanged. This is a structural wear
        /// estimate, not a claim that the same fraction of material disappeared.
        /// </summary>
        public double EffectiveThicknessFraction { get; set; } = 1.0;

        /// <summary>Isotropic effective Young modulus, Pa; required for metal and brittle faces.</summary>
        public double YoungModulusPa { get; set; }
        public double PoissonRatio { get; set; }

        /// <summary>
        /// Laminate extensional stiffness A, N/m. For a rigid orthotropic laminate this
        /// must already be reduced in the impact direction from its measured ABD matrix.
        /// </summary>
        public double ExtensionalStiffnessNPerM { get; set; }

        /// <summary>
        /// Laminate bending stiffness D, N m. For an isotropic layer it is derived as
        /// E h^3 / (12 (1 - nu^2)) and this override is ignored.
        /// </summary>
        public double FlexuralRigidityNm { get; set; }

        /// <summary>Metal yield strength, Pa, for an elastic-perfectly-plastic reduction.</summary>
        public double YieldStrengthPa { get; set; }

        /// <summary>
        /// Constitutive-domain strain limit. Rigid laminate, soft fabric and intact
        /// brittle layers require it; crossing it makes the result unsupported because
        /// their failure mechanisms are outside this model.
        /// </summary>
        public double FailureStrain { get; set; }

        /// <summary>
        /// Effective equibiaxial membrane stiffness of a soft package, N/m. It must be a
        /// package measurement, not the modulus of a bare fibre.
        /// </summary>
        public double MembraneStiffnessNPerM { get; set; }

        /// <summary>
        /// True when this layer remains bonded to the preceding layer for this impact.
        /// The state must be resolved outside this class; debonding is not predicted.
        /// </summary>
        public bool BondedToPrevious { get; set; }

        public string Provenance { get; set; } = "";
        public Readiness Readiness { get; set; }
    }

    public sealed class Impact
    {
        public double ProjectileMassKg { get; set; }
        public double NormalVelocityMps { get; set; }
        public double ProjectileContactStiffnessNPerM { get; set; }
        public double ProjectileContactDampingNsPerM { get; set; }
        public double ContactAreaM2 { get; set; }
        public double TimeStepS { get; set; }
        public double SimulationDurationS { get; set; }

        /// <summary>Caller-owned per-impact workload ceiling; exceeding it fails before allocation/integration.</summary>
        public int MaximumIntegrationSteps { get; set; }

        /// <summary>Required temporal resolution of the shortest linearised period.</summary>
        public double MinimumStepsPerPeriod { get; set; }

        /// <summary>Maximum accepted |energy ledger error| / incident energy.</summary>
        public double MaximumRelativeEnergyError { get; set; }
        public double SettledVelocityToleranceMps { get; set; }
        public double SettledForceToleranceN { get; set; }

        /// <summary>
        /// Optional empirical applicability envelope of the supplied contact law, m/s.
        /// Zero means that no lower/upper empirical bound was supplied; it does not make
        /// the mechanics calibrated.
        /// </summary>
        public double ApplicabilityMinNormalVelocityMps { get; set; }
        public double ApplicabilityMaxNormalVelocityMps { get; set; }
        public bool Perforates { get; set; }

        /// <summary>Value of the retained mode shape at the hit, 0..1; one at the centre.</summary>
        public double ImpactModeFactor { get; set; } = 1.0;
        public string Provenance { get; set; } = "";
        public Readiness Readiness { get; set; }
    }

    /// <summary>
    /// Caller-owned integration controls for a mechanical seed supplied by an already
    /// resolved ballistic event. These are numerical controls, not contact calibration.
    /// </summary>
    public sealed class Numerics
    {
        /// <summary>
        /// Maximum permitted time step. Transferred response selects an equal or
        /// smaller step from a conservative stiffness/seed-energy frequency bound.
        /// </summary>
        public double TimeStepS { get; set; }
        public double SimulationDurationS { get; set; }
        public int MaximumIntegrationSteps { get; set; }
        public double MinimumStepsPerPeriod { get; set; }
        public double MaximumRelativeEnergyError { get; set; }
        public double SettledVelocityToleranceMps { get; set; }
        public double SettledForceToleranceN { get; set; }
        public string Provenance { get; set; } = "";
        public Readiness Readiness { get; set; }
    }

    /// <summary>
    /// The loaded body as a lumped chain: surface stiffness → wall mass → visco-elastic
    /// stage → free torso mass. Thorax parameters are Lobdell et al. (1973); the
    /// abdomen's are reduced from the Melvin et al. (1988) impact corridors.
    /// </summary>
    public sealed class BodyProfile
    {
        /// <summary>Mass of the loaded wall (Lobdell m2, the sternum and what moves with it), kg.</summary>
        public double WallMassKg { get; set; }

        /// <summary>Stiffness of the skin and flesh between the loading face and the wall (Lobdell k12), N/m.</summary>
        public double SkinStiffnessNPerM { get; set; }

        /// <summary>Initial stiffness of the stage between wall and torso (Lobdell k23), N/m.</summary>
        public double StageStiffnessNPerM { get; set; }

        /// <summary>Wall compression at which the stage stiffens, m; zero keeps it linear.</summary>
        public double StageStiffeningDeflectionM { get; set; }

        /// <summary>Multiple of the stage stiffness beyond the stiffening deflection (Lobdell: 2).</summary>
        public double StageStiffeningFactor { get; set; } = 1.0;

        /// <summary>Stage damping while the wall compresses (Lobdell c23 compression), N·s/m.</summary>
        public double StageCompressionDampingNsPerM { get; set; }

        /// <summary>Stage damping while the wall rebounds (Lobdell c23 extension), N·s/m.</summary>
        public double StageExtensionDampingNsPerM { get; set; }

        /// <summary>Spring of the Maxwell branch in parallel with the stage (Lobdell kve23), N/m; zero omits the branch.</summary>
        public double ViscoelasticStiffnessNPerM { get; set; }

        /// <summary>Damper in series with that spring (Lobdell cve23), N·s/m.</summary>
        public double ViscoelasticDampingNsPerM { get; set; }

        /// <summary>Mass of the torso behind the stage, free to recoil (Lobdell m3), kg.</summary>
        public double TorsoMassKg { get; set; }

        public double InitialGapM { get; set; }

        /// <summary>
        /// Prescribed effective body-contact area copied from BodyProfile. The reduced
        /// model does not dynamically solve a pressure footprint.
        /// </summary>
        public double EffectiveContactAreaM2 { get; set; }

        /// <summary>
        /// A compressible pad between the panel and the body — the soft panel or trauma
        /// pad behind a plate — as an elastic / crush-plateau / densification law over the
        /// contact footprint, in series with the skin stiffness. Zero thickness means no
        /// pad: the skin alone. The transferred response only; the research solver uses it too.
        /// </summary>
        public double PadThicknessM { get; set; }

        /// <summary>Initial (elastic) pad stiffness over the contact footprint, N/m.</summary>
        public double PadStiffnessNPerM { get; set; }

        /// <summary>Pad crush plateau force over the footprint, N: the body sees no more until densification.</summary>
        public double PadPlateauForceN { get; set; }

        /// <summary>Compression fraction of the pad thickness at which it is crushed solid.</summary>
        public double PadDensificationStrain { get; set; }

        /// <summary>
        /// Body depth along the impact normal, m, which the compression fraction and the
        /// Viscous Criterion are normalised by. Zero leaves both unevaluated.
        /// </summary>
        public double DepthM { get; set; }

        /// <summary>
        /// Yield pressure of a rigid-plastic witness standing in for the body, Pa. Positive
        /// makes this profile the witness of the backface-signature standard: the chain
        /// fields are unused, the panel's surface indents it at this pressure over its
        /// footprint while it deepens, nothing comes back on the rebound, the rest of the
        /// panel lies on its face and cannot enter, and the crater depth is the backface
        /// signature. Zero is the lumped chain.
        /// </summary>
        public double WitnessYieldPressurePa { get; set; }

        public bool IsWitness => WitnessYieldPressurePa > 0;

        public string Provenance { get; set; } = "";
        public Readiness Readiness { get; set; }
    }

    /// <summary>Standard gravity, m/s², the witness calibration drop falls under.</summary>
    public const double StandardGravityMps2 = 9.80665;

    /// <summary>
    /// Yield pressure of a rigid-plastic witness from its calibration drop: a sphere of
    /// the given mass and diameter dropped from the given height leaves a dent of the
    /// given depth, and the energy it arrived with is the pressure times the spherical
    /// cap it displaced. Zero when the drop is not a drop.
    /// </summary>
    public static double WitnessYieldPressurePa(double dropMassKg, double sphereDiameterM,
        double dropHeightM, double indentationM)
    {
        if (!PositiveFinite(dropMassKg) || !PositiveFinite(sphereDiameterM) ||
            !PositiveFinite(dropHeightM) || !PositiveFinite(indentationM) ||
            indentationM > sphereDiameterM)
            return 0.0;
        var radius = sphereDiameterM / 2.0;
        var cap = Math.PI * indentationM * indentationM * (3.0 * radius - indentationM) / 3.0;
        return dropMassKg * StandardGravityMps2 * dropHeightM / cap;
    }

    public sealed class Response
    {
        public bool IsValid { get; set; }
        public EvaluationStatus Status { get; set; }
        public Readiness Readiness { get; set; }
        public string Reason { get; set; } = "";
        public string ProvenanceSummary { get; set; } = "";
        public int IntegrationSteps { get; set; }
        public double IntegrationTimeStepS { get; set; }
        public double SimulatedDurationS { get; set; }
        public bool UsesResolvedTransferSeed { get; set; }

        /// <summary>Which panel kinematics the construction resolved to.</summary>
        public Kinematics Kinematics { get; set; }

        public double RearDynamicDeflectionMm { get; set; }
        public double RearResidualDeflectionMm { get; set; }
        public double RigidTranslationMaxMm { get; set; }

        /// <summary>
        /// Maximum body deflection, mm: the wall against the torso plus the skin's own
        /// compression, what a pendulum's face measures against the spine.
        /// </summary>
        public double BodyCompressionMaxMm { get; set; }
        public double BodyCompressionVelocityMaxMps { get; set; }

        /// <summary>Maximum compression of the pad/skin contact between panel and wall.</summary>
        public double ContactCompressionMaxMm { get; set; }
        public double ContactCompressionVelocityMaxMps { get; set; }

        /// <summary>Peak force through the skin onto the wall, N: the force on the body.</summary>
        public double PeakBodyForceN { get; set; }
        public double BodyImpulseNs { get; set; }

        /// <summary>
        /// Signed net work done by the panel/body interface on the body. Elastic energy
        /// returned from the body is subtracted, so this is suitable for a single injury
        /// mapping after the integration rather than accumulation per oscillation.
        /// </summary>
        public double BodyNetWorkJ { get; set; }

        /// <summary>Compatibility alias for BodyNetWorkJ.</summary>
        public double BodyWorkJ { get; set; }
        public double BodyRetainedMechanicalEnergyJ { get; set; }
        public bool BodyWorkConverged { get; set; }
        public double BodyWorkStableDurationS { get; set; }
        public double FreePlateRecoilVelocityMps { get; set; }
        public double EffectiveContactAreaM2 { get; set; }

        /// <summary>
        /// Viscous Criterion, m/s: the maximum over time of the body deflection velocity
        /// times the compression fraction (body deflection over the profile's depth).
        /// Zero when the profile has no depth.
        /// </summary>
        public double ViscousCriterionMps { get; set; }

        /// <summary>Maximum body deflection over the profile's depth; zero without a depth.</summary>
        public double BodyCompressionFraction { get; set; }

        /// <summary>Peak body contact force over the prescribed contact area, Pa.</summary>
        public double PeakBodyPressurePa { get; set; }

        /// <summary>Work dissipated crushing the pad between panel and body, J.</summary>
        public double PadDissipationJ { get; set; }

        /// <summary>Permanent pad crush at the end of the run, mm.</summary>
        public double PadCrushMaxMm { get; set; }

        /// <summary>Energy lost accelerating fabric into a growing cone, J (woven packages).</summary>
        public double AccretionDissipationJ { get; set; }

        /// <summary>Final cone mass, kg (woven packages); the local zone mass otherwise.</summary>
        public double LocalZoneFinalMassKg { get; set; }

        /// <summary>Depth of the crater the panel left in a witness, mm: the backface signature. Zero for a chain.</summary>
        public double BackfaceSignatureMm { get; set; }

        /// <summary>Plastic work done on the witness, J, including what the panel's rest carried into it.</summary>
        public double WitnessDissipationJ { get; set; }

        public double IncidentNormalMomentumNs { get; set; }
        public double IncidentNormalEnergyJ { get; set; }
        public double ProjectileFinalVelocityMps { get; set; }
        public double FinalSystemMomentumNs { get; set; }
        public double FinalMechanicalEnergyJ { get; set; }
        public double ContactDissipationJ { get; set; }

        /// <summary>Panel/body interface dissipation; the pad/skin contact is elastic, so zero.</summary>
        public double InterfaceDissipationJ { get; set; }

        /// <summary>Dissipation in the body's visco-elastic stage (dampers and Maxwell branch).</summary>
        public double BodyFoundationDissipationJ { get; set; }

        /// <summary>Compatibility total: interface plus body-stage dissipation.</summary>
        public double BodyDissipationJ { get; set; }
        public double StructuralDissipationJ { get; set; }
        public double PlasticDissipationJ { get; set; }

        /// <summary>
        /// Elastic energy removed when a supplied intact brittle layer crosses its
        /// strain limit and is dropped from the surviving stiffness model. This is a
        /// closed reduced-order fracture reservoir, not a heat or fragment prediction.
        /// </summary>
        public double BrittleFractureDissipationJ { get; set; }

        public int ResolvedBrittleDropoutCount { get; set; }

        /// <summary>Kept at zero: the torso is free, nothing is grounded.</summary>
        public double FoundationImpulseNs { get; set; }
        public double MomentumBalanceErrorNs { get; set; }
        public double EnergyBalanceErrorJ { get; set; }

        /// <summary>Diagnostic stiffness of the linear plate branch at zero deflection.</summary>
        public double LinearFlexuralStiffnessNPerM { get; set; }

        /// <summary>Diagnostic coefficient in F = K3 q^3 for soft packages.</summary>
        public double MembraneCubicStiffnessNPerM3 { get; set; }

        /// <summary>Absolute flexural excursion used for constitutive-domain checks.</summary>
        public double MaximumAbsoluteFlexuralDeflectionMm { get; set; }

        internal double MaximumAbsoluteFlexuralDeflectionM { get; set; }
    }

    private sealed class LinearComponent
    {
        public int LayerIndex;
        public string Name = "";
        public LayerForm Form;
        public double Stiffness;
        public double YieldForce = double.PositiveInfinity;
        public double PlasticOffset;
        public double FailureDeflection = double.PositiveInfinity;
    }

    private sealed class Mechanics
    {
        public readonly List<LinearComponent> Components = new List<LinearComponent>();
        public bool HasBrittle;
        public double CubicStiffness;
        public double SoftFailureStrain = double.PositiveInfinity;
        public double EquivalentRadius;
        public double LinearStiffness;
        public Kinematics Kinematics;
    }

    /// <summary>
    /// The panel's two coordinates. PlateMode: A is the centre-of-mass translation, B
    /// the amplitude of the retained mode; the surface at the hit is A + φ·B. Cone: A is
    /// the cone, B the rest of the panel; the surface is A and the deflection A − B.
    /// </summary>
    private struct State
    {
        public double ProjectileX;
        public double ProjectileV;
        public double A;
        public double VA;
        public double B;
        public double VB;

        /// <summary>Wall (Lobdell m2) position and velocity.</summary>
        public double WallX;
        public double WallV;

        /// <summary>Torso (Lobdell m3) position and velocity.</summary>
        public double TorsoX;
        public double TorsoV;

        /// <summary>Displacement of the Maxwell branch's damper.</summary>
        public double MaxwellY;

        /// <summary>Permanent crush of the pad between panel and body, m.</summary>
        public double PadCrush;

        /// <summary>
        /// Mass of a woven package's cone, kg: what it has taken up so far. It only grows —
        /// fabric brought to the cone's speed stays with it on the rebound — so it is state,
        /// not a function of the current deflection.
        /// </summary>
        public double ConeMass;

        /// <summary>Depth of the crater in a witness so far, m: plastic, it only grows.</summary>
        public double WitnessDepth;
    }

    private struct Forces
    {
        public double ProjectileContact;

        /// <summary>Force through the pad/skin contact onto the wall, ≥ 0.</summary>
        public double BodyContact;

        /// <summary>Force of the stage on the torso (compressive positive).</summary>
        public double Stage;
        public double Internal;
        public double ProjectileDampingPower;
        public double StageDampingPower;
        public double MaxwellDampingPower;
        public double StructuralDampingPower;
        public double PlasticIncrement;

        /// <summary>Work spent crushing the pad in this evaluation, J.</summary>
        public double PadCrushIncrement;
    }

    /// <summary>Panel kinematics of a construction: a cone when nothing in it bends, a mode otherwise.</summary>
    public static Kinematics KinematicsOf(Construction construction)
    {
        if (construction?.Layers == null) return Kinematics.PlateMode;
        for (var n = 0; n < construction.Layers.Length; n++)
        {
            var layer = construction.Layers[n];
            if (layer != null && layer.Form != LayerForm.SoftFabric &&
                layer.State != LayerState.Failed)
                return Kinematics.PlateMode;
        }
        return Kinematics.Cone;
    }

    /// <summary>Generalised mass of the retained bending mode, kg.</summary>
    public static double ModalMassKg(Construction construction)
    {
        return construction.ParticipatingMassKg * ModalMassFraction;
    }

    /// <summary>Value of the momentum-free mode at the hit for a shape value of <paramref name="impactModeFactor"/>.</summary>
    public static double ModeValue(double impactModeFactor)
    {
        return impactModeFactor - ModeMean;
    }

    /// <summary>The projectile riding the cone: what the zone holds that is not fabric.</summary>
    private static double ConeRiderKg(Construction c)
    {
        return Math.Max(0.0, Math.Min(c.RetainedProjectileMassKg, c.LocalZoneMassKg));
    }

    /// <summary>
    /// The heaviest the cone can get: the membrane mode's share of the fabric plus the
    /// projectile it carries.
    /// </summary>
    public static double ConeMassCapKg(Construction c)
    {
        var rider = ConeRiderKg(c);
        return (c.ParticipatingMassKg - rider) * ConeMassShareCap + rider;
    }

    /// <summary>
    /// Mass of a cone of base radius r₀ + q·tanα: the fabric under that base, never less
    /// than the fabric of the zone, capped at the membrane mode's share, plus the retained
    /// projectile riding at the apex.
    /// </summary>
    public static double ConeMassKg(Construction c, double deflectionM)
    {
        var rider = ConeRiderKg(c);
        var zoneFabric = c.LocalZoneMassKg - rider;
        var fabricCap = (c.ParticipatingMassKg - rider) * ConeMassShareCap;
        if (!(c.ArealMassKgM2 > 0) || !(c.ConeSpreadTangent > 0) || !(c.LocalZoneRadiusM > 0))
            return Math.Min(fabricCap, zoneFabric) + rider;
        var radius = c.LocalZoneRadiusM + Math.Max(0.0, deflectionM) * c.ConeSpreadTangent;
        var grown = c.ArealMassKgM2 * Math.PI * radius * radius;
        return Math.Min(fabricCap, Math.Max(zoneFabric, grown)) + rider;
    }

    /// <summary>Evaluate a non-perforating impact using SI inputs.</summary>
    public static Response Evaluate(Construction construction, Impact impact, BodyProfile body)
    {
        if (construction == null || impact == null || body == null)
        {
            return Failure(EvaluationStatus.InvalidInput, "Construction, impact and body are required.");
        }

        var provenance = JoinProvenance(construction, impact, body);
        if (impact.Perforates)
        {
            return Failure(EvaluationStatus.Unsupported,
                "Perforation requires a terminal-ballistics and residual-projectile solution before BABT can be evaluated.",
                provenance);
        }

        if ((impact.ApplicabilityMinNormalVelocityMps > 0 &&
             impact.NormalVelocityMps < impact.ApplicabilityMinNormalVelocityMps) ||
            (impact.ApplicabilityMaxNormalVelocityMps > 0 &&
             impact.NormalVelocityMps > impact.ApplicabilityMaxNormalVelocityMps))
        {
            return Failure(EvaluationStatus.Unsupported,
                "Impact velocity is outside the supplied empirical applicability envelope of the contact law.",
                provenance);
        }

        // Readiness is checked before numerical fields so a resolver can deliberately
        // return an unsupported, partially populated profile without it being mislabeled
        // as malformed input or paying any per-hit integration cost.
        if (construction.Readiness == Readiness.Unsupported || impact.Readiness == Readiness.Unsupported ||
            body.Readiness == Readiness.Unsupported)
        {
            return Failure(EvaluationStatus.Unsupported,
                "Required construction, projectile-contact or body constitutive data are marked unsupported.",
                provenance);
        }

        var layerError = ValidateLayerStates(construction,
            "Failed layers require fracture, rupture or interface mechanics that this reduced model does not contain.");
        if (layerError != null) return Failure(EvaluationStatus.Unsupported, layerError, provenance);

        var invalid = Validate(construction, impact, body);
        if (invalid != null)
        {
            return Failure(EvaluationStatus.InvalidInput, invalid, provenance);
        }

        Mechanics mechanics;
        string mechanicsError;
        if (!TryBuildMechanics(construction, out mechanics, out mechanicsError))
        {
            return Failure(EvaluationStatus.Unsupported, mechanicsError, provenance);
        }

        var response = Integrate(construction, impact, body, mechanics, provenance);
        if (!response.IsValid)
        {
            return response;
        }

        return ConstitutiveDomainCheck(response, mechanics, provenance,
            "' exceeded its supplied constitutive strain limit; failure is not modelled.",
            "The soft package exceeded its supplied tensile strain limit; fibre rupture is not modelled.");
    }

    /// <summary>
    /// Evaluate plate/body motion from the coherent mechanical seed of an impact which
    /// the terminal-ballistics path has already resolved. No projectile contact or
    /// penetration work is solved again here.
    /// </summary>
    public static Response EvaluateTransferred(Construction construction,
        BabtTransferModel.Transfer transfer, BodyProfile body, Numerics numerics)
    {
        if (construction == null || transfer == null || body == null || numerics == null)
            return Failure(EvaluationStatus.InvalidInput,
                "Construction, resolved transfer, body and numerics are required.");

        var provenance = "construction: " + construction.Provenance +
                         "; resolved transfer: " + transfer.ProvenanceSummary +
                         "; body: " + body.Provenance + "; numerics: " + numerics.Provenance;
        if (!transfer.IsValid)
            return Failure(EvaluationStatus.InvalidInput,
                "The terminal-ballistics transfer is not a valid closed seed: " + transfer.Reason,
                provenance);
        if (construction.Readiness == Readiness.Unsupported || body.Readiness == Readiness.Unsupported ||
            numerics.Readiness == Readiness.Unsupported)
            return Failure(EvaluationStatus.Unsupported,
                "Required construction, body or numerical provenance is marked unsupported.", provenance);

        var layerError = ValidateLayerStates(construction,
            "A failed layer must be removed or replaced by a resolved surviving-structure estimate.");
        if (layerError != null) return Failure(EvaluationStatus.Unsupported, layerError, provenance);

        var invalid = ValidateConstructionAndBody(construction, body);
        if (invalid == null) invalid = ValidateNumerics(numerics);
        if (invalid == null &&
            (!NonNegativeFinite(transfer.MechanicalSeedEnergyJ) ||
             !NonNegativeFinite(transfer.TransferredNormalImpulseNs) ||
             !Finite(transfer.TranslationVelocityMps) || !Finite(transfer.FlexuralVelocityMps) ||
             !Finite(transfer.LocalInitialVelocityMps) || !Finite(transfer.RigidInitialVelocityMps)))
            invalid = "The resolved transfer contains non-finite or negative mechanical seed data.";
        if (invalid != null)
            return Failure(EvaluationStatus.InvalidInput, invalid, provenance);

        Mechanics mechanics;
        string mechanicsError;
        if (!TryBuildMechanics(construction, out mechanics, out mechanicsError))
            return Failure(EvaluationStatus.Unsupported, mechanicsError, provenance);

        // the seed must be the one this construction reconstructs from the transfer's
        // velocities: translation and mode for a plate, cone and rest for a package
        double va, vb;
        double reconstructedSeed;
        if (mechanics.Kinematics == Kinematics.PlateMode)
        {
            va = transfer.TranslationVelocityMps;
            vb = transfer.FlexuralVelocityMps;
            reconstructedSeed = 0.5 * construction.ParticipatingMassKg * va * va +
                                0.5 * ModalMassKg(construction) * vb * vb;
        }
        else
        {
            va = transfer.LocalInitialVelocityMps;
            vb = transfer.RigidInitialVelocityMps;
            var cone = ConeMassKg(construction, 0.0);
            reconstructedSeed = 0.5 * cone * va * va +
                                0.5 * (construction.ParticipatingMassKg - cone) * vb * vb;
        }
        var seedTolerance = RoundOffTolerance * Math.Max(1.0, transfer.MechanicalSeedEnergyJ);
        if (Math.Abs(reconstructedSeed - transfer.MechanicalSeedEnergyJ) > seedTolerance)
            return Failure(EvaluationStatus.InvalidInput,
                "Transfer velocities do not reconstruct the declared coherent mechanical seed.", provenance);

        // The step is the solver's own choice from the stiffness bounds; the energy
        // ledger is the acceptance. A run whose ledger does not close at that step is
        // not refused outright: the resolution is doubled and the run repeated, within
        // the caller's workload ceiling, a bounded number of times — a light cone taking
        // up fabric at a few hundred metres a second is first order in the step, and the
        // ledger says when the step was too coarse
        Mechanics finalMechanics;
        var policy = numerics;
        var response = IntegrateTransferred(construction, transfer, body, policy, mechanics,
            provenance, va, vb, out finalMechanics);
        for (var refinement = 0;
             refinement < MaximumStepRefinements && !response.IsValid &&
             response.Status == EvaluationStatus.NumericalFailure &&
             response.Reason.StartsWith(LedgerLimitExceeded, StringComparison.Ordinal);
             refinement++)
        {
            policy = Refined(policy);
            response = IntegrateTransferred(construction, transfer, body, policy, mechanics,
                provenance + "; step refined ×" + Math.Pow(2, refinement + 1).ToString("0") +
                " to close the energy ledger", va, vb, out finalMechanics);
        }
        if (!response.IsValid) return response;

        return ConstitutiveDomainCheck(response, finalMechanics, provenance,
            "' exceeded its supplied constitutive strain limit; further failure is not modelled.",
            "The surviving soft package exceeded its tensile strain limit; further rupture is not modelled.");
    }

    private static Response ConstitutiveDomainCheck(Response response, Mechanics mechanics,
        string provenance, string layerSuffix, string softReason)
    {
        var maxQ = response.MaximumAbsoluteFlexuralDeflectionM;
        for (var n = 0; n < mechanics.Components.Count; n++)
        {
            var component = mechanics.Components[n];
            if (maxQ > component.FailureDeflection)
                return Failure(EvaluationStatus.Unsupported,
                    "Layer '" + component.Name + layerSuffix, provenance);
        }
        if (mechanics.CubicStiffness > 0)
        {
            var softStrain = 2.0 * maxQ * maxQ /
                             (mechanics.EquivalentRadius * mechanics.EquivalentRadius);
            if (softStrain > mechanics.SoftFailureStrain)
                return Failure(EvaluationStatus.Unsupported, softReason, provenance);
        }
        return response;
    }

    private static string ValidateLayerStates(Construction construction, string failedReason)
    {
        if (construction.Layers == null) return null!;
        for (var n = 0; n < construction.Layers.Length; n++)
        {
            var layer = construction.Layers[n];
            if (layer == null) continue;
            if (layer.Readiness == Readiness.Unsupported)
                return "Layer '" + layer.Name + "' has no supported constitutive data.";
            if (layer.State == LayerState.Failed)
                return failedReason;
            if (layer.Form == LayerForm.SoftFabric && layer.BondedToPrevious)
                return "A soft package bonded to a preceding layer requires measured coupled ABD/interface behaviour.";
        }
        return null!;
    }

    private static Construction WithoutFailedBrittle(Construction source, bool[] failed,
        string provenanceSuffix)
    {
        var layers = new List<Layer>();
        var previousRemoved = false;
        for (var n = 0; n < source.Layers.Length; n++)
        {
            if (failed[n])
            {
                previousRemoved = true;
                continue;
            }
            var original = source.Layers[n];
            layers.Add(new Layer
            {
                Name = original.Name,
                Form = original.Form,
                State = original.State,
                ThicknessM = original.ThicknessM,
                DensityKgM3 = original.DensityKgM3,
                CoherentFraction = original.CoherentFraction,
                EffectiveThicknessFraction = original.EffectiveThicknessFraction,
                YoungModulusPa = original.YoungModulusPa,
                PoissonRatio = original.PoissonRatio,
                ExtensionalStiffnessNPerM = original.ExtensionalStiffnessNPerM,
                FlexuralRigidityNm = original.FlexuralRigidityNm,
                YieldStrengthPa = original.YieldStrengthPa,
                FailureStrain = original.FailureStrain,
                MembraneStiffnessNPerM = original.MembraneStiffnessNPerM,
                BondedToPrevious = original.BondedToPrevious && !previousRemoved &&
                                   layers.Count > 0,
                Provenance = original.Provenance,
                Readiness = original.Readiness,
            });
            previousRemoved = false;
        }
        return new Construction
        {
            WidthM = source.WidthM,
            HeightM = source.HeightM,
            ParticipatingMassKg = source.ParticipatingMassKg,
            LocalZoneMassKg = source.LocalZoneMassKg,
            RetainedProjectileMassKg = source.RetainedProjectileMassKg,
            ArealMassKgM2 = source.ArealMassKgM2,
            LocalZoneRadiusM = source.LocalZoneRadiusM,
            ConeSpreadTangent = source.ConeSpreadTangent,
            FlexuralDampingNsPerM = source.FlexuralDampingNsPerM,
            Boundary = source.Boundary,
            Layers = layers.ToArray(),
            Provenance = source.Provenance + provenanceSuffix,
            Readiness = source.Readiness,
        };
    }

    private static bool TryDropFailedBrittle(Construction construction,
        Mechanics mechanics, double q, out Construction surviving,
        out Mechanics survivingMechanics, out double removedEnergy,
        out int dropoutCount, out string error)
    {
        surviving = construction;
        survivingMechanics = mechanics;
        removedEnergy = 0.0;
        dropoutCount = 0;
        error = "";
        if (!mechanics.HasBrittle) return true;
        var failed = NoFailedLayers;
        for (var n = 0; n < mechanics.Components.Count; n++)
        {
            var component = mechanics.Components[n];
            if (component.Form != LayerForm.BrittleFace ||
                Math.Abs(q) + 1e-12 < component.FailureDeflection)
                continue;
            if (failed.Length == 0) failed = new bool[construction.Layers.Length];
            if (!failed[component.LayerIndex])
            {
                failed[component.LayerIndex] = true;
                dropoutCount++;
            }
        }
        if (dropoutCount == 0) return true;

        var before = FlexuralStoredPotential(q, mechanics);
        surviving = WithoutFailedBrittle(construction, failed,
            "; ideal-brittle dropout after supplied strain limit");
        var mechanicsError = "construction has no surviving layers";
        if (surviving.Layers.Length == 0 ||
            !TryBuildMechanics(surviving, out survivingMechanics, out mechanicsError))
        {
            error = "A brittle layer crossed its supplied strain limit but no supported " +
                    "surviving backing response remains: " + mechanicsError;
            return false;
        }
        // the kinematics do not change with the dropout: a plate whose face is gone
        // still bends on its backing, and the mode's mass is the panel's
        survivingMechanics.Kinematics = mechanics.Kinematics;
        CopyPlasticOffsets(mechanics, survivingMechanics);
        var after = FlexuralStoredPotential(q, survivingMechanics);
        var tolerance = 1e-10 * Math.Max(1.0, before);
        if (!Finite(before) || !Finite(after) || after > before + tolerance)
        {
            error = "Brittle stiffness dropout would add stored energy; the surviving bonded reduction is unsupported.";
            return false;
        }
        removedEnergy = Math.Max(0.0, before - after);
        return true;
    }

    private static double LimitStepAtBrittleThreshold(State state, double relativeAcceleration,
        Mechanics mechanics, double proposedStep)
    {
        if (!mechanics.HasBrittle) return proposedStep;
        var q0 = Deflection(state, mechanics);
        var relativeVelocity = DeflectionVelocity(state, mechanics);
        var q1 = q0 + (relativeVelocity + relativeAcceleration * proposedStep) * proposedStep;
        var limited = proposedStep;
        for (var n = 0; n < mechanics.Components.Count; n++)
        {
            var component = mechanics.Components[n];
            if (component.Form != LayerForm.BrittleFace ||
                Math.Abs(q0) >= component.FailureDeflection ||
                Math.Abs(q1) < component.FailureDeflection)
                continue;

            var low = 0.0;
            var high = proposedStep;
            for (var iteration = 0; iteration < 50; iteration++)
            {
                var middle = 0.5 * (low + high);
                var q = q0 + (relativeVelocity + relativeAcceleration * middle) * middle;
                if (Math.Abs(q) >= component.FailureDeflection) high = middle;
                else low = middle;
            }
            limited = Math.Min(limited, high);
        }
        return limited;
    }

    private static void CopyPlasticOffsets(Mechanics source, Mechanics target)
    {
        var used = new bool[source.Components.Count];
        for (var t = 0; t < target.Components.Count; t++)
        {
            var next = target.Components[t];
            for (var s = 0; s < source.Components.Count; s++)
            {
                var prior = source.Components[s];
                if (used[s] || prior.Form != next.Form || prior.Name != next.Name) continue;
                next.PlasticOffset = prior.PlasticOffset;
                used[s] = true;
                break;
            }
        }
    }

    private static double FlexuralStoredPotential(double q, Mechanics mechanics)
    {
        var energy = 0.25 * mechanics.CubicStiffness * q * q * q * q;
        for (var n = 0; n < mechanics.Components.Count; n++)
        {
            var elastic = q - mechanics.Components[n].PlasticOffset;
            energy += 0.5 * mechanics.Components[n].Stiffness * elastic * elastic;
        }
        return energy;
    }

    private static string Validate(Construction c, Impact i, BodyProfile b)
    {
        var shared = ValidateConstructionAndBody(c, b);
        if (shared != null) return shared;
        if (!Enum.IsDefined(typeof(Readiness), i.Readiness))
            return "Impact readiness must be defined.";
        if (String.IsNullOrWhiteSpace(i.Provenance))
            return "Impact provenance is required.";
        if (!PositiveFinite(i.ProjectileMassKg) || !Finite(i.NormalVelocityMps) || i.NormalVelocityMps < 0)
            return "Projectile mass must be positive and normal velocity non-negative.";
        if (!NonNegativeFinite(i.ApplicabilityMinNormalVelocityMps) ||
            !NonNegativeFinite(i.ApplicabilityMaxNormalVelocityMps) ||
            (i.ApplicabilityMaxNormalVelocityMps > 0 &&
             i.ApplicabilityMaxNormalVelocityMps < i.ApplicabilityMinNormalVelocityMps))
            return "The optional contact-law velocity envelope is invalid.";
        if (!PositiveFinite(i.ProjectileContactStiffnessNPerM) ||
            !NonNegativeFinite(i.ProjectileContactDampingNsPerM) || !PositiveFinite(i.ContactAreaM2))
            return "Projectile contact stiffness, damping and contact area must be supplied.";
        if (!Finite(i.ImpactModeFactor) || i.ImpactModeFactor < 0 || i.ImpactModeFactor > 1)
            return "The impact mode factor must lie in [0, 1].";
        if (!PositiveFinite(i.TimeStepS) || !PositiveFinite(i.SimulationDurationS))
            return "A finite positive integration step and duration are required.";
        if (i.MaximumIntegrationSteps <= 0 || !PositiveFinite(i.MinimumStepsPerPeriod) ||
            !PositiveFinite(i.MaximumRelativeEnergyError) ||
            !NonNegativeFinite(i.SettledVelocityToleranceMps) ||
            !NonNegativeFinite(i.SettledForceToleranceN))
            return "Explicit integration workload, temporal resolution and energy-error limits are required.";
        if (Math.Ceiling(i.SimulationDurationS / i.TimeStepS) > i.MaximumIntegrationSteps)
            return "The requested integration exceeds its caller-supplied workload ceiling.";
        return null!;
    }

    private static string ValidateConstructionAndBody(Construction c, BodyProfile b)
    {
        if (!PositiveFinite(c.WidthM) || !PositiveFinite(c.HeightM))
            return "Construction width and height must be finite and positive.";
        if (!PositiveFinite(c.ParticipatingMassKg) || !PositiveFinite(c.LocalZoneMassKg) ||
            c.LocalZoneMassKg > c.ParticipatingMassKg)
            return "Participating and local-zone panel masses must be finite, positive, externally resolved and ordered.";
        if (!NonNegativeFinite(c.RetainedProjectileMassKg) || c.RetainedProjectileMassKg > c.LocalZoneMassKg)
            return "The retained projectile mass must be finite, non-negative and within the local zone that holds it.";
        if (!NonNegativeFinite(c.ArealMassKgM2) || !NonNegativeFinite(c.LocalZoneRadiusM) ||
            !NonNegativeFinite(c.ConeSpreadTangent))
            return "Areal mass, bulge radius and cone spread must be finite and non-negative.";
        if (!NonNegativeFinite(c.FlexuralDampingNsPerM))
            return "Panel flexural damping must be finite and non-negative.";
        if (!Enum.IsDefined(typeof(BoundaryCondition), c.Boundary) ||
            c.Boundary != BoundaryCondition.SimplySupported)
            return "Only the explicitly selected simply-supported reduction is implemented.";
        if (!Enum.IsDefined(typeof(Readiness), c.Readiness) ||
            !Enum.IsDefined(typeof(Readiness), b.Readiness))
            return "Construction and body readiness values must be defined.";
        if (c.Layers == null || c.Layers.Length == 0)
            return "At least one construction layer is required.";
        if (String.IsNullOrWhiteSpace(c.Provenance) || String.IsNullOrWhiteSpace(b.Provenance))
            return "Construction and body provenance are required.";
        if (!NonNegativeFinite(b.PadThicknessM) || !NonNegativeFinite(b.PadStiffnessNPerM) ||
            !NonNegativeFinite(b.PadPlateauForceN) || !Finite(b.PadDensificationStrain) ||
            !NonNegativeFinite(b.DepthM))
            return "Pad thickness, stiffness, plateau force, densification strain and body depth must be finite and non-negative.";
        if (b.IsWitness && b.PadThicknessM > 0)
            return "A witness takes no pad: the panel indents it directly.";
        if (b.PadThicknessM > 0 &&
            (!(b.PadStiffnessNPerM > 0) || !(b.PadPlateauForceN > 0) ||
             b.PadDensificationStrain <= 0 || b.PadDensificationStrain >= 1))
            return "A pad requires positive stiffness and plateau force and a densification strain in (0,1).";

        for (var n = 0; n < c.Layers.Length; n++)
        {
            var l = c.Layers[n];
            if (l == null) return "Construction layers cannot contain null entries.";
            if (String.IsNullOrWhiteSpace(l.Name) || String.IsNullOrWhiteSpace(l.Provenance))
                return "Every layer requires a name and provenance.";
            if (!Enum.IsDefined(typeof(LayerForm), l.Form) ||
                !Enum.IsDefined(typeof(LayerState), l.State) ||
                !Enum.IsDefined(typeof(Readiness), l.Readiness))
                return "Layer '" + l.Name + "' contains an undefined form, state or readiness value.";
            if (!PositiveFinite(l.ThicknessM) || !PositiveFinite(l.DensityKgM3) ||
                !Finite(l.CoherentFraction) || l.CoherentFraction <= 0 || l.CoherentFraction > 1 ||
                !Finite(l.EffectiveThicknessFraction) || l.EffectiveThicknessFraction <= 0 ||
                l.EffectiveThicknessFraction > 1)
                return "Layer '" + l.Name +
                       "' requires finite positive thickness/density and coherent/effective-thickness fractions in (0,1].";

            if (l.Form == LayerForm.MetalPlate || l.Form == LayerForm.BrittleFace)
            {
                if (!PositiveFinite(l.YoungModulusPa) || !Finite(l.PoissonRatio) ||
                    l.PoissonRatio <= -1.0 || l.PoissonRatio >= 0.5)
                    return "Layer '" + l.Name + "' requires valid isotropic E and Poisson ratio.";
                if (l.Form == LayerForm.MetalPlate &&
                    (!PositiveFinite(l.YieldStrengthPa) || !PositiveFinite(l.FailureStrain) ||
                     l.FailureStrain <= l.YieldStrengthPa / l.YoungModulusPa))
                    return "Metal layer '" + l.Name +
                           " requires yield strength and a larger constitutive failure-strain limit.";
                if (l.Form == LayerForm.BrittleFace && !PositiveFinite(l.FailureStrain))
                    return "Brittle layer '" + l.Name + "' requires an elastic-domain strain limit.";
            }
            else if (l.Form == LayerForm.RigidLaminate)
            {
                if (!PositiveFinite(l.ExtensionalStiffnessNPerM) || !PositiveFinite(l.FlexuralRigidityNm) ||
                    !PositiveFinite(l.FailureStrain))
                    return "Rigid laminate '" + l.Name + "' requires measured A, D and a strain limit.";
            }
            else if (l.Form == LayerForm.SoftFabric)
            {
                if (!PositiveFinite(l.MembraneStiffnessNPerM) || !PositiveFinite(l.FailureStrain))
                    return "Soft package '" + l.Name + "' requires measured membrane stiffness and failure strain.";
            }
        }

        if (b.IsWitness)
        {
            if (!PositiveFinite(b.WitnessYieldPressurePa) || !NonNegativeFinite(b.InitialGapM))
                return "A witness requires a finite positive yield pressure and a non-negative gap.";
            if (!(c.LocalZoneRadiusM > 0) && !PositiveFinite(b.EffectiveContactAreaM2))
                return "A witness needs the cone's footprint or an effective contact area to be pressed over.";
            return null!;
        }
        if (!PositiveFinite(b.WallMassKg) || !PositiveFinite(b.SkinStiffnessNPerM) ||
            !PositiveFinite(b.StageStiffnessNPerM) || !NonNegativeFinite(b.StageStiffeningDeflectionM) ||
            !Finite(b.StageStiffeningFactor) || b.StageStiffeningFactor < 1.0 ||
            !NonNegativeFinite(b.StageCompressionDampingNsPerM) ||
            !NonNegativeFinite(b.StageExtensionDampingNsPerM) ||
            !NonNegativeFinite(b.ViscoelasticStiffnessNPerM) ||
            !NonNegativeFinite(b.ViscoelasticDampingNsPerM) ||
            !PositiveFinite(b.TorsoMassKg) || !NonNegativeFinite(b.InitialGapM) ||
            !PositiveFinite(b.EffectiveContactAreaM2))
            return "Body wall mass, skin and stage laws, torso mass, gap and contact area must be supplied.";
        if ((b.ViscoelasticStiffnessNPerM > 0) != (b.ViscoelasticDampingNsPerM > 0))
            return "A Maxwell branch needs both its spring and its damper, or neither.";

        return null!;
    }

    private static string ValidateNumerics(Numerics n)
    {
        if (!Enum.IsDefined(typeof(Readiness), n.Readiness))
            return "Numerical-control readiness must be defined.";
        if (String.IsNullOrWhiteSpace(n.Provenance))
            return "Numerical-control provenance is required.";
        if (!PositiveFinite(n.TimeStepS) || !PositiveFinite(n.SimulationDurationS))
            return "A finite positive integration step and duration are required.";
        if (n.MaximumIntegrationSteps <= 0 || !PositiveFinite(n.MinimumStepsPerPeriod) ||
            !PositiveFinite(n.MaximumRelativeEnergyError) ||
            !NonNegativeFinite(n.SettledVelocityToleranceMps) ||
            !NonNegativeFinite(n.SettledForceToleranceN))
            return "Explicit integration workload, temporal resolution and energy-error limits are required.";
        if (Math.Ceiling(n.SimulationDurationS / n.TimeStepS) > n.MaximumIntegrationSteps)
            return "The requested integration exceeds its caller-supplied workload ceiling.";
        return null!;
    }

    private static bool TryBuildMechanics(Construction construction, out Mechanics mechanics,
        out string error)
    {
        mechanics = new Mechanics();
        error = "";
        var area = construction.WidthM * construction.HeightM;
        mechanics.EquivalentRadius = Math.Sqrt(area / Math.PI);
        var curvatureFactor = Math.PI * Math.PI *
                              Math.Max(1.0 / (construction.WidthM * construction.WidthM),
                                  1.0 / (construction.HeightM * construction.HeightM));
        var lambda = Math.PI * Math.PI / (construction.WidthM * construction.WidthM) +
                     Math.PI * Math.PI / (construction.HeightM * construction.HeightM);
        var modalFactor = area * lambda * lambda / 4.0;

        var first = 0;
        while (first < construction.Layers.Length)
        {
            var end = first + 1;
            while (end < construction.Layers.Length && construction.Layers[end].BondedToPrevious)
                end++;

            var hasSoft = false;
            for (var j = first; j < end; j++)
                hasSoft |= construction.Layers[j].Form == LayerForm.SoftFabric;
            if (hasSoft && end - first > 1)
            {
                error = "Soft and rigid layers need an interface/contact model; a bonded mixed group is unsupported.";
                return false;
            }

            if (hasSoft)
            {
                var soft = construction.Layers[first];
                // Equal-area circular membrane with w=q(1-r^2/R^2):
                // epsilon_r = .5(dw/dr)^2 and U = (2*pi/3) A q^4/R^2,
                // hence F = dU/dq = (8*pi/3) A q^3/R^2. This is a declared
                // one-mode reduction; the supplied package A carries weave/crimp.
                mechanics.CubicStiffness += 8.0 * Math.PI * soft.MembraneStiffnessNPerM *
                                              soft.CoherentFraction *
                                              soft.EffectiveThicknessFraction /
                                              (3.0 * mechanics.EquivalentRadius * mechanics.EquivalentRadius);
                mechanics.SoftFailureStrain = Math.Min(mechanics.SoftFailureStrain, soft.FailureStrain);
                first = end;
                continue;
            }

            var totalThickness = 0.0;
            var sumA = 0.0;
            var sumAz = 0.0;
            for (var j = first; j < end; j++)
            {
                var layer = construction.Layers[j];
                var a = ExtensionalStiffness(layer);
                var centre = totalThickness + layer.ThicknessM / 2.0;
                totalThickness += layer.ThicknessM;
                sumA += a;
                sumAz += a * centre;
            }

            if (!(sumA > 0) || !Finite(sumA))
            {
                error = "A bonded rigid group has no finite extensional stiffness.";
                return false;
            }

            var neutral = sumAz / sumA;
            var z = 0.0;
            for (var j = first; j < end; j++)
            {
                var layer = construction.Layers[j];
                var centre = z + layer.ThicknessM / 2.0;
                var a = ExtensionalStiffness(layer);
                // Classical laminate parallel-axis assembly: D = sum(D_i+A_i dz^2).
                var d = IntrinsicFlexuralRigidity(layer) + a * (centre - neutral) * (centre - neutral);
                // Simply-supported rectangular mode sin(pi*x/a)sin(pi*y/b):
                // K = D*a*b/4 * ((pi/a)^2+(pi/b)^2)^2.
                var stiffness = d * modalFactor;
                var component = new LinearComponent
                {
                    LayerIndex = j,
                    Name = layer.Name,
                    Form = layer.Form,
                    Stiffness = stiffness,
                };

                // Keep the authored layer centre within a bonded stack while using the
                // retained structural thickness for the two constitutive surfaces.
                // For an isolated plate this makes q_y proportional to 1/f; together
                // with D proportional to f^3, its yield force/moment scales as f^2.
                var effectiveHalfThickness = layer.ThicknessM *
                                             layer.EffectiveThicknessFraction / 2.0;
                var farthest = Math.Abs(centre - neutral) + effectiveHalfThickness;
                if (layer.Form == LayerForm.MetalPlate)
                {
                    var yieldStrain = layer.YieldStrengthPa / layer.YoungModulusPa;
                    var yieldQ = yieldStrain / (curvatureFactor * farthest);
                    component.YieldForce = stiffness * yieldQ;
                    if (layer.FailureStrain > 0)
                        component.FailureDeflection = layer.FailureStrain /
                                                     (curvatureFactor * farthest);
                }
                else
                {
                    component.FailureDeflection = layer.FailureStrain /
                                                 (curvatureFactor * farthest);
                }

                mechanics.Components.Add(component);
                mechanics.HasBrittle |= layer.Form == LayerForm.BrittleFace;
                mechanics.LinearStiffness += stiffness;
                z += layer.ThicknessM;
            }

            first = end;
        }

        if (!(mechanics.LinearStiffness > 0 || mechanics.CubicStiffness > 0))
        {
            error = "The construction has no supported flexural or membrane resistance.";
            return false;
        }

        mechanics.Kinematics = mechanics.LinearStiffness > 0 ? Kinematics.PlateMode : Kinematics.Cone;
        return true;
    }

    private static double ExtensionalStiffness(Layer layer)
    {
        if (layer.Form == LayerForm.RigidLaminate)
            return layer.ExtensionalStiffnessNPerM * layer.CoherentFraction *
                   layer.EffectiveThicknessFraction;
        return layer.YoungModulusPa * layer.ThicknessM * layer.CoherentFraction *
               layer.EffectiveThicknessFraction /
               (1.0 - layer.PoissonRatio * layer.PoissonRatio);
    }

    private static double IntrinsicFlexuralRigidity(Layer layer)
    {
        var retainedCubed = layer.EffectiveThicknessFraction *
                            layer.EffectiveThicknessFraction *
                            layer.EffectiveThicknessFraction;
        if (layer.Form == LayerForm.RigidLaminate)
            return layer.FlexuralRigidityNm * layer.CoherentFraction * retainedCubed;
        return layer.YoungModulusPa * layer.ThicknessM * layer.ThicknessM * layer.ThicknessM /
               (12.0 * (1.0 - layer.PoissonRatio * layer.PoissonRatio)) *
               layer.CoherentFraction * retainedCubed;
    }

    // --- Panel kinematics: the two coordinates read through one set of helpers ---

    /// <summary>The flexural deflection q: the mode amplitude, or the cone's lead over the rest.</summary>
    private static double Deflection(State s, Mechanics m)
    {
        return m.Kinematics == Kinematics.PlateMode ? s.B : s.A - s.B;
    }

    private static double DeflectionVelocity(State s, Mechanics m)
    {
        return m.Kinematics == Kinematics.PlateMode ? s.VB : s.VA - s.VB;
    }

    /// <summary>The panel surface at the hit, where the contact acts.</summary>
    private static double Surface(State s, Mechanics m, double modeValue)
    {
        return m.Kinematics == Kinematics.PlateMode ? s.A + modeValue * s.B : s.A;
    }

    private static double SurfaceVelocity(State s, Mechanics m, double modeValue)
    {
        return m.Kinematics == Kinematics.PlateMode ? s.VA + modeValue * s.VB : s.VA;
    }

    private static double CentreOfMass(State s, Construction c, Mechanics m)
    {
        if (m.Kinematics == Kinematics.PlateMode) return s.A;
        var cone = s.ConeMass;
        return (cone * s.A + (c.ParticipatingMassKg - cone) * s.B) / c.ParticipatingMassKg;
    }

    private static double CentreOfMassVelocity(State s, Construction c, Mechanics m)
    {
        if (m.Kinematics == Kinematics.PlateMode) return s.VA;
        var cone = s.ConeMass;
        return (cone * s.VA + (c.ParticipatingMassKg - cone) * s.VB) / c.ParticipatingMassKg;
    }

    private static double PanelMomentum(State s, Construction c, Mechanics m)
    {
        if (m.Kinematics == Kinematics.PlateMode) return c.ParticipatingMassKg * s.VA;
        var cone = s.ConeMass;
        return cone * s.VA + (c.ParticipatingMassKg - cone) * s.VB;
    }

    private static double PanelKineticEnergy(State s, Construction c, Mechanics m)
    {
        if (m.Kinematics == Kinematics.PlateMode)
            return 0.5 * c.ParticipatingMassKg * s.VA * s.VA +
                   0.5 * ModalMassKg(c) * s.VB * s.VB;
        var cone = s.ConeMass;
        return 0.5 * cone * s.VA * s.VA + 0.5 * (c.ParticipatingMassKg - cone) * s.VB * s.VB;
    }

    /// <summary>Effective mass of the panel surface at the hit, for the contact's frequency bound.</summary>
    private static double SurfaceEffectiveMass(Construction c, Mechanics m, double modeValue, double coneMassKg)
    {
        if (m.Kinematics == Kinematics.PlateMode)
            return 1.0 / (1.0 / c.ParticipatingMassKg + modeValue * modeValue / ModalMassKg(c));
        return coneMassKg;
    }

    /// <summary>Reduced mass of the flexural coordinate, for the flexural frequency bound.</summary>
    private static double FlexuralReducedMass(Construction c, Mechanics m, double coneMassKg)
    {
        if (m.Kinematics == Kinematics.PlateMode) return ModalMassKg(c);
        var rest = c.ParticipatingMassKg - coneMassKg;
        return coneMassKg * rest / c.ParticipatingMassKg;
    }

    /// <summary>
    /// Advance the panel one step from the forces at the surface (positive pushes the
    /// surface inward: the projectile) and against it (the body contact), returning the
    /// relative acceleration of the flexural coordinate for brittle step limiting. A cone's
    /// mass is the one it has now; what it takes up this step is merged after the step.
    /// </summary>
    private static double PanelAccelerations(State s, Construction c, Mechanics m,
        double modeValue, double surfaceForce, Forces forces, out double accA, out double accB)
    {
        if (m.Kinematics == Kinematics.PlateMode)
        {
            accA = surfaceForce / c.ParticipatingMassKg;
            accB = (modeValue * surfaceForce - forces.Internal) / ModalMassKg(c);
            return accB;
        }

        var cone = s.ConeMass;
        var rest = c.ParticipatingMassKg - cone;
        accA = (surfaceForce - forces.Internal) / cone;
        accB = forces.Internal / rest;
        return accA - accB;
    }

    /// <summary>
    /// The fabric a deepening cone takes up this step joins it inelastically: it was
    /// moving with the rest, it leaves at the cone's speed, momentum is kept exactly and
    /// the kinetic energy the merge costs goes to the ledger. The cone never shrinks: on
    /// the rebound it keeps what it took up. Exact for any increment, so no step bound is
    /// needed for the accretion itself.
    /// </summary>
    private static void AccreteCone(ref State state, Construction c, Mechanics m, Ledger ledger)
    {
        if (m.Kinematics != Kinematics.Cone) return;
        var grown = Math.Max(state.ConeMass, ConeMassKg(c, Deflection(state, m)));
        var increment = grown - state.ConeMass;
        if (increment <= 0) return;
        var relative = state.VA - state.VB;
        ledger.Accretion += 0.5 * state.ConeMass * increment / grown * relative * relative;
        state.VA = (state.ConeMass * state.VA + increment * state.VB) / grown;
        state.ConeMass = grown;
    }

    private static Response Integrate(Construction c, Impact i, BodyProfile b,
        Mechanics mechanics, string provenance)
    {
        var response = new Response
        {
            IsValid = true,
            Status = EvaluationStatus.Complete,
            Readiness = MinimumReadiness(c, i, b),
            Reason = "Mechanically complete reduced-order result; empirical calibration is still required.",
            ProvenanceSummary = provenance,
            EffectiveContactAreaM2 = b.EffectiveContactAreaM2,
            Kinematics = mechanics.Kinematics,
            IncidentNormalMomentumNs = i.ProjectileMassKg * i.NormalVelocityMps,
            IncidentNormalEnergyJ = 0.5 * i.ProjectileMassKg * i.NormalVelocityMps * i.NormalVelocityMps,
            LinearFlexuralStiffnessNPerM = mechanics.LinearStiffness,
            MembraneCubicStiffnessNPerM3 = mechanics.CubicStiffness,
        };

        var modeValue = mechanics.Kinematics == Kinematics.PlateMode ? ModeValue(i.ImpactModeFactor) : 1.0;
        var state = new State { ProjectileV = i.NormalVelocityMps, ConeMass = ConeMassKg(c, 0.0) };

        var linearOmega = MaximumAngularFrequency(c, b, mechanics, modeValue, 0.0, state.ConeMass, i);
        if (i.TimeStepS * linearOmega * i.MinimumStepsPerPeriod > 2.0 * Math.PI)
        {
            return Failure(EvaluationStatus.NumericalFailure,
                "The supplied time step does not resolve the shortest linearised period.", provenance);
        }
        if (i.TimeStepS * MaximumDampingRate(c, b, mechanics, state.ConeMass, i) >= 2.0)
        {
            return Failure(EvaluationStatus.NumericalFailure,
                "The supplied time step is outside the explicit damping stability bound.", provenance);
        }
        var ledger = new Ledger();
        var requestedSteps = (int)Math.Ceiling(i.SimulationDurationS / i.TimeStepS);
        var elapsed = 0.0;
        for (var step = 0; step < requestedSteps; step++)
        {
            var dt = Math.Min(i.TimeStepS, i.SimulationDurationS - elapsed);
            var forces = CalculateForces(ref state, c, i, b, mechanics, modeValue, true);
            var surfaceForce = forces.ProjectileContact - forces.BodyContact;
            double accA, accB;
            PanelAccelerations(state, c, mechanics, modeValue, surfaceForce, forces,
                out accA, out accB);
            var projectileA = -forces.ProjectileContact / i.ProjectileMassKg;

            Advance(ref state, c, b, mechanics, forces, accA, accB, projectileA, dt, ledger, modeValue);

            var q = Deflection(state, mechanics);
            var currentOmega = MaximumAngularFrequency(c, b, mechanics, modeValue, q, state.ConeMass, i);
            if (dt * currentOmega * i.MinimumStepsPerPeriod > 2.0 * Math.PI)
            {
                return Failure(EvaluationStatus.NumericalFailure,
                    "Membrane tangent stiffness moved beyond the supplied time-step resolution.", provenance);
            }

            if (!FiniteState(state) || !ledger.Finite())
            {
                return Failure(EvaluationStatus.NumericalFailure,
                    "The reduced integration became non-finite; reduce the supplied time step or revise the profile.",
                    provenance);
            }

            elapsed += dt;
            response.IntegrationSteps = step + 1;
        }

        var finalForces = CalculateForces(ref state, c, i, b, mechanics, modeValue, false);
        var finalEnergy = MechanicalEnergy(state, c, i, b, mechanics, modeValue);
        var finalMomentum = i.ProjectileMassKg * state.ProjectileV + PanelMomentum(state, c, mechanics) +
                            b.WallMassKg * state.WallV + b.TorsoMassKg * state.TorsoV +
                            (b.IsWitness ? ledger.BodyImpulse : 0.0);

        Report(response, state, c, b, mechanics, ledger, finalForces, elapsed);
        response.ProjectileFinalVelocityMps = state.ProjectileV;
        response.FinalSystemMomentumNs = finalMomentum;
        response.FinalMechanicalEnergyJ = finalEnergy;
        response.ContactDissipationJ = ledger.Contact;
        response.MomentumBalanceErrorNs = finalMomentum - response.IncidentNormalMomentumNs;
        response.EnergyBalanceErrorJ = finalEnergy + ledger.Total() - response.IncidentNormalEnergyJ;

        if (response.IncidentNormalEnergyJ > 0 &&
            Math.Abs(response.EnergyBalanceErrorJ) / response.IncidentNormalEnergyJ > i.MaximumRelativeEnergyError)
        {
            return Failure(EvaluationStatus.NumericalFailure,
                "The completed integration exceeded its caller-supplied energy-ledger error limit.", provenance);
        }
        var maximumSpeed = Math.Max(Math.Abs(state.VA),
            Math.Max(Math.Abs(state.VB), Math.Max(Math.Abs(state.WallV), Math.Abs(state.TorsoV))));
        if (maximumSpeed > i.SettledVelocityToleranceMps ||
            finalForces.ProjectileContact > i.SettledForceToleranceN ||
            finalForces.BodyContact > i.SettledForceToleranceN ||
            Math.Abs(finalForces.Internal) > i.SettledForceToleranceN)
        {
            response.Status = EvaluationStatus.IncompleteTimeHorizon;
            response.Reason = "The supplied simulation horizon ended before the reduced system met its supplied settling tolerances.";
        }
        return response;
    }

    /// <summary>
    /// The acceptance criterion of the transferred response, asked during the run once
    /// the minimum horizon has passed and again for the final verdict: no contact force
    /// above the tolerance, the free panel receding from the body, and no body contact
    /// for four retained flexural periods at the current tangent stiffness.
    /// </summary>
    private static bool WorkIsStable(ref State state, Construction c, BodyProfile b, Numerics n,
        Mechanics mechanics, double modeValue, double elapsed, double lastBodyContactTime, double maxAbsQ)
    {
        var forces = CalculatePlateBodyForces(ref state, c, b, mechanics, modeValue, false);
        if (forces.BodyContact > n.SettledForceToleranceN) return false;
        var flexuralTangent = mechanics.LinearStiffness +
                              3.0 * mechanics.CubicStiffness * maxAbsQ * maxAbsQ;
        var flexuralOmega = Math.Sqrt(flexuralTangent /
                                      FlexuralReducedMass(c, mechanics, state.ConeMass));
        var recoil = CentreOfMassVelocity(state, c, mechanics);
        if (recoil - state.WallV > n.SettledVelocityToleranceMps) return false;
        var noContactGuard = flexuralOmega > 0 ? 8.0 * Math.PI / flexuralOmega : elapsed;
        return elapsed - lastBodyContactTime >= noContactGuard;
    }

    private static Response IntegrateTransferred(Construction c,
        BabtTransferModel.Transfer transfer, BodyProfile b, Numerics n, Mechanics mechanics,
        string provenance, double initialVa, double initialVb, out Mechanics finalMechanics)
    {
        finalMechanics = mechanics;
        var response = new Response
        {
            IsValid = true,
            Status = EvaluationStatus.Complete,
            Readiness = MinimumReadiness(c, transfer, b, n),
            Reason = "Transferred mechanical response integrated from the resolved impulse/energy seed.",
            ProvenanceSummary = provenance,
            UsesResolvedTransferSeed = true,
            Kinematics = mechanics.Kinematics,
            EffectiveContactAreaM2 = b.EffectiveContactAreaM2,
            IncidentNormalMomentumNs = transfer.TransferredNormalImpulseNs,
            IncidentNormalEnergyJ = transfer.MechanicalSeedEnergyJ,
            LinearFlexuralStiffnessNPerM = mechanics.LinearStiffness,
            MembraneCubicStiffnessNPerM3 = mechanics.CubicStiffness,
        };
        var modeValue = mechanics.Kinematics == Kinematics.PlateMode
            ? ModeValue(transfer.ImpactModeFactor)
            : 1.0;
        if (transfer.MechanicalSeedEnergyJ <= 0 || transfer.TransferredNormalImpulseNs <= 0)
        {
            response.Reason = "Zero coherent mechanical seed; no plate/body motion to integrate.";
            response.IntegrationTimeStepS = n.TimeStepS;
            response.BodyWorkConverged = true;
            response.LocalZoneFinalMassKg = c.LocalZoneMassKg;
            return response;
        }

        var state = new State { VA = initialVa, VB = initialVb, ConeMass = ConeMassKg(c, 0.0) };
        var boundedOmega = MaximumTransferredAngularFrequencyBound(c, b, mechanics, modeValue,
            transfer.MechanicalSeedEnergyJ);
        var integrationStep = Math.Min(n.TimeStepS,
            2.0 * Math.PI / (boundedOmega * n.MinimumStepsPerPeriod));
        var dampingRate = MaximumDampingRate(c, b, mechanics, state.ConeMass, null!);
        if (dampingRate > 0) integrationStep = Math.Min(integrationStep, 1.0 / dampingRate);
        if (b.IsWitness)
        {
            // the surface's stop in the witness is the shortest event of the run: the cone's
            // momentum against the yield force over its first footprint, resolved like a period
            var yieldForce = WitnessForce(c, b, 0.0);
            var stop = yieldForce > 0 ? state.ConeMass * Math.Abs(initialVa) / yieldForce : 0.0;
            if (stop > 0) integrationStep = Math.Min(integrationStep, stop / n.MinimumStepsPerPeriod);
        }
        if (!PositiveFinite(integrationStep) ||
            Math.Ceiling(n.SimulationDurationS / integrationStep) > n.MaximumIntegrationSteps)
            return Failure(EvaluationStatus.NumericalFailure,
                "The conservative transferred-response step exceeds the workload ceiling.", provenance);
        response.IntegrationTimeStepS = integrationStep;

        var ledger = new Ledger();
        var lastBodyContactTime = 0.0;
        var maxAbsQ = 0.0;

        // The configured duration is the MINIMUM horizon. Past it the integration runs on
        // until panel/body work is stable by the acceptance criterion (the same one the
        // final verdict applies), and stops as soon as it is; the caller's step ceiling is
        // the hard bound and ends in IncompleteTimeHorizon. The step itself is fixed at
        // the start.
        var elapsed = 0.0;
        for (var step = 0; step < n.MaximumIntegrationSteps; step++)
        {
            if (elapsed >= n.SimulationDurationS &&
                WorkIsStable(ref state, c, b, n, mechanics, modeValue, elapsed, lastBodyContactTime, maxAbsQ))
            {
                break;
            }

            var dt = elapsed < n.SimulationDurationS
                ? Math.Min(integrationStep, n.SimulationDurationS - elapsed)
                : integrationStep;
            var trialForces = CalculatePlateBodyForces(ref state, c, b, mechanics, modeValue, false);
            double trialA, trialB;
            var relativeAcceleration = PanelAccelerations(state, c, mechanics, modeValue,
                -trialForces.BodyContact, trialForces, out trialA, out trialB);
            dt = LimitStepAtBrittleThreshold(state, relativeAcceleration, mechanics, dt);

            var forces = CalculatePlateBodyForces(ref state, c, b, mechanics, modeValue, true);
            double accA, accB;
            PanelAccelerations(state, c, mechanics, modeValue, -forces.BodyContact, forces,
                out accA, out accB);
            Advance(ref state, c, b, mechanics, forces, accA, accB, 0.0, dt, ledger, modeValue);
            if (forces.BodyContact > n.SettledForceToleranceN)
                lastBodyContactTime = elapsed + dt;

            var q = Deflection(state, mechanics);
            Construction survivingConstruction;
            Mechanics survivingMechanics;
            double fractureIncrement;
            int dropoutIncrement;
            string dropoutError;
            if (!TryDropFailedBrittle(c, mechanics, q, out survivingConstruction,
                    out survivingMechanics, out fractureIncrement, out dropoutIncrement,
                    out dropoutError))
                return Failure(EvaluationStatus.Unsupported, dropoutError, provenance);
            if (dropoutIncrement > 0)
            {
                c = survivingConstruction;
                mechanics = survivingMechanics;
                finalMechanics = mechanics;
                ledger.Brittle += fractureIncrement;
                ledger.BrittleDropouts += dropoutIncrement;
                response.LinearFlexuralStiffnessNPerM = mechanics.LinearStiffness;
                response.MembraneCubicStiffnessNPerM3 = mechanics.CubicStiffness;
                response.ProvenanceSummary +=
                    "; ideal-brittle stiffness dropout at the supplied strain limit; fragment mass retained";
            }
            maxAbsQ = Math.Max(maxAbsQ, Math.Abs(q));

            var currentOmega = MaximumTransferredAngularFrequency(c, b, mechanics, modeValue, q, state.ConeMass);
            if (dt * currentOmega * n.MinimumStepsPerPeriod >
                2.0 * Math.PI * (1.0 + 1e-12))
                return Failure(EvaluationStatus.NumericalFailure,
                    "Membrane tangent stiffness moved beyond the transferred-response time-step resolution.",
                    provenance);
            if (!FiniteState(state) || !ledger.Finite())
                return Failure(EvaluationStatus.NumericalFailure,
                    "The transferred response became non-finite; reduce the time step or revise the profile.",
                    provenance);

            elapsed += dt;
            response.IntegrationSteps = step + 1;
        }

        if (elapsed < n.SimulationDurationS)
            return Failure(EvaluationStatus.NumericalFailure,
                "Brittle event subdivision exhausted the caller-supplied workload ceiling.",
                provenance);

        var finalForces = CalculatePlateBodyForces(ref state, c, b, mechanics, modeValue, false);
        var finalEnergy = MechanicalEnergyTransferred(state, c, b, mechanics, modeValue);
        var finalMomentum = PanelMomentum(state, c, mechanics) +
                            b.WallMassKg * state.WallV + b.TorsoMassKg * state.TorsoV +
                            (b.IsWitness ? ledger.BodyImpulse : 0.0);
        Report(response, state, c, b, mechanics, ledger, finalForces, elapsed);
        response.BodyWorkStableDurationS = Math.Max(0.0, elapsed - lastBodyContactTime);
        response.FinalSystemMomentumNs = finalMomentum;
        response.FinalMechanicalEnergyJ = finalEnergy;
        response.MomentumBalanceErrorNs = finalMomentum - transfer.TransferredNormalImpulseNs;
        response.EnergyBalanceErrorJ = finalEnergy + ledger.Total() - transfer.MechanicalSeedEnergyJ;
        response.SimulatedDurationS = elapsed;

        if (Math.Abs(response.EnergyBalanceErrorJ) /
            Math.Max(1e-12, transfer.MechanicalSeedEnergyJ) > n.MaximumRelativeEnergyError)
            return Failure(EvaluationStatus.NumericalFailure,
                LedgerLimitExceeded +
                " (error=" + response.EnergyBalanceErrorJ.ToString("G6") + " J, seed=" +
                transfer.MechanicalSeedEnergyJ.ToString("G6") + " J).",
                provenance);
        // every force is internal to panel, wall and torso, and the cone's accretion is an
        // exact merge: the momentum ledger closes to round-off or the integration is wrong
        if (Math.Abs(response.MomentumBalanceErrorNs) >
            RoundOffTolerance * Math.Max(1.0, transfer.TransferredNormalImpulseNs))
            return Failure(EvaluationStatus.NumericalFailure,
                "The transferred integration did not conserve momentum (error=" +
                response.MomentumBalanceErrorNs.ToString("G6") + " N·s, impulse=" +
                transfer.TransferredNormalImpulseNs.ToString("G6") + " N·s).",
                provenance);
        var flexuralTangent = mechanics.LinearStiffness +
                              3.0 * mechanics.CubicStiffness * maxAbsQ * maxAbsQ;
        var flexuralOmega = Math.Sqrt(flexuralTangent /
                                      FlexuralReducedMass(c, mechanics, state.ConeMass));
        // A free panel need not settle in the laboratory-frame sense: its centre of
        // mass may recoil indefinitely. Require separation over four complete retained
        // flexural cycles while the panel is receding from the body. The doubled-horizon
        // convergence tests bound the remaining change in net body work.
        var noContactGuard = flexuralOmega > 0 ? 8.0 * Math.PI / flexuralOmega : elapsed;
        var plateReceding = response.FreePlateRecoilVelocityMps - state.WallV <=
                            n.SettledVelocityToleranceMps;
        if (finalForces.BodyContact > n.SettledForceToleranceN || !plateReceding ||
            response.BodyWorkStableDurationS < noContactGuard)
        {
            response.Status = EvaluationStatus.IncompleteTimeHorizon;
            response.Reason = "The caller's step ceiling ended the run before panel/body work was stable for four flexural periods with the free panel receding.";
        }
        else
        {
            response.BodyWorkConverged = true;
            response.Reason = ledger.BrittleDropouts > 0
                ? "Panel/body work is stable after ideal-brittle face dropout; fracture energy and free plate recoil remain in the closed ledger."
                : "Panel/body work is stable after separation; free plate recoil remains in the closed mechanical-energy ledger.";
        }
        return response;
    }

    /// <summary>Running sums of one integration: dissipations, impulses, extrema.</summary>
    private sealed class Ledger
    {
        public double Contact;
        public double Stage;
        public double Maxwell;
        public double Structural;
        public double Plastic;
        public double Pad;
        public double Accretion;
        public double Witness;
        public double Brittle;
        public int BrittleDropouts;
        public double BodyImpulse;
        public double BodyWork;
        public double MaxQ;
        public double MaxAbsQ;
        public double MaxCentreOfMass;
        public double MaxWallCompression;
        public double MaxWallCompressionVelocity;
        public double LastBodyDeflection;
        public double MaxContactCompression;
        public double MaxContactCompressionVelocity;
        public double MaxBodyForce;
        public double MaxViscous;

        public double Total()
        {
            return Contact + Stage + Maxwell + Structural + Plastic + Pad + Accretion + Witness + Brittle;
        }

        public bool Finite()
        {
            return BabtModel.Finite(Contact) && BabtModel.Finite(Stage) && BabtModel.Finite(Maxwell) &&
                   BabtModel.Finite(Structural) && BabtModel.Finite(Plastic) && BabtModel.Finite(Pad) &&
                   BabtModel.Finite(Accretion) && BabtModel.Finite(Witness) && BabtModel.Finite(BodyWork);
        }
    }

    /// <summary>One explicit symplectic-Euler step of the panel, wall, torso and Maxwell branch.</summary>
    private static void Advance(ref State state, Construction c, BodyProfile b, Mechanics m,
        Forces forces, double accA, double accB, double projectileA,
        double dt, Ledger ledger, double modeValue)
    {
        var oldWallV = state.WallV;

        state.ProjectileV += projectileA * dt;
        state.VA += accA * dt;
        state.VB += accB * dt;
        if (!b.IsWitness)
        {
            state.WallV += (forces.BodyContact - forces.Stage) / b.WallMassKg * dt;
            state.TorsoV += forces.Stage / b.TorsoMassKg * dt;
        }
        state.ProjectileX += state.ProjectileV * dt;
        state.A += state.VA * dt;
        state.B += state.VB * dt;
        state.WallX += state.WallV * dt;
        state.TorsoX += state.TorsoV * dt;
        if (!b.IsWitness && b.ViscoelasticStiffnessNPerM > 0)
        {
            // the Maxwell damper moves at F_ve / c_ve, F_ve = k_ve (d − y)
            var d = state.WallX - state.TorsoX;
            var branchForce = b.ViscoelasticStiffnessNPerM * (d - state.MaxwellY);
            state.MaxwellY += branchForce / b.ViscoelasticDampingNsPerM * dt;
        }
        AccreteCone(ref state, c, m, ledger);
        if (b.IsWitness) IndentWitness(ref state, c, b, m, modeValue, forces, ledger);

        // Explicit integration advances q before its next force evaluation. Apply
        // the return map now so the last step cannot leave uncounted plastic work.
        var postStep = CalculatePlateBodyForces(ref state, c, b, m, modeValue, true);

        ledger.Contact += forces.ProjectileDampingPower * dt;
        ledger.Stage += forces.StageDampingPower * dt;
        ledger.Maxwell += forces.MaxwellDampingPower * dt;
        ledger.Structural += forces.StructuralDampingPower * dt;
        ledger.Plastic += forces.PlasticIncrement + postStep.PlasticIncrement;
        ledger.Pad += forces.PadCrushIncrement + postStep.PadCrushIncrement;
        ledger.BodyImpulse += forces.BodyContact * dt;
        ledger.BodyWork += forces.BodyContact * (oldWallV + state.WallV) * 0.5 * dt;

        var q = Deflection(state, m);
        // the body's deflection is what a pendulum measures: the wall against the torso
        // plus the skin's own compression under the contact force (the pad's is armour);
        // a witness's is the crater
        var bodyDeflection = b.IsWitness
            ? state.WitnessDepth
            : Math.Max(0.0, state.WallX - state.TorsoX) + postStep.BodyContact / b.SkinStiffnessNPerM;
        var bodyDeflectionVelocity = Math.Max(0.0, (bodyDeflection - ledger.LastBodyDeflection) / dt);
        ledger.LastBodyDeflection = bodyDeflection;
        var contactCompression = Math.Max(0.0,
            Surface(state, m, modeValue) - state.WallX - b.InitialGapM);
        var contactCompressionVelocity = Math.Max(0.0,
            SurfaceVelocity(state, m, modeValue) - state.WallV);
        ledger.MaxQ = Math.Max(ledger.MaxQ, q);
        ledger.MaxAbsQ = Math.Max(ledger.MaxAbsQ, Math.Abs(q));
        ledger.MaxCentreOfMass = Math.Max(ledger.MaxCentreOfMass, CentreOfMass(state, c, m));
        ledger.MaxWallCompression = Math.Max(ledger.MaxWallCompression, bodyDeflection);
        ledger.MaxWallCompressionVelocity = Math.Max(ledger.MaxWallCompressionVelocity,
            bodyDeflectionVelocity);
        ledger.MaxContactCompression = Math.Max(ledger.MaxContactCompression, contactCompression);
        ledger.MaxContactCompressionVelocity = Math.Max(ledger.MaxContactCompressionVelocity,
            contactCompressionVelocity);
        ledger.MaxBodyForce = Math.Max(ledger.MaxBodyForce, forces.BodyContact);
        if (b.DepthM > 0)
            ledger.MaxViscous = Math.Max(ledger.MaxViscous,
                bodyDeflectionVelocity * bodyDeflection / b.DepthM);
    }

    /// <summary>
    /// The witness after a step: the rest of the panel lies on its face and cannot enter
    /// — whatever the rest carried into it is the witness's, impulse and energy alike —
    /// and the surface, where it went deeper than before, did plastic work on it over
    /// that advance. The crater never shallows.
    /// </summary>
    private static void IndentWitness(ref State state, Construction c, BodyProfile b, Mechanics m,
        double modeValue, Forces forces, Ledger ledger)
    {
        var face = b.InitialGapM;
        if (m.Kinematics == Kinematics.Cone && state.B > face)
        {
            var rest = c.ParticipatingMassKg - state.ConeMass;
            if (state.VB > 0)
            {
                ledger.Witness += 0.5 * rest * state.VB * state.VB;
                ledger.BodyImpulse += rest * state.VB;
                state.VB = 0.0;
            }
            state.B = face;
        }

        var depth = Surface(state, m, modeValue) - face;
        if (depth > state.WitnessDepth)
        {
            var work = forces.BodyContact * (depth - state.WitnessDepth);
            ledger.Witness += work;
            ledger.BodyWork += work;
            state.WitnessDepth = depth;
        }
    }

    private static void Report(Response response, State state, Construction c, BodyProfile b,
        Mechanics m, Ledger ledger, Forces finalForces, double elapsed)
    {
        response.RearDynamicDeflectionMm = ledger.MaxQ * 1000.0;
        response.RearResidualDeflectionMm = Math.Max(0.0, ResidualDeflection(m)) * 1000.0;
        response.RigidTranslationMaxMm = ledger.MaxCentreOfMass * 1000.0;
        response.BodyCompressionMaxMm = ledger.MaxWallCompression * 1000.0;
        response.BodyCompressionVelocityMaxMps = ledger.MaxWallCompressionVelocity;
        response.ContactCompressionMaxMm = ledger.MaxContactCompression * 1000.0;
        response.ContactCompressionVelocityMaxMps = ledger.MaxContactCompressionVelocity;
        response.PeakBodyForceN = Math.Max(ledger.MaxBodyForce, finalForces.BodyContact);
        response.PeakBodyPressurePa = b.EffectiveContactAreaM2 > 0
            ? response.PeakBodyForceN / b.EffectiveContactAreaM2
            : 0.0;
        response.ViscousCriterionMps = ledger.MaxViscous;
        response.BodyCompressionFraction = b.DepthM > 0 ? ledger.MaxWallCompression / b.DepthM : 0.0;
        response.PadDissipationJ = ledger.Pad;
        response.PadCrushMaxMm = state.PadCrush * 1000.0;
        response.AccretionDissipationJ = ledger.Accretion;
        response.LocalZoneFinalMassKg = m.Kinematics == Kinematics.Cone
            ? state.ConeMass
            : c.LocalZoneMassKg;
        response.BodyImpulseNs = ledger.BodyImpulse;
        response.BodyNetWorkJ = ledger.BodyWork;
        response.BodyWorkJ = ledger.BodyWork;
        response.BodyRetainedMechanicalEnergyJ = b.IsWitness
            ? 0.0
            : 0.5 * b.WallMassKg * state.WallV * state.WallV +
              0.5 * b.TorsoMassKg * state.TorsoV * state.TorsoV +
              StagePotential(state, b);
        response.BackfaceSignatureMm = state.WitnessDepth * 1000.0;
        response.WitnessDissipationJ = ledger.Witness;
        response.FreePlateRecoilVelocityMps = CentreOfMassVelocity(state, c, m);
        response.InterfaceDissipationJ = 0.0;
        response.BodyFoundationDissipationJ = ledger.Stage + ledger.Maxwell;
        response.BodyDissipationJ = response.InterfaceDissipationJ + response.BodyFoundationDissipationJ +
                                    ledger.Witness;
        response.StructuralDissipationJ = ledger.Structural;
        response.PlasticDissipationJ = ledger.Plastic;
        response.BrittleFractureDissipationJ = ledger.Brittle;
        response.ResolvedBrittleDropoutCount = ledger.BrittleDropouts;
        // a chain's torso is free and grounds nothing; a witness is the ground, and the
        // impulse it took is where the panel's momentum went
        response.FoundationImpulseNs = b.IsWitness ? ledger.BodyImpulse : 0.0;
        response.MaximumAbsoluteFlexuralDeflectionM = ledger.MaxAbsQ;
        response.MaximumAbsoluteFlexuralDeflectionMm = ledger.MaxAbsQ * 1000.0;
        response.SimulatedDurationS = elapsed;
    }

    // --- Frequency and damping bounds for the explicit step ---

    /// <summary>The stiffest the panel/body contact can get: the skin, which every pad branch ends in.</summary>
    private static double ContactStiffnessBound(BodyProfile b)
    {
        return b.SkinStiffnessNPerM;
    }

    private static double StageStiffnessBound(BodyProfile b)
    {
        return b.StageStiffnessNPerM * b.StageStiffeningFactor + b.ViscoelasticStiffnessNPerM;
    }

    private static double BodyFrequencySquared(Construction c, BodyProfile b, Mechanics m,
        double modeValue, double coneMassKg)
    {
        // a witness has no stiffness: its force is bounded and independent of depth
        if (b.IsWitness) return 0.0;
        // For a spring between two masses, the relative mode contributes
        // k(1/m1 + 1/m2). The sum is a conservative bound for this spring network.
        var surfaceMass = SurfaceEffectiveMass(c, m, modeValue, coneMassKg);
        var contact = ContactStiffnessBound(b) * (1.0 / surfaceMass + 1.0 / b.WallMassKg);
        var stage = StageStiffnessBound(b) * (1.0 / b.WallMassKg + 1.0 / b.TorsoMassKg);
        return contact + stage;
    }

    private static double MaximumAngularFrequency(Construction c, BodyProfile b,
        Mechanics m, double modeValue, double q, double coneMassKg, Impact i)
    {
        var tangent = m.LinearStiffness + 3.0 * m.CubicStiffness * q * q;
        var flexure = tangent / FlexuralReducedMass(c, m, coneMassKg);
        var projectile = i == null
            ? 0.0
            : i.ProjectileContactStiffnessNPerM *
              (1.0 / i.ProjectileMassKg + 1.0 / SurfaceEffectiveMass(c, m, modeValue, coneMassKg));
        return Math.Sqrt(projectile + flexure + BodyFrequencySquared(c, b, m, modeValue, coneMassKg));
    }

    private static double MaximumTransferredAngularFrequency(Construction c, BodyProfile b,
        Mechanics m, double modeValue, double q, double coneMassKg)
    {
        return MaximumAngularFrequency(c, b, m, modeValue, q, coneMassKg, null!);
    }

    private static double MaximumTransferredAngularFrequencyBound(Construction c,
        BodyProfile b, Mechanics m, double modeValue, double seedEnergyJ)
    {
        // U_membrane=K3*q^4/4 <= E gives q^2 <= 2*sqrt(E/K3).
        // Therefore dF/dq=Klinear+3*K3*q^2 is bounded by
        // Klinear+6*sqrt(K3*E). Other springs are already linear.
        var tangentBound = m.LinearStiffness;
        if (m.CubicStiffness > 0 && seedEnergyJ > 0)
            tangentBound += 6.0 * Math.Sqrt(m.CubicStiffness * seedEnergyJ);
        // the cone is lightest at the start: its reduced mass only grows
        var initialCone = ConeMassKg(c, 0.0);
        var flexure = tangentBound / FlexuralReducedMass(c, m, initialCone);
        return Math.Sqrt(flexure + BodyFrequencySquared(c, b, m, modeValue, initialCone));
    }

    /// <summary>
    /// Explicit damping stability bound of the linear dampers. The cone's accretion is an
    /// exact merge per step and needs no bound of its own.
    /// </summary>
    private static double MaximumDampingRate(Construction c, BodyProfile b, Mechanics m,
        double coneMassKg, Impact i)
    {
        var flexure = c.FlexuralDampingNsPerM / FlexuralReducedMass(c, m, coneMassKg);
        var stageDamping = b.IsWitness
            ? 0.0
            : Math.Max(b.StageCompressionDampingNsPerM, b.StageExtensionDampingNsPerM) *
              (1.0 / b.WallMassKg + 1.0 / b.TorsoMassKg);
        var maxwell = !b.IsWitness && b.ViscoelasticDampingNsPerM > 0
            ? b.ViscoelasticStiffnessNPerM / b.ViscoelasticDampingNsPerM
            : 0.0;
        var projectile = i == null
            ? 0.0
            : i.ProjectileContactDampingNsPerM *
              (1.0 / i.ProjectileMassKg + 1.0 / SurfaceEffectiveMass(c, m, 1.0, coneMassKg));
        return flexure + stageDamping + maxwell + projectile;
    }

    // --- Forces ---

    private static Forces CalculateForces(ref State s, Construction c, Impact i, BodyProfile b,
        Mechanics mechanics, double modeValue, bool updatePlastic)
    {
        var forces = CalculatePlateBodyForces(ref s, c, b, mechanics, modeValue, updatePlastic);
        var surface = Surface(s, mechanics, modeValue);
        var surfaceVelocity = SurfaceVelocity(s, mechanics, modeValue);
        var projectileCompression = s.ProjectileX - surface;
        var projectileClosing = s.ProjectileV - surfaceVelocity;
        if (projectileCompression > 0)
        {
            var closing = Math.Max(0.0, projectileClosing);
            forces.ProjectileContact = i.ProjectileContactStiffnessNPerM * projectileCompression +
                                       i.ProjectileContactDampingNsPerM * closing;
            forces.ProjectileDampingPower = i.ProjectileContactDampingNsPerM * closing * closing;
        }

        return forces;
    }

    /// <summary>
    /// The pad (if any) in series with the skin: both carry the same force. The pad loads
    /// along its initial stiffness, crushes at the plateau force (dissipation, by the same
    /// return mapping a yielding metal component uses), unloads elastically from the
    /// crushed offset and never pulls; once its crush fraction is used up it is solid and
    /// the skin alone carries the rest. The skin is Lobdell's k12: a measured compliance,
    /// not a penalty.
    /// </summary>
    private static double ContactForce(ref State s, BodyProfile b, double compression, bool updatePlastic,
        out double padCrushIncrement)
    {
        padCrushIncrement = 0.0;
        if (compression <= 0) return 0.0;
        var skin = b.SkinStiffnessNPerM;
        if (!(b.PadThicknessM > 0)) return skin * compression;

        var series = 1.0 / (1.0 / b.PadStiffnessNPerM + 1.0 / skin);
        var trial = series * (compression - s.PadCrush);
        if (trial < 0) trial = 0;
        // total compression at which a pad sitting on its plateau is crushed solid: its
        // densification depth plus the skin's compression under the plateau force
        var densified = b.PadDensificationStrain * b.PadThicknessM + b.PadPlateauForceN / skin;
        if (compression >= densified)
        {
            var solidCrush = b.PadDensificationStrain * b.PadThicknessM -
                             b.PadPlateauForceN / b.PadStiffnessNPerM;
            if (updatePlastic && solidCrush > s.PadCrush)
            {
                padCrushIncrement = b.PadPlateauForceN * (solidCrush - s.PadCrush);
                s.PadCrush = solidCrush;
            }
            return b.PadPlateauForceN + skin * (compression - densified);
        }
        if (trial > b.PadPlateauForceN)
        {
            // on the plateau: the pad's elastic part holds the plateau force, the skin its
            // share, and the remainder of the compression is crush
            var nextCrush = compression - b.PadPlateauForceN / series;
            if (updatePlastic && nextCrush > s.PadCrush)
            {
                padCrushIncrement = b.PadPlateauForceN * (nextCrush - s.PadCrush);
                s.PadCrush = nextCrush;
            }
            return b.PadPlateauForceN;
        }
        return trial;
    }

    /// <summary>Elastic energy stored in the pad/skin contact at a given force.</summary>
    private static double ContactPotential(BodyProfile b, double force)
    {
        if (force <= 0) return 0.0;
        var energy = 0.5 * force * force / b.SkinStiffnessNPerM;
        if (b.PadThicknessM > 0)
        {
            var padElastic = Math.Min(force, b.PadPlateauForceN);
            energy += 0.5 * padElastic * padElastic / b.PadStiffnessNPerM;
        }
        return energy;
    }

    private static double StageSpringForce(BodyProfile b, double d)
    {
        if (d <= 0 || !(b.StageStiffeningDeflectionM > 0) || d <= b.StageStiffeningDeflectionM)
            return b.StageStiffnessNPerM * d;
        return b.StageStiffnessNPerM * b.StageStiffeningDeflectionM +
               b.StageStiffnessNPerM * b.StageStiffeningFactor * (d - b.StageStiffeningDeflectionM);
    }

    private static double StagePotential(State s, BodyProfile b)
    {
        var d = s.WallX - s.TorsoX;
        double energy;
        if (d <= 0 || !(b.StageStiffeningDeflectionM > 0) || d <= b.StageStiffeningDeflectionM)
        {
            energy = 0.5 * b.StageStiffnessNPerM * d * d;
        }
        else
        {
            var over = d - b.StageStiffeningDeflectionM;
            energy = 0.5 * b.StageStiffnessNPerM * b.StageStiffeningDeflectionM * b.StageStiffeningDeflectionM +
                     b.StageStiffnessNPerM * b.StageStiffeningDeflectionM * over +
                     0.5 * b.StageStiffnessNPerM * b.StageStiffeningFactor * over * over;
        }
        if (b.ViscoelasticStiffnessNPerM > 0)
        {
            var branch = d - s.MaxwellY;
            energy += 0.5 * b.ViscoelasticStiffnessNPerM * branch * branch;
        }
        return energy;
    }

    /// <summary>
    /// The witness resists with its yield pressure over the volume the surface displaces
    /// in it — the work a rigid-plastic medium charges per volume. The generalised force
    /// on the crater depth is `p_y · dV/dq`: for a cone whose base stays at the face and
    /// whose apex deepens, `V = π·q·r(q)²/3` with `r(q) = r₀ + q·tan α`, so
    /// `dV/dq = π·(r² + 2·q·r·tan α)/3` — a third of the base area at a fixed radius, not
    /// the whole of it, because the flanks sweep less clay than the apex; a flat footprint
    /// without a cone displaces its own area per depth.
    /// </summary>
    private static double WitnessForce(Construction c, BodyProfile b, double depth)
    {
        var q = Math.Max(0.0, depth);
        if (c.LocalZoneRadiusM > 0)
        {
            var radius = c.LocalZoneRadiusM + q * c.ConeSpreadTangent;
            return b.WitnessYieldPressurePa * Math.PI / 3.0 *
                   (radius * radius + 2.0 * q * radius * c.ConeSpreadTangent);
        }
        return b.WitnessYieldPressurePa * b.EffectiveContactAreaM2;
    }

    private static Forces CalculatePlateBodyForces(ref State s, Construction c, BodyProfile b,
        Mechanics mechanics, double modeValue, bool updatePlastic)
    {
        var forces = new Forces();
        if (b.IsWitness)
        {
            // the witness pushes back only while the surface deepens its crater: at the
            // crater's bottom and moving in. Retreating from it, or returning to it, meets
            // nothing until the bottom is reached again
            var depth = Surface(s, mechanics, modeValue) - b.InitialGapM;
            if (depth >= s.WitnessDepth && SurfaceVelocity(s, mechanics, modeValue) > 0)
                forces.BodyContact = WitnessForce(c, b, depth);
        }
        else
        {
            var compression = Surface(s, mechanics, modeValue) - s.WallX - b.InitialGapM;
            double padIncrement;
            forces.BodyContact = ContactForce(ref s, b, compression, updatePlastic, out padIncrement);
            forces.PadCrushIncrement = padIncrement;

            var d = s.WallX - s.TorsoX;
            var dDot = s.WallV - s.TorsoV;
            var damping = dDot > 0 ? b.StageCompressionDampingNsPerM : b.StageExtensionDampingNsPerM;
            forces.Stage = StageSpringForce(b, d) + damping * dDot;
            forces.StageDampingPower = damping * dDot * dDot;
            if (b.ViscoelasticStiffnessNPerM > 0)
            {
                var branch = b.ViscoelasticStiffnessNPerM * (d - s.MaxwellY);
                forces.Stage += branch;
                forces.MaxwellDampingPower = branch * branch / b.ViscoelasticDampingNsPerM;
            }
        }

        var q = Deflection(s, mechanics);
        for (var n = 0; n < mechanics.Components.Count; n++)
        {
            var component = mechanics.Components[n];
            var trial = component.Stiffness * (q - component.PlasticOffset);
            if (Math.Abs(trial) > component.YieldForce)
            {
                var sign = trial < 0 ? -1.0 : 1.0;
                var nextOffset = q - sign * component.YieldForce / component.Stiffness;
                if (updatePlastic)
                {
                    forces.PlasticIncrement += component.YieldForce *
                                               Math.Abs(nextOffset - component.PlasticOffset);
                    component.PlasticOffset = nextOffset;
                }
                trial = sign * component.YieldForce;
            }
            forces.Internal += trial;
        }
        forces.Internal += mechanics.CubicStiffness * q * q * q;
        var flexuralVelocity = DeflectionVelocity(s, mechanics);
        forces.Internal += c.FlexuralDampingNsPerM * flexuralVelocity;
        forces.StructuralDampingPower = c.FlexuralDampingNsPerM *
                                        flexuralVelocity * flexuralVelocity;
        return forces;
    }

    private static double MechanicalEnergy(State s, Construction c, Impact i, BodyProfile b,
        Mechanics mechanics, double modeValue)
    {
        var energy = 0.5 * i.ProjectileMassKg * s.ProjectileV * s.ProjectileV;
        var projectileCompression = Math.Max(0.0, s.ProjectileX - Surface(s, mechanics, modeValue));
        energy += 0.5 * i.ProjectileContactStiffnessNPerM * projectileCompression * projectileCompression;
        return energy + MechanicalEnergyTransferred(s, c, b, mechanics, modeValue);
    }

    private static double MechanicalEnergyTransferred(State s, Construction c, BodyProfile b,
        Mechanics mechanics, double modeValue)
    {
        var energy = PanelKineticEnergy(s, c, mechanics) +
                     FlexuralStoredPotential(Deflection(s, mechanics), mechanics);
        // a witness stores nothing: what it took is plastic work, in the ledger
        if (b.IsWitness) return energy;
        energy += 0.5 * b.WallMassKg * s.WallV * s.WallV +
                  0.5 * b.TorsoMassKg * s.TorsoV * s.TorsoV;
        var compression = Surface(s, mechanics, modeValue) - s.WallX - b.InitialGapM;
        var probe = s;
        double unused;
        var force = ContactForce(ref probe, b, compression, false, out unused);
        energy += ContactPotential(b, force);
        energy += StagePotential(s, b);
        return energy;
    }

    private static double ResidualDeflection(Mechanics mechanics)
    {
        var low = 0.0;
        var high = 0.0;
        for (var n = 0; n < mechanics.Components.Count; n++)
        {
            low = Math.Min(low, mechanics.Components[n].PlasticOffset);
            high = Math.Max(high, mechanics.Components[n].PlasticOffset);
        }
        if (low == high) return low;

        for (var iteration = 0; iteration < 80; iteration++)
        {
            var middle = 0.5 * (low + high);
            var force = mechanics.CubicStiffness * middle * middle * middle;
            for (var n = 0; n < mechanics.Components.Count; n++)
                force += mechanics.Components[n].Stiffness *
                         (middle - mechanics.Components[n].PlasticOffset);
            if (force > 0) high = middle;
            else low = middle;
        }
        return 0.5 * (low + high);
    }

    private static Readiness MinimumReadiness(Construction c, Impact i, BodyProfile b)
    {
        var result = Readiness.Provisional;
        result = Min(result, c.Readiness);
        result = Min(result, i.Readiness);
        result = Min(result, b.Readiness);
        for (var n = 0; n < c.Layers.Length; n++) result = Min(result, c.Layers[n].Readiness);
        return result;
    }

    private static Readiness MinimumReadiness(Construction c,
        BabtTransferModel.Transfer transfer, BodyProfile b, Numerics n)
    {
        var result = Readiness.Provisional;
        result = Min(result, c.Readiness);
        result = Min(result, transfer.Readiness);
        result = Min(result, b.Readiness);
        result = Min(result, n.Readiness);
        for (var layer = 0; layer < c.Layers.Length; layer++)
            result = Min(result, c.Layers[layer].Readiness);
        return result;
    }

    private static Readiness Min(Readiness a, Readiness b)
    {
        return (Readiness)Math.Min((int)a, (int)b);
    }

    private static string JoinProvenance(Construction c, Impact i, BodyProfile b)
    {
        var text = "construction: " + c.Provenance + "; impact/contact: " + i.Provenance +
                   "; body: " + b.Provenance;
        if (c.Layers != null)
        {
            for (var n = 0; n < c.Layers.Length; n++)
            {
                var layer = c.Layers[n];
                if (layer != null)
                    text += "; layer " + layer.Name + ": " + layer.Provenance;
            }
        }
        return text;
    }

    private static Response Failure(EvaluationStatus status, string reason, string provenance = "")
    {
        return new Response
        {
            IsValid = false,
            Status = status,
            Readiness = Readiness.Unsupported,
            Reason = reason,
            ProvenanceSummary = provenance,
        };
    }

    private static bool PositiveFinite(double value)
    {
        return value > 0 && Finite(value);
    }

    private static bool NonNegativeFinite(double value)
    {
        return value >= 0 && Finite(value);
    }

    private static bool Finite(double value)
    {
        return !Double.IsNaN(value) && !Double.IsInfinity(value);
    }

    private static bool FiniteState(State state)
    {
        return Finite(state.ProjectileX) && Finite(state.ProjectileV) &&
               Finite(state.A) && Finite(state.VA) && Finite(state.B) && Finite(state.VB) &&
               Finite(state.WallX) && Finite(state.WallV) &&
               Finite(state.TorsoX) && Finite(state.TorsoV) && Finite(state.MaxwellY);
    }
}
