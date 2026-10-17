using System;
using System.Collections.Generic;
using EFT;
using UnityEngine;

namespace PLATE.Client.Bots
{
    /// <summary>
    /// The decision layer a bot gets on top of its own brain (BOT-SELF-PRESERVATION §4.2):
    /// priority 72 — above every combat and patrol layer of the game (50–70) and of SAIN
    /// (20–24), below the reactions nothing should override (the game's danger and
    /// exfiltration layers, 78–80; SAIN's threat and flash layers, 80–85). It asks
    /// <see cref="BotBehaviour.Think"/> for a plan and carries it out with the game's own
    /// nodes — heal, lay, run to cover, go to a point, suppress, hold, inject, the grenade —
    /// so animation, aiming and reloading stay the bot's own.
    ///
    /// A decision is ours when its reason carries <see cref="ReasonTag"/>: the brain hands a
    /// new layer the previous layer's last decision, and that one must end at once. Each of
    /// ours carries a key; when what the plan wants now has another key, the decision ends
    /// and the next is asked for.
    /// </summary>
    internal sealed class SelfPreservationLayer : BaseLogicLayer
    {
        public const string LayerName = "PLATE self-preservation";

        /// <summary>See the class summary: above combat, below danger. Not a tunable — the
        /// order of layers is the brain's structure, not a quantity.</summary>
        public const int LayerPriority = 72;

        /// <summary>The brain keys its layers by an index; BigBrain takes 9000 and up in
        /// registration order, so ours is well clear of it.</summary>
        public const int LayerIndex = 72_000;

        private const string ReasonTag = "PLATE ";

        /// <summary>How often the SAIN gate is re-asserted while the layer runs, s.</summary>
        private const float GateSec = 0.5f;

        /// <summary>How often a lost cover is searched for again, s — the search walks the
        /// cover graph with a raycast per candidate.</summary>
        private const float CoverRetrySec = 4f;

        /// <summary>How often a refused lay or a dazed retreat is asked again, s.</summary>
        private const float RetrySec = 1f;

        /// <summary>A hemostatic injection that has not started after this many tries is
        /// taken as refused.</summary>
        private const int StimMaxTries = 3;

        /// <summary>How long a refused stimulant keeps the plan off, s.</summary>
        private const float StimBlockSec = 30f;

        /// <summary>How long the pin-out plan waits for its throw, s.</summary>
        private const float TiredTimeoutSec = 10f;

        private readonly BotMind _mind;
        private string _issued;
        private bool _wasOn;
        private float _nextGate;
        private float _nextLay;
        private float _nextRetreat;
        private Vector3 _retreatTo;
        private readonly AimingResultParams _aim = new AimingResultParams(null);

        public SelfPreservationLayer(BotOwner bot, BotMind mind) : base(bot, LayerPriority)
        {
            _mind = mind;
            mind.Layer = this;
        }

        public override string Name() => LayerName;

        /// <summary>Whether the brain is running this layer now.</summary>
        public bool IsCurrent => _owner?.Brain?.BaseBrain?.CurLayer == this;

        /// <summary>The winded plan has the bot on the ground (no cover near enough).</summary>
        public bool WindedDown { get; private set; }

        public override bool ShallUseNow()
        {
            var on = PlateClientConfig.BotBehaviourEnabled.Value &&
                     BotBehaviour.Think(_mind) != SelfPlan.None;
            if (on && !_wasOn)
            {
                Enter();
            }
            else if (!on && _wasOn)
            {
                Exit();
            }

            _wasOn = on;
            return on;
        }

        private void Enter()
        {
            _nextGate = 0f;
            Gate();
        }

        /// <summary>What was ours to undo: a suppression in progress, a trigger held.</summary>
        private void Exit()
        {
            try
            {
                if (_owner.SuppressShoot != null && _owner.SuppressShoot._inProcess)
                {
                    _owner.SuppressShoot.CompleteTo(0f);
                }

                _owner.ShootData?.EndShoot();
            }
            catch
            {
                // a bot despawning mid-frame
            }

            WindedDown = false;
            _issued = null;
        }

