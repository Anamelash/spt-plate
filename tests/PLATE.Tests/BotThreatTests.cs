using System.Collections.Generic;
using PLATE.Client.Blood;
using PLATE.Client.Bots;
using Xunit;

namespace PLATE.Tests
{
    /// <summary>
    /// The wounded bot's decision (BOT-SELF-PRESERVATION §4.1, §5): input → threat → plan,
    /// at the shipped defaults. Each case is one of the situations the research named — the
    /// numbers are what a bot at that state would read, not tuned to make a case pass.
    /// </summary>
    public class BotThreatTests
    {
        private static ThreatTuning Defaults => new ThreatTuning
        {
            DeathFraction = 0.5f,
            NoticeMlSec = 0.1f,
            LethalHorizonSec = 300f,
            ProneHorizonSec = 60f,
            StimHorizonSec = 90f,
            FightBackDistanceM = 10f,
            WalkSpeedMps = 1.5f,
            SprintSpeedMps = 5.5f,
            WindedCrouchSeverity = 0.3f,
            TiredDistanceM = 10f,
            HemostaticReachesInternal = true,
        };

        /// <summary>A healthy body, 5 l, on its feet, carrying nothing, aware.</summary>
        private static ThreatInput Body(float drain = 0f) => new ThreatInput
        {
            VolumeMl = 5000f,
            MaxMl = 5000f,
            DrainMlSec = drain,
            CanRun = true,
            CanMove = true,
            ExfilPathM = -1f,
            EnemyDistanceM = float.PositiveInfinity,
            Aware = true,
        };

        private static SelfPlan Plan(in ThreatInput input, bool tiredWon = false) =>
            BotThreat.Decide(input, Defaults, ScenarioSwitches.All, tiredWon, out _, out _);

        [Fact]
        public void Time_to_death_is_volume_above_the_threshold_over_the_rate()
        {
            // 2.5 l above the threshold at 16 ml/s (an arterial torso bleed): 156 s
            Assert.Equal(156.25f, BotThreat.TimeToDeathSec(5000f, 5000f, 0.5f, 16f, 0.1f), 2);
            Assert.True(float.IsPositiveInfinity(BotThreat.TimeToDeathSec(5000f, 5000f, 0.5f, 0.05f, 0.1f)));
            Assert.Equal(0f, BotThreat.TimeToDeathSec(2400f, 5000f, 0.5f, 10f, 0.1f));
        }

        [Fact]
        public void Classification_follows_the_time_left_and_what_is_open()
        {
            var light = Body(0.8f);
            light.LightBleeding = true;
            Assert.Equal(ThreatLevel.Bleeding, BotThreat.Classify(light, Defaults, out _));

            var artery = Body(16f);
            artery.HeavyBleeding = true;
            artery.ArteryOpen = true;
            Assert.Equal(ThreatLevel.LifeThreatening, BotThreat.Classify(artery, Defaults, out _));

            var inside = Body(0.5f);
            inside.InternalBleeding = true;
            Assert.Equal(ThreatLevel.LifeThreatening, BotThreat.Classify(inside, Defaults, out _));

            var last = Body(50f); // 50 s left
            last.HeavyBleeding = true;
            Assert.Equal(ThreatLevel.Imminent, BotThreat.Classify(last, Defaults, out _));

            Assert.Equal(ThreatLevel.None, BotThreat.Classify(Body(), Defaults, out _));
        }

        [Fact]
        public void Time_to_spare_and_a_tourniquet_hides_then_treats()
        {
            var i = Body(8f); // 312 s left
            i.HeavyBleeding = true;
            i.Remedies = Remedy.StopsHeavy;
            Assert.Equal(SelfPlan.HideAndHeal, Plan(i));
        }

        [Fact]
        public void Little_time_treats_lying_where_it_is()
        {
            var i = Body(50f);
            i.HeavyBleeding = true;
            i.Remedies = Remedy.StopsHeavy;
            Assert.Equal(SelfPlan.ProneAndHeal, Plan(i));

            var legs = Body(8f);
            legs.HeavyBleeding = true;
            legs.Remedies = Remedy.StopsHeavy;
            legs.CanMove = false;
            legs.CanRun = false;
            Assert.Equal(SelfPlan.ProneAndHeal, Plan(legs));
        }

