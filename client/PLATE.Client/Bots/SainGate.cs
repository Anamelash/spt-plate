using System;
using System.Reflection;
using EFT;
using HarmonyLib;

namespace PLATE.Client.Bots
{
    /// <summary>
    /// The one thing the layer has to tell SAIN, through reflection so SAIN stays optional.
    ///
    /// SAIN writes its active layer only from inside its own layers' activity check, and
    /// BigBrain stops asking that check as soon as a higher layer — ours — answers yes. Left
    /// alone, SAIN therefore keeps believing its layer runs: its mover, aiming and pose keep
    /// ticking over our decision, and its patches keep the game's own mover switched off, so a
    /// bot told to run for cover by us stands still while SAIN shoots through it. Setting its
    /// active layer to None is what SAIN itself does when its layers lose the brain: on its
    /// next tick it stops its mover, drops its action and lets the game's mover work. When our
    /// layer lets go, BigBrain asks SAIN again and SAIN takes its bot back on its own.
    /// (BOT-SELF-PRESERVATION §3.4, checked against SAIN 4.5.1.)
    /// </summary>
    internal static class SainGate
    {
        private static bool _resolved;
        private static MethodInfo _getSain;
        private static PropertyInfo _activeLayer;
        private static object _none;

        /// <summary>SAIN is installed and every member the gate needs was found.</summary>
        public static bool Ready
        {
            get
            {
                Resolve();
                return _getSain != null && _activeLayer != null && _none != null;
            }
        }

        /// <summary>SAIN is installed but a member the gate needs is missing: worth a warning.</summary>
        public static bool Broken =>
            AccessTools.TypeByName("SAIN.SAINEnableClass") != null && !Ready;

        /// <summary>One line for the log at start: what was found, or why the gate is off.</summary>
        public static string Describe()
        {
            Resolve();
            if (AccessTools.TypeByName("SAIN.SAINEnableClass") == null)
            {
                return "SAIN not installed";
            }

            return Ready
                ? "SAIN found, layer gate ready"
                : "SAIN found but its layer gate members are not — SAIN bots will fight our layer " +
                  $"(GetSAIN {(_getSain != null ? "ok" : "missing")}, ActiveLayer " +
                  $"{(_activeLayer != null ? "ok" : "missing")}, None {(_none != null ? "ok" : "missing")})";
        }

        private static void Resolve()
        {
            if (_resolved)
            {
                return;
            }

            _resolved = true;
            try
            {
                var enable = AccessTools.TypeByName("SAIN.SAINEnableClass");
                var component = AccessTools.TypeByName("SAIN.Components.BotComponent");
                var layers = AccessTools.TypeByName("SAIN.Models.Enums.ESAINLayer");
                if (enable == null || component == null || layers == null)
                {
                    return;
                }

                _getSain = AccessTools.Method(enable, "GetSAIN",
                    new[] { typeof(string), component.MakeByRefType() });
                _activeLayer = AccessTools.Property(component, "ActiveLayer");
                _none = Enum.Parse(layers, "None");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[PLATE] SAIN gate not resolved: {ex.Message}");
                _getSain = null;
            }
        }

        /// <summary>
        /// Tells SAIN its layer is not running for this bot. Cheap and idempotent — the layer
        /// calls it on entry and then periodically, since nothing guarantees SAIN does not
        /// write its own value back in between.
        /// </summary>
        public static void Release(BotOwner owner)
        {
            if (!Ready || owner?.ProfileId == null)
            {
                return;
            }

            try
            {
                var args = new object[] { owner.ProfileId, null };
                if (!(bool)_getSain.Invoke(null, args) || args[1] == null)
                {
                    return; // SAIN is not running this bot
                }

                var current = _activeLayer.GetValue(args[1]);
                if (!Equals(current, _none))
                {
                    _activeLayer.SetValue(args[1], _none);
                }
            }
            catch (Exception ex)
            {
                if (!_warned)
                {
                    _warned = true;
                    Plugin.Log.LogWarning($"[PLATE] SAIN gate failed: {ex.Message}");
                }
            }
        }

        private static bool _warned;

        private static bool _personalityResolved;
        private static MethodInfo _personality;

        /// <summary>
        /// SAIN's personality for this bot (Rat, GigaChad, …) through its public interop
        /// (<c>SAINExternal.GetPersonality</c>); empty without SAIN or when SAIN does not run
        /// the bot.
        /// </summary>
        public static string Personality(BotOwner owner)
        {
            if (!_personalityResolved)
            {
                _personalityResolved = true;
                try
                {
                    var external = AccessTools.TypeByName("SAIN.Interop.SAINExternal");
                    _personality = external == null
                        ? null
                        : AccessTools.Method(external, "GetPersonality", new[] { typeof(BotOwner) });
                }
                catch
                {
                    _personality = null;
                }
            }

            if (_personality == null || owner == null)
            {
                return string.Empty;
            }

            try
            {
                return _personality.Invoke(null, new object[] { owner }) as string ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }
    }
}
