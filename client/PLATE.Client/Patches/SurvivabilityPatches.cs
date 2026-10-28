using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using Comfort.Common;
using EFT;
using EFT.Ballistics;
using EFT.HealthSystem;
using HarmonyLib;
using PLATE.Client.Blood;
using UnityEngine;

namespace PLATE.Client.Patches
{
    /// <summary>
    /// The survivability overrides (config section 7) and the damage overflow rule
    /// (section 3). Everything in section 7 deliberately contradicts the model: it exists
    /// because a player may want to be harder to kill than the physics says, and that is
    /// a choice the mod should let them make in the open rather than by editing wound
    /// constants until the numbers feel nice.
    ///
    /// Both hooks sit on ActiveHealthController.ChangeHealth, which is where every HP
    /// change of a body part ends up. Inside vanilla ApplyDamage it is called twice for
    /// two different jobs: once with the damage for the part that was hit, and then once
    /// per surviving part when the hit went past what that part had and the excess spills
    /// over the rest of the body. Both are negative deltas, and telling them apart is just
    /// a matter of which part is being changed while we are inside whose ApplyDamage.
    ///
    /// Nothing here touches death from blood loss: that drains volume and calls Kill
    /// directly, never passing through HP, and it has its own per-category switches in
    /// section 3.
    ///
    /// The damage lag (section 3, docs/MODEL.md "Stopping power latency") rides the same
    /// window: a lagged ApplyDamage hands every health change it makes — after the overflow
    /// rule has had its say — to <see cref="DamageLagSystem"/> instead of the body, and the
    /// floor at one HP waits for the change to be handed back.
    /// </summary>
    internal static class SurvivabilityPatches
    {
        /// <summary>Whatever is left when the floor is in effect. One HP is a blacked-out
        /// part that has not blacked out — the smallest value the game still reads as alive.</summary>
        private const float AliveFloorHp = 1f;

        public static void Apply(Harmony harmony)
        {
            PatchSafe(harmony, PatchTargets.Health_ApplyDamage,
                prefix: nameof(ApplyDamagePrefix), finalizer: nameof(ApplyDamageFinalizer));
            PatchSafe(harmony, PatchTargets.Health_ChangeHealth,
                prefix: nameof(ChangeHealthPrefix), finalizer: null);
            PatchSafe(harmony, PatchTargets.Health_Kill,
                prefix: nameof(KillPrefix), finalizer: null);
            PatchSafe(harmony, PatchTargets.Player_ApplyCorpseImpulse,
                prefix: nameof(CorpseImpulsePrefix), finalizer: null);
        }

        /// <summary>
        /// The game pushes a fresh corpse with the hit that killed it: LastDamageInfo's
        /// collider, direction and world point. A death the damage lag delivers comes
        /// seconds after that hit — the point is where the body stood then, the direction
        /// where the shooter was — and the push throws a body that was standing still
        /// sideways for no visible reason. The round's momentum went into the body when
        /// it struck; what falls later is a body that has run out, and it falls from its
        /// own motion. docs/MODEL.md, "Stopping power latency".
        /// </summary>
        private static bool CorpseImpulsePrefix()
        {
            if (!DamageLagSystem.LateDeath)
            {
                return true;
            }

            PatchStats.Hit(nameof(CorpseImpulsePrefix));
            return false;
        }

        /// <summary>
        /// A death hands back what the damage lag still holds of the victim's health before
        /// it happens (<see cref="DamageLagSystem.FlushOnDeath"/>): the corpse shows every
        /// wound it took. The game calls Kill twice; the second finds nothing parked.
        /// </summary>
        private static void KillPrefix(ActiveHealthController __instance, EDamageType damageType)
        {
            if (DamageLagSystem.Pending == 0)
            {
                return;
            }

            PatchStats.Hit(nameof(KillPrefix));
            try
            {
                DamageLagSystem.FlushOnDeath(__instance, damageType);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"[PLATE] Damage lag: delivery at death failed: {ex}");
            }
        }

        // --- The overflow window (option: "Damage overflow", everyone) ---

        /// <summary>
        /// One ApplyDamage as ChangeHealth sees it. Vanilla computes the excess as the
        /// damage after its own multipliers minus what the part had, so both are read off
        /// the hit's own change, the first one in the window, before anything moves.
        /// </summary>
        internal sealed class SpillWindow
        {
            public ActiveHealthController Owner;
            public EBodyPart Source;
            public DamageOverflowMode Mode;
            public DamageOverflow.Shares Shares;