        private void Gate()
        {
            if (Time.time < _nextGate)
            {
                return;
            }

            _nextGate = Time.time + GateSec;
            SainGate.Release(_owner);
        }

        // ---- the decision handed to the brain ----

        private struct Want
        {
            public BotLogicDecision Action;
            public CoreActionResultParams Data;
            public string Key;
        }

        public override AICoreActionResult<BotLogicDecision, CoreActionResultParams> GetDecision()
        {
            var want = Wanted();
            _issued = want.Key;
            return new AICoreActionResult<BotLogicDecision, CoreActionResultParams>(
                want.Action, ReasonTag + want.Key, want.Data);
        }

        public override AICoreActionEnd ShallEndCurrentDecision(
            AICoreActionResult<BotLogicDecision, CoreActionResultParams> curDecision)
        {
            if (curDecision.Reason == null || !curDecision.Reason.StartsWith(ReasonTag, StringComparison.Ordinal))
            {
                return new AICoreActionEnd("PLATE takes over");
            }

            return Wanted().Key != _issued ? new AICoreActionEnd("PLATE replan") : ContinueNodeLogic;
        }

        /// <summary>
        /// The node the plan wants now. Pure over the mind's working state, which
        /// <see cref="ManualUpdate"/> keeps current — so asking twice in a frame gives one
        /// answer, and only a real change ends a decision.
        /// </summary>
        private Want Wanted()
        {
            switch (_mind.Plan)
            {
                case SelfPlan.Dazed:
                    return _mind.DazedHasAnchor
                        ? Make(BotLogicDecision.suppressFire, _aim, "dazed/fire")
                        : Make(BotLogicDecision.goToPoint, new CoreActionResultGoToPoint(_retreatTo),
                            $"dazed/back {_retreatTo.GetHashCode()}");

                case SelfPlan.LastStand:
                    return Make(BotLogicDecision.lay, null, "last stand");

                case SelfPlan.TiredOfThis:
                    return Make(BotLogicDecision.grenadeSuicide, null, "tired of this");

                case SelfPlan.HemostaticFirst:
                    return Make(BotLogicDecision.healStimulators, null, "hemostatic");

                case SelfPlan.ProneAndHeal:
                    return Make(BotLogicDecision.heal, null, "prone/heal");

                case SelfPlan.HideAndHeal:
                    // after the fight it walks to its cover — nothing to run from (§6.4)
                    return ToCoverThen(BotLogicDecision.heal, "hide",
                        _mind.Owner.CanSprintPlayer && _mind.LastInput.InFight);

                case SelfPlan.RunToExfil:
                    return Exfil();

                case SelfPlan.WindedCover:
                    if (WindedDown)
                    {
                        return Make(BotLogicDecision.lay, null, "winded/down");
                    }

                    return ToCoverThen(BotLogicDecision.holdPosition, "winded", false);

                case SelfPlan.LimpingHolds:
                    if (SplintNow())
                    {
                        return Make(BotLogicDecision.heal, null, "limping/splint");
                    }

                    if (EnemyInSight())
                    {
                        return Make(BotLogicDecision.shootFromPlace, null, "limping/shoot");
                    }

                    return ToCoverThen(BotLogicDecision.holdPosition, "limping", false);

                case SelfPlan.Suppressed:
                    if (_mind.Suppressing)
                    {
                        return Make(BotLogicDecision.suppressFire, _aim, "under fire/suppress");
                    }

                    return ToCoverThen(BotLogicDecision.holdPosition, "under fire",
                        _mind.Owner.CanSprintPlayer);

                case SelfPlan.AwaitMedic:
                    return Make(BotLogicDecision.lay, null, "await medic");

                case SelfPlan.Panic:
                    return Make(BotLogicDecision.lay, null, "panic");

                case SelfPlan.Sniper:
                    // down and still first; then a crawl to the cover, never standing
                    if (Time.time - _mind.PlanSince < PlateClientConfig.SniperCrawlAfterSec.Value ||
                        _mind.Cover == null || InCover(_mind.Cover))
                    {
                        return Make(BotLogicDecision.lay, null, "sniper/down");
                    }

                    return Make(BotLogicDecision.crawl, null, $"sniper/crawl {_mind.Cover.Position.GetHashCode()}");

                case SelfPlan.LeaveFallen:
                    return ToCoverThen(BotLogicDecision.holdPosition, "fallen", _mind.Owner.CanSprintPlayer);

                case SelfPlan.Withdraw:
                    return ToCoverThen(BotLogicDecision.holdPosition, "withdraw", _mind.Owner.CanSprintPlayer);

                case SelfPlan.Cautious:
                    return ToCoverThen(BotLogicDecision.holdPosition, "cautious", false);

                case SelfPlan.Medic:
                    return MedicWant();

                default:
                    return Make(BotLogicDecision.holdPosition, null, "idle");
            }
        }

