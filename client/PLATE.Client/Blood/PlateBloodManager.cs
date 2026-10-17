using System;
using System.Collections.Generic;
using System.Reflection;
using EFT;
using EFT.HealthSystem;
using PLATE.Client.Overlay;
using UnityEngine;

namespace PLATE.Client.Blood
{
    /// <summary>
    /// What opened an internal bleed. Every source here is a vessel inside a body
    /// cavity: no dressing or tourniquet reaches those, which is what separates them
    /// from the external bleeds vanilla already models. Only a hemostatic drug in the
    /// blood does (<see cref="PlateBloodManager.Hemostate"/>).
    /// </summary>
    internal enum EInternalBleedSource
    {
        /// <summary>Cavity vessels of a destroyed body part (stomach: aorta / vena cava).</summary>
        PartDestroyed,

        /// <summary>Behind-armor blunt trauma: vessels torn under an intact plate.</summary>
        Babt,

        /// <summary>Blast barotrauma.</summary>
        Blast,

        /// <summary>
        /// A solid organ opened up. The liver is the case it exists for: the
        /// retrohepatic vena cava runs through it, which is why its wounds kill — there
        /// is nothing to press on.
        /// </summary>
        Organ,
    }

    /// <summary>
    /// One internal bleed, kept per causing hit rather than merged into a running
    /// total. A single number cannot answer the only question a bug report ever
    /// asks — where is this blood going.
    /// </summary>
    internal struct InternalBleed
    {
        public EInternalBleedSource Source;

        /// <summary>Body part, when the source works in those terms (a destroyed part, a blast).</summary>
        public EBodyPart? Part;

        /// <summary>Hit zone, when the source knows one (BABT).</summary>
        public EBodyPartColliderType? Collider;
        public float MlSec;
        public float StartedAt;

        /// <summary>A hemostatic already acted on this bleed: what is left of it is what
        /// the drug left, and a second dose does not take a share of the share.</summary>
        public bool Hemostated;

        /// <summary>
        /// The bleed's own hemostasis — its class and its clot (<see cref="Hemostasis"/>).
        /// Null lets the whole rate through, as a bleed made without one (the books' tests).
        /// </summary>
        public WoundFlow Wound;

        /// <summary>The rate at this moment before the pressure: the resting rate times the
        /// share the clot lets through.</summary>
        public float FlowMlSec => MlSec * (Wound?.Share ?? 1f);

        /// <summary>
        /// Whichever of the two the source actually knew. Neither is derived from the
        /// other: the collider-to-part mapping is the game's, not ours, and a guess here
        /// would put invented anatomy into the one line a bug report is read from.
        /// </summary>
        public string Zone =>
            Collider.HasValue ? Collider.Value.ToString()
            : Part.HasValue ? Part.Value.ToString()
            : "?";

        public override string ToString() => $"{MlSec:0.#} ml/s {Source} ({Zone})";
    }

    internal class BloodState
    {
        public Player Player;
        public float Cur;
        public float Max;

        /// <summary>Open internal bleeds, one entry per causing hit. No dressing or tourniquet
        /// closes these; a hemostatic drug does.</summary>
        public readonly List<InternalBleed> InternalBleeds = new List<InternalBleed>();

        /// <summary>Cached sum over <see cref="InternalBleeds"/> — the tick reads it every frame.</summary>
        public float InternalMlSec;
        /// <summary>
        /// Accumulated by the bleeding patches during the frame, kept apart by region.
        /// Not for the arithmetic — the total is all the drain needs — but for the one
        /// question the whole zone design has to answer: is 67% of the blood coming out
        /// of the torso, the way it does in the combat mortality data.
        /// </summary>
        public readonly float[] PendingExternalMl = new float[4];

        /// <summary>
        /// The same frame's external bleeding, kept apart by body part instead. Not derived
        /// from the regions or they from it: a region comes from the wound's collider when
        /// it is still remembered (a thigh is junctional, a calf is a limb, both are the
        /// leg), so neither split can be rebuilt from the other. Both get every millilitre.
        /// </summary>
        public readonly float[] PendingExternalByPart = new float[PlateBloodManager.PartSlots];

        /// <summary>
        /// Blood that actually left the body this raid, by body part — external and
        /// internal apart. Bookkeeping only: nothing in the model reads it. It is a history,
        /// so a dressing or a tourniquet stops it growing and never makes it smaller.
        /// Indexed by <see cref="EBodyPart"/>; Common holds what no part could be named for.
        /// </summary>
        public readonly float[] LostExternalMl = new float[PlateBloodManager.PartSlots];

        public readonly float[] LostInternalMl = new float[PlateBloodManager.PartSlots];

        /// <summary>
        /// Per body part, for the Health tab's blood tooltip — bookkeeping, nothing reads it
        /// back: blood actually leaving that part, ml/s, smoothed like <see cref="DrainMlSec"/>;
        /// that rate as it was the last time the part bled; when the part's current bleed
        /// started and when it last bled (Time.time, -1 = never). A pause longer than
        /// <see cref="PlateBloodManager.BleedEpisodeGapSec"/> ends a bleed, and the next one
        /// starts its own clock.
        /// </summary>
        public readonly float[] PartRateMlSec = new float[PlateBloodManager.PartSlots];

        public readonly float[] PartRateAtLast = new float[PlateBloodManager.PartSlots];
        public readonly float[] BleedSince = PlateBloodManager.NeverArray();
        public readonly float[] BleedLast = PlateBloodManager.NeverArray();

        /// <summary>Scratch for the tick: what each part had lost before this frame.</summary>
        public readonly float[] LostBefore = new float[PlateBloodManager.PartSlots];

        public float LastExternalDrainAt; // to pause passive regeneration

        // --- circulation (Circulation, ShockDebt) ---

        /// <summary>Sympathetic tone, 0..1 — follows the baroreflex with its lag.</summary>
        public float Tone;

        /// <summary>Mean arterial pressure over the resting one, as of the last tick.</summary>
        public float Pressure = 1f;

        /// <summary>Cardiac output over the resting one, as of the last tick.</summary>
        public float Output = 1f;

        /// <summary>Seconds the pressure has stayed under the collapse line.</summary>
        public float CollapseClock;

        /// <summary>Oxygen debt, ml/kg. Never paid back within a raid.</summary>
        public float OxygenDebt;

        /// <summary>The debt is past the coagulopathy share: clots form slower and hold worse.</summary>
        public bool Coagulopathic;

        /// <summary>What killed, once the circulation has.</summary>
        public BloodDeath DeathCause;

        /// <summary>Internal bleeding at this moment before the pressure, ml/s (clots applied).</summary>
        public float InternalFlowMlSec;

        public float NextCirculationLog;

        /// <summary>Light bleeds that died down, for the tick to take off — never from inside
        /// the game's own effect update, which is iterating the list they sit in.</summary>
        public readonly List<object> StoppedBleeds = new List<object>();

        /// <summary>Damage of the last penetrating hit per body part, HP — how long the light
        /// bleed it opened takes to stop.</summary>
        public readonly Dictionary<EBodyPart, float> LastHitDamage = new Dictionary<EBodyPart, float>();

