using System.Collections.Generic;
using EFT.HealthSystem;

namespace PLATE.Client.Blood
{
    /// <summary>
    /// The marker interface of <see cref="PlateParalysis"/>. The game types an effect by
    /// the one health-effect interface of its class that no other one of its interfaces
    /// derives from (<c>HealthHelper.ExtractEffectInterface</c>), and keys its icons and
    /// names by that type — so the effect needs one of its own, and only one.
    /// </summary>
    public interface IPlateParalysis : IHealthEffect
    {
    }

    /// <summary>
    /// Paralysis below a lumbar spine lesion — docs/MODEL.md, "Organs": the lumbar spine
    /// crossed by a wound channel. A health effect of the game's own kind rather than a
    /// state of the mod's, so it shows in the health panel with its icon, the hit ledger
    /// reads it off the effect list like any other, and the AI and the UI see a body
    /// with an effect on it. Registered by <see cref="CustomEffects"/>.
    ///
    /// What it does is held by <see cref="CrippleSystem"/>: down at once, no getting up,
    /// crawling only, no sprint and no jump. It lasts the raid (the default work time is
    /// infinite) and nothing in the field lifts it; it is not restorable, so the profile
    /// never stores it and it does not outlive the raid.
    /// </summary>
    public sealed class PlateParalysis : ActiveHealthController.Effect, IPlateParalysis,
        IEffectTriggersUIPanel
    {
        /// <summary>The class name the game's registries key it by.</summary>
        public const string TypeName = nameof(PlateParalysis);

        /// <summary>Shown even while residual, and counted among the critical effects.</summary>
        public override bool Critical => true;

        public override void Started()
        {
            CrippleSystem.OnParalysed(HealthController?.Player);
        }

        public override void Removed()
        {
            CrippleSystem.OnParalysisLifted(HealthController?.Player);
        }

        /// <summary>
        /// The name in the effect tooltip, in the ledger's own words: the game's way would
        /// be a key in its locale tables, and registering a key there marks the language
        /// as loaded (see LedgerLocale), so the word is handed over as it is instead.
        /// </summary>
        public override EffectDescription[] DisplayableVariations => new[]
        {
            new EffectDescription(this, true, new List<SimpleBuffDescription>
            {
                new SimpleBuffDescription(CustomEffects.ParalysisWord()),
            }),
        };
    }
}
