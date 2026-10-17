using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx.Configuration;
using PLATE.Client;
using PLATE.Client.Blood;
using PLATE.Client.Patches;
using EFT;
using Xunit;

namespace PLATE.Tests
{
    /// <summary>
    /// Shape of the F12 settings. Cheap to check, and the mistakes it catches
    /// (a knob group missing a side, a range that lets a category become immortal)
    /// are invisible until someone plays a raid with them.
    /// </summary>
    public class ConfigTests : IClassFixture<GameFixture>
    {
        private readonly GameFixture _game;

        public ConfigTests(GameFixture game)
        {
            _game = game;
        }

        private bool Skip => !_game.Available;

        private const string PlayerSuffix = ": Player";

        /// <summary>
        /// Anything split per side must be split all the way: half a group means one
        /// faction silently keeps the default while the other two are tunable.
        ///
        /// The sibling is looked up by key across the whole file rather than within the
        /// section, because four of these groups are deliberately read across two: the
        /// ": Player" half sits in "7. Player Survivability" so that everything deciding
        /// how long you last is in one place, and PMC and Scav stay in "3. Blood &amp;
        /// trauma". What must not happen is a side going missing altogether.
        /// </summary>
        [Fact]
        public void Per_category_knobs_come_in_complete_sets()
        {
            if (Skip) return;

            var keys = PlateClientConfig.BleedRatePlayer.ConfigFile.Keys.ToList();
            var groups = keys.Where(k => k.Key.EndsWith(PlayerSuffix)).ToList();

            Assert.True(groups.Count >= 5,
                $"expected the known per-category groups, found {groups.Count}");

            var missing = new List<string>();
            foreach (var player in groups)
            {
                var stem = player.Key.Substring(0, player.Key.Length - PlayerSuffix.Length);
                foreach (var side in new[] { ": PMC", ": Scav" })
                {
                    if (!keys.Any(k => k.Key == stem + side))
                    {
                        missing.Add(stem + side);
                    }
                }
            }

            Assert.True(missing.Count == 0, "incomplete per-category groups: " +
                                            string.Join(", ", missing));
        }

        /// <summary>
        /// The ": Player" knobs that moved into section 7 are bound where the
        /// reorganisation put them, and each retired key they moved from is still bound
        /// in the section it came from — that read is the only thing standing between an
        /// upgrading player and a silently reset tuning. The old section is pinned per
        /// key: four came from "3. Blood &amp; trauma" (v4) and the damage scale from
        /// "2. Ballistics" (v5).
        /// </summary>
        [Fact]
        public void Moved_player_knobs_can_still_read_their_old_home()
        {
            if (Skip) return;

            foreach (var entry in new ConfigEntryBase[]
            {
                PlateClientConfig.DeathForPlayer,
                PlateClientConfig.InternalBleedPlayer,
                PlateClientConfig.BleedRatePlayer,
                PlateClientConfig.FractureCollapsePlayer,
                PlateClientConfig.DamageScalePlayer,
            })
            {
                Assert.StartsWith("7.", entry.Definition.Section);
            }

            var cameFrom = new (ConfigEntryBase Legacy, string Section, string Key)[]
            {
                (PlateClientConfig.LegacyDeathForPlayer, "3. Blood & trauma",
                    "Death from bleeding: Player"),
                (PlateClientConfig.LegacyInternalBleedPlayer, "3. Blood & trauma",
                    "Internal bleeding: Player"),
                (PlateClientConfig.LegacyBleedRatePlayer, "3. Blood & trauma",
                    "Bleed rate: Player"),
                (PlateClientConfig.LegacyFractureCollapsePlayer, "3. Blood & trauma",
                    "Fracture collapse: Player"),
                (PlateClientConfig.LegacyDamageScalePlayer, "2. Ballistics",
                    "Damage scale: Player"),
            };

            foreach (var (legacy, section, key) in cameFrom)
            {
                Assert.Equal(section, legacy.Definition.Section);
                Assert.Equal(key, legacy.Definition.Key);
            }

            // it changes how a destroyed part behaves for bots too, so it is not a
            // player-survivability switch and must not drift into section 7
            foreach (var entry in new ConfigEntryBase[]
            {
                PlateClientConfig.OverflowMode,
                PlateClientConfig.OverflowArmsPct,
                PlateClientConfig.OverflowLegsPct,
                PlateClientConfig.OverflowStomachPct,
            })
            {
                Assert.StartsWith("3.", entry.Definition.Section);
            }
        }

