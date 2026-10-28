using System.Collections.Generic;
using BepInEx.Configuration;
using EFT.InventoryLogic;
using PLATE.Client.Ballistics;
using PLATE.Client.Blood;
using UnityEngine;

namespace PLATE.Client
{
    /// <summary>
    /// Duck-typed attributes for BepInEx ConfigurationManager (F12): read via reflection
    /// by field names. IsAdvanced settings are only visible with the "Advanced" checkbox.
    /// </summary>
    /// <summary>
    /// What the obstacle journal writes into events-obstacles-hits.log. Public because
    /// BepInEx binds it (same rule as <see cref="Overlay.LabelProjection"/>).
    ///
    /// EveryHit is the debugging channel — the model's and the engine's reading of each
    /// collision, side by side. Aggregated is the survey — one line per prop per window,
    /// chords averaged — for walking a map and classifying prop names. They are one
    /// setting rather than two toggles because they answer the same question ("what do
    /// I want in the obstacle file?") and having both on floods the survey chunks with
    /// per-hit noise.
    /// </summary>
    public enum ObstacleLogMode
    {
        Off,
        EveryHit,
        Aggregated,
    }

    /// <summary>
    /// Player-facing BABT choice. Simple retains the established stopped-round
    /// model; Extended applies the armor/body transfer calculation.
    /// </summary>
    public enum BabtRuntimeMode
    {
        Simple,
        Extended,
    }

    /// <summary>
    /// Where the excess of a hit goes once it has emptied the part it struck. Public
    /// because BepInEx binds it. The routes themselves are <see cref="Blood.DamageOverflow"/>.
    /// </summary>
    public enum DamageOverflowMode
    {
        /// <summary>The game's spill, untouched.</summary>
        FullVanilla,

        /// <summary>The game's distribution, our share per source.</summary>
        FullCustom,

        /// <summary>Only into the part the source is attached to; a leg stops at a
        /// destroyed stomach.</summary>
        Nearest,

        /// <summary>As Nearest, but a leg passes on through a destroyed stomach to the
        /// thorax.</summary>
        NearestCascade,

        /// <summary>Only from the stomach into the thorax.</summary>
        Torso,

        /// <summary>No spill at all.</summary>
        None,
    }

    internal sealed class ConfigurationManagerAttributes
    {
        public bool? IsAdvanced;
        public bool? Browsable;
        public int? Order;
    }

    /// <summary>
    /// Client-side config. Normal F12 mode exposes gameplay tuning only;
    /// formula constants and debug options sit behind the Advanced checkbox
    /// (every formula constant lives in the config, but they are kept out of
    /// the regular user's face).
    /// </summary>
    public static class PlateClientConfig
    {
        // --- Modules ---
        public static ConfigEntry<bool> BallisticsEnabled;
        public static ConfigEntry<bool> BloodEnabled;
        public static ConfigEntry<bool> ObstacleEnabled;
        public static ConfigEntry<bool> BotBehaviourEnabled;

        // --- 9. Bot behaviour ---
        public static ConfigEntry<bool> SelfPreservationPmc;
        public static ConfigEntry<bool> SelfPreservationScav;
        public static ConfigEntry<bool> ScenarioHideAndHeal;
        public static ConfigEntry<bool> ScenarioProneAndHeal;
        public static ConfigEntry<bool> ScenarioHemostaticFirst;
        public static ConfigEntry<bool> ScenarioRunToExfil;
        public static ConfigEntry<bool> ScenarioLastStand;
        public static ConfigEntry<bool> ScenarioTiredOfThis;
        public static ConfigEntry<float> TiredOfThisChance;
        public static ConfigEntry<bool> ScenarioWindedCover;
        public static ConfigEntry<bool> ScenarioDazed;
        public static ConfigEntry<bool> ScenarioLimpingHolds;
        public static ConfigEntry<bool> ScenarioSuppressed;
        public static ConfigEntry<float> AwareMinSec;
        public static ConfigEntry<float> AwareMaxSec;
        public static ConfigEntry<float> BleedNoticeMlSec;
        public static ConfigEntry<float> LethalHorizonSec;
        public static ConfigEntry<float> ProneHorizonSec;
        public static ConfigEntry<float> StimHorizonSec;
        public static ConfigEntry<float> FightBackDistanceM;
        public static ConfigEntry<float> CoverSearchRadiusM;
        public static ConfigEntry<float> CoverMinThreatDistanceM;
        public static ConfigEntry<float> HealCancelDamage;
        public static ConfigEntry<float> WindedCrouchSeverity;
        public static ConfigEntry<float> WindedProneSeverity;
        public static ConfigEntry<float> NearCoverRadiusM;
        public static ConfigEntry<float> WindedProneCoverBeyondM;
        public static ConfigEntry<float> SuppressCoverRadiusM;
        public static ConfigEntry<float> SuppressRepeatSec;
        public static ConfigEntry<float> SuppressQuietSec;
        public static ConfigEntry<float> SuppressMinMagazine;
        public static ConfigEntry<float> ExfilReachM;
        public static ConfigEntry<float> ExfilFightDistanceM;
        public static ConfigEntry<float> ExfilFightSec;
        public static ConfigEntry<float> WalkSpeedMps;
        public static ConfigEntry<float> SprintSpeedMps;
        public static ConfigEntry<float> TiredOfThisDistanceM;
        public static ConfigEntry<float> DazedSec;
        public static ConfigEntry<float> DazedAimRadiusM;
        public static ConfigEntry<float> DazedSprayM;
        public static ConfigEntry<float> DazedRetreatM;
        public static ConfigEntry<bool> ArmedGrenadeDrops;
        public static ConfigEntry<bool> ScenarioMedic;
        public static ConfigEntry<bool> ScenarioFear;
        public static ConfigEntry<bool> ScenarioWithdraw;
        public static ConfigEntry<bool> ScenarioPanic;
        public static ConfigEntry<bool> ScenarioSniper;
        public static ConfigEntry<bool> ScenarioLeaveFallen;
        public static ConfigEntry<bool> ScenarioBluntReflex;
        public static ConfigEntry<float> FearDecaySec;
        public static ConfigEntry<float> FearPerHit;
        public static ConfigEntry<float> FearPerNearMiss;
        public static ConfigEntry<float> FearPerFallen;
        public static ConfigEntry<float> FearPerTier;
        public static ConfigEntry<float> FearOutnumbered;
        public static ConfigEntry<float> FearTemperPmc;
        public static ConfigEntry<float> FearTemperScav;
        public static ConfigEntry<float> FearTemperTimid;
        public static ConfigEntry<float> FearTemperBold;
        public static ConfigEntry<float> FearCautious;
        public static ConfigEntry<float> FearWithdraw;
        public static ConfigEntry<float> FearPanic;
        public static ConfigEntry<float> PanicSec;
        public static ConfigEntry<float> PanicCooldownSec;
        public static ConfigEntry<float> WithdrawDistanceM;
        public static ConfigEntry<float> EnemySeenRecentSec;
        public static ConfigEntry<float> SniperCrawlAfterSec;
        public static ConfigEntry<float> FallenRadiusM;
        public static ConfigEntry<float> FallenRecentSec;
        public static ConfigEntry<float> MedicRadiusM;
        public static ConfigEntry<float> MedicEnemyClearM;
        public static ConfigEntry<float> MedicReachM;
        public static ConfigEntry<float> MedicGiveUpSec;
        public static ConfigEntry<float> BluntReflexSeverity;
        public static ConfigEntry<float> BluntReflexSec;
        public static ConfigEntry<float> HelpRequestSec;
        public static ConfigEntry<bool> OverlayEnabled;

        // --- Ballistics ---
        public static ConfigEntry<float> FleshRetentionAp;
        public static ConfigEntry<float> FleshRetentionHp;
        public static ConfigEntry<float> ArmorMitigationK;
        public static ConfigEntry<float> ArmorMitigationMin;
        public static ConfigEntry<float> ArmorResistPerClass;
        public static ConfigEntry<float> ArmorDurabilityFloor;
        public static ConfigEntry<bool> BabtEnabled;
        public static ConfigEntry<BabtRuntimeMode> BabtMode;
        public static ConfigEntry<float> BabtBc1;
        public static ConfigEntry<float> BabtBc2;
        public static ConfigEntry<float> BabtPlateauDamage;
        public static ConfigEntry<float> BabtMaxDamage;
        public static ConfigEntry<float> BabtWallCm;
        public static ConfigEntry<float> BabtEnergyScale;
        public static ConfigEntry<float> BabtInternalBleedRate;

        // impact spot, pad and deformation criteria of the Extended BABT (MODEL.md, BABT)
        public static ConfigEntry<float> BabtBulgeRadiusCalibres;
        public static ConfigEntry<float> BabtPadSpreadDeg;
        public static ConfigEntry<float> BabtChestDepthCm;
        public static ConfigEntry<float> BabtVcAis4;
        public static ConfigEntry<float> BabtCompressionAis4;
        public static ConfigEntry<float> BabtAbdomenDepthCm;
        public static ConfigEntry<float> BabtAbdomenVcAis4;
        public static ConfigEntry<float> BabtAbdomenCompressionAis4;
        public static ConfigEntry<float> BabtAbdomenForceAis4Kn;
        public static ConfigEntry<float> BabtHpPerAisSquare;
        public static ConfigEntry<float> BabtAisCap;
        public static ConfigEntry<float> BabtWitnessBfsAis1Mm;
        public static ConfigEntry<float> BabtWitnessBfsAis4Mm;
        public static ConfigEntry<bool> FragRescale;
        public static ConfigEntry<bool> PhysDamageModel;
        public static ConfigEntry<bool> PhysArmorModel;
        public static ConfigEntry<float> LegacyDamageScale;
        public static ConfigEntry<float> DamageScalePlayer;
        public static ConfigEntry<float> DamageScalePmc;
        public static ConfigEntry<float> DamageScaleScav;
        public static ConfigEntry<bool> ArmorLocalDegradation;
        public static ConfigEntry<bool> OrganZones;
        public static ConfigEntry<float> MinimumHitDamageHp;
        public static ConfigEntry<float> OrganTissueStrengthMPa;
        public static ConfigEntry<float> OrganKHeart;
        public static ConfigEntry<float> OrganKLiver;
        public static ConfigEntry<float> OrganKSpine;
        public static ConfigEntry<float> OrganArrestChance;
        public static ConfigEntry<float> OrganAvulsionChance;
        public static ConfigEntry<float> OrganLiverRadiusMm;
        public static ConfigEntry<float> OrganBleedMlSec;
        public static ConfigEntry<float> BleedVesselsTorso;
        public static ConfigEntry<float> BleedVesselsJunction;
        public static ConfigEntry<float> BleedVesselsLimb;
        public static ConfigEntry<float> BleedVesselsHead;
        public static ConfigEntry<float> BleedHeavyMaxChance;
        public static ConfigEntry<float> YawSpreadSigma;
        public static ConfigEntry<float> TissueSpread;
        public static ConfigEntry<float> ZoneShiftMm;
        // Replaced by the organ zones of the head and neck (v24); read once by the migration.
        public static ConfigEntry<float> LegacyVitalBrainMult;
        public static ConfigEntry<float> LegacyVitalJawMult;
        public static ConfigEntry<float> LegacyVitalNeckMult;
        public static ConfigEntry<float> OrganKBrain;
        public static ConfigEntry<float> OrganBrainLethalMm;
        public static ConfigEntry<float> OrganSkullShell;
        public static ConfigEntry<float> OrganNeckShell;
        public static ConfigEntry<float> OrganSpineStrip;
        public static ConfigEntry<float> OrganStripCrossShare;
        public static ConfigEntry<float> OrganLiverHeightShare;
        public static ConfigEntry<string> OrganGeoHeart;
        public static ConfigEntry<string> OrganGeoLiverLeftLobe;
        public static ConfigEntry<string> OrganGeoSpleen;
        public static ConfigEntry<string> OrganGeoAortaChest;
        public static ConfigEntry<string> OrganGeoAortaAbdomen;
        public static ConfigEntry<string> OrganGeoAortaPelvis;
        public static ConfigEntry<string> OrganGeoIliac;
        public static ConfigEntry<float> OrganFemoralTopOffset;
        public static ConfigEntry<float> OrganFemoralBottomOffset;
        public static ConfigEntry<float> OrganFemoralRadiusMm;
        public static ConfigEntry<float> OrganKSpleen;
        public static ConfigEntry<float> OrganSpleenRadiusMm;
        public static ConfigEntry<float> OrganSpleenBleedShare;
        public static ConfigEntry<float> OrganSplenicRestingFlowMlSec;
        public static ConfigEntry<float> FragEnergyShare;
        public static ConfigEntry<float> GrenadeFragmentRange;
        public static ConfigEntry<bool> FragmentsStoppedByArmor;
        public static ConfigEntry<float> FragBlockEnergyJ;
        public static ConfigEntry<float> FragBlockClassFactor;
        public static ConfigEntry<float> LargeFragShare;
        public static ConfigEntry<float> LargeFragEnergyMult;
        public static ConfigEntry<bool> BlastBarotrauma;
        public static ConfigEntry<float> BlastInternalMinDamage;
        public static ConfigEntry<float> BlastInternalFullDamage;
        public static ConfigEntry<float> BlastInternalMlSec;

        // --- Blood & trauma ---
        public static ConfigEntry<float> BodyMassKg;
        public static ConfigEntry<float> BloodPerKgMl;
        public static ConfigEntry<float> BleedHeavyTorso;
        public static ConfigEntry<float> BleedHeavyLeg;
        public static ConfigEntry<float> BleedHeavyArm;
        public static ConfigEntry<float> BleedLight;
        public static ConfigEntry<float> LegacyFemoralChance;
        public static ConfigEntry<float> FemoralRestingFlowMlSec;
        public static ConfigEntry<float> CardiacOutputMlSec;
        public static ConfigEntry<float> StomachDestroyedBleed;
        // circulation (docs/MODEL.md, Blood and trauma → Circulation)
        public static ConfigEntry<float> MapAtRestMmHg;
        public static ConfigEntry<float> ShockLineMmHg;
        public static ConfigEntry<float> CircStressedShare;
        public static ConfigEntry<float> CircCollapseLoss;
        public static ConfigEntry<float> CircReflexTimeSec;
        public static ConfigEntry<float> CircVasoGain;
        public static ConfigEntry<float> CircBaroSaturation;
        public static ConfigEntry<float> CircCollapseMap;
        public static ConfigEntry<float> CircCollapseTimeSec;
        public static ConfigEntry<float> WoundFlowExponent;
        public static ConfigEntry<float> OpenVesselFlowGain;
        // hemostasis
        public static ConfigEntry<float> OozeShortestStopSec;
        public static ConfigEntry<float> OozeLongestStopSec;
        public static ConfigEntry<float> OozeLongestAtHp;
        public static ConfigEntry<float> OozeStoppedAt;
        public static ConfigEntry<float> ClotPressure;
        public static ConfigEntry<float> RebleedPressure;
        public static ConfigEntry<float> ClotTimeSec;
        public static ConfigEntry<float> ClotResidual;
        public static ConfigEntry<float> CoagulopathyFactor;
        public static ConfigEntry<float> CoagulopathyDebtShare;
        // shock
        public static ConfigEntry<float> RestingVo2MlKgMin;
        public static ConfigEntry<float> CriticalDeliveryShare;
        public static ConfigEntry<float> LethalOxygenDebtMlKg;
        // retired in v26 by the circulation model
        public static ConfigEntry<float> LegacyBloodMaxMl;
        public static ConfigEntry<float> LegacySelfLimitBeta;
        public static ConfigEntry<float> LegacyFemoralBleedMlSec;
        public static ConfigEntry<float> LegacyCardiacOutputCap;
        public static ConfigEntry<float> LegacyBabtBodyMassKg;
        public static ConfigEntry<float> LegacyAortaBleedShare;
        // "Leg/Arm destroyed bleed" retired: a destroyed limb now opens a heavy external
        // bleed, whose rate comes from BleedHeavyLeg/BleedHeavyArm (or the femoral branch)
        public static ConfigEntry<DamageOverflowMode> OverflowMode;
        public static ConfigEntry<float> OverflowArmsPct;
        public static ConfigEntry<float> OverflowLegsPct;
        public static ConfigEntry<float> OverflowStomachPct;
        public static ConfigEntry<bool> CrippleEnabled;
        public static ConfigEntry<float> CrippleStaminaCoeff;
        public static ConfigEntry<float> CrippleSpeedLimit;
        public static ConfigEntry<bool> FractureCollapsePlayer;
        public static ConfigEntry<bool> FractureCollapsePmc;
        public static ConfigEntry<bool> FractureCollapseScav;
        public static ConfigEntry<bool> LumbarParalysisPlayer;
        public static ConfigEntry<bool> LumbarParalysisPmc;
        public static ConfigEntry<bool> LumbarParalysisScav;
        public static ConfigEntry<float> ParalysisCrawlSpeed;
        public static ConfigEntry<bool> DamageLagPlayer;
        public static ConfigEntry<bool> DamageLagPmc;
        public static ConfigEntry<bool> DamageLagScav;
        public static ConfigEntry<float> DamageLagLowEnergyJ;
        public static ConfigEntry<float> DamageLagCapMaxS;
        public static ConfigEntry<float> DamageLagHighEnergyJ;
        public static ConfigEntry<float> DamageLagCapMinS;
        public static ConfigEntry<bool> WindedPlayer;
        public static ConfigEntry<bool> WindedPmc;
        public static ConfigEntry<bool> WindedScav;
        public static ConfigEntry<float> WindedOnsetJ;
        public static ConfigEntry<float> WindedFullJ;
        public static ConfigEntry<float> WindedMaxLockSec;
        // retired in v25: the disorientation became the "Dazed" scenario of section 9
        public static ConfigEntry<float> LegacyWindedDisorientSec;
        public static ConfigEntry<float> LegacyDisorientAimRadiusM;
        public static ConfigEntry<float> LegacyDisorientSprayM;
        public static ConfigEntry<float> LegacyDisorientRetreatM;
        public static ConfigEntry<float> FractureFallDelay;
        public static ConfigEntry<float> FractureEnergyMin;
        public static ConfigEntry<float> FractureEnergyFull;
        public static ConfigEntry<float> BoneChanceThigh;
        public static ConfigEntry<float> BoneChanceCalf;
        public static ConfigEntry<float> BoneChanceUpperArm;
        public static ConfigEntry<float> BoneChanceForearm;
        public static ConfigEntry<float> FractureDestroyedMult;
        public static ConfigEntry<float> FractureChanceMultPlayer;
        public static ConfigEntry<float> FractureChanceMultPmc;
        public static ConfigEntry<float> FractureChanceMultScav;
        public static ConfigEntry<bool> SurgeryHealsFracture;
        public static ConfigEntry<bool> BrokenLegGroundsBots;
        public static ConfigEntry<float> GuaranteedBleedMinDamage;
        public static ConfigEntry<float> ThresholdTier1;
        public static ConfigEntry<float> ThresholdTier2;
        public static ConfigEntry<float> ThresholdTier3;
        public static ConfigEntry<float> DeathThreshold;
        public static ConfigEntry<bool> DeathForPlayer;
        public static ConfigEntry<bool> DeathForPmc;
        public static ConfigEntry<bool> DeathForScav;
        public static ConfigEntry<bool> SurgeryStopsBleeding;
        public static ConfigEntry<bool> InternalBleedPlayer;
        public static ConfigEntry<bool> InternalBleedPmc;
        public static ConfigEntry<bool> InternalBleedScav;
        public static ConfigEntry<float> BleedRatePlayer;
        public static ConfigEntry<float> BleedRatePmc;
        public static ConfigEntry<float> BleedRateScav;
        public static ConfigEntry<float> PassiveRegenMlMin;
        public static ConfigEntry<bool> HeartbeatAtTier2;
        public static ConfigEntry<bool> FatigueAtTier2;
        public static ConfigEntry<bool> Tier3MovementBan;
        public static ConfigEntry<float> ContusionTier3Strength;
        public static ConfigEntry<float> TransfusionMlPerUse;
        public static ConfigEntry<bool> HemostaticStopsInternal;
        public static ConfigEntry<float> HemostaticInternalResidual;
        public static ConfigEntry<float> PerfotoranVolumeMl;

