using System;
using EFT;
using EFT.HealthSystem;
using HarmonyLib;
using UnityEngine;

namespace PLATE.Client.Patches
{
    /// <summary>
    /// A grenade held ready when its holder dies falls live (BOT-SELF-PRESERVATION §9.2).
    ///
    /// Holding a grenade to throw is the pin out and the lever kept down by the hand. A hand
    /// that stops gripping lets the lever go, and the fuse runs from there. The game has no
    /// such case: only the firearm controller does anything on its holder's death, and a
    /// grenade controller simply disposes of itself — the grenade vanishes with its holder.
    /// Here, in the moment before the death (a prefix on the health controller's Kill, the
    /// one funnel every death passes; the player's own OnDead cannot be detoured), a grenade
    /// in the hold is released through the controller's own throw — the inventory, the
    /// fuse and the explosion are the game's — with no force: it drops from the hand.
    /// Once thrown it is marked thrown, so the second Kill the game sends for one death
    /// does not drop a second grenade.
    /// </summary>
    internal static class ArmedGrenadePatches
    {
        private const string Label = "grenade:" + nameof(KillPrefix);

        public static void Apply(Harmony harmony)
        {
            var target = PatchTargets.Health_Kill;
            if (target == null)
            {
                PatchStats.MarkFailed(null, Label, "target not resolved");
                return;
            }

            try
            {
                harmony.Patch(target, prefix: new HarmonyMethod(typeof(ArmedGrenadePatches), nameof(KillPrefix)));
                PatchStats.MarkApplied(target, Label);
            }
            catch (Exception ex)
            {
                PatchStats.MarkFailed(target, Label, ex.Message);
                Plugin.Log.LogError($"[PLATE] Armed grenade: patch failed: {ex.Message}");
            }
        }

        private static void KillPrefix(ActiveHealthController __instance)
        {
            if (!PlateClientConfig.ArmedGrenadeDrops.Value)
            {
                return;
            }

            try
            {
                var player = __instance?.Player;
                if (!(player?.HandsController is Player.GrenadeHandsController hands) ||
                    !(hands.CurrentGrenadeOperation is Player.GrenadeHandsController.HighThrowOperation hold))
                {
                    return;
                }

                // Idling = held with the pin out; Throwing = the arm already swinging. Threw
                // = gone, nothing in the hand.
                var state = hold._throwState;
                if (state != Player.GrenadeHandsController.HighThrowOperation.EThrowState.Idling &&
                    state != Player.GrenadeHandsController.HighThrowOperation.EThrowState.Throwing)
                {
                    return;
                }

                hold._throwState = Player.GrenadeHandsController.HighThrowOperation.EThrowState.Threw;
                var at = hands._grenadeTransform != null ? hands._grenadeTransform : player.Transform.Original;
                hands.ThrowGrenade(0f, at.position, at.rotation, Vector3.zero, false);
                PatchStats.Hit(Label);
                Overlay.HitFeed.PushPanel($"{Overlay.OverlayHud.NameOf(player)} died holding a " +
                                          $"grenade: it falls live");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[PLATE] Armed grenade: not dropped: {ex.Message}");
            }
        }
    }
}