        /// <summary>
        /// Blood actually leaving the body, ml/s, smoothed. The open bleeds' rates do not
        /// answer this on their own: they are throttled by hypotension and capped by
        /// cardiac output, and external bleeding arrives in per-frame bursts. What the
        /// HUD needs is what came out, so that is what is measured.
        /// </summary>
        public float DrainMlSec;

        public int Tier;                  // 0..3
        public float NextEffectRefresh;
        public float NextCrippleCheck;
        public float NextHemostaticCheck;
        public bool Crippled;
        public bool Dead;
        public bool DeathSuppressedLogged;
        public bool HasBrokenLeg;      // active leg Fracture (a splint removes it)
        public bool JumpBanned;        // broken leg / destroyed stomach / destroyed leg
        public bool TierMobilityBanned; // tier 3 hypovolemia: sprint/jump banned
        public float FallTimer;        // time moving on a broken leg before falling

        /// <summary>Vanilla LowEdgeHealth instance held by the blood system (own player only).</summary>
        public object LowEdgeHandle;
        public readonly Dictionary<EBodyPart, float> LastGuaranteedBleedAt = new Dictionary<EBodyPart, float>();

        /// <summary>Collider of the last bullet wound per body part (the bleed's region).</summary>
        public readonly Dictionary<EBodyPart, (EBodyPartColliderType Collider, float Time)> LastHitCollider =
            new Dictionary<EBodyPart, (EBodyPartColliderType, float)>();

        /// <summary>
        /// When a wound channel last crossed the femoral or an iliac artery in this part
        /// (the zone, see OrganZones) — the heavy bleed that hit opens runs at the
        /// arterial rate.
        /// </summary>
        public readonly Dictionary<EBodyPart, float> ArteryOpenedAt = new Dictionary<EBodyPart, float>();

        /// <summary>The frame of that — the hit's own damage reads it to make the heavy bleed certain.</summary>
        public readonly Dictionary<EBodyPart, int> ArteryOpenedFrame = new Dictionary<EBodyPart, int>();
    }

    /// <summary>
    /// Blood state of every raid participant. NOT a health effect — a standalone
    /// manager (the game/mods clearing buffs cannot touch blood volume). Effects are
    /// used only as inputs (patched Bleeding) and outputs (threshold debuffs).
    /// </summary>
    internal static class PlateBloodManager
    {
        private static readonly Dictionary<string, BloodState> States =
            new Dictionary<string, BloodState>();

        /// <summary>Length of a per-body-part array: every <see cref="EBodyPart"/>, Common included.</summary>
        internal static readonly int PartSlots = MaxPartValue() + 1;

        private static int MaxPartValue()
        {
            var max = 0;
            foreach (int value in Enum.GetValues(typeof(EBodyPart)))
            {
                max = Math.Max(max, value);
            }

            return max;
        }

        /// <summary>A timestamp that has not happened.</summary>
        internal const float Never = -1f;

        /// <summary>
        /// A part that has not bled for longer than this has stopped bleeding, and its next
        /// bleed is a new one with its own clock. Longer than the gaps between the bursts
        /// external bleeding arrives in, shorter than any field treatment takes.
        /// </summary>
        internal const float BleedEpisodeGapSec = 3f;

        internal static float[] NeverArray()
        {
            var a = new float[PartSlots];
            for (var i = 0; i < a.Length; i++)
            {
                a[i] = Never;
            }

            return a;
        }

        /// <summary>
        /// The per-part view of one tick, for the Health tab's blood tooltip: how fast each
        /// part is losing blood (what actually left it, smoothed by <paramref name="alpha"/>),
        /// since when, and the rate it had the last time it bled. Reads only what the drain
        /// already booked into the per-part losses against <see cref="BloodState.LostBefore"/>,
        /// so the model is untouched. Free of the clock so it is checked at a desk.
        /// </summary>
        internal static void TrackParts(BloodState s, float now, float dt, float alpha)
        {
            for (var p = 0; p < PartSlots; p++)
            {
                var lost = s.LostExternalMl[p] + s.LostInternalMl[p] - s.LostBefore[p];
                var instant = dt > 1e-6f ? Mathf.Max(0f, lost) / dt : 0f;
                s.PartRateMlSec[p] += (instant - s.PartRateMlSec[p]) * alpha;

                if (lost <= 0f)
                {
                    continue;
                }

                if (s.BleedLast[p] < 0f || now - s.BleedLast[p] > BleedEpisodeGapSec)
                {
                    s.BleedSince[p] = now;
                }

                s.BleedLast[p] = now;
                s.PartRateAtLast[p] = s.PartRateMlSec[p];
            }
        }

        /// <summary>What every part has lost so far, for <see cref="TrackParts"/>.</summary>
        internal static void SnapshotParts(BloodState s)
        {
            for (var p = 0; p < PartSlots; p++)
            {
                s.LostBefore[p] = s.LostExternalMl[p] + s.LostInternalMl[p];
            }
        }

        /// <summary>A body part's slot; anything out of range is booked as unattributed (Common).</summary>
        internal static int PartSlot(EBodyPart? part)
        {
            var i = part.HasValue ? (int)part.Value : (int)EBodyPart.Common;
            return i >= 0 && i < PartSlots ? i : (int)EBodyPart.Common;
        }

        private static MethodInfo _addTremor;
        private static MethodInfo _addTunnelVision;

        public static BloodState GetOrCreate(Player player)
        {
            if (player?.ProfileId == null)
            {
                return null;
            }

            if (!States.TryGetValue(player.ProfileId, out var s))
            {
                s = new BloodState
                {
                    Player = player,
                    Max = PlateClientConfig.BloodVolumeMl,
                    Cur = PlateClientConfig.BloodVolumeMl,
                };
                States[player.ProfileId] = s;
            }

            return s;
        }

        public static BloodState Get(string profileId)
        {
            return profileId != null && States.TryGetValue(profileId, out var s) ? s : null;
        }

        /// <summary>The circulation's constants from the config.</summary>
        public static CirculationTuning CirculationTuning() => new CirculationTuning
        {
            StressedShare = PlateClientConfig.CircStressedShare.Value,
            CollapseLoss = PlateClientConfig.CircCollapseLoss.Value,
            ReflexTimeSec = PlateClientConfig.CircReflexTimeSec.Value,
            VasoGain = PlateClientConfig.CircVasoGain.Value,
            BaroSaturation = PlateClientConfig.CircBaroSaturation.Value,
            CollapsePressure = PlateClientConfig.CircCollapseMap.Value,
        };

        /// <summary>The hemostasis constants from the config.</summary>
        public static HemostasisTuning HemostasisTuning() => new HemostasisTuning
        {
            OozeShortestHp = PlateClientConfig.GuaranteedBleedMinDamage.Value,
            OozeShortestSec = PlateClientConfig.OozeShortestStopSec.Value,
            OozeLongestHp = PlateClientConfig.OozeLongestAtHp.Value,
            OozeLongestSec = PlateClientConfig.OozeLongestStopSec.Value,
            OozeStoppedAt = PlateClientConfig.OozeStoppedAt.Value,
            ClotPressure = PlateClientConfig.ClotPressure.Value,
            RebleedPressure = PlateClientConfig.RebleedPressure.Value,
            ClotTimeSec = PlateClientConfig.ClotTimeSec.Value,
            ClotResidual = PlateClientConfig.ClotResidual.Value,
            CoagulopathyFactor = PlateClientConfig.CoagulopathyFactor.Value,
        };