        // --- Overlay ---
        public static ConfigEntry<bool> OverlayFloatingText;
        public static ConfigEntry<bool> OverlayPanelVisible;
        public static ConfigEntry<KeyboardShortcut> OverlayPanelKey;
        public static ConfigEntry<int> OverlayPanelMaxLines;
        public static ConfigEntry<float> OverlayFloatSeconds;
        public static ConfigEntry<bool> OverlayOnlyMyFights;
        public static ConfigEntry<bool> OverlayLogHits;
        public static ConfigEntry<float> OverlayMaxFloatDistance;
        public static ConfigEntry<bool> MarkersEnabled;
        public static ConfigEntry<float> MarkerTtlSec;
        public static ConfigEntry<int> MarkerBuffer;
        public static ConfigEntry<float> MarkerPointScale;
        public static ConfigEntry<float> MarkerRayScale;
        public static ConfigEntry<float> MarkerTextScale;
        public static ConfigEntry<Overlay.LabelProjection> MarkerLabelProjection;
        public static ConfigEntry<bool> CorpseHealthTab;
        public static ConfigEntry<bool> LedgerDetails;
        public static ConfigEntry<bool> LedgerLegend;
        public static ConfigEntry<int> LedgerMaxHits;
        public static ConfigEntry<bool> CorpseTabDiagnostics;

        // --- Player survivability (section 7) ---
        // The overrides that depart from the model on purpose; the ": Player" halves of
        // the per-side groups are declared with their siblings above but bound here.
        public static ConfigEntry<bool> PreventPlayerDeath;
        public static ConfigEntry<float> PlayerBleedChance;
        public static ConfigEntry<bool> PlayerOrganCrits;

        // Retired keys, kept bound so the v4 migration can read what the player had under
        // the section these four used to live in. See MigrateDefaults.
        public static ConfigEntry<bool> LegacyDeathForPlayer;
        public static ConfigEntry<bool> LegacyInternalBleedPlayer;
        public static ConfigEntry<float> LegacyBleedRatePlayer;
        public static ConfigEntry<bool> LegacyFractureCollapsePlayer;
        public static ConfigEntry<float> LegacyDamageScalePlayer;

        // --- HUD (section 8) ---
        public static ConfigEntry<bool> HudVisible;
        public static ConfigEntry<float> HudOffsetX;
        public static ConfigEntry<float> HudOffsetY;
        public static ConfigEntry<float> HudScale;
        public static ConfigEntry<bool> HudRateArrow;
        public static ConfigEntry<bool> HudEta;
        public static ConfigEntry<float> HudIconHue;
        public static ConfigEntry<float> HudIconSaturation;
        public static ConfigEntry<int> HudSortingOrder;
        public static ConfigEntry<float> HudLineGap;
        public static ConfigEntry<float> HudRateSmoothing;
        public static ConfigEntry<string> HudFontName;
        public static ConfigEntry<BloodUnits> HudUnits;
        public static ConfigEntry<BloodRange> HudRange;
        public static ConfigEntry<float> HudEtaRefresh;

        // Retired with the section-8 move; read once by the v6 migration.
        public static ConfigEntry<bool> LegacyBloodHudVisible;

        // Replaced by "Damage overflow"; read once by the v23 migration.
        public static ConfigEntry<bool> LegacyLimbHitsCanKill;

        // --- Debug ---
        public static ConfigEntry<ObstacleLogMode> ObstacleLog;
        public static ConfigEntry<bool> ObstacleLogMineOnly;
        public static ConfigEntry<bool> GhostMode;
        public static ConfigEntry<float> PlayerSpeedMult;
        public static ConfigEntry<bool> TrackSelfHits;
        public static ConfigEntry<bool> SelfTestOnLoad;
        public static ConfigEntry<bool> VerboseLog;
        public static ConfigEntry<bool> AnatomyDebug;
        public static ConfigEntry<Overlay.HitboxLayoutLogMode> HitboxLayoutLog;
        public static ConfigEntry<bool> PerfTrace;
        public static ConfigEntry<int> ConfigVersion;

        /// <summary>
        /// The bound file. Live views subscribe to its SettingChanged so an F12 edit
        /// lands the moment it is made, instead of every view polling every setting on
        /// every frame to notice.
        /// </summary>
        public static ConfigFile Source => _cfg;

        /// <summary>
        /// Bump on every change to an existing setting's default.
        ///
        /// 12 to 22 were the migrations of a recoil module that was developed here and
        /// moved to a mod of its own before it was ever released. The number stays: a
        /// config that already reached 22 must not run 2 to 11 again, so the first
        /// migration after them is 23.
        /// </summary>
        private const int CurrentConfigVersion = 29;

        /// <summary>Blood volume of a full body, ml: the body mass times the blood per kilogram.</summary>
        public static float BloodVolumeMl => BodyMassKg.Value * BloodPerKgMl.Value;

        /// <summary>Shown on a key that only exists to be read once by a migration.</summary>
        private const string RetiredNote =
            "Moved to \"7. Player Survivability\". Read once on update to carry your " +
            "value across; editing it now does nothing.";

        private const string MovedToBehaviourNote =
            "Moved to \"9. Bot behaviour\" as the Dazed scenario. Read once on update to " +
            "carry your value across; editing it now does nothing.";

        // --- Armor material profiles ---
        public class MaterialProfile
        {
            public ConfigEntry<float> DuraBlockMult;
            public ConfigEntry<float> DuraPenMult;
            public ConfigEntry<float> SpreadCm;

            /// <summary>Through-thickness crush law of a soft panel of this material standing
            /// between a plate and the body (Extended BABT pad); a zero modulus means the
            /// material is no pad.</summary>
            public ConfigEntry<float> PadModulusMPa;

            public ConfigEntry<float> PadPlateauMPa;
            public ConfigEntry<float> PadDensificationStrain;
        }

        public static readonly Dictionary<EArmorMaterial, MaterialProfile> Materials =
            new Dictionary<EArmorMaterial, MaterialProfile>();

        private static ConfigFile _cfg;
        private static int _order = 5000;

        /// <summary>
        /// Keys that exist only so a migration can read what the player had before a
        /// setting moved or was replaced. They are not settings — nothing reads them at
        /// runtime and editing them does nothing — so they stay out of the journal's
        /// settings line, where they would otherwise show up as a second, contradicting
        /// value for a key that also exists under its new section.
        /// </summary>
        private static readonly HashSet<ConfigDefinition> Retired =
            new HashSet<ConfigDefinition>();

        /// <summary>
        /// Binds a key that only a migration reads. Registering happens here rather than
        /// at the call sites so a retired key cannot be added without being excluded.
        /// </summary>
        private static ConfigEntry<T> BindRetired<T>(string section, string key, T def,
            AcceptableValueBase range = null, string desc = null)
        {
            var entry = Bind(section, key, def, desc ?? RetiredNote, range, true);
            Retired.Add(entry.Definition);
            return entry;
        }

        private static ConfigEntry<T> Bind<T>(string section, string key, T def, string desc,
            AcceptableValueBase range = null, bool advanced = false)
        {
            // Fine-tuning (formula constants, armor material profiles) is file-only:
            // edit BepInEx/config/*.cfg. Overlay/debug sections (5/6) stay visible
            // in F12 behind the Advanced toggle.
            var fileOnly = section.StartsWith("4") ||
                           (advanced && !section.StartsWith("5") && !section.StartsWith("6"));
            var attrs = new ConfigurationManagerAttributes
            {
                IsAdvanced = advanced,
                Browsable = fileOnly ? false : (bool?)null,
                Order = _order--,
            };
            return _cfg.Bind(section, key, def, new ConfigDescription(desc, range, attrs));
        }

