using System;
using PLATE.Server.Services;
using Xunit;

namespace PLATE.Server.Tests;

/// <summary>
/// Mechanical tests for the resolved-impact transfer path. Fixtures are synthetic;
/// they verify conservation and limiting behaviour, not empirical BFD or injury.
/// </summary>
public class BabtTransferModelTests
{
    /// <summary>
    /// A plate takes the impulse as translation plus the momentum-free sin·sin mode: at
    /// the centre the mode's generalised impulse is (1 − 4/π²)·J on a modal mass of
    /// (1/4 − 16/π⁴)·M, at the edge the shape value is below its mean and the mode runs
    /// backward. The two are independent, so the seed is the sum of their energies.
    /// </summary>
    [Fact]
    public void Centre_impulse_moves_the_translation_and_the_momentum_free_mode()
    {
        var construction = Steel(0.1, 8.0);
        var transfer = BabtTransferModel.Evaluate(Stop(0.008, 300),
            Coupling(construction, 1.0));

        Assert.True(transfer.IsValid, transfer.Reason);
        Assert.Equal(BabtModel.Kinematics.PlateMode, transfer.Kinematics);
        var impulse = 0.008 * 300;
        var total = 8.1;
        var modalMass = total * BabtModel.ModalMassFraction;
        var modeValue = 1.0 - BabtModel.ModeMean;
        Assert.Equal(impulse / total, transfer.TranslationVelocityMps, 12);
        Assert.Equal(modeValue * impulse / modalMass, transfer.FlexuralVelocityMps, 12);
        Assert.Equal(transfer.TranslationVelocityMps + modeValue * transfer.FlexuralVelocityMps,
            transfer.LocalInitialVelocityMps, 12);
        Assert.Equal(transfer.TranslationVelocityMps, transfer.RigidInitialVelocityMps, 12);
        Assert.Equal(0.5 * total * transfer.TranslationVelocityMps * transfer.TranslationVelocityMps +
                     0.5 * modalMass * transfer.FlexuralVelocityMps * transfer.FlexuralVelocityMps,
            transfer.MechanicalSeedEnergyJ, 9);

        var edge = BabtTransferModel.Evaluate(Stop(0.008, 300), Coupling(construction, 0.0));
        Assert.True(edge.IsValid, edge.Reason);
        Assert.Equal(impulse / total, edge.TranslationVelocityMps, 12);
        Assert.True(edge.FlexuralVelocityMps < 0, "below the shape's mean the mode runs backward");
    }

    /// <summary>
    /// The mode cannot hold more than the local zone carried beyond the translation:
    /// with half the panel under the hit the zone's J²/2m caps the mode, and the
    /// remainder is radiated into modes the reduction does not keep.
    /// </summary>
    [Fact]
    public void A_plate_mode_is_capped_at_the_local_zones_energy()
    {
        var construction = Steel(4.0, 4.0);
        var transfer = BabtTransferModel.Evaluate(Stop(0.008, 300),
            Coupling(construction, 1.0));

        Assert.True(transfer.IsValid, transfer.Reason);
        var impulse = 0.008 * 300;
        var zoneEnergy = impulse * impulse / (2.0 * 4.0);
        Assert.Equal(zoneEnergy, transfer.MechanicalSeedEnergyJ, 9);
        Assert.Contains("capped at the local zone", transfer.ProvenanceSummary);
    }

    [Fact]
    public void A_cone_too_light_for_the_impulse_is_widened_to_the_deposited_energy()
    {
        // .45 ACP stopped: J = 3.9 N·s, E = 507 J; a 10 g cone would need J²/2m = 760 J
        var construction = SoftPack(0.010, 2.0);
        var transfer = BabtTransferModel.Evaluate(Stop(0.015, 260), Coupling(construction, 1.0));

        Assert.True(transfer.IsValid, transfer.Reason);
        Assert.Equal(BabtModel.Kinematics.Cone, transfer.Kinematics);
        var total = 2.010;
        var impulse = 0.015 * 260;
        var deposited = 0.5 * 0.015 * 260 * 260;
        var widened = total / (1.0 + (2.0 * deposited * total / (impulse * impulse) - 1.0));
        Assert.Equal(widened, construction.LocalZoneMassKg, 9);
        Assert.Equal(widened, transfer.LocalZoneMassKg, 9);
        Assert.Equal(total, construction.ParticipatingMassKg, 9);
        Assert.Equal(deposited, transfer.MechanicalSeedEnergyJ, 6);
        Assert.Equal(impulse / widened, transfer.LocalInitialVelocityMps, 9);
        Assert.Equal(0.0, transfer.RigidInitialVelocityMps, 12);
        Assert.Contains("widened", transfer.ProvenanceSummary);
        Assert.Contains("widened", construction.Provenance);

        // a cone that already carries it is left alone
        var heavy = SoftPack(0.5, 2.0);
        var fits = BabtTransferModel.Evaluate(Stop(0.015, 260), Coupling(heavy, 1.0));
        Assert.True(fits.IsValid, fits.Reason);
        Assert.Equal(0.5, heavy.LocalZoneMassKg, 12);
        Assert.DoesNotContain("widened", fits.ProvenanceSummary);
    }

