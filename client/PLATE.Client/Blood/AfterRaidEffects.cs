using System;
using System.Collections.Generic;
using EFT;
using EFT.HealthSystem;

namespace PLATE.Client.Blood
{
    /// <summary>
    /// The mod's statuses after the raid. In raid they are effects of the live health
    /// controller; after it the game shows health from <see cref="OfflineHealthController"/>,
    /// built from the profile form of health — which keeps only restorable effects, and none
    /// of these is restorable (they must not reach the profile or the server). So a body
    /// shown after the raid — a kill on the kill list, the player's own health — would
    /// show none of them.
    ///
    /// Each gets a twin of the after-raid controller's kind that carries the same marker
    /// interface, so the game finds the same icon and name for it; nothing else. The
    /// twins are not restorable either (the game never stores them back), are not among
    /// the effects the treatment screen offers to heal (its list is the game's own
    /// <c>TreatableEffectTypes</c>), and do nothing while they last.
    /// </summary>
    internal static class AfterRaidEffects
    {
        /// <summary>The game's own class whose name is kept for the player's winded state.</summary>
        private const string StaminaZeroName = "StaminaZero";

        /// <summary>The twin of a live effect, by the live class's name; null for any other effect.</summary>
        public static string TwinOf(string liveTypeName)
        {
            switch (liveTypeName)
            {
                case PlateParalysis.TypeName:
                    return PlateParalysisAfterRaid.TypeName;
                case PlateInternalBleeding.TypeName:
                    return PlateInternalBleedingAfterRaid.TypeName;
                case StaminaZeroName:
                    return WindedAfterRaid.TypeName;
                default:
                    return null;
            }
        }

        /// <summary>
        /// The after-raid constructors, by name, beside the game's own. Called once from the
        /// plugin's start with the in-raid registration; safe to call again.
        /// </summary>
        public static void Register()
        {
            try
            {
                var constructors = HealthHelper.EffectActivator<OfflineHealthController>._constructors;
                constructors[PlateParalysisAfterRaid.TypeName] = () => new PlateParalysisAfterRaid();
                constructors[PlateInternalBleedingAfterRaid.TypeName] = () => new PlateInternalBleedingAfterRaid();
                constructors[WindedAfterRaid.TypeName] = () => new WindedAfterRaid();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"[PLATE] After-raid effects: registration failed, statuses not shown after the raid: {ex.Message}");
            }
        }

        /// <summary>
        /// The mod's statuses of a live controller, as twin names by body part — what a
        /// body carried when it was taken (residual ones are over and left out).
        /// </summary>
        public static List<KeyValuePair<EBodyPart, string>> Of(ActiveHealthController controller)
        {
            var found = new List<KeyValuePair<EBodyPart, string>>();
            if (controller?._effects == null)
            {
                return found;
            }

            foreach (var effect in controller._effects)
            {
                if (effect == null || effect.State == EEffectState.Residued)
                {
                    continue;
                }

                var twin = TwinOf(effect.GetType().Name);
                var pair = new KeyValuePair<EBodyPart, string>(effect.BodyPart, twin);
                if (twin != null && !found.Contains(pair))
                {
                    found.Add(pair);
                }
            }

            return found;
        }

        /// <summary>Puts the statuses on an after-raid controller; what cannot be made is skipped and returned.</summary>
        public static int Apply(OfflineHealthController controller, List<KeyValuePair<EBodyPart, string>> effects)
        {
            if (controller == null || effects == null)
            {
                return 0;
            }

            var made = 0;
            foreach (var kv in effects)
            {
                try
                {
                    // a negative time is the game's "lasts until removed"
                    OfflineHealthController.Effect.Create(controller, kv.Value, kv.Key,
                        new Profile.HealthInfo.EffectInfo { Time = -1f }, null);
                    made++;
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning($"[PLATE] After-raid effects: {kv.Value} on {kv.Key} not made: {ex.Message}");
                }
            }

            return made;
        }
    }

    /// <summary>Paralysis after the raid: <see cref="PlateParalysis"/>'s marker, its name, no behaviour.</summary>
    public sealed class PlateParalysisAfterRaid : OfflineHealthController.Effect, IPlateParalysis,
        IEffectTriggersUIPanel
    {
        public const string TypeName = nameof(PlateParalysisAfterRaid);

        public override bool Critical => true;

        public override EffectDescription[] DisplayableVariations => new[]
        {
            new EffectDescription(this, true, new List<SimpleBuffDescription>
            {
                new SimpleBuffDescription(CustomEffects.ParalysisWord()),
            }),
        };
    }

    /// <summary>Internal bleeding after the raid: <see cref="PlateInternalBleeding"/>'s marker and name.</summary>
    public sealed class PlateInternalBleedingAfterRaid : OfflineHealthController.Effect, IPlateInternalBleeding,
        IEffectTriggersUIPanel
    {
        public const string TypeName = nameof(PlateInternalBleedingAfterRaid);

        public override bool Critical => true;

        public override EffectDescription[] DisplayableVariations => new[]
        {
            new EffectDescription(this, true, new List<SimpleBuffDescription>
            {
                new SimpleBuffDescription(CustomEffects.InternalBleedingWord()),
            }),
        };
    }

    /// <summary>
    /// Winded after the raid: the game's own stamina-to-nothing effect, which the mod puts
    /// on, has no after-raid class at all. Its marker, so the mod's icon and word for it.
    /// </summary>
    public sealed class WindedAfterRaid : OfflineHealthController.Effect, IStaminaZeroEffect
    {
        public const string TypeName = nameof(WindedAfterRaid);
    }
}
