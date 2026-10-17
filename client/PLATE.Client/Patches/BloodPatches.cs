using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using EFT;
using EFT.Ballistics;
using EFT.HealthSystem;
using HarmonyLib;
using PLATE.Client.Blood;
using UnityEngine;

namespace PLATE.Client.Patches
{
    /// <summary>
    /// Blood system inputs.
    /// 1. Bleeding.RegularUpdate — a vanilla bleeding tick -> ml/s drain from the
    ///    flow-rate table (body part, type), self-limited by hypotension.
    /// 2. ActiveHealthController.ApplyDamage — guaranteed LightBleeding for any
    ///    penetrating wound with damage above the threshold.
    /// 3. DestroyBodyPart — internal bleeding for the abdomen, heavy external for a limb.
    /// 4. Kill — removes the target from tracking.
    /// </summary>
    internal static class BloodPatches
    {
        /// <summary>Transfusion item tpl — kept in sync with PLATE.Server.TransfusionItem.</summary>
        public const string TransfusionTpl = "b100d0000000000000000001";

        /// <summary>Perfotoran — the game's stimulant modelled on Perftoran, a perfluorocarbon
        /// blood substitute: a hemostatic to the game, a volume to the body.</summary>
        public const string PerfotoranTpl = "637b6251104668754b72f8f9";

        /// <summary>Blood volume one use of this item puts back, ml; 0 for everything that
        /// is not a volume.</summary>
        private static float VolumeRestoredBy(EFT.InventoryLogic.Item item)
        {
            var tpl = item?.TemplateId.ToString();
            if (tpl == TransfusionTpl)
            {
                return PlateClientConfig.TransfusionMlPerUse.Value;
            }

            return tpl == PerfotoranTpl ? PlateClientConfig.PerfotoranVolumeMl.Value : 0f;
        }

        public static void Apply(Harmony harmony)
        {
            PatchSafe(harmony, PatchTargets.Bleeding_RegularUpdate, nameof(BleedingTickPostfix));
            PatchSafe(harmony, PatchTargets.Health_ApplyDamage, nameof(GuaranteedBleedPostfix));
            PatchSafe(harmony, PatchTargets.Health_DestroyBodyPart, nameof(PartDestroyedPostfix));
            PatchSafe(harmony, PatchTargets.Health_Kill, nameof(KillPostfix));
            PatchSafe(harmony, PatchTargets.Health_DoMedEffect, nameof(MedEffectPostfix));
            PatchSafe(harmony, PatchTargets.Health_CanApplyItem, nameof(TransfusionCanApplyPostfix));

            // the local player applies items via ApplyItem (both overloads);
            // DoMedEffect is called only by observed controllers (bots)
            var applyItemHooks = 0;
            foreach (var target in PatchTargets.Health_ApplyItemOverloads)
            {
                try
                {
                    harmony.Patch(target, postfix: new HarmonyMethod(typeof(BloodPatches),
                        nameof(TransfusionApplyItemPostfix)));
                    PatchStats.Track(harmony, target, ApplyItemLabel(target));
                    applyItemHooks++;
                }
                catch (Exception ex)
                {
                    PatchStats.MarkFailed(target, ApplyItemLabel(target), ex.Message);
                    Plugin.Log.LogError(
                        $"[PLATE] Blood: ApplyItem patch failed on " +
                        $"{target.DeclaringType?.FullName}.{target.Name}: {ex}");
                }
            }

            // no hook at all means the transfusion item silently does nothing in raid —
            // loud, because it looks like a broken item rather than a broken patch
            if (applyItemHooks == 0)
            {
                PatchStats.MarkFailed(null, "ApplyItem", "no concrete implementation patched");
                Plugin.Log.LogError(
                    "[PLATE] Blood: no ApplyItem hook applied — the blood bag will NOT work. " +
                    "Health controller layout changed; the patch targets need re-resolving.");
            }

            // push signals for cripple recalculation (the 5-7 s safety polling picks up anything missed)
            PatchSafe(harmony, PatchTargets.Health_DoFracture, nameof(FracturePushPostfix));
            PatchSafe(harmony, PatchTargets.EffectBase_Removed, nameof(EffectRemovedPushPostfix));
            PatchSafe(harmony, PatchTargets.Health_RestoreBodyPart, nameof(RestorePushPostfix));
            PatchSafe(harmony, PatchTargets.Health_FullRestoreBodyPart, nameof(RestorePushPostfix));

            // keep-alive for a LowEdgeHealth held by the blood system (tier 2+ heartbeat):
            // the vanilla tick self-removes the effect once total HP >= StartCommonHealth
            if (PatchTargets.LowEdge_RegularUpdate != null)
            {
                try
                {
                    harmony.Patch(PatchTargets.LowEdge_RegularUpdate,
                        prefix: new HarmonyMethod(typeof(BloodPatches), nameof(LowEdgeKeepAlivePrefix)));
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError($"[PLATE] Blood: LowEdge keep-alive patch failed: {ex.Message}");
                }
            }
        }

        /// <summary>Distinguishes the two ApplyItem overloads, which share a patch.</summary>
        private static string ApplyItemLabel(MethodBase target) =>
            $"ApplyItem[{target.DeclaringType?.Name}." +
            $"{string.Join(",", target.GetParameters().Select(p => p.ParameterType.Name))}]";

        private static bool LowEdgeKeepAlivePrefix(object __instance)
        {
            var t = PerfTrace.Begin();
            // false = skip the vanilla tick (do not let the effect remove itself)
            // while the blood system is holding it
            var result = Off || !PlateBloodManager.IsHeldLowEdge(__instance);
            PerfTrace.End("lowedge.tick", t);
            return result;
        }