        private Want MedicWant()
        {
            var patient = BotBehaviour.MindById(_mind.PatientId)?.Owner;
            if (patient == null)
            {
                return Make(BotLogicDecision.holdPosition, null, "medic/none");
            }

            if (NearPatient(patient))
            {
                return Make(BotLogicDecision.holdPosition, null, "medic/treat");
            }

            // keyed by a coarse cell, so a patient shifting on the ground does not re-path
            // the medic every frame
            var at = patient.Position;
            var cell = $"{Mathf.RoundToInt(at.x / MedicCellM)},{Mathf.RoundToInt(at.z / MedicCellM)}";
            return Make(BotLogicDecision.goToPoint, new CoreActionResultGoToPoint(at), $"medic/go {cell}");
        }

        /// <summary>Size of the cell a patient's position is snapped to for the medic's route, m.</summary>
        private const float MedicCellM = 2f;

        private bool NearPatient(BotOwner patient)
        {
            var reach = PlateClientConfig.MedicReachM.Value;
            return (patient.Position - _owner.Position).sqrMagnitude <= reach * reach;
        }

        private static Want Make(BotLogicDecision action, CoreActionResultParams data, string key) =>
            new Want { Action = action, Data = data, Key = key };

        /// <summary>Into the plan's cover if it has one and is not there yet — running if it
        /// can — then <paramref name="then"/>. No cover found: <paramref name="then"/> where
        /// it stands.</summary>
        private Want ToCoverThen(BotLogicDecision then, string key, bool run)
        {
            var cover = _mind.Cover;
            if (cover != null && !InCover(cover))
            {
                var data = new MoveToCoverActionResultData(cover);
                var id = cover.Position.GetHashCode();
                return run
                    ? Make(BotLogicDecision.runToCover, data, $"{key}/run {id}")
                    : Make(BotLogicDecision.goToCoverPoint, data, $"{key}/walk {id}");
            }

            return Make(then, null, $"{key}/{then}");
        }

        private Want Exfil()
        {
            if (!_mind.HasExfil)
            {
                return Make(BotLogicDecision.holdPosition, null, "exfil/none");
            }

            if (_mind.ArrivedAt >= 0f)
            {
                return Make(BotLogicDecision.holdPosition, null, "exfil/wait");
            }

            if (Time.time < _mind.FightUntil)
            {
                return Make(BotLogicDecision.shootFromPlace, null, "exfil/fight");
            }

            return Make(BotLogicDecision.goToPoint, new CoreActionResultGoToPoint(_mind.Exfil.Point),
                $"exfil/go {_mind.Exfil.Name}");
        }

        // ---- the working state, kept every frame the layer runs ----