        public static void Bind(ConfigFile config)
        {
            _cfg = config;

            const string sMod = "1. Modules";
            const string sBal = "2. Ballistics";
            const string sBlood = "3. Blood & trauma";
            const string sMat = "4. Armor materials";
            const string sOverlay = "5. Hit overlay (debug)";
            const string sDebug = "6. Debug";
            const string sSurv = "7. Player Survivability";
            const string sHud = "8. HUD";

            // ===== 1. Modules =====
            BallisticsEnabled = Bind(sMod, "Ballistics", true,
                "Terminal ballistics: damage from deposited energy, fixes for vanilla " +
                "zero-damage cases (AVOID, plate + overpenetration), damage mitigation " +
                "on penetration, behind-armor blunt trauma.");
            BloodEnabled = Bind(sMod, "Blood system", true,
                "Blood system: volume, bleedings, thresholds, cripple effects, fractures, " +
                "death from blood loss. Works on the player and bots.");
            ObstacleEnabled = Bind(sMod, "Obstacle physics", true,
                "Walls, doors and sheet metal as barriers instead of a threshold and a " +
                "coin flip: whether a bullet gets through, how much speed it loses doing " +
                "it, and whether a shallow hit bounces are all computed from the " +
                "projectile's state and the material. What each material is made of and " +
                "how thick it is lives in obstacle-reference.jsonc next to the plugin. " +
                "Off = vanilla behaviour, entirely.");
            BotBehaviourEnabled = Bind(sMod, "Bot behaviour", true,
                "Bots that value their life: one decision layer reads what the blood system " +
                "knows about each bot — how fast it is bleeding, how long it has, whether " +
                "anything in its pockets can stop it, whether its legs still carry it — and " +
                "acts on it: injects a hemostatic, hides and treats the wound, lies down and " +
                "treats it, runs for an exit, makes a last stand. Also takes cover when " +
                "winded or shot at from nowhere. Scenarios and their numbers are in " +
                "\"9. Bot behaviour\". Works under SAIN as well as with the vanilla AI. " +
                "Requires a restart.");

            // ===== 2. Ballistics (regular) =====
            BabtEnabled = Bind(sBal, "BABT enabled", true,
                "Enable behind-armor blunt trauma using the selected BABT model.");
            BabtMode = Bind(sBal, "BABT model", BabtRuntimeMode.Extended,
                "Simple: the established stopped-round BABT model with its 2 HP plateau and " +
                "40 HP maximum at default settings. Extended: estimated armor/body mechanics " +
                "for the chest and abdomen, including additional blunt trauma on penetration; " +
                "no fixed 2/40 HP limits. What the mechanics cannot compute delivers no blunt " +
                "injury, with the reason in the journal.");
            FragRescale = Bind(sBal, "Fragment energy budget", true,
                "Bullet fragments split a real share of the energy (total damage never " +
                "exceeds the bullet's budget) instead of vanilla's bonus damage out of thin air.");
            ArmedGrenadeDrops = Bind(sBal, "Armed grenade drops on death", true,
                "Whoever dies holding a grenade ready to throw — pin out, lever held by the " +
                "hand — drops it live: the hand lets the lever go and the fuse runs. The game " +
                "makes such a grenade vanish with its holder. You and bots alike.");
            PhysDamageModel = Bind(sBal, "Physical damage model", true,
                "Damage is a pure function of projectile physics at the moment of impact " +
                "(mass, diameter, impact velocity, expansiveness) and of the path through " +
                "the body part (collider chord: a grazing hit is a scratch). Overpenetration " +
                "is decided by channel depth and bone, not PenetrationLevel. Template Damage " +
                "is display-only. Requires the PLATE server component.");
            PhysArmorModel = Bind(sBal, "Physical armor model", true,
                "Armor as a modifier of the projectile's state: penetration threshold by " +
                "specific energy (J/mm², GOST anchors per class, material, wear, angle); " +
                "a penetrating bullet pays with energy, deforms and loses mass — a weakened " +
                "projectile enters the body. Replaces the vanilla pen roll. Material " +
                "profiles live in the server config. Requires Physical damage model.");
            // the single "Damage scale" knob was split per category; its saved value is
            // carried into the three by the v3 migration so an existing tuning is not
            // reset (the key has to stay verbatim — reading the old one is the point)
            LegacyDamageScale = BindRetired(sBal, "Damage scale", 1.0f,
                new AcceptableValueRange<float>(0.1f, 10f),
                "Superseded by the per-category damage scales. Read once on update " +
                "to seed them; editing it now does nothing.");
            // "Damage scale: Player" is bound in section 7 with the rest of what keeps
            // you alive; the retired pair it moved from is bound further down so the v5
            // migration can read it
            DamageScalePmc = Bind(sBal, "Damage scale: PMC", 1.0f,
                "Same for PMC bots (USEC/BEAR).",
                new AcceptableValueRange<float>(0.1f, 10f));
            DamageScaleScav = Bind(sBal, "Damage scale: Scav", 1.0f,
                "Same for all Savage-side NPCs: scavs, bosses, raiders, cultists, etc.",
                new AcceptableValueRange<float>(0.1f, 10f));
            ArmorLocalDegradation = Bind(sBal, "Armor local degradation", true,
                "Per-location hit memory: the penetration threshold drops locally around " +
                "impact points — ceramic cracks in tile-like segments (a repeat hit on the " +
                "same segment meets rubble), 'gong' steel only degrades at the edges. " +
                "Radii and coefficients live in the server config material profiles.");
            OrganZones = Bind(sBal, "Organ zones", true,
                "Organs placed inside the hitboxes where anatomy puts them: brain, cervical " +
                "and thoracic cord, heart, liver, spleen, aorta, the femoral and iliac " +
                "arteries, the lumbar spine. A channel through the brain, the cord or deep " +
                "enough into the heart is fatal — dealt as damage equal to what the body " +
                "part had left, never as a scripted kill, so the kill feed, statistics and " +
                "other mods see an ordinary hit. The liver, spleen and aorta bleed " +
                "internally; a channel across the femoral or an iliac artery opens it; the " +
                "lumbar spine paralyses (section 3). Also switches bleeding over to " +
                "anatomy: whether a wound opens an artery is decided by the plane the " +
                "channel swept and by the vessels where it swept it, instead of by a number " +
                "attached to the cartridge. Requires Physical damage model.");
            MinimumHitDamageHp = Bind(sBal, "Minimum hit damage, HP", 1f,
                "A projectile hit's wound and its behind-armour blow are each judged on " +
                "their own: below this they deal no damage at all. The hit still happens — " +
                "it is recorded, bleeds and winds — only the fraction of a point is not " +
                "taken. A wound an organ zone made fatal is never cut. 0 = off.",
                new AcceptableValueRange<float>(0f, 5f));
            GrenadeFragmentRange = Bind(sBal, "Grenade fragment range, m", 25f,
                "Maximum grenade fragment kill range. Vanilla hard-caps it at 5-8 m; " +
                "real lethal fragments travel tens of meters. Does not stretch blast " +
                "damage or concussion — their radii are computed separately.",
                new AcceptableValueRange<float>(5f, 100f));
            FragmentsStoppedByArmor = Bind(sBal, "Fragments stopped by armor", true,
                "Fragments with impact energy below the GOST threshold cannot penetrate " +
                "class 1+ armor (Br1 threshold = 400 J; higher class — higher threshold). " +
                "An energetic large fragment near the epicenter still gets an honest roll. " +
                "Broken armor does not protect.");

            // ===== 2. Ballistics (advanced) =====
            // v24: the flat head and neck multipliers became zones of the body (brain and
            // cervical cord as cores of the head and neck colliders); the old keys stay
            // bound so the migration can carry a changed brain value over.
            LegacyVitalBrainMult = BindRetired(sBal, "Vital multiplier: brain", 3.0f,
                new AcceptableValueRange<float>(1f, 10f));
            LegacyVitalJawMult = BindRetired(sBal, "Vital multiplier: jaw", 1.5f,
                new AcceptableValueRange<float>(1f, 10f));
            LegacyVitalNeckMult = BindRetired(sBal, "Vital multiplier: neck", 2.0f,
                new AcceptableValueRange<float>(1f, 10f));
            OrganKBrain = Bind(sBal, "Organ: brain severity", 3.0f,
                "Damage multiplier for a channel or a cavity into the brain's core that " +
                "stopped short of the lethal depth, at full involvement. The face, the " +
                "jaw and the ears are ordinary tissue.",
                new AcceptableValueRange<float>(1f, 10f), true);
            OrganBrainLethalMm = Bind(sBal, "Organ: brain lethal depth, mm", 20f,
                "Channel inside the brain's core — past the skull and scalp shell — that " +
                "is death. A bullet that defeated a helmet and stopped in the bone is " +
                "not there yet.",
                new AcceptableValueRange<float>(1f, 150f), true);
            OrganSkullShell = Bind(sBal, "Organ: skull shell fraction", 0.10f,
                "Outer share of the skull colliders' (ParietalHead, BackHead) radius that " +
                "is bone and scalp; the rest is brain.",
                new AcceptableValueRange<float>(0f, 0.9f), true);
            OrganNeckShell = Bind(sBal, "Organ: neck shell fraction", 0.30f,
                "Outer share of the neck colliders' (BackHead, NeckBack) radius that is " +
                "muscle and skin; the rest is the cervical column with the cord in it.",
                new AcceptableValueRange<float>(0f, 0.9f), true);
            OrganSpineStrip = Bind(sBal, "Organ: spine strip width share", 0.15f,
                "Share of the back colliders' width (SpineTop, SpineDown, PelvisBack) that " +
                "is the spinal column, centred. The rest of those thin boxes is the back.",
                new AcceptableValueRange<float>(0.02f, 1f), true);
            OrganStripCrossShare = Bind(sBal, "Organ: spine strip crossing share", 1f / 3f,
                "Share of a spine strip's thickness (the back skin it is cut from) a wound " +
                "channel has to cross for the column to count as crossed — and the cord " +
                "severed, or the lumbar spine paralysed. A ray that clips the strip's corner " +
                "runs a millimetre of it: a graze of the bone, not a transection.",
                new AcceptableValueRange<float>(0.05f, 1f), true);
            OrganLiverHeightShare = Bind(sBal, "Organ: liver height share", 0.667f,
                "Share of the right abdomen box (RightSideChestDown) the liver takes, from " +
                "the top down — under the diaphragm; the bottom is bowel.",
                new AcceptableValueRange<float>(0.1f, 1f), true);
            // Box zones as shares of their flesh box, written the way docs/MODEL.md's
            // anatomy table writes them: width from the character's left to right, height
            // from the top, depth from the front. A value that does not parse falls back to
            // the shipped one (BodyZoneSet.Defaults) and says so in the log.
            const string geoNote = " Written \"w a..b, h a..b, d a..b\": width from the " +
                                   "character's own left (0) to right (1), height from the " +
                                   "top of the box, depth from its front face.";
            OrganGeoHeart = Bind(sBal, "Organ geometry: heart",
                BodyZoneSet.Defaults.Heart.ToString(),
                "The heart in the chest box (RibcageUp): second costal cartilage to fifth " +
                "intercostal space, two thirds left of the midline, behind the sternum." +
                geoNote, null, true);
            OrganGeoLiverLeftLobe = Bind(sBal, "Organ geometry: liver left lobe",
                BodyZoneSet.Defaults.LiverLeftLobe.ToString(),
                "The liver's left lobe in the left abdomen box (LeftSideChestDown) — it " +
                "reaches the left midclavicular line." + geoNote, null, true);
            OrganGeoSpleen = Bind(sBal, "Organ geometry: spleen",
                BodyZoneSet.Defaults.Spleen.ToString(),
                "The spleen in the left abdomen box: under ribs 9-11, at the back and the " +
                "side." + geoNote, null, true);
            OrganGeoAortaChest = Bind(sBal, "Organ geometry: aorta, chest",
                BodyZoneSet.Defaults.AortaChest.ToString(),
                "The descending thoracic aorta in the chest box: left of the midline, " +
                "against the vertebral bodies." + geoNote, null, true);
            OrganGeoAortaAbdomen = Bind(sBal, "Organ geometry: aorta, abdomen",
                BodyZoneSet.Defaults.AortaAbdomen.ToString(),
                "The abdominal aorta in the left abdomen box: its medial back." + geoNote,
                null, true);
            OrganGeoAortaPelvis = Bind(sBal, "Organ geometry: aorta, pelvis",
                BodyZoneSet.Defaults.AortaPelvis.ToString(),
                "The abdominal aorta in the pelvis box, down to its bifurcation at L4." +
                geoNote, null, true);
            OrganGeoIliac = Bind(sBal, "Organ geometry: iliac arteries",
                BodyZoneSet.Defaults.Iliac.ToString(),
                "The iliac arteries in the pelvis box: either side of the midline, lower " +
                "front." + geoNote, null, true);
            OrganFemoralTopOffset = Bind(sBal, "Organ: femoral artery hip offset, radii", 0.65f,
                "How far off the thigh's axis the femoral artery runs at the hip, towards " +
                "the front and the other leg (the femoral triangle), in thigh radii.",
                new AcceptableValueRange<float>(0f, 1f), true);
            OrganFemoralBottomOffset = Bind(sBal, "Organ: femoral artery knee offset, radii", 0.50f,
                "The same at the knee, towards the back and the other leg (the adductor " +
                "hiatus into the popliteal fossa).",
                new AcceptableValueRange<float>(0f, 1f), true);
            OrganFemoralRadiusMm = Bind(sBal, "Organ: femoral artery radius, mm", 15f,
                "Radius of the femoral and its sheath. A wound channel that crosses it " +
                "opens the artery: a heavy bleed at the femoral rate, no roll.",
                new AcceptableValueRange<float>(1f, 50f), true);
            OrganTissueStrengthMPa = Bind(sBal, "Organ: tissue radial strength, MPa", 1.0f,
                "The one constant behind the temporary cavity radius: dE/dx = pi r^2 sigma. " +
                "At the default, 7.62x51 makes a cavity of about 60 mm radius, 9x19 about " +
                "30. Lower it and cavities reach further.",
                new AcceptableValueRange<float>(0.1f, 10f), true);
            OrganKHeart = Bind(sBal, "Organ: heart severity", 2.8f,
                "Damage multiplier for a cavity that reaches the heart and mediastinum, at " +
                "full overlap on the channel; less the farther the heart lies from it " +
                "(1 - (d/r)^2, none at the cavity's wall). A channel straight through the " +
                "heart does not use this — " +
                "it is fatal.",
                new AcceptableValueRange<float>(1f, 10f), true);
            OrganKLiver = Bind(sBal, "Organ: liver severity", 1.8f,
                "Same for the liver. Applies in full to a channel through it that did not " +
                "avulse it, and by overlap and distance from the channel to one that only " +
                "stretched it.",
                new AcceptableValueRange<float>(1f, 10f), true);
            OrganKSpine = Bind(sBal, "Organ: spinal cord severity", 2.3f,
                "Same for the cord. Only for a cavity beside it — a channel through the " +
                "plate severs it.",
                new AcceptableValueRange<float>(1f, 10f), true);
            OrganArrestChance = Bind(sBal, "Organ: cardiac arrest chance", 0.15f,
                "Ceiling on traumatic cardiac arrest from a cavity that passed beside the " +
                "heart. Scaled by how much of the zone the cavity reached and by the " +
                "high-velocity sigmoid, so pistols practically never do it.",
                new AcceptableValueRange<float>(0f, 1f), true);
            OrganAvulsionChance = Bind(sBal, "Organ: liver avulsion chance", 0.35f,
                "Ceiling on tearing the liver loose — an unsurvivable wound. Scaled by " +
                "the high-velocity sigmoid and by the cavity radius against the " +
                "organ's own.",
                new AcceptableValueRange<float>(0f, 1f), true);
            OrganLiverRadiusMm = Bind(sBal, "Organ: liver radius, mm", 70f,
                "Half the liver's span. A cavity this wide can tear the whole organ off its " +
                "ligaments; a narrower one is scaled down in proportion.",
                new AcceptableValueRange<float>(10f, 200f), true);
            OrganKSpleen = Bind(sBal, "Organ: spleen severity", 1.8f,
                "Damage multiplier for the spleen, as for the liver: in full for a channel " +
                "through it, by overlap and distance for a cavity that reached it. AIS 3-4, the same " +
                "rung as the liver.",
                new AcceptableValueRange<float>(1f, 10f), true);
            OrganSpleenRadiusMm = Bind(sBal, "Organ: spleen radius, mm", 60f,
                "Half the spleen's span (12 cm). A cavity this wide can tear it at the " +
                "hilum — the same roll as the liver's avulsion, but what it opens is a bleed " +
                "at the full organ rate, not a death on the spot.",
                new AcceptableValueRange<float>(10f, 200f), true);
            OrganSplenicRestingFlowMlSec = Bind(sBal, "Organ: splenic artery resting flow, ml per s",
                5f,
                "Blood the splenic artery carries at rest (about 0.3 L/min, some 5% of the " +
                "cardiac output). A torn hilum bleeds at this times the open vessel flow " +
                "gain of section 3.",
                new AcceptableValueRange<float>(0f, 30f), true);
            OrganSpleenBleedShare = Bind(sBal, "Organ: spleen bleed share", 0.15f,
                "Bleed rate of an opened spleen as a share of what its torn hilum bleeds. " +
                "A spleen torn at the hilum (the avulsion roll) bleeds at the full rate.",
                new AcceptableValueRange<float>(0f, 1f), true);
            // retired in v26: an opened aorta (and a cardiac wound) bleeds the cardiac
            // output at rest — the share of the liver's rate it used to be is gone with
            // the liver's rate itself
            LegacyAortaBleedShare = BindRetired(sBal, "Organ: aorta bleed share", 1.0f,
                new AcceptableValueRange<float>(0f, 2f));
            OrganBleedMlSec = Bind(sBal, "Organ: internal bleed, ml per s", 3f,
                "Bleed rate from an opened liver at resting pressure: grade V in swine bled " +
                "about 90 ml/kg in the first hour without treatment (Holcomb), some 3 ml/s " +
                "for a man. Internal, so no bandage or tourniquet reaches it; it falls with " +
                "the pressure and clots when the pressure is low. A cavity that only grazed " +
                "the organ opens a share of this.",
                new AcceptableValueRange<float>(0f, 300f), true);
            BleedVesselsTorso = Bind(sBal, "Bleed vessels: torso, per mm²", 6e-5f,
                "Major vessels per mm² of the plane a wound channel sweeps, in general " +
                "torso. Chance of an arterial bleed = 1 - exp(-density × swept), so a " +
                "longer or wider channel cuts more.",
                new AcceptableValueRange<float>(0f, 0.01f), true);
            BleedVesselsJunction = Bind(sBal, "Bleed vessels: junction, per mm²", 1.8e-4f,
                "Same for neck, groin and shoulder — where a major vessel runs and a " +
                "tourniquet has nothing to squeeze against. Three times the torso.",
                new AcceptableValueRange<float>(0f, 0.01f), true);
            BleedVesselsLimb = Bind(sBal, "Bleed vessels: limb, per mm²", 2.4e-5f,
                "Same for calves and forearms away from the bundles. The femoral and " +
                "brachial cases are handled separately by their own chance.",
                new AcceptableValueRange<float>(0f, 0.01f), true);
            BleedVesselsHead = Bind(sBal, "Bleed vessels: head, per mm²", 2.4e-5f,
                "Same for the head. What kills there is not volume loss.",
                new AcceptableValueRange<float>(0f, 0.01f), true);
            BleedHeavyMaxChance = Bind(sBal, "Bleed heavy max chance", 0.95f,
                "Ceiling on the arterial bleed chance. Nothing is ever certain.",
                new AcceptableValueRange<float>(0f, 1f), true);
            YawSpreadSigma = Bind(sBal, "Spread: yaw neck sigma", 0.35f,
                "How much the travel before a projectile goes broadside varies, as the " +
                "sigma of a log-normal about the cartridge's median. 0 makes every shot " +
                "the median one. Drawn once per shot: this is where the difference " +
                "between two identical hits comes from, instead of a die rolled on the " +
                "damage.",
                new AcceptableValueRange<float>(0f, 1f), true);
            TissueSpread = Bind(sBal, "Spread: tissue density sigma", 0.15f,
                "How much the tissue along a channel varies from the calibrated average — " +
                "ribs, cartilage, diaphragm. Moves the channel length, and with it how " +
                "much energy is left behind.",
                new AcceptableValueRange<float>(0f, 0.5f), true);
            ZoneShiftMm = Bind(sBal, "Spread: organ position sigma, mm", 10f,
                "The game has one skeleton and people do not. Shifts the organ zones " +
                "sideways per shot, which turns 'hit the heart' from a step at the edge " +
                "of a box into a gradient.",
                new AcceptableValueRange<float>(0f, 50f), true);
            FleshRetentionAp = Bind(sBal, "Flesh retention for AP (X 0)", 0.60f,
                "FALLBACK (only when Physical damage model is off): share of damage/energy " +
                "a solid (X~0, AP) bullet retains when passing through a body part. " +
                "The physical model computes the exit via its own energy balance.",
                new AcceptableValueRange<float>(0f, 0.95f), true);
            FleshRetentionHp = Bind(sBal, "Flesh retention for HP (X 1)", 0.05f,
                "FALLBACK: same for a fully expanding bullet (X~1, HP/RIP).",
                new AcceptableValueRange<float>(0f, 0.95f), true);
            ArmorMitigationK = Bind(sBal, "Armor mitigation K", 0.4f,
                "Damage mitigation on PENETRATION: m = pen/(pen + K*resist). 0 = vanilla behavior.",
                new AcceptableValueRange<float>(0f, 2f), true);
            ArmorMitigationMin = Bind(sBal, "Armor mitigation min", 0.30f,
                "Lower bound of the mitigation on penetration.",
                new AcceptableValueRange<float>(0f, 1f), true);
            ArmorResistPerClass = Bind(sBal, "Armor resist per class", 12f,
                "Resistance estimate: armor class * this value. Classes are GOST Br " +
                "numbers since the realignment (one lower than vanilla's), hence the " +
                "default sits above the old 10.",
                new AcceptableValueRange<float>(5f, 20f), true);
            ArmorDurabilityFloor = Bind(sBal, "Armor durability floor", 0.5f,
                "Share of resistance left at zero armor durability.",
                new AcceptableValueRange<float>(0f, 1f), true);
            BabtBc1 = Bind(sBal, "BABT BC1 plateau end", 1.8f,
                "BC threshold for BABT effects and internal bleeding. Also ends the fixed " +
                "damage plateau in Simple mode; Extended HP follows body work.",
                new AcceptableValueRange<float>(0f, 5f), true);
            BabtBc2 = Bind(sBal, "BABT BC2 severe", 3.4f,
                "Severe BABT effects threshold: guaranteed internal bleeding and disrupted " +
                "breathing. Sets maximum HP only in Simple mode.",
                new AcceptableValueRange<float>(1f, 6f), true);
            BabtPlateauDamage = Bind(sBal, "BABT plateau damage", 2f,
                "Simple body part damage on the plateau. Extended does not use this floor.",
                new AcceptableValueRange<float>(0f, 15f), true);
            BabtMaxDamage = Bind(sBal, "BABT max damage", 40f,
                "Simple body part damage at BC2+. Extended does not use this ceiling.",
                new AcceptableValueRange<float>(5f, 120f), true);
            // retired in v26: Sturdivan's W reads the one body mass of section 3
            LegacyBabtBodyMassKg = BindRetired(sBal, "BABT body mass, kg", 80f,
                new AcceptableValueRange<float>(50f, 120f));
            BabtWallCm = Bind(sBal, "BABT body wall, cm", 3.5f,
                "Estimated body-wall depth for BC effects (Simple mode).",
                new AcceptableValueRange<float>(1f, 6f), true);
            BabtEnergyScale = Bind(sBal, "BABT energy scale", 1f,
                "Throughput energy multiplier for legacy injury and estimated Extended fallback. " +
                "The full mechanical Extended response uses its conserved energy budget directly.",
                new AcceptableValueRange<float>(0.1f, 3f), true);
            BabtInternalBleedRate = Bind(sBal, "BABT internal bleed, ml per s", 2.5f,
                "Internal bleed rate from BABT; probability grows from BC1 to BC2.",
                new AcceptableValueRange<float>(0f, 20f), true);
            BabtBulgeRadiusCalibres = Bind(sBal, "BABT: bulge radius, calibres", 2.5f,
                "Radius of the back-face bulge on the plate's rear, in projectile calibres. " +
                "The body-contact footprint grows from it through the pad (Extended).",
                new AcceptableValueRange<float>(0.5f, 10f), true);
            BabtPadSpreadDeg = Bind(sBal, "BABT: pad spread angle, deg", 45f,
                "Half-angle at which the bulge footprint widens through each millimetre of " +
                "pad and panel between the plate and the body (Extended).",
                new AcceptableValueRange<float>(0f, 80f), true);
            BabtChestDepthCm = Bind(sBal, "BABT: chest depth, cm", 23f,
                "Anteroposterior chest depth the compression fraction and the Viscous " +
                "Criterion are normalised by (Kroell et al.).",
                new AcceptableValueRange<float>(15f, 35f), true);
            BabtVcAis4 = Bind(sBal, "BABT: VC at AIS 4, m/s", 1.0f,
                "Thoracic Viscous Criterion (max of compression velocity times compression " +
                "fraction) read as AIS 4 — Viano & Lau: 1.0 m/s is a 25% chance of AIS 4+.",
                new AcceptableValueRange<float>(0.3f, 3f), true);
            BabtCompressionAis4 = Bind(sBal, "BABT: chest compression at AIS 4", 0.40f,
                "Thoracic compression fraction read as AIS 4 (Kroell: 30-35% is AIS 3+).",
                new AcceptableValueRange<float>(0.1f, 0.8f), true);
            BabtAbdomenDepthCm = Bind(sBal, "BABT: abdomen depth, cm", 25f,
                "Anteroposterior abdomen depth the abdominal compression fraction and Viscous " +
                "Criterion are normalised by (estimate for a mid-size male).",
                new AcceptableValueRange<float>(15f, 40f), true);
            BabtAbdomenVcAis4 = Bind(sBal, "BABT: abdomen VC at AIS 4, m/s", 1.98f,
                "Abdominal Viscous Criterion read as AIS 4 — Viano et al. 1989: 1.98 m/s is a " +
                "25% chance of AIS 4+ in lateral pendulum impacts.",
                new AcceptableValueRange<float>(0.3f, 5f), true);
            BabtAbdomenCompressionAis4 = Bind(sBal, "BABT: abdomen compression at AIS 4", 0.437f,
                "Abdominal compression fraction read as AIS 4 — Viano et al. 1989: 43.7% is a " +
                "25% chance of AIS 4+.",
                new AcceptableValueRange<float>(0.1f, 0.9f), true);
            BabtAbdomenForceAis4Kn = Bind(sBal, "BABT: abdomen force at AIS 4, kN", 6.73f,
                "Peak force on the abdomen read as AIS 4 — Viano et al. 1989: 6.73 kN is a 25% " +
                "chance of AIS 4+, and force was the best correlate of abdominal injury there.",
                new AcceptableValueRange<float>(1f, 30f), true);
            BabtHpPerAisSquare = Bind(sBal, "BABT: HP per AIS squared", 5.3f,
                "Blunt injury HP = this times the estimated AIS squared — the same squares " +
                "the organ zones are scored on. 5.3 puts AIS 4 at a full chest.",
                new AcceptableValueRange<float>(0.5f, 20f), true);
            BabtAisCap = Bind(sBal, "BABT: AIS cap", 5f,
                "Ceiling of the estimated blunt AIS; the criteria extrapolate linearly above " +
                "their AIS 4 anchors up to it.",
                new AcceptableValueRange<float>(3f, 6f), true);
            BabtWitnessBfsAis1Mm = Bind(sBal, "BABT: witness BFS at AIS 1, mm", 29.2f,
                "Backface signature a woven panel's cone leaves in the standard's witness that " +
                "reads as AIS 1 — the mean depth of the recreated field cases that bruised and " +
                "no more (Behind Armor Blunt Trauma: Recreation of Field Cases, 30th ISB 2017).",
                new AcceptableValueRange<float>(5f, 60f), true);
            BabtWitnessBfsAis4Mm = Bind(sBal, "BABT: witness BFS at AIS 4, mm", 43.6f,
                "Backface signature that reads as AIS 4 — the mean depth of the recreated field " +
                "cases with more than a bruise, and the 44 mm the standard limits: Prather's goats " +
                "put a few per cent of lethality there (Hanlon & Gillich 2012).",
                new AcceptableValueRange<float>(10f, 100f), true);
            FragEnergyShare = Bind(sBal, "Fragment share", 0.4f,
                "Bullet fragmentation: with the physical model — the share of MASS that " +
                "goes into fragments (split evenly; fragment damage/penetration are " +
                "computed from their mass and velocity); with it off — the share of " +
                "energy/damage (fallback).",
                new AcceptableValueRange<float>(0f, 0.9f), true);
            FragBlockEnergyJ = Bind(sBal, "Frag block energy, J", 400f,
                "Fragment impact energy below which class 0 armor — the anti-fragment " +
                "tier — blocks it outright; higher classes raise the threshold by the " +
                "class factor below.",
                new AcceptableValueRange<float>(100f, 1500f), true);
            FragBlockClassFactor = Bind(sBal, "Frag block class factor", 1.45f,
                "Threshold multiplier per armor class above 0.",
                new AcceptableValueRange<float>(1f, 3f), true);
            LargeFragShare = Bind(sBal, "Large fragment share (fallback)", 0.02f,
                "Fallback share of large fragments (base plate/fuze) when the server did " +
                "not report the exact one (1/grenade fragment count). Only a large fragment " +
                "is allowed an honest penetration roll — any intact armor stops a medium one.",
                new AcceptableValueRange<float>(0f, 1f), true);
            LargeFragEnergyMult = Bind(sBal, "Large fragment energy mult", 4f,
                "How many times more energetic a large fragment is than a medium one " +
                "(F-1 base plate ~6 g vs 1.5 g).",
                new AcceptableValueRange<float>(1f, 10f), true);

            // ===== 3. Blood & trauma (regular — gameplay tuning) =====
            // The ": Player" halves of the groups below live in section 7 instead: what
            // keeps YOU alive is worth having in one place, even at the cost of a group
            // being read across two sections.
            DeathForPmc = Bind(sBlood, "Death from bleeding: PMC", true,
                "Death from blood loss for PMC bots (USEC/BEAR).");
            DeathForScav = Bind(sBlood, "Death from bleeding: Scav", true,
                "Death from blood loss for all Savage-side NPCs: scavs, bosses, " +
                "raiders, cultists, etc.");
            SurgeryStopsBleeding = Bind(sBlood, "Surgical kit stops bleeding", true,
                "A surgical kit (CMS, Surv12) also closes the bleedings on the limb it " +
                "repairs. Vanilla leaves them running, which under PLATE keeps draining " +
                "blood out of a limb that was just operated on.");
            SurgeryHealsFracture = Bind(sBlood, "Surgical kit sets a fracture", true,
                "A surgical kit also sets the broken bone in the limb it repairs. Vanilla " +
                "clears the bleedings on a restored limb and leaves the fracture standing, " +
                "which reads as an operation that rebuilt the limb around an untouched " +
                "break. A splint still works on its own and is still the cheap answer.");
            InternalBleedPmc = Bind(sBlood, "Internal bleeding: PMC", true,
                "Same for PMC bots (USEC/BEAR).");
            InternalBleedScav = Bind(sBlood, "Internal bleeding: Scav", true,
                "Same for all Savage-side NPCs.");
            BleedRatePmc = Bind(sBlood, "Bleed rate: PMC", 1.0f,
                "Same for PMC bots (USEC/BEAR).",
                new AcceptableValueRange<float>(0f, 10f));
            BleedRateScav = Bind(sBlood, "Bleed rate: Scav", 1.0f,
                "Same for all Savage-side NPCs.",
                new AcceptableValueRange<float>(0f, 10f));
            FractureCollapsePmc = Bind(sBlood, "Fracture collapse: PMC", true,
                "Same for PMC bots (USEC/BEAR).");
            FractureCollapseScav = Bind(sBlood, "Fracture collapse: Scav", true,
                "Same for all Savage-side NPCs.");
            // the ": Player" half lives in section 7, off by default
            LumbarParalysisPmc = Bind(sBlood, "Lumbar paralysis: PMC", true,
                "A wound channel through the lumbar spine (the central strip of the lower " +
                "back) paralyses the legs: down at once and for the rest of the raid, " +
                "no standing, no sprint, no jump — crawling only. A health effect of its " +
                "own; nothing in the field lifts it. Off: crossing the lumbar spine is an " +
                "ordinary wound of its severity.");
            LumbarParalysisScav = Bind(sBlood, "Lumbar paralysis: Scav", true,
                "Same for all Savage-side NPCs.");
            ParalysisCrawlSpeed = Bind(sBlood, "Paralysis crawl speed", 0.4f,
                "Movement speed limit of a paralysed body, as a share of full speed. It is " +
                "prone movement either way; this is how fast the arms can drag it.",
                new AcceptableValueRange<float>(0.05f, 1f), true);
            // the ": Player" half lives in section 7, on like these
            DamageLagPmc = Bind(sBlood, "Damage lag: PMC", true,
                "Stopping-power latency: a hit lands at once — the wound, the bleeding, the " +
                "pain, the flinch — but the health it costs is taken a moment later, a " +
                "random share of a few seconds that shrinks with the energy the projectile " +
                "brought. Outside the brain, the cord and the heart nobody drops on the " +
                "spot. A hit that reached the brain, the cord or the heart, or went through " +
                "any organ, lands at once. Live.");
            DamageLagScav = Bind(sBlood, "Damage lag: Scav", true,
                "Same for all Savage-side NPCs.");
            DamageLagLowEnergyJ = Bind(sBlood, "Damage lag: low energy anchor, J", 500f,
                "Projectile energy at which the delay can be longest (a service pistol, " +
                "9x19 ≈ 500 J).",
                new AcceptableValueRange<float>(10f, 5000f), true);
            DamageLagCapMaxS = Bind(sBlood, "Damage lag: longest delay, s", 5f,
                "The longest delay, at and below the low anchor — and for a hit with no " +
                "projectile (a blast, a blow).",
                new AcceptableValueRange<float>(0.1f, 30f), true);
            DamageLagHighEnergyJ = Bind(sBlood, "Damage lag: high energy anchor, J", 17000f,
                "Projectile energy at which the delay is shortest (.50 BMG ≈ 17 kJ). In " +
                "between the cap falls log-linearly with energy.",
                new AcceptableValueRange<float>(100f, 100000f), true);
            DamageLagCapMinS = Bind(sBlood, "Damage lag: shortest delay, s", 0.2f,
                "The longest delay a hit at and above the high anchor can have.",
                new AcceptableValueRange<float>(0f, 30f), true);
            // Winded: the breath knocked out of the torso by a heavy impact, blocked by
            // armour or not. The ": Player" half lives in section 7 with the rest of
            // what decides how long you last.
            WindedPmc = Bind(sBlood, "Winded: PMC", true,
                "A heavy blow to the torso — blocked by armour included — knocks the " +
                "breath out of a PMC bot: no sprinting while it lasts, and a blow at " +
                "full severity disorients (see Winded disorientation below).");
            WindedScav = Bind(sBlood, "Winded: Scav", true,
                "Same for all Savage-side NPCs.");
            WindedOnsetJ = Bind(sBlood, "Winded onset, J", 60f,
                "Energy into the torso below which a blow does not disturb breathing. " +
                "Behind-armour energy for a blocked hit, the temporary-cavity deposit " +
                "for a penetrating one; a volley landing in one frame counts as one " +
                "blow.",
                new AcceptableValueRange<float>(0f, 500f));
            WindedFullJ = Bind(sBlood, "Winded full effect, J", 300f,
                "Energy at which the effect saturates: stamina fully emptied, the " +
                "full recovery lock, bots eligible for disorientation. Between onset " +
                "and this the effect scales linearly.",
                new AcceptableValueRange<float>(50f, 2000f));
            WindedMaxLockSec = Bind(sBlood, "Winded max recovery lock, s", 10f,
                "Stamina restoration (legs and arms) is held for severity times this. " +
                "Proportionally shorter for weaker blows.",
                new AcceptableValueRange<float>(0f, 60f));
            // the disorientation moved to section 9 as the "Dazed" scenario in v25; its
            // numbers are read once from these pairs (the switch itself is not carried —
            // the scenario follows the module, as every other one does)
            BindRetired(sBlood, "Winded disorientation", false, desc: MovedToBehaviourNote);
            LegacyWindedDisorientSec = BindRetired(sBlood, "Winded disorientation, s", 3f,
                new AcceptableValueRange<float>(0f, 15f), MovedToBehaviourNote);
            LegacyDisorientAimRadiusM = BindRetired(sBlood, "Disorientation aim circle, m", 1f,
                new AcceptableValueRange<float>(0f, 5f), MovedToBehaviourNote);
            LegacyDisorientSprayM = BindRetired(sBlood, "Disorientation spray, m", 0.5f,
                new AcceptableValueRange<float>(0f, 3f), MovedToBehaviourNote);
            LegacyDisorientRetreatM = BindRetired(sBlood, "Disorientation retreat, m", 6f,
                new AcceptableValueRange<float>(0f, 20f), MovedToBehaviourNote);
            // not a player switch — it changes how a destroyed part behaves for everyone,
            // which is why it sits with the rest of the trauma rules rather than in 7.
            // The share defaults are vanilla's own numbers (globals HandsOverdamage 0.7,
            // LegsOverdamage 1.0, StomachOverdamage 1.5, times the 0.7 every receiving
            // part takes), so Full (custom) changes nothing until a slider moves.
            OverflowMode = Bind(sBlood, "Damage overflow", DamageOverflowMode.FullVanilla,
                "Where the rest of a hit goes once it has emptied an arm, a leg or the " +
                "stomach. Applies to everyone — you and bots alike. The part itself still " +
                "takes its damage, blacks out, bleeds and cripples in every mode.\n" +
                "FullVanilla — the game's spill: the excess is spread over every surviving " +
                "part, head included. This is how shot-off legs kill, and how a black " +
                "stomach passes every later hit on to the whole body.\n" +
                "FullCustom — the same spread, but the share that lands is set by the three " +
                "'Overflow from' sliders below.\n" +
                "Nearest — only into the part the source is attached to: an arm into the " +
                "thorax, a leg into the stomach, the stomach into the thorax. Shares from " +
                "the sliders. Once the stomach is black a leg's excess stops there: damage " +
                "to a leg never reaches the thorax.\n" +
                "NearestCascade — as Nearest, but a leg's excess passes on through a black " +
                "stomach to the thorax at both shares (legs × stomach), as a hit on the " +
                "black stomach itself would.\n" +
                "Torso — only from the stomach into the thorax, at the stomach's share; " +
                "arms and legs spill nothing.\n" +
                "None — no spill at all.\n" +
                "The head and the thorax kill when destroyed; their excess exists only " +
                "under Prevent death, and only the two Full modes pass it on.");
            OverflowArmsPct = Bind(sBlood, "Overflow from arms, %", 49f,
                "Share of the excess from a black arm that lands on other parts, in total. " +
                "Used by FullCustom and both Nearest modes. 49 = vanilla (0.7 × 0.7).",
                new AcceptableValueRange<float>(0f, 200f));
            OverflowLegsPct = Bind(sBlood, "Overflow from legs, %", 70f,
                "Share of the excess from a black leg that lands on other parts, in total. " +
                "Used by FullCustom and both Nearest modes. 70 = vanilla (1.0 × 0.7).",
                new AcceptableValueRange<float>(0f, 200f));
            OverflowStomachPct = Bind(sBlood, "Overflow from stomach, %", 105f,
                "Share of the excess from a black stomach that lands on other parts, in " +
                "total. Used by every mode but FullVanilla and None. 105 = vanilla (1.5 × 0.7).",
                new AcceptableValueRange<float>(0f, 200f));
            CrippleEnabled = Bind(sBlood, "Cripple on destroyed part", true,
                "A destroyed body part = sprint ban, Endurance/Strength bonus rollback " +
                "and a speed limit — until surgery.");
            HeartbeatAtTier2 = Bind(sBlood, "Heartbeat at tier 2", true,
                "On severe blood loss — heartbeat sound and screen desaturation " +
                "(the vanilla critical-state package). You only.");
            FatigueAtTier2 = Bind(sBlood, "Fatigue at tier 2", true,
                "On severe blood loss — the Fatigue debuff (disrupted breathing).");
            Tier3MovementBan = Bind(sBlood, "Tier 3 sprint/jump ban", true,
                "Hypovolemic shock: at tier 3 (ATLS class IV) sprinting and jumping are " +
                "impossible until blood volume recovers above the threshold.");
            BlastBarotrauma = Bind(sBlood, "Blast barotrauma", true,
                "A close grenade blast gives a chance of internal bleeding from barotrauma " +
                "(lungs/GI tract). Probability grows with blast wave damage.");
            FractureFallDelay = Bind(sBlood, "Fracture fall delay, s", 0.8f,
                "Seconds of moving on a broken leg before collapsing.",
                new AcceptableValueRange<float>(0.1f, 5f));
            BrokenLegGroundsBots = Bind(sBlood, "Broken leg keeps bots down", true,
                "A bot with a broken leg stays on the ground instead of standing up and " +
                "falling over a step later. It is still let up for the one thing worth " +
                "standing for — throwing a grenade — and a splint lifts it entirely. " +
                "Note that a bot on the ground does not crawl: the game's own prone " +
                "command stops him where he is, and moving while down is not something " +
                "its AI does. So this trades a bot who hops up and falls over for a bot " +
                "who lies still and shoots from there. Turn off if you would rather have " +
                "the hopping.");
            TransfusionMlPerUse = Bind(sBlood, "Transfusion ml per use", 500f,
                "How many ml one use of a blood pack restores (sold by Therapist).",
                new AcceptableValueRange<float>(100f, 2000f));
            HemostaticStopsInternal = Bind(sBlood, "Hemostatic stops internal bleeding", true,
                "A hemostatic stimulant (Zagustin, AHF1-M, Perfotoran — the ones whose effect " +
                "stops all bleeding) also closes the internal bleedings that are open, and " +
                "while it acts no new ones open. The game's stimulant already stops the " +
                "external ones; off = internal bleeding stays beyond any field treatment.");
            HemostaticInternalResidual = Bind(sBlood, "Hemostatic internal residual", 0f,
                "Share of an internal bleed's rate that a hemostatic leaves running, for " +
                "good: 0 closes it as the game's stimulant closes an external bleed, a " +
                "share above zero reads the drug as slowing the bleed rather than stopping it.",
                new AcceptableValueRange<float>(0f, 1f), true);
            PerfotoranVolumeMl = Bind(sBlood, "Perfotoran volume, ml", 400f,
                "Perfotoran is a blood substitute (a perfluorocarbon emulsion) as well as a " +
                "hemostatic: one dose also restores this much blood volume, as a blood pack " +
                "does. 400 = the prototype's bottle. 0 = hemostatic only.",
                new AcceptableValueRange<float>(0f, 1000f));
            BodyMassKg = Bind(sBlood, "Body mass, kg", 85.5f,
                "The body every character has: its blood volume is this times the blood per " +
                "kilogram, and the blunt-trauma criterion and the oxygen debt are scaled by " +
                "it. 85.5 = the mean of 4 082 US Army men (ANSUR II, 2012).",
                new AcceptableValueRange<float>(40f, 150f));

            // ===== 3. Blood & trauma (advanced — medical anchors) =====
            BloodPerKgMl = Bind(sBlood, "Blood per kg, ml", 70f,
                "Blood volume per kilogram of body mass (adult man, ~70 ml/kg — Nadler, " +
                "ATLS). Times the body mass: 5 985 ml at the default.",
                new AcceptableValueRange<float>(50f, 90f), true);
            // retired in v26: the volume is derived from the body mass
            LegacyBloodMaxMl = BindRetired(sBlood, "Blood volume max, ml", 5000f,
                new AcceptableValueRange<float>(3000f, 8000f));
            BleedHeavyTorso = Bind(sBlood, "Heavy bleed torso, ml per s", 16f,
                "Arterial bleeding: torso/head (~1 L/min).",
                new AcceptableValueRange<float>(1f, 90f), true);
            BleedHeavyLeg = Bind(sBlood, "Heavy bleed leg, ml per s", 16f,
                "Arterial bleeding: leg (without femoral artery involvement).",
                new AcceptableValueRange<float>(1f, 90f), true);
            BleedHeavyArm = Bind(sBlood, "Heavy bleed arm, ml per s", 8f,
                "Arterial bleeding: arm (brachial ~0.5 L/min).",
                new AcceptableValueRange<float>(1f, 90f), true);
            BleedLight = Bind(sBlood, "Light bleed, ml per s", 0.8f,
                "Venous/soft-tissue bleeding at resting pressure. It stops by itself — see " +
                "the Hemostasis keys.",
                new AcceptableValueRange<float>(0.1f, 5f), true);
            // retired in v26: the volume law Q0*(V/Vmax)^beta gave way to the pressure
            // the circulation model derives
            LegacySelfLimitBeta = BindRetired(sBlood, "Self-limiting beta", 1.5f,
                new AcceptableValueRange<float>(0f, 4f));
            // retired: the femoral and iliac arteries are zones now (section 2,
            // "Organ: femoral artery …", "Organ geometry: iliac arteries") — a channel that
            // crosses one opens it, no roll. Bound so an old file keeps its line quietly.
            LegacyFemoralChance = BindRetired(sBlood, "Femoral artery chance", 0.4f,
                new AcceptableValueRange<float>(0f, 1f));
            // retired in v26: the femoral rate is its resting flow times the open vessel gain
            LegacyFemoralBleedMlSec = BindRetired(sBlood, "Femoral bleed, ml per s", 75f,
                new AcceptableValueRange<float>(20f, 150f));
            FemoralRestingFlowMlSec = Bind(sBlood, "Femoral artery resting flow, ml per s", 6.67f,
                "Blood the common femoral artery carries at rest (~0.4 L/min). Opened, it " +
                "bleeds this times the open vessel flow gain: 23 ml/s at the defaults.",
                new AcceptableValueRange<float>(1f, 30f), true);
            OpenVesselFlowGain = Bind(sBlood, "Open vessel flow gain", 3.5f,
                "How many times its resting flow an opened artery bleeds — the bed beyond " +
                "it no longer resists. From the one full-opening measurement: a 6 mm hole in " +
                "a swine femoral bled 15.4 ml/kg in 45 s (Kheirabadi), 1.44 L/min for a man " +
                "against 0.4 at rest.",
                new AcceptableValueRange<float>(1f, 10f), true);
            // retired in v26: the cap became the live cardiac output of the circulation model
            LegacyCardiacOutputCap = BindRetired(sBlood, "Cardiac output cap, ml per s", 85f,
                new AcceptableValueRange<float>(20f, 200f));
            CardiacOutputMlSec = Bind(sBlood, "Cardiac output at rest, ml per s", 85f,
                "Cardiac output with a full circulation (~5 L/min). The output falls with the " +
                "stressed volume, and no number of wounds bleeds faster than the heart pumps. " +
                "An opened aorta or heart bleeds all of it.",
                new AcceptableValueRange<float>(20f, 200f), true);
            StomachDestroyedBleed = Bind(sBlood, "Stomach destroyed bleed, ml per s", 40f,
                "Internal bleeding with a destroyed stomach at resting pressure: the " +
                "infrarenal aorta, the iliacs and the vena cava (1.5-2 L/min at rest between " +
                "them, opened into a closed abdomen). Bleeds into the cavity — no dressing or " +
                "tourniquet reaches it.", new AcceptableValueRange<float>(0f, 200f), true);
            MapAtRestMmHg = Bind(sBlood, "MAP at rest, mmHg", 93f,
                "Mean arterial pressure of a full circulation (Guyton). Only for showing the " +
                "pressure: the model works in its share.",
                new AcceptableValueRange<float>(60f, 130f), true);
            ShockLineMmHg = Bind(sBlood, "Shock line, mmHg", 45f,
                "Below this mean pressure the readouts show the pressure as a warning: " +
                "Guyton's dogs whose pressure never fell below 45 mmHg all lived.",
                new AcceptableValueRange<float>(20f, 90f), true);
            CircStressedShare = Bind(sBlood, "Circulation: stressed volume share", 0.30f,
                "Share of the blood volume that stretches the vessel walls at rest — the " +
                "stressed volume, about 30% (Magder). The rest only fills the vessels. The " +
                "cardiac output is proportional to what is left of it.",
                new AcceptableValueRange<float>(0.1f, 0.6f), true);
            CircCollapseLoss = Bind(sBlood, "Circulation: collapse loss", 0.425f,
                "Share of the volume lost at which the output reaches zero under full " +
                "sympathetic tone (Guyton: output and pressure both fall to nothing at " +
                "40-45%). The tone can recruit this minus the stressed share into the " +
                "stressed volume.",
                new AcceptableValueRange<float>(0.2f, 0.7f), true);
            CircReflexTimeSec = Bind(sBlood, "Circulation: reflex time constant, s", 30f,
                "Time constant of the sympathetic response (Guyton: the reflexes are maximal " +
                "within 30 s to a few minutes). A loss faster than this outruns them.",
                new AcceptableValueRange<float>(1f, 300f), true);
            CircVasoGain = Bind(sBlood, "Circulation: vasoconstriction gain", 1.0f,
                "How much full tone raises the peripheral resistance: the pressure is the " +
                "output times (1 + this x tone). Fitted with the saturation below to Guyton's " +
                "loss curve: pressure held to 0.95 at 20% loss, half of it at 35%.",
                new AcceptableValueRange<float>(0f, 4f), true);
            CircBaroSaturation = Bind(sBlood, "Circulation: baroreflex saturation", 0.08f,
                "Fall of the mean pressure, as a share, at which the baroreflex asks for full " +
                "tone. Fitted with the gain above: 0.08 holds the pressure at 0.95 at 20% loss.",
                new AcceptableValueRange<float>(0.01f, 0.5f), true);
            CircCollapseMap = Bind(sBlood, "Circulation: collapse MAP", 0.32f,
                "Mean pressure, as a share of the resting one, below which the vasomotor " +
                "centre fails (Guyton: about 30 mmHg).",
                new AcceptableValueRange<float>(0.05f, 0.8f), true);
            CircCollapseTimeSec = Bind(sBlood, "Circulation: collapse time, s", 10f,
                "How long the pressure stays below the collapse line before death: " +
                "consciousness goes 6-7 s after the brain loses its flow (Rossen 1943).",
                new AcceptableValueRange<float>(0f, 120f), true);
            WoundFlowExponent = Bind(sBlood, "Wound flow pressure exponent", 1.0f,
                "Flow out of a wound against the mean pressure: 1 = viscous flow through a " +
                "wound tract (the Pulse engine's wound resistance), 0.5 = a free orifice.",
                new AcceptableValueRange<float>(0.25f, 2f), true);
            OozeShortestStopSec = Bind(sBlood, "Hemostasis: light bleed shortest stop, s", 120f,
                "A light bleed from the smallest wound that bleeds stops by itself after " +
                "this (Ivy bleeding time 1-9 min).",
                new AcceptableValueRange<float>(10f, 1800f), true);
            OozeLongestStopSec = Bind(sBlood, "Hemostasis: light bleed longest stop, s", 480f,
                "…and a light bleed from a wound of the size below after this. Between, " +
                "linear in the damage of the hit that opened it.",
                new AcceptableValueRange<float>(10f, 3600f), true);
            OozeLongestAtHp = Bind(sBlood, "Light bleed longest at, HP", 30f,
                "Damage of the hit whose light bleed takes the longest to stop.",
                new AcceptableValueRange<float>(1f, 200f), true);
            OozeStoppedAt = Bind(sBlood, "Hemostasis: light bleed stopped at", 0.05f,
                "Share of its first flow at which a light bleed counts as stopped: the " +
                "flow decays exponentially and reaches this at the stop time, and the " +
                "game's effect is taken off.",
                new AcceptableValueRange<float>(0.001f, 0.5f), true);
            ClotPressure = Bind(sBlood, "Hemostasis: clot pressure", 0.45f,
                "Mean pressure share below which a clot forms over an opened vessel (a 4 mm " +
                "aortotomy held at about 40 mmHg without fluids: all alive at 120 min — " +
                "Bickell).",
                new AcceptableValueRange<float>(0.1f, 1f), true);
            RebleedPressure = Bind(sBlood, "Hemostasis: rebleed pressure", 0.75f,
                "Mean pressure share above which a clot is torn off and the vessel bleeds " +
                "again (Stern: resuscitation to 80 mmHg bled more and killed more than 40 " +
                "or 60).",
                new AcceptableValueRange<float>(0.2f, 1.5f), true);
            ClotTimeSec = Bind(sBlood, "Hemostasis: clot time, s", 180f,
                "Time a clot takes to close a vessel once the pressure allows it (it starts " +
                "in 15-20 s, holds within minutes — Guyton).",
                new AcceptableValueRange<float>(5f, 1800f), true);
            ClotResidual = Bind(sBlood, "Hemostasis: clot residual", 0.1f,
                "Share of its flow a closed vessel still leaks through an immature clot. " +
                "A torn organ (liver, spleen, blast or blunt injury) seals completely.",
                new AcceptableValueRange<float>(0f, 1f), true);
            CoagulopathyFactor = Bind(sBlood, "Hemostasis: coagulopathy factor", 2f,
                "In deep shock the blood stops clotting (Brohi): a clot takes this many times " +
                "longer to form and leaks this many times more.",
                new AcceptableValueRange<float>(1f, 10f), true);
            CoagulopathyDebtShare = Bind(sBlood, "Hemostasis: coagulopathy debt share", 0.5f,
                "Oxygen debt, as a share of the lethal one, from which the coagulopathy acts " +
                "(base deficit 6 — the LD25 and the coagulopathy threshold of the trauma " +
                "series, about half the LD50).",
                new AcceptableValueRange<float>(0f, 1f), true);
            RestingVo2MlKgMin = Bind(sBlood, "Shock: resting VO2, ml per kg per min", 3.5f,
                "Oxygen the body uses at rest. What delivery falls short of it is the oxygen " +
                "debt.",
                new AcceptableValueRange<float>(1f, 10f), true);
            CriticalDeliveryShare = Bind(sBlood, "Shock: critical delivery share", 0.5f,
                "Share of the resting cardiac output below which the tissues can extract no " +
                "more and the oxygen use falls with the delivery.",
                new AcceptableValueRange<float>(0.1f, 1f), true);
            LethalOxygenDebtMlKg = Bind(sBlood, "Shock: lethal oxygen debt, ml per kg", 113.5f,
                "Oxygen debt that kills (LD50 113.5 ml/kg — Dunham 1991; Rixen & Siegel " +
                "2005). The debt does not pay itself back within a raid.",
                new AcceptableValueRange<float>(10f, 500f), true);
            CrippleStaminaCoeff = Bind(sBlood, "Cripple stamina coeff", 0.2f,
                "Stamina multiplier with a destroyed body part.",
                new AcceptableValueRange<float>(0.05f, 1f), true);
            CrippleSpeedLimit = Bind(sBlood, "Cripple speed limit", 0.4f,
                "Movement speed limit with a destroyed part.",
                new AcceptableValueRange<float>(0.1f, 1f), true);
            FractureEnergyMin = Bind(sBlood, "Bone fracture energy min, J", 200f,
                "Below this energy a bullet cannot break bone.",
                new AcceptableValueRange<float>(0f, 1000f), true);
            FractureEnergyFull = Bind(sBlood, "Bone fracture energy full, J", 900f,
                "From this energy on, a bone hit breaks it guaranteed.",
                new AcceptableValueRange<float>(200f, 5000f), true);
            // These four are the one roll that answers both "did the bullet stop in the
            // limb" and "did the bone break", so changing them moves overpenetration as
            // well as fractures.
            BoneChanceThigh = Bind(sBlood, "Bone chance thigh", 0.175f,
                "Probability of clipping the femur on a thigh hit.",
                new AcceptableValueRange<float>(0f, 1f), true);
            BoneChanceCalf = Bind(sBlood, "Bone chance calf", 0.225f,
                "Calf: the tibia sits near the surface.",
                new AcceptableValueRange<float>(0f, 1f), true);
            BoneChanceUpperArm = Bind(sBlood, "Bone chance upper arm", 0.175f,
                "Upper arm (humerus).", new AcceptableValueRange<float>(0f, 1f), true);
            BoneChanceForearm = Bind(sBlood, "Bone chance forearm", 0.25f,
                "Forearm: two bones in a small cross-section.",
                new AcceptableValueRange<float>(0f, 1f), true);
            FractureDestroyedMult = Bind(sBlood,
                "Bullet fracture chance mult on a destroyed limb", 2f,
                "Multiplier on the fracture chance when the limb is already blacked out: " +
                "the bone in it has already been hit and the tissue that was bracing it " +
                "is gone, so the next round breaks it more easily, not less.",
                new AcceptableValueRange<float>(1f, 5f), true);
            FractureChanceMultPmc = Bind(sBlood, "Bullet fracture chance mult: PMC", 1.0f,
                "Multiplier on the chance a bullet breaks a PMC's bone. The chance itself " +
                "comes from the model — the bone under that hitbox and the energy behind " +
                "the round — and this scales it: 1 = the model's own number, 0 = bullets " +
                "never fracture them. The Player half of this group is in section 7.",
                new AcceptableValueRange<float>(0f, 5f));
            FractureChanceMultScav = Bind(sBlood, "Bullet fracture chance mult: Scav", 1.0f,
                "The same for Scavs.", new AcceptableValueRange<float>(0f, 5f));
            GuaranteedBleedMinDamage = Bind(sBlood, "Guaranteed bleed min damage", 3f,
                "Any penetrating wound with damage above this threshold is guaranteed to bleed.",
                new AcceptableValueRange<float>(0f, 20f), true);
            ThresholdTier1 = Bind(sBlood, "Tier 1 threshold", 0.85f,
                "Remaining blood (fraction); below it — ATLS class II.",
                new AcceptableValueRange<float>(0.5f, 1f), true);
            ThresholdTier2 = Bind(sBlood, "Tier 2 threshold", 0.70f,
                "Below — ATLS class III: tremor, tunnel vision, fatigue, heartbeat.",
                new AcceptableValueRange<float>(0.4f, 1f), true);
            ThresholdTier3 = Bind(sBlood, "Tier 3 threshold", 0.60f,
                "Below — ATLS class IV: continuous concussion.",
                new AcceptableValueRange<float>(0.3f, 1f), true);
            DeathThreshold = Bind(sBlood, "Death threshold", 0.50f,
                "Remaining blood at which death occurs whatever the circulation says — a " +
                "backstop (losing more than half is fatal always). Death from blood loss " +
                "normally comes earlier, from circulatory collapse or the oxygen debt.",
                new AcceptableValueRange<float>(0.2f, 0.9f), true);
            PassiveRegenMlMin = Bind(sBlood, "Passive regen, ml per min", 6f,
                "Volume recovery while all bleedings are stopped.",
                new AcceptableValueRange<float>(0f, 60f), true);
            ContusionTier3Strength = Bind(sBlood, "Concussion strength tier 3", 1.2f,
                "Strength of the continuous concussion at tier 3. 0 = disable.",
                new AcceptableValueRange<float>(0f, 3f), true);
            BlastInternalMinDamage = Bind(sBlood, "Blast internal min damage", 15f,
                "Blast wave damage at which a barotrauma chance appears.",
                new AcceptableValueRange<float>(0f, 100f), true);
            BlastInternalFullDamage = Bind(sBlood, "Blast internal full damage", 60f,
                "Blast wave damage at which barotrauma is guaranteed.",
                new AcceptableValueRange<float>(10f, 200f), true);
            BlastInternalMlSec = Bind(sBlood, "Blast internal bleed, ml per s", 3f,
                "Internal bleed rate from barotrauma.",
                new AcceptableValueRange<float>(0f, 20f), true);

            // ===== 4. Armor materials (all advanced) =====
            BindMaterialProfiles(sMat);

            // ===== 5. Overlay (debug tool — all behind Advanced, off by default) =====
            OverlayEnabled = Bind(sOverlay, "Hit debug overlay", false,
                "Debug hit overlay for playtesting: floating damage above bots and a log " +
                "panel. A regular player does not need it. REQUIRES A GAME RESTART.", null, true);
            OverlayFloatingText = Bind(sOverlay, "Floating text", true,
                "Floating damage/event text above the bot that was hit.", null, true);
            OverlayPanelKey = Bind(sOverlay, "Panel toggle key", new KeyboardShortcut(KeyCode.F10),
                "Hotkey to show/hide the hit log panel.", null, true);
            OverlayPanelVisible = Bind(sOverlay, "Panel visible", false,
                "Current log panel state (toggled by the hotkey).", null, true);
            OverlayPanelMaxLines = Bind(sOverlay, "Panel max lines", 22,
                "How many recent events to keep in the panel.",
                new AcceptableValueRange<int>(5, 60), true);
            OverlayFloatSeconds = Bind(sOverlay, "Float duration, s", 2.5f,
                "Floating text lifetime.",
                new AcceptableValueRange<float>(0.5f, 8f), true);
            OverlayOnlyMyFights = Bind(sOverlay, "Only my fights", true,
                "Show only events caused by your own shots.", null, true);
            OverlayMaxFloatDistance = Bind(sOverlay, "Max float distance, m", 300f,
                "Floating text is not drawn beyond this distance.",
                new AcceptableValueRange<float>(50f, 1000f), true);
            MarkersEnabled = Bind(sOverlay, "World hit markers", false,
                "Draw a cross at every impact point YOUR shots make, with a ray back " +
                "along the line of arrival and a label: F = wound HP, B = blunt HP " +
                "(split proportionally from actual health loss), A = armor durability lost " +
                "across the hit's layers. On an obstacle, the material and the thickness it was " +
                "charged for, with the verdict in the colour — green through, red " +
                "stopped, yellow bounced, blue an exit already paid for on the way in " +
                "(labelled F, and carrying no thickness because none was charged). The " +
                "tool the obstacle model is checked with — it answers \"which door, at " +
                "what angle\", which the journal alone cannot.", null, true);
            MarkerTtlSec = Bind(sOverlay, "Marker TTL, s", 30f,
                "How long a marker stays. 0 = until the end of the raid.",
                new AcceptableValueRange<float>(0f, 600f), true);
            MarkerBuffer = Bind(sOverlay, "Marker buffer", 100,
                "How many markers exist at once; the oldest is reused. Changing this in " +
                "raid rebuilds the pool.",
                new AcceptableValueRange<int>(10, 500), true);
            MarkerPointScale = Bind(sOverlay, "Hit point scale", 1.0f,
                "Multiplier on the impact cross (3 cm at 1.0). Raise it to read markers " +
                "from further away.",
                new AcceptableValueRange<float>(0.2f, 10f), true);
            MarkerRayScale = Bind(sOverlay, "Trajectory ray scale", 1.0f,
                "Multiplier on the incoming-trajectory ray (0.75 m at 1.0).",
                new AcceptableValueRange<float>(0.1f, 20f), true);
            MarkerTextScale = Bind(sOverlay, "Marker text scale", 1.0f,
                "Multiplier on the marker label size.",
                new AcceptableValueRange<float>(0.5f, 4f), true);
            MarkerLabelProjection = Bind(sOverlay, "Marker label projection",
                Overlay.LabelProjection.Viewport,
                "How a world position becomes a place on screen for text drawn over it — " +
                "both the hit markers' labels and the floating damage numbers. " +
                "Several candidates because EFT does not render through a plain " +
                "full-screen camera, and the obvious one puts the label somewhere else " +
                "on some setups. Screen = the obvious one. CameraPixels = measured " +
                "against the camera's pixel rect instead of the window. Viewport = " +
                "scaled from the viewport, immune to the pixel rect. MainCamera = " +
                "Camera.main instead of EFT's own. Switch until the text sits on the " +
                "cross; the Verbose log prints where it lands.", null, true);
            // Not behind Advanced, unlike the rest of the section: it is an instrument
            // like them (it changes nothing in the game), but it is the one a player who
            // never opens a debug panel would want, and it lives here rather than in a
            // section of its own because what it shows is the overlay's numbers.
            CorpseHealthTab = Bind(sOverlay, "Corpse health tab", true,
                "Hit and blood ledger. Searching a body adds a HEALTH tab next to LOOT: " +
                "the dead bot's silhouette, HP, effects and hit icons, every hit's numbers " +
                "in the icon tooltip (HP lost, raw damage, wound/BABT split, armor " +
                "durability, energy and speed), and the blood it had left, lost per body " +
                "part. The same ledger extends your own Health tab in raid. Observation " +
                "only — nothing in the game changes. Takes effect at once; hits from before " +
                "it was switched on are not in the record.");
            LedgerDetails = Bind(sOverlay, "Ledger details", false,
                "Hit tooltips open in the detailed view: every number in columns — HP lost, " +
                "wound and blunt trauma, armour durability by slot, stamina, energy and " +
                "speed on arrival. Off, they open in the short one: what hit, how and how " +
                "much. Holding Shift over an icon shows the other view; the DETAILS checkbox " +
                "in the top-left corner of the health screen flips this setting. Takes " +
                "effect at once.");
            LedgerLegend = Bind(sOverlay, "Ledger legend", false,
                "The legend of the hit tooltips on the health screen, under the checkboxes " +
                "in its top-left corner: one line for each mark the tooltips of that body " +
                "can show. The LEGEND checkbox under DETAILS flips this setting. Takes " +
                "effect at once.");
            LedgerMaxHits = Bind(sOverlay, "Corpse ledger: max hits per victim", 64,
                "How many hits that changed nothing of the body (a round into a limb " +
                "already shot away, a plate stopping round after round) are kept per " +
                "victim; the oldest go first and the summary says how many. A hit that took " +
                "health, left a debuff or killed is always kept. A bound on memory in a long " +
                "raid, not a filter.",
                new AcceptableValueRange<int>(8, 512), true);

            // ===== 6. Debug (all advanced, off by default) =====
            // The mod writes no logs unless the player asks: the journal is off by default
            // and switched on to reproduce a problem for a bug report. It is not under the
            // overlay section, so it works with the overlay off.
            OverlayLogHits = Bind(sDebug, "Log events to file", false,
                "Write the event journal to events.log next to the plugin (buffered, " +
                "rotated at 4 MB). Works with the overlay off. Turn on, reproduce the " +
                "problem and attach the file to a bug report.",
                null, true);
            ObstacleLog = Bind(sDebug, "Log obstacle hits", ObstacleLogMode.Off,
                "What goes into events-obstacles-hits.log next to the plugin (the " +
                "event journal itself carries no obstacle traffic). EveryHit — the " +
                "debugging channel: one line per wall, door or sheet per bullet, the " +
                "model's decision and the engine's outcome side by side. Aggregated — " +
                "the prop survey: your hits collapsed to one line per prop per 15 s " +
                "(count, chord min/avg/max, chord reduced to the surface normal), for " +
                "walking a map and classifying props. The file is never rotated away, " +
                "chunked at 4 MB; the survey needs the Hit overlay module enabled at " +
                "game start.", null, true);
            ObstacleLogMineOnly = Bind(sDebug, "Log obstacle hits: my shots only", true,
                "Only log obstacles YOUR shots meet. Every bullet a bot fires and misses " +
                "with ends in soil, concrete or a tree, and each one is an obstacle: with " +
                "this off a firefight buries the journal and the panel under other " +
                "people's misses. Turn it off to study bot wallbangs.", null, true);
            GhostMode = Bind(sDebug, "Ghost mode", false,
                "Survey aid: bots neither see nor hear you — you never become anyone's " +
                "enemy, your sounds are dropped at every bot's ear, and groups that " +
                "already hunt you forget you within a couple of seconds. Turn off to " +
                "fight again.", null, true);
            PlayerSpeedMult = Bind(sDebug, "Player speed mult", 1f,
                "Survey aid: scales your movement (bots untouched). 1 = vanilla. The " +
                "character controller's own speed limit is lifted while this is " +
                "engaged and restored at 1.",
                new AcceptableValueRange<float>(0.2f, 10f), true);
            TrackSelfHits = Bind(sDebug, "Track hits on you", false,
                "Instrument hits ON YOU (noisy during development).", null, true);
            CorpseTabDiagnostics = Bind(sDebug, "Corpse tab diagnostics", false,
                "Instruments the hit ledger and its screens: ledger-diag.log next to the " +
                "plugin (every recorded hit, a blood audit at every death, the layout, " +
                "on-screen rectangles and click probes of the corpse tab and the Health " +
                "tab, each tooltip rewrite, a raid summary) and screenshots in " +
                "ledger-diag/ (both tabs and a hit tooltip for the first two bodies you " +
                "search, your own Health tab once a raid). The second tab of a body is " +
                "photographed when you switch to it yourself.", null, true);
            SelfTestOnLoad = Bind(sDebug, "Patch targets self-test on load", true,
                "Resolve all patch targets on startup and log any that fail to resolve " +
                "(catches name drift after an SPT update). Success is logged only with " +
                "Verbose logging.", null, true);
            VerboseLog = Bind(sDebug, "Verbose logging", false,
                "Informational lines in the BepInEx log: startup, data loaded from the " +
                "server, HUD and icon setup, chronic damage ticks. Off, the mod logs only " +
                "failures.", null, true);
            AnatomyDebug = Bind(sDebug, "Log hitbox geometry", false,
                "One line per hit naming the box that was hit, how its width/height/depth " +
                "axes resolved against the character, and where in it the bullet entered " +
                "(signed fractions, +width being the target's own right). Turn on to check " +
                "the organ zones sit where the anatomy says; noisy otherwise.", null, true);
            HitboxLayoutLog = Bind(sDebug, "Log hitbox layout", Overlay.HitboxLayoutLogMode.Off,
                "Writes hitbox-layout.log next to the plugin a second after a character " +
                "spawns: every hitbox's real shape (box sides, capsule radius and length, " +
                "sphere radius — not the bounding box), its centre, extent and orientation " +
                "in the character's own frame, and how it meets the others — overlap depth " +
                "or gap, and in which direction. YouAndFirstBot = you and one bot per raid; " +
                "EveryCharacter = everyone. Takes effect at once.", null, true);
            PerfTrace = Bind(sDebug, "Perf trace", false,
                "Profile PLATE subsystems: [PLATE-PERF] lines every 5 s.", null, true);
            ConfigVersion = Bind(sDebug, "Config version (internal)", 1,
                "Internal default-migration field — do not edit by hand.", null, true);

            // ===== 7. Player Survivability =====
            // Everything that decides how long YOU last, in one place: the overrides that
            // deliberately depart from the physical model, and the ": Player" halves of the
            // per-side groups that used to sit with their PMC and Scav siblings in section
            // 3. The defaults change nothing — the model as calibrated.
            PreventPlayerDeath = Bind(sSurv, "Prevent death", false,
                "Hits can no longer kill YOU: head and thorax never black out, each keeps " +
                "at least 1 HP, and damage that would spill into them from a destroyed " +
                "limb is trimmed to the same floor. Everything else stays — parts still " +
                "take damage, limbs still black out, bleedings and fractures still happen. " +
                "Death from blood loss is NOT covered by this: that is \"Death from " +
                "bleeding: Player\" below, so turn that off too to be fully unkillable.");
            DamageScalePlayer = Bind(sSurv, "Damage scale: Player", 1.0f,
                "Multiplier for flesh damage YOU take, computed by the physical model. " +
                "1.0 = realism as calibrated; below — bullet-sponge mode, above — for " +
                "maniacs. The PMC and Scav halves of this group are in section 2.",
                new AcceptableValueRange<float>(0.1f, 10f));
            DeathForPlayer = Bind(sSurv, "Death from bleeding: Player", true,
                "Death from blood loss for YOU. When off: blood pressure drops to 0% and " +
                "hangs at the threshold with all the debuffs, but death never occurs. " +
                "The PMC and Scav halves of this group are in section 3.");
            InternalBleedPlayer = Bind(sSurv, "Internal bleeding: Player", true,
                "Internal bleeding for YOU: from a destroyed abdomen, from behind-armor " +
                "trauma to the torso or head, and from blast barotrauma. All three bleed " +
                "into a cavity, so there is no wound icon and no field medicine closes " +
                "them — dressings, tourniquets, hemostatics and surgery all fall short. " +
                "A destroyed limb is NOT one of these: it bleeds externally and is " +
                "treatable. Turn off if you would rather every bleed be treatable.");
            BleedRatePlayer = Bind(sSurv, "Bleed rate: Player", 1.0f,
                "Multiplier for how fast blood leaves YOUR body — every bleed, external " +
                "and internal, plus the cardiac output cap, so 2.0 really is twice as fast. " +
                "0 = you never lose blood, bleedings become cosmetic. Applies immediately, " +
                "including to bleedings already running.",
                new AcceptableValueRange<float>(0f, 10f));
            FractureCollapsePlayer = Bind(sSurv, "Fracture collapse: Player", true,
                "Leg fracture without a splint: collapse to prone when trying to walk, " +
                "and a jump ban (also with a destroyed stomach/leg). A splint lifts the " +
                "restrictions.");
            DamageLagPlayer = Bind(sSurv, "Damage lag: Player", true,
                "Stopping-power latency on you: the health a hit costs you is taken a moment " +
                "after the hit, not with it (section 3 has the rest). On by default, like " +
                "the bots'.");
            LumbarParalysisPlayer = Bind(sSurv, "Lumbar paralysis: Player", false,
                "A wound channel through your lumbar spine paralyses your legs for the rest " +
                "of the raid: down at once, no standing, crawling only. Off by default — " +
                "it is the end of a raid in all but name. Off: an ordinary wound of its " +
                "severity.");
            WindedPlayer = Bind(sSurv, "Winded: Player", true,
                "A heavy blow to YOUR torso — blocked by armour included — knocks the " +
                "breath out: stamina of legs and arms drops with the blow and does not " +
                "recover for a few seconds. On is the model as designed; off is a " +
                "survivability choice. The PMC and Scav halves of this group are in " +
                "section 3.");
            FractureChanceMultPlayer = Bind(sSurv, "Bullet fracture chance mult: Player", 1.0f,
                "Multiplier on the chance a bullet breaks YOUR bone. The chance itself " +
                "comes from the model — the bone under that hitbox and the energy behind " +
                "the round — and this scales it: 1 = the model's own number, 0 = bullets " +
                "never fracture you. Falls and the other vanilla sources are untouched " +
                "either way. The PMC and Scav halves of this group are in section 3.",
                new AcceptableValueRange<float>(0f, 5f));
            PlayerBleedChance = Bind(sSurv, "Bleeding chance on hits to you", 1f,
                "Multiplier on the chance that a hit ON YOU starts a bleeding — heavy, " +
                "guaranteed light, and the internal ones from opened organs, destroyed " +
                "parts and blast alike. 1 = the model's own chance, 0 = you never bleed " +
                "from being shot. Does not touch bleedings already running, bots, or the " +
                "blood you have already lost.",
                new AcceptableValueRange<float>(0f, 1f));
            // The four above moved here out of "3. Blood & trauma" in v4. BepInEx keys are
            // (section, key) pairs, so to the cfg file that is a delete plus an add and a
            // tuned value would silently revert to the default. Binding the old pair reads
            // it back; the v4 migration copies it over. Same trick as the retired
            // "Damage scale". The keys have to stay verbatim — reading them is the point.
            LegacyDeathForPlayer = BindRetired(sBlood, "Death from bleeding: Player", true);
            LegacyInternalBleedPlayer = BindRetired(sBlood, "Internal bleeding: Player", true);
            LegacyBleedRatePlayer = BindRetired(sBlood, "Bleed rate: Player", 1.0f,
                new AcceptableValueRange<float>(0f, 10f));
            LegacyFractureCollapsePlayer = BindRetired(sBlood, "Fracture collapse: Player", true);
            LegacyDamageScalePlayer = BindRetired(sBal, "Damage scale: Player", 1.0f,
                new AcceptableValueRange<float>(0.1f, 10f));

            PlayerOrganCrits = Bind(sSurv, "Critical organ hits on you", true,
                "On (the model as designed): a channel through YOUR brain, cord or heart is " +
                "lethal, the liver can be torn loose, and every organ zone carries its " +
                "severity. Off: those hits deposit ordinary flesh damage and nothing " +
                "else — no lethality, no multiplier. Organs and arteries still bleed when " +
                "opened, and the lumbar spine still paralyses if that is on; those are " +
                "the bleeding chance above and Lumbar paralysis, not this.");

            // ===== 8. HUD =====
            HudVisible = Bind(sHud, "Show HUD", true,
                "Blood readout on the screen: a copy of the vanilla Health-tab parameter " +
                "row, showing current/maximum volume, the mean pressure and the ATLS " +
                "hypovolemia tier.");
            HudOffsetX = Bind(sHud, "Horizontal offset", 24f,
                "Distance from the left edge of the screen, in 1920x1080 units — the panel " +
                "is scaled to the screen, so the same offset lands in the same place at " +
                "any resolution.",
                new AcceptableValueRange<float>(0f, 1920f));
            HudOffsetY = Bind(sHud, "Vertical offset", 64f,
                "Distance from the bottom edge of the screen, in 1920x1080 units.",
                new AcceptableValueRange<float>(0f, 1080f));
            HudScale = Bind(sHud, "Scale", 1f,
                "Panel size multiplier.", new AcceptableValueRange<float>(0.4f, 3f));
            HudUnits = Bind(sHud, "Units", BloodUnits.Liters,
                "How the volume is written: litres to the hundredth (\"4.50/5.99 L\"), " +
                "absolute millilitres, or a percentage of the " +
                "range set below.");
            HudRange = Bind(sHud, "Range", BloodRange.FullVolume,
                "What zero on the readout means. FullVolume: the whole body, so 5000 ml " +
                "is full and death arrives around 2500 — the reading never goes near " +
                "zero. UsableVolume: only the blood that can actually be lost, so zero " +
                "IS the death point and full reads 2500 ml (or 100%). The second is the " +
                "more honest gauge of how much trouble you are in; the first is the more " +
                "honest number.");
            HudRateArrow = Bind(sHud, "Blood loss rate", true,
                "Second line: how fast blood is being lost, in ml/s.");
            HudEta = Bind(sHud, "Time estimate", false,
                "Second line: time left at the current rate until the next hypovolemia " +
                "tier, or until bleeding out at tier 3. A game affordance — no casualty " +
                "can time their own blood loss.");

            // --- 8. HUD (advanced — presentation constants) ---
            HudIconHue = Bind(sHud, "Icon hue", 0f,
                "Hue the donated hydration drop is re-coloured to, 0..1 around the colour " +
                "wheel. 0 = red (blood), 0.58 = the vanilla blue.",
                new AcceptableValueRange<float>(0f, 1f), true);
            HudIconSaturation = Bind(sHud, "Icon saturation", 0.8f,
                "Saturation of the re-coloured drop. 0 leaves it white whatever the hue.",
                new AcceptableValueRange<float>(0f, 1f), true);
            HudSortingOrder = Bind(sHud, "Canvas sorting order", 1,
                "1 puts the panel above the world and below the menus. Raise it only if " +
                "another mod's HUD covers this one.",
                new AcceptableValueRange<int>(0, 100), true);
            HudLineGap = Bind(sHud, "Line gap", 6f,
                "Vertical gap between the readout and the time estimate under it.",
                new AcceptableValueRange<float>(0f, 40f), true);
            HudFontName = Bind(sHud, "Font", "",
                "Empty = the game's own interface font, found by counting which face most " +
                "of the UI's text is set in. Set a name fragment to force a specific font " +
                "asset instead; the names loaded are listed in LogOutput.log at raid start " +
                "as 'HUD fonts in use'.", null, true);
            HudEtaRefresh = Bind(sHud, "Second line refresh, s", 1f,
                "How often the rate and the countdown are re-read. They are computed from " +
                "a bleed rate that moves every frame, so refreshing every frame prints a " +
                "number that jitters up and down and is harder to read than a slightly " +
                "stale one. 0 = every frame.",
                new AcceptableValueRange<float>(0f, 5f), true);
            HudRateSmoothing = Bind(sHud, "Rate smoothing, s", 0.5f,
                "Time constant for smoothing the displayed loss rate. Bleeding is applied " +
                "in per-frame bursts, so the raw rate is unreadable; 0 shows it raw.",
                new AcceptableValueRange<float>(0f, 5f), true);

            BindBotBehaviour();

            // "Blood HUD" was section 3's until v6. Same (section, key) problem as the
            // ": Player" moves above — bind the old pair so the migration can read it.
            LegacyBloodHudVisible = BindRetired(sBlood, "Blood HUD", true);

            // "Limb hits can kill" (on/off for arms and legs) became "Damage overflow" in
            // v23. Same section, so the old pair is bound under its own name for the read.
            LegacyLimbHitsCanKill = BindRetired(sBlood, "Limb hits can kill", true,
                desc: "Replaced by \"Damage overflow\". Read once on update to carry your " +
                      "value across; editing it now does nothing.");

            MigrateDefaults();
        }