        private static void PatchSafe(Harmony harmony, MethodBase target, string postfixName)
        {
            if (target == null)
            {
                PatchStats.MarkFailed(null, postfixName, "target not resolved");
                Plugin.Log.LogError($"[PLATE] Blood: target for {postfixName} not resolved, skipped");
                return;
            }

            try
            {
                harmony.Patch(target, postfix: new HarmonyMethod(typeof(BloodPatches), postfixName));
                PatchStats.Track(harmony, target, postfixName);
            }
            catch (Exception ex)
            {
                PatchStats.MarkFailed(target, postfixName, ex.Message);
                Plugin.Log.LogError($"[PLATE] Blood: failed to patch {target.Name}: {ex}");
            }
        }

        private static bool Off => !PlateClientConfig.BloodEnabled.Value;

        // --- 1. Drain from vanilla bleedings ---

        /// <summary>The wound behind a specific effect: its class and resting rate are decided
        /// on the first tick, its clot (or its dying down) is stepped on every one.</summary>
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, WoundFlow>
            EffectRateCache = new System.Runtime.CompilerServices.ConditionalWeakTable<object, WoundFlow>();

        private static void BleedingTickPostfix(ActiveHealthController.Bleeding __instance,
            float deltaTime)
        {
            PatchStats.Hit(nameof(BleedingTickPostfix));
            if (Off)
            {
                return;
            }

            try
            {
                var player = __instance.HealthController?.Player;
                if (player == null)
                {
                    return;
                }

                var state = PlateBloodManager.GetOrCreate(player);
                if (state == null || state.Dead)
                {
                    return;
                }

                if (!EffectRateCache.TryGetValue(__instance, out var wound))
                {
                    wound = ResolveWound(__instance, state, player);
                    EffectRateCache.Add(__instance, wound);
                }

                if (wound.Stopped)
                {
                    return; // died down; the tick takes the effect off
                }

                // the wound's own hemostasis at the pressure of the last circulation tick
                var tuning = PlateBloodManager.HemostasisTuning();
                var clot = Hemostasis.Step(wound, state.Pressure, deltaTime, tuning,
                    state.Coagulopathic);
                wound.Share = Hemostasis.Factor(wound, tuning, state.Coagulopathic);

                // the region this bleed sits in: the wound collider if the shot that
                // caused it is still remembered, otherwise what the body part says
                var region = state.LastHitCollider.TryGetValue(__instance.BodyPart, out var mark)
                    ? Ballistics.WoundBleeding.Region(mark.Collider)
                    : RegionOfPart(__instance.BodyPart);

                var ml = wound.RateMlSec * wound.Share * deltaTime *
                         Circulation.FlowFactor(state.Pressure,
                             PlateClientConfig.WoundFlowExponent.Value);
                wound.LostMl += ml;
                PlateBloodManager.QueueExternalDrain(player, ml, region, __instance.BodyPart);

                if (clot != ClotEvent.None)
                {
                    PlateBloodManager.LogClot(state, clot, __instance.BodyPart.ToString(),
                        wound.Class == WoundClass.Ooze ? "light" : "heavy", wound);
                }

                if (wound.Stopped)
                {
                    state.StoppedBleeds.Add(__instance);
                }
            }
            catch (Exception ex)
            {
                LogError(nameof(BleedingTickPostfix), ex);
            }
        }

        /// <summary>
        /// The wound behind an effect, decided on its first tick. A light bleed is an ooze
        /// whose stop time follows the damage of the last hit on its part (none on record —
        /// the shortest); a heavy bleed is an opened vessel at its part's rate, or at the
        /// femoral's when the hit's channel crossed the artery.
        /// </summary>
        private static WoundFlow ResolveWound(ActiveHealthController.Bleeding effect,
            Blood.BloodState state, EFT.Player player)
        {
            var part = effect.BodyPart;
            var isHeavy = effect.GetType().Name == "HeavyBleeding";
            if (!isHeavy)
            {
                var damage = state.LastHitDamage.TryGetValue(part, out var hp) ? hp : 0f;
                return new WoundFlow
                {
                    Class = WoundClass.Ooze,
                    RateMlSec = PlateClientConfig.BleedLight.Value,
                    StopAfterSec = Hemostasis.OozeStopSeconds(damage,
                        PlateBloodManager.HemostasisTuning()),
                };
            }

            return new WoundFlow { Class = WoundClass.Vessel, RateMlSec = HeavyRate(part, state, player) };
        }

        /// <summary>The femoral's rate: its resting flow opened up.</summary>
        internal static float FemoralRateMlSec =>
            PlateClientConfig.FemoralRestingFlowMlSec.Value * PlateClientConfig.OpenVesselFlowGain.Value;

