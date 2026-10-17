using System;
using System.Collections.Generic;
using System.Reflection;
using EFT;
using EFT.HealthSystem;
using EFT.UI.SessionEnd;
using HarmonyLib;
using PLATE.Client.Blood;
using PLATE.Client.Overlay;
using UnityEngine;

namespace PLATE.Client.Patches
{
    /// <summary>
    /// The dead bodies' health after the raid, on the kill list: a body's card is taken at
    /// its death (<see cref="Aftermath"/>), and the kill list's rows open it in a copy of
    /// the health widget (<see cref="KillListHealthView"/>).
    ///
    /// Read-only towards the game: the death is observed, never changed. Applied always
    /// and gated at runtime by `Corpse health tab`, like the rest of the ledger. Labels
    /// carry the `ledger:` prefix.
    /// </summary>
    internal static class KillListPatches
    {
        private static bool Off => !PlateClientConfig.CorpseHealthTab.Value;

        /// <summary>
        /// Deaths whose card is taken once more on the next frame: the hit that killed is
        /// still being applied when Kill runs inside it — the bleeding, the fracture and the
        /// overflow its postfixes add land after — and the body is still there a frame on.
        /// </summary>
        private static readonly List<(ActiveHealthController Controller, int Frame)> Pending =
            new List<(ActiveHealthController, int)>();

        public static void Apply(Harmony harmony)
        {
            Patch(harmony, PatchTargets.Health_Kill, nameof(KillPostfix));
            Patch(harmony, PatchTargets.KillList_Show, nameof(KillListShowPostfix));
            Patch(harmony, PatchTargets.KillListVictim_Show, nameof(KillRowShowPostfix),
                nameof(KillRowShowPrefix));
            Patch(harmony, PatchTargets.ItemUiContext_Configure, nameof(ConfigurePostfix));
        }

        /// <summary>How often the player's own card is retaken while the player lives, s.</summary>
        private const float PlayerRefreshSec = 1f;

        private static float _playerNextAt;

        /// <summary>
        /// A death: the body's card, now. Every body that dies with the ledger on, not only
        /// the player's kills — the kill list asks for the ones it has, by profile id, and
        /// deciding "mine" here would repeat the attribution with its own mistakes. Not gated
        /// on a ledger record either: a first hit that kills is recorded after Kill returns.
        /// The player's own death retakes the player's card.
        /// </summary>
        private static void KillPostfix(ActiveHealthController __instance)
        {
            if (Off)
            {
                return;
            }

            PatchStats.Hit($"ledger:{nameof(KillPostfix)}");
            try
            {
                var card = __instance?.Player != null && __instance.Player.IsYourPlayer
                    ? CapturePlayer(__instance, "captured at death")
                    : Capture(__instance, "captured");
                if (card != null)
                {
                    Pending.Add((__instance, Time.frameCount));
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"[PLATE] Aftermath: capture failed: {ex}");
            }
        }

