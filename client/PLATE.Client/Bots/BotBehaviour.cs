using System;
using System.Collections.Generic;
using System.Globalization;
using EFT;
using EFT.HealthSystem;
using PLATE.Client.Blood;
using PLATE.Client.Overlay;
using UnityEngine;

namespace PLATE.Client.Bots
{
    /// <summary>
    /// What the self-preservation layer remembers about one bot between frames: what it has
    /// understood, the plan it is on, and the working state of that plan (the cover it chose,
    /// the exit it heads for, the daze it is in). Owned by <see cref="BotBehaviour"/>.
    /// </summary>
    internal sealed class BotMind
    {
        public BotOwner Owner;
        public string Id;
        public string Name;
        public SelfPreservationLayer Layer;

        public Awareness Aware = Awareness.Fresh;
        public bool TiredRolled;
        public bool TiredWon;

        public SelfPlan Plan;
        public float PlanSince;
        public ThreatLevel Level;
        public float TimeToDeath = float.PositiveInfinity;
        public float NextThink;
        public string LastWhy;

        // winded / dazed (from WindedSystem)
        public float WindedSeverity;
        public float WindedUntil;
        public Vector3 WindedFrom;
        public bool WindedFromKnown;
        public float DazedUntil;
        public Player DazedAttacker;
        public Vector3 DazedAnchor;
        public bool DazedHasAnchor;

        // what it carries (re-read every few seconds)
        public Remedy Remedies;
        public float RemediesAt = -100f;

        /// <summary>A stimulant the game's stimulant code would not inject (absent, refused):
        /// the hemostatic plan is off the table until then.</summary>
        public float StimBlockedUntil;

        public float StimTriedAt = -100f;
        public int StimTries;

        // the exit (re-searched every few seconds while it matters)
        public ExfilTarget Exfil;
        public bool HasExfil;
        public float ExfilAt = -100f;
        public float ArrivedAt = -1f;
        public float FightUntil;
        public float FightCooldownUntil;

        // cover, for whichever plan wants it
        public CustomNavigationPoint Cover;
        public float CoverSearchAt = -100f;
        public SelfPlan CoverFor;

        // fire from nowhere
        public float UnderFireAt = -100f;
        public float NextSuppressAt;
        public bool Suppressing;

        // talk, once per state
        public bool SaidHelp;
        public bool SaidNearDeath;

        // the grenade
        public int GrenadesAtTired = -1;
        public float TiredSince;

        public bool Left;

        /// <summary>What the bot read at its last think — what a medic reads about it.</summary>
        public ThreatInput LastInput;

        // fear
        public float Fear;
        public float FearAt = -1f;
        public float LastHitSeen;
        public int NearMisses;
        public bool HearsBullets;
        public float Temper = -1f;
        public float PanicUntil;
        public float PanicCooldownUntil;
        public bool Withdrawing;

        // comrades: last place each living one was seen, and the last one to fall
        public readonly Dictionary<string, Vector3> Comrades = new Dictionary<string, Vector3>();
        public float FallenAt = -100f;
        public Vector3 FallenPos;

        // the medic's job
        public string PatientId;
        public float MedicSince;
        public IHealthEffect AidEffect;
        public float AidStartedAt = -1f;
        public readonly Dictionary<string, float> PatientsRefusedUntil = new Dictionary<string, float>();

        public float HelpAskedAt = -100f;
    }

    /// <summary>
    /// The self-preservation module's state and its sensor (docs/MODEL.md, "Wounded bot
    /// behaviour"): one <see cref="BotMind"/> per bot, re-decided a few times a second from
    /// what the blood system, the cripple system and the bot's own memory know about it. The
    /// decision is <see cref="BotThreat"/>'s; carrying it out is <see cref="SelfPreservationLayer"/>'s.
    /// </summary>
    internal static class BotBehaviour
    {
        private static readonly Dictionary<string, BotMind> Minds =
            new Dictionary<string, BotMind>();

        /// <summary>How often a bot's plan is re-decided, s — a wound changes over seconds, and
        /// twenty bots re-reading their inventory every frame is not free.</summary>
        private const float ThinkSec = 0.25f;

        /// <summary>How often what a bot carries is re-read, s.</summary>
        private const float RemedySec = 2f;

        /// <summary>How often the nearest exit is re-searched while the bot may need it, s.</summary>
        private const float ExfilSec = 10f;

        private static readonly Dictionary<SelfPlan, int> Entered = new Dictionary<SelfPlan, int>();
        private static int _left;