        /// <summary>
        /// "Limb hits can kill" became "Damage overflow" in v23, in the same section. The
        /// migration reads the old pair, so it has to stay bound under exactly the name
        /// older releases wrote, and stay out of the settings line like every retired key.
        /// </summary>
        [Fact]
        public void Retired_limb_switch_can_still_be_read()
        {
            if (Skip) return;

            var def = PlateClientConfig.LegacyLimbHitsCanKill.Definition;
            Assert.Equal("3. Blood & trauma", def.Section);
            Assert.Equal("Limb hits can kill", def.Key);

            var legacy = PlateClientConfig.LegacyLimbHitsCanKill;
            var saved = legacy.Value;
            try
            {
                legacy.Value = !legacy.Value;
                Assert.DoesNotContain("Limb hits can kill=",
                    PlateClientConfig.ChangedSettings());
            }
            finally
            {
                legacy.Value = saved;
            }
        }

        /// <summary>
        /// The overflow is the game's until someone picks otherwise, and the custom shares
        /// start on the game's own numbers — so switching to FullCustom changes nothing
        /// until a slider moves. The vanilla figures are globals.json: HandsOverdamage 0.7,
        /// LegsOverdamage 1.0, StomachOverdamage 1.5, and OverDamageReceivedMultiplier 0.7
        /// on every receiving part.
        /// </summary>
        [Fact]
        public void Overflow_defaults_are_vanilla()
        {
            if (Skip) return;

            const float received = 0.7f;
            Assert.Equal(DamageOverflowMode.FullVanilla,
                (DamageOverflowMode)PlateClientConfig.OverflowMode.DefaultValue);
            Assert.Equal(0.7f * received * DamageOverflow.PercentPerUnit,
                (float)PlateClientConfig.OverflowArmsPct.DefaultValue, 3);
            Assert.Equal(1.0f * received * DamageOverflow.PercentPerUnit,
                (float)PlateClientConfig.OverflowLegsPct.DefaultValue, 3);
            Assert.Equal(1.5f * received * DamageOverflow.PercentPerUnit,
                (float)PlateClientConfig.OverflowStomachPct.DefaultValue, 3);

            foreach (var entry in new[]
            {
                PlateClientConfig.OverflowArmsPct,
                PlateClientConfig.OverflowLegsPct,
                PlateClientConfig.OverflowStomachPct,
            })
            {
                AssertRange(entry, 0f, 200f);
            }
        }

        /// <summary>
        /// The journal's settings line is what a bug report is read against, so it must
        /// list settings and nothing else. A retired key holds whatever the player had
        /// before the move — precisely when the migration matters — and it shares its
        /// name with the live key it fed, so printing it put the same name in the line
        /// twice with no way to tell which was which.
        /// </summary>
        [Fact]
        public void Retired_keys_stay_out_of_the_settings_line()
        {
            if (Skip) return;

            var legacy = PlateClientConfig.LegacyBleedRatePlayer;
            var live = PlateClientConfig.BleedRatePlayer;
            var savedLegacy = legacy.Value;
            var savedLive = live.Value;

            try
            {
                // both off their defaults, and both called "Bleed rate: Player"
                legacy.Value = 0.25f;
                live.Value = 0.5f;

                var line = PlateClientConfig.ChangedSettings();

                // built from the values rather than written out: the line is formatted in
                // the current culture, and the test host's is not necessarily invariant
                Assert.Equal(1, CountOccurrences(line, "Bleed rate: Player="));
                Assert.Contains($"Bleed rate: Player={live.Value}", line);
                Assert.DoesNotContain($"Bleed rate: Player={legacy.Value}", line);
            }
            finally
            {
                legacy.Value = savedLegacy;
                live.Value = savedLive;
            }
        }

        private static int CountOccurrences(string haystack, string needle)
        {
            var n = 0;
            for (var i = haystack.IndexOf(needle, StringComparison.Ordinal); i >= 0;
                 i = haystack.IndexOf(needle, i + needle.Length, StringComparison.Ordinal))
            {
                n++;
            }

            return n;
        }

        /// <summary>
        /// Bleeding may be switched off entirely for a side; damage may not — a zero
        /// damage scale is not a tuning option, it is an invulnerable faction.
        /// </summary>
        [Fact]
        public void Tuning_multiplier_ranges_are_intentional()
        {
            if (Skip) return;

            foreach (var entry in new[]
            {
                PlateClientConfig.BleedRatePlayer,
                PlateClientConfig.BleedRatePmc,
                PlateClientConfig.BleedRateScav,
            })
            {
                AssertRange(entry, 0f, 10f);
            }

            foreach (var entry in new[]
            {
                PlateClientConfig.DamageScalePlayer,
                PlateClientConfig.DamageScalePmc,
                PlateClientConfig.DamageScaleScav,
            })
            {
                AssertRange(entry, 0.1f, 10f);
            }
        }

