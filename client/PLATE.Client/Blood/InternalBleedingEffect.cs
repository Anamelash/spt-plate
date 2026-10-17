using System.Collections.Generic;
using EFT.HealthSystem;

namespace PLATE.Client.Blood
{
    /// <summary>
    /// The marker interface of <see cref="PlateInternalBleeding"/> — the one health-effect
    /// interface of its class, by which the game keys its icon and its name (see
    /// <see cref="IPlateParalysis"/>).
    /// </summary>
    public interface IPlateInternalBleeding : IHealthEffect
    {
    }

    /// <summary>
    /// Internal bleeding, shown where it bleeds — docs/MODEL.md, "Blood and trauma". The
    /// bleeding itself is the blood model's (<see cref="PlateBloodManager"/>: a rate per
    /// causing hit, drained from the volume); this effect only shows it on its body part
    /// in the health panel, which otherwise had nothing to show for a body bleeding
    /// into itself. One per part however many bleeds it has. It lasts the raid, as the
    /// bleeding does (nothing in the field stops it), and it is not restorable, so the
    /// profile never stores it. Registered by <see cref="CustomEffects"/>.
    /// </summary>
    public sealed class PlateInternalBleeding : ActiveHealthController.Effect, IPlateInternalBleeding,
        IEffectTriggersUIPanel
    {
        /// <summary>The class name the game's registries key it by.</summary>
        public const string TypeName = nameof(PlateInternalBleeding);

        /// <summary>Shown even while residual, and counted among the critical effects —
        /// as the game counts its own bleeding.</summary>
        public override bool Critical => true;

        /// <summary>The name in the effect tooltip, in the ledger's own words (see
        /// <see cref="PlateParalysis.DisplayableVariations"/>).</summary>
        public override EffectDescription[] DisplayableVariations => new[]
        {
            new EffectDescription(this, true, new List<SimpleBuffDescription>
            {
                new SimpleBuffDescription(CustomEffects.InternalBleedingWord()),
            }),
        };
    }
}