        private static float HeavyRate(EBodyPart part, Blood.BloodState state, EFT.Player player)
        {
            // the femoral or an iliac artery: the wound channel that opened this bleed
            // crossed the vessel's zone (OrganZones) — geometry decided it, there is no roll
            if (state.ArteryOpenedAt.TryGetValue(part, out var openedAt) &&
                Time.time - openedAt < ArteryWindowSec)
            {
                var name = part == EBodyPart.Stomach ? "ILIAC ARTERY" : "FEMORAL ARTERY";
                Overlay.HitFeed.PushPanel(
                    $"{Overlay.OverlayHud.NameOf(player)} {name} " +
                    $"— {FemoralRateMlSec:0} ml/s");
                Overlay.HitFeed.PushFloat(player.ProfileId,
                    player.Position + UnityEngine.Vector3.up * 1.75f,
                    name, new UnityEngine.Color(1f, 0.1f, 0.1f));
                return FemoralRateMlSec;
            }

            switch (part)
            {
                case EBodyPart.LeftLeg:
                case EBodyPart.RightLeg:
                    return PlateClientConfig.BleedHeavyLeg.Value;

                case EBodyPart.Stomach:
                    return PlateClientConfig.BleedHeavyTorso.Value;

                case EBodyPart.LeftArm:
                case EBodyPart.RightArm:
                    return PlateClientConfig.BleedHeavyArm.Value;

                default:
                    return PlateClientConfig.BleedHeavyTorso.Value;
            }
        }

        /// <summary>
        /// Fallback when the wound that opened this bleed is no longer remembered. The
        /// legs are the awkward case: a thigh is junctional and a calf is not, and the
        /// part alone cannot tell them apart — junction is the safer read, since that is
        /// where the vessel that made it a heavy bleed most likely was.
        /// </summary>
        private static Ballistics.BleedRegion RegionOfPart(EBodyPart part)
        {
            switch (part)
            {
                case EBodyPart.Head: return Ballistics.BleedRegion.Head;
                case EBodyPart.LeftArm:
                case EBodyPart.RightArm: return Ballistics.BleedRegion.Limb;
                case EBodyPart.LeftLeg:
                case EBodyPart.RightLeg: return Ballistics.BleedRegion.Junction;
                default: return Ballistics.BleedRegion.Torso;
            }
        }

        /// <summary>
        /// How long after the hit a heavy bleed in the same part is still that hit's: the
        /// game adds the effect within the same damage event, the slack covers a frame or
        /// two of reordering and nothing more.
        /// </summary>
        private const float ArteryWindowSec = 3f;

        /// <summary>
        /// An artery the wound channel crossed (the femoral or an iliac zone): the heavy
        /// bleed of this wound is certain, not the game's roll on a probability — which a
        /// chance of one does not make certain. A part already bleeding heavily has its
        /// bleed re-rated: the rate is decided once per effect, and the one it had was a
        /// vein's. The player's own bleeding chance (section 7) still applies.
        /// </summary>
        private static void OpenArtery(ActiveHealthController ahc, EFT.Player player,
            EBodyPart bodyPart, DamageInfo damageInfo)
        {
            if (damageInfo.BleedBlock)
            {
                return;
            }

            var heavy = ahc.FindExistingEffect<IHeavyBleeding>(bodyPart);
            if (heavy != null)
            {
                // asked again on its next tick, with the artery now on record
                EffectRateCache.Remove(heavy);
                Overlay.HitFeed.PushHit(player, $"  artery: {bodyPart} heavy bleed re-rated");
                return;
            }

            if (!PlateBloodManager.BleedRollPasses(player))
            {
                return;
            }

            ahc.DoBleed(true, bodyPart);
            Overlay.HitFeed.PushHit(player, $"  artery: {bodyPart} heavy bleed opened");
        }

        // --- 2. Guaranteed light bleeding on a penetrating wound ---

        private static void GuaranteedBleedPostfix(ActiveHealthController __instance,
            EBodyPart bodyPart, float damage, DamageInfo damageInfo, float __result)
        {
            PatchStats.Hit(nameof(GuaranteedBleedPostfix));
            if (Off || damageInfo.BlockedBy.HasValue)
            {
                return;
            }

            // bleedings still call ApplyDamage every tick with zero damage (their HP
            // damage is disabled — the blood system drains volume instead), and logging
            // those turned a third of the journal into unchanged repeats
            if (damage > 0f)
            {
                LogHealthAfterHit(__instance);
            }

            var dt = damageInfo.DamageType;
            if (dt == EDamageType.Explosion)
            {
                TryBlastBarotrauma(__instance, bodyPart, __result > 0f ? __result : damage);
                return;
            }

            // penetrating wounds: bullets, grenade and landmine fragments
            if (dt != EDamageType.Bullet && dt != EDamageType.GrenadeFragment &&
                dt != EDamageType.Landmine)
            {
                return;
            }

            try
            {
                var player = __instance.Player;
                var state = PlateBloodManager.GetOrCreate(player);
                if (state == null || state.Dead)
                {
                    return;
                }

                // remember the wound collider — it decides the region of the bleed this
                // hit opens
                state.LastHitCollider[bodyPart] = (damageInfo.BodyPartColliderType, Time.time);

                // push: the damage may have destroyed the part — recalculate cripples on the next tick
                state.NextCrippleCheck = 0f;

                // a femoral or iliac artery the channel crossed on this very hit
                if (state.ArteryOpenedFrame.TryGetValue(bodyPart, out var openedFrame) &&
                    openedFrame == Time.frameCount)
                {
                    OpenArtery(__instance, player, bodyPart, damageInfo);
                }

                var applied = __result > 0f ? __result : damage;

                // the size of the wound, for how long the light bleed it opens takes to stop
                state.LastHitDamage[bodyPart] = applied;

                // fracture: P = P(bone hit | collider) * ramp over the bullet's energy
                TryBoneFracture(__instance, bodyPart, damageInfo, applied);

                if (applied <= PlateClientConfig.GuaranteedBleedMinDamage.Value)
                {
                    return;
                }

                // at most once per 5 seconds per part — vanilla keeps one effect per
                // part, repeated DoBleed calls are pointless
                if (state.LastGuaranteedBleedAt.TryGetValue(bodyPart, out var last) &&
                    Time.time - last < 5f)
                {
                    return;
                }

                // section 7: the guaranteed light bleeding is not a chance in the model,
                // so the player's factor is rolled against it here
                if (!PlateBloodManager.BleedRollPasses(player))
                {
                    return;
                }

                // never over a heavy bleed: the game's light bleed starts by removing every
                // bleed on the part, so a guaranteed light one put on top of a heavy one
                // replaced it — an opened artery came out of the hit as a light bleed
                if (__instance.FindExistingEffect<IHeavyBleeding>(bodyPart) != null)
                {
                    return;
                }

                state.LastGuaranteedBleedAt[bodyPart] = Time.time;
                __instance.DoBleed(false, bodyPart);
            }
            catch (Exception ex)
            {
                LogError(nameof(GuaranteedBleedPostfix), ex);
            }
        }

