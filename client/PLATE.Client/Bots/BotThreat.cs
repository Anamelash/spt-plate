using System;

namespace PLATE.Client.Bots
{
    /// <summary>How badly a bot is bleeding, by the time it has left.</summary>
    internal enum ThreatLevel
    {
        None,

        /// <summary>Losing blood, with time to spare.</summary>
        Bleeding,

        /// <summary>An opened artery, a bleed inside, or less than the lethal horizon left.</summary>
        LifeThreatening,

        /// <summary>Less than the prone horizon left: no time to go anywhere.</summary>
        Imminent,
    }

    /// <summary>
    /// What the bot's self-preservation layer does. One plan at a time, chosen by
    /// <see cref="BotThreat.Decide"/>; <see cref="None"/> hands the bot back to its own AI.
    /// </summary>
    internal enum SelfPlan
    {
        None,

        /// <summary>Winded to full severity: fall back from the shooter and fire blindly at
        /// where they were.</summary>
        Dazed,

        /// <summary>Bleeding out with nothing that stops it and nowhere to go: down, calling
        /// for help, fighting from the ground.</summary>
        LastStand,

        /// <summary>A last stand that ends with the pin out.</summary>
        TiredOfThis,

        /// <summary>Inject the hemostatic now, wherever the bot stands.</summary>
        HemostaticFirst,

        /// <summary>No time to move, or no legs to move on: lie down and treat the wound.</summary>
        ProneAndHeal,

        /// <summary>Time to spare: get into cover away from the threat, treat the wound there.</summary>
        HideAndHeal,

        /// <summary>Nothing stops the bleeding: leave the raid through the nearest exit
        /// reachable in time.</summary>
        RunToExfil,

        /// <summary>The breath knocked out: down into a crouch, out of the line of fire.</summary>
        WindedCover,

        /// <summary>A broken or wrecked leg in a fight: hold from cover, no rushing.</summary>
        LimpingHolds,

        /// <summary>Shot at by someone unseen: cover, then fire back at where it came from.</summary>
        Suppressed,

        /// <summary>Bleeding with nothing to stop it, and a comrade on the way with
        /// something that does: down, waiting for him.</summary>
        AwaitMedic,

        /// <summary>A comrade bleeds with nothing to stop it and this bot carries what
        /// does: go to him and treat him with it.</summary>
        Medic,

        /// <summary>Fear past the panic threshold: flat on the ground for a few seconds.</summary>
        Panic,

        /// <summary>Fire from nowhere — no enemy known, no origin to the shots: down at
        /// once, then crawl to cover without standing.</summary>
        Sniper,

        /// <summary>A comrade just died close by: away from where he fell — whoever
        /// killed him is still looking at that spot.</summary>
        LeaveFallen,

        /// <summary>Fear past the withdraw threshold in a fight: fall back to cover well
        /// away from the enemy.</summary>
        Withdraw,

        /// <summary>Afraid, in a fight, enemy not in sight: hold from cover instead of
        /// going looking for him.</summary>
        Cautious,
    }

    /// <summary>What a bot carries that can do something about its state, by what it does —
    /// not by what the item is called (docs/MODEL.md, "Wounded bot behaviour").</summary>
    [Flags]
    internal enum Remedy
    {
        None = 0,

        /// <summary>Stops a heavy (arterial) bleed: a tourniquet, a hemostatic dressing, a
        /// kit that lists it.</summary>
        StopsHeavy = 1,

        /// <summary>Stops a light bleed: a bandage, a kit that lists it.</summary>
        StopsLight = 2,

        /// <summary>A stimulant that stops all bleeding — and, under PLATE, the internal kind.</summary>
        Hemostatic = 4,

        /// <summary>A kit with health left in it.</summary>
        HealsHp = 8,

        /// <summary>A stimulant that restores health over time.</summary>
        HealthStim = 16,

        /// <summary>A splint.</summary>
        Splint = 32,
    }

    /// <summary>Everything the decision reads about one bot at one moment. Gathered by
    /// <see cref="BotSenses"/>; plain numbers so the decision is testable without the game.</summary>
    internal struct ThreatInput
    {
        public float VolumeMl;
        public float MaxMl;

