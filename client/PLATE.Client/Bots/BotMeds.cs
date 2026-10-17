using System;
using System.Collections.Generic;
using EFT;
using EFT.HealthSystem;
using EFT.InventoryLogic;
using UnityEngine;

namespace PLATE.Client.Bots
{
    /// <summary>What a bot's first aid should treat now, most urgent first.</summary>
    internal enum MedNeed
    {
        None,
        HeavyBleeding,
        LightBleeding,
        Fracture,
        Health,
    }

    /// <summary>One carried item as the choice sees it: what it does, and whether it is a
    /// kit (a medkit spends resource and treats everything slowly; a tourniquet, a bandage, a
    /// splint does one thing fast).</summary>
    internal struct MedOption
    {
        public Remedy Does;
        public bool Kit;
    }

    /// <summary>
    /// Medicine chosen by what it treats rather than by its class. The game's bot reaches only
    /// for a medkit (BOT-MEDS: <c>BotFirstAid.RefreshMeds</c> keeps <c>OfType&lt;MedKit&gt;</c>), so
    /// a tourniquet or a bandage in a scav's pocket is loot, not first aid; and its stimulant
    /// is the first one found, whatever it does. Under a blood model that is the difference
    /// between a bot that stops its bleeding and one that bleeds out with the cure on it.
    /// </summary>
    internal static class BotMeds
    {
        /// <summary>
        /// The item to treat <paramref name="need"/> with, as an index into
        /// <paramref name="options"/>; -1 when nothing carried treats it. The single-purpose
        /// item goes first — a tourniquet stops an artery in seconds, a kit takes longer and
        /// spends resource the body may need for its health afterwards.
        /// </summary>
        public static int Pick(MedNeed need, IList<MedOption> options)
        {
            var want = need switch
            {
                MedNeed.HeavyBleeding => Remedy.StopsHeavy,
                MedNeed.LightBleeding => Remedy.StopsLight,
                MedNeed.Fracture => Remedy.Splint,
                MedNeed.Health => Remedy.HealsHp,
                _ => Remedy.None,
            };
            if (want == Remedy.None)
            {
                return -1;
            }

            var kit = -1;
            for (var i = 0; i < options.Count; i++)
            {
                if ((options[i].Does & want) == 0)
                {
                    continue;
                }

                if (!options[i].Kit)
                {
                    return i;
                }

                if (kit < 0)
                {
                    kit = i;
                }
            }

            return kit;
        }