        private static readonly Dictionary<string, int> LastHealthLogFrame =
            new Dictionary<string, int>();

        private static readonly EBodyPart[] HealthParts =
        {
            EBodyPart.Head, EBodyPart.Chest, EBodyPart.Stomach,
            EBodyPart.LeftArm, EBodyPart.RightArm, EBodyPart.LeftLeg, EBodyPart.RightLeg,
        };

        /// <summary>
        /// Where the target's health actually stands after a hit. Without it a report of
        /// "he ate ten rounds" cannot be told apart from "the rounds landed somewhere
        /// that does not kill" — the damage numbers alone do not say which. One line per
        /// victim per frame: a single shot walks several colliders and would otherwise
        /// print a wall.
        /// </summary>
        private static void LogHealthAfterHit(ActiveHealthController ahc)
        {
            var player = ahc?.Player;
            if (player?.ProfileId == null)
            {
                return;
            }

            var frame = Time.frameCount;
            if (LastHealthLogFrame.TryGetValue(player.ProfileId, out var last) && last == frame)
            {
                return;
            }

            LastHealthLogFrame[player.ProfileId] = frame;

            var sb = new System.Text.StringBuilder();
            sb.Append("  HP ").Append(Overlay.OverlayHud.NameOf(player)).Append(':');

            var cur = 0f;
            var max = 0f;
            foreach (var part in HealthParts)
            {
                var h = ahc.GetBodyPartHealth(part);
                cur += h.Current;
                max += h.Maximum;
                if (h.Current < h.Maximum)
                {
                    sb.Append(' ').Append(part).Append(' ')
                        .Append(h.Current.ToString("0")).Append('/')
                        .Append(h.Maximum.ToString("0"));
                }
            }

            sb.Append("  = ").Append(cur.ToString("0")).Append('/').Append(max.ToString("0"));
            Overlay.HitFeed.PushPanel(sb.ToString());
        }

        /// <summary>Timestamp of the last barotrauma roll per player (an explosion hits
        /// several body parts in one frame — one roll per blast).</summary>
        private static readonly Dictionary<string, float> LastBlastRoll =
            new Dictionary<string, float>();

        /// <summary>
        /// Blast-wave barotrauma: a close detonation (high Explosion damage) gives a
        /// chance of internal bleeding, ramping from MinDamage to FullDamage.
        /// </summary>
        private static void TryBlastBarotrauma(ActiveHealthController ahc, EBodyPart bodyPart,
            float applied)
        {
            if (!PlateClientConfig.BlastBarotrauma.Value ||
                applied < PlateClientConfig.BlastInternalMinDamage.Value ||
                PlateClientConfig.BlastInternalMlSec.Value <= 0f)
            {
                return;
            }

            try
            {
                var player = ahc.Player;
                var state = PlateBloodManager.GetOrCreate(player);
                if (state == null || state.Dead || player?.ProfileId == null)
                {
                    return;
                }

                if (LastBlastRoll.TryGetValue(player.ProfileId, out var last) &&
                    Time.time - last < 1f)
                {
                    return; // this blast has already been rolled (another body part)
                }

                LastBlastRoll[player.ProfileId] = Time.time;

                var min = PlateClientConfig.BlastInternalMinDamage.Value;
                var full = Mathf.Max(PlateClientConfig.BlastInternalFullDamage.Value, min + 1f);
                var p = Mathf.Clamp01((applied - min) / (full - min));
                if (UnityEngine.Random.value < p)
                {
                    PlateBloodManager.AddInternal(player, PlateClientConfig.BlastInternalMlSec.Value,
                        EInternalBleedSource.Blast, bodyPart);
                    Overlay.HitFeed.PushPanel(
                        $"{Overlay.OverlayHud.NameOf(player)} BLAST BAROTRAUMA " +
                        $"(dmg {applied:0}, p={p:0.00}) -> internal bleed");
                }
            }
            catch (Exception ex)
            {
                LogError(nameof(TryBlastBarotrauma), ex);
            }
        }

