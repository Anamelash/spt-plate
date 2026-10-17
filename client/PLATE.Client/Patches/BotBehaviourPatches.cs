using System;
using System.Reflection;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using PLATE.Client.Bots;

namespace PLATE.Client.Patches
{
    /// <summary>
    /// The hooks of the "Bot behaviour" module (BOT-SELF-PRESERVATION §4). Labels in the
    /// hook report carry the <c>behaviour:</c> prefix.
    ///
    /// 1. The brain: our layer goes into every eligible bot's brain when it is built.
    /// 2. First aid by need: the game's bot keeps medkits only (BOT-MEDS §1); here it picks
    ///    the tourniquet for the artery, the bandage for the light bleed, the splint for the
    ///    fracture, the kit for health — and the hemostatic stimulant while it bleeds.
    /// 3. Treatment under fire: the game drops a bot's treatment at any hit at all and makes
    ///    it wait; while our layer has it treating a wound, only a heavy hit does that.
    /// 4. Kept down: while our layer holds a bot on the ground nothing stands it up.
    /// </summary>
    internal static class BotBehaviourPatches
    {
        public static void Apply(Harmony harmony)
        {
            Patch(harmony, PatchTargets.BotBrain_Activate, postfix: nameof(BrainActivatePostfix));
            Patch(harmony, PatchTargets.BotFirstAid_RefreshMeds, prefix: nameof(RefreshMedsPrefix));
            Patch(harmony, PatchTargets.BotFirstAid_FindDamagedPart,
                prefix: nameof(FindDamagedPartPrefix), postfix: nameof(FindDamagedPartPostfix));
            Patch(harmony, PatchTargets.BotStimulators_FindMeds, postfix: nameof(FindStimulantPostfix));
            Patch(harmony, PatchTargets.BotMeds_OnBeingHit, prefix: nameof(BeingHitPrefix));
            Patch(harmony, PatchTargets.BotLay_GetUp, prefix: nameof(GetUpPrefix));
            if (SainGate.Broken)
            {
                Plugin.Log.LogWarning("[PLATE] Bot behaviour: " + SainGate.Describe());
            }
            else
            {
                Plugin.Verbose("[PLATE] Bot behaviour: " + SainGate.Describe());
            }
        }

        private static void Patch(Harmony harmony, MethodBase target, string prefix = null,
            string postfix = null)
        {
            var label = "behaviour:" + (prefix ?? postfix);
            if (target == null)
            {
                PatchStats.MarkFailed(null, label, "target not resolved");
                Plugin.Log.LogError($"[PLATE] Bot behaviour: target for {label} not resolved, skipped");
                return;
            }

            try
            {
                harmony.Patch(target,
                    prefix: prefix != null ? new HarmonyMethod(typeof(BotBehaviourPatches), prefix) : null,
                    postfix: postfix != null ? new HarmonyMethod(typeof(BotBehaviourPatches), postfix) : null);
                PatchStats.MarkApplied(target, label);
            }
            catch (Exception ex)
            {
                PatchStats.MarkFailed(target, label, ex.Message);
                Plugin.Log.LogError($"[PLATE] Bot behaviour: failed to patch {target.Name}: {ex}");
            }
        }

        // --- 1. the brain ---

        private static int _layersAdded;

        private static void BrainActivatePostfix(StandartBotBrain __instance)
        {
            PatchStats.Hit("behaviour:" + nameof(BrainActivatePostfix));
            try
            {
                var owner = __instance?._owner;
                var brain = __instance?.BaseBrain;
                var role = owner?.Profile?.Info?.Settings?.Role.ToString();
                if (owner == null || brain == null || !BotThreat.IsEligibleRole(role))
                {
                    return;
                }

                var mind = BotBehaviour.MindOf(owner);
                if (mind == null)
                {
                    return; // no profile id yet: nothing to keep a mind under
                }

                var layer = new SelfPreservationLayer(owner, mind);
                if (!brain.TryAddLayer(SelfPreservationLayer.LayerIndex, layer, true))
                {
                    return;
                }

                // the agent's own list of layer names — only its debugging reads it, but a
                // layer missing there is a layer the game's tools never show
                var agent = __instance.Agent;
                agent?.AddLayer(SelfPreservationLayer.LayerIndex, layer.Name(), layer.Priority);
                agent?.ActivateLayer(layer.Name());
                _layersAdded++;
                if (_layersAdded == 1)
                {
                    Plugin.Verbose($"[PLATE] Bot behaviour: layer added to {mind.Name} ({role}), " +
                                       $"brain {brain.ShortName()}");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"[PLATE] Bot behaviour: layer not added: {ex}");
            }
        }