        [Fact]
        public void A_bandage_does_not_count_for_an_artery()
        {
            var i = Body(16f);
            i.HeavyBleeding = true;
            i.Remedies = Remedy.StopsLight;
            Assert.False(BotThreat.CanStopExternal(i));
            Assert.NotEqual(SelfPlan.HideAndHeal, Plan(i));
        }

        [Fact]
        public void The_hemostatic_goes_first_when_time_is_short_and_is_kept_when_it_is_not()
        {
            var shortTime = Body(40f); // 62 s
            shortTime.HeavyBleeding = true;
            shortTime.Remedies = Remedy.StopsHeavy | Remedy.Hemostatic;
            Assert.Equal(SelfPlan.HemostaticFirst, Plan(shortTime));

            var plenty = Body(8f); // 312 s: the tourniquet first, the stimulant saved
            plenty.HeavyBleeding = true;
            plenty.Remedies = Remedy.StopsHeavy | Remedy.Hemostatic;
            Assert.Equal(SelfPlan.HideAndHeal, Plan(plenty));

            var acting = Body(50f); // one already in the blood: nothing for a second
            acting.HeavyBleeding = true;
            acting.Remedies = Remedy.StopsHeavy | Remedy.Hemostatic;
            acting.HemostaticActive = true;
            Assert.Equal(SelfPlan.ProneAndHeal, Plan(acting));
        }

        [Fact]
        public void A_bleed_inside_is_hopeless_without_a_hemostatic_and_not_with_one()
        {
            var inside = Body(3f);
            inside.InternalBleeding = true;
            inside.Remedies = Remedy.StopsHeavy | Remedy.StopsLight | Remedy.HealsHp;
            inside.ExfilPathM = 300f; // 55 s at a sprint, 833 s left
            Assert.Equal(SelfPlan.RunToExfil, Plan(inside));

            inside.Remedies |= Remedy.Hemostatic;
            Assert.Equal(SelfPlan.HemostaticFirst, Plan(inside));

            var t = Defaults;
            t.HemostaticReachesInternal = false; // the blood switch off: the drug does not reach it
            Assert.Equal(SelfPlan.RunToExfil,
                BotThreat.Decide(inside, t, ScenarioSwitches.All, false, out _, out _));
        }

        [Fact]
        public void An_exit_too_far_to_reach_in_time_is_no_exit()
        {
            var i = Body(16f); // 156 s
            i.HeavyBleeding = true;
            i.ExfilPathM = 1000f; // 182 s at a sprint
            Assert.NotEqual(SelfPlan.RunToExfil, Plan(i));

            i.ExfilPathM = 500f; // 91 s: in time
            Assert.Equal(SelfPlan.RunToExfil, Plan(i));

            i.CanRun = false; // 333 s at a walk: not
            Assert.NotEqual(SelfPlan.RunToExfil, Plan(i));
        }

        [Fact]
        public void Nothing_to_stop_it_and_nowhere_to_go_is_a_last_stand_only_at_the_end()
        {
            var i = Body(16f); // 156 s, life-threatening, no exit
            i.HeavyBleeding = true;
            Assert.Equal(SelfPlan.None, Plan(i)); // still time: it fights on as it would

            var end = Body(50f);
            end.HeavyBleeding = true;
            Assert.Equal(SelfPlan.LastStand, Plan(end));

            var down = Body(16f);
            down.HeavyBleeding = true;
            down.CanMove = false;
            down.CanRun = false;
            Assert.Equal(SelfPlan.LastStand, Plan(down));
        }

        [Fact]
        public void Tired_of_this_needs_the_roll_a_grenade_and_an_enemy_close()
        {
            var i = Body(50f);
            i.HeavyBleeding = true;
            i.HasGrenade = true;
            i.EnemyVisible = true;
            i.EnemyDistanceM = 6f;
            Assert.Equal(SelfPlan.LastStand, Plan(i, tiredWon: false));
            Assert.Equal(SelfPlan.TiredOfThis, Plan(i, tiredWon: true));

            i.HasGrenade = false;
            Assert.Equal(SelfPlan.LastStand, Plan(i, tiredWon: true));

            i.HasGrenade = true;
            i.EnemyDistanceM = 25f;
            Assert.Equal(SelfPlan.LastStand, Plan(i, tiredWon: true));
        }