            /// <summary>The overflow rule is not the game's own: spill changes are routed.</summary>
            public bool Routing;

            /// <summary>This hit's health is taken later; its changes are parked here.</summary>
            public bool Lagged;

            public float Due;
            public DamageInfo Info;
            public List<DamageLagSystem.Entry> Parked;

            /// <summary>The hit's own change has been seen: a later change of another part
            /// in this window is the spill.</summary>
            public bool Measured;
            public float Excess;

            /// <summary>Read with the excess, before spreading destroys anything — a route
            /// that changed halfway through the spread would charge the thorax as well.</summary>
            public bool StomachDestroyed;

            /// <summary>Weight of every surviving part but the source, taken at the first
            /// spill for the same reason; vanilla sums its own before the loop.</summary>
            public bool Weighed;
            public float TotalWeight;

            public float Dropped;
            public StringBuilder Landed;

            /// <summary>Every share that reached another part, routed or vanilla's own, for
            /// the hit ledger — the health system's overflow never passes ApplyDamage.</summary>
            public List<LandedShare> Landings;
        }

        internal struct LandedShare
        {
            public EBodyPart Part;
            public float Hp;
        }

        /// <summary>
        /// The overflow shares of the ApplyDamage currently open on this controller, in the
        /// order they landed; false outside a window (FullVanilla has none) or when nothing
        /// spilled. Read by the ledger recorder from its ApplyDamage postfix, before the
        /// finalizer closes the window.
        /// </summary>
        internal static bool TryLandedShares(ActiveHealthController ahc, out List<LandedShare> shares)
        {
            var window = _window;
            shares = window != null && ReferenceEquals(window.Owner, ahc) ? window.Landings : null;
            return shares != null && shares.Count > 0;
        }

        /// <summary>
        /// The health changes the ApplyDamage currently open on this controller has parked
        /// for the damage lag; false when it is not lagged or parked nothing. Read by the
        /// ledger recorder, which ties them to the rows it has just written.
        /// </summary>
        internal static bool TryParked(ActiveHealthController ahc, out List<DamageLagSystem.Entry> parked)
        {
            var window = _window;
            parked = window != null && ReferenceEquals(window.Owner, ahc) ? window.Parked : null;
            return parked != null && parked.Count > 0;
        }

        private static void Land(SpillWindow window, EBodyPart part, float hp)
        {
            if (!(hp > 0f))
            {
                return;
            }

            window.Landings = window.Landings ?? new List<LandedShare>(2);
            window.Landings.Add(new LandedShare { Part = part, Hp = hp });
        }

        /// <summary>
        /// The window of the ApplyDamage we are currently inside, or null (outside one, or
        /// FullVanilla). Saved and restored around every ApplyDamage rather than simply
        /// cleared, because ApplyDamage re-enters itself: the organ model's central wound
        /// applies its own Chest damage from a postfix, and that inner call must not be
        /// judged by the outer call's window.
        /// </summary>
        private static SpillWindow _window;

        private static void ApplyDamagePrefix(ActiveHealthController __instance,
            EBodyPart bodyPart, DamageInfo damageInfo, out SpillWindow __state)
        {
            PatchStats.Hit(nameof(ApplyDamagePrefix));
            __state = _window;

            // read once per hit, so an F12 change never splits one spill between two modes
            var mode = PlateClientConfig.OverflowMode.Value;
            var routing = mode != DamageOverflowMode.FullVanilla;
            var lagged = false;
            var delay = 0f;
            try
            {
                lagged = DamageLagSystem.TryDelay(__instance, damageInfo, out delay);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"[PLATE] Damage lag: decision failed: {ex.Message}");
            }

