using System.Linq;
using EFT.HealthSystem;
using PLATE.Client;
using PLATE.Client.Blood;
using PLATE.Client.Overlay;
using Xunit;

namespace PLATE.Tests
{
    /// <summary>
    /// The paralysis effect in the game's own registries, against the real assembly:
    /// every table the game consults for an effect knows it, under its own interface, at
    /// a code no effect of the game's holds. A miss here is a raid where the effect
    /// throws inside a health sync, comes back from a profile as nothing, or never shows.
    /// </summary>
    public class CustomEffectsTests : IClassFixture<GameFixture>
    {
        private readonly GameFixture _game;

        public CustomEffectsTests(GameFixture game)
        {
            _game = game;
        }

        private bool Skip => !_game.Available;

        [Fact]
        public void Paralysis_is_typed_by_its_own_interface()
        {
            if (Skip) return;

            // the game types an effect by the one health-effect interface none of its
            // others derive from; a second candidate would make that choice by order
            Assert.Equal(typeof(IPlateParalysis), HealthHelper.ExtractEffectInterface(new PlateParalysis()));
        }

        [Fact]
        public void Registration_teaches_every_registry_the_effect()
        {
            if (Skip) return;

            CustomEffects.Register();
            Assert.True(CustomEffects.Registered);

            var effect = new PlateParalysis();
            var code = HealthHelper.EffectTypeCode.Make(effect);
            Assert.Equal(CustomEffects.ParalysisCode, code);
            Assert.Equal(PlateParalysis.TypeName, HealthHelper.EffectTypeCode.Resolve(code));

            // the code is ours alone: no effect of the game's is tagged with it
            Assert.Single(HealthHelper.EffectTypeCode._typeToByte, kv => kv.Value == code);
            Assert.DoesNotContain(HealthHelper.EffectTypeCode._effectTypes,
                t => t.Name == PlateParalysis.TypeName);

            Assert.IsType<PlateParalysis>(
                HealthHelper.EffectActivator<ActiveHealthController>.Create(PlateParalysis.TypeName));
            Assert.True(HealthHelper._effectNames.ContainsKey(typeof(IPlateParalysis)));

            // twice is the same as once
            CustomEffects.Register();
            Assert.Equal(code, CustomEffects.ParalysisCode);
        }

        /// <summary>
        /// The profile stores restorable effects only; paralysis must not be one, or the
        /// server would be handed an effect name it cannot know and the raid's injury
        /// would outlive the raid.
        /// </summary>
        [Fact]
        public void Paralysis_never_reaches_the_profile()
        {
            if (Skip) return;

            Assert.False(typeof(IRestorable).IsAssignableFrom(typeof(PlateParalysis)));
            Assert.True(new PlateParalysis().Critical);
        }

        [Fact]
        public void The_ledger_reads_the_effect_by_its_class_name()
        {
            Assert.Equal(HitEffect.Paralysis, LedgerEffects.Of(PlateParalysis.TypeName));
            Assert.Contains(HitEffect.Paralysis, LedgerEffects.Order);
            Assert.Equal("paralysed", LedgerLocale.Get("effect.paralysis", "en"));
            Assert.Equal("паралич", LedgerLocale.Get("effect.paralysis", "ru"));
        }

        [Fact]
        public void Paralysis_is_on_for_bots_and_off_for_you_by_default()
        {
            if (Skip) return;

            Assert.False(PlateClientConfig.LumbarParalysisPlayer.Value);
            Assert.True(PlateClientConfig.LumbarParalysisPmc.Value);
            Assert.True(PlateClientConfig.LumbarParalysisScav.Value);
            Assert.StartsWith("7.", PlateClientConfig.LumbarParalysisPlayer.Definition.Section);
            Assert.StartsWith("3.", PlateClientConfig.LumbarParalysisPmc.Definition.Section);
            Assert.Equal(PlateClientConfig.CrippleSpeedLimit.Value,
                PlateClientConfig.ParalysisCrawlSpeed.Value);
            Assert.Equal(PlateClientConfig.OrganKSpine.Value, PlateClientConfig.OrganKLumbar.Value);
        }
    }
}