        public override void ManualUpdate()
        {
            try
            {
                Gate();
                switch (_mind.Plan)
                {
                    case SelfPlan.Dazed:
                        TickDazed();
                        break;
                    case SelfPlan.LastStand:
                    case SelfPlan.ProneAndHeal:
                        KeepDown();
                        break;
                    case SelfPlan.TiredOfThis:
                        TickTired();
                        break;
                    case SelfPlan.HemostaticFirst:
                        TickStim();
                        break;
                    case SelfPlan.HideAndHeal:
                        SeekCover(SelfPlan.HideAndHeal, PlateClientConfig.CoverSearchRadiusM.Value);
                        break;
                    case SelfPlan.RunToExfil:
                        TickExfil();
                        break;
                    case SelfPlan.WindedCover:
                        TickWinded();
                        break;
                    case SelfPlan.LimpingHolds:
                        if (!SplintNow() && !EnemyInSight())
                        {
                            SeekCover(SelfPlan.LimpingHolds, PlateClientConfig.NearCoverRadiusM.Value);
                        }

                        break;
                    case SelfPlan.Suppressed:
                        TickSuppressed();
                        break;
                    case SelfPlan.AwaitMedic:
                    case SelfPlan.Panic:
                        KeepDown();
                        break;
                    case SelfPlan.Sniper:
                        KeepDown();
                        SeekCover(SelfPlan.Sniper, PlateClientConfig.NearCoverRadiusM.Value);
                        break;
                    case SelfPlan.LeaveFallen:
                        SeekCover(SelfPlan.LeaveFallen, PlateClientConfig.CoverSearchRadiusM.Value,
                            _mind.FallenPos, PlateClientConfig.FallenRadiusM.Value);
                        break;
                    case SelfPlan.Withdraw:
                        SeekCover(SelfPlan.Withdraw, PlateClientConfig.CoverSearchRadiusM.Value,
                            null, PlateClientConfig.WithdrawDistanceM.Value);
                        break;
                    case SelfPlan.Cautious:
                        SeekCover(SelfPlan.Cautious, PlateClientConfig.NearCoverRadiusM.Value);
                        break;
                    case SelfPlan.Medic:
                        TickMedic();
                        break;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[PLATE] Bot behaviour: {_mind.Name} {_mind.Plan} tick failed: " +
                                      ex.Message);
            }
        }

        /// <summary>
        /// On the ground and kept there. Not the game's tactical lay (it refuses with an enemy
        /// close, which is exactly when a man bleeding out goes down); the patch on GetUp keeps
        /// every path, steering and hit reaction from standing him back up while this plan
        /// holds (<see cref="BotBehaviour.HoldsProne"/>).
        /// </summary>
        private void KeepDown()
        {
            var lay = _owner.BotLay;
            if (lay == null || lay.IsLay || Time.time < _nextLay)
            {
                return;
            }

            _nextLay = Time.time + RetrySec;
            lay.IsLay = true;
        }

        private void TickDazed()
        {
            var now = Time.time;
            if (now >= _nextRetreat)
            {
                _nextRetreat = now + RetrySec;
                var from = _mind.DazedAttacker != null ? _mind.DazedAttacker.Position : _mind.DazedAnchor;
                var away = _owner.Position - from;
                away.y = 0f;
                if (away.sqrMagnitude < 1e-4f)
                {
                    away = _owner.LookDirection; // the shooter on top of the bot: any way out
                    away.y = 0f;
                    away = -away;
                }

                var retreat = PlateClientConfig.DazedRetreatM.Value;
                _retreatTo = _owner.Position + away.normalized * retreat;
                _owner.Mover?.GoToPoint(_retreatTo, false, retreat * 0.5f, false, false, true);
            }

            if (_mind.DazedHasAnchor)
            {
                // a panic fan round where the shooter was, fresh every frame
                var point = _mind.DazedAnchor + UnityEngine.Random.insideUnitSphere *
                    PlateClientConfig.DazedSprayM.Value;
                _aim.PointToShoot = point;
                _owner.SuppressShoot?.InitToPoint(point);
            }
        }

        private void TickTired()
        {
            var grenades = _owner.WeaponManager?.Grenades;
            if (grenades == null)
            {
                _mind.TiredWon = false;
                return;
            }

            if (_mind.GrenadesAtTired < 0)
            {
                _mind.GrenadesAtTired = grenades.GetGrenadeCount();
                _mind.TiredSince = Time.time;
                try
                {
                    _owner.BotTalk?.Say(EPhraseTrigger.OnDeath);
                }
                catch
                {
                    // decoration
                }

                return;
            }

            // one grenade, then back to the stand; the roll is spent either way
            if (grenades.GetGrenadeCount() < _mind.GrenadesAtTired ||
                Time.time - _mind.TiredSince > TiredTimeoutSec)
            {
                _mind.TiredWon = false;
                _mind.NextThink = 0f;
            }
        }