        [Fact]
        public void An_enemy_close_in_sight_is_fought_unless_time_is_up()
        {
            var i = Body(8f);
            i.HeavyBleeding = true;
            i.Remedies = Remedy.StopsHeavy;
            i.EnemyVisible = true;
            i.EnemyDistanceM = 6f;
            Assert.Equal(SelfPlan.None, Plan(i));

            var dying = Body(50f);
            dying.HeavyBleeding = true;
            dying.Remedies = Remedy.StopsHeavy;
            dying.EnemyVisible = true;
            dying.EnemyDistanceM = 6f;
            Assert.Equal(SelfPlan.ProneAndHeal, Plan(dying));
        }

        [Fact]
        public void Nothing_happens_before_the_bleeding_is_understood()
        {
            var i = Body(8f);
            i.HeavyBleeding = true;
            i.Remedies = Remedy.StopsHeavy;
            i.Aware = false;
            Assert.Equal(SelfPlan.None, Plan(i));
        }

        [Fact]
        public void Awareness_comes_after_the_delay_at_once_on_a_worse_stage_and_resets()
        {
            var a = Awareness.Fresh;
            Assert.False(BotThreat.UpdateAwareness(ref a, true, 0, 10f, 4f));
            Assert.False(BotThreat.UpdateAwareness(ref a, true, 0, 13f, 1f)); // the first draw stands
            Assert.True(BotThreat.UpdateAwareness(ref a, true, 0, 14f, 1f));

            var b = Awareness.Fresh;
            Assert.False(BotThreat.UpdateAwareness(ref b, true, 0, 10f, 6f));
            Assert.True(BotThreat.UpdateAwareness(ref b, true, 1, 11f, 6f)); // a stage down: felt

            Assert.False(BotThreat.UpdateAwareness(ref b, false, 1, 12f, 6f));
            Assert.False(BotThreat.UpdateAwareness(ref b, true, 1, 13f, 6f)); // a new bleed: a new delay
        }

        [Fact]
        public void The_daze_takes_the_body_before_anything()
        {
            var i = Body(50f);
            i.HeavyBleeding = true;
            i.Remedies = Remedy.StopsHeavy;
            i.Dazed = true;
            Assert.Equal(SelfPlan.Dazed, Plan(i));
        }

        [Fact]
        public void The_lesser_states_in_their_order()
        {
            var winded = Body();
            winded.WindedSeverity = 0.4f;
            winded.UnderFire = true;
            Assert.Equal(SelfPlan.WindedCover, Plan(winded));

            winded.WindedSeverity = 0.2f; // below the crouch: shot at from nowhere instead
            Assert.Equal(SelfPlan.Suppressed, Plan(winded));

            var limp = Body();
            limp.CanRun = false;
            limp.InFight = true;
            Assert.Equal(SelfPlan.LimpingHolds, Plan(limp));

            limp.InFight = false; // no fight: the ordinary AI walks it about
            Assert.Equal(SelfPlan.None, Plan(limp));

            var seen = Body();
            seen.UnderFire = true;
            seen.EnemyVisible = true; // a shooter it sees is its AI's to fight
            Assert.Equal(SelfPlan.None, Plan(seen));
        }

        [Fact]
        public void A_switched_off_scenario_falls_through()
        {
            var i = Body(8f);
            i.HeavyBleeding = true;
            i.Remedies = Remedy.StopsHeavy;
            var s = ScenarioSwitches.All;
            s.HideAndHeal = false;
            Assert.Equal(SelfPlan.ProneAndHeal, BotThreat.Decide(i, Defaults, s, false, out _, out _));
            s.ProneAndHeal = false;
            Assert.Equal(SelfPlan.None, BotThreat.Decide(i, Defaults, s, false, out _, out _));
        }

        [Theory]
        [InlineData("pmcBEAR", true)]
        [InlineData("assault", true)]
        [InlineData("exUsec", true)]
        [InlineData("bossKilla", false)]
        [InlineData("followerBully", false)]
        [InlineData("sectantWarrior", false)]
        [InlineData("infectedAssault", false)]
        [InlineData(null, false)]
        public void Bosses_and_their_kind_keep_their_own_scripts(string role, bool eligible)
        {
            Assert.Equal(eligible, BotThreat.IsEligibleRole(role));
        }

        // ---- §6: comrades and fear ----

        private static ThreatTuning FearDefaults
        {
            get
            {
                var t = Defaults;
                t.CautiousFear = 0.4f;
                t.WithdrawFear = 0.7f;
                return t;
            }
        }

        private static FearTuning FearKnobs => new FearTuning
        {
            DecaySec = 40f,
            PerHit = 0.25f,
            PerNearMiss = 0.05f,
            PerFallen = 0.3f,
            PerTier = 0.15f,
            OutnumberedFloor = 0.5f,
        };