        /// <summary>
        /// In raid, every frame: the deaths of earlier frames, taken once more; and the
        /// player's own card, retaken once a second while the player lives — a raid that ends
        /// in an extraction has no moment of its own to take it in, and by the time the raid
        /// is over the controller is gone.
        /// </summary>
        public static void Tick()
        {
            if (!Off && Time.time >= _playerNextAt)
            {
                _playerNextAt = Time.time + PlayerRefreshSec;
                var me = Comfort.Common.Singleton<GameWorld>.Instance?.MainPlayer;
                var health = me != null ? me.ActiveHealthController : null;
                if (health != null && health.IsAlive)
                {
                    try
                    {
                        CapturePlayer(health, null);
                    }
                    catch (Exception ex)
                    {
                        Plugin.Log.LogError($"[PLATE] Aftermath: player card failed: {ex.Message}");
                    }
                }
            }

            if (Pending.Count == 0)
            {
                return;
            }

            for (var i = Pending.Count - 1; i >= 0; i--)
            {
                var (controller, frame) = Pending[i];
                if (frame >= Time.frameCount)
                {
                    continue;
                }

                Pending.RemoveAt(i);
                try
                {
                    if (controller?.Player != null && controller.Player.IsYourPlayer)
                    {
                        CapturePlayer(controller, "settled");
                    }
                    else
                    {
                        Capture(controller, "settled");
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError($"[PLATE] Aftermath: settling a card failed: {ex.Message}");
                }
            }
        }

        /// <summary>Raid end: what is left pending has no body to read any more.</summary>
        public static void RaidEnd()
        {
            Pending.Clear();
            _playerNextAt = 0f;

            // the next health controller the game hands its item context is the player's
            // after-raid one (SessionResultShowOperation builds it and configures the context)
            Aftermath.AwaitPlayerController();
            if (LedgerDiagnostics.On)
            {
                var hits = 0;
                foreach (var id in Aftermath.Ids)
                {
                    hits += VictimLedger.HitsOf(id).Count;
                }

                LedgerDiagnostics.Log($"aftermath: {Aftermath.Count} cards, {hits} hits retained");
            }
        }

        /// <summary>
        /// The body as it is now: health in the game's profile form, which parts are
        /// destroyed, the blood. Not the player's own — the kill list never shows it.
        /// </summary>
        internal static Aftermath.Card Capture(ActiveHealthController controller, string how)
        {
            var player = controller?.Player;
            if (player?.ProfileId == null || player.IsYourPlayer)
            {
                return null;
            }

            var dropped = false;
            Profile.HealthInfo health;
            try
            {
                health = controller.Store();
            }
            catch (Exception ex)
            {
                // the game's own round trip; should it ever fail on a bot's effects, the
                // parts' health still makes a card
                health = BareHealth(controller);
                dropped = true;
                LedgerDiagnostics.Log($"aftermath: effects dropped: {OverlayHud.NameOf(player)}: {ex.Message}");
            }

            var destroyed = new bool[PlateBloodManager.PartSlots];
            foreach (var kv in controller.BodyState)
            {
                var i = (int)kv.Key;
                if (i >= 0 && i < destroyed.Length)
                {
                    destroyed[i] = kv.Value.IsDestroyed;
                }
            }

            var card = Aftermath.Capture(new Aftermath.Card
            {
                Id = player.ProfileId,
                Name = OverlayHud.NameOf(player),
                Side = player.Side.ToString(),
                Health = health,
                Destroyed = destroyed,
                Blood = BloodSnapshot.Of(PlateBloodManager.Get(player.ProfileId)),
                Skills = player.Skills,
                DiedAt = Time.time,
                ModEffects = AfterRaidEffects.Of(controller),
            });

            if (LedgerDiagnostics.On)
            {
                LedgerDiagnostics.Log($"aftermath: {how} {Describe(card)}{(dropped ? " (no effects)" : "")}");
            }

            return card;
        }

        /// <summary>
        /// The player's own card: what the game's after-raid health does not carry — the
        /// mod's statuses and the blood books. The health itself the game builds from the
        /// profile and shows on its own screens; that one stays. <paramref name="how"/> null
        /// = the routine retake, not logged.
        /// </summary>
        internal static Aftermath.Card CapturePlayer(ActiveHealthController controller, string how)
        {
            var player = controller?.Player;
            if (player?.ProfileId == null)
            {
                return null;
            }

            var card = Aftermath.Capture(new Aftermath.Card
            {
                Id = player.ProfileId,
                Name = OverlayHud.NameOf(player),
                Side = player.Side.ToString(),
                IsPlayer = true,
                Blood = BloodSnapshot.Of(PlateBloodManager.Get(player.ProfileId)),
                DiedAt = controller.IsAlive ? float.NaN : Time.time,
                ModEffects = AfterRaidEffects.Of(controller),
            });

            if (how != null && LedgerDiagnostics.On)
            {
                LedgerDiagnostics.Log($"aftermath: player {how} {Describe(card)}");
            }

            return card;
        }

        /// <summary>
        /// The game configures its item context with a health controller. Right after a raid
        /// the first one is the player's after-raid health, built from the profile — without
        /// the mod's statuses, which are not restorable and never reach the profile. It
        /// becomes the player's card's controller (the ledger's screen half knows it by that)
        /// and gets the statuses back as their after-raid twins. Not gated on the toggle: a
        /// card exists only if it was on in raid.
        /// </summary>
        private static void ConfigurePostfix(IHealthController healthController)
        {
            PatchStats.Hit($"ledger:{nameof(ConfigurePostfix)}");
            if (!Aftermath.AwaitingPlayerController || Comfort.Common.Singleton<GameWorld>.Instance != null)
            {
                return;
            }

            try
            {
                var card = Aftermath.BindPlayer(healthController);
                var offline = healthController as OfflineHealthController;
                var made = card != null && offline != null ? AfterRaidEffects.Apply(offline, card.ModEffects) : 0;
                if (LedgerDiagnostics.On)
                {
                    LedgerDiagnostics.Log(
                        $"aftermath: player's after-raid health {healthController?.GetType().Name ?? "none"} " +
                        $"bound to {card?.Name ?? "no card"}; statuses {made}/{card?.ModEffects?.Count ?? 0}; " +
                        $"hits {(card != null ? VictimLedger.HitsOf(card.Id).Count : 0)}");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"[PLATE] Aftermath: binding the player's after-raid health: {ex}");
            }
        }

        /// <summary>One card on one line, for the diagnostics.</summary>
        internal static string Describe(Aftermath.Card card)
        {
            if (card == null)
            {
                return "-";
            }

            var parts = new List<string>();
            var effects = new List<string>();
            if (card.Health?.BodyParts != null)
            {
                foreach (var kv in card.Health.BodyParts)
                {
                    if (kv.Value?.Health == null)
                    {
                        continue;
                    }

                    parts.Add($"{kv.Key}:{kv.Value.Health.Current:0}/{kv.Value.Health.Maximum:0}" +
                              (card.IsDestroyed(kv.Key) ? "X" : ""));
                    if (kv.Value.Effects != null)
                    {
                        foreach (var e in kv.Value.Effects.Keys)
                        {
                            effects.Add($"{kv.Key}.{e}");
                        }
                    }
                }
            }

            if (card.ModEffects != null)
            {
                foreach (var kv in card.ModEffects)
                {
                    effects.Add($"{kv.Key}.{kv.Value}");
                }
            }

            return $"{card.Name} ({card.Side}) hp={string.Join(" ", parts.ToArray())} " +
                   $"blood={(card.Blood != null ? $"{card.Blood.Cur:0}/{card.Blood.Max:0}" : "none")} " +
                   $"effects={(effects.Count > 0 ? string.Join(",", effects.ToArray()) : "none")} " +
                   $"hits={VictimLedger.HitsOf(card.Id).Count}";
        }

        /// <summary>The profile form of health without its effects, read field by field.</summary>
        private static Profile.HealthInfo BareHealth(ActiveHealthController c)
        {
            var health = new Profile.HealthInfo
            {
                BodyParts = new Dictionary<EBodyPart, Profile.HealthInfo.BodyPartInfo>(),
                Energy = Value(c._energy),
                Hydration = Value(c._hydration),
                Temperature = Value(c._temperature),
                Poison = Value(c._poison),
            };
            foreach (var kv in c.BodyState)
            {
                health.BodyParts[kv.Key] = new Profile.HealthInfo.BodyPartInfo
                {
                    Health = new Profile.HealthInfo.ValueInfo
                    {
                        Current = kv.Value.Health.Current,
                        Maximum = kv.Value.Health.Maximum,
                    },
                    Effects = new Dictionary<string, Profile.HealthInfo.EffectInfo>(),
                };
            }

            return health;
        }

        private static Profile.HealthInfo.ValueInfo Value(HealthValue v)
        {
            return v == null
                ? new Profile.HealthInfo.ValueInfo()
                : new Profile.HealthInfo.ValueInfo
                {
                    Current = v.Current,
                    Minimum = v.Minimum,
                    Maximum = v.Maximum,
                };
        }

        // ------------------------------------------------------------------ screen

        private static void KillListShowPostfix(SessionResultKillList __instance)
        {
            PatchStats.Hit($"ledger:{nameof(KillListShowPostfix)}");
            if (Off)
            {
                return;
            }

            try
            {
                KillListHealthView.OnShow(__instance);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"[PLATE] Kill list health: {ex}");
            }
        }