        /// <summary>
        /// Our own fracture roll instead of the vanilla damage curve:
        /// P = P(bone | collider) * clamp01((E - Emin)/(Efull - Emin)).
        /// If the ballistics code already rolled bone for this hit
        /// (IsPenetratedPrefix: stopped-by-bone), consume its result — the bone hit
        /// and the bullet stop stay consistent; only the energy ramp remains here.
        /// The vanilla bullet fracture roll is zeroed on the server (BloodGlobals).
        /// </summary>
        private static void TryBoneFracture(ActiveHealthController ahc, EBodyPart bodyPart,
            DamageInfo damageInfo, float applied)
        {
            var collider = ResolveWoundSegment(bodyPart, damageInfo);
            var bone = BoneChance(collider);
            if (bone <= 0f)
            {
                return; // torso or head — bullet fractures only on limbs, like vanilla
            }

            // A blacked-out limb is one that has stopped doing its job, not one that has
            // left the body — nobody carries it to the surgeon in a bag. So it still has a
            // bone in it, that bone has already been hit, and the tissue that was bracing
            // it is gone: the next round through it breaks it more easily, not less.
            // Vanilla disagrees and refuses outright (see ApplyFracture), which is why the
            // roll has to be told about it here rather than left to DoFracture.
            var destroyed = ahc.GetBodyPartHealth(bodyPart, false).Current <= 0f;

            if (Blood.CrippleSystem.HasActiveFracture(ahc, bodyPart))
            {
                return; // already fractured — nothing to roll, so it is not a roll
            }

            _fractureRolls++;
            if (destroyed)
            {
                _fractureOnDestroyed++;
            }

            var e = BallisticsPatches.ShotEnergyThisFrame;
            if (e <= 0f)
            {
                // fallback if the ballistics module is disabled: energy from damage
                e = applied * 35f;
            }

            var eMin = PlateClientConfig.FractureEnergyMin.Value;
            var ramp = Mathf.Clamp01((e - eMin) /
                Mathf.Max(PlateClientConfig.FractureEnergyFull.Value - eMin, 1f));

            // The multipliers ride on the ramp, and the clamp closes over both, before the
            // two paths below diverge. Doing it after instead made them disagree: in the
            // shared-roll path the bone term is already spent upstream, so the clamp bit a
            // bare ramp, while the joint path clamped the whole product — a factor of two
            // apart at rifle energies, where the clamp is the only thing doing any work.
            //
            // What a wrecked limb changes is how easily the bone that was found gives way,
            // not how often the bullet finds it: that roll happens upstream, where the
            // limb's state is not known.
            if (destroyed)
            {
                ramp *= PlateClientConfig.FractureDestroyedMult.Value;
            }

            ramp *= PlateBloodManager.CategoryValue(ahc.Player,
                PlateClientConfig.FractureChanceMultPlayer.Value,
                PlateClientConfig.FractureChanceMultPmc.Value,
                PlateClientConfig.FractureChanceMultScav.Value);

            ramp = Mathf.Clamp01(ramp);

            // What this roll was worth before any dice were read, so the report can say
            // what it should have produced next to what it did. Always bone·ramp, in both
            // paths: where the bone roll was made upstream it still happened with that
            // probability, and a roll that returns below because the bone was missed is a
            // roll that was worth this much and came up empty. Sum against fired, and a
            // probability that does not match its own outcomes says so within one raid
            // instead of needing two to be compared — which they cannot honestly be, since
            // the mix of energies and wrecked limbs is never the same twice.
            _fractureExpected += bone * ramp;

            float p;
            if (BallisticsPatches.TryGetBoneHit(collider, out var boneHit))
            {
                if (!boneHit)
                {
                    return; // bone not hit (the shared ballistics roll)
                }

                p = ramp; // bone is hit — only energy decides the fracture
            }
            else
            {
                p = bone * ramp; // no prior ballistics roll — joint roll as before
            }

            if (p > 0f && UnityEngine.Random.value < p)
            {
                ApplyFracture(ahc, bodyPart, destroyed);
                _fractureFired++;
                Overlay.HitFeed.PushPanel($"  bone fracture {bodyPart} ({collider}, {e:0}J, " +
                    $"p={p:0.00}{(destroyed ? ", limb blacked" : "")})");
            }
        }

        /// <summary>
        /// Vanilla's <c>DoFracture</c> walks four guards before it adds anything: alive,
        /// damage coefficient above zero, the part is one of the four limbs, and the part
        /// is not destroyed. The first three the mod agrees with. The fourth encodes a
        /// reading of "blacked out" the mod does not share — that the limb is gone rather
        /// than wrecked — so for that one case the effect is added the same way the game
        /// adds it, straight through <c>AddEffect</c>, which carries no such guard.
        ///
        /// A live limb still goes through <c>DoFracture</c>. Departing from vanilla only
        /// where vanilla would refuse keeps the normal path normal, and anything else in
        /// the game or in another mod that fractures a limb still gets the stock rules.
        /// The argument list mirrors the one vanilla passes — a zero delay and defaults
        /// for the rest — so the two produce the same effect.
        /// </summary>
        private static void ApplyFracture(ActiveHealthController ahc, EBodyPart bodyPart,
            bool destroyed)
        {
            if (!destroyed)
            {
                ahc.DoFracture(bodyPart);
                return;
            }

            Blood.EffectUtil.Add(ahc, PatchTargets.FractureEffect, bodyPart,
                delay: 0f, workTime: null, residue: null, strength: null);

            // DoFracture is what the cripple state listens to; going around it means
            // saying so, or the jump ban waits for the next poll
            PlateBloodManager.RequestRefresh(ahc.Player);
        }