        /// <summary>
        /// Section 9: what a bot does about its own state (the "Bot behaviour" module).
        /// Everything here is live — the layer reads it on every decision — except the
        /// module switch itself, which decides at start whether the layer exists at all.
        /// A scenario switch off means the bot never chooses that plan and falls through
        /// to the next one that applies, or to its ordinary AI.
        /// </summary>
        private static void BindBotBehaviour()
        {
            const string s = "9. Bot behaviour";

            SelfPreservationPmc = Bind(s, "Self-preservation: PMC", true,
                "PMC bots (USEC/BEAR) act on their wounds. Live.");
            SelfPreservationScav = Bind(s, "Self-preservation: Scav", true,
                "Scavs, marksmen, raiders and rogues act on their wounds. Bosses, their " +
                "guards and cultists are never touched — they have their own scripts. Live.");

            ScenarioHemostaticFirst = Bind(s, "Hemostatic first", true,
                "A bot carrying a hemostatic stimulant (Zagustin, AHF1-M, Perfotoran) injects " +
                "it at once, wherever it stands, when it bleeds inside or has little time " +
                "left (see Stimulant horizon). Two seconds and no limb to reach, against " +
                "five or more for a tourniquet.");
            ScenarioHideAndHeal = Bind(s, "Hide and heal", true,
                "Bleeding, with time to spare and something to stop it: run to cover away " +
                "from the threat, then treat the wound there.");
            ScenarioProneAndHeal = Bind(s, "Prone and heal", true,
                "Bleeding with little time left (see Prone horizon), or unable to move: lie " +
                "down where it is and treat the wound lying down.");
            ScenarioRunToExfil = Bind(s, "Run to exfil", true,
                "Bleeding with nothing that can stop it, legs working, and an exit it can " +
                "reach before it bleeds out: it heads for the nearest exit and leaves the " +
                "raid there.");
            ScenarioLastStand = Bind(s, "Last stand", true,
                "Bleeding out with no way to stop it and no way out: it lies down where it " +
                "is, calls for help and fights from the ground.");
            ScenarioTiredOfThis = Bind(s, "Tired of this", true,
                "During a last stand, with a grenade and an enemy close by, a bot may pull " +
                "the pin and keep the grenade. Rolled once per bot per raid.");
            TiredOfThisChance = Bind(s, "Tired of this chance", 0.05f,
                "The chance of that roll.",
                new AcceptableValueRange<float>(0f, 1f));
            ScenarioWindedCover = Bind(s, "Winded: take cover", true,
                "A blow that knocks the breath out (see Winded, section 3) sends the bot down " +
                "into a crouch and out of the line of fire; a heavy one onto the ground if " +
                "no cover is near.");
            ScenarioDazed = Bind(s, "Dazed", true,
                "A blow at full winded severity disorients: the bot falls back from the " +
                "shooter and, if it saw the shooter at that moment, fires blindly around " +
                "where they stood until it passes.");
            ScenarioLimpingHolds = Bind(s, "Limping holds", true,
                "A bot on a broken or wrecked leg in a fight does not rush: it holds from " +
                "cover and shoots what it can see, and splints the leg when it can.");
            ScenarioSuppressed = Bind(s, "Under fire: cover and suppress", true,
                "Shot at by someone it cannot see: get into cover, then put fire on where " +
                "the shots came from.");
            ScenarioSniper = Bind(s, "Unseen sniper: down and crawl", true,
                "Shot at with no enemy known and no idea where from: flat on the ground at " +
                "once, then crawl to cover without standing up.");
            ScenarioMedic = Bind(s, "Medic buddy", true,
                "A comrade bleeding with nothing to stop it: a bot of his group carrying " +
                "something that does goes over and treats him with it — its own tourniquet, " +
                "bandage or hemostatic, on the comrade's wound — while the comrade lies still " +
                "and waits. Not when an enemy is close.");
            ScenarioLeaveFallen = Bind(s, "Leave the fallen", true,
                "A comrade killed close by a moment ago: get away from where he fell — " +
                "whoever killed him is looking at that spot.");
            ScenarioFear = Bind(s, "Fear", true,
                "Bots keep a running fear: hits, near misses, comrades killed and their own " +
                "blood loss raise it, quiet lets it fade. Afraid, a bot holds from cover " +
                "rather than going looking for the enemy. Off: no fear, and none of the " +
                "fear scenarios below.");
            ScenarioWithdraw = Bind(s, "Withdraw", true,
                "Very afraid in a fight: fall back to cover well away from the enemy, and " +
                "stay there until calmer.");
            ScenarioPanic = Bind(s, "Panic", true,
                "Fear past its limit: flat on the ground for a few seconds.");
            ScenarioBluntReflex = Bind(s, "Blunt reflex", true,
                "A heavy blow on a plate that held still knocks a bot off its feet in the " +
                "tactical sense: it ducks out of the line of fire as a winded bot does, " +
                "whatever happened to its stamina.");

            // --- the numbers (file only) ---
            AwareMinSec = Bind(s, "Awareness delay min, s", 2f,
                "A wound is not understood the moment it happens. The bot starts acting on " +
                "its bleeding a random time between these two after it begins (a drop to a " +
                "worse blood-loss stage is understood at once).",
                new AcceptableValueRange<float>(0f, 30f), true);
            AwareMaxSec = Bind(s, "Awareness delay max, s", 6f,
                "See the min.",
                new AcceptableValueRange<float>(0f, 60f), true);
            BleedNoticeMlSec = Bind(s, "Noticed blood loss, ml per s", 0.1f,
                "Blood loss below this is not a bleeding the bot acts on.",
                new AcceptableValueRange<float>(0f, 5f), true);
            LethalHorizonSec = Bind(s, "Lethal horizon, s", 300f,
                "Time left to the death threshold under which a bleeding is life-threatening " +
                "(the bot calls for help). An opened artery or an internal bleed is " +
                "life-threatening whatever the time.",
                new AcceptableValueRange<float>(10f, 3600f), true);
            ProneHorizonSec = Bind(s, "Prone horizon, s", 60f,
                "Time left under which there is no running for cover: the bot treats the " +
                "wound lying where it is.",
                new AcceptableValueRange<float>(0f, 600f), true);
            StimHorizonSec = Bind(s, "Stimulant horizon, s", 90f,
                "Time left under which a hemostatic stimulant is injected before anything " +
                "else. Above it the stimulant is saved and the tourniquet goes first.",
                new AcceptableValueRange<float>(0f, 600f), true);
            FightBackDistanceM = Bind(s, "Fight back distance, m", 10f,
                "An enemy in sight closer than this is not something to hide from or lie " +
                "down in front of: the bot fights it with its ordinary AI, unless it is " +
                "inside the prone horizon and has to treat the wound or die.",
                new AcceptableValueRange<float>(0f, 50f), true);
            CoverSearchRadiusM = Bind(s, "Cover search radius, m", 50f,
                "How far a wounded bot will look for cover.",
                new AcceptableValueRange<float>(5f, 150f), true);
            CoverMinThreatDistanceM = Bind(s, "Cover distance from threat, m", 15f,
                "Cover closer than this to the threat does not count.",
                new AcceptableValueRange<float>(0f, 50f), true);
            HealCancelDamage = Bind(s, "Treatment interrupted by, HP", 20f,
                "The game drops a bot's treatment at any hit at all and makes it wait. A bot " +
                "treating a wound under this layer is interrupted only by a hit at least " +
                "this heavy (the game's own threshold for a hit that scares a bot is 20).",
                new AcceptableValueRange<float>(0f, 200f), true);
            WindedCrouchSeverity = Bind(s, "Winded crouch severity", 0.3f,
                "Winded severity (0..1) from which the bot crouches and leaves the line of fire.",
                new AcceptableValueRange<float>(0f, 1f), true);
            WindedProneSeverity = Bind(s, "Winded prone severity", 0.7f,
                "Winded severity from which it goes to the ground when no cover is near.",
                new AcceptableValueRange<float>(0f, 1f), true);
            NearCoverRadiusM = Bind(s, "Near cover radius, m", 20f,
                "How far a bot that cannot sprint — winded or limping — looks for cover.",
                new AcceptableValueRange<float>(1f, 60f), true);
            WindedProneCoverBeyondM = Bind(s, "Winded prone if cover beyond, m", 8f,
                "Cover farther than this is too far for a heavily winded bot: it lies down.",
                new AcceptableValueRange<float>(0f, 60f), true);
            SuppressCoverRadiusM = Bind(s, "Under fire cover radius, m", 30f,
                "How far a bot shot at from nowhere looks for cover.",
                new AcceptableValueRange<float>(1f, 100f), true);
            SuppressRepeatSec = Bind(s, "Suppression repeat, s", 10f,
                "Shortest pause between two bursts of suppressive fire.",
                new AcceptableValueRange<float>(1f, 60f), true);
            SuppressQuietSec = Bind(s, "Under fire quiet, s", 5f,
                "Seconds without being shot at after which the bot goes back to its business.",
                new AcceptableValueRange<float>(0f, 60f), true);
            SuppressMinMagazine = Bind(s, "Suppression min magazine", 0.33f,
                "Share of the magazine a bot must have left to spend it on suppression.",
                new AcceptableValueRange<float>(0f, 1f), true);
            ExfilReachM = Bind(s, "Exfil reach, m", 2f,
                "How close to an exit point counts as there.",
                new AcceptableValueRange<float>(0.5f, 10f), true);
            ExfilFightDistanceM = Bind(s, "Exfil fight distance, m", 50f,
                "On the way out a bot stops to shoot at an enemy it sees closer than this.",
                new AcceptableValueRange<float>(0f, 200f), true);
            ExfilFightSec = Bind(s, "Exfil fight, s", 4f,
                "How long it stands and shoots before running on.",
                new AcceptableValueRange<float>(0f, 30f), true);
            WalkSpeedMps = Bind(s, "Walking speed, m per s", 1.5f,
                "Used to judge whether an exit is reachable before bleeding out, on legs " +
                "that cannot sprint.",
                new AcceptableValueRange<float>(0.3f, 4f), true);
            SprintSpeedMps = Bind(s, "Sprinting speed, m per s", 5.5f,
                "The same on legs that can.",
                new AcceptableValueRange<float>(1f, 10f), true);
            TiredOfThisDistanceM = Bind(s, "Tired of this distance, m", 10f,
                "How close an enemy must be for the grenade (the game's own self-detonation " +
                "distance).",
                new AcceptableValueRange<float>(1f, 50f), true);
            DazedSec = Bind(s, "Dazed, s", 3f,
                "How long the disorientation lasts.",
                new AcceptableValueRange<float>(0f, 15f), true);
            DazedAimRadiusM = Bind(s, "Dazed aim circle, m", 1f,
                "Radius of the circle around the shooter's torso the mag-dump anchor is " +
                "drawn on.",
                new AcceptableValueRange<float>(0f, 5f), true);
            DazedSprayM = Bind(s, "Dazed spray, m", 0.5f,
                "Scatter of the mag-dump around its anchor — the panic fan.",
                new AcceptableValueRange<float>(0f, 3f), true);
            DazedRetreatM = Bind(s, "Dazed retreat, m", 6f,
                "How far away from the shooter the dazed bot tries to fall back.",
                new AcceptableValueRange<float>(0f, 20f), true);

            // fear: no published curve exists for any of this; the numbers are the shape
            // of a minute of contact, chosen so the thresholds below are crossed by what
            // should cross them (see docs/MODEL.md, "Wounded bot behaviour")
            FearDecaySec = Bind(s, "Fear fade, s", 40f,
                "Time constant of the fade: after this long without anything new, fear is " +
                "down to about a third.",
                new AcceptableValueRange<float>(1f, 600f), true);
            FearPerHit = Bind(s, "Fear per hit", 0.25f,
                "Fear a hit on the bot adds.",
                new AcceptableValueRange<float>(0f, 1f), true);
            FearPerNearMiss = Bind(s, "Fear per near miss", 0.05f,
                "Fear a bullet past the bot adds.",
                new AcceptableValueRange<float>(0f, 1f), true);
            FearPerFallen = Bind(s, "Fear per fallen comrade", 0.3f,
                "Fear a comrade killed adds.",
                new AcceptableValueRange<float>(0f, 1f), true);
            FearPerTier = Bind(s, "Fear per blood-loss stage", 0.15f,
                "Floor under fear per blood-loss stage: a body losing its blood does not calm down.",
                new AcceptableValueRange<float>(0f, 1f), true);
            FearOutnumbered = Bind(s, "Fear when outnumbered", 0.5f,
                "Floor under fear while the enemies the group has seen recently outnumber " +
                "its living members.",
                new AcceptableValueRange<float>(0f, 1f), true);
            FearTemperPmc = Bind(s, "Temper: PMC", 1f,
                "Multiplier on what raises a PMC's fear.",
                new AcceptableValueRange<float>(0f, 5f), true);
            FearTemperScav = Bind(s, "Temper: Scav", 1.3f,
                "Multiplier on what raises a scav's fear — a bandit with a shotgun is not a " +
                "contractor.",
                new AcceptableValueRange<float>(0f, 5f), true);
            FearTemperTimid = Bind(s, "Temper: timid personality", 1.5f,
                "Under SAIN: a further multiplier for its timid personalities (Rat, Timmy, Coward).",
                new AcceptableValueRange<float>(0f, 5f), true);
            FearTemperBold = Bind(s, "Temper: bold personality", 0.6f,
                "Under SAIN: the same for its bold ones (GigaChad, Chad, Wreckless).",
                new AcceptableValueRange<float>(0f, 5f), true);
            FearCautious = Bind(s, "Fear: caution", 0.4f,
                "From this fear a bot in a fight holds from cover instead of going after an " +
                "enemy it cannot see.",
                new AcceptableValueRange<float>(0f, 1f), true);
            FearWithdraw = Bind(s, "Fear: withdraw", 0.7f,
                "From this fear it falls back; it stays back until fear drops under caution.",
                new AcceptableValueRange<float>(0f, 1f), true);
            FearPanic = Bind(s, "Fear: panic", 0.9f,
                "From this fear it goes flat for the panic time.",
                new AcceptableValueRange<float>(0f, 1f), true);
            PanicSec = Bind(s, "Panic, s", 3f,
                "How long a panic keeps it flat.",
                new AcceptableValueRange<float>(0f, 30f), true);
            PanicCooldownSec = Bind(s, "Panic cooldown, s", 30f,
                "Shortest time between two panics.",
                new AcceptableValueRange<float>(0f, 300f), true);
            WithdrawDistanceM = Bind(s, "Withdraw distance, m", 25f,
                "Cover closer than this to the nearest enemy does not count when falling back.",
                new AcceptableValueRange<float>(0f, 100f), true);
            EnemySeenRecentSec = Bind(s, "Enemy seen recently, s", 10f,
                "An enemy seen within this long counts when sizing up the odds.",
                new AcceptableValueRange<float>(0f, 120f), true);
            SniperCrawlAfterSec = Bind(s, "Unseen sniper crawl after, s", 4f,
                "How long the bot lies still before it starts crawling to cover.",
                new AcceptableValueRange<float>(0f, 30f), true);
            FallenRadiusM = Bind(s, "Fallen comrade radius, m", 15f,
                "A comrade killed within this distance is one to get away from.",
                new AcceptableValueRange<float>(0f, 100f), true);
            FallenRecentSec = Bind(s, "Fallen comrade recent, s", 10f,
                "For this long after he fell.",
                new AcceptableValueRange<float>(0f, 120f), true);
            MedicRadiusM = Bind(s, "Medic radius, m", 40f,
                "How far a bot goes to treat a comrade.",
                new AcceptableValueRange<float>(1f, 200f), true);
            MedicEnemyClearM = Bind(s, "Medic enemy clearance, m", 30f,
                "No treating a comrade with an enemy in sight closer than this to either of them.",
                new AcceptableValueRange<float>(0f, 200f), true);
            MedicReachM = Bind(s, "Medic reach, m", 1.5f,
                "How close the medic has to be to work on the comrade.",
                new AcceptableValueRange<float>(0.5f, 5f), true);
            MedicGiveUpSec = Bind(s, "Medic gives up after, s", 45f,
                "A medic that has not reached and treated its comrade in this long gives up " +
                "the job (the path was blocked, the comrade moved off).",
                new AcceptableValueRange<float>(5f, 300f), true);
            BluntReflexSeverity = Bind(s, "Blunt reflex severity", 0.5f,
                "Position of a blocked hit in the BABT band (0 = BC1, 1 = BC2) from which it " +
                "makes the bot duck.",
                new AcceptableValueRange<float>(0f, 1f), true);
            BluntReflexSec = Bind(s, "Blunt reflex, s", 5f,
                "How long that duck lasts.",
                new AcceptableValueRange<float>(0f, 60f), true);
            HelpRequestSec = Bind(s, "Cover fire request, s", 15f,
                "A wounded bot in cover or on the ground asks its group to put fire on the " +
                "enemy, no more often than this (the game's own request: a comrade answers " +
                "with suppressive fire).",
                new AcceptableValueRange<float>(1f, 120f), true);
        }

