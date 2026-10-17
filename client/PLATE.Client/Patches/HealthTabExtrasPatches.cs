using System;
using System.Collections.Generic;
using System.Reflection;
using EFT;
using EFT.HealthSystem;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.DragAndDrop;
using EFT.UI.Health;
using HarmonyLib;
using PLATE.Client.Overlay;
using UnityEngine;

namespace PLATE.Client.Patches
{
    /// <summary>
    /// The hit ledger on screen: the corpse health tab beside LOOT, and the same widget
    /// extras on the player's own Health tab in raid — hit icons with the numbers in their
    /// tooltips, and the blood block over the silhouette.
    ///
    /// The game's health widget already draws hit icons from a damage history; in raid it
    /// is simply never given one (the player's history is shown only after the raid, and
    /// bots keep none). So the widget is handed the ledger's, and its tooltips — which
    /// name the cartridge but never the damage — get the ledger's lines instead.
    ///
    /// Read-only towards the game: nothing here changes health, items or effects. Labels
    /// carry the `ledger:` prefix.
    /// </summary>
    internal static class HealthTabExtrasPatches
    {
        // Private fields of the widget, read by name. Resolved defensively: a rename in a
        // game update costs the tooltip numbers, not the whole class (PatchIntegrityTests
        // pins the names).
        private static readonly AccessTools.FieldRef<DamageIcon, string> TooltipTextRef =
            SafeRef<DamageIcon, string>("_tooltipText");

        private static readonly AccessTools.FieldRef<DamagePanel, EBodyPart> PanelPartRef =
            SafeRef<DamagePanel, EBodyPart>("_bodyPart");

        private static readonly AccessTools.FieldRef<DamagePanel, IHealthController> PanelHealthRef =
            SafeRef<DamagePanel, IHealthController>("_healthController");

        public static void Apply(Harmony harmony)
        {
            Patch(harmony, PatchTargets.HealthScreenPanel_Show,
                nameof(HealthPanelShowPrefix), nameof(HealthPanelShowPostfix));
            Patch(harmony, PatchTargets.DamageIcon_Show, null, nameof(DamageIconShowPostfix));
            Patch(harmony, PatchTargets.ComplexStashPanel_Show, null, nameof(StashShowPostfix));
            Patch(harmony, PatchTargets.ComplexStashPanel_Close, nameof(StashClosePrefix), null);
            Patch(harmony, PatchTargets.DamagePanel_HealthIsAtMaximum,
                nameof(HealthAtMaximumPrefix), null);
        }

        /// <summary>
        /// The game hides a part's hit icons once its health is back at maximum — at the
        /// show and again on every health change. A part a hit on record took health from
        /// keeps its icon: healed is part of its story (the ledger's healing rows), and a
        /// whole part beside the pain and bleeding its hits left reads as debuffs from
        /// nowhere.
        /// </summary>
        private static bool HealthAtMaximumPrefix(DamagePanel __instance, ref bool __result)
        {
            if (Off || PanelPartRef == null || PanelHealthRef == null)
            {
                return true;
            }

            try
            {
                var owner = SubjectOf(PanelHealthRef(__instance));
                if (owner?.Id == null ||
                    !VictimLedger.HasDamage(owner.Id, PanelPartRef(__instance).ToString()))
                {
                    return true;
                }

                PatchStats.Hit($"ledger:{nameof(HealthAtMaximumPrefix)}");
                __result = false;
                return false;
            }
            catch (Exception ex)
            {
                LogError(nameof(HealthAtMaximumPrefix), ex);
                return true;
            }
        }

        private static bool Off => !PlateClientConfig.CorpseHealthTab.Value;

        /// <summary>
        /// The ledger's history in place of whatever the game hands its widget — nothing in
        /// raid, the profile's own record on the after-raid screens — whenever the widget is
        /// of someone the ledger has hits for: a corpse, the player in raid, the player's and
        /// the kill list's dead after it. The icons then stand for the same hits the tooltips
        /// list. A widget of no one the ledger knows (the menu's) keeps the game's.
        /// </summary>
        private static void HealthPanelShowPrefix(InventoryScreenHealthPanel __instance,
            IHealthController healthController, ref DamageHistory damageHistory)
        {
            PatchStats.Hit($"ledger:{nameof(HealthPanelShowPrefix)}");
            if (Off)
            {
                return;
            }

            try
            {
                var owner = SubjectOf(healthController);
                if (owner?.Id != null && CorpseDamageHistory.HasAny(owner.Id))
                {
                    damageHistory = CorpseDamageHistory.Build(owner.Id);
                    _injected = damageHistory;
                    CloseHitIcons(__instance);
                    if (LedgerDiagnostics.On)
                    {
                        var parts = new List<string>();
                        foreach (var kv in damageHistory.BodyParts)
                        {
                            if (kv.Value.Count > 0)
                            {
                                parts.Add($"{kv.Key}:{kv.Value.Count}");
                            }
                        }

                        LedgerDiagnostics.Log(
                            $"history handed to {owner.Name}'s widget: " +
                            $"{string.Join(" ", parts.ToArray())} lethal={damageHistory.LethalDamagePart}");
                    }
                }
            }
            catch (Exception ex)
            {
                LogError(nameof(HealthPanelShowPrefix), ex);
            }
        }