        // --- 2. medicine by need ---

        /// <summary>The game's pick replaced when something carried fits what is wrong; when
        /// nothing does, its own pick (a medkit, if any) stands.</summary>
        private static bool RefreshMedsPrefix(BotFirstAid __instance)
        {
            PatchStats.Hit("behaviour:" + nameof(RefreshMedsPrefix));
            return !Choose(__instance);
        }

        /// <summary>The same choice before the part is picked: a new arterial bleed is
        /// answered with the tourniquet, not the bandage picked for the light one.</summary>
        private static void FindDamagedPartPrefix(BotFirstAid __instance)
        {
            Choose(__instance);
        }

        private static bool Choose(BotFirstAid aid)
        {
            try
            {
                var owner = aid?._owner;
                if (!BotBehaviour.ChoosesMedicine(owner))
                {
                    return false;
                }

                var pick = BotMeds.ChooseFirstAid(owner);
                if (pick == null)
                {
                    return false;
                }

                aid.CurUsingMeds = pick;
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[PLATE] Bot meds: first aid not chosen: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// The game's part search knows bleeds and health, not bones: with a splint picked it
        /// would point it at a part low on health, which a splint cannot treat, and loop. A
        /// splint goes on the broken limb.
        /// </summary>
        private static void FindDamagedPartPostfix(BotFirstAid __instance)
        {
            try
            {
                var owner = __instance?._owner;
                var meds = __instance?.CurUsingMeds;
                if (meds == null || !BotBehaviour.ChoosesMedicine(owner) ||
                    (BotMeds.Classify(meds) & Remedy.Splint) == 0)
                {
                    return;
                }

                var fracture = owner.GetPlayer?.HealthController?
                    .FindExistingEffect<EFT.HealthSystem.IFracture>();
                if (fracture != null)
                {
                    __instance._bodyPartToHeal = fracture.BodyPart;
                    __instance.Damaged = true;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[PLATE] Bot meds: splint not placed: {ex.Message}");
            }
        }

        private static void FindStimulantPostfix(BotStimulators __instance)
        {
            try
            {
                var owner = __instance?._owner;
                if (!BotBehaviour.ChoosesMedicine(owner))
                {
                    return;
                }

                var blood = Blood.PlateBloodManager.Get(owner.ProfileId);
                var inside = blood != null && blood.InternalBleeds.Count > 0;
                var pick = BotMeds.ChooseStimulant(owner, inside);
                if (pick != null)
                {
                    __instance._stimulator = pick;
                    __instance.HaveSmt = true;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[PLATE] Bot meds: stimulant not chosen: {ex.Message}");
            }
        }

        // --- 3. treatment under fire ---

        /// <summary>
        /// Skips the game's cancel for a hit lighter than the configured one while our layer
        /// has the bot treating a wound. Without this a bot treating itself under fire never
        /// finishes: every graze cancels the treatment and adds five seconds to the wait.
        /// </summary>
        private static bool BeingHitPrefix(BotAbstractMeds __instance, object[] __args)
        {
            try
            {
                var owner = __instance?._owner;
                if (owner == null || !BotBehaviour.Treating(owner))
                {
                    return true;
                }

                var damage = __args != null && __args.Length > 2 && __args[2] is float f ? f : float.MaxValue;
                return damage >= PlateClientConfig.HealCancelDamage.Value;
            }
            catch
            {
                return true;
            }
        }

        // --- 4. kept down ---

        private static bool GetUpPrefix(BotLay __instance)
        {
            return !BotBehaviour.HoldsProne(__instance?._owner);
        }
    }
}