        /// <summary>Blood actually leaving the body, ml/s (the blood system's measured rate).</summary>
        public float DrainMlSec;

        public bool HeavyBleeding;
        public bool LightBleeding;
        public bool InternalBleeding;
        public bool ArteryOpen;
        public bool Fracture;
        public Remedy Remedies;

        /// <summary>A hemostatic already acts in the blood — there is nothing for a second to do.</summary>
        public bool HemostaticActive;

        public bool CanRun;
        public bool CanMove;

        /// <summary>Winded severity still in force, 0..1 (0 once the lock has run out).</summary>
        public float WindedSeverity;

        public bool Dazed;

        /// <summary>The bot has an enemy, or is being shot at.</summary>
        public bool InFight;

        public bool UnderFire;
        public bool EnemyVisible;
        public float EnemyDistanceM;
        public bool HasGrenade;

        /// <summary>Path length to the nearest usable exit, m; negative when there is none.</summary>
        public float ExfilPathM;

        /// <summary>The bot has understood its bleeding (see <see cref="Awareness"/>).</summary>
        public bool Aware;

        /// <summary>Fear, 0..1, with its floors applied (<see cref="BotThreat.EffectiveFear"/>).</summary>
        public float Fear;

        /// <summary>A panic is running (started when fear crossed the threshold).</summary>
        public bool Panicking;

        /// <summary>The bot fell back on fear and has not calmed down below caution yet.</summary>
        public bool WasWithdrawing;

        /// <summary>Under fire with no enemy known and no origin to the shots.</summary>
        public bool UnseenFire;

        /// <summary>A comrade died close by a moment ago.</summary>
        public bool FallenNearby;

        /// <summary>A comrade in reach bleeds with nothing to stop it, and this bot carries
        /// what does, with no enemy close.</summary>
        public bool CanAidComrade;

        /// <summary>A comrade has taken this bot as his patient and is on his way.</summary>
        public bool MedicComing;
    }

    /// <summary>The numbers the decision is made against (section 9 and the blood thresholds).</summary>
    internal struct ThreatTuning
    {
        /// <summary>Remaining volume fraction at which the body dies (blood system).</summary>
        public float DeathFraction;

        public float NoticeMlSec;
        public float LethalHorizonSec;
        public float ProneHorizonSec;
        public float StimHorizonSec;
        public float FightBackDistanceM;
        public float WalkSpeedMps;
        public float SprintSpeedMps;
        public float WindedCrouchSeverity;
        public float TiredDistanceM;

        /// <summary>Whether a hemostatic reaches internal bleeding (blood system switch).</summary>
        public bool HemostaticReachesInternal;

        public float CautiousFear;
        public float WithdrawFear;
    }

    /// <summary>What raises fear and how fast it fades (section 9).</summary>
    internal struct FearTuning
    {
        /// <summary>Time constant of the fade, s.</summary>
        public float DecaySec;

        public float PerHit;
        public float PerNearMiss;
        public float PerFallen;

        /// <summary>Floor per blood-loss stage: a body losing its blood does not calm down.</summary>
        public float PerTier;

        /// <summary>Floor while the enemies seen outnumber the group.</summary>
        public float OutnumberedFloor;
    }

    /// <summary>Which plans the player allowed (section 9 switches).</summary>
    internal struct ScenarioSwitches
    {
        public bool HemostaticFirst;
        public bool HideAndHeal;
        public bool ProneAndHeal;
        public bool RunToExfil;
        public bool LastStand;
        public bool TiredOfThis;
        public bool WindedCover;
        public bool Dazed;
        public bool LimpingHolds;
        public bool Suppressed;
        public bool Medic;
        public bool Panic;
        public bool Sniper;
        public bool LeaveFallen;
        public bool Withdraw;
        public bool Cautious;

        public static ScenarioSwitches All => new ScenarioSwitches
        {
            Medic = true,
            Panic = true,
            Sniper = true,
            LeaveFallen = true,
            Withdraw = true,
            Cautious = true,
            HemostaticFirst = true,
            HideAndHeal = true,
            ProneAndHeal = true,
            RunToExfil = true,
            LastStand = true,
            TiredOfThis = true,
            WindedCover = true,
            Dazed = true,
            LimpingHolds = true,
            Suppressed = true,
        };
    }

