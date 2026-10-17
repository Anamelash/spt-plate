using System;
using System.Reflection;
using HarmonyLib;

namespace PLATE.Client.Patches
{
    /// <summary>
    /// The perf trace's clocks on the hit path: the whole ballistic tick, and each
    /// Player.ApplyShot from before the first hook on it to after the last — the game's own
    /// handling and every mod's hooks inside it. Read-only, and nothing but a flag check
    /// while the trace is off; applied always, because the trace is switched live.
    /// </summary>
    internal static class PerfPatches
    {
        public static void Apply(Harmony harmony)
        {
            Patch(harmony, PatchTargets.BallisticsCalculator_ManualUpdate,
                nameof(TickPrefix), nameof(TickFinalizer));
            Patch(harmony, PatchTargets.Player_ApplyShot,
                nameof(ShotPrefix), nameof(ShotFinalizer));
        }

        private static void Patch(Harmony harmony, MethodBase target, string prefix, string finalizer)
        {
            var label = "perf:" + prefix;
            if (target == null)
            {
                PatchStats.MarkFailed(null, label, "target not resolved");
                Plugin.Log.LogWarning($"[PLATE] Perf trace: target for {label} not resolved");
                return;
            }

            try
            {
                harmony.Patch(target,
                    prefix: new HarmonyMethod(typeof(PerfPatches), prefix) { priority = Priority.First },
                    finalizer: new HarmonyMethod(typeof(PerfPatches), finalizer) { priority = Priority.Last });
                PatchStats.MarkApplied(target, label);
            }
            catch (Exception ex)
            {
                PatchStats.MarkFailed(target, label, ex.Message);
                Plugin.Log.LogWarning($"[PLATE] Perf trace: failed to patch {target.Name}: {ex.Message}");
            }
        }

        private static void TickPrefix(out long __state)
        {
            __state = PerfTrace.Begin();
        }

        private static void TickFinalizer(long __state)
        {
            if (__state != 0L)
            {
                PerfTrace.CountTick(PerfTrace.End("ballistics.tick", __state));
            }
        }

        private static void ShotPrefix(out long __state)
        {
            __state = PerfTrace.Begin();
        }

        private static void ShotFinalizer(long __state)
        {
            if (__state != 0L)
            {
                PerfTrace.CountHit(PerfTrace.End("hit.applyshot", __state));
            }
        }
    }
}