        /// <summary>
        /// Which limb segment the wound is in. A thigh is not a calf and an upper arm is
        /// not a forearm — they carry different bones and so different odds — but only the
        /// ballistics side knows which of them the bullet went into: it reads the collider
        /// the shot actually struck. <see cref="DamageInfo"/> carries a field of the same
        /// name and it does not arrive usable here; over a raid of 1625 limb hits the
        /// fracture roll fired exactly zero times, and the only gate that can swallow all
        /// of them is this one returning a segment with no bone chance. The other two
        /// cannot: the shared bone roll takes at most its own 35%, and the "already
        /// fractured" check is honest — on a limb still above zero one fracture blocks
        /// every later roll on it, which is exactly what the next raid's journal showed.
        ///
        /// So ask the ballistics side first, take DamageInfo only if it names a limb, and
        /// otherwise fall back to the body part — which is always right — reading it as the
        /// limb's proximal segment, the larger of the two and so the likelier to be hit.
        /// </summary>
        private static EBodyPartColliderType ResolveWoundSegment(EBodyPart bodyPart,
            DamageInfo damageInfo)
        {
            if (BallisticsPatches.TryGetHitCollider(out var struck) && BoneChance(struck) > 0f)
            {
                return struck;
            }

            if (BoneChance(damageInfo.BodyPartColliderType) > 0f)
            {
                return damageInfo.BodyPartColliderType;
            }

            switch (bodyPart)
            {
                case EBodyPart.LeftArm:
                    return EBodyPartColliderType.LeftUpperArm;
                case EBodyPart.RightArm:
                    return EBodyPartColliderType.RightUpperArm;
                case EBodyPart.LeftLeg:
                    return EBodyPartColliderType.LeftThigh;
                case EBodyPart.RightLeg:
                    return EBodyPartColliderType.RightThigh;
                default:
                    return EBodyPartColliderType.None;
            }
        }

        // per-raid tally: a roll that never fires looks exactly like a roll that is never
        // reached, and telling those apart took a whole raid's journal once already. The
        // third counter is there because the second thing this mechanism did wrong was to
        // fire and leave nothing behind, which reads as success in any report that only
        // counts rolls.
        private static int _fractureRolls;
        private static int _fractureFired;
        private static int _fractureOnDestroyed;
        private static float _fractureExpected;

        public static IEnumerable<string> FractureReport()
        {
            yield return $"-- bone fractures: {_fractureFired} fired, {_fractureExpected:0.0} " +
                         $"expected of {_fractureRolls} rolls, {_fractureOnDestroyed} on a " +
                         $"blacked limb";
        }

        public static void ResetFractureTally()
        {
            _fractureRolls = 0;
            _fractureFired = 0;
            _fractureOnDestroyed = 0;
            _fractureExpected = 0f;
        }

        internal static float BoneChance(EBodyPartColliderType collider)
        {
            switch (collider)
            {
                case EBodyPartColliderType.LeftThigh:
                case EBodyPartColliderType.RightThigh:
                    return PlateClientConfig.BoneChanceThigh.Value;
                case EBodyPartColliderType.LeftCalf:
                case EBodyPartColliderType.RightCalf:
                    return PlateClientConfig.BoneChanceCalf.Value;
                case EBodyPartColliderType.LeftUpperArm:
                case EBodyPartColliderType.RightUpperArm:
                    return PlateClientConfig.BoneChanceUpperArm.Value;
                case EBodyPartColliderType.LeftForearm:
                case EBodyPartColliderType.RightForearm:
                    return PlateClientConfig.BoneChanceForearm.Value;
                default:
                    return 0f; // torso/head — bullet fractures only on limbs (like vanilla)
            }
        }

        // --- 3. Destroyed body part = a major vessel is open ---

        /// <summary>
        /// A destroyed part means its vascular bundle is gone, but where that blood ends
        /// up decides whether anything can be done about it.
        ///
        /// The abdomen bleeds into a cavity — internal, and the raid has no answer to it.
        /// A limb bleeds out of a hole in the open: femoral or brachial, which is the
        /// textbook indication for a tourniquet or a hemostatic, and the game stocks both.
        /// So a destroyed limb gets a heavy external bleed, not an untreatable one — the
        /// earlier behaviour handed out a permanent drain for a wound whose real-world
        /// treatment is in every med pouch, and the arterial variant of it was already
        /// being counted once in the bleed-rate table (see ResolveRate).
        /// </summary>
        private static void PartDestroyedPostfix(ActiveHealthController __instance,
            EBodyPart bodyPart, EDamageType damageType)
        {
            PatchStats.Hit(nameof(PartDestroyedPostfix));
            if (Off)
            {
                return;
            }

            try
            {
                var player = __instance.Player;
                if (player != null)
                {
                    var rate = PlateBloodManager.DestroyedPartBleed(bodyPart);
                    if (rate > 0f)
                    {
                        PlateBloodManager.AddInternal(player, rate,
                            EInternalBleedSource.PartDestroyed, bodyPart);
                    }
                    else if (PlateBloodManager.IsLimb(bodyPart))
                    {
                        __instance.DoBleed(true, bodyPart);
                    }
                }

                PlateBloodManager.RequestRefresh(player); // push: instant CRIPPLED / jump ban
            }
            catch (Exception ex)
            {
                LogError(nameof(PartDestroyedPostfix), ex);
            }
        }

        // --- Push signals for cripple recalculation ---

        private static void FracturePushPostfix(ActiveHealthController __instance)
        {
            PatchStats.Hit(nameof(FracturePushPostfix));
            if (!Off)
            {
                PlateBloodManager.RequestRefresh(__instance.Player);
            }
        }

        private static PropertyInfo _effectControllerProp;