        /// <summary>
        /// Armor material profiles: (durability wear multiplier on BLOCK, on PENETRATION,
        /// BABT energy spread diameter in cm).
        /// Physics: steel does not deform — the whole plate plus the carrier's soft panel
        /// spreads the energy, stopped bullets cause almost no wear ("gong"); ceramic
        /// crumbles in cones from every hit; aramid is plastic — the backface deformation
        /// is deep and localized.
        /// </summary>
        private static void BindMaterialProfiles(string section)
        {
            var defaults = new Dictionary<EArmorMaterial, (float Block, float Pen, float Spread, string Note)>
            {
                [EArmorMaterial.ArmoredSteel] = (0.05f, 1f, 10f, "gong: no wear without penetration"),
                [EArmorMaterial.Titan] = (0.30f, 1f, 7f, "elastic-plastic"),
                [EArmorMaterial.Aluminium] = (0.50f, 1f, 6f, "soft metal"),
                [EArmorMaterial.Combined] = (0.90f, 1f, 5f, "ceramic + backing"),
                [EArmorMaterial.Ceramic] = (1.50f, 1f, 5.5f, "crumbles from any hit"),
                [EArmorMaterial.UHMWPE] = (0.60f, 1f, 4.5f, "UHMWPE: elastic, localized heating"),
                [EArmorMaterial.Aramid] = (1.00f, 1f, 2.5f, "soft pack: deep localized deformation"),
                [EArmorMaterial.Glass] = (1.80f, 1f, 3f, "cracks"),
            };

            // the through-thickness crush of a woven pack: an engineering estimate of a
            // transverse compression curve (initial modulus, crush plateau, densification
            // strain), to be replaced by a measured one. Hard materials are no pad.
            var padDefaults = new Dictionary<EArmorMaterial, (float E, float Plateau, float Strain)>
            {
                [EArmorMaterial.Aramid] = (5f, 2f, 0.5f),
                [EArmorMaterial.UHMWPE] = (8f, 3f, 0.4f),
            };

            foreach (var kv in defaults)
            {
                padDefaults.TryGetValue(kv.Key, out var pad);
                Materials[kv.Key] = new MaterialProfile
                {
                    DuraBlockMult = Bind(section, $"{kv.Key} durability mult on block",
                        kv.Value.Block,
                        $"Durability wear multiplier on a NON-penetrating hit ({kv.Value.Note}). 1 = vanilla.",
                        new AcceptableValueRange<float>(0f, 3f), true),
                    DuraPenMult = Bind(section, $"{kv.Key} durability mult on pen",
                        kv.Value.Pen, "Durability wear multiplier on penetration. 1 = vanilla.",
                        new AcceptableValueRange<float>(0f, 3f), true),
                    SpreadCm = Bind(section, $"{kv.Key} BABT spread, cm",
                        kv.Value.Spread,
                        "Effective behind-armor energy distribution diameter (D in the Sturdivan formula).",
                        new AcceptableValueRange<float>(1f, 20f), true),
                    PadModulusMPa = Bind(section, $"{kv.Key} pad modulus, MPa", pad.E,
                        "Through-thickness elastic modulus of a soft panel of this material " +
                        "acting as the pad behind a plate (Extended BABT). 0 = not a pad.",
                        new AcceptableValueRange<float>(0f, 200f), true),
                    PadPlateauMPa = Bind(section, $"{kv.Key} pad plateau stress, MPa", pad.Plateau,
                        "Crush plateau stress of that pad: the body sees no more than this over " +
                        "the contact footprint until the pad densifies.",
                        new AcceptableValueRange<float>(0f, 100f), true),
                    PadDensificationStrain = Bind(section, $"{kv.Key} pad densification strain",
                        pad.Strain,
                        "Compression fraction at which that pad is crushed solid and the load " +
                        "passes straight through.",
                        new AcceptableValueRange<float>(0.05f, 0.95f), true),
                };
            }
        }