    /// <summary>
    /// A round through a woven panel leaves the cone the fabric under the spot alone, at
    /// J/m_c, and the cone takes up fabric as it deepens — inelastically, its momentum
    /// kept and the kinetic energy that costs in the ledger — and sheds none of it on the
    /// rebound. The raid that motivated this found every pierced soft panel refused: the
    /// cone's mass followed the deflection back down and the energy of the fabric it had
    /// taken up went nowhere.
    /// </summary>
    [Fact]
    public void A_pierced_woven_panels_cone_takes_up_fabric_and_closes_both_ledgers()
    {
        var panel = BabtAnchorLadderTests.WovenPanel(0.15, 0.0, 0.00562);
        var transfer = BabtTransferModel.Evaluate(Pierce(0.00365, 392, 0.00365, 324),
            Coupling(panel, 1.0));

        Assert.True(transfer.IsValid, transfer.Reason);
        Assert.Equal(BabtModel.Kinematics.Cone, transfer.Kinematics);
        var impulse = 0.00365 * (392 - 324);
        // the fabric under the round alone would have to outrun the round to carry its
        // impulse: the cone is widened to what carries it at the round's arrival speed
        Assert.True(transfer.LocalInitialVelocityMps <= 392 * (1 + 1e-9),
            $"the cone outran the round: {transfer.LocalInitialVelocityMps:G6} m/s");
        Assert.Equal(impulse / 392, transfer.LocalZoneMassKg, 12);
        Assert.Equal(impulse / transfer.LocalZoneMassKg, transfer.LocalInitialVelocityMps, 9);

        var numerics = Numerics();
        var response = BabtModel.EvaluateTransferred(panel, transfer,
            BabtWitnessTests.ShippedWitness(Math.PI * 0.00281 * 0.00281), numerics);

        Assert.True(response.IsValid && response.BodyWorkConverged, response.Reason);
        Assert.True(response.LocalZoneFinalMassKg > panel.LocalZoneMassKg,
            $"the cone ended at {response.LocalZoneFinalMassKg:G6} kg from a zone of {panel.LocalZoneMassKg:G6}");
        Assert.InRange(response.AccretionDissipationJ, 1e-6, transfer.MechanicalSeedEnergyJ);
        Assert.InRange(Math.Abs(response.MomentumBalanceErrorNs), 0, 1e-9 * impulse);
        Assert.InRange(Math.Abs(response.EnergyBalanceErrorJ), 0,
            numerics.MaximumRelativeEnergyError * transfer.MechanicalSeedEnergyJ);
    }

    /// <summary>
    /// A stopped round rides the cone at its apex: it is in the zone's mass and the
    /// cone's, but it is not fabric. The fabric under the base grows from the first
    /// millimetre of depth whatever the round weighs, and the cap is a third of the
    /// fabric plus the round. The raid before this counted the round as fabric already
    /// taken up, and no stopped round's cone ever grew.
    /// </summary>
    [Fact]
    public void A_stopped_round_rides_the_cone_and_the_fabric_still_accretes()
    {
        const double round = 0.00365;
        const double fabric = 0.15;
        const double radius = 0.00281;
        var panel = BabtAnchorLadderTests.WovenPanel(fabric, round, 2 * radius);
        var zoneFabric = panel.LocalZoneMassKg - round;

        Assert.Equal(panel.LocalZoneMassKg, BabtModel.ConeMassKg(panel, 0.0), 12);
        var q = 0.005;
        var grownFabric = panel.ArealMassKgM2 * Math.PI * (radius + q) * (radius + q);
        Assert.True(grownFabric > zoneFabric && grownFabric < zoneFabric + round,
            "the fixture's point: the grown fabric alone is still lighter than zone fabric plus round");
        Assert.Equal(grownFabric + round, BabtModel.ConeMassKg(panel, q), 12);
        Assert.Equal(fabric * BabtModel.ConeMassShareCap + round, BabtModel.ConeMassCapKg(panel), 12);
        Assert.Equal(BabtModel.ConeMassCapKg(panel), BabtModel.ConeMassKg(panel, 1.0), 12);

        var transfer = BabtTransferModel.Evaluate(Stop(round, 197), Coupling(panel, 1.0));
        Assert.True(transfer.IsValid, transfer.Reason);
        var response = BabtModel.EvaluateTransferred(panel, transfer,
            BabtWitnessTests.ShippedWitness(Math.PI * radius * radius), Numerics());

        Assert.True(response.IsValid && response.BodyWorkConverged, response.Reason);
        Assert.True(response.LocalZoneFinalMassKg > panel.LocalZoneMassKg,
            $"the cone ended at {response.LocalZoneFinalMassKg:G6} kg from a zone of {panel.LocalZoneMassKg:G6}");
        Assert.True(response.AccretionDissipationJ > 0);
        Assert.InRange(Math.Abs(response.MomentumBalanceErrorNs), 0, 1e-9 * round * 197);
    }