        private void TickStim()
        {
            var meds = _owner.Medecine;
            if (meds == null || meds.Using || Time.time - _mind.StimTriedAt < RetrySec)
            {
                return;
            }

            if (_mind.StimTries >= StimMaxTries)
            {
                _mind.StimBlockedUntil = Time.time + StimBlockSec;
                _mind.StimTries = 0;
                _mind.NextThink = 0f;
                return;
            }

            _mind.StimTriedAt = Time.time;
            _mind.StimTries++;
            meds.Stimulators.Refresh(); // the choice by need (the FindMeds patch)
            meds.Stimulators.TryApply(noCheckDelay: true, callback: done =>
            {
                if (done)
                {
                    _mind.StimTries = 0;
                    _mind.RemediesAt = -100f; // it is gone from the pockets
                    _mind.NextThink = 0f;
                }
            });
        }

        private void TickExfil()
        {
            if (!_mind.HasExfil)
            {
                return;
            }

            var now = Time.time;
            var reach = PlateClientConfig.ExfilReachM.Value;
            if (_mind.ArrivedAt < 0f && (_owner.Position - _mind.Exfil.Point).sqrMagnitude <= reach * reach)
            {
                _mind.ArrivedAt = now;
            }

            if (_mind.ArrivedAt >= 0f)
            {
                if (now - _mind.ArrivedAt >= _mind.Exfil.WaitSec)
                {
                    BotBehaviour.Leave(_mind);
                }

                return;
            }

            // an enemy in sight on the way: stand and shoot a few seconds, then run on
            var enemy = _owner.Memory?.GoalEnemy;
            if (now >= _mind.FightCooldownUntil && enemy != null && enemy.IsVisible && enemy.CanShoot &&
                enemy.Distance < PlateClientConfig.ExfilFightDistanceM.Value)
            {
                var fight = PlateClientConfig.ExfilFightSec.Value;
                _mind.FightUntil = now + fight;
                _mind.FightCooldownUntil = _mind.FightUntil + fight; // then as long on the run

            }
        }

        private void TickWinded()
        {
            var down = _mind.WindedSeverity >= PlateClientConfig.WindedProneSeverity.Value;
            SeekCover(SelfPlan.WindedCover, PlateClientConfig.NearCoverRadiusM.Value);
            var cover = _mind.Cover;
            var far = cover == null ||
                      (cover.Position - _owner.Position).sqrMagnitude >
                      Sq(PlateClientConfig.WindedProneCoverBeyondM.Value);
            WindedDown = down && far;
            if (WindedDown)
            {
                KeepDown();
            }
            else if (cover == null || InCover(cover))
            {
                _owner.SetPose(0f); // a crouch where it stands
            }
        }

        private void TickSuppressed()
        {
            var shoot = _owner.SuppressShoot;
            if (_mind.Suppressing)
            {
                if (shoot == null || shoot.Complete || !shoot._inProcess)
                {
                    _mind.Suppressing = false;
                    _mind.NextSuppressAt = Time.time + PlateClientConfig.SuppressRepeatSec.Value;
                }

                return;
            }

            SeekCover(SelfPlan.Suppressed, PlateClientConfig.SuppressCoverRadiusM.Value);
            var cover = _mind.Cover;
            // in cover, or none to be had: fire from where it is
            var settled = cover == null || InCover(cover);
            if (!settled || Time.time < _mind.NextSuppressAt || shoot == null)
            {
                return;
            }

            if (!ThreatPosition(out var from) || !EnoughAmmo())
            {
                return;
            }

            var point = from + BotOwner.STAY_HEIGHT;
            _aim.PointToShoot = point;
            shoot.InitToPoint(point, cover);
            _mind.Suppressing = true;
        }

        private bool EnoughAmmo()
        {
            var reload = _owner.WeaponManager?.Reload;
            if (reload == null || reload.MaxBulletCount <= 0)
            {
                return false;
            }

            return (float)reload.BulletCount / reload.MaxBulletCount >=
                   PlateClientConfig.SuppressMinMagazine.Value;
        }