        private static SelfPlan FearPlan(in ThreatInput i) =>
            BotThreat.Decide(i, FearDefaults, ScenarioSwitches.All, false, out _, out _);

        [Fact]
        public void Fear_fades_to_a_third_in_one_time_constant()
        {
            Assert.Equal(0.9f / 2.71828f, BotThreat.DecayFear(0.9f, 40f, 40f), 3);
            Assert.Equal(0.9f, BotThreat.DecayFear(0.9f, 0f, 40f), 5);
            Assert.Equal(0f, BotThreat.DecayFear(0.9f, 1f, 0f));
        }

        [Fact]
        public void Fear_rises_with_what_happened_scaled_by_temper_and_stops_at_one()
        {
            // a hit, two near misses: 0.25 + 0.1; a scav's 1.3
            Assert.Equal(0.455f, BotThreat.AddFear(0f, 1, 2, 0, 1.3f, FearKnobs), 3);
            Assert.Equal(1f, BotThreat.AddFear(0.8f, 1, 0, 1, 1f, FearKnobs));
        }

        [Fact]
        public void Blood_loss_and_odds_put_floors_under_fear()
        {
            Assert.Equal(0.45f, BotThreat.EffectiveFear(0.1f, 3, false, FearKnobs), 3);
            Assert.Equal(0.5f, BotThreat.EffectiveFear(0.1f, 0, true, FearKnobs), 3);
            Assert.Equal(0.8f, BotThreat.EffectiveFear(0.8f, 1, true, FearKnobs), 3);
        }

        [Fact]
        public void Fear_holds_then_falls_back_then_stays_back_until_calmer()
        {
            var i = Body();
            i.InFight = true;
            i.Fear = 0.5f;
            Assert.Equal(SelfPlan.Cautious, FearPlan(i));

            i.EnemyVisible = true; // an enemy in sight is fought, not hidden from
            i.EnemyDistanceM = 40f;
            Assert.Equal(SelfPlan.None, FearPlan(i));

            i.Fear = 0.75f;
            Assert.Equal(SelfPlan.Withdraw, FearPlan(i));

            i.Fear = 0.5f;
            i.WasWithdrawing = true;
            Assert.Equal(SelfPlan.Withdraw, FearPlan(i));

            i.Fear = 0.3f;
            Assert.Equal(SelfPlan.None, FearPlan(i));
        }

        [Fact]
        public void Panic_goes_before_everything_but_a_daze_and_the_bleeding()
        {
            var i = Body();
            i.Panicking = true;
            i.WindedSeverity = 0.8f;
            Assert.Equal(SelfPlan.Panic, FearPlan(i));

            var bleeding = Body(50f);
            bleeding.HeavyBleeding = true;
            bleeding.Remedies = Remedy.StopsHeavy;
            bleeding.Panicking = true;
            Assert.Equal(SelfPlan.ProneAndHeal, FearPlan(bleeding));
        }

        [Fact]
        public void Fire_from_nowhere_and_a_comrade_fallen_close()
        {
            var i = Body();
            i.UnderFire = true;
            i.InFight = true;
            i.UnseenFire = true;
            Assert.Equal(SelfPlan.Sniper, FearPlan(i));

            var j = Body();
            j.InFight = true;
            j.FallenNearby = true;
            Assert.Equal(SelfPlan.LeaveFallen, FearPlan(j));

            j.InFight = false; // after the fight: nothing to get away from
            Assert.Equal(SelfPlan.None, FearPlan(j));
        }

        [Fact]
        public void A_medic_goes_and_his_patient_waits_for_him()
        {
            var medic = Body();
            medic.CanAidComrade = true;
            Assert.Equal(SelfPlan.Medic, FearPlan(medic));

            var patient = Body(16f); // nothing of his own, 156 s, an exit he could reach
            patient.HeavyBleeding = true;
            patient.ExfilPathM = 300f;
            Assert.Equal(SelfPlan.RunToExfil, FearPlan(patient));
            patient.MedicComing = true;
            Assert.Equal(SelfPlan.AwaitMedic, FearPlan(patient));
        }