    [Fact]
    public void An_impulse_the_whole_panel_cannot_carry_is_refused()
    {
        var transfer = BabtTransferModel.Evaluate(Stop(0.015, 260),
            Coupling(Steel(0.001, 0.001), 1.0));

        Assert.False(transfer.IsValid);
        Assert.Equal(BabtTransferModel.EvaluationStatus.InconsistentBudget, transfer.Status);
        Assert.Contains("whole-panel translation", transfer.Reason);
    }

    [Fact]
    public void Stop_and_pierce_close_projectile_energy_and_momentum_ledgers()
    {
        var construction = Steel(4.0, 4.0);
        var stopped = BabtTransferModel.Evaluate(Stop(0.008, 300),
            Coupling(construction, 1.0));
        var pierced = BabtTransferModel.Evaluate(Pierce(0.010, 800, 0.010, 600,
                new BabtTransferModel.OutgoingBody
                {
                    Name = "co-moving plug",
                    MassKg = 0.002,
                    SpeedMps = 600,
                    NormalVelocityMps = 600,
                    Provenance = "synthetic existing-model plug",
                    Readiness = BabtModel.Readiness.Provisional,
                }), Coupling(construction, 1.0));

        Assert.True(stopped.IsValid, stopped.Reason);
        Assert.True(pierced.IsValid, pierced.Reason);
        Assert.Equal(0.0, stopped.EnergyBalanceErrorJ, 9);
        Assert.Equal(0.0, stopped.MomentumBalanceErrorNs, 9);
        Assert.Equal(0.0, pierced.EnergyBalanceErrorJ, 9);
        Assert.Equal(0.0, pierced.MomentumBalanceErrorNs, 9);
        Assert.Equal(1040.0, pierced.DepositedEnergyJ, 9);
        Assert.Equal(0.8, pierced.TransferredNormalImpulseNs, 9);
        Assert.True(pierced.UnresolvedArmorProjectileDissipationJ >
                    pierced.MechanicalSeedEnergyJ);
    }

    [Fact]
    public void Zero_loss_pierce_produces_zero_mechanical_and_body_response()
    {
        var construction = Steel(4.0, 4.0);
        var hit = Pierce(0.008, 300, 0.008, 300);
        var transfer = BabtTransferModel.Evaluate(hit, Coupling(construction, 1.0));
        var response = BabtModel.EvaluateTransferred(construction, transfer, Thorax(), Numerics());

        Assert.True(transfer.IsValid, transfer.Reason);
        Assert.True(response.IsValid, response.Reason);
        Assert.Equal(0, transfer.DepositedEnergyJ);
        Assert.Equal(0, transfer.MechanicalSeedEnergyJ);
        Assert.Equal(0, response.BodyNetWorkJ);
        Assert.Equal(0, response.FinalMechanicalEnergyJ);
        Assert.Equal(0, response.IntegrationSteps);
    }

    [Fact]
    public void Near_threshold_pierce_converges_to_stop_ledger()
    {
        var construction = Steel(4.0, 4.0);
        var stopped = BabtTransferModel.Evaluate(Stop(0.008, 300),
            Coupling(construction, 1.0));
        var barelyPierced = BabtTransferModel.Evaluate(Pierce(0.008, 300, 0.008, 0.01),
            Coupling(construction, 1.0));

        Assert.True(barelyPierced.IsValid, barelyPierced.Reason);
        Assert.InRange(Math.Abs(stopped.DepositedEnergyJ - barelyPierced.DepositedEnergyJ), 0, 1e-6);
        Assert.InRange(Math.Abs(stopped.MechanicalSeedEnergyJ - barelyPierced.MechanicalSeedEnergyJ),
            0, 1e-4);
    }