        /// <summary>
        /// Takes down the hit icons a previous Show of this widget left. The body-part view
        /// does not dispose its icon panel with the rest of itself, and the panel's next Show
        /// only clears its list, leaving the old icons standing beside the new ones — one more
        /// set each time the widget is shown again. The game never meets this: in raid it
        /// hands its reused widget no history, and its after-raid widgets are shown once. The
        /// player's own tab in raid is shown on every opening of the inventory, with the
        /// ledger's history every time.
        /// </summary>
        private static void CloseHitIcons(InventoryScreenHealthPanel panel)
        {
            if (panel == null)
            {
                return;
            }

            var closed = 0;
            var strays = 0;
            foreach (var icons in panel.GetComponentsInChildren<DamagePanel>(true))
            {
                if (icons == null)
                {
                    continue;
                }

                icons.Close();
                closed++;

                // A copy of the widget (the corpse tab's, the kill list's) is made from the
                // game's own instance with whatever icons that one shows at the moment — the
                // player's own, once the inventory has been opened — and those are plain
                // objects in the copy, owned by no list that could take them down. Every icon
                // under the panel but its template goes; the Show that follows makes its own.
                foreach (var icon in icons.GetComponentsInChildren<DamageIcon>(true))
                {
                    if (icon != null && icon != icons._damageIconTemplate)
                    {
                        icon.gameObject.SetActive(false);
                        UnityEngine.Object.Destroy(icon.gameObject);
                        strays++;
                    }
                }
            }

            if (LedgerDiagnostics.On)
            {
                LedgerDiagnostics.Log($"hit icons of {LedgerDiagnostics.Where(panel.gameObject)}: " +
                                      $"{closed} panels closed, {strays} icons left from before removed");
            }
        }

        /// <summary>The history the prefix handed the widget last, to tell ours from the game's.</summary>
        private static DamageHistory _injected;

        private static void HealthPanelShowPostfix(InventoryScreenHealthPanel __instance,
            IHealthController healthController, DamageHistory damageHistory)
        {
            PatchStats.Hit($"ledger:{nameof(HealthPanelShowPostfix)}");
            try
            {
                if (Off)
                {
                    LedgerWidgetExtras.Attach(__instance, null); // what is left from before goes
                    return;
                }

                var owner = SubjectOf(healthController);
                LedgerWidgetExtras.Attach(__instance, owner);

                var main = Comfort.Common.Singleton<GameWorld>.Instance?.MainPlayer;
                var mine = owner?.Player != null && main != null && owner.Id == main.ProfileId;
                if (LedgerDiagnostics.On)
                {
                    LedgerDiagnostics.Log(
                        $"widget show: {LedgerDiagnostics.Where(__instance.gameObject)} " +
                        $"controller={healthController?.GetType().Name ?? "none"} " +
                        $"owner={owner?.Name ?? "none"}{(owner?.Card != null ? " (after-raid card)" : "")} " +
                        $"mine={mine} " +
                        $"history={(damageHistory == null ? "none" : ReferenceEquals(damageHistory, _injected) ? "ledger" : "game")}");
                }

                // the player's own tab, measured and photographed once a raid (and once
                // more when there are hits to show); the corpse copy is handled by the tab
                if (LedgerDiagnostics.On && mine)
                {
                    var withHits = CorpseDamageHistory.HasAny(owner.Id);
                    var photograph = LedgerDiagnostics.TakeSelfShot(withHits);
                    if (photograph)
                    {
                        LedgerDiagnostics.Run(LedgerDiagnostics.Widget(__instance,
                            $"raid{LedgerDiagnostics.Raid}-self{(withHits ? "-hits" : "")}", true,
                            settle: true));
                    }
                }
            }
            catch (Exception ex)
            {
                LogError(nameof(HealthPanelShowPostfix), ex);
            }
        }