        /// <summary>
        /// Splitting a knob per side must not quietly reset everyone's tuning: the v3
        /// migration carries the value saved under the retired key into the three that
        /// replaced it. That read only works while section and key match what the older
        /// release wrote into the cfg, so the strings are pinned here and the read is
        /// exercised against a real file.
        /// </summary>
        [Fact]
        public void Retired_damage_scale_seeds_the_per_category_ones()
        {
            if (Skip) return;

            var def = PlateClientConfig.LegacyDamageScale.Definition;
            Assert.Equal("2. Ballistics", def.Section);
            Assert.Equal("Damage scale", def.Key);

            var path = Path.Combine(Path.GetTempPath(),
                "plate-legacy-" + Guid.NewGuid().ToString("N") + ".cfg");
            File.WriteAllText(path, "[" + def.Section + "]" + Environment.NewLine +
                                    def.Key + " = 0.7" + Environment.NewLine);

            var seeded = new ConfigFile(path, true)
                .Bind(def.Section, def.Key, 1.0f, "").Value;
            File.Delete(path);

            Assert.Equal(0.7f, seeded, 3);
        }

        /// <summary>
        /// A hit whose victim cannot be identified still has to be scaled by something.
        /// </summary>
        [Fact]
        public void Unidentified_participant_falls_into_the_pmc_bucket()
        {
            if (Skip) return;

            Assert.Equal(2f, PlateBloodManager.CategoryValue(null, 1f, 2f, 3f));
        }

        /// <summary>
        /// The survivability overrides exist to be switched on by someone who wants them.
        /// Out of the box they must change nothing at all: a default that drifted here
        /// would quietly rewrite every raid for everyone who never opened section 7, and
        /// it would look like the wound model had changed rather than a switch.
        /// </summary>
        [Fact]
        public void Survivability_overrides_are_off_by_default()
        {
            if (Skip) return;

            Assert.False(PlateClientConfig.PreventPlayerDeath.Value);
            Assert.Equal(1f, PlateClientConfig.PlayerBleedChance.Value);
            Assert.True(PlateClientConfig.PlayerOrganCrits.Value);

            // a bleeding chance above 1 would invent bleedings the model never found,
            // which is the one thing this knob is not for
            AssertRange(PlateClientConfig.PlayerBleedChance, 0f, 1f);

            foreach (var entry in new ConfigEntryBase[]
            {
                PlateClientConfig.PreventPlayerDeath,
                PlateClientConfig.PlayerBleedChance,
                PlateClientConfig.PlayerOrganCrits,
            })
            {
                Assert.StartsWith("7.", entry.Definition.Section);
            }
        }

        [Fact]
        public void Babt_model_is_a_regular_F12_choice_with_extended_as_default()
        {
            if (Skip) return;

            Assert.Equal(BabtRuntimeMode.Extended, PlateClientConfig.BabtMode.Value);
            Assert.Equal("BABT model", PlateClientConfig.BabtMode.Definition.Key);
            Assert.Equal(new[] { "Simple", "Extended" },
                System.Enum.GetNames(typeof(BabtRuntimeMode)));
            Assert.False(PlateClientConfig.BabtMode.Description.Tags
                .OfType<ConfigurationManagerAttributes>().Single().IsAdvanced ?? false);
        }

        [Fact]
        public void Babt_regions_do_not_reuse_the_thorax_profile_for_other_anatomy()
        {
            if (Skip) return;

            Assert.Equal("Thorax", BallisticsPatches.BabtBodyRegion(
                EBodyPartColliderType.RibcageUp));
            Assert.Equal("Head", BallisticsPatches.BabtBodyRegion(
                EBodyPartColliderType.HeadCommon));
            Assert.Equal("Abdomen", BallisticsPatches.BabtBodyRegion(
                EBodyPartColliderType.Pelvis));
            Assert.Equal("Neck", BallisticsPatches.BabtBodyRegion(
                EBodyPartColliderType.NeckFront));
            Assert.Equal("Limb", BallisticsPatches.BabtBodyRegion(
                EBodyPartColliderType.LeftForearm));
        }

        /// <summary>
        /// Every override is about the local player, so anyone the mod cannot identify as
        /// you has to come out of the gates untouched — a null target reaching these from
        /// a grenade or a fragment must not silently become invulnerable.
        /// </summary>
        [Fact]
        public void Overrides_leave_everyone_who_is_not_you_alone()
        {
            if (Skip) return;

            Assert.True(PlateBloodManager.OrganCritsAllowed(null));
            Assert.Equal(1f, PlateBloodManager.BleedChanceFactor(null));
            Assert.True(PlateBloodManager.BleedRollPasses(null));
        }