        // ---- the medic ----

        /// <summary>
        /// Treating a comrade with the medic's own item. The game has no action for one bot to
        /// treat another (its medic boss restores the target's full health by script); here
        /// the medic's item goes through the patient's own med effect — the same effect a body
        /// gets from its own hands: the item's time, its cost, its removal from the medic's
        /// pocket when spent, the bleeding closed when the effect ends. The medic stays
        /// crouched at the patient's side until it has.
        /// </summary>
        private void TickMedic()
        {
            var patientMind = BotBehaviour.MindById(_mind.PatientId);
            var patient = patientMind?.Owner;
            var health = patient?.GetPlayer?.ActiveHealthController;
            if (health == null || !health.IsAlive ||
                Time.time - _mind.MedicSince > PlateClientConfig.MedicGiveUpSec.Value)
            {
                BotBehaviour.FinishAid(_mind, refused: true);
                return;
            }

            if (!NearPatient(patient))
            {
                return;
            }

            _owner.SetPose(0f);
            _owner.Steering?.LookToPoint(patient.Position + Vector3.up * PatientLookUpM);

            if (_mind.AidEffect == null)
            {
                if (_mind.AidStartedAt < 0f && !StartAid(patientMind, health))
                {
                    BotBehaviour.FinishAid(_mind, refused: true);
                }

                return;
            }

            var state = _mind.AidEffect.State;
            if (state == EFT.HealthSystem.EEffectState.Residued ||
                state == EFT.HealthSystem.EEffectState.Removed)
            {
                Overlay.HitFeed.PushPanel($"bot {_mind.Name} treated {patientMind.Name}");
                BotBehaviour.FinishAid(_mind, refused: false);
            }
        }

        /// <summary>Height over the patient's feet the medic looks at, m — a man on the ground.</summary>
        private const float PatientLookUpM = 0.3f;

        private bool StartAid(BotMind patientMind, EFT.HealthSystem.ActiveHealthController health)
        {
            var p = patientMind.LastInput;
            var need = BotThreat.AidNeed(p.HeavyBleeding, p.LightBleeding, p.InternalBleeding,
                p.Remedies, PlateClientConfig.HemostaticStopsInternal.Value);
            if (need == Remedy.None)
            {
                return false;
            }

            var items = new List<EFT.InventoryLogic.Meds>();
            var options = new List<MedOption>();
            BotMeds.Carried(_owner.GetPlayer, items, options);

            EFT.InventoryLogic.Meds item = null;
            var part = EBodyPart.Chest;
            if (need == Remedy.StopsHeavy || need == Remedy.StopsLight)
            {
                var heavy = need == Remedy.StopsHeavy;
                var bleed = heavy
                    ? (EFT.HealthSystem.IHealthEffect)health.FindExistingEffect<EFT.HealthSystem.IHeavyBleeding>()
                    : health.FindExistingEffect<EFT.HealthSystem.ILightBleeding>();
                if (bleed == null)
                {
                    return false;
                }

                part = bleed.BodyPart;
                var pick = BotMeds.Pick(heavy ? MedNeed.HeavyBleeding : MedNeed.LightBleeding, options);
                item = pick >= 0 ? items[pick] : null;
            }

            if (item == null)
            {
                // a hemostatic answers any bleeding; an injection goes in anywhere
                for (var i = 0; i < items.Count; i++)
                {
                    if (items[i] is EFT.InventoryLogic.Stimulator &&
                        (options[i].Does & Remedy.Hemostatic) != 0)
                    {
                        item = items[i];
                        part = EBodyPart.Chest;
                        break;
                    }
                }
            }

            if (item == null)
            {
                return false;
            }

            var effect = health.DoMedEffect(item, part);
            if (effect == null)
            {
                return false;
            }

            _mind.AidEffect = effect;
            _mind.AidStartedAt = Time.time;
            _mind.RemediesAt = -100f; // it is being spent
            Overlay.HitFeed.PushPanel($"bot {_mind.Name} treats {patientMind.Name}: " +
                                      $"{item.TemplateId} on {part}");
            return true;
        }

        // ---- cover ----