        /// <summary>
        /// Everything the user moved away from its default, one line, for the journal
        /// header. Reading a bug report without knowing the settings behind it wastes a
        /// round trip on every side.
        /// </summary>
        public static string ChangedSettings()
        {
            if (_cfg == null)
            {
                return "unavailable";
            }

            var changed = new List<string>();
            foreach (var key in _cfg.Keys)
            {
                if (Retired.Contains(key))
                {
                    continue; // migration material, not a setting — see Retired
                }

                var entry = _cfg[key];
                if (entry != null && !Equals(entry.BoxedValue, entry.DefaultValue))
                {
                    changed.Add($"{key.Key}={entry.BoxedValue}");
                }
            }

            return changed.Count == 0 ? "all default" : string.Join(", ", changed);
        }

        /// <summary>
        /// BepInEx: the value saved in the cfg always wins over a new default from code.
        /// Migration updates a setting to the new default ONLY if the user never changed
        /// it (current value == old default). Custom values are left alone.
        /// </summary>
        private static void MigrateDefaults()
        {
            if (ConfigVersion.Value >= CurrentConfigVersion)
            {
                return;
            }

            // v2 (2026-07-29): modules enabled by default + medical bleed-rate anchors
            if (ConfigVersion.Value < 2)
            {
                Migrate(BallisticsEnabled, false, true);
                Migrate(BloodEnabled, false, true);
                Migrate(BleedHeavyTorso, 9f, 16f);
                Migrate(BleedHeavyLeg, 13f, 16f);
                Migrate(BleedHeavyArm, 7f, 8f);
                Migrate(StomachDestroyedBleed, 35f, 80f);
            }

            // v3: "Damage scale" became one knob per side — carry the old value over
            if (ConfigVersion.Value < 3)
            {
                var legacy = LegacyDamageScale.Value;
                Migrate(DamageScalePlayer, 1f, legacy);
                Migrate(DamageScalePmc, 1f, legacy);
                Migrate(DamageScaleScav, 1f, legacy);
            }

            // v4: the four ": Player" knobs moved from "3. Blood & trauma" into
            // "7. Player Survivability". Moving a key between sections loses its saved
            // value, so what the player had under the old section is carried across.
            if (ConfigVersion.Value < 4)
            {
                Migrate(DeathForPlayer, true, LegacyDeathForPlayer.Value);
                Migrate(InternalBleedPlayer, true, LegacyInternalBleedPlayer.Value);
                Migrate(BleedRatePlayer, 1f, LegacyBleedRatePlayer.Value);
                Migrate(FractureCollapsePlayer, true, LegacyFractureCollapsePlayer.Value);
            }

            // v5: "Damage scale: Player" followed them out of "2. Ballistics". Its own
            // block rather than folded into v4 — a cfg that already reached 4 would skip
            // the move and quietly reset the knob.
            //
            // Runs after v3, which seeds this same entry from the retired single "Damage
            // scale". No conflict: Migrate only writes over a value still sitting on the
            // old default, so whichever of the two had something to say keeps it.
            if (ConfigVersion.Value < 5)
            {
                Migrate(DamageScalePlayer, 1f, LegacyDamageScalePlayer.Value);
            }

            // v6: the on-screen readout grew from one label into a panel with a position,
            // so its settings became section "8. HUD". Only the visibility toggle existed
            // before the move and can carry a player's choice across; the rest are new.
            // Its own block for the same reason v5 was: a cfg already at 5 would skip a
            // move folded into an earlier one.
            if (ConfigVersion.Value < 6)
            {
                Migrate(HudVisible, true, LegacyBloodHudVisible.Value);
            }

            // v7: the HUD's time estimate is off by default. It is an affordance no
            // person has — a casualty cannot measure their own blood loss — so it stops
            // being something the mod hands out without being asked. Its own block, for
            // the same reason as v5: a config already at 6 would skip an addition folded
            // into an earlier one.
            if (ConfigVersion.Value < 7)
            {
                Migrate(HudEta, true, false);
            }

            // v8: the four bone chances are halved. They were set when the fracture roll
            // never fired and so were never seen doing anything; once it did, a limb hit
            // broke a bone far too readily. They are also the roll that stops a bullet in
            // the limb, so this loosens overpenetration by the same factor — one number
            // for one physical question, deliberately. Its own block, for the same reason
            // v5 was: a config already at 7 would skip an addition folded into an earlier
            // one.
            if (ConfigVersion.Value < 8)
            {
                Migrate(BoneChanceThigh, 0.35f, 0.175f);
                Migrate(BoneChanceCalf, 0.45f, 0.225f);
                Migrate(BoneChanceUpperArm, 0.35f, 0.175f);
                Migrate(BoneChanceForearm, 0.5f, 0.25f);
            }

            // v9 existed for one evening (winded bot blind 4 -> 1 s) and died with the
            // vanilla flash effect it tuned: the blind knob is gone, replaced by the
            // custom disorientation whose keys are new and need no migration. The
            // version number stays spent — a config stamped 9 must not replay anything.

            // v10: marker labels project through the viewport rather than the screen.
            // EFT's camera does not own the whole window, so WorldToScreenPoint answers
            // in the camera's pixel space and GUI wants the window's — the difference put
            // every label somewhere other than its marker. Written out rather than run
            // through Migrate because that helper needs IEquatable, which an enum is not.
            if (ConfigVersion.Value < 10 &&
                MarkerLabelProjection.Value == Overlay.LabelProjection.Screen)
            {
                MarkerLabelProjection.Value = Overlay.LabelProjection.Viewport;
            }

            // v11: the Br realignment took every armor class down about one (game class
            // = GOST class now), and the vanilla-fallback resistance estimate is
            // class * this — nudged so the same plate resists roughly what it did.
            if (ConfigVersion.Value < 11)
            {
                Migrate(ArmorResistPerClass, 10f, 12f);
            }

            // v23: "Limb hits can kill" became "Damage overflow". The old switch off meant
            // "arms and legs spill nothing, the stomach spills as in vanilla" — exactly
            // FullCustom with the two limb shares at zero and the stomach's left at its
            // vanilla default, so that is what it carries over to. On (the default) is
            // FullVanilla, which is already the new default. Written out because Migrate
            // needs IEquatable, which an enum is not (see v10).
            if (ConfigVersion.Value < 23 && !LegacyLimbHitsCanKill.Value &&
                OverflowMode.Value == DamageOverflowMode.FullVanilla)
            {
                OverflowMode.Value = DamageOverflowMode.FullCustom;
                OverflowArmsPct.Value = 0f;
                OverflowLegsPct.Value = 0f;
            }

            // v24: the flat "Vital multiplier: brain" became the brain zone's severity. A
            // value the player had changed carries over to the new key; the jaw and neck
            // multipliers have no successor (the face is ordinary tissue, the neck's
            // vessels are the bleeding model's) and are retired. Its own block, like v8.
            if (ConfigVersion.Value < 24 &&
                System.Math.Abs(LegacyVitalBrainMult.Value - 3.0f) > 1e-4f)
            {
                OrganKBrain.Value = LegacyVitalBrainMult.Value;
            }

            // v25: the winded disorientation of section 3 became the "Dazed" scenario of
            // "9. Bot behaviour", run by the bot's decision layer instead of a ticker of
            // its own. The four numbers carry across; the old switch does not — the
            // scenario is on with the module, as every other scenario is. Its own block.
            if (ConfigVersion.Value < 25)
            {
                Migrate(DazedSec, 3f, LegacyWindedDisorientSec.Value);
                Migrate(DazedAimRadiusM, 1f, LegacyDisorientAimRadiusM.Value);
                Migrate(DazedSprayM, 0.5f, LegacyDisorientSprayM.Value);
                Migrate(DazedRetreatM, 6f, LegacyDisorientRetreatM.Value);
            }

            // v26: the circulation model (docs/MODEL.md, Blood and trauma → Circulation).
            // The vessel and organ rates are re-anchored on measurements; a rate the player
            // had changed stays theirs. The cardiac-output cap became the output at rest,
            // the BABT body mass the one body mass of section 3, the femoral rate a resting
            // flow times the open vessel gain — a value the player had moved carries
            // across. The blood volume is derived now and carries nothing.
            if (ConfigVersion.Value < 26)
            {
                Migrate(OrganBleedMlSec, 80f, 3f);
                Migrate(StomachDestroyedBleed, 80f, 40f);
                Migrate(CardiacOutputMlSec, 85f, LegacyCardiacOutputCap.Value);
                Migrate(BodyMassKg, 85.5f, LegacyBabtBodyMassKg.Value == 80f
                    ? BodyMassKg.Value
                    : LegacyBabtBodyMassKg.Value);
                if (LegacyFemoralBleedMlSec.Value != 75f && OpenVesselFlowGain.Value > 0f)
                {
                    Migrate(FemoralRestingFlowMlSec, 6.67f,
                        LegacyFemoralBleedMlSec.Value / OpenVesselFlowGain.Value);
                }
            }

            // v27: the HUD writes the volume in litres to the hundredth, as the Health tab
            // does; millilitres were the default and stay a choice.
            if (ConfigVersion.Value < 27 && HudUnits != null && HudUnits.Value == BloodUnits.Milliliters)
            {
                HudUnits.Value = BloodUnits.Liters;
            }

            // v28: the mod writes no logs by default; the event journal is switched on to
            // reproduce a problem. A journal left at its old default goes off.
            if (ConfigVersion.Value < 28)
            {
                Migrate(OverlayLogHits, true, false);
            }

            // v29: the damage lag and the corpse health tab are on by default. A switch left at
            // its old default goes on.
            if (ConfigVersion.Value < 29)
            {
                Migrate(DamageLagPmc, false, true);
                Migrate(DamageLagScav, false, true);
                Migrate(DamageLagPlayer, false, true);
                Migrate(CorpseHealthTab, false, true);
            }

            ConfigVersion.Value = CurrentConfigVersion;
            Plugin.Verbose($"[PLATE] Config migrated to v{CurrentConfigVersion}");
        }

        private static void Migrate<T>(ConfigEntry<T> entry, T oldDefault, T newDefault)
            where T : System.IEquatable<T>
        {
            if (entry != null && entry.Value.Equals(oldDefault))
            {
                entry.Value = newDefault;
            }
        }
    }
}