        /// <summary>
        /// One body for the whole config: the blood volume is the body mass times the blood
        /// per kilogram (ANSUR II 85.5 kg x 70 ml/kg), and the BABT mass that used to be a
        /// second number for the same body is retired.
        /// </summary>
        [Fact]
        public void One_body_mass_derives_the_blood_volume()
        {
            if (Skip) return;

            Assert.Equal(85.5f, (float)PlateClientConfig.BodyMassKg.DefaultValue);
            Assert.Equal(70f, (float)PlateClientConfig.BloodPerKgMl.DefaultValue);
            Assert.Equal(PlateClientConfig.BodyMassKg.Value * PlateClientConfig.BloodPerKgMl.Value,
                PlateClientConfig.BloodVolumeMl);

            var keys = PlateClientConfig.BodyMassKg.ConfigFile.Keys
                .Where(k => k.Key.IndexOf("body mass", StringComparison.OrdinalIgnoreCase) >= 0)
                .Select(k => k.Key).ToList();
            Assert.Contains("Body mass, kg", keys);
            var changed = PlateClientConfig.ChangedSettings();
            Assert.DoesNotContain("BABT body mass", changed);
        }

        /// <summary>
        /// The circulation, hemostasis and shock tests run on tunings written out in the
        /// tests; they are the shipped defaults, or the anchors they check are not the
        /// model's.
        /// </summary>
        [Fact]
        public void The_blood_model_tests_run_on_the_shipped_defaults()
        {
            if (Skip) return;

            var c = CirculationTests.Shipped();
            Assert.Equal(c.StressedShare, (float)PlateClientConfig.CircStressedShare.DefaultValue);
            Assert.Equal(c.CollapseLoss, (float)PlateClientConfig.CircCollapseLoss.DefaultValue);
            Assert.Equal(c.ReflexTimeSec, (float)PlateClientConfig.CircReflexTimeSec.DefaultValue);
            Assert.Equal(c.VasoGain, (float)PlateClientConfig.CircVasoGain.DefaultValue);
            Assert.Equal(c.BaroSaturation, (float)PlateClientConfig.CircBaroSaturation.DefaultValue);
            Assert.Equal(c.CollapsePressure, (float)PlateClientConfig.CircCollapseMap.DefaultValue);

            var h = HemostasisTests.Shipped();
            Assert.Equal(h.OozeShortestHp, (float)PlateClientConfig.GuaranteedBleedMinDamage.DefaultValue);
            Assert.Equal(h.OozeShortestSec, (float)PlateClientConfig.OozeShortestStopSec.DefaultValue);
            Assert.Equal(h.OozeLongestHp, (float)PlateClientConfig.OozeLongestAtHp.DefaultValue);
            Assert.Equal(h.OozeLongestSec, (float)PlateClientConfig.OozeLongestStopSec.DefaultValue);
            Assert.Equal(h.OozeStoppedAt, (float)PlateClientConfig.OozeStoppedAt.DefaultValue);
            Assert.Equal(h.ClotPressure, (float)PlateClientConfig.ClotPressure.DefaultValue);
            Assert.Equal(h.RebleedPressure, (float)PlateClientConfig.RebleedPressure.DefaultValue);
            Assert.Equal(h.ClotTimeSec, (float)PlateClientConfig.ClotTimeSec.DefaultValue);
            Assert.Equal(h.ClotResidual, (float)PlateClientConfig.ClotResidual.DefaultValue);
            Assert.Equal(h.CoagulopathyFactor, (float)PlateClientConfig.CoagulopathyFactor.DefaultValue);

            var s = ShockDebtTests.Shipped();
            Assert.Equal(s.RestingVo2MlKgMin, (float)PlateClientConfig.RestingVo2MlKgMin.DefaultValue);
            Assert.Equal(s.CriticalDeliveryShare,
                (float)PlateClientConfig.CriticalDeliveryShare.DefaultValue);
            Assert.Equal(s.LethalDebtMlKg, (float)PlateClientConfig.LethalOxygenDebtMlKg.DefaultValue);
            Assert.Equal(s.CoagulopathyDebtShare,
                (float)PlateClientConfig.CoagulopathyDebtShare.DefaultValue);
            Assert.Equal(s.CollapseTimeSec, (float)PlateClientConfig.CircCollapseTimeSec.DefaultValue);

            // the vessel rates the whole-model tests bleed at
            Assert.Equal(85f, (float)PlateClientConfig.CardiacOutputMlSec.DefaultValue);
            Assert.Equal(6.67f, (float)PlateClientConfig.FemoralRestingFlowMlSec.DefaultValue);
            Assert.Equal(3.5f, (float)PlateClientConfig.OpenVesselFlowGain.DefaultValue);
            Assert.Equal(3f, (float)PlateClientConfig.OrganBleedMlSec.DefaultValue);
        }

        private static void AssertRange(ConfigEntry<float> entry, float min, float max)
        {
            var range = entry.Description.AcceptableValues as AcceptableValueRange<float>;
            Assert.True(range != null, $"{entry.Definition.Key} has no range");
            Assert.Equal(min, range.MinValue);
            Assert.Equal(max, range.MaxValue);
        }
    }
}