        /// <summary>
        /// A cover point for this plan, searched once and then kept: hidden from every place
        /// the bot knows danger is (the game's care positions plus where the shots came
        /// from), no closer to that than the configured distance, free and not spotted,
        /// within the radius. The game's own predicate decides "hidden" — the same one its
        /// grenade avoidance uses. A failed search is retried after a pause.
        /// </summary>
        private void SeekCover(SelfPlan plan, float radius, Vector3? extraThreat = null,
            float minThreatM = -1f)
        {
            var now = Time.time;
            if (_mind.CoverFor != plan)
            {
                _mind.CoverFor = plan;
                _mind.Cover = null;
                _mind.CoverSearchAt = -100f;
            }

            var cover = _mind.Cover;
            if (cover != null && (cover.IsSpotted || !cover.IsFreeById(_owner.Id)))
            {
                _mind.Cover = null;
            }

            if (_mind.Cover != null || now < _mind.CoverSearchAt)
            {
                return;
            }

            _mind.CoverSearchAt = now + CoverRetrySec;
            _mind.Cover = FindCover(radius, extraThreat,
                minThreatM >= 0f ? minThreatM : PlateClientConfig.CoverMinThreatDistanceM.Value);
            if (_mind.Cover != null)
            {
                _owner.Memory?.SetCoverPoints(_mind.Cover);
            }
        }

        private CustomNavigationPoint FindCover(float radius, Vector3? extraThreat, float minThreatM)
        {
            var center = _owner.Position;
            var threats = new List<Vector3>();
            try
            {
                threats.AddRange(_owner.Covers.CarePositions());
            }
            catch
            {
                // no group data yet
            }

            if (ThreatPosition(out var from))
            {
                threats.Add(from);
            }

            if (extraThreat.HasValue)
            {
                threats.Add(extraThreat.Value);
            }

            var minThreat = Sq(minThreatM);
            var maxDist = Sq(radius);
            var id = _owner.Id;
            return _owner.Covers.GetClosestPoint(center, point =>
            {
                if (!point.IsFreeById(id) || point.IsSpotted ||
                    (point.Position - center).sqrMagnitude > maxDist)
                {
                    return false;
                }

                return threats.Count == 0 ||
                       PointsSearchHelper.CanIHide(point.Position, point.WallDirection, threats,
                           minThreat, true, true);
            });
        }

        private bool InCover(CustomNavigationPoint cover)
        {
            if (_owner.Memory != null && _owner.Memory.IsInCover &&
                _owner.Memory.CurCustomCoverPoint == cover)
            {
                return true;
            }

            var reach = _owner.Settings?.FileSettings?.Move?.REACH_DIST ?? PlateClientConfig.ExfilReachM.Value;
            return (cover.Position - _owner.Position).sqrMagnitude <= reach * reach;
        }

        /// <summary>Where the danger is, best known first: the last hit's origin, the goal
        /// enemy's last seen place, the last enemy's, the shooter of the winding blow.</summary>
        private bool ThreatPosition(out Vector3 position)
        {
            var memory = _owner.Memory;
            if (memory != null && memory.LastDamageDataActive)
            {
                position = memory.LastDamageData.Postion;
                return true;
            }

            var enemy = memory?.GoalEnemy ?? memory?.LastEnemy;
            if (enemy != null)
            {
                position = enemy.EnemyLastPositionReal;
                return true;
            }

            if (_mind.WindedFromKnown)
            {
                position = _mind.WindedFrom;
                return true;
            }

            position = default;
            return false;
        }

        private bool EnemyInSight()
        {
            var enemy = _owner.Memory?.GoalEnemy;
            return enemy != null && enemy.IsVisible && enemy.CanShoot;
        }

        /// <summary>A splint carried, a fracture to put it on, nobody in sight.</summary>
        private bool SplintNow()
        {
            return (_mind.Remedies & Remedy.Splint) != 0 && !EnemyInSight() &&
                   _owner.GetPlayer?.ActiveHealthController?.FindExistingEffect<EFT.HealthSystem.IFracture>() != null;
        }

        private static float Sq(float x) => x * x;
    }
}