    /// <summary>
    /// When a bot understands that it is bleeding: not at the hit, but a drawn moment
    /// later — and at once when the blood loss takes it a stage down, which is felt.
    /// </summary>
    internal struct Awareness
    {
        public float AwareAt;
        public int LastTier;

        public static Awareness Fresh => new Awareness { AwareAt = -1f };
    }

    /// <summary>
    /// The decision of the self-preservation layer, as a pure function of the bot's state
    /// (docs/MODEL.md, "Wounded bot behaviour"). No Unity, no game types: the layer gathers
    /// the input and executes the plan; this only says which plan.
    /// </summary>
    internal static class BotThreat
    {
        /// <summary>
        /// Seconds until the volume reaches the death threshold at the present rate. Linear
        /// on purpose: the real flow falls off with pressure, so this is the pessimistic
        /// figure — a bot errs towards fearing too early. Infinite below the noticed rate.
        /// </summary>
        public static float TimeToDeathSec(float volumeMl, float maxMl, float deathFraction,
            float drainMlSec, float noticeMlSec)
        {
            if (drainMlSec < noticeMlSec || drainMlSec <= 0f || maxMl <= 0f)
            {
                return float.PositiveInfinity;
            }

            var remaining = volumeMl - maxMl * deathFraction;
            return remaining <= 0f ? 0f : remaining / drainMlSec;
        }

        /// <summary>Whether anything is bleeding that the bot would notice.</summary>
        public static bool Bleeds(in ThreatInput i, in ThreatTuning t) =>
            i.HeavyBleeding || i.LightBleeding || i.InternalBleeding ||
            (i.DrainMlSec >= t.NoticeMlSec && i.DrainMlSec > 0f);

        public static ThreatLevel Classify(in ThreatInput i, in ThreatTuning t, out float ttd)
        {
            ttd = TimeToDeathSec(i.VolumeMl, i.MaxMl, t.DeathFraction, i.DrainMlSec, t.NoticeMlSec);
            if (!Bleeds(i, t))
            {
                return ThreatLevel.None;
            }

            if (ttd <= t.ProneHorizonSec)
            {
                return ThreatLevel.Imminent;
            }

            if (i.ArteryOpen || i.InternalBleeding || ttd <= t.LethalHorizonSec)
            {
                return ThreatLevel.LifeThreatening;
            }

            return ThreatLevel.Bleeding;
        }

        /// <summary>Whether something carried stops at least one open external bleed.</summary>
        public static bool CanStopExternal(in ThreatInput i)
        {
            var hemostatic = (i.Remedies & Remedy.Hemostatic) != 0 && !i.HemostaticActive;
            return (i.HeavyBleeding && (hemostatic || (i.Remedies & Remedy.StopsHeavy) != 0)) ||
                   (i.LightBleeding && (hemostatic || (i.Remedies & Remedy.StopsLight) != 0));
        }

        /// <summary>
        /// Whether a hemostatic is the thing to use now: one is carried and not already
        /// acting, and either the bleed is inside (nothing else reaches it) or time is short
        /// enough that two seconds of injection beat a tourniquet's five.
        /// </summary>
        public static bool HemostaticNow(in ThreatInput i, in ThreatTuning t, float ttd)
        {
            if ((i.Remedies & Remedy.Hemostatic) == 0 || i.HemostaticActive)
            {
                return false;
            }

            var inside = i.InternalBleeding && t.HemostaticReachesInternal;
            var outside = (i.HeavyBleeding || i.LightBleeding) && ttd < t.StimHorizonSec;
            return inside || outside;
        }

        /// <summary>Whether the nearest exit is reachable before the bleeding ends it.</summary>
        public static bool ExfilReachable(in ThreatInput i, in ThreatTuning t, float ttd)
        {
            if (i.ExfilPathM < 0f)
            {
                return false;
            }

            var speed = i.CanRun ? t.SprintSpeedMps : t.WalkSpeedMps;
            return speed > 0f && i.ExfilPathM / speed < ttd;
        }

