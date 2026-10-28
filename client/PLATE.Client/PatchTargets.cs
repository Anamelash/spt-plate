using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace PLATE.Client
{
    /// <summary>
    /// Single registry of all patch targets: the names the game ships change between SPT
    /// versions, so they are fixed in one place. Every target resolves lazily and is
    /// logged by the startup self-test: name drift is visible right when the game
    /// loads, not on the first shot.
    ///
    /// SPT 4.1 deobfuscated the client — the GClass/method_N names of 4.0 are gone and
    /// every target below is a real one. That makes the names readable but no more
    /// stable: they are still whatever SPT's prepatcher decided this release, which is
    /// exactly why they live here and not inline at the patch sites.
    /// </summary>
    public static class PatchTargets
    {
        // --- Ballistics ---
        public static Type BallisticsCalculator => FindType("EFT.Ballistics.BallisticsCalculator");
        public static Type Shot => FindType("EFT.Ballistics.Shot");
        public static Type BodyPartCollider => FindType("BodyPartCollider");

        /// <summary>The ballistic tick: every projectile in flight moved, every hit handled.
        /// Timed by the perf trace, nothing else.</summary>
        public static MethodBase BallisticsCalculator_ManualUpdate => Method(BallisticsCalculator, "ManualUpdate");

        /// <summary>Everything shootable in a scene that is not a person: walls, doors,
        /// sheet metal, glass. BodyPartCollider derives from it and overrides both of
        /// the virtuals below, so a patch here never reaches a body.</summary>
        public static Type BallisticCollider => FindType("EFT.Ballistics.BallisticCollider");
        public static Type ArmorComponent => FindType("EFT.InventoryLogic.ArmorComponent");
        public static Type ArmoredEquipment => FindType("EFT.InventoryLogic.ArmoredEquipment");
        public static Type ArmoredEquipmentTemplate =>
            FindType("EFT.InventoryLogic.ArmoredEquipmentTemplate");
        public static Type ArmorResistanceData => FindType("ArmorResistanceData");
        public static Type DamageInfo => FindType("EFT.Ballistics.DamageInfo");
        public static Type Ammo => FindType("EFT.InventoryLogic.Ammo");
        public static Type Player => FindType("EFT.Player");

        /// <summary>Body overpenetration: spawns a "child" bullet with damage × k
        /// (a deviated fragment — the child carries EBulletState.DeviationHit).</summary>
        public static MethodBase Bullet_Overpenetrate => Method(Shot, "CreateDeviatedFragment");
        /// <summary>Fragmentation inside the body.</summary>
        public static MethodBase Bullet_Fragment => Method(Shot, "CreateBulletFragments");
        /// <summary>The "should it fragment" roll.</summary>
        public static MethodBase Bullet_ShouldFragment => Method(Shot, "IsBulletFragmented");
        /// <summary>Damage/PenPower degradation from speed loss on a hit.</summary>
        public static MethodBase Bullet_DegradeOnHit => Method(Shot, "HandleCollision");
        /// <summary>Deterministic body overpenetration check.</summary>
        public static MethodBase BodyPart_IsPenetrated => Method(BodyPartCollider, "IsPenetrated");
        /// <summary>A bullet that bounced: the ricochet "child" (heavy armor and environment).</summary>
        public static MethodBase Bullet_Ricochet => Method(Shot, "CreateRicochetedFragment");

        /// <summary>
        /// Where every projectile in the game is born — the muzzle, an overpenetration,
        /// a ricochet, a fragment — and the only place before its trajectory table is
        /// built.
        ///
        /// Two separate things need exactly this moment. The table is formed inside from
        /// the `direction` and `speed` ARGUMENTS and then overwrites the projectile's
        /// position and velocity every tick, so anything the mod writes to a child
        /// afterwards is discarded on its first tick: the exit state of a barrier has to
        /// arrive here or not at all. And the shot object itself comes out of a pool of
        /// two hundred, carrying whatever the mod recorded against it in a previous life,
        /// which is where its per-projectile tables have to be cleared.
        ///
        /// The parameter NAMES are part of the contract (PatchIntegrityTests pins them):
        /// Harmony binds a prefix's arguments by name, so a rename in a future SPT would
        /// silently stop both fixes rather than fail loudly.
        /// </summary>
        public static MethodBase Bullet_Create => Method(Shot, "Create");
        /// <summary>The environment's penetration gate (threshold + roll in vanilla).</summary>
        public static MethodBase Obstacle_IsPenetrated => Method(BallisticCollider, "IsPenetrated");
        /// <summary>The environment's ricochet gate (one angle window for every surface
        /// in vanilla).</summary>
        public static MethodBase Obstacle_Deflects => Method(BallisticCollider, "Deflects");
        /// <summary>Armor penetration roll.</summary>
        public static MethodBase Armor_SetPenetrationStatus => Method(ArmorComponent, "SetPenetrationStatus");
        /// <summary>Armor damage cut + blunt (behind-armor trauma hook).</summary>
        public static MethodBase Armor_ApplyDamage => Method(ArmorComponent, "ApplyDamage");
        /// <summary>Penetration chance curve.</summary>
        public static MethodBase Armor_GetPenetrationChance => Method(ArmorResistanceData, "GetPenetrationChance");

        /// <summary>
        /// Base constructor for every armour item. EFT only creates Armor and Repairable
        /// components when armorClass is greater than zero, although class zero is a real
        /// anti-fragment rung in PLATE.
        /// </summary>
        public static MethodBase ArmoredEquipment_Ctor =>
            ArmoredEquipment == null || ArmoredEquipmentTemplate == null
                ? null
                : AccessTools.Constructor(ArmoredEquipment,
                    new[] { typeof(string), ArmoredEquipmentTemplate });

        /// <summary>DamageInfo constructor from a bullet — the energy-transfer hook for the body part.</summary>
        public static MethodBase DamageInfo_CtorFromShot =>
            DamageInfo == null || Shot == null
                ? null
                : AccessTools.Constructor(DamageInfo,
                    new[] { FindType("EFT.EDamageType"), Shot });

        /// <summary>
        /// Boundary after every matching armor component has restored/mitigated the
        /// residual wound and before ApplyShot performs absorbed-damage accounting.
        /// </summary>
        public static MethodBase Player_ProceedDamageThroughArmor =>
            Player == null || DamageInfo == null
                ? null
                : AccessTools.Method(Player, "ProceedDamageThroughArmor", new[]
                {
                    DamageInfo.MakeByRefType(),
                    FindType("EBodyPartColliderType"),
                    FindType("EArmorPlateCollider"),
                    typeof(bool),
                });

        /// <summary>
        /// The single authoritative health delivery after absorbed-damage accounting.
        /// BABT adds its body-coupled injury to the value argument in a prefix here.
        /// </summary>
        public static MethodBase Player_ApplyDamageInfo =>
            Player == null || DamageInfo == null
                ? null
                : AccessTools.Method(Player, "ApplyDamageInfo", new[]
                {
                    DamageInfo,
                    FindType("EBodyPart"),
                    FindType("EBodyPartColliderType"),
                    typeof(float),
                });

        /// <summary>
        /// Synchronous owner of the armor traversal and final health delivery. Its
        /// finalizer retires a constructor token even when ApplyShot exits by exception.
        /// </summary>
        public static MethodBase Player_ApplyShot => Player == null || DamageInfo == null
            ? null
            : Player.GetMethods(AccessTools.all | BindingFlags.DeclaredOnly)
                .FirstOrDefault(m =>
                {
                    if (m.Name != "ApplyShot") return false;
                    var p = m.GetParameters();
                    return p.Length == 5 && p[0].ParameterType == DamageInfo &&
                           p[1].ParameterType == FindType("EBodyPart") &&
                           p[2].ParameterType == FindType("EBodyPartColliderType") &&
                           p[3].ParameterType == FindType("EArmorPlateCollider");
                });

        // --- Grenades ---
        /// <summary>Static explosion helper: gathers targets with a sphere and creates fragments.</summary>
        public static Type GrenadeExplosionHelper => FindType("EFT.ExplosionSharedMethods");

        /// <summary>Explosion: MaxExplosionDistance is a hard cap on fragment spread (transpiler).
        /// Blast/concussion are computed in a separate method with its own radius read — left alone.</summary>
        public static MethodBase Grenade_Explosion => Method(GrenadeExplosionHelper, "Explosion");

        // --- Debug field tools (ghost mode, speed) ---
        public static Type BotsGroup => FindType("BotsGroup");
        public static Type BotHearingSensor => FindType("BotHearingSensor");
        public static Type MovementContext => FindType("EFT.MovementContext");

        /// <summary>The one funnel through which anyone becomes a bot group's enemy.</summary>
        public static MethodBase Bots_AddEnemy => Method(BotsGroup, "AddEnemy");
        /// <summary>Each bot's ear; vanilla's own mute flag is read-only, so this is
        /// where a ghosted player's sounds are dropped.</summary>
        public static MethodBase Bots_HearSound => Method(BotHearingSensor, "OnSoundPlayed");
        /// <summary>Where displacement is actually handed to the CharacterController.
        /// Virtual but overridden nowhere, so the base implementation is the one that
        /// runs (ClientPlayerMovementContext overrides only ApplyMotion above it).</summary>
        public static MethodBase Player_DirectApplyMotion => Method(MovementContext, "DirectApplyMotion");

        // --- Bot behaviour (BOT-SELF-PRESERVATION) ---
        public static Type StandartBotBrain => FindType("StandartBotBrain");
        public static Type BotFirstAid => FindType("BotFirstAid");
        public static Type BotStimulators => FindType("BotStimulators");
        public static Type BotAbstractMeds => FindType("BotAbstractMeds");
        public static Type BotLay => FindType("BotLay");

        /// <summary>The brain built for a bot: the layers exist, the agent has registered
        /// them — where ours is added.</summary>
        public static MethodBase BotBrain_Activate => Method(StandartBotBrain, "Activate");
        /// <summary>First aid picks its item (the game keeps medkits only).</summary>
        public static MethodBase BotFirstAid_RefreshMeds => Method(BotFirstAid, "RefreshMeds");
        /// <summary>First aid picks the part, by what the picked item can treat.</summary>
        public static MethodBase BotFirstAid_FindDamagedPart => Method(BotFirstAid, "FindDamagedPart");
        /// <summary>The stimulant picked: the first one found, whatever it does.</summary>
        public static MethodBase BotStimulators_FindMeds => Method(BotStimulators, "FindMeds");
        /// <summary>Any hit drops a bot's treatment and makes it wait.</summary>
        public static MethodBase BotMeds_OnBeingHit => Method(BotAbstractMeds, "OnBeingHitAction");
        /// <summary>The one funnel every standing-up goes through.</summary>
        public static MethodBase BotLay_GetUp => Method(BotLay, "GetUp");

        /// <summary>
        /// Whether the body has room to stand at a pose height — what the prone setter asks
        /// before letting a player up, and what the game answers "no" to while they use
        /// meds lying down. Paralysis answers it the same way.
        /// </summary>
        public static MethodBase Movement_CanStandAt =>
            MovementContext == null ? null : AccessTools.Method(MovementContext, "CanStandAt", new[] { typeof(float) });

        /// <summary>
        /// Whether the body may go prone here: the prone setter refuses a bot (and the
        /// state machine a player) when it says no — sprint disabled, healing, a slope, a
        /// wall within a body's length. A paralysed body falls wherever it stands.
        /// </summary>
        public static MethodBase Movement_CanProne =>
            MovementContext == null ? null : AccessTools.PropertyGetter(MovementContext, "CanProne");

        // --- Health ---
        public static Type ActiveHealthController => FindType("EFT.HealthSystem.ActiveHealthController");
        public static Type EffectBase => FindType("EFT.HealthSystem.ActiveHealthController+Effect");
        public static Type BleedingBase => FindType("EFT.HealthSystem.ActiveHealthController+Bleeding");
        public static Type LightBleeding => FindType("EFT.HealthSystem.ActiveHealthController+LightBleeding");
        public static Type HeavyBleeding => FindType("EFT.HealthSystem.ActiveHealthController+HeavyBleeding");
        public static Type WoundEffect => FindType("EFT.HealthSystem.ActiveHealthController+Wound");
        public static Type TremorEffect => FindType("EFT.HealthSystem.ActiveHealthController+Tremor");
        public static Type TunnelVisionEffect => FindType("EFT.HealthSystem.ActiveHealthController+TunnelVision");
        public static Type LowEdgeHealthEffect => FindType("EFT.HealthSystem.ActiveHealthController+LowEdgeHealth");
        public static Type PainEffect => FindType("EFT.HealthSystem.ActiveHealthController+Pain");
        public static Type FractureEffect => FindType("EFT.HealthSystem.ActiveHealthController+Fracture");

        /// <summary>Finds an active effect by type and body part (generic, declared on the BaseHealthController base).
        /// Cached — called from runtime polling (fractures, once per second per bot).</summary>
        public static MethodInfo Health_FindActiveEffect =>
            _healthFindActiveEffect ??= ActiveHealthController == null
                ? null
                : AccessTools.Method(ActiveHealthController, "FindActiveEffect");

        private static MethodInfo _healthFindActiveEffect;

        /// <summary>LowEdgeHealth tick (self-removal by total HP — muted while the blood system holds it).</summary>
        public static MethodBase LowEdge_RegularUpdate => Method(LowEdgeHealthEffect, "RegularUpdate");

        /// <summary>Removal of any effect (push signal: a splint removed Fracture etc.).</summary>
        public static MethodBase EffectBase_Removed => Method(EffectBase, "Removed");

        /// <summary>Surgery: restores a destroyed part (push signal for cripple removal).</summary>
        public static MethodBase Health_RestoreBodyPart => Method(ActiveHealthController, "RestoreBodyPart");
        public static MethodBase Health_FullRestoreBodyPart => Method(ActiveHealthController, "FullRestoreBodyPart");

        /// <summary>Generic effect-adding method (protected effects go through MakeGenericMethod).</summary>
        public static MethodInfo Health_AddEffect =>
            ActiveHealthController == null ? null : AccessTools.Method(ActiveHealthController, "AddEffect");

        /// <summary>Medicine application (the transfusion item hook).</summary>
        public static MethodBase Health_DoMedEffect => Method(ActiveHealthController, "DoMedEffect");

        /// <summary>Med applicability gate (inherited from the BaseHealthController generic base).
        /// Patched so the blood bag (MedKit class) is applicable without lost HP.</summary>
        public static MethodBase Health_CanApplyItem => Method(ActiveHealthController, "CanApplyItem");

        /// <summary>Out-of-raid health controller (stash/character menu) — has ITS OWN
        /// ApplyItem override, a base-class patch does not catch it.</summary>
        public static Type OutOfRaidHealthController => FindType("EFT.HealthSystem.OfflineHealthController");

        /// <summary>Item application by the LOCAL player (all UI paths: inventory,
        /// hotbar, dragging onto the health bar). DoMedEffect is called only by observed
        /// controllers (bots), so the local player needs these hooks.
        ///
        /// ApplyItem is declared abstract on the generic base the health controllers
        /// derive from, and ActiveHealthController itself is abstract too: neither has
        /// a body, so neither can be patched. The bodies live in the concrete
        /// subclasses (in-raid own/observed controllers, out-of-raid controller), and
        /// those are what gets patched here — found by walking the type tree rather
        /// than by hardcoding remapped class names.</summary>
        public static List<MethodBase> Health_ApplyItemOverloads
        {
            get
            {
                var list = new List<MethodBase>();
                foreach (var type in ConcreteHealthControllers())
                {
                    list.AddRange(type
                        .GetMethods(AccessTools.all | BindingFlags.DeclaredOnly)
                        .Where(m => m.Name == "ApplyItem" && !m.IsAbstract)
                        .Cast<MethodBase>());
                }

                return list.Distinct().ToList();
            }
        }

        /// <summary>
        /// Every instantiable health controller: the subclasses of the abstract in-raid
        /// controller plus the out-of-raid one. Scanned once — the results are cached by
        /// the callers via the resolved target list.
        /// </summary>
        private static IEnumerable<Type> ConcreteHealthControllers()
        {
            var baseType = ActiveHealthController;
            if (baseType != null)
            {
                Type[] types;
                try
                {
                    types = baseType.Assembly.GetTypes();
                }
                catch (ReflectionTypeLoadException ex)
                {
                    types = ex.Types.Where(t => t != null).ToArray();
                }

                foreach (var t in types)
                {
                    if (t != null && !t.IsAbstract && baseType.IsAssignableFrom(t))
                    {
                        yield return t;
                    }
                }
            }

            if (OutOfRaidHealthController != null && !OutOfRaidHealthController.IsAbstract)
            {
                yield return OutOfRaidHealthController;
            }
        }

        // --- UI (blood bar on the Health tab) ---
        public static Type HealthParametersPanel => FindType("EFT.UI.Health.HealthParametersPanel");
        public static MethodBase HealthPanel_Show => Method(HealthParametersPanel, "Show");

        // --- UI (corpse health tab, ledger on the Health tab) ---

        /// <summary>The right third of the search screen when the loot is a body: the
        /// "LOOT" header, the dead man's equipment and his containers.</summary>
        public static Type ComplexStashPanel => FindType("EFT.UI.DragAndDrop.ComplexStashPanel");

        /// <summary>The health widget of the Health tab and of the after-raid screen:
        /// silhouette, HP, effects, and hit icons when it is given a damage history.</summary>
        public static Type HealthScreenPanel => FindType("EFT.UI.Health.InventoryScreenHealthPanel");
        public static Type DamagePanel => FindType("EFT.UI.Health.DamagePanel");
        public static Type DamageIcon => FindType("EFT.UI.Health.DamageIcon");

        /// <summary>A body is being searched (the corpse tab is built here).</summary>
        public static MethodBase ComplexStashPanel_Show => Method(ComplexStashPanel, "Show");
        /// <summary>The search screen closes (the corpse tab is torn down here).</summary>
        public static MethodBase ComplexStashPanel_Close => Method(ComplexStashPanel, "Close");

        /// <summary>The after-raid list of the player's kills.</summary>
        public static Type SessionResultKillList => FindType("EFT.UI.SessionEnd.SessionResultKillList");

        /// <summary>One row of that list.</summary>
        public static Type KillListVictim => FindType("EFT.UI.SessionEnd.KillListVictim");

        /// <summary>
        /// The kill list fills its rows (the dead bodies' health is offered here). The screen
        /// has two Show methods; this is the one taking the victims and the dog tags — the
        /// other only unpacks its controller into it.
        /// </summary>
        public static MethodBase KillList_Show
        {
            get
            {
                var type = SessionResultKillList;
                if (type == null)
                {
                    return null;
                }

                foreach (var m in AccessTools.GetDeclaredMethods(type))
                {
                    var p = m.GetParameters();
                    if (m.Name == "Show" && p.Length == 2 &&
                        p[1].ParameterType == FindType("EFT.InventoryLogic.DogtagComponent")?.MakeArrayType())
                    {
                        return m;
                    }
                }

                return null;
            }
        }

        /// <summary>
        /// One row is bound to its victim; the row learns whose it is here. The parameter
        /// NAME `victim` is part of the contract (PatchIntegrityTests pins it).
        /// </summary>
        public static MethodBase KillListVictim_Show => Method(KillListVictim, "Show");

        /// <summary>
        /// The game hands its item context a health controller; right after a raid the first
        /// one is the player's after-raid health (the player's card binds to it). The
        /// parameter NAME `healthController` is part of the contract.
        /// </summary>
        public static MethodBase ItemUiContext_Configure
        {
            get
            {
                // two overloads; the one that takes a health controller
                var type = FindType("EFT.UI.ItemUiContext");
                if (type == null)
                {
                    return null;
                }

                foreach (var m in AccessTools.GetDeclaredMethods(type))
                {
                    if (m.Name == "Configure" &&
                        m.GetParameters().Any(p => p.Name == "healthController"))
                    {
                        return m;
                    }
                }

                return null;
            }
        }

        /// <summary>
        /// The game's after-raid health controller, built from the profile form of health —
        /// the kill list builds a dead body's from its card the same way. Not a patch
        /// target; resolved so that a reshaped constructor is caught by the self-test.
        /// </summary>
        public static MethodBase OfflineHealth_Ctor =>
            AccessTools.Constructor(typeof(EFT.HealthSystem.OfflineHealthController),
                new[]
                {
                    typeof(EFT.Profile.HealthInfo),
                    typeof(EFT.InventoryLogic.InventoryController),
                    typeof(EFT.SkillManager),
                    typeof(bool),
                });

        /// <summary>
        /// The health widget is shown. In raid the game hands it no damage history, so
        /// the hit icons never appear; the ledger's history goes in here. The parameter
        /// NAME `damageHistory` is part of the contract (PatchIntegrityTests pins it).
        /// </summary>
        public static MethodBase HealthScreenPanel_Show => Method(HealthScreenPanel, "Show");

        /// <summary>One hit icon builds its tooltip; the ledger's numbers replace it.</summary>
        public static MethodBase DamageIcon_Show => Method(DamageIcon, "Show");

        /// <summary>Whether a part's hit panel hides itself: the game hides the hits of a
        /// part healed back to full.</summary>
        public static MethodBase DamagePanel_HealthIsAtMaximum =>
            DamagePanel == null ? null : AccessTools.PropertyGetter(DamagePanel, "HealthIsAtMaximum");

        /// <summary>Final body-part damage (the guaranteed-LightBleeding and overlay hook).</summary>
        public static MethodBase Health_ApplyDamage => Method(ActiveHealthController, "ApplyDamage");

        /// <summary>
        /// Every HP change of a body part goes through here, and inside ApplyDamage it is
        /// called twice for two different things: once for the part that was hit, and once
        /// per surviving part when a destroyed part spills its excess damage over the rest.
        /// That makes it the one place the survivability overrides can hold a floor under
        /// a part or drop the spill (see SurvivabilityPatches).
        /// </summary>
        public static MethodBase Health_ChangeHealth => Method(ActiveHealthController, "ChangeHealth");
        /// <summary>Bleeding tick (redirects HP damage into blood drain).</summary>
        public static MethodBase Bleeding_RegularUpdate => Method(BleedingBase, "RegularUpdate");
        public static MethodBase Health_DoBleed => AccessTools.Method(ActiveHealthController, "DoBleed", new[] { typeof(bool), FindType("EBodyPart") });
        public static MethodBase Health_Kill => Method(ActiveHealthController, "Kill");
        public static MethodBase Health_DestroyBodyPart => Method(ActiveHealthController, "DestroyBodyPart");

        /// <summary>A destroyed head or chest kills — called by the damage lag after it hands a parked change back.</summary>
        public static MethodBase Health_TryToKillAfterDestroyPart =>
            Method(ActiveHealthController, "TryToKillAfterDestroyPart");
        public static MethodBase Health_DoFracture => Method(ActiveHealthController, "DoFracture");

        /// <summary>The push a fresh corpse gets from the hit that killed it, read off
        /// LastDamageInfo; called from OnDead. Virtual, overridden nowhere.</summary>
        public static MethodBase Player_ApplyCorpseImpulse => Method(Player, "ApplyCorpseImpulse");

        // --- Self-test ---

        private static readonly Dictionary<string, Func<object>> All = new Dictionary<string, Func<object>>
        {
            { nameof(BallisticsCalculator), () => BallisticsCalculator },
            { nameof(BallisticsCalculator_ManualUpdate), () => BallisticsCalculator_ManualUpdate },
            { nameof(Shot), () => Shot },
            { nameof(BodyPartCollider), () => BodyPartCollider },
            { nameof(BallisticCollider), () => BallisticCollider },
            { nameof(ArmorComponent), () => ArmorComponent },
            { nameof(ArmoredEquipment), () => ArmoredEquipment },
            { nameof(ArmoredEquipmentTemplate), () => ArmoredEquipmentTemplate },
            { nameof(ArmorResistanceData), () => ArmorResistanceData },
            { nameof(DamageInfo), () => DamageInfo },
            { nameof(Ammo), () => Ammo },
            { nameof(Player), () => Player },
            { nameof(Bullet_Overpenetrate), () => Bullet_Overpenetrate },
            { nameof(Bullet_Fragment), () => Bullet_Fragment },
            { nameof(Bullet_ShouldFragment), () => Bullet_ShouldFragment },
            { nameof(Bullet_DegradeOnHit), () => Bullet_DegradeOnHit },
            { nameof(BodyPart_IsPenetrated), () => BodyPart_IsPenetrated },
            { nameof(Bullet_Ricochet), () => Bullet_Ricochet },
            { nameof(Bullet_Create), () => Bullet_Create },
            { nameof(Obstacle_IsPenetrated), () => Obstacle_IsPenetrated },
            { nameof(Obstacle_Deflects), () => Obstacle_Deflects },
            { nameof(Armor_SetPenetrationStatus), () => Armor_SetPenetrationStatus },
            { nameof(Armor_ApplyDamage), () => Armor_ApplyDamage },
            { nameof(Armor_GetPenetrationChance), () => Armor_GetPenetrationChance },
            { nameof(ArmoredEquipment_Ctor), () => ArmoredEquipment_Ctor },
            { nameof(DamageInfo_CtorFromShot), () => DamageInfo_CtorFromShot },
            { nameof(Player_ProceedDamageThroughArmor), () => Player_ProceedDamageThroughArmor },
            { nameof(Player_ApplyDamageInfo), () => Player_ApplyDamageInfo },
            { nameof(Player_ApplyShot), () => Player_ApplyShot },
            { nameof(ActiveHealthController), () => ActiveHealthController },
            { nameof(EffectBase), () => EffectBase },
            { nameof(BleedingBase), () => BleedingBase },
            { nameof(LightBleeding), () => LightBleeding },
            { nameof(HeavyBleeding), () => HeavyBleeding },
            { nameof(WoundEffect), () => WoundEffect },
            { nameof(TremorEffect), () => TremorEffect },
            { nameof(TunnelVisionEffect), () => TunnelVisionEffect },
            { nameof(LowEdgeHealthEffect), () => LowEdgeHealthEffect },
            { nameof(LowEdge_RegularUpdate), () => LowEdge_RegularUpdate },
            { nameof(PainEffect), () => PainEffect },
            { nameof(FractureEffect), () => FractureEffect },
            { nameof(Health_FindActiveEffect), () => Health_FindActiveEffect },
            { nameof(EffectBase_Removed), () => EffectBase_Removed },
            { nameof(Health_RestoreBodyPart), () => Health_RestoreBodyPart },
            { nameof(Health_FullRestoreBodyPart), () => Health_FullRestoreBodyPart },
            { nameof(Health_AddEffect), () => Health_AddEffect },
            { nameof(Health_DoMedEffect), () => Health_DoMedEffect },
            { nameof(HealthParametersPanel), () => HealthParametersPanel },
            { nameof(HealthPanel_Show), () => HealthPanel_Show },
            { nameof(ComplexStashPanel), () => ComplexStashPanel },
            { nameof(HealthScreenPanel), () => HealthScreenPanel },
            { nameof(DamagePanel), () => DamagePanel },
            { nameof(DamageIcon), () => DamageIcon },
            { nameof(ComplexStashPanel_Show), () => ComplexStashPanel_Show },
            { nameof(ComplexStashPanel_Close), () => ComplexStashPanel_Close },
            { nameof(SessionResultKillList), () => SessionResultKillList },
            { nameof(KillListVictim), () => KillListVictim },
            { nameof(KillList_Show), () => KillList_Show },
            { nameof(KillListVictim_Show), () => KillListVictim_Show },
            { nameof(OfflineHealth_Ctor), () => OfflineHealth_Ctor },
            { nameof(ItemUiContext_Configure), () => ItemUiContext_Configure },
            { nameof(HealthScreenPanel_Show), () => HealthScreenPanel_Show },
            { nameof(DamageIcon_Show), () => DamageIcon_Show },
            { nameof(DamagePanel_HealthIsAtMaximum), () => DamagePanel_HealthIsAtMaximum },
            { nameof(Health_ApplyDamage), () => Health_ApplyDamage },
            { nameof(Health_ChangeHealth), () => Health_ChangeHealth },
            { nameof(Bleeding_RegularUpdate), () => Bleeding_RegularUpdate },
            { nameof(Health_DoBleed), () => Health_DoBleed },
            { nameof(Health_Kill), () => Health_Kill },
            { nameof(Health_DestroyBodyPart), () => Health_DestroyBodyPart },
            { nameof(Health_TryToKillAfterDestroyPart), () => Health_TryToKillAfterDestroyPart },
            { nameof(Health_DoFracture), () => Health_DoFracture },
            { nameof(Player_ApplyCorpseImpulse), () => Player_ApplyCorpseImpulse },
            { nameof(GrenadeExplosionHelper), () => GrenadeExplosionHelper },
            { nameof(Grenade_Explosion), () => Grenade_Explosion },
            { nameof(BotsGroup), () => BotsGroup },
            { nameof(BotHearingSensor), () => BotHearingSensor },
            { nameof(MovementContext), () => MovementContext },
            { nameof(Bots_AddEnemy), () => Bots_AddEnemy },
            { nameof(Bots_HearSound), () => Bots_HearSound },
            { nameof(Player_DirectApplyMotion), () => Player_DirectApplyMotion },
            { nameof(Movement_CanStandAt), () => Movement_CanStandAt },
            { nameof(Movement_CanProne), () => Movement_CanProne },
            { nameof(BotBrain_Activate), () => BotBrain_Activate },
            { nameof(BotFirstAid_RefreshMeds), () => BotFirstAid_RefreshMeds },
            { nameof(BotFirstAid_FindDamagedPart), () => BotFirstAid_FindDamagedPart },
            { nameof(BotStimulators_FindMeds), () => BotStimulators_FindMeds },
            { nameof(BotMeds_OnBeingHit), () => BotMeds_OnBeingHit },
            { nameof(BotLay_GetUp), () => BotLay_GetUp },
            { nameof(Health_CanApplyItem), () => Health_CanApplyItem },
            { nameof(Health_ApplyItemOverloads), () =>
                Health_ApplyItemOverloads.Count > 0 ? Health_ApplyItemOverloads : null },
        };

        /// <summary>Resolves all targets, returns the list of unresolved ones (empty = all good).</summary>
        public static List<string> SelfTest()
        {
            var failed = new List<string>();
            foreach (var kv in All)
            {
                try
                {
                    if (kv.Value() == null)
                    {
                        failed.Add(kv.Key);
                    }
                }
                catch (Exception)
                {
                    failed.Add(kv.Key);
                }
            }

            return failed;
        }

        /// <summary>
        /// CRITICAL: AccessTools.TypeByName scans ALL game types (~65 ms) on every
        /// call — caching is mandatory (misses included). Incident: fracture polling
        /// through uncached properties cost 130 ms per bot per second = a slideshow.
        /// </summary>
        private static readonly Dictionary<string, Type> TypeCache = new Dictionary<string, Type>();

        private static Type FindType(string fullName)
        {
            if (!TypeCache.TryGetValue(fullName, out var t))
            {
                t = AccessTools.TypeByName(fullName);
                TypeCache[fullName] = t;
            }

            return t;
        }

        private static MethodBase Method(Type type, string name)
        {
            return type == null ? null : AccessTools.Method(type, name);
        }
    }
}