    [Fact]
    public void Heavy_steel_gong_seeds_less_motion_and_body_work_than_soft_pack()
    {
        var steel = Steel(4.0, 4.0);
        var soft = SoftPack(0.25, 0.25);
        var hit = Stop(0.008, 300);
        var steelTransfer = BabtTransferModel.Evaluate(hit, Coupling(steel, 1.0));
        var softTransfer = BabtTransferModel.Evaluate(hit, Coupling(soft, 1.0));
        var steelResponse = BabtModel.EvaluateTransferred(steel, steelTransfer, Thorax(), Numerics());
        var softResponse = BabtModel.EvaluateTransferred(soft, softTransfer, Thorax(), Numerics());
        var steelExtended = BabtModel.EvaluateTransferred(steel, steelTransfer, Thorax(),
            Numerics(0.10));

        Assert.True(steelResponse.IsValid, steelResponse.Reason);
        Assert.True(softResponse.IsValid, softResponse.Reason);
        Assert.True(steelResponse.BodyWorkConverged, ResponseState("steel", steelResponse));
        Assert.True(softResponse.BodyWorkConverged, ResponseState("soft", softResponse));
        Assert.True(steelExtended.BodyWorkConverged,
            ResponseState("steel doubled horizon", steelExtended));
        Assert.InRange(Math.Abs(steelResponse.BodyNetWorkJ - steelExtended.BodyNetWorkJ),
            0, 0.01 * steelTransfer.MechanicalSeedEnergyJ);
        Assert.True(steelTransfer.MechanicalSeedEnergyJ < softTransfer.MechanicalSeedEnergyJ / 10.0);
        Assert.True(steelResponse.BodyNetWorkJ < softResponse.BodyNetWorkJ);
        Assert.InRange(steelResponse.BodyNetWorkJ, 0, steelTransfer.MechanicalSeedEnergyJ * 1.03);
    }

    [Fact]
    public void Body_net_work_subtracts_elastic_return_and_global_budget_counts_it_once()
    {
        var construction = Steel(4.0, 4.0);
        var transfer = BabtTransferModel.Evaluate(Stop(0.008, 300),
            Coupling(construction, 1.0));
        var response = BabtModel.EvaluateTransferred(construction, transfer, Thorax(), Numerics());
        var closed = BabtTransferModel.Close(transfer, response);

        Assert.True(response.IsValid, response.Reason);
        Assert.True(closed.IsValid, closed.Reason);
        var bodyLedger = response.BodyRetainedMechanicalEnergyJ +
                         response.BodyFoundationDissipationJ;
        Assert.InRange(Math.Abs(response.BodyNetWorkJ - bodyLedger), 0,
            0.03 * Math.Max(1e-9, response.BodyNetWorkJ));
        Assert.Equal(response.EnergyBalanceErrorJ, closed.EnergyBalanceErrorJ, 9);
        Assert.InRange(Math.Abs(closed.EnergyBalanceErrorJ), 0,
            0.03 * transfer.MechanicalSeedEnergyJ);
    }

    [Fact]
    public void Aggregate_chain_charges_initial_to_final_loss_once()
    {
        var construction = Steel(4.0, 4.0);
        var first = Pierce(0.010, 800, 0.010, 700);
        var second = Pierce(0.010, 700, 0.010, 500);
        var aggregate = BabtTransferModel.EvaluateAggregate(new[] { first, second },
            Coupling(construction, 1.0));
        var audit = BabtTransferModel.EvaluateChain(new[] { first, second },
            new[] { Coupling(construction, 1.0), Coupling(construction, 1.0) });

        Assert.True(aggregate.IsValid, aggregate.Reason);
        Assert.True(audit.IsValid, audit.Reason);
        Assert.Equal(1950.0, aggregate.DepositedEnergyJ, 9);
        Assert.Equal(audit.DepositedEnergyJ, aggregate.DepositedEnergyJ, 9);
        Assert.Equal(3.0, aggregate.TransferredNormalImpulseNs, 9);
        Assert.Equal(0.0, aggregate.EnergyBalanceErrorJ, 9);
    }

    [Fact]
    public void Invalid_or_unbounded_inputs_fail_before_integration()
    {
        var construction = Steel(4.0, 4.0);
        var hit = Stop(0.008, 300);
        hit.Incoming.SpeedMps = double.NaN;
        var invalidTransfer = BabtTransferModel.Evaluate(hit, Coupling(construction, 1.0));
        Assert.False(invalidTransfer.IsValid);
        Assert.Equal(BabtTransferModel.EvaluationStatus.InvalidInput, invalidTransfer.Status);

        var valid = BabtTransferModel.Evaluate(Stop(0.008, 300), Coupling(construction, 1.0));
        var numerics = Numerics();
        numerics.MaximumIntegrationSteps = 10;
        var invalidResponse = BabtModel.EvaluateTransferred(construction, valid, Thorax(), numerics);
        Assert.False(invalidResponse.IsValid);
        Assert.Equal(BabtModel.EvaluationStatus.InvalidInput, invalidResponse.Status);
    }

    [Fact]
    public void Retained_thickness_and_net_section_have_distinct_stiffness_scaling()
    {
        var intactSteel = Steel(4.0, 4.0);
        var wornSteel = Steel(4.0, 4.0);
        wornSteel.Layers[0].EffectiveThicknessFraction = 0.5;
        var netSectionSteel = Steel(4.0, 4.0);
        netSectionSteel.Layers[0].CoherentFraction = 0.5;

        var intactResponse = ZeroSeedResponse(intactSteel);
        var wornResponse = ZeroSeedResponse(wornSteel);
        var netSectionResponse = ZeroSeedResponse(netSectionSteel);
        Assert.Equal(0.125, wornResponse.LinearFlexuralStiffnessNPerM /
                            intactResponse.LinearFlexuralStiffnessNPerM, 12);
        Assert.Equal(0.5, netSectionResponse.LinearFlexuralStiffnessNPerM /
                          intactResponse.LinearFlexuralStiffnessNPerM, 12);

        var intactSoft = SoftPack(0.25, 0.25);
        var wornSoft = SoftPack(0.25, 0.25);
        wornSoft.Layers[0].EffectiveThicknessFraction = 0.5;
        Assert.Equal(0.5, ZeroSeedResponse(wornSoft).MembraneCubicStiffnessNPerM3 /
                          ZeroSeedResponse(intactSoft).MembraneCubicStiffnessNPerM3, 12);
    }