        /// <summary>The shock constants from the config.</summary>
        public static ShockTuning ShockTuning() => new ShockTuning
        {
            RestingVo2MlKgMin = PlateClientConfig.RestingVo2MlKgMin.Value,
            CriticalDeliveryShare = PlateClientConfig.CriticalDeliveryShare.Value,
            LethalDebtMlKg = PlateClientConfig.LethalOxygenDebtMlKg.Value,
            CoagulopathyDebtShare = PlateClientConfig.CoagulopathyDebtShare.Value,
            CollapsePressure = PlateClientConfig.CircCollapseMap.Value,
            CollapseTimeSec = PlateClientConfig.CircCollapseTimeSec.Value,
        };

        /// <summary>
        /// The volume share the countdowns run to as "OUT": the circulation's collapse
        /// under full tone, or the backstop if that comes first.
        /// </summary>
        public static float OutShare()
        {
            return Mathf.Max(Circulation.CollapseVolumeShare(CirculationTuning()),
                PlateClientConfig.DeathThreshold.Value);
        }

        /// <summary>The shock line as a share of the resting pressure — where the shown
        /// pressure turns into a warning.</summary>
        public static float ShockLineShare()
        {
            var rest = PlateClientConfig.MapAtRestMmHg.Value;
            return rest > 0f ? PlateClientConfig.ShockLineMmHg.Value / rest : 0f;
        }

        /// <summary>Mean arterial pressure in mmHg, for the journal.</summary>
        public static float MapMmHg(float pressureShare)
        {
            return pressureShare * PlateClientConfig.MapAtRestMmHg.Value;
        }

        /// <summary>
        /// The next threshold below the current tier, as a fraction of maximum volume,
        /// with the tag the HUD prints for it. A tier the circulation collapses before is
        /// never reached alive, so past the collapse the countdown runs to "OUT".
        /// </summary>
        public static void NextThreshold(int tier, out float fraction, out string label)
        {
            switch (tier)
            {
                case 0:
                    fraction = PlateClientConfig.ThresholdTier1.Value;
                    label = "T1";
                    break;
                case 1:
                    fraction = PlateClientConfig.ThresholdTier2.Value;
                    label = "T2";
                    break;
                case 2:
                    fraction = PlateClientConfig.ThresholdTier3.Value;
                    label = "T3";
                    break;
                default:
                    fraction = 0f;
                    label = "OUT";
                    break;
            }

            var outShare = OutShare();
            if (fraction <= outShare)
            {
                fraction = outShare;
                label = "OUT";
            }
        }

        /// <summary>
        /// External bleeding accumulates during the frame and is applied in the tick —
        /// this way the total loss (external + internal) is capped by cardiac output.
        /// </summary>
        public static void QueueExternalDrain(Player player, float ml,
            Ballistics.BleedRegion region, EBodyPart part)
        {
            var s = GetOrCreate(player);
            if (s == null || s.Dead)
            {
                return;
            }

            QueueExternal(s, ml, region, part);
            s.LastExternalDrainAt = Time.time;
        }

        /// <summary>The bookkeeping half of <see cref="QueueExternalDrain"/>, free of the clock.</summary>
        internal static void QueueExternal(BloodState s, float ml, Ballistics.BleedRegion region,
            EBodyPart part)
        {
            var i = (int)region;
            s.PendingExternalMl[i >= 0 && i < s.PendingExternalMl.Length ? i : 0] += ml;
            s.PendingExternalByPart[PartSlot(part)] += ml;
        }

        /// <summary>
        /// Whether internal bleeding applies to this participant. Internal bleeds
        /// cannot be closed by any field medicine, so this is the switch for anyone
        /// who does not want that in their raids.
        /// </summary>
        public static bool InternalAllowed(Player p)
        {
            return CategoryOn(p, PlateClientConfig.InternalBleedPlayer.Value,
                PlateClientConfig.InternalBleedPmc.Value,
                PlateClientConfig.InternalBleedScav.Value);
        }

        /// <summary>A wound channel crossed the femoral or an iliac artery in this part, now.</summary>
        public static void MarkArtery(Player player, EBodyPart part)
        {
            var s = GetOrCreate(player);
            if (s != null && !s.Dead)
            {
                s.ArteryOpenedAt[part] = Time.time;
                s.ArteryOpenedFrame[part] = Time.frameCount;
            }
        }

        /// <summary>
        /// Shows internal bleeding on its part in the health panel — the game's kind of
        /// effect, one per part (<see cref="PlateInternalBleeding"/>). The blood it costs is
        /// this manager's either way; without the effect registered the panel only shows
        /// nothing, as it used to. A part without a known source is the chest's.
        /// </summary>
        private static void ShowInternal(Player player, EBodyPart part)
        {
            var ahc = player?.ActiveHealthController;
            if (!CustomEffects.InternalBleedingRegistered || ahc == null || !ahc.IsAlive)
            {
                return;
            }

            try
            {
                foreach (var effect in ahc.GetAllActiveEffects())
                {
                    if (effect is PlateInternalBleeding shown && shown.BodyPart == part)
                    {
                        return;
                    }
                }

                CustomEffects.EnsureIcon();
                ahc.AddEffect<PlateInternalBleeding>(part);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[PLATE] Internal bleeding effect not shown: {ex.Message}");
            }
        }

        /// <summary>
        /// How an internal bleed of this source stops: the cavity vessels of a destroyed
        /// abdomen as a vessel; a torn or contused organ, blunt trauma and blast as an organ.
        /// An organ bleed names its own class (the aorta and the heart are vessels).
        /// </summary>
        public static WoundClass ClassOf(EInternalBleedSource source)
        {
            return source == EInternalBleedSource.PartDestroyed ? WoundClass.Vessel
                : WoundClass.Parenchyma;
        }

