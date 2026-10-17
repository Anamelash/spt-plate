using System.Collections.Generic;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using PLATE.Client.Overlay;
using PLATE.Client.Patches;

namespace PLATE.Client
{
    [BepInPlugin(Guid, Name, Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "com.anamelash.plate";
        public const string Name = "P.L.A.T.E.";
        public const string Version = "1.6.0";

        internal static ManualLogSource Log;
        internal static Harmony HarmonyInstance;

        /// <summary>
        /// An informational line, written only with `Verbose logging` on. The mod logs
        /// nothing by default; what reports a failure goes through LogWarning/LogError.
        /// </summary>
        internal static void Verbose(string message)
        {
            if (PlateClientConfig.VerboseLog != null && PlateClientConfig.VerboseLog.Value)
            {
                Log.LogInfo(message);
            }
        }

        /// <summary>Patches that could not be applied; reported once after startup.</summary>
        internal static int PatchFailures => PatchStats.Failures;

        private void Awake()
        {
            Log = Logger;
            try
            {
                Initialize();
            }
            catch (System.Exception ex)
            {
                // Unity swallows Awake exceptions into Player.log — duplicate them to the
                // BepInEx log, otherwise the mod silently stays half-initialized
                // (e.g. after a malformed config key)
                Log.LogError($"[PLATE] FATAL: plugin init failed, mod is INACTIVE: {ex}");
            }
        }

        private void Initialize()
        {
            PlateClientConfig.Bind(Config);
            HarmonyInstance = new Harmony(Guid);

            if (PlateClientConfig.SelfTestOnLoad.Value)
            {
                RunPatchTargetsSelfTest();
            }

            // The mod's own health effects (paralysis) in the game's effect registries.
            // Before anything can add one, and whatever the modules are set to: a
            // registered effect nothing adds costs nothing.
            Blood.CustomEffects.Register();
            Verbose("[PLATE] " + Blood.CustomEffects.Describe());

            // EFT treats armorClass == 0 as "not armour" while constructing items and
            // omits the Armor and Repairable components. In PLATE it is the intentional
            // anti-fragment rung, so restore those components before the item database is
            // instantiated. Always applied: the server normalizer has its own switch.
            ClassZeroArmorPatches.Apply(HarmonyInstance);

            // Birth of a projectile: the exit state of a barrier, and the clearing of
            // everything the pooled shot object was carrying from a previous life.
            // Applied whatever the modules are set to, before every ballistics hook.
            // The clearing is a wound-model correctness fix as much as a barrier one (a recycled shot
            // inherits the previous bullet's spread draw and its memory of which organs
            // it has already destroyed), and the exit-state half gates itself at runtime.
            ShotLifecyclePatches.Apply(HarmonyInstance);

            // Terminal ballistics.
            // Applied BEFORE the overlay so its postfixes log the already-corrected values.
            if (PlateClientConfig.BallisticsEnabled.Value)
            {
                BallisticsPatches.Apply(HarmonyInstance);
                GrenadePatches.Apply(HarmonyInstance); // grenade fragment range per config
                Verbose("[PLATE] Ballistics enabled");
            }

            // Environment barriers. Its own module: the walls do not need the wound
            // model and the wound model does not need them, and either half is worth
            // having on its own. Applied after ballistics so the overlay still sees
            // corrected values last.
            if (PlateClientConfig.ObstacleEnabled.Value)
            {
                ObstaclePatches.Apply(HarmonyInstance);
            }

            // Blood system + the bar in the Health tab
            if (PlateClientConfig.BloodEnabled.Value)
            {
                BloodPatches.Apply(HarmonyInstance);
                HealthTabPatch.Apply(HarmonyInstance);
                CripplePatches.Apply(HarmonyInstance);
                gameObject.AddComponent<Blood.BloodSystemComponent>();
                Verbose("[PLATE] Blood system enabled");
            }
            else
            {
                Log.LogWarning(
                    "[PLATE] Blood module DISABLED! If PLATE BloodGlobals is enabled on the " +
                    "server, bleedings currently deal no damage at all. Enable Blood system " +
                    "in F12 or disable BloodGlobals in the server config.jsonc.");
            }

            // Bots acting on their own state: one decision layer in every eligible bot's
            // brain, medicine chosen by what it treats, a treatment not dropped at every
            // scratch. Reads the blood system when it runs and works without it on what is
            // left (winded, limping, shot at). Section 9 is live; the layer is not — it is
            // put into a brain when the brain is built.
            if (PlateClientConfig.BotBehaviourEnabled.Value)
            {
                BotBehaviourPatches.Apply(HarmonyInstance);
                Verbose("[PLATE] Bot behaviour enabled");
            }

            // A grenade held ready when its holder dies falls live. Applied whatever the
            // modules are set to and gated at runtime by its own switch.
            ArmedGrenadePatches.Apply(HarmonyInstance);

            // The perf trace's clocks on the hit path (section 6). Applied always and
            // gated at runtime, like the field tools below.
            PerfPatches.Apply(HarmonyInstance);

            // Survivability overrides (section 7). Applied whatever the modules are set
            // to — they override the game as much as they override PLATE — and always,
            // rather than only when something is off-default, so that flipping a switch
            // in F12 takes effect the way every other setting in the mod does.
            SurvivabilityPatches.Apply(HarmonyInstance);

            // Debug field tools (section 6): ghost mode and the speed multiplier.
            // Applied whatever the modules are set to, for the same reason as above —
            // they are gated at runtime by their own F12 values.
            GhostPatches.Apply(HarmonyInstance);
            gameObject.AddComponent<GhostTicker>();

            // What a hit looked like on arrival (projectile energy and speed, armour
            // durability lost): read by the overlay and by the hit ledger. Applied always
            // and gated at runtime on either reader being on, because the ledger is
            // switched live from F12.
            OverlayPatches.ApplyCapture(HarmonyInstance);

            // Hit overlay
            if (PlateClientConfig.OverlayEnabled.Value)
            {
                OverlayPatches.Apply(HarmonyInstance);
                gameObject.AddComponent<OverlayHud>();
                Verbose("[PLATE] Overlay enabled");
            }

            // Hit and blood ledger: the recorder, the corpse health tab and the extras on
            // the player's own Health tab. Applied whatever the toggle says and gated at
            // runtime by it, like the survivability overrides: switching it on in F12 is
            // a click, not a game restart. After ballistics, like the overlay, so the
            // numbers recorded are the corrected ones.
            VictimLedgerPatches.Apply(HarmonyInstance);
            HealthTabExtrasPatches.Apply(HarmonyInstance);
            KillListPatches.Apply(HarmonyInstance);

            // a patch that fails to apply leaves a feature silently dead, which reads as
            // a broken mod rather than a broken hook — say it once, loudly, at the end
            if (PatchFailures > 0)
            {
                Log.LogError(
                    $"[PLATE] {PatchFailures} patch(es) FAILED to apply — parts of the mod are " +
                    "inactive. Search this log for '[PLATE]' errors above and report them with " +
                    "the mod version and your SPT/EFT versions.");
            }

            Verbose($"{Name} {Version} loaded");
        }

        /// <summary>
        /// Journal upkeep. Lives on the plugin itself so it runs whatever modules are
        /// enabled — the event journal used to be flushed by the overlay component,
        /// which is off by default, so no journal was ever written unless someone
        /// switched on a debug visualisation they had no reason to switch on.
        /// </summary>
        private void Update()
        {
            PerfTrace.Frame(UnityEngine.Time.unscaledDeltaTime, UnityEngine.Time.time);
            HitFeed.FlushTick(UnityEngine.Time.time);
            LedgerDiagnostics.FlushTick(UnityEngine.Time.unscaledTime);
            LedgerIcons.DumpOnce();
            Blood.CustomEffects.EnsureIcon();
            Blood.CustomEffects.RefreshNames();

            // the damage lag hands back what fell due; whatever modules are on, since the
            // health it parked is the game's
            Blood.DamageLagSystem.Tick(UnityEngine.Time.time);

            // raid end: dump the hook telemetry while the session is still fresh
            var world = Comfort.Common.Singleton<EFT.GameWorld>.Instance;
            var inRaid = world != null;
            if (!_wasInRaid && inRaid)
            {
                // raid start: the last raid's dead were kept for its kill list, which has
                // been shown by now
                Aftermath.Clear();
                VictimLedger.Clear();
            }

            if (_wasInRaid && !inRaid)
            {
                HitFeed.WriteHookReport();
                _warmed.Clear();

                // the "material not in the book" report is per raid: which map you were
                // on is half of what the line is worth. Cleared here rather than by the
                // overlay, which is off by default.
                ObstaclePatches.ResetRaidState();

                // the hit ledger belongs to the world it was recorded in. Here rather than
                // beside the blood state's own reset, which lives in the blood module and
                // would leave the ledger growing across raids with that module off.
                // The diagnostics' raid summary reads it first. The dead with a card stay
                // for the after-raid kill list, until the next raid starts.
                LedgerDiagnostics.RaidEnd();
                KillListPatches.RaidEnd();
                VictimLedger.Retain(Aftermath.Ids);
                Blood.DamageLagSystem.Clear();
                LedgerSlots.Clear();
                VictimLedgerPatches.Clear();
                HitboxLayoutLog.RaidEnd();
                Bots.BotBehaviour.RaidEnd();
            }

            _wasInRaid = inRaid;

            if (inRaid)
            {
                WarmOneVictim(world);
                KillListPatches.Tick();
                HitboxLayoutLog.Tick(world, UnityEngine.Time.time);
            }
        }

        private bool _wasInRaid;

        private readonly HashSet<string> _warmed = new HashSet<string>();

        /// <summary>
        /// A victim's hitbox list is built by walking their whole rig — the one piece of
        /// per-target work heavy enough to be felt, and it used to land on the frame of
        /// the first hit on them. Done here instead: one player per frame, so the scans
        /// never bunch up and are finished long before anyone gets shot.
        /// </summary>
        private void WarmOneVictim(EFT.GameWorld world)
        {
            var players = world.AllAlivePlayersList;
            if (players == null)
            {
                return;
            }

            for (var i = 0; i < players.Count; i++)
            {
                var p = players[i];
                if (p == null || p.ProfileId == null || !_warmed.Add(p.ProfileId))
                {
                    continue;
                }

                BallisticsPatches.WarmVictimColliders(p);
                return;
            }
        }

        private void OnDestroy()
        {
            HitFeed.WriteHookReport();
        }

        private void RunPatchTargetsSelfTest()
        {
            List<string> failed = PatchTargets.SelfTest();
            if (failed.Count == 0)
            {
                Verbose("[PLATE] Patch targets self-test: all targets resolved OK");
            }
            else
            {
                Log.LogError(
                    "[PLATE] Patch targets self-test FAILED for: " + string.Join(", ", failed) +
                    ". Likely remap-name drift after an SPT update — the patch targets need " +
                    "re-resolving against the new game assemblies.");
            }
        }
    }
}