    [Fact]
    public void Brittle_face_dropout_continues_from_current_state_and_closes_energy()
    {
        var construction = CeramicBacked(4.0, 4.0);
        var transfer = BabtTransferModel.Evaluate(Stop(0.048, 780),
            Coupling(construction, 1.0));
        var response = BabtModel.EvaluateTransferred(construction, transfer, Thorax(),
            Numerics(0.10));
        var closed = BabtTransferModel.Close(transfer, response);

        Assert.True(response.IsValid, ResponseState("ceramic stop", response));
        Assert.True(response.BodyWorkConverged, ResponseState("ceramic stop", response));
        Assert.Equal(1, response.ResolvedBrittleDropoutCount);
        Assert.True(response.BrittleFractureDissipationJ > 0);
        Assert.True(response.BodyNetWorkJ > 0);
        Assert.True(response.BodyNetWorkJ < transfer.MechanicalSeedEnergyJ);
        Assert.True(closed.IsValid, closed.Reason);
        Assert.InRange(Math.Abs(closed.EnergyBalanceErrorJ), 0,
            0.03 * transfer.MechanicalSeedEnergyJ);
    }

    /// <summary>
    /// A pierced ceramic has lost its face; what rings afterwards is the backing at a
    /// fraction of its thickness, at a few hundred rad/s. Four of its periods do not fit
    /// in the fixed 50 ms window that every raid case used to be cut off at, so the
    /// configured duration is the minimum and the run goes on until the work is stable.
    /// </summary>
    [Fact]
    public void A_pierced_ceramic_backing_runs_past_the_minimum_horizon_until_its_work_is_stable()
    {
        var construction = PiercedCeramic(0.146);
        var transfer = BabtTransferModel.Evaluate(Pierce(0.0079, 735, 0.0025, 517),
            Coupling(construction, 1.0));
        Assert.True(transfer.IsValid, transfer.Reason);

        var response = BabtModel.EvaluateTransferred(construction, transfer, Thorax(), Numerics());

        Assert.True(response.IsValid, response.Reason);
        Assert.Equal(BabtModel.EvaluationStatus.Complete, response.Status);
        Assert.True(response.BodyWorkConverged, response.Reason);
        Assert.True(response.SimulatedDurationS > 0.05,
            $"settled already at {response.SimulatedDurationS:0.####} s");
        Assert.True(response.BodyNetWorkJ >= 0, "body work cannot be negative");
    }

    /// <summary>The step ceiling is the hard bound: hitting it before the work is stable is an incomplete horizon, not a quiet success.</summary>
    [Fact]
    public void A_step_ceiling_below_the_settling_time_is_an_incomplete_horizon()
    {
        var construction = PiercedCeramic(0.146);
        var transfer = BabtTransferModel.Evaluate(Pierce(0.0079, 735, 0.0025, 517),
            Coupling(construction, 1.0));
        var numerics = Numerics(0.001);
        numerics.MaximumIntegrationSteps = 300;

        var response = BabtModel.EvaluateTransferred(construction, transfer, Thorax(), numerics);

        Assert.Equal(BabtModel.EvaluationStatus.IncompleteTimeHorizon, response.Status);
        Assert.False(response.BodyWorkConverged);
    }

    /// <summary>A whole plate that settled inside the old window gives the same body work when the run stops at acceptance instead.</summary>
    [Fact]
    public void Stopping_at_acceptance_leaves_the_body_work_of_a_settled_plate_unchanged()
    {
        var construction = Steel(4.0, 4.0);
        var transfer = BabtTransferModel.Evaluate(Stop(0.008, 300), Coupling(construction, 1.0));
        var shortRun = BabtModel.EvaluateTransferred(construction, transfer, Thorax(), Numerics());
        var longRun = BabtModel.EvaluateTransferred(construction, transfer, Thorax(), Numerics(0.5));

        Assert.True(shortRun.BodyWorkConverged, shortRun.Reason);
        Assert.True(longRun.BodyWorkConverged, longRun.Reason);
        Assert.Equal(longRun.BodyNetWorkJ, shortRun.BodyNetWorkJ, 6);
        Assert.True(shortRun.SimulatedDurationS <= longRun.SimulatedDurationS);
    }