        public static void AddInternal(Player player, float mlSec, EInternalBleedSource source,
            EBodyPart? part = null, EBodyPartColliderType? collider = null,
            WoundClass? woundClass = null)
        {
            var s = GetOrCreate(player);
            if (s == null || s.Dead)
            {
                return;
            }

            if (!InternalAllowed(player))
            {
                return;
            }

            // section 7: the player turned the bleeding chance down, and the internal ones
            // count. Rolled here rather than at the call sites so every source — organ,
            // destroyed part, blast — goes through the same gate.
            if (!BleedRollPasses(player))
            {
                return;
            }

            // a hemostatic in the blood: the bleed opens already treated — at the residual
            // share, or not at all, as the game's stimulant refuses a new external bleed
            var hemostated = HemostaticActive(player.ActiveHealthController);
            if (hemostated)
            {
                mlSec *= PlateClientConfig.HemostaticInternalResidual.Value;
                if (mlSec <= 0f)
                {
                    HitFeed.PushPanel($"{OverlayHud.NameOf(player)} internal bleeding " +
                                      $"({source}) held by a hemostatic");
                    return;
                }
            }

            var bleed = new InternalBleed
            {
                Source = source,
                Part = part,
                Collider = collider,
                MlSec = mlSec,
                StartedAt = Time.time,
                Hemostated = hemostated,
                Wound = new WoundFlow { Class = woundClass ?? ClassOf(source), RateMlSec = mlSec },
            };
            s.InternalBleeds.Add(bleed);
            s.InternalMlSec += mlSec;
            s.InternalFlowMlSec += mlSec;

            // the hit ledger is told rather than left to find the effect: a second bleed into
            // a part that already shows one adds no effect, and is still this hit's
            LedgerSlots.AddEffect(player.ProfileId, HitEffect.InternalBleeding, Time.frameCount);
            ShowInternal(player, part ?? EBodyPart.Chest);

            HitFeed.PushPanel($"{OverlayHud.NameOf(player)} +internal bleeding {bleed} " +
                              $"(total {s.InternalMlSec:0.#} ml/s)");
        }

        /// <summary>How often an open internal bleed looks for a hemostatic in the blood, s.
        /// The drug's own onset is not modelled finer than the game's buff tick.</summary>
        private const float HemostaticCheckSec = 0.5f;

        /// <summary>
        /// Whether a hemostatic acts in this body now: a stimulant buff that stops all
        /// blood loss (the game's RemoveAllBloodLosses — Zagustin, AHF1-M, Perfotoran),
        /// asked the way the game asks it before it lets a bleed open.
        /// </summary>
        public static bool HemostaticActive(ActiveHealthController ahc)
        {
            if (ahc == null || !PlateClientConfig.HemostaticStopsInternal.Value)
            {
                return false;
            }

            try
            {
                return ahc.HasBloodLossBlockers();
            }
            catch (Exception ex)
            {
                LogError(ex);
                return false;
            }
        }

        /// <summary>
        /// What a hemostatic does to the open internal bleeds: each not yet treated keeps
        /// <paramref name="residual"/> of its rate, for good, and one left at nothing is
        /// closed. The game's stimulant closes every external bleed the same way the moment
        /// it acts, and a closed bleed does not come back when the drug wears off — the clot
        /// has formed. Returns how many bleeds the call changed; the cached sum follows.
        /// </summary>
        internal static int Hemostate(List<InternalBleed> bleeds, ref float sumMlSec,
            float residual)
        {
            var changed = 0;
            for (var i = bleeds.Count - 1; i >= 0; i--)
            {
                var bleed = bleeds[i];
                if (bleed.Hemostated)
                {
                    continue;
                }

                changed++;
                bleed.MlSec *= residual;
                bleed.Hemostated = true;
                if (bleed.MlSec <= 0f)
                {
                    bleeds.RemoveAt(i);
                }
                else
                {
                    bleeds[i] = bleed;
                }
            }

            if (changed > 0)
            {
                sumMlSec = 0f;
                foreach (var bleed in bleeds)
                {
                    sumMlSec += bleed.MlSec;
                }
            }

            return changed;
        }

        private static void ApplyHemostatic(BloodState s)
        {
            if (!HemostaticActive(s.Player?.ActiveHealthController))
            {
                return;
            }

            var before = InternalSummary(s);
            if (Hemostate(s.InternalBleeds, ref s.InternalMlSec,
                    PlateClientConfig.HemostaticInternalResidual.Value) == 0)
            {
                return;
            }

            HideClosedInternal(s);
            HitFeed.PushPanel($"{OverlayHud.NameOf(s.Player)} hemostatic: internal bleeding " +
                              $"{before} -> {InternalSummary(s)}");
        }

