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
        /// Internal bleeding is registered the same way, under a code of its own next to
        /// paralysis'; it never reaches the profile (the blood model keeps the bleeding),
        /// and the ledger reads it as internal bleeding.
        /// </summary>
        /// <summary>
        /// After the raid the game shows health from its offline controller, which knows
        /// none of the mod's statuses. Each gets a twin there typed by the same marker — the
        /// same icon and name — that the after-raid registry can make by name, that is not
        /// restorable (never stored back to the profile), and that no live status lacks.
        /// </summary>
        [Fact]
        public void The_statuses_have_after_raid_twins_of_the_same_marker()
        {
            if (Skip) return;

            CustomEffects.Register();
            var constructors = HealthHelper.EffectActivator<OfflineHealthController>._constructors;

            Assert.Equal(typeof(IPlateParalysis),
                HealthHelper.ExtractEffectInterface(new PlateParalysisAfterRaid()));
            Assert.Equal(typeof(IPlateInternalBleeding),
                HealthHelper.ExtractEffectInterface(new PlateInternalBleedingAfterRaid()));
            Assert.Equal(typeof(IStaminaZeroEffect),
                HealthHelper.ExtractEffectInterface(new WindedAfterRaid()));

            foreach (var live in new[] { PlateParalysis.TypeName, PlateInternalBleeding.TypeName, "StaminaZero" })
            {
                var twin = AfterRaidEffects.TwinOf(live);
                Assert.NotNull(twin);
                Assert.True(constructors.ContainsKey(twin), twin + " not in the after-raid registry");
                Assert.False(constructors[twin]() is IRestorable, twin + " would be stored to the profile");
            }

            Assert.Null(AfterRaidEffects.TwinOf("HeavyBleeding")); // the game's own carries over itself
            // the game's class name the winded twin is keyed by
            Assert.Equal("StaminaZero", typeof(ActiveHealthController.StaminaZero).Name);
        }

        [Fact]
        public void Internal_bleeding_is_an_effect_of_its_own()
        {
            if (Skip) return;

            CustomEffects.Register();
            Assert.True(CustomEffects.InternalBleedingRegistered);

            var effect = new PlateInternalBleeding();
            Assert.Equal(typeof(IPlateInternalBleeding), HealthHelper.ExtractEffectInterface(effect));
            var code = HealthHelper.EffectTypeCode.Make(effect);
            Assert.Equal(CustomEffects.InternalBleedingCode, code);
            Assert.NotEqual(CustomEffects.ParalysisCode, code);
            Assert.Equal(PlateInternalBleeding.TypeName, HealthHelper.EffectTypeCode.Resolve(code));
            Assert.Single(HealthHelper.EffectTypeCode._typeToByte, kv => kv.Value == code);
            Assert.IsType<PlateInternalBleeding>(
                HealthHelper.EffectActivator<ActiveHealthController>.Create(PlateInternalBleeding.TypeName));
            Assert.True(HealthHelper._effectNames.ContainsKey(typeof(IPlateInternalBleeding)));

            Assert.False(typeof(IRestorable).IsAssignableFrom(typeof(PlateInternalBleeding)));
            Assert.Equal(HitEffect.InternalBleeding, LedgerEffects.Of(PlateInternalBleeding.TypeName));

            CustomEffects.Register();
            Assert.Equal(code, CustomEffects.InternalBleedingCode);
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

        /// <summary>The health panel names the mod's effects the way the game names its
        /// own: with a capital. The ledger's words stay lower case for the middle of a line.</summary>
        [Fact]
        public void Effect_names_in_the_panel_start_with_a_capital()
        {
            Assert.Equal("Паралич", CustomEffects.EffectName("effect.paralysis", "ru"));
            Assert.Equal("Paralysed", CustomEffects.EffectName("effect.paralysis", "en"));
            Assert.Equal("Внутреннее кровотечение",
                CustomEffects.EffectName("effect.internalbleeding", "ru"));
            Assert.StartsWith("С", CustomEffects.EffectName("effect.winded", "ru"));
        }

        /// <summary>
        /// The game's StaminaZero, which the mod puts on a winded body, is named and drawn
        /// through the game's tables under its own interface — the entries the mod
        /// rewrites must be the ones the panel reads — and the ledger counts it as winded.
        /// </summary>
        [Fact]
        public void Stamina_zero_is_shown_as_being_winded()
        {
            if (Skip) return;

            var effect = (IHealthEffect)System.Runtime.Serialization.FormatterServices
                .GetUninitializedObject(typeof(ActiveHealthController.StaminaZero));
            Assert.Equal(typeof(IStaminaZeroEffect), HealthHelper.ExtractEffectInterface(effect));
            Assert.True(HealthHelper._effectNames.ContainsKey(typeof(IStaminaZeroEffect)));
            Assert.Equal(HitEffect.Winded, LedgerEffects.Of(nameof(ActiveHealthController.StaminaZero)));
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
        }
    }
}