        public static BotMind MindOf(BotOwner owner)
        {
            var id = owner?.ProfileId;
            if (id == null)
            {
                return null;
            }

            if (!Minds.TryGetValue(id, out var mind))
            {
                mind = new BotMind
                {
                    Owner = owner,
                    Id = id,
                    Name = OverlayHud.NameOf(owner.GetPlayer),
                };
                Minds[id] = mind;
            }

            mind.Owner = owner;
            return mind;
        }

        private static BotMind Find(BotOwner owner)
        {
            var id = owner?.ProfileId;
            return id != null && Minds.TryGetValue(id, out var mind) && mind.Owner == owner
                ? mind
                : null;
        }

        /// <summary>Whether the layer acts for this bot right now: alive, of an eligible role
        /// (checked when the layer was put in), and its side switched on.</summary>
        public static bool Applies(BotOwner owner)
        {
            var player = owner?.GetPlayer;
            if (player == null || player.HealthController == null || !player.HealthController.IsAlive)
            {
                return false;
            }

            return PlateBloodManager.CategoryOn(player, false,
                PlateClientConfig.SelfPreservationPmc.Value,
                PlateClientConfig.SelfPreservationScav.Value);
        }

        /// <summary>Whether this bot's medicine is chosen by need (the first-aid patches).</summary>
        public static bool ChoosesMedicine(BotOwner owner)
        {
            return owner != null && BotThreat.IsEligibleRole(owner.Profile?.Info?.Settings?.Role.ToString()) &&
                   Applies(owner);
        }

        public static void RaidEnd()
        {
            if (Minds.Count > 0 || _left > 0)
            {
                var parts = new List<string>();
                foreach (var kv in Entered)
                {
                    parts.Add($"{kv.Key} {kv.Value}");
                }

                HitFeed.LogEvent($"bot behaviour: {Minds.Count} bots, plans entered: " +
                                 $"{(parts.Count > 0 ? string.Join(", ", parts) : "none")}, " +
                                 $"left the raid: {_left}");
            }

            Minds.Clear();
            Entered.Clear();
            Patients.Clear();
            _left = 0;
        }

        // ---- inputs from elsewhere in the mod ----

        /// <summary>
        /// A torso blow from WindedSystem. Remembers it for the layer, and at full severity
        /// starts the daze: the bot falls back from the shooter and, if its own vision had the
        /// shooter at that moment, fires blindly at a point drawn once on a circle round where
        /// they stood. True when a daze started.
        /// </summary>
        public static bool OnWinded(Player victim, Player attacker, float severity, float lockSec)
        {
            var owner = victim?.AIData?.BotOwner;
            if (!PlateClientConfig.BotBehaviourEnabled.Value || owner == null || !Applies(owner))
            {
                return false;
            }

            var mind = MindOf(owner);
            if (mind == null)
            {
                return false;
            }

            var now = Time.time;
            mind.WindedSeverity = Mathf.Max(severity, now < mind.WindedUntil ? mind.WindedSeverity : 0f);
            mind.WindedUntil = Mathf.Max(mind.WindedUntil, now + lockSec);
            if (attacker != null)
            {
                mind.WindedFrom = attacker.Position;
                mind.WindedFromKnown = true;
            }

            if (!PlateClientConfig.ScenarioDazed.Value || severity < 1f || attacker == null)
            {
                return false;
            }

            var seconds = PlateClientConfig.DazedSec.Value;
            if (seconds <= 0f)
            {
                return false;
            }

            mind.DazedUntil = now + seconds;
            mind.DazedAttacker = attacker;
            mind.DazedHasAnchor = Sees(owner, attacker);
            if (mind.DazedHasAnchor)
            {
                var angle = UnityEngine.Random.value * 2f * Mathf.PI;
                var torso = attacker.Position + Vector3.up * TorsoUpM;
                mind.DazedAnchor = torso + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) *
                    PlateClientConfig.DazedAimRadiusM.Value;
            }

            mind.NextThink = 0f; // a daze takes the body this frame, not at the next think
            return true;
        }

        /// <summary>Chest height of a standing man over his feet, m — the daze's circle is
        /// drawn round the torso, not the floor.</summary>
        internal const float TorsoUpM = 1.2f;