    /// <summary>
    /// What the resolver hands the solver after a ceramic is pierced: the failed face is
    /// removed from the stiffness (its rubble stays in the mass), the backing keeps a
    /// fraction of its thickness and a net section short of the hole.
    /// </summary>
    /// <summary>
    /// A soft panel between plate and body crushes before the body does: with the same
    /// impulse the body sees a lower peak force and less net work, and what the pad
    /// crushed away is in the ledger as its own dissipation, counted once.
    /// </summary>
    [Fact]
    public void A_pad_between_panel_and_body_takes_force_and_work_off_the_body()
    {
        // a .50 stopped on a 1 kg plate: 39 N s, enough to drive the pad past its
        // plateau (a rifle round on a heavier plate stays on the pad's elastic branch:
        // the skin, not a penalty spring, now sets the force a plate can put on the pad)
        var construction = Steel(0.5, 0.5);
        var transfer = BabtTransferModel.Evaluate(Stop(0.048, 810), Coupling(construction, 1.0));
        Assert.True(transfer.IsValid, transfer.Reason);

        var bare = BabtModel.EvaluateTransferred(construction, transfer, Thorax(), Numerics());
        var padded = BabtModel.EvaluateTransferred(construction, transfer, Padded(Thorax(), 0.007), Numerics());

        Assert.True(bare.IsValid && bare.BodyWorkConverged, bare.Reason);
        Assert.True(padded.IsValid && padded.BodyWorkConverged, padded.Reason);
        Assert.True(padded.PeakBodyForceN < bare.PeakBodyForceN,
            $"pad {padded.PeakBodyForceN:0} N against bare {bare.PeakBodyForceN:0} N");
        Assert.True(padded.BodyNetWorkJ < bare.BodyNetWorkJ,
            $"pad {padded.BodyNetWorkJ:0.###} J against bare {bare.BodyNetWorkJ:0.###} J");
        Assert.True(padded.PadDissipationJ > 0, "the pad crushed");
        Assert.True(padded.PadCrushMaxMm > 0 && padded.PadCrushMaxMm < 7.0, "crush within the pad");

        var closed = BabtTransferModel.Close(transfer, padded);
        Assert.True(closed.IsValid, closed.Reason);
        Assert.True(Math.Abs(closed.EnergyBalanceErrorJ) <= 0.03 * transfer.IncomingEnergyJ,
            $"ledger error {closed.EnergyBalanceErrorJ:0.###} J");
        Assert.Equal(0.0, bare.PadDissipationJ);
    }

    [Fact]
    public void A_thicker_pad_leaves_less_on_the_body()
    {
        var construction = Steel(1.5, 1.5);
        var transfer = BabtTransferModel.Evaluate(Stop(0.0079, 700), Coupling(construction, 1.0));
        var thin = BabtModel.EvaluateTransferred(construction, transfer, Padded(Thorax(), 0.004), Numerics());
        var thick = BabtModel.EvaluateTransferred(construction, transfer, Padded(Thorax(), 0.012), Numerics());

        Assert.True(thin.IsValid && thick.IsValid, thin.Reason + " / " + thick.Reason);
        Assert.True(thick.PeakBodyForceN <= thin.PeakBodyForceN + 1e-9);
        Assert.True(thick.ViscousCriterionMps <= thin.ViscousCriterionMps + 1e-12);
    }

    /// <summary>With a depth the response reports the compression fraction and the Viscous Criterion; without one, neither.</summary>
    [Fact]
    public void Viscous_criterion_and_compression_follow_the_body_depth()
    {
        var construction = Steel(1.5, 1.5);
        var transfer = BabtTransferModel.Evaluate(Stop(0.0079, 700), Coupling(construction, 1.0));
        var withDepth = Thorax();
        withDepth.DepthM = 0.23;
        var deep = BabtModel.EvaluateTransferred(construction, transfer, withDepth, Numerics());
        var flat = BabtModel.EvaluateTransferred(construction, transfer, Thorax(), Numerics());

        Assert.True(deep.IsValid, deep.Reason);
        Assert.True(deep.ViscousCriterionMps > 0);
        Assert.True(deep.BodyCompressionFraction > 0);
        Assert.Equal(deep.BodyCompressionMaxMm / 1000.0 / 0.23, deep.BodyCompressionFraction, 9);
        Assert.True(deep.PeakBodyPressurePa > 0);
        Assert.Equal(deep.PeakBodyForceN / withDepth.EffectiveContactAreaM2, deep.PeakBodyPressurePa, 6);
        Assert.Equal(0.0, flat.ViscousCriterionMps);
        Assert.Equal(0.0, flat.BodyCompressionFraction);
    }