        /// <summary>
        /// Takes the internal-bleeding effect off every part that no longer bleeds inside —
        /// the panel shows what bleeds, and after a hemostatic that may be nothing.
        /// </summary>
        private static void HideClosedInternal(BloodState s)
        {
            var ahc = s.Player?.ActiveHealthController;
            if (!CustomEffects.InternalBleedingRegistered || ahc == null)
            {
                return;
            }

            try
            {
                List<PlateInternalBleeding> closed = null;
                foreach (var effect in ahc.GetAllEffects())
                {
                    if (effect is PlateInternalBleeding shown && !BleedsInside(s, shown.BodyPart))
                    {
                        (closed ??= new List<PlateInternalBleeding>()).Add(shown);
                    }
                }

                if (closed != null)
                {
                    foreach (var shown in closed)
                    {
                        shown.ForceRemove();
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[PLATE] Internal bleeding effect not removed: {ex.Message}");
            }
        }

        /// <summary>Whether an open internal bleed sits in this part — a bleed without a known
        /// part is the chest's, as <see cref="ShowInternal"/> shows it.</summary>
        private static bool BleedsInside(BloodState s, EBodyPart part)
        {
            foreach (var bleed in s.InternalBleeds)
            {
                if ((bleed.Part ?? EBodyPart.Chest) == part)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// The open internal bleeds, one line. Printed next to every threshold change so
        /// that a journal shows the cause of the drain right beside the symptom.
        /// </summary>
        public static string InternalSummary(BloodState s)
        {
            if (s == null || s.InternalBleeds.Count == 0)
            {
                return "none";
            }

            var parts = new string[s.InternalBleeds.Count];
            for (var i = 0; i < s.InternalBleeds.Count; i++)
            {
                parts[i] = s.InternalBleeds[i].ToString();
            }

            return string.Join(" + ", parts);
        }

        /// <summary>
        /// Push request for an immediate cripple recalculation (damage, fracture,
        /// splint, surgery): Refresh runs on the next tick. The infrequent polling
        /// remains as a safety net for missed effect-removal paths.
        /// </summary>
        public static void RequestRefresh(Player player)
        {
            var s = Get(player?.ProfileId);
            if (s != null)
            {
                s.NextCrippleCheck = 0f;
            }
        }

        /// <summary>
        /// Marks the participant dead; true when this is news. The game calls Kill
        /// twice per death, and everything downstream of this flag — the death line
        /// in the journal, the wounds/bleeding death split — must count once. An
        /// untracked profile cannot be deduplicated and reports true both times:
        /// better a doubled line in a corner case than a death the journal misses.
        /// </summary>
        public static bool MarkDead(string profileId)
        {
            var s = Get(profileId);
            if (s == null)
            {
                return true;
            }

            if (s.Dead)
            {
                return false;
            }

            s.Dead = true;
            return true;
        }

        public static void Clear()
        {
            States.Clear();
            CrippleSystem.Clear();
            WindedSystem.Clear();
        }

        /// <summary>
        /// Whether death from blood loss is allowed for this participant.
        /// Player = you; PMC = USEC/BEAR bots; Scav = the whole Savage side
        /// (scavs, bosses, raiders, cultists and other NPCs).
        /// </summary>
        private static bool DeathAllowed(Player p)
        {
            return CategoryOn(p, PlateClientConfig.DeathForPlayer.Value,
                PlateClientConfig.DeathForPmc.Value, PlateClientConfig.DeathForScav.Value);
        }

        /// <summary>
        /// Survivability override (config section 7): whether critical organ and vital-zone
        /// damage applies to this target. Only the local player can have it switched off —
        /// it is a choice about your own survivability, not a change to the model.
        /// </summary>
        public static bool OrganCritsAllowed(Player p)
        {
            return p == null || !p.IsYourPlayer || PlateClientConfig.PlayerOrganCrits.Value;
        }

        /// <summary>
        /// Survivability override (config section 7): the chance multiplier for a bleeding
        /// started by a hit on the local player. 1 for everyone else.
        /// </summary>
        public static float BleedChanceFactor(Player p)
        {
            return p != null && p.IsYourPlayer
                ? Mathf.Clamp01(PlateClientConfig.PlayerBleedChance.Value)
                : 1f;
        }

        /// <summary>
        /// The same factor as a single yes/no, for the bleedings the model applies outright
        /// rather than as a chance: the guaranteed light bleeding and the internal ones.
        /// Rolled per event, so a factor of 0.3 means three in ten of them survive.
        /// </summary>
        public static bool BleedRollPasses(Player p)
        {
            var factor = BleedChanceFactor(p);
            if (factor >= 1f)
            {
                return true;
            }

            // System.Random, not UnityEngine.Random: the latter is a native call that does
            // not exist outside the game, and a draw built on it could never be tested.
            // Same reasoning as ShotSpread.NewRng.
            return factor > 0f && BleedRng.NextDouble() < factor;
        }

        private static readonly System.Random BleedRng =
            new System.Random(System.Environment.TickCount);

        /// <summary>Per-category toggle: you / PMC bots / the whole Savage side.</summary>
        public static bool CategoryOn(Player p, bool player, bool pmc, bool scav)
        {
            if (p.IsYourPlayer)
            {
                return player;
            }

            return p.Side == EPlayerSide.Savage ? scav : pmc;
        }

        /// <summary>
        /// Same split for numeric knobs. An unidentified participant falls into the
        /// PMC bucket, matching the "everyone who is not you and not Savage" rule above.
        /// </summary>
        public static float CategoryValue(Player p, float player, float pmc, float scav)
        {
            if (p == null)
            {
                return pmc;
            }

            if (p.IsYourPlayer)
            {
                return player;
            }

            return p.Side == EPlayerSide.Savage ? scav : pmc;
        }

        /// <summary>
        /// How fast blood leaves this participant relative to the model: scales every
        /// bleed and the cardiac output cap together, so the whole loss timeline is
        /// stretched or compressed without changing which wound dominates.
        /// </summary>
        public static float BleedRateMult(Player p)
        {
            return CategoryValue(p, PlateClientConfig.BleedRatePlayer.Value,
                PlateClientConfig.BleedRatePmc.Value,
                PlateClientConfig.BleedRateScav.Value);
        }

        /// <summary>
        /// Internal bleed rate when a body part gets destroyed.
        ///
        /// Only the abdomen qualifies: its vessels (aorta, vena cava, iliacs) bleed into
        /// a cavity nothing in a med pouch can reach. A destroyed limb bleeds from the
        /// femoral or brachial bundle, which is exactly what a tourniquet or a hemostatic
        /// is for — that case is a heavy external bleed instead (see PartDestroyedPostfix),
        /// and the arterial branch of it already lives in the bleed-rate table.
        /// </summary>
        public static float DestroyedPartBleed(EBodyPart part)
        {
            // head/thorax are absent as well — vanilla kills instantly anyway
            return part == EBodyPart.Stomach ? PlateClientConfig.StomachDestroyedBleed.Value : 0f;
        }

        /// <summary>Limbs: a destroyed one bleeds externally, and can be treated.</summary>
        public static bool IsLimb(EBodyPart part)
        {
            return part == EBodyPart.LeftLeg || part == EBodyPart.RightLeg ||
                   part == EBodyPart.LeftArm || part == EBodyPart.RightArm;
        }

        public static void TickAll(float dt)
        {
            foreach (var s in States.Values)
            {
                if (s.Dead || s.Player == null)
                {
                    continue;
                }

                try
                {
                    TickOne(s, dt);
                }
                catch (Exception ex)
                {
                    LogError(ex);
                }
            }
        }

        // --- Raid tally: the acceptance check for the whole zone design ---
        //
        // The combat mortality series this was built against measured 35.2% of deaths at
        // the moment of wounding and 52.1% over the minutes and hours that followed, and
        // of the bleeding that killed the second group, 67.3% came out of the torso
        // against 19.2% junctional and 13.5% from limbs. Those proportions are not an
        // input anywhere in the model — they are what a correctly placed set of zones
        // should produce on its own. So they get counted and printed, and if they come
        // out wrong the zones are wrong.

        private static readonly float[] DrainedByRegion = new float[4];
        private static int _deathsFromWounds;
        private static int _deathsFromBleeding;

        public static void CountDeath(bool fromBleeding)
        {
            if (fromBleeding)
            {
                _deathsFromBleeding++;
            }
            else
            {
                _deathsFromWounds++;
            }
        }

        public static System.Collections.Generic.IEnumerable<string> Report()
        {
            var deaths = _deathsFromWounds + _deathsFromBleeding;
            yield return deaths == 0
                ? "-- deaths: none"
                : $"-- deaths: {_deathsFromWounds} of wounds " +
                  $"({100f * _deathsFromWounds / deaths:0}%), " +
                  $"{_deathsFromBleeding} of blood loss " +
                  $"({100f * _deathsFromBleeding / deaths:0}%) [measured 35/52]";

            var total = 0f;
            foreach (var ml in DrainedByRegion)
            {
                total += ml;
            }

            yield return total < 1f
                ? "-- blood lost: none"
                : $"-- blood lost {total:0} ml: torso {Share(0, total)}, " +
                  $"junction {Share(1, total)}, limbs {Share(2, total)}, " +
                  $"head {Share(3, total)} [measured 67/19/13]";
        }

        private static string Share(int region, float total)
        {
            return $"{100f * DrainedByRegion[region] / total:0}%";
        }

        public static void ResetTally()
        {
            for (var i = 0; i < DrainedByRegion.Length; i++)
            {
                DrainedByRegion[i] = 0f;
            }

            _deathsFromWounds = 0;
            _deathsFromBleeding = 0;
        }

        /// <summary>
        /// One frame of blood leaving the body: what the open wounds ask for, what the
        /// cardiac output lets through, and where it is charged. Free of the clock and the
        /// config so it can be checked at a desk — the caller hands in the rate multiplier,
        /// the internal rate it allows, the pressure term and the cap.
        /// </summary>
        /// <param name="pressureFactor">The wound flow's pressure term, p^gamma — external
        /// bleeds arrive with theirs already applied.</param>
        /// <param name="capMl">What the heart pumps this frame — no wound bleeds more.</param>
        /// <returns>Millilitres that actually left.</returns>
        internal static float Drain(BloodState s, float mult, float internalMlSec,
            float pressureFactor, float capMl, float dt, float[] drainedByRegion)
        {
            // total blood loss per frame is capped by the live cardiac output: no matter
            // how many wounds there are, blood cannot leave faster than the heart pumps it.
            // The cap is scaled by the same multiplier — otherwise a raised bleed rate
            // would do nothing for anyone already bleeding at the physiological ceiling
            var external = 0f;
            for (var i = 0; i < s.PendingExternalMl.Length; i++)
            {
                external += s.PendingExternalMl[i] * mult;
            }

            var internalMl = internalMlSec * pressureFactor * dt;
            var drain = external + internalMl;
            var applied = Mathf.Min(drain, capMl);
            s.Cur = Mathf.Max(0f, s.Cur - applied);

            // What actually came out, charged back to where it came from. Under the cap
            // every source is throttled equally, so the shares are the shares of the rate.
            AttributeDrain(s, applied, drain, mult, drainedByRegion);
            return applied;
        }

        /// <summary>
        /// Charges the blood that actually came out back to where it came from. Under the
        /// cardiac-output cap every source is throttled by the same factor, so each one's
        /// share of the loss is its share of the rate.
        /// </summary>
        private static void AttributeDrain(BloodState s, float applied, float wanted, float mult,
            float[] drainedByRegion)
        {
            var scale = wanted > 1e-6f ? applied / wanted : 0f;

            var externalWanted = 0f;
            for (var i = 0; i < s.PendingExternalMl.Length; i++)
            {
                var ml = s.PendingExternalMl[i] * mult;
                externalWanted += ml;
                drainedByRegion[i] += ml * scale;
                s.PendingExternalMl[i] = 0f;
            }

            // the same blood once more, by body part: the regions answer "torso or limb",
            // these answer "which leg"
            for (var p = 0; p < s.PendingExternalByPart.Length; p++)
            {
                s.LostExternalMl[p] += s.PendingExternalByPart[p] * mult * scale;
                s.PendingExternalByPart[p] = 0f;
            }

            // the internal side arrives as one number; split it across the open bleeds in
            // proportion to their rates as their clots let them through, which is what made
            // it that number
            var internalApplied = (wanted - externalWanted) * scale;
            var flowSum = 0f;
            foreach (var bleed in s.InternalBleeds)
            {
                flowSum += bleed.FlowMlSec;
            }

            if (internalApplied <= 0f || flowSum <= 1e-6f)
            {
                return;
            }

            foreach (var bleed in s.InternalBleeds)
            {
                var share = internalApplied * bleed.FlowMlSec / flowSum;
                drainedByRegion[(int)RegionOf(bleed)] += share;
                s.LostInternalMl[PartSlot(bleed.Part)] += share;
            }
        }

        /// <summary>Where an internal bleed sits, from whichever of the two the source knew.</summary>
        private static Ballistics.BleedRegion RegionOf(InternalBleed bleed)
        {
            if (bleed.Collider.HasValue)
            {
                return Ballistics.WoundBleeding.Region(bleed.Collider.Value);
            }

            switch (bleed.Part)
            {
                case EBodyPart.Head: return Ballistics.BleedRegion.Head;
                case EBodyPart.LeftArm:
                case EBodyPart.RightArm:
                case EBodyPart.LeftLeg:
                case EBodyPart.RightLeg: return Ballistics.BleedRegion.Limb;
                default: return Ballistics.BleedRegion.Torso;
            }
        }

        /// <summary>
        /// The safety-net poll interval for cripple state, jittered between these two so
        /// bots do not all recalculate on the same frame. Named because anything that has
        /// to outlive one poll — a bot's sprint ban is a deadline, not a flag — has to be
        /// able to say so in terms of this rather than by guessing a number.
        /// </summary>
        internal const float CrippleRefreshMinSec = 5f;

        internal const float CrippleRefreshMaxSec = 7f;

        private static void TickOne(BloodState s, float dt)
        {
            // cripples: push model (RequestRefresh on damage/fracture/splint/surgery) +
            // infrequent safety-net polling; jitter desyncs bots across frames
            if (Time.time >= s.NextCrippleCheck)
            {
                s.NextCrippleCheck = Time.time + CrippleRefreshMinSec +
                    UnityEngine.Random.Range(0f, CrippleRefreshMaxSec - CrippleRefreshMinSec);
                var t = PerfTrace.Begin();
                CrippleSystem.Refresh(s);
                ApplyStamina(s);
                PerfTrace.End("cripple.refresh", t);
            }

            // falling while moving on a broken leg — every frame (needs a precise delay)
            var tf = PerfTrace.Begin();
            CrippleSystem.TickFall(s, dt);
            PerfTrace.End("cripple.fall", tf);

            if (s.InternalBleeds.Count > 0 && Time.time >= s.NextHemostaticCheck)
            {
                s.NextHemostaticCheck = Time.time + HemostaticCheckSec;
                ApplyHemostatic(s);
            }

            // the circulation first: what the volume can hold decides the output that caps
            // the drain and the pressure that drives every wound
            var circulation = CirculationTuning();
            var reading = Circulation.Step(ref s.Tone, s.Max > 0f ? s.Cur / s.Max : 0f, dt,
                circulation);
            s.Pressure = reading.Pressure;
            s.Output = reading.Output;

            TakeOffStoppedBleeds(s);
            StepInternalHemostasis(s, dt);

            // read through the toggle and the multiplier rather than the stored rate, so
            // both take effect immediately in F12 instead of after the raid
            var mult = BleedRateMult(s.Player);
            var internalMlSec = InternalAllowed(s.Player) ? s.InternalFlowMlSec * mult : 0f;
            SnapshotParts(s);
            var applied = Drain(s, mult, internalMlSec,
                Circulation.FlowFactor(s.Pressure, PlateClientConfig.WoundFlowExponent.Value),
                PlateClientConfig.CardiacOutputMlSec.Value * s.Output * mult * dt, dt,
                DrainedByRegion);

            // The same number as a rate, low-passed for the HUD: external bleeding lands
            // in bursts, and an unsmoothed reading flickers between zero and a spike.
            var tau = PlateClientConfig.HudRateSmoothing.Value;
            var instant = dt > 1e-6f ? applied / dt : 0f;
            var alpha = tau > 1e-3f ? 1f - Mathf.Exp(-dt / tau) : 1f;
            s.DrainMlSec += (instant - s.DrainMlSec) * alpha;
            TrackParts(s, Time.time, dt, alpha);

            // passive regeneration: only after 5+ s with no external drain and no internal bleeding
            if (internalMlSec <= 0f && Time.time - s.LastExternalDrainAt > 5f && s.Cur < s.Max)
            {
                s.Cur = Mathf.Min(s.Max, s.Cur + PlateClientConfig.PassiveRegenMlMin.Value / 60f * dt);
            }

            // what the failing circulation owes: the collapse clock and the oxygen debt
            var shock = ShockTuning();
            s.CollapseClock = ShockDebt.CollapseClock(s.CollapseClock, s.Pressure, dt, shock);
            s.OxygenDebt = ShockDebt.Accrue(s.OxygenDebt, s.Output, dt, shock);
            var coagulopathic = ShockDebt.Coagulopathic(s.OxygenDebt, shock);
            if (coagulopathic != s.Coagulopathic)
            {
                s.Coagulopathic = coagulopathic;
                HitFeed.PushPanel($"{OverlayHud.NameOf(s.Player)} coagulopathy " +
                                  (coagulopathic ? "ON" : "off") + $": {DebtLine(s, shock)}");
            }

            LogCirculation(s, applied, shock);

            var frac = s.Cur / s.Max;
            var pinned = false;

            // death from blood loss (per category — see the Death from bleeding flags)
            var verdict = ShockDebt.Verdict(frac, PlateClientConfig.DeathThreshold.Value,
                s.CollapseClock, s.OxygenDebt, shock);
            if (verdict != BloodDeath.None)
            {
                if (DeathAllowed(s.Player))
                {
                    s.Dead = true;
                    s.DeathCause = verdict;
                    HitFeed.PushPanel($"{OverlayHud.NameOf(s.Player)} EXSANGUINATED " +
                                      $"({s.Cur:0}/{s.Max:0} ml): {DeathLine(s, shock)}");
                    if (PlateClientConfig.CorpseHealthTab.Value)
                    {
                        VictimLedger.MarkExsanguination(s.Player.ProfileId, s.Cur, s.Max, verdict);
                        LedgerDiagnostics.Death(OverlayHud.NameOf(s.Player), s.Player.ProfileId,
                            "bled out: " + DeathLine(s, shock));
                    }

                    s.Player.ActiveHealthController?.Kill(EDamageType.HeavyBleeding);
                    return;
                }

                // death disabled for this category: the volume is held where the
                // circulation still stands, the clock and the debt stop short of killing,
                // the tier debuffs remain
                var floor = Mathf.Max(PlateClientConfig.DeathThreshold.Value,
                    Circulation.CollapseVolumeShare(circulation));
                if (frac < floor)
                {
                    s.Cur = s.Max * floor;
                    frac = floor;
                }

                s.CollapseClock = 0f;
                s.OxygenDebt = Mathf.Min(s.OxygenDebt, shock.LethalDebtMlKg);
                pinned = true;
                if (!s.DeathSuppressedLogged)
                {
                    s.DeathSuppressedLogged = true;
                    HitFeed.PushPanel($"{OverlayHud.NameOf(s.Player)} {verdict} — death " +
                                      "disabled for this category, pinned");
                }
            }

            if (!pinned)
            {
                s.DeathSuppressedLogged = false; // healed above the threshold — the next pin gets logged again
            }

            // threshold debuffs
            var tier = frac <= PlateClientConfig.ThresholdTier3.Value ? 3
                : frac <= PlateClientConfig.ThresholdTier2.Value ? 2
                : frac <= PlateClientConfig.ThresholdTier1.Value ? 1
                : 0;

            if (tier != s.Tier)
            {
                OnTierChanged(s, tier);
            }

            s.Tier = tier;
            EnforceTierMobility(s, tier);

            if (tier >= 2 && Time.time >= s.NextEffectRefresh)
            {
                s.NextEffectRefresh = Time.time + 4f;
                RefreshTierEffects(s, tier);
            }

            UpdateHeartbeat(s, tier);
        }

        /// <summary>
        /// Takes off the game's effect of every light bleed that died down since the last
        /// tick. Done here and not where the bleed noticed it: that is inside the game's own
        /// effect update, which is walking the list the effect sits in.
        /// </summary>
        private static void TakeOffStoppedBleeds(BloodState s)
        {
            if (s.StoppedBleeds.Count == 0)
            {
                return;
            }

            foreach (var effect in s.StoppedBleeds)
            {
                try
                {
                    (effect as ActiveHealthController.Effect)?.ForceRemove();
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning($"[PLATE] Stopped bleed not removed: {ex.Message}");
                }
            }

            s.StoppedBleeds.Clear();
        }

        /// <summary>
        /// The clot of every open internal bleed at the pressure of this tick, and the
        /// bleeding as their clots let it through. A bleed a hemostatic acted on keeps what
        /// the drug left and is torn by no pressure.
        /// </summary>
        private static void StepInternalHemostasis(BloodState s, float dt)
        {
            var tuning = HemostasisTuning();
            var flow = 0f;
            foreach (var bleed in s.InternalBleeds)
            {
                var wound = bleed.Wound;
                if (wound != null && !bleed.Hemostated)
                {
                    var e = Hemostasis.Step(wound, s.Pressure, dt, tuning, s.Coagulopathic);
                    wound.Share = Hemostasis.Factor(wound, tuning, s.Coagulopathic);
                    LogClot(s, e, bleed.Zone, $"internal {bleed.Source}", wound);
                }

                flow += bleed.FlowMlSec;
            }

            s.InternalFlowMlSec = flow;
        }

        /// <summary>A clot that formed or burst, or a light bleed that stopped — one journal line.</summary>
        internal static void LogClot(BloodState s, ClotEvent e, string where, string what,
            WoundFlow wound)
        {
            switch (e)
            {
                case ClotEvent.Forming:
                    HitFeed.PushPanel($"{OverlayHud.NameOf(s.Player)} clot: {where} {what} " +
                                      $"forming (p {s.Pressure:0.00})");
                    break;
                case ClotEvent.Burst:
                    HitFeed.PushPanel($"{OverlayHud.NameOf(s.Player)} clot: {where} {what} " +
                                      $"burst (p {s.Pressure:0.00})");
                    break;
                case ClotEvent.Stopped:
                    HitFeed.PushPanel($"{OverlayHud.NameOf(s.Player)} bleed stopped: {where} " +
                                      $"{what}, {wound.LostMl:0} ml in {wound.Age:0} s");
                    break;
            }
        }

        /// <summary>How often the circulation is written to the journal while blood is leaving, s.</summary>
        private const float CirculationLogSec = 10f;

        private static void LogCirculation(BloodState s, float appliedMl, in ShockTuning shock)
        {
            if (appliedMl <= 0f || Time.time < s.NextCirculationLog)
            {
                return;
            }

            s.NextCirculationLog = Time.time + CirculationLogSec;
            HitFeed.PushPanel($"{OverlayHud.NameOf(s.Player)} {CirculationLine(s)}, " +
                              DebtLine(s, shock));
        }

        /// <summary><c>circ: V 72% tone 0.86 CO 37 ml/s MAP 0.80 (74 mmHg)</c></summary>
        public static string CirculationLine(BloodState s)
        {
            var volume = s.Max > 0f ? s.Cur / s.Max * 100f : 0f;
            return $"circ: V {volume:0}% tone {s.Tone:0.00} " +
                   $"CO {PlateClientConfig.CardiacOutputMlSec.Value * s.Output:0} ml/s " +
                   $"MAP {s.Pressure:0.00} ({MapMmHg(s.Pressure):0} mmHg)";
        }

        private static string DebtLine(BloodState s, in ShockTuning shock)
        {
            return $"shock debt {s.OxygenDebt:0}/{shock.LethalDebtMlKg:0} ml/kg";
        }

        private static string DeathLine(BloodState s, in ShockTuning shock)
        {
            switch (s.DeathCause)
            {
                case BloodDeath.Collapse:
                    return $"collapse (MAP {s.Pressure:0.00} for {s.CollapseClock:0} s)";
                case BloodDeath.OxygenDebt:
                    return $"oxygen debt ({DebtLine(s, shock)})";
                default:
                    return "volume below the death threshold";
            }
        }

        /// <summary>
        /// Hypovolemic shock (tier 3): sprinting and jumping are impossible until
        /// blood volume recovers above the threshold. Re-applied every tick — the
        /// game and mods may reset the restrictions.
        /// </summary>
        private static void EnforceTierMobility(BloodState s, int tier)
        {
            var mc = s.Player?.MovementContext;
            if (mc == null)
            {
                return;
            }

            var ban = PlateClientConfig.Tier3MovementBan.Value && tier >= 3 && !s.Dead;
            if (ban)
            {
                CrippleSystem.SprintBanned.Add(mc);
                CrippleSystem.JumpBanned.Add(mc);
                mc.EnableSprint(false);
                if (!s.TierMobilityBanned)
                {
                    HitFeed.PushPanel($"{OverlayHud.NameOf(s.Player)} TIER 3: " +
                                      "sprint/jump banned (hypovolemia)");
                }

                s.TierMobilityBanned = true;
            }
            else if (s.TierMobilityBanned)
            {
                s.TierMobilityBanned = false;

                // leave alone the bans held by the cripple system (fracture/destroyed part)
                if (!s.Crippled)
                {
                    CrippleSystem.SprintBanned.Remove(mc);
                }

                if (!s.JumpBanned)
                {
                    CrippleSystem.JumpBanned.Remove(mc);
                }
            }
        }

        /// <summary>
        /// The vanilla critical-state package (LowEdgeHealth: heartbeat + desaturation)
        /// for the own player at tier >= 2. The effect's self-removal is muted by the
        /// BloodPatches.LowEdgeKeepAlivePrefix prefix while we hold the handle.
        /// </summary>
        private static void UpdateHeartbeat(BloodState s, int tier)
        {
            if (!s.Player.IsYourPlayer)
            {
                return; // screen/sound effects only exist for your own camera
            }

            var wantOn = tier >= 2 && PlateClientConfig.HeartbeatAtTier2.Value;
            if (wantOn && s.LowEdgeHandle == null)
            {
                var ahc = s.Player.ActiveHealthController;
                var effType = PatchTargets.LowEdgeHealthEffect;
                if (ahc == null || effType == null || PatchTargets.Health_AddEffect == null)
                {
                    return;
                }

                _addLowEdge ??= PatchTargets.Health_AddEffect.MakeGenericMethod(effType);
                s.LowEdgeHandle = _addLowEdge.Invoke(ahc,
                    new object[] { EBodyPart.Head, null, null, null, 1f, null });
                HitFeed.PushPanel("YOU heartbeat ON (LowEdgeHealth held by blood)");
            }
            else if (!wantOn && s.LowEdgeHandle != null)
            {
                ReleaseHeartbeat(s);
            }
        }

        private static void ReleaseHeartbeat(BloodState s)
        {
            try
            {
                _forceRemove ??= PatchTargets.EffectBase?.GetMethod("ForceRemove");
                _forceRemove?.Invoke(s.LowEdgeHandle, null);
                HitFeed.PushPanel("YOU heartbeat OFF");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[PLATE] heartbeat release: {ex.Message}");
            }
            finally
            {
                s.LowEdgeHandle = null;
            }
        }

        /// <summary>Whether the blood system holds this controller's LowEdgeHealth (for the keep-alive prefix).</summary>
        public static bool IsHeldLowEdge(object effectInstance)
        {
            foreach (var s in States.Values)
            {
                if (ReferenceEquals(s.LowEdgeHandle, effectInstance))
                {
                    return true;
                }
            }

            return false;
        }

        private static MethodInfo _addLowEdge;
        private static MethodInfo _forceRemove;

        /// <summary>
        /// Single point for applying the stamina penalty: blood loss and cripples
        /// compete for one vanilla coefficient — take the worst.
        /// </summary>
        private static void ApplyStamina(BloodState s)
        {
            var ahc = s.Player?.ActiveHealthController;
            if (ahc == null)
            {
                return;
            }

            var byTier = s.Tier switch
            {
                3 => 0.45f,
                2 => 0.65f,
                1 => 0.85f,
                _ => 1f,
            };
            var byCripple = s.Crippled ? PlateClientConfig.CrippleStaminaCoeff.Value : 1f;
            ahc.SetStaminaCoeff(Mathf.Min(byTier, byCripple));
        }

        private static void OnTierChanged(BloodState s, int newTier)
        {
            var ahc = s.Player.ActiveHealthController;
            if (ahc == null)
            {
                return;
            }

            s.Tier = newTier;
            ApplyStamina(s);

            var map = MapMmHg(s.Pressure);
            HitFeed.PushPanel($"{OverlayHud.NameOf(s.Player)} MAP {map:0} mmHg ({s.Cur:0} ml) " +
                              $"-> tier {newTier}" +
                              (s.InternalBleeds.Count > 0 ? $", internal: {InternalSummary(s)}" : ""));
            HitFeed.PushPanel($"  {CirculationLine(s)}");
            if (!s.Player.IsYourPlayer)
            {
                HitFeed.PushFloat(s.Player.ProfileId, s.Player.Position + Vector3.up * 1.6f,
                    $"MAP {map:0}", new Color(0.85f, 0.2f, 0.2f));
            }
        }

        private static void RefreshTierEffects(BloodState s, int tier)
        {
            var ahc = s.Player.ActiveHealthController;
            if (ahc == null)
            {
                return;
            }

            // ATLS class III: tremor + tunnel vision + fatigue (StaminaZero — disrupted breathing)
            AddEffect(ahc, ref _addTremor, PatchTargets.TremorEffect, 6f, 1f);
            AddEffect(ahc, ref _addTunnelVision, PatchTargets.TunnelVisionEffect, 6f,
                tier >= 3 ? 1f : 0.6f);
            if (PlateClientConfig.FatigueAtTier2.Value)
            {
                ahc.AddStaminaZeroffect(6f);
            }

            // ATLS class III-IV: continuous concussion (5 s with a 4 s refresh cycle — no gaps)
            if (tier >= 3 && PlateClientConfig.ContusionTier3Strength.Value > 0f)
            {
                ahc.DoContusion(5f, PlateClientConfig.ContusionTier3Strength.Value);
            }
        }

        /// <summary>AddEffect for protected effects via generic reflection (cached per type).</summary>
        private static void AddEffect(ActiveHealthController ahc, ref MethodInfo cache,
            Type effectType, float workTime, float strength)
        {
            if (effectType == null || PatchTargets.Health_AddEffect == null)
            {
                return;
            }

            cache ??= PatchTargets.Health_AddEffect.MakeGenericMethod(effectType);
            cache.Invoke(ahc, new object[] { EBodyPart.Head, null, workTime, null, strength, null });
        }

        private static float _lastErrorLogged;

        private static void LogError(Exception ex)
        {
            if (Time.unscaledTime - _lastErrorLogged < 5f)
            {
                return;
            }

            _lastErrorLogged = Time.unscaledTime;
            Plugin.Log.LogError($"[PLATE] Blood tick: {ex}");
        }
    }
}