        /// <summary>Fracture removal (splint/surgery/anything) — instant recalculation.</summary>
        private static void EffectRemovedPushPostfix(object __instance)
        {
            PatchStats.Hit(nameof(EffectRemovedPushPostfix));
            if (Off || __instance.GetType().Name != "Fracture")
            {
                return;
            }

            try
            {
                _effectControllerProp ??= PatchTargets.EffectBase?.GetProperty("HealthController");
                var ahc = _effectControllerProp?.GetValue(__instance) as ActiveHealthController;
                if (ahc?.Player != null)
                {
                    PlateBloodManager.RequestRefresh(ahc.Player);
                }
            }
            catch
            {
                // the safety polling will pick it up
            }
        }

        private static void RestorePushPostfix(ActiveHealthController __instance, EBodyPart bodyPart)
        {
            PatchStats.Hit(nameof(RestorePushPostfix));
            if (Off)
            {
                return;
            }

            PlateBloodManager.RequestRefresh(__instance.Player);
            StopBleedingAfterSurgery(__instance, bodyPart);
            SetFractureAfterSurgery(__instance, bodyPart);
        }

        /// <summary>
        /// A surgical kit also sets the bone in the limb it repairs.
        ///
        /// Vanilla's own restore clears the bleedings on the part and steps over the
        /// fracture, which was harmless while a destroyed limb could not carry one. Now
        /// that it can, leaving it reads as an operation that rebuilt the limb around an
        /// untouched break — and it would be a break the mod put there, not the game.
        /// Treated limb only; a splint remains the cheap answer for a limb still standing.
        /// </summary>
        private static void SetFractureAfterSurgery(ActiveHealthController ahc, EBodyPart bodyPart)
        {
            if (!PlateClientConfig.SurgeryHealsFracture.Value || ahc == null || !ahc.IsAlive ||
                PatchTargets.FractureEffect == null)
            {
                return;
            }

            try
            {
                var set = 0;
                // ToList: ForceRemove mutates the controller's effect collection
                foreach (var effect in ahc.GetAllActiveEffects().ToList())
                {
                    // the fracture class itself is not referenceable from here — it is a
                    // protected nested type, which is why PatchTargets resolves it by
                    // name; the base effect is, and that is what carries ForceRemove
                    if (effect is ActiveHealthController.Effect e &&
                        PatchTargets.FractureEffect.IsInstanceOfType(e) &&
                        e.BodyPart == bodyPart)
                    {
                        e.ForceRemove();
                        set++;
                    }
                }

                if (set > 0)
                {
                    Overlay.HitFeed.PushPanel(
                        $"{Overlay.OverlayHud.NameOf(ahc.Player)} SURGERY {bodyPart}: fracture set");
                }
            }
            catch (Exception ex)
            {
                LogError(nameof(SetFractureAfterSurgery), ex);
            }
        }

        /// <summary>
        /// A surgical kit closes the bleeding on the limb it repairs.
        ///
        /// Restoring a destroyed body part in raid is only possible with a surgical
        /// kit, so this firing means the kit was used. Vanilla leaves the bleeding
        /// running, and under PLATE that keeps draining blood out of a limb that has
        /// supposedly just been operated on.
        ///
        /// Treated limb only, and external bleedings only: an internal bleed is a
        /// vessel a field kit cannot reach, and it has its own toggle.
        /// </summary>
        private static void StopBleedingAfterSurgery(ActiveHealthController ahc, EBodyPart bodyPart)
        {
            if (!PlateClientConfig.SurgeryStopsBleeding.Value || ahc == null || !ahc.IsAlive)
            {
                return;
            }

            try
            {
                var closed = 0;
                // ToList: ForceRemove mutates the controller's effect collection
                foreach (var effect in ahc.GetAllActiveEffects().ToList())
                {
                    if (effect is ActiveHealthController.Bleeding bleeding &&
                        bleeding.BodyPart == bodyPart)
                    {
                        bleeding.ForceRemove();
                        closed++;
                    }
                }

                if (closed > 0)
                {
                    Overlay.HitFeed.PushPanel(
                        $"{Overlay.OverlayHud.NameOf(ahc.Player)} SURGERY {bodyPart}: " +
                        $"{closed} bleeding(s) closed");
                }
            }
            catch (Exception ex)
            {
                LogError(nameof(StopBleedingAfterSurgery), ex);
            }
        }

        // --- 4. Transfusion item: volume restoration ---

        /// <summary>
        /// Applicability gate: the MedKit class requires lost HP or healable effects —
        /// the blood bag does not need that (it restores blood volume, invisible to
        /// vanilla). Always allowed except: dead, a med is already being applied, the
        /// bag is empty.
        /// </summary>
        // __instance is typed as object: the method is declared on the generic base
        // BaseHealthController and shared between controllers (ActiveHealthController in raid,
        // OfflineHealthController in the stash) — a hard type would throw
        // InvalidCastException out of raid.
        private static void TransfusionCanApplyPostfix(object __instance,
            EFT.InventoryLogic.Item item, ref bool __result)
        {
            PatchStats.Hit(nameof(TransfusionCanApplyPostfix));
            if (Off || __result || item == null || item.TemplateId.ToString() != TransfusionTpl)
            {
                return;
            }

            try
            {
                if (!(__instance is ActiveHealthController ahc))
                {
                    return; // out of raid food/drink is applicable in vanilla without our help
                }

                if (!ahc.IsAlive)
                {
                    return;
                }

                if (ahc.Player?.HandsController is Player.MedsController)
                {
                    return; // another med is in progress — do not allow a second Proceed
                }

                var comp = item.GetItemComponent<EFT.InventoryLogic.MedKitComponent>();
                if (comp != null && comp.HpResource <= 0f)
                {
                    return; // empty bag
                }

                __result = true;
            }
            catch (Exception ex)
            {
                LogError(nameof(TransfusionCanApplyPostfix), ex);
            }
        }