    [Fact]
    public void A_pad_without_a_law_is_refused_before_integration()
    {
        var construction = Steel(1.5, 1.5);
        var transfer = BabtTransferModel.Evaluate(Stop(0.0079, 700), Coupling(construction, 1.0));
        var body = Thorax();
        body.PadThicknessM = 0.007;

        var response = BabtModel.EvaluateTransferred(construction, transfer, body, Numerics());

        Assert.False(response.IsValid);
        Assert.Equal(BabtModel.EvaluationStatus.InvalidInput, response.Status);
    }

    /// <summary>An aramid pack 7 mm thick over a 55 mm footprint: 5 MPa modulus, 2 MPa plateau, crushed solid at half its thickness.</summary>
    private static BabtModel.BodyProfile Padded(BabtModel.BodyProfile body, double thicknessM)
    {
        const double modulusPa = 5e6;
        const double plateauPa = 2e6;
        var area = Math.PI * 0.0275 * 0.0275;
        body.PadThicknessM = thicknessM;
        body.PadStiffnessNPerM = modulusPa * area / thicknessM;
        body.PadPlateauForceN = plateauPa * area;
        body.PadDensificationStrain = 0.5;
        body.Provenance += "; synthetic aramid pad";
        return body;
    }

    private static BabtModel.Construction PiercedCeramic(double backingRetained)
    {
        var construction = CeramicBacked(1.2, 1.4);
        construction.Provenance = "synthetic pierced ceramic: face dropped, backing thinned";
        var backing = construction.Layers[1];
        backing.EffectiveThicknessFraction = backingRetained;
        backing.CoherentFraction = 0.9;
        backing.BondedToPrevious = false;
        construction.Layers = new[] { backing };
        return construction;
    }

    private static BabtModel.Response ZeroSeedResponse(BabtModel.Construction construction)
    {
        var transfer = BabtTransferModel.Evaluate(Pierce(0.008, 300, 0.008, 300),
            Coupling(construction, 1.0));
        var response = BabtModel.EvaluateTransferred(construction, transfer, Thorax(), Numerics());
        Assert.True(response.IsValid, response.Reason);
        return response;
    }

    private static string ResponseState(string name, BabtModel.Response response)
    {
        return name + ": " + response.Status + "; " + response.Reason +
               "; stable=" + response.BodyWorkStableDurationS.ToString("G6") +
               "s; q=" + response.MaximumAbsoluteFlexuralDeflectionMm.ToString("G6") +
               "mm; K=" + response.LinearFlexuralStiffnessNPerM.ToString("G6") +
               "N/m; K3=" + response.MembraneCubicStiffnessNPerM3.ToString("G6") +
               "N/m3; recoil=" + response.FreePlateRecoilVelocityMps.ToString("G6") +
               "m/s; Wbody=" + response.BodyNetWorkJ.ToString("G6") +
               "J; brittle=" + response.ResolvedBrittleDropoutCount + "/" +
               response.BrittleFractureDissipationJ.ToString("G6") +
               "J; steps=" + response.IntegrationSteps +
               "; dt=" + response.IntegrationTimeStepS.ToString("G6") + "s";
    }

    private static BabtTransferModel.ResolvedImpact Stop(double mass, double speed)
    {
        return new BabtTransferModel.ResolvedImpact
        {
            LayerId = "synthetic layer",
            Outcome = BabtTransferModel.Outcome.Stop,
            Incoming = Projectile(mass, speed),
            OutgoingPrimary = Projectile(0, 0, true),
            ExistingBarrierWorkJ = 0.5 * mass * speed * speed,
            Provenance = "synthetic resolved stop",
            Readiness = BabtModel.Readiness.Provisional,
        };
    }

    private static BabtTransferModel.ResolvedImpact Pierce(double incomingMass,
        double incomingSpeed, double outgoingMass, double outgoingSpeed,
        params BabtTransferModel.OutgoingBody[] secondaries)
    {
        return new BabtTransferModel.ResolvedImpact
        {
            LayerId = "synthetic layer",
            Outcome = BabtTransferModel.Outcome.Pierce,
            Incoming = Projectile(incomingMass, incomingSpeed),
            OutgoingPrimary = Projectile(outgoingMass, outgoingSpeed),
            OutgoingSecondaries = secondaries,
            ExistingBarrierWorkJ = 0,
            Provenance = "synthetic resolved pierce",
            Readiness = BabtModel.Readiness.Provisional,
        };
    }

    private static BabtTransferModel.ProjectileState Projectile(double mass, double speed,
        bool stopped = false)
    {
        return new BabtTransferModel.ProjectileState
        {
            MassKg = mass,
            SpeedMps = speed,
            NormalVelocityMps = speed,
            Provenance = stopped ? "synthetic stopped state" : "synthetic projectile state",
            Readiness = BabtModel.Readiness.Provisional,
        };
    }

    private static BabtTransferModel.Coupling Coupling(BabtModel.Construction construction,
        double mode)
    {
        return new BabtTransferModel.Coupling
        {
            PostImpactConstruction = construction,
            ImpactModeFactor = mode,
            OutgoingInventoryComplete = true,
            Provenance = "synthetic centre-mode coupling",
            Readiness = BabtModel.Readiness.Provisional,
        };
    }