        /// <summary>
        /// One hit icon's tooltip, rewritten with the ledger's lines for the same part, in
        /// both depths — the icon's switch shows the one asked for and Shift flips it. The
        /// icon is told only its type and its grouped list; whose it is and which part it
        /// sits on are the panel's, one transform up. Where the ledger has nothing for the
        /// part, the game's text stays.
        /// </summary>
        private static void DamageIconShowPostfix(DamageIcon __instance,
            DamageStats.EDamageResult iconType, List<DamageStats> damageList)
        {
            PatchStats.Hit($"ledger:{nameof(DamageIconShowPostfix)}");
            if (Off || TooltipTextRef == null || PanelPartRef == null || PanelHealthRef == null)
            {
                LedgerTooltipSwitch.Detach(__instance);
                return;
            }

            try
            {
                var panel = __instance.GetComponentInParent<DamagePanel>(true);
                var owner = panel != null ? SubjectOf(PanelHealthRef(panel)) : null;
                if (owner?.Id == null)
                {
                    LedgerTooltipSwitch.Detach(__instance);
                    return;
                }

                var part = PanelPartRef(panel).ToString();
                var victim = VictimLedger.Get(owner.Id);
                var lethal = iconType == DamageStats.EDamageResult.Lethal;
                var measure = LedgerTooltipSwitch.Measure();
                var words = LedgerLocale.Words(measure);
                var lines = LedgerFormat.Tooltip(victim, part, lethal, false, words);
                if (lines != null)
                {
                    var icon = __instance;
                    LedgerTooltipSwitch.Attach(icon, lines,
                        LedgerFormat.Tooltip(victim, part, lethal, true, words),
                        text => TooltipTextRef(icon) = text);
                }
                else
                {
                    LedgerTooltipSwitch.Detach(__instance);
                }

                if (LedgerDiagnostics.On)
                {
                    // the game's grouped lines against the ledger's: a mismatch in count
                    // is expected (the game folds a run of one cartridge into one line);
                    // "kept" with hits on record is not
                    var impacts = 0f;
                    if (damageList != null)
                    {
                        foreach (var d in damageList)
                        {
                            impacts += d.ImpactsCount;
                        }
                    }

                    LedgerDiagnostics.Log(
                        $"tooltip {owner.Name} {part} {iconType}: game " +
                        $"{damageList?.Count ?? 0} lines/{impacts:0} impacts, ledger " +
                        $"{(lines == null ? 0 : lines.Split('\n').Length)} lines, " +
                        $"{(lines != null ? "replaced" : "kept")}, widths " +
                        $"{(measure != null ? "measured" : "estimated")}");
                }
            }
            catch (Exception ex)
            {
                LogError(nameof(DamageIconShowPostfix), ex);
            }
        }

        private static void StashShowPostfix(ComplexStashPanel __instance,
            InventoryEquipment equipment)
        {
            PatchStats.Hit($"ledger:{nameof(StashShowPostfix)}");
            if (Off)
            {
                return;
            }

            try
            {
                CorpseHealthTab.OnShow(__instance, equipment);
            }
            catch (Exception ex)
            {
                LogError(nameof(StashShowPostfix), ex);
            }
        }

        private static void StashClosePrefix(ComplexStashPanel __instance)
        {
            PatchStats.Hit($"ledger:{nameof(StashClosePrefix)}");
            try
            {
                // not gated on the toggle: whatever was built must come down
                CorpseHealthTab.OnClose(__instance);
            }
            catch (Exception ex)
            {
                LogError(nameof(StashClosePrefix), ex);
            }
        }

        private static void Patch(Harmony harmony, MethodBase target, string prefix,
            string postfix)
        {
            var label = $"ledger:{postfix ?? prefix}";
            if (target == null)
            {
                PatchStats.MarkFailed(null, label, "target not resolved");
                Plugin.Log.LogError($"[PLATE] Health tab extras: target for {label} not resolved, skipped");
                return;
            }

            try
            {
                harmony.Patch(target,
                    prefix: prefix == null ? null : new HarmonyMethod(typeof(HealthTabExtrasPatches), prefix),
                    postfix: postfix == null ? null : new HarmonyMethod(typeof(HealthTabExtrasPatches), postfix));
                PatchStats.Track(harmony, target, label);
                if (prefix != null && postfix != null)
                {
                    // the prefix counts its own calls under its own row
                    PatchStats.Track(harmony, target, $"ledger:{prefix}");
                }
            }
            catch (Exception ex)
            {
                PatchStats.MarkFailed(target, label, ex.Message);
                Plugin.Log.LogError($"[PLATE] Health tab extras: failed to patch {target.Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// Whose widget this is. A controller the kill list built from a dead body's card
        /// is that card's; an in-raid controller knows its player; failing both, the
        /// player's own controller is recognised by reference — the inventory screen is
        /// handed exactly the object the player carries, whatever its type.
        /// </summary>
        private static LedgerSubject SubjectOf(IHealthController controller)
        {
            if (controller == null)
            {
                return null;
            }

            var card = Aftermath.ByController(controller);
            if (card != null)
            {
                return LedgerSubject.Of(card);
            }

            var owner = (controller as ActiveHealthController)?.Player;
            if (owner != null)
            {
                return LedgerSubject.Of(owner);
            }

            var me = Comfort.Common.Singleton<GameWorld>.Instance?.MainPlayer;
            return me != null && ReferenceEquals(me.HealthController, controller)
                ? LedgerSubject.Of(me)
                : null;
        }

        private static AccessTools.FieldRef<T, F> SafeRef<T, F>(string name)
        {
            try
            {
                return AccessTools.FieldRefAccess<T, F>(name);
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogError($"[PLATE] Health tab extras: {typeof(T).Name}.{name} " +
                                     $"not found, hit tooltips keep the game's text: {ex.Message}");
                return null;
            }
        }

        private static float _lastErrorLogged;

        private static void LogError(string where, Exception ex)
        {
            if (Time.unscaledTime - _lastErrorLogged < 5f)
            {
                return;
            }

            _lastErrorLogged = Time.unscaledTime;
            Plugin.Log.LogError($"[PLATE] Health tab extras {where}: {ex}");
        }
    }
}