        /// <summary>
        /// The plan. Order is priority: a daze is a reflex that takes the body first; then
        /// the bleeding, if the bot has understood it — inject, treat lying down, treat in
        /// cover, wait for a comrade's help, leave, or make a stand; then the lesser states
        /// — panic, winded, a comrade to treat, fire from nowhere, a comrade fallen close by,
        /// fear enough to fall back, limping, shot at by an unseen known enemy, fear enough
        /// to hold. An enemy in sight close by is fought with the bot's own AI rather
        /// than hidden from, unless time has run so short that treating the wound is the
        /// only way to live. <paramref name="tiredWon"/> is the once-per-raid roll.
        /// </summary>
        public static SelfPlan Decide(in ThreatInput i, in ThreatTuning t, in ScenarioSwitches s,
            bool tiredWon, out ThreatLevel level, out float ttd)
        {
            level = Classify(i, t, out ttd);

            if (s.Dazed && i.Dazed)
            {
                return SelfPlan.Dazed;
            }

            if (level != ThreatLevel.None && i.Aware)
            {
                var blood = DecideBleeding(i, t, s, tiredWon, level, ttd);
                if (blood != SelfPlan.None)
                {
                    return blood;
                }
            }

            if (s.Panic && i.Panicking)
            {
                return SelfPlan.Panic;
            }

            if (s.WindedCover && i.WindedSeverity > 0f && i.WindedSeverity >= t.WindedCrouchSeverity)
            {
                return SelfPlan.WindedCover;
            }

            if (s.Medic && i.CanAidComrade && i.CanMove)
            {
                return SelfPlan.Medic;
            }

            if (s.Sniper && i.UnseenFire)
            {
                return SelfPlan.Sniper;
            }

            if (s.LeaveFallen && i.FallenNearby && i.InFight && i.CanMove)
            {
                return SelfPlan.LeaveFallen;
            }

            if (s.Withdraw && i.InFight && i.CanMove && t.WithdrawFear > 0f &&
                (i.Fear >= t.WithdrawFear || (i.WasWithdrawing && i.Fear >= t.CautiousFear)))
            {
                return SelfPlan.Withdraw;
            }

            if (s.LimpingHolds && i.InFight && i.CanMove && !i.CanRun)
            {
                return SelfPlan.LimpingHolds;
            }

            if (s.Suppressed && i.UnderFire && !i.EnemyVisible)
            {
                return SelfPlan.Suppressed;
            }

            if (s.Cautious && i.InFight && !i.EnemyVisible && t.CautiousFear > 0f &&
                i.Fear >= t.CautiousFear)
            {
                return SelfPlan.Cautious;
            }

            return SelfPlan.None;
        }

        // ---- fear ----

        /// <summary>
        /// Fear after <paramref name="dt"/> seconds of nothing new: an exponential fade
        /// with the configured time constant. Fear is not a feeling being modelled; it is
        /// the bot's running memory of how dangerous the last minute was.
        /// </summary>
        public static float DecayFear(float fear, float dt, float decaySec)
        {
            if (decaySec <= 0f)
            {
                return 0f;
            }

            return dt <= 0f ? fear : fear * (float)Math.Exp(-dt / decaySec);
        }

        /// <summary>Fear raised by events, scaled by the bot's temper, held within 0..1.</summary>
        public static float AddFear(float fear, int hits, int nearMisses, int fallen,
            float temper, in FearTuning t)
        {
            var add = (hits * t.PerHit + nearMisses * t.PerNearMiss + fallen * t.PerFallen) * temper;
            return Math.Min(1f, Math.Max(0f, fear + add));
        }

        /// <summary>The fear the decision reads: the running value, raised to the floors a
        /// state puts under it — a blood-loss stage, being outnumbered.</summary>
        public static float EffectiveFear(float fear, int tier, bool outnumbered, in FearTuning t)
        {
            var floor = Math.Max(tier * t.PerTier, outnumbered ? t.OutnumberedFloor : 0f);
            return Math.Min(1f, Math.Max(fear, floor));
        }