        /// <summary>A row is bound again (the list reuses its rows): its own colours back first.
        /// Not gated: whatever was painted must come off.</summary>
        private static void KillRowShowPrefix(KillListVictim __instance)
        {
            PatchStats.Hit($"ledger:{nameof(KillRowShowPrefix)}");
            try
            {
                KillListHealthView.BeforeRow(__instance);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"[PLATE] Kill list health row: {ex}");
            }
        }

        private static void KillRowShowPostfix(KillListVictim __instance, VictimStats victim)
        {
            PatchStats.Hit($"ledger:{nameof(KillRowShowPostfix)}");
            if (Off)
            {
                return;
            }

            try
            {
                KillListHealthView.OnRow(__instance, victim);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"[PLATE] Kill list health row: {ex}");
            }
        }

        private static void Patch(Harmony harmony, MethodBase target, string postfix,
            string prefix = null)
        {
            var label = $"ledger:{postfix}";
            if (target == null)
            {
                PatchStats.MarkFailed(null, label, "target not resolved");
                Plugin.Log.LogError($"[PLATE] Kill list health: target for {label} not resolved, skipped");
                return;
            }

            try
            {
                harmony.Patch(target,
                    prefix: prefix == null ? null : new HarmonyMethod(typeof(KillListPatches), prefix),
                    postfix: new HarmonyMethod(typeof(KillListPatches), postfix));
                PatchStats.Track(harmony, target, label);
                if (prefix != null)
                {
                    // the prefix counts its own calls under its own row
                    PatchStats.Track(harmony, target, $"ledger:{prefix}");
                }
            }
            catch (Exception ex)
            {
                PatchStats.MarkFailed(target, label, ex.Message);
                Plugin.Log.LogError($"[PLATE] Kill list health: failed to patch {target.Name}: {ex.Message}");
            }
        }
    }
}