        /// <summary>
        /// What one item does. A stimulant by the buffs the game gives it (globals, not the
        /// item's name); everything else by the damage effects it lists, a kit's bleeding
        /// only while it has the resource that treatment costs.
        /// </summary>
        public static Remedy Classify(Meds item)
        {
            var does = Remedy.None;
            var effects = item?.HealthEffectsComponent;
            if (effects == null)
            {
                return does;
            }

            try
            {
                if (item is Stimulator)
                {
                    var buffs = effects.BuffSettings;
                    if (buffs == null)
                    {
                        return does;
                    }

                    foreach (var buff in buffs)
                    {
                        if (buff.BuffType == EStimulatorBuffType.RemoveAllBloodLosses)
                        {
                            does |= Remedy.Hemostatic;
                        }
                        else if (buff.BuffType == EStimulatorBuffType.HealthRate && buff.Value > 0f)
                        {
                            does |= Remedy.HealthStim;
                        }
                    }

                    return does;
                }

                var resource = float.PositiveInfinity;
                var kit = item is MedKit;
                if (kit)
                {
                    resource = item.GetItemComponent<MedKitComponent>()?.HpResource ?? 0f;
                    if (resource > 0f)
                    {
                        does |= Remedy.HealsHp;
                    }
                }

                var damage = effects.DamageEffects;
                if (damage != null)
                {
                    if (damage.TryGetValue(EDamageEffectType.HeavyBleeding, out var heavy) &&
                        resource >= (heavy?.Cost ?? 0))
                    {
                        does |= Remedy.StopsHeavy;
                    }

                    if (damage.TryGetValue(EDamageEffectType.LightBleeding, out var light) &&
                        resource >= (light?.Cost ?? 0))
                    {
                        does |= Remedy.StopsLight;
                    }

                    if (damage.ContainsKey(EDamageEffectType.Fracture) && !kit)
                    {
                        does |= Remedy.Splint;
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[PLATE] Bot meds: cannot read {item.TemplateId}: {ex.Message}");
            }

            return does;
        }

        private static readonly List<Meds> Scratch = new List<Meds>();

        /// <summary>
        /// The meds a bot carries where its own AI looks for them, and what each does. Read
        /// fresh: the inventory changes as the bot spends it, and the scan is small.
        /// </summary>
        public static Remedy Carried(Player player, List<Meds> items = null,
            List<MedOption> options = null)
        {
            var all = Remedy.None;
            if (player?.InventoryController == null)
            {
                return all;
            }

            Scratch.Clear();
            try
            {
                player.InventoryController.GetAcceptableItemsNonAlloc(BotMedecine.anySlots, Scratch);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[PLATE] Bot meds: inventory not read: {ex.Message}");
                return all;
            }

            foreach (var item in Scratch)
            {
                var does = Classify(item);
                all |= does;
                if (does == Remedy.None)
                {
                    continue;
                }

                items?.Add(item);
                options?.Add(new MedOption { Does = does, Kit = item is MedKit });
            }

            return all;
        }

        /// <summary>The most urgent thing first aid can treat on this body now.</summary>
        public static MedNeed NeedOf(IHealthController health, float partPercentToHeal,
            float minPercent, out EBodyPart part)
        {
            part = EBodyPart.Common;
            if (health == null)
            {
                return MedNeed.None;
            }

            var heavy = health.FindExistingEffect<IHeavyBleeding>();
            if (heavy != null)
            {
                part = heavy.BodyPart;
                return MedNeed.HeavyBleeding;
            }

            var light = health.FindExistingEffect<ILightBleeding>();
            if (light != null)
            {
                part = light.BodyPart;
                return MedNeed.LightBleeding;
            }

            var fracture = health.FindExistingEffect<IFracture>();
            if (fracture != null)
            {
                part = fracture.BodyPart;
                return MedNeed.Fracture;
            }

            foreach (EBodyPart p in Enum.GetValues(typeof(EBodyPart)))
            {
                if (p == EBodyPart.Common)
                {
                    continue;
                }

                var hp = health.GetBodyPartHealth(p);
                var normalized = hp.Maximum > 0f ? hp.Current / hp.Maximum : 1f;
                if (normalized < partPercentToHeal && normalized > minPercent)
                {
                    part = p;
                    return MedNeed.Health;
                }
            }

            return MedNeed.None;
        }

        /// <summary>
        /// First aid's choice, made by need (prefix of <c>BotFirstAid.RefreshMeds</c> and of
        /// <c>FindDamagedPart</c>, so a new arterial bleed is answered with the tourniquet even
        /// when a bandage was picked for the light one a minute ago). Null when nothing fits:
        /// the caller leaves the game's own choice standing then.
        /// </summary>
        public static Meds ChooseFirstAid(BotOwner owner)
        {
            var player = owner?.GetPlayer;
            if (player == null)
            {
                return null;
            }

            var mind = owner.Settings?.FileSettings?.Mind;
            var need = NeedOf(player.HealthController, mind?.PART_PERCENT_TO_HEAL ?? 0.65f,
                VanillaMinPercent, out _);
            if (need == MedNeed.None)
            {
                return null;
            }

            var items = new List<Meds>();
            var options = new List<MedOption>();
            Carried(player, items, options);
            var pick = Pick(need, options);
            return pick >= 0 ? items[pick] : null;
        }

        /// <summary>The game's own lower bound on a part worth healing (BotFirstAid.min_percent):
        /// below it the part is past a kit.</summary>
        private const float VanillaMinPercent = 0.05f;

        /// <summary>
        /// The stimulant to use now: a hemostatic while anything bleeds (inside included — the
        /// blood system knows), else one that restores health while a part needs it; null
        /// keeps the game's own pick (the first one in the pockets).
        /// </summary>
        public static Stimulator ChooseStimulant(BotOwner owner, bool bleedsInside)
        {
            var player = owner?.GetPlayer;
            if (player == null)
            {
                return null;
            }

            var items = new List<Meds>();
            var options = new List<MedOption>();
            Carried(player, items, options);

            var mind = owner.Settings?.FileSettings?.Mind;
            var need = NeedOf(player.HealthController, mind?.PART_PERCENT_TO_HEAL ?? 0.65f,
                VanillaMinPercent, out _);
            var bleeding = bleedsInside || need == MedNeed.HeavyBleeding ||
                           need == MedNeed.LightBleeding;

            Stimulator health = null;
            for (var i = 0; i < items.Count; i++)
            {
                if (!(items[i] is Stimulator stim))
                {
                    continue;
                }

                if (bleeding && (options[i].Does & Remedy.Hemostatic) != 0)
                {
                    return stim;
                }

                if (health == null && need == MedNeed.Health &&
                    (options[i].Does & Remedy.HealthStim) != 0)
                {
                    health = stim;
                }
            }

            return health;
        }
    }
}