        /// <summary>
        /// What a comrade's state asks of a medic, as the kind of remedy that answers it;
        /// None when the comrade can stop it himself or nothing is open. Heavy first.
        /// </summary>
        public static Remedy AidNeed(bool heavy, bool light, bool inside, Remedy patientHas,
            bool hemostaticReachesInternal)
        {
            var hemostatic = (patientHas & Remedy.Hemostatic) != 0;
            if (heavy && (patientHas & Remedy.StopsHeavy) == 0 && !hemostatic)
            {
                return Remedy.StopsHeavy;
            }

            if (light && (patientHas & Remedy.StopsLight) == 0 && !hemostatic)
            {
                return Remedy.StopsLight;
            }

            if (inside && hemostaticReachesInternal && !hemostatic)
            {
                return Remedy.Hemostatic;
            }

            return Remedy.None;
        }

        /// <summary>Whether a medic carrying <paramref name="medicHas"/> answers the need —
        /// a hemostatic answers any bleeding.</summary>
        public static bool Answers(Remedy need, Remedy medicHas)
        {
            if (need == Remedy.None)
            {
                return false;
            }

            return (medicHas & need) != 0 ||
                   (need != Remedy.Hemostatic && (medicHas & Remedy.Hemostatic) != 0);
        }

        private static SelfPlan DecideBleeding(in ThreatInput i, in ThreatTuning t,
            in ScenarioSwitches s, bool tiredWon, ThreatLevel level, float ttd)
        {
            if (s.HemostaticFirst && HemostaticNow(i, t, ttd))
            {
                return SelfPlan.HemostaticFirst;
            }

            var imminent = level == ThreatLevel.Imminent;
            var fightBack = i.EnemyVisible && i.EnemyDistanceM < t.FightBackDistanceM;

            if (CanStopExternal(i))
            {
                if (imminent || !i.CanMove)
                {
                    return s.ProneAndHeal ? SelfPlan.ProneAndHeal : SelfPlan.None;
                }

                if (fightBack)
                {
                    return SelfPlan.None;
                }

                if (s.HideAndHeal)
                {
                    return SelfPlan.HideAndHeal;
                }

                return s.ProneAndHeal ? SelfPlan.ProneAndHeal : SelfPlan.None;
            }

            // nothing carried stops what is bleeding — a comrade on his way with something
            // that does is worth lying still for
            if (s.Medic && i.MedicComing)
            {
                return SelfPlan.AwaitMedic;
            }

            if (!fightBack && i.CanMove && s.RunToExfil && !float.IsInfinity(ttd) &&
                ExfilReachable(i, t, ttd))
            {
                return SelfPlan.RunToExfil;
            }

            if (s.LastStand && (imminent || !i.CanMove) && level >= ThreatLevel.LifeThreatening)
            {
                return s.TiredOfThis && tiredWon && i.HasGrenade && i.EnemyVisible &&
                       i.EnemyDistanceM < t.TiredDistanceM
                    ? SelfPlan.TiredOfThis
                    : SelfPlan.LastStand;
            }

            return SelfPlan.None;
        }

        /// <summary>
        /// Advances the awareness of a bleeding: the first moment it is seen schedules the
        /// understanding <paramref name="delaySec"/> later; a worse blood-loss stage brings
        /// it forward to now; the bleeding gone resets it. True once understood.
        /// </summary>
        public static bool UpdateAwareness(ref Awareness a, bool bleeding, int tier, float now,
            float delaySec)
        {
            if (!bleeding)
            {
                a.AwareAt = -1f;
                a.LastTier = tier;
                return false;
            }

            if (a.AwareAt < 0f)
            {
                a.AwareAt = now + Math.Max(0f, delaySec);
            }

            if (tier > a.LastTier)
            {
                a.AwareAt = Math.Min(a.AwareAt, now);
            }

            a.LastTier = tier;
            return now >= a.AwareAt;
        }

        /// <summary>
        /// Who the layer is for. Bosses, their guards, cultists, the infected and the event
        /// characters run scripts of their own, and a hurt boss hiding in a corner is not a
        /// boss; PMCs, scavs and the armed men who behave like them are.
        /// </summary>
        public static bool IsEligibleRole(string role)
        {
            switch (role)
            {
                case "pmcBEAR":
                case "pmcUSEC":
                case "assault":
                case "cursedAssault":
                case "marksman":
                case "assaultGroup":
                case "pmcBot":
                case "exUsec":
                case "arenaFighter":
                case "arenaFighterEvent":
                    return true;
                default:
                    return false;
            }
        }
    }
}