        private static void MedEffectPostfix(ActiveHealthController __instance,
            EFT.InventoryLogic.Item item)
        {
            PatchStats.Hit(nameof(MedEffectPostfix));
            TryTransfusionRestore(__instance, item);
        }

        private static void TransfusionApplyItemPostfix(object __instance,
            EFT.InventoryLogic.Item item, MethodBase __originalMethod)
        {
            PatchStats.Hit(__originalMethod);
            TryTransfusionRestore(__instance, item);
        }

        private static string _lastTransfusionItemId;
        private static float _lastTransfusionAt;

        /// <summary>
        /// Shared blood restoration point: ApplyItem (local player, 2 overloads) and
        /// DoMedEffect (observed players) can fire several times for a single use —
        /// dedup per item within a 2 s window. In raid the blood lives in
        /// PlateBloodManager, out of raid (stash/character menu) — in the server profile.
        /// </summary>
        private static void TryTransfusionRestore(object controller, EFT.InventoryLogic.Item item)
        {
            var restore = VolumeRestoredBy(item);
            if (Off || restore <= 0f)
            {
                return;
            }

            try
            {
                var id = item.Id.ToString();
                if (id == _lastTransfusionItemId && Time.time - _lastTransfusionAt < 2f)
                {
                    return; // duplicate of the same use (overloads/DoMedEffect)
                }

                if (controller is ActiveHealthController ahc)
                {
                    // in raid: the volume lives in PlateBloodManager, its tick pushes to the server
                    var player = ahc.Player;
                    var state = PlateBloodManager.GetOrCreate(player);
                    if (state == null || state.Dead)
                    {
                        return;
                    }

                    _lastTransfusionItemId = id;
                    _lastTransfusionAt = Time.time;

                    state.Cur = Mathf.Min(state.Max, state.Cur + restore);

                    // resource consumption: vanilla deducts food/drink itself (the Eat
                    // event) and spends a stimulant whole. Manual deduction is only needed
                    // for the blood bag, a MedKit-class item vanilla sees nothing to heal with:
                    var bag = item.TemplateId.ToString() == TransfusionTpl;
                    var comp = bag ? item.GetItemComponent<EFT.InventoryLogic.MedKitComponent>() : null;
                    if (comp != null)
                    {
                        comp.HpResource = Mathf.Max(0f, comp.HpResource - 1f);
                        BloodSync.PushItemUse(id);
                    }

                    Overlay.HitFeed.PushPanel($"{Overlay.OverlayHud.NameOf(player)} " +
                                              $"{(bag ? "TRANSFUSION" : "BLOOD SUBSTITUTE")} " +
                                              $"+{restore:0} ml -> {state.Cur:0}/{state.Max:0}");
                    HealthTabPatch.Refresh(); // the Health tab may be open
                }
                else
                {
                    // out of raid: edit the profile record directly via blood-set
                    _lastTransfusionItemId = id;
                    _lastTransfusionAt = Time.time;

                    var rec = BloodSync.GetCached();
                    var max = rec?.Max ?? PlateClientConfig.BloodVolumeMl;
                    var cur = rec?.Cur ?? max;
                    var newCur = Math.Min(max, cur + restore);
                    BloodSync.Push(newCur, max, false);
                    HealthTabPatch.Refresh(); // BP bar updates without reopening the tab
                    Plugin.Verbose($"[PLATE] Transfusion out-of-raid: +{restore:0} ml " +
                                       $"-> {newCur:0}/{max:0}");
                }
            }
            catch (Exception ex)
            {
                LogError(nameof(TryTransfusionRestore), ex);
            }
        }

        // --- 5. Death — remove from tracking ---

        /// <summary>
        /// Every death funnels through the health controller, including the ones our own
        /// blood system causes. Player.OnDead looks like the more universal hook but
        /// cannot be detoured — the patch self-test rejects it — and an unproven hook
        /// that silently never fires is exactly how a release ships a dead feature.
        ///
        /// Without a death line the journal shows hit after hit and never says whether
        /// the target went down, which is the whole question behind any "he tanked ten
        /// rounds" report.
        /// </summary>
        private static void KillPostfix(ActiveHealthController __instance, EDamageType damageType)
        {
            PatchStats.Hit(nameof(KillPostfix));
            try
            {
                var player = __instance.Player;
                if (!PlateBloodManager.MarkDead(player?.ProfileId))
                {
                    return; // the game calls Kill twice — count and log the death once
                }

                // Which of the two ways a wound kills. The design has a measured target
                // for the split — 35% at the moment of wounding against 52% over the
                // minutes that follow — and this is the only place it can be counted.
                PlateBloodManager.CountDeath(damageType == EDamageType.HeavyBleeding);

                if (player != null)
                {
                    Overlay.HitFeed.PushPanel(
                        $"{Overlay.OverlayHud.NameOf(player)} DEAD ({damageType})");
                }
            }
            catch
            {
                // not critical
            }
        }

        private static float _lastErrorLogged;

        private static void LogError(string where, Exception ex)
        {
            if (Time.unscaledTime - _lastErrorLogged < 5f)
            {
                return;
            }

            _lastErrorLogged = Time.unscaledTime;
            Plugin.Log.LogError($"[PLATE] Blood {where}: {ex}");
        }
    }
}