        private static bool Sees(BotOwner owner, Player attacker)
        {
            try
            {
                var infos = owner.EnemiesController?.EnemyInfos;
                return infos != null && infos.TryGetValue(attacker, out var info) &&
                       info != null && info.IsVisible;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>Whether the layer, being the bot's current layer, keeps it on the ground
        /// (the GetUp patch). Never while another layer has the brain — a grenade at the
        /// bot's feet must still be run from.</summary>
        public static bool HoldsProne(BotOwner owner)
        {
            var mind = Find(owner);
            if (mind?.Layer == null || !mind.Layer.IsCurrent)
            {
                return false;
            }

            return mind.Plan == SelfPlan.ProneAndHeal || mind.Plan == SelfPlan.LastStand ||
                   mind.Plan == SelfPlan.AwaitMedic || mind.Plan == SelfPlan.Panic ||
                   mind.Plan == SelfPlan.Sniper ||
                   (mind.Plan == SelfPlan.WindedCover && mind.Layer.WindedDown);
        }

        /// <summary>Whether the layer has this bot treating a wound (the hit-cancel patch).</summary>
        public static bool Treating(BotOwner owner)
        {
            var mind = Find(owner);
            if (mind?.Layer == null || !mind.Layer.IsCurrent)
            {
                return false;
            }

            return mind.Plan == SelfPlan.ProneAndHeal || mind.Plan == SelfPlan.HideAndHeal ||
                   mind.Plan == SelfPlan.HemostaticFirst || mind.Plan == SelfPlan.LimpingHolds;
        }

        // ---- the decision ----

        /// <summary>
        /// The bot's plan now: re-decided every <see cref="ThinkSec"/>, the last answer in
        /// between. Called by the layer's activity check, which the brain asks every frame
        /// while no higher layer has it.
        /// </summary>
        public static SelfPlan Think(BotMind mind)
        {
            var now = Time.time;
            if (now < mind.NextThink)
            {
                return mind.Plan;
            }

            mind.NextThink = now + ThinkSec;
            var owner = mind.Owner;
            if (mind.Left || !Applies(owner))
            {
                SetPlan(mind, SelfPlan.None, ThreatLevel.None, float.PositiveInfinity, "off");
                return mind.Plan;
            }

            SelfPlan plan;
            ThreatLevel level;
            float ttd;
            ThreatInput input;
            var tuning = Tuning();
            var switches = Switches();
            try
            {
                input = Read(mind, tuning, now);
                plan = BotThreat.Decide(input, tuning, switches, mind.TiredWon, out level, out ttd);

                // the once-a-raid roll is made at the first last stand, and re-asked at once
                if (plan == SelfPlan.LastStand && !mind.TiredRolled)
                {
                    mind.TiredRolled = true;
                    mind.TiredWon = UnityEngine.Random.value < PlateClientConfig.TiredOfThisChance.Value;
                    if (mind.TiredWon)
                    {
                        plan = BotThreat.Decide(input, tuning, switches, true, out level, out ttd);
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[PLATE] Bot behaviour: {mind.Name} not decided: {ex.Message}");
                SetPlan(mind, SelfPlan.None, ThreatLevel.None, float.PositiveInfinity, "error");
                return mind.Plan;
            }

            mind.LastInput = input;
            mind.Withdrawing = plan == SelfPlan.Withdraw;
            if (plan == SelfPlan.Medic)
            {
                Claim(mind, now);
            }
            else
            {
                Release(mind);
            }

            var why = Why(input, level, ttd);
            SetPlan(mind, plan, level, ttd, why);
            Talk(mind, level);
            AskCoverFire(mind, now);
            return mind.Plan;
        }

        // ---- the medic ----

        /// <summary>Patient id → the medic who took him, and when.</summary>
        private static readonly Dictionary<string, (string Medic, float At)> Patients =
            new Dictionary<string, (string, float)>();

        /// <summary>Whether a comrade has taken this bot as his patient (and has not given up).</summary>
        private static bool HasMedic(string patientId, float now)
        {
            return Patients.TryGetValue(patientId, out var claim) &&
                   now - claim.At < PlateClientConfig.MedicGiveUpSec.Value &&
                   Minds.TryGetValue(claim.Medic, out var medic) && medic.Plan == SelfPlan.Medic &&
                   medic.PatientId == patientId && !medic.Left && Alive(medic.Owner);
        }

        private static void Claim(BotMind medic, float now)
        {
            if (medic.PatientId == null)
            {
                return;
            }

            if (!Patients.TryGetValue(medic.PatientId, out var claim) || claim.Medic != medic.Id)
            {
                Patients[medic.PatientId] = (medic.Id, now);
                medic.MedicSince = now;
                medic.AidEffect = null;
                medic.AidStartedAt = -1f;
            }
        }

        private static void Release(BotMind medic)
        {
            if (medic.PatientId != null && Patients.TryGetValue(medic.PatientId, out var claim) &&
                claim.Medic == medic.Id)
            {
                Patients.Remove(medic.PatientId);
            }

            medic.PatientId = null;
            medic.AidEffect = null;
            medic.AidStartedAt = -1f;
        }

        /// <summary>The medic is done with this patient (treated, or could not be): free him
        /// and do not take him again for a while.</summary>
        public static void FinishAid(BotMind medic, bool refused)
        {
            if (medic.PatientId != null && refused)
            {
                medic.PatientsRefusedUntil[medic.PatientId] =
                    Time.time + PlateClientConfig.MedicGiveUpSec.Value;
            }

            Release(medic);
            medic.NextThink = 0f;
        }

        public static BotMind MindById(string id)
        {
            return id != null && Minds.TryGetValue(id, out var mind) ? mind : null;
        }

        private static bool Alive(BotOwner owner)
        {
            var health = owner?.GetPlayer?.HealthController;
            return health != null && health.IsAlive;
        }

        /// <summary>
        /// A comrade this bot can treat: of its group, in reach, alive, bleeding with nothing of
        /// his own that stops it, not already some other medic's, nobody hostile in sight close
        /// to either of them, and this bot carrying what answers. Sets the candidate on the
        /// mind; the claim follows only if the decision takes it.
        /// </summary>
        private static bool FindPatient(BotMind mind, BotOwner owner, in ThreatInput self, float now)
        {
            var clear = PlateClientConfig.MedicEnemyClearM.Value;
            if (self.EnemyVisible && self.EnemyDistanceM < clear)
            {
                return false;
            }

            if (mind.PatientId != null && now - mind.MedicSince < PlateClientConfig.MedicGiveUpSec.Value &&
                Patients.TryGetValue(mind.PatientId, out var held) && held.Medic == mind.Id)
            {
                return true; // keep the patient he has
            }

            var members = owner.BotsGroup?._members;
            if (members == null)
            {
                return false;
            }

            var reach = PlateClientConfig.MedicRadiusM.Value;
            var reachInside = PlateClientConfig.HemostaticStopsInternal.Value;
            string best = null;
            var bestDist = float.MaxValue;
            foreach (var member in members)
            {
                if (member == null || member == owner || !Alive(member))
                {
                    continue;
                }

                var patient = MindById(member.ProfileId);
                if (patient == null || patient.Left ||
                    (mind.PatientsRefusedUntil.TryGetValue(patient.Id, out var until) && now < until))
                {
                    continue;
                }

                if (Patients.TryGetValue(patient.Id, out var claim) && claim.Medic != mind.Id &&
                    HasMedic(patient.Id, now))
                {
                    continue;
                }

                var p = patient.LastInput;
                if (p.EnemyVisible && p.EnemyDistanceM < clear)
                {
                    continue;
                }

                var need = BotThreat.AidNeed(p.HeavyBleeding, p.LightBleeding, p.InternalBleeding,
                    p.Remedies, reachInside);
                if (!BotThreat.Answers(need, self.Remedies))
                {
                    continue;
                }

                var dist = (member.Position - owner.Position).sqrMagnitude;
                if (dist <= reach * reach && dist < bestDist)
                {
                    bestDist = dist;
                    best = patient.Id;
                }
            }

            mind.PatientId = best;
            return best != null;
        }

        // ---- comrades and fear ----

        /// <summary>
        /// Who of the group died since the last look, and where. A comrade gone from the group
        /// is dead unless he left the raid through an exit.
        /// </summary>
        private static int TrackComrades(BotMind mind, BotOwner owner, float now)
        {
            var members = owner.BotsGroup?._members;
            var fallen = 0;
            var seen = new HashSet<string>();
            if (members != null)
            {
                foreach (var member in members)
                {
                    if (member == null || member == owner || member.ProfileId == null)
                    {
                        continue;
                    }

                    seen.Add(member.ProfileId);
                    if (Alive(member))
                    {
                        mind.Comrades[member.ProfileId] = member.Position;
                    }
                    else if (mind.Comrades.TryGetValue(member.ProfileId, out var at))
                    {
                        mind.Comrades.Remove(member.ProfileId);
                        fallen++;
                        mind.FallenAt = now;
                        mind.FallenPos = at;
                    }
                }
            }

            List<string> gone = null;
            foreach (var kv in mind.Comrades)
            {
                if (!seen.Contains(kv.Key))
                {
                    (gone ??= new List<string>()).Add(kv.Key);
                }
            }

            if (gone != null)
            {
                foreach (var id in gone)
                {
                    var at = mind.Comrades[id];
                    mind.Comrades.Remove(id);
                    if (MindById(id)?.Left == true)
                    {
                        continue;
                    }

                    fallen++;
                    mind.FallenAt = now;
                    mind.FallenPos = at;
                }
            }

            return fallen;
        }

        private static FearTuning FearTuning() => new FearTuning
        {
            DecaySec = PlateClientConfig.FearDecaySec.Value,
            PerHit = PlateClientConfig.FearPerHit.Value,
            PerNearMiss = PlateClientConfig.FearPerNearMiss.Value,
            PerFallen = PlateClientConfig.FearPerFallen.Value,
            PerTier = PlateClientConfig.FearPerTier.Value,
            OutnumberedFloor = PlateClientConfig.FearOutnumbered.Value,
        };

        /// <summary>The bot's temper: its side's multiplier, and SAIN's personality if SAIN
        /// runs it. Read once.</summary>
        private static float Temper(BotMind mind)
        {
            if (mind.Temper >= 0f)
            {
                return mind.Temper;
            }

            var player = mind.Owner.GetPlayer;
            var temper = PlateBloodManager.CategoryValue(player, 1f,
                PlateClientConfig.FearTemperPmc.Value, PlateClientConfig.FearTemperScav.Value);
            switch (SainGate.Personality(mind.Owner))
            {
                case "Rat":
                case "Timmy":
                case "Coward":
                    temper *= PlateClientConfig.FearTemperTimid.Value;
                    break;
                case "GigaChad":
                case "Chad":
                case "Wreckless":
                    temper *= PlateClientConfig.FearTemperBold.Value;
                    break;
            }

            mind.Temper = temper;
            return temper;
        }

        /// <summary>Whether the enemies the group saw recently outnumber its living members.</summary>
        private static bool Outnumbered(BotOwner owner, float now)
        {
            var group = owner.BotsGroup;
            if (group == null)
            {
                return false;
            }

            var recent = PlateClientConfig.EnemySeenRecentSec.Value;
            var enemies = 0;
            foreach (var info in group.Enemies.Values)
            {
                if (info != null && info.IsHaveSeen && now - info.EnemyLastSeenTimeReal < recent)
                {
                    enemies++;
                }
            }

            var alive = 0;
            foreach (var member in group._members)
            {
                if (Alive(member))
                {
                    alive++;
                }
            }

            return enemies > Math.Max(1, alive);
        }

        private static void UpdateFear(BotMind mind, BotOwner owner, int fallen, int tier,
            ref ThreatInput input, float now)
        {
            if (!PlateClientConfig.ScenarioFear.Value)
            {
                mind.Fear = 0f;
                mind.NearMisses = 0;
                input.Fear = 0f;
                return;
            }

            var memory = owner.Memory;
            if (!mind.HearsBullets && memory != null)
            {
                mind.HearsBullets = true;
                memory.OnBulletNear += (bot, source) => mind.NearMisses++;
            }

            var t = FearTuning();
            mind.Fear = BotThreat.DecayFear(mind.Fear, mind.FearAt < 0f ? 0f : now - mind.FearAt, t.DecaySec);
            mind.FearAt = now;

            var hits = 0;
            if (memory != null && memory.LastTimeHit > mind.LastHitSeen)
            {
                mind.LastHitSeen = memory.LastTimeHit;
                hits = 1;
            }

            mind.Fear = BotThreat.AddFear(mind.Fear, hits, mind.NearMisses, fallen, Temper(mind), t);
            mind.NearMisses = 0;
            input.Fear = BotThreat.EffectiveFear(mind.Fear, tier, Outnumbered(owner, now), t);

            if (PlateClientConfig.ScenarioPanic.Value && input.Fear >= PlateClientConfig.FearPanic.Value &&
                now >= mind.PanicCooldownUntil)
            {
                mind.PanicUntil = now + PlateClientConfig.PanicSec.Value;
                mind.PanicCooldownUntil = now + PlateClientConfig.PanicCooldownSec.Value;
            }
        }

        /// <summary>
        /// A wounded bot in cover or on the ground asks its group for cover fire — the game's
        /// own request (a comrade answers with suppressive fire through its request layer,
        /// which SAIN leaves in place). The game refuses it unless the asker is in cover or
        /// down and has an enemy; that is its rule and it stands.
        /// </summary>
        private static void AskCoverFire(BotMind mind, float now)
        {
            if (mind.Plan != SelfPlan.ProneAndHeal && mind.Plan != SelfPlan.HideAndHeal &&
                mind.Plan != SelfPlan.LastStand && mind.Plan != SelfPlan.AwaitMedic)
            {
                return;
            }

            var owner = mind.Owner;
            var enemy = owner.Memory?.GoalEnemy;
            if (enemy == null || now - mind.HelpAskedAt < PlateClientConfig.HelpRequestSec.Value)
            {
                return;
            }

            mind.HelpAskedAt = now;
            try
            {
                owner.BotsGroup?.RequestsController?.TryActivateSuppressionRequest(owner.GetPlayer, enemy);
            }
            catch
            {
                // a request is a courtesy
            }
        }

        private static void SetPlan(BotMind mind, SelfPlan plan, ThreatLevel level, float ttd,
            string why)
        {
            mind.Level = level;
            mind.TimeToDeath = ttd;
            if (plan == mind.Plan)
            {
                return;
            }

            HitFeed.PushPanel($"bot {mind.Name}: {mind.Plan} -> {plan} ({why})");

            // the working state belongs to the plan it was made for: an exit reached, a fight
            // on the way, a burst under way mean nothing to the next one
            mind.ArrivedAt = -1f;
            mind.FightUntil = 0f;
            mind.FightCooldownUntil = 0f;
            mind.Suppressing = false;
            mind.StimTries = 0;
            if (plan != SelfPlan.TiredOfThis)
            {
                mind.GrenadesAtTired = -1;
            }

            mind.Plan = plan;
            mind.PlanSince = Time.time;
            mind.LastWhy = why;
            if (plan != SelfPlan.None)
            {
                Entered[plan] = Entered.TryGetValue(plan, out var n) ? n + 1 : 1;
            }
        }

        private static string Why(in ThreatInput i, ThreatLevel level, float ttd)
        {
            var c = CultureInfo.InvariantCulture;
            return string.Format(c,
                "threat={0} ttd={1} drain={2:0.0}ml/s{3}{4}{5} remedies={6} run={7} move={8}" +
                "{9}{10}{11}{12}{13}",
                level, float.IsInfinity(ttd) ? "inf" : ttd.ToString("0", c), i.DrainMlSec,
                i.HeavyBleeding ? " heavy" : "", i.LightBleeding ? " light" : "",
                i.InternalBleeding ? " internal" : "", i.Remedies, i.CanRun, i.CanMove,
                i.Aware ? "" : " unaware",
                i.WindedSeverity > 0f ? string.Format(c, " winded={0:0.00}", i.WindedSeverity) : "",
                i.EnemyVisible ? string.Format(c, " enemy={0:0}m", i.EnemyDistanceM) : "",
                i.ExfilPathM >= 0f ? string.Format(c, " exit={0:0}m", i.ExfilPathM) : "",
                i.Fear > 0f ? string.Format(c, " fear={0:0.00}", i.Fear) : "");
        }

        /// <summary>A wounded man says so — once per state, through the game's own voice.</summary>
        private static void Talk(BotMind mind, ThreatLevel level)
        {
            var talk = mind.Owner?.BotTalk;
            if (talk == null || mind.Plan == SelfPlan.None)
            {
                return;
            }

            try
            {
                if (level >= ThreatLevel.LifeThreatening && !mind.SaidHelp)
                {
                    mind.SaidHelp = true;
                    talk.Say(EPhraseTrigger.NeedHelp);
                }
                else if (level == ThreatLevel.Imminent && !mind.SaidNearDeath)
                {
                    mind.SaidNearDeath = true;
                    talk.Say(EPhraseTrigger.HurtNearDeath);
                }
            }
            catch
            {
                // a phrase is decoration
            }
        }

        private static ThreatTuning Tuning() => new ThreatTuning
        {
            // what a bot counts down to: the circulation's collapse, not the backstop
            DeathFraction = PlateBloodManager.OutShare(),
            NoticeMlSec = PlateClientConfig.BleedNoticeMlSec.Value,
            LethalHorizonSec = PlateClientConfig.LethalHorizonSec.Value,
            ProneHorizonSec = PlateClientConfig.ProneHorizonSec.Value,
            StimHorizonSec = PlateClientConfig.StimHorizonSec.Value,
            FightBackDistanceM = PlateClientConfig.FightBackDistanceM.Value,
            WalkSpeedMps = PlateClientConfig.WalkSpeedMps.Value,
            SprintSpeedMps = PlateClientConfig.SprintSpeedMps.Value,
            WindedCrouchSeverity = PlateClientConfig.WindedCrouchSeverity.Value,
            TiredDistanceM = PlateClientConfig.TiredOfThisDistanceM.Value,
            HemostaticReachesInternal = PlateClientConfig.HemostaticStopsInternal.Value,
            CautiousFear = PlateClientConfig.FearCautious.Value,
            WithdrawFear = PlateClientConfig.FearWithdraw.Value,
        };

        private static ScenarioSwitches Switches() => new ScenarioSwitches
        {
            HemostaticFirst = PlateClientConfig.ScenarioHemostaticFirst.Value,
            HideAndHeal = PlateClientConfig.ScenarioHideAndHeal.Value,
            ProneAndHeal = PlateClientConfig.ScenarioProneAndHeal.Value,
            RunToExfil = PlateClientConfig.ScenarioRunToExfil.Value,
            LastStand = PlateClientConfig.ScenarioLastStand.Value,
            TiredOfThis = PlateClientConfig.ScenarioTiredOfThis.Value,
            WindedCover = PlateClientConfig.ScenarioWindedCover.Value,
            Dazed = PlateClientConfig.ScenarioDazed.Value,
            LimpingHolds = PlateClientConfig.ScenarioLimpingHolds.Value,
            Suppressed = PlateClientConfig.ScenarioSuppressed.Value,
            Medic = PlateClientConfig.ScenarioMedic.Value,
            Sniper = PlateClientConfig.ScenarioSniper.Value,
            LeaveFallen = PlateClientConfig.ScenarioLeaveFallen.Value,
            Cautious = PlateClientConfig.ScenarioFear.Value,
            Withdraw = PlateClientConfig.ScenarioFear.Value && PlateClientConfig.ScenarioWithdraw.Value,
            Panic = PlateClientConfig.ScenarioFear.Value && PlateClientConfig.ScenarioPanic.Value,
        };

        /// <summary>The sensor: everything <see cref="BotThreat.Decide"/> reads, from the
        /// systems that already know it.</summary>
        private static ThreatInput Read(BotMind mind, in ThreatTuning tuning, float now)
        {
            var owner = mind.Owner;
            var player = owner.GetPlayer;
            var ahc = player.ActiveHealthController;
            var blood = PlateBloodManager.Get(player.ProfileId);

            var input = new ThreatInput { ExfilPathM = -1f };
            if (blood != null && !blood.Dead)
            {
                input.VolumeMl = blood.Cur;
                input.MaxMl = blood.Max;
                input.DrainMlSec = blood.DrainMlSec;
                input.InternalBleeding = blood.InternalBleeds.Count > 0 &&
                                         PlateBloodManager.InternalAllowed(player);
            }

            if (ahc != null)
            {
                var heavy = ahc.FindExistingEffect<IHeavyBleeding>();
                input.HeavyBleeding = heavy != null;
                input.LightBleeding = ahc.FindExistingEffect<ILightBleeding>() != null;
                input.Fracture = ahc.FindExistingEffect<IFracture>() != null;
                input.ArteryOpen = heavy != null && blood != null &&
                                   blood.ArteryOpenedAt.ContainsKey(heavy.BodyPart);
                input.HemostaticActive = ahc.HasBloodLossBlockers();
            }

            if (now - mind.RemediesAt >= RemedySec)
            {
                mind.RemediesAt = now;
                mind.Remedies = BotMeds.Carried(player);
            }

            input.Remedies = mind.Remedies;
            if (now < mind.StimBlockedUntil)
            {
                input.Remedies &= ~(Remedy.Hemostatic | Remedy.HealthStim);
            }

            var paralysed = CrippleSystem.IsParalysed(owner);
            var grounded = CrippleSystem.IsGrounded(owner);
            var legs = blood == null || !(blood.HasBrokenLeg || blood.Crippled || blood.TierMobilityBanned);
            input.CanMove = !paralysed && !grounded;
            input.CanRun = input.CanMove && legs;

            input.WindedSeverity = now < mind.WindedUntil ? mind.WindedSeverity : 0f;
            input.Dazed = now < mind.DazedUntil;

            var memory = owner.Memory;
            var enemy = memory?.GoalEnemy;
            if (memory != null && memory.IsUnderFire)
            {
                mind.UnderFireAt = now;
            }

            input.UnderFire = now - mind.UnderFireAt < PlateClientConfig.SuppressQuietSec.Value;
            input.InFight = enemy != null || input.UnderFire;
            input.EnemyVisible = enemy != null && enemy.IsVisible;
            input.EnemyDistanceM = enemy != null ? enemy.Distance : float.PositiveInfinity;
            input.HasGrenade = owner.WeaponManager?.Grenades != null &&
                               owner.WeaponManager.Grenades.HaveGrenade;

            var bleeding = BotThreat.Bleeds(input, tuning);
            input.Aware = BotThreat.UpdateAwareness(ref mind.Aware, bleeding, blood?.Tier ?? 0,
                now, UnityEngine.Random.Range(PlateClientConfig.AwareMinSec.Value,
                    Mathf.Max(PlateClientConfig.AwareMinSec.Value, PlateClientConfig.AwareMaxSec.Value)));

            // the exit matters only to a bleeding with nothing that stops it; the search
            // walks the navmesh, so it is done only then and not often
            if (bleeding && !BotThreat.CanStopExternal(input) && PlateClientConfig.ScenarioRunToExfil.Value)
            {
                if (now - mind.ExfilAt >= ExfilSec)
                {
                    mind.ExfilAt = now;
                    mind.HasExfil = ExfilRoute.TryNearest(owner, out mind.Exfil);
                }

                if (mind.HasExfil)
                {
                    input.ExfilPathM = mind.Exfil.PathM;
                }
            }

            // the group: who fell, and what that and everything else does to fear
            var fallen = TrackComrades(mind, owner, now);
            UpdateFear(mind, owner, fallen, blood?.Tier ?? 0, ref input, now);
            input.Panicking = now < mind.PanicUntil;
            input.WasWithdrawing = mind.Withdrawing;

            // fire from nowhere: no enemy remembered, no hit that says where from
            input.UnseenFire = input.UnderFire && enemy == null && memory?.LastEnemy == null &&
                               !(memory?.LastDamageDataActive ?? false);

            var fallenRadius = PlateClientConfig.FallenRadiusM.Value;
            input.FallenNearby = now - mind.FallenAt < PlateClientConfig.FallenRecentSec.Value &&
                                 (owner.Position - mind.FallenPos).sqrMagnitude < fallenRadius * fallenRadius;

            input.MedicComing = PlateClientConfig.ScenarioMedic.Value && HasMedic(mind.Id, now);
            input.CanAidComrade = PlateClientConfig.ScenarioMedic.Value && !bleeding &&
                                  FindPatient(mind, owner, input, now);

            return input;
        }

        /// <summary>
        /// A blow on a plate that held, past the configured point of the BABT band: the bot
        /// ducks out of the line of fire as a winded one does, whatever its stamina did
        /// (BOT-SELF-PRESERVATION §6.9). Rides the winded plan's state.
        /// </summary>
        public static void OnBlunt(Player victim, float bandPosition)
        {
            var owner = victim?.AIData?.BotOwner;
            if (!PlateClientConfig.BotBehaviourEnabled.Value || !PlateClientConfig.ScenarioBluntReflex.Value ||
                owner == null || bandPosition < PlateClientConfig.BluntReflexSeverity.Value || !Applies(owner))
            {
                return;
            }

            var mind = MindOf(owner);
            if (mind == null)
            {
                return;
            }

            var now = Time.time;
            var duck = Mathf.Max(bandPosition, PlateClientConfig.WindedCrouchSeverity.Value);
            mind.WindedSeverity = Mathf.Max(now < mind.WindedUntil ? mind.WindedSeverity : 0f, duck);
            mind.WindedUntil = Mathf.Max(mind.WindedUntil, now + PlateClientConfig.BluntReflexSec.Value);
            mind.NextThink = 0f;
        }

        /// <summary>The bot reached its exit and waited it out: it leaves the raid, as the
        /// game's own bots leave (despawned, not killed).</summary>
        public static void Leave(BotMind mind)
        {
            if (mind.Left)
            {
                return;
            }

            mind.Left = true;
            _left++;
            HitFeed.PushPanel($"bot {mind.Name} left the raid at {mind.Exfil.Name} " +
                              $"(threat {mind.Level}, ttd " +
                              $"{(float.IsInfinity(mind.TimeToDeath) ? "inf" : mind.TimeToDeath.ToString("0", CultureInfo.InvariantCulture))} s)");
            try
            {
                mind.Owner.LeaveData.RemoveFromMap();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[PLATE] Bot behaviour: {mind.Name} could not leave: {ex.Message}");
            }
        }
    }
}