            _window = !routing && !lagged
                ? null
                : new SpillWindow
                {
                    Owner = __instance,
                    Source = bodyPart,
                    Mode = mode,
                    Routing = routing,
                    Lagged = lagged,
                    Due = Time.time + delay,
                    Info = damageInfo,
                    Shares = DamageOverflow.Shares.FromPercent(
                        PlateClientConfig.OverflowArmsPct.Value,
                        PlateClientConfig.OverflowLegsPct.Value,
                        PlateClientConfig.OverflowStomachPct.Value),
                };
        }

        // a finalizer rather than a postfix: the window has to close even if the original
        // throws, otherwise one exception silently reroutes every later change
        private static void ApplyDamageFinalizer(SpillWindow __state)
        {
            var closing = _window;
            _window = __state;
            Journal(closing);
        }

        // --- The one hook both options act through ---

        private static bool ChangeHealthPrefix(ActiveHealthController __instance,
            EBodyPart bodyPart, ref float value, DamageInfo damageInfo)
        {
            PatchStats.Hit(nameof(ChangeHealthPrefix));
            try
            {
                // a parked change being handed back: the routing was done when it was
                // parked, the floor is what is left to apply
                var window = DamageLagSystem.Delivering ? null : _window;
                if (window != null && ReferenceEquals(window.Owner, __instance))
                {
                    Measure(window, __instance, bodyPart, value);
                    if (window.Routing && !Reroute(window, __instance, bodyPart, ref value))
                    {
                        return false;
                    }

                    if (window.Lagged && value < 0f)
                    {
                        Park(window, __instance, bodyPart, value, damageInfo);
                        return false;
                    }
                }

                return !FloorAtOneHp(__instance, bodyPart, ref value);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"[PLATE] Survivability: ChangeHealthPrefix failed: {ex}");
                return true; // never let an override swallow the game's own damage
            }
        }

        /// <summary>
        /// Measures the hit on its own change and routes every spill change after it.
        /// The part itself always takes its damage — it still blacks out, still bleeds,
        /// still cripples; only what crosses over to other parts is decided here. Returns
        /// false when the change is to be skipped.
        /// </summary>
        /// <summary>The hit's own change, read before anything moves: what the game will
        /// spill, and the stomach's state the routes are decided on.</summary>
        private static void Measure(SpillWindow window, ActiveHealthController ahc,
            EBodyPart bodyPart, float value)
        {
            if (bodyPart != window.Source || window.Measured)
            {
                return;
            }

            window.Measured = true;
            window.Excess = Mathf.Max(0f, -value - ahc.GetBodyPartHealth(bodyPart).Current);
            window.StomachDestroyed = ahc.IsBodyPartDestroyed(EBodyPart.Stomach);
        }

        /// <summary>
        /// A lagged hit's change goes to the queue instead of the body. The struck part's
        /// own change is the first one on its part; everything after it on another part is
        /// the spill, already routed.
        /// </summary>
        private static void Park(SpillWindow window, ActiveHealthController ahc,
            EBodyPart bodyPart, float value, DamageInfo damageInfo)
        {
            var direct = bodyPart == window.Source &&
                         (window.Parked == null || !window.Parked.Exists(p => p.Direct));
            var entry = new DamageLagSystem.Entry
            {
                Ahc = ahc,
                VictimId = ahc.Player?.ProfileId,
                Part = bodyPart,
                Value = value,
                Info = damageInfo,
                Due = window.Due,
                Direct = direct,
                Source = window.Source,
                ExcessAtHit = window.Excess,
                Mode = window.Mode,
                Shares = window.Shares,
            };

            window.Parked = window.Parked ?? new List<DamageLagSystem.Entry>(2);
            window.Parked.Add(entry);
            DamageLagSystem.Enqueue(entry);
            if (direct)
            {
                Overlay.HitFeed.PushHit(ahc.Player,
                    $"  lag {bodyPart} -{-value:0.#} due +{window.Due - Time.time:0.00}s");
            }
        }

        private static bool Reroute(SpillWindow window, ActiveHealthController ahc,
            EBodyPart bodyPart, ref float value)
        {
            if (bodyPart == window.Source)
            {
                return true;
            }

            if (!window.Measured || value >= 0f)
            {
                return true; // not the spill
            }

            var route = DamageOverflow.Decide(window.Mode, window.Source, bodyPart,
                window.StomachDestroyed, window.Shares);
            switch (route.Action)
            {
                case DamageOverflow.Action.Vanilla:
                    Land(window, bodyPart, -value); // the game's own share, on record all the same
                    return true;

                case DamageOverflow.Action.Drop:
                    window.Dropped -= value;
                    return false;

                case DamageOverflow.Action.Spread:
                    if (!window.Weighed)
                    {
                        window.Weighed = true;
                        window.TotalWeight = TotalWeight(ahc, window.Source);
                    }

                    value = -DamageOverflow.SpreadLoss(window.Excess, route.Share,
                        Weight(ahc, bodyPart), window.TotalWeight);
                    break;

                default:
                    value = -DamageOverflow.DirectLoss(window.Excess, route.Share);
                    break;
            }

            if (window.Landed == null)
            {
                window.Landed = new StringBuilder();
            }
            else
            {
                window.Landed.Append(", ");
            }

            window.Landed.Append(bodyPart).Append(' ')
                .Append((-value).ToString("0.#", CultureInfo.InvariantCulture));
            Land(window, bodyPart, -value);
            return true;
        }

        /// <summary>A receiver's share of vanilla's spread: its maximum times the
        /// multiplier the game applies to whatever spills into it.</summary>
        internal static float Weight(ActiveHealthController ahc, EBodyPart part)
        {
            return ahc.GetBodyPartHealth(part).Maximum * Received(part);
        }

        private static float TotalWeight(ActiveHealthController ahc, EBodyPart source)
        {
            var total = 0f;
            foreach (var part in ahc.BodyState.Keys)
            {
                if (part != source && !ahc.IsBodyPartDestroyed(part))
                {
                    total += Weight(ahc, part);
                }
            }

            return total;
        }

        /// <summary>
        /// The game's OverDamageReceivedMultiplier (0.7 on every part in vanilla). Without
        /// the settings every part counts as 1 — the spread is normalised, so a uniform
        /// multiplier cancels and only the proportions to the maxima remain.
        /// </summary>
        internal static float Received(EBodyPart part)
        {
            var parts = Singleton<GlobalConfiguration>.Instantiated
                ? Singleton<GlobalConfiguration>.Instance.Health?.ProfileHealthSettings
                    ?.BodyPartsSettings
                : null;
            return parts != null && parts.TryGetValue(part, out var data)
                ? data.OverDamageReceivedMultiplier
                : 1f;
        }

        /// <summary>One line per routed spill into the hit journal: what the hit left
        /// over and where it went — the HP line after the hit shows the rest.</summary>
        private static void Journal(SpillWindow window)
        {
            if (window == null || !(window.Excess > 0f) ||
                (window.Landed == null && !(window.Dropped > 0f)))
            {
                return;
            }

            var player = window.Owner?.Player;
            if (player == null)
            {
                return;
            }

            var line = $"overflow {window.Mode}: {window.Source} excess " +
                       window.Excess.ToString("0.#", CultureInfo.InvariantCulture) +
                       " -> " + (window.Landed?.ToString() ?? "nothing");
            if (window.Dropped > 0f)
            {
                line += " | dropped " +
                        window.Dropped.ToString("0.#", CultureInfo.InvariantCulture);
            }

            Overlay.HitFeed.PushHit(player, line);
        }

        /// <summary>
        /// Head and thorax keep at least one HP for the local player. Trimming the delta
        /// rather than refusing it keeps everything downstream honest: the part still
        /// takes what it can, the hit is still a hit, and the vanilla destroy/kill path
        /// simply never sees a part at minimum. Returns true when there was nothing left
        /// to take and the change should be skipped outright.
        /// </summary>
        private static bool FloorAtOneHp(ActiveHealthController ahc, EBodyPart bodyPart,
            ref float value)
        {
            if (value >= 0f || !PlateClientConfig.PreventPlayerDeath.Value ||
                (bodyPart != EBodyPart.Head && bodyPart != EBodyPart.Chest))
            {
                return false;
            }

            var player = ahc?.Player;
            if (player == null || !player.IsYourPlayer)
            {
                return false;
            }

            var current = ahc.GetBodyPartHealth(bodyPart).Current;
            var takeable = Mathf.Max(0f, current - AliveFloorHp);
            if (-value <= takeable)
            {
                return false; // the hit fits above the floor, nothing to do
            }

            var asked = -value;
            value = -takeable;
            Overlay.HitFeed.PushHit(player,
                $"  DEATH PREVENTED: {bodyPart} {asked:0.#} -> {takeable:0.#} " +
                $"({current:0.#} HP, floor {AliveFloorHp:0.#})");

            return takeable <= 0f;
        }

        private static void PatchSafe(Harmony harmony, MethodBase target,
            string prefix, string finalizer)
        {
            if (target == null)
            {
                PatchStats.MarkFailed(null, prefix, "target not resolved");
                Plugin.Log.LogError(
                    $"[PLATE] Survivability: target for {prefix} not resolved, skipped");
                return;
            }

            try
            {
                harmony.Patch(target,
                    prefix: new HarmonyMethod(typeof(SurvivabilityPatches), prefix),
                    finalizer: finalizer == null
                        ? null
                        : new HarmonyMethod(typeof(SurvivabilityPatches), finalizer));
                PatchStats.Track(harmony, target, prefix);
            }
            catch (Exception ex)
            {
                PatchStats.MarkFailed(target, prefix, ex.Message);
                Plugin.Log.LogError(
                    $"[PLATE] Survivability: failed to patch {target.Name}: {ex}");
            }
        }
    }
}