        [Fact]
        public void A_patient_who_can_stop_it_himself_needs_no_medic()
        {
            Assert.Equal(Remedy.StopsHeavy,
                BotThreat.AidNeed(true, false, false, Remedy.StopsLight, true));
            Assert.Equal(Remedy.None,
                BotThreat.AidNeed(true, false, false, Remedy.StopsHeavy, true));
            Assert.Equal(Remedy.StopsLight,
                BotThreat.AidNeed(false, true, false, Remedy.None, true));
            Assert.Equal(Remedy.Hemostatic,
                BotThreat.AidNeed(false, false, true, Remedy.StopsHeavy, true));
            Assert.Equal(Remedy.None,
                BotThreat.AidNeed(false, false, true, Remedy.None, false)); // the drug cannot reach it
            Assert.Equal(Remedy.None,
                BotThreat.AidNeed(true, true, true, Remedy.Hemostatic, true));
        }

        [Fact]
        public void A_hemostatic_answers_any_bleeding_a_tourniquet_only_its_own()
        {
            Assert.True(BotThreat.Answers(Remedy.StopsHeavy, Remedy.StopsHeavy));
            Assert.True(BotThreat.Answers(Remedy.StopsLight, Remedy.Hemostatic));
            Assert.False(BotThreat.Answers(Remedy.StopsHeavy, Remedy.StopsLight));
            Assert.False(BotThreat.Answers(Remedy.Hemostatic, Remedy.StopsHeavy));
            Assert.False(BotThreat.Answers(Remedy.None, Remedy.Hemostatic));
        }

        // ---- medicine by need ----

        [Fact]
        public void The_single_purpose_item_goes_before_the_kit()
        {
            var options = new List<MedOption>
            {
                new MedOption { Does = Remedy.StopsHeavy | Remedy.StopsLight | Remedy.HealsHp, Kit = true },
                new MedOption { Does = Remedy.StopsLight },
                new MedOption { Does = Remedy.StopsHeavy },
                new MedOption { Does = Remedy.Splint },
            };
            Assert.Equal(2, BotMeds.Pick(MedNeed.HeavyBleeding, options));
            Assert.Equal(1, BotMeds.Pick(MedNeed.LightBleeding, options));
            Assert.Equal(3, BotMeds.Pick(MedNeed.Fracture, options));
            Assert.Equal(0, BotMeds.Pick(MedNeed.Health, options));
            Assert.Equal(-1, BotMeds.Pick(MedNeed.None, options));
        }

        [Fact]
        public void The_kit_answers_what_nothing_else_does_and_nothing_answers_an_empty_pocket()
        {
            var kitOnly = new List<MedOption>
            {
                new MedOption { Does = Remedy.StopsHeavy | Remedy.HealsHp, Kit = true },
            };
            Assert.Equal(0, BotMeds.Pick(MedNeed.HeavyBleeding, kitOnly));
            Assert.Equal(-1, BotMeds.Pick(MedNeed.LightBleeding, kitOnly));
            Assert.Equal(-1, BotMeds.Pick(MedNeed.HeavyBleeding, new List<MedOption>()));
        }

        // ---- the hemostatic on internal bleeding ----

        [Fact]
        public void A_hemostatic_closes_the_open_internal_bleeds_once()
        {
            var bleeds = new List<InternalBleed>
            {
                new InternalBleed { Source = EInternalBleedSource.Organ, MlSec = 4f },
                new InternalBleed { Source = EInternalBleedSource.Babt, MlSec = 1f },
            };
            var sum = 5f;
            Assert.Equal(2, PlateBloodManager.Hemostate(bleeds, ref sum, 0f));
            Assert.Empty(bleeds);
            Assert.Equal(0f, sum);
        }

        [Fact]
        public void A_residual_share_is_taken_once_not_on_every_dose()
        {
            var bleeds = new List<InternalBleed>
            {
                new InternalBleed { Source = EInternalBleedSource.Organ, MlSec = 4f },
            };
            var sum = 4f;
            Assert.Equal(1, PlateBloodManager.Hemostate(bleeds, ref sum, 0.25f));
            Assert.Equal(1f, sum, 4);
            Assert.Equal(0, PlateBloodManager.Hemostate(bleeds, ref sum, 0.25f)); // a second dose
            Assert.Equal(1f, sum, 4);

            bleeds.Add(new InternalBleed { Source = EInternalBleedSource.Blast, MlSec = 2f });
            sum += 2f;
            Assert.Equal(1, PlateBloodManager.Hemostate(bleeds, ref sum, 0.25f)); // only the new one
            Assert.Equal(1.5f, sum, 4);
        }
    }
}