    private static BabtModel.Construction Steel(double localMass, double rigidMass)
    {
        return new BabtModel.Construction
        {
            WidthM = 0.30,
            HeightM = 0.25,
            ParticipatingMassKg = localMass + rigidMass,
            LocalZoneMassKg = localMass,
            ArealMassKgM2 = (localMass + rigidMass) / (0.30 * 0.25),
            LocalZoneRadiusM = 0.02,
            FlexuralDampingNsPerM = 100,
            Boundary = BabtModel.BoundaryCondition.SimplySupported,
            Provenance = "synthetic 10 mm steel gong",
            Readiness = BabtModel.Readiness.Provisional,
            Layers = new[]
            {
                new BabtModel.Layer
                {
                    Name = "synthetic steel",
                    Form = BabtModel.LayerForm.MetalPlate,
                    State = BabtModel.LayerState.Intact,
                    ThicknessM = 0.010,
                    DensityKgM3 = 7850,
                    CoherentFraction = 1,
                    YoungModulusPa = 200e9,
                    PoissonRatio = 0.3,
                    YieldStrengthPa = 1.0e9,
                    FailureStrain = 0.20,
                    Provenance = "synthetic constitutive fixture",
                    Readiness = BabtModel.Readiness.Provisional,
                },
            },
        };
    }

    private static BabtModel.Construction SoftPack(double localMass, double rigidMass)
    {
        return new BabtModel.Construction
        {
            WidthM = 0.30,
            HeightM = 0.25,
            ParticipatingMassKg = localMass + rigidMass,
            LocalZoneMassKg = localMass,
            ArealMassKgM2 = (localMass + rigidMass) / (0.30 * 0.25),
            LocalZoneRadiusM = 0.02,
            FlexuralDampingNsPerM = 20,
            Boundary = BabtModel.BoundaryCondition.SimplySupported,
            Provenance = "synthetic soft package",
            Readiness = BabtModel.Readiness.Provisional,
            Layers = new[]
            {
                new BabtModel.Layer
                {
                    Name = "synthetic fabric package",
                    Form = BabtModel.LayerForm.SoftFabric,
                    State = BabtModel.LayerState.Intact,
                    ThicknessM = 0.010,
                    DensityKgM3 = 500,
                    CoherentFraction = 1,
                    MembraneStiffnessNPerM = 1.0e6,
                    FailureStrain = 1.0,
                    Provenance = "synthetic membrane fixture",
                    Readiness = BabtModel.Readiness.Provisional,
                },
            },
        };
    }

    private static BabtModel.Construction CeramicBacked(double localMass, double rigidMass)
    {
        var construction = Steel(localMass, rigidMass);
        construction.Provenance = "synthetic brittle face and retained laminate backing";
        construction.Layers = new[]
        {
            new BabtModel.Layer
            {
                Name = "synthetic alumina face",
                Form = BabtModel.LayerForm.BrittleFace,
                State = BabtModel.LayerState.Intact,
                ThicknessM = 0.010,
                DensityKgM3 = 3900,
                YoungModulusPa = 370e9,
                PoissonRatio = 0.22,
                FailureStrain = 0.00081,
                Provenance = "synthetic ideal-brittle face fixture",
                Readiness = BabtModel.Readiness.Provisional,
            },
            new BabtModel.Layer
            {
                Name = "synthetic UHMWPE laminate backing",
                Form = BabtModel.LayerForm.RigidLaminate,
                State = BabtModel.LayerState.Intact,
                ThicknessM = 0.012,
                DensityKgM3 = 970,
                ExtensionalStiffnessNPerM = 5.42e8,
                FlexuralRigidityNm = 6500,
                FailureStrain = 0.035,
                BondedToPrevious = true,
                Provenance = "synthetic retained laminate backing fixture",
                Readiness = BabtModel.Readiness.Provisional,
            },
        };
        return construction;
    }

    /// <summary>The shipped Lobdell thorax chain, as the ladder tests read it from the book.</summary>
    private static BabtModel.BodyProfile Thorax()
    {
        var body = BabtAnchorLadderTests.ShippedThorax();
        body.DepthM = 0;
        body.EffectiveContactAreaM2 = 0.075;
        body.Provenance = "shipped Lobdell thorax chain";
        return body;
    }

    private static BabtModel.Numerics Numerics(double duration = 0.05)
    {
        return new BabtModel.Numerics
        {
            TimeStepS = 2e-5,
            SimulationDurationS = duration,
            MaximumIntegrationSteps = 100000,
            MinimumStepsPerPeriod = 160,
            MaximumRelativeEnergyError = 0.03,
            SettledVelocityToleranceMps = 0.01,
            SettledForceToleranceN = 10,
            Provenance = "synthetic resolved-response integration",
            Readiness = BabtModel.Readiness.Provisional,
        };
    }
}
