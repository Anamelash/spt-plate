using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using PLATE.Client;

namespace PLATE.Tests
{
    /// <summary>
    /// Captures a real Assembly-CSharp/desktop-CLR incompatibility before Harmony
    /// touches each Player target. Unity's Mono accepts the game's unsealed
    /// DeltaTimeDelegate metadata; .NET Framework 4.8 rejects it while preparing an
    /// affected Player method, before any PLATE patch method is compiled.
    /// </summary>
    internal static class TestHostLimitations
    {
        private static readonly object Gate = new object();
        private static Dictionary<string, string> _playerBabtFailures;

        internal static IReadOnlyDictionary<string, string> PlayerBabtFailures
        {
            get
            {
                CapturePlayerBabtEvidence();
                return _playerBabtFailures;
            }
        }

        internal static void CapturePlayerBabtEvidence()
        {
            lock (Gate)
            {
                if (_playerBabtFailures != null)
                {
                    return;
                }

                var failures = new Dictionary<string, string>();
                Probe("ProceedDamageThroughArmorPostfix",
                    PatchTargets.Player_ProceedDamageThroughArmor, failures);
                Probe("ApplyDamageInfoPostfix",
                    PatchTargets.Player_ApplyDamageInfo, failures);
                Probe("ApplyShotBabtFinalizer",
                    PatchTargets.Player_ApplyShot, failures);
                // the hit ledger's effects window opens on the same target
                Probe("ledger:ApplyShotPrefix",
                    PatchTargets.Player_ApplyShot, failures);
                _playerBabtFailures = failures;
            }
        }

        private static Dictionary<string, string> _ledgerUiFailures;

        /// <summary>
        /// The hit ledger's UI targets are game widget methods whose bodies call Unity's
        /// engine (ECall) methods. The desktop CLR will not compile a method that calls
        /// an ECall outside a system module, so these cannot be detoured here — a fact
        /// about the original method, proven by preparing it raw, with no patch in sight.
        /// Keyed by the patch label the failure is reported under.
        /// </summary>
        internal static IReadOnlyDictionary<string, string> LedgerUiFailures
        {
            get
            {
                CaptureLedgerUiEvidence();
                return _ledgerUiFailures;
            }
        }

        internal static void CaptureLedgerUiEvidence()
        {
            lock (Gate)
            {
                if (_ledgerUiFailures != null)
                {
                    return;
                }

                var failures = new Dictionary<string, string>();
                ProbeEcall("ledger:HealthPanelShowPostfix", PatchTargets.HealthScreenPanel_Show,
                    failures);
                ProbeEcall("ledger:DamageIconShowPostfix", PatchTargets.DamageIcon_Show, failures);
                ProbeEcall("ledger:StashShowPostfix", PatchTargets.ComplexStashPanel_Show,
                    failures);
                ProbeEcall("ledger:StashClosePrefix", PatchTargets.ComplexStashPanel_Close,
                    failures);
                ProbeEcall("ledger:KillListShowPostfix", PatchTargets.KillList_Show, failures);
                ProbeEcall("ledger:KillRowShowPostfix", PatchTargets.KillListVictim_Show,
                    failures);
                ProbeEcall("ledger:ConfigurePostfix", PatchTargets.ItemUiContext_Configure,
                    failures);
                _ledgerUiFailures = failures;
            }
        }

        private static void ProbeEcall(string patchLabel, MethodBase target,
            IDictionary<string, string> failures)
        {
            var method = target as MethodInfo;
            if (method == null)
            {
                return;
            }

            try
            {
                RuntimeHelpers.PrepareMethod(method.MethodHandle);
            }
            catch (System.Security.SecurityException ex)
            {
                // the message is localised with the host; the word ECall is not
                if (ex.Message != null &&
                    ex.Message.IndexOf("ECall", StringComparison.Ordinal) >= 0)
                {
                    failures[patchLabel] = ex.GetType().FullName + ": " + ex.Message;
                }
            }
        }

        private static void Probe(string patchLabel, MethodBase target,
            IDictionary<string, string> failures)
        {
            var method = target as MethodInfo;
            if (method == null)
            {
                return;
            }

            try
            {
                RuntimeHelpers.PrepareMethod(method.MethodHandle);
            }
            catch (TypeLoadException ex)
            {
                if (ex.Message != null &&
                    ex.Message.IndexOf("DeltaTimeDelegate", StringComparison.Ordinal) >= 0)
                {
                    failures[patchLabel] = ex.GetType().FullName + ": " + ex.Message;
                }
            }
        }
    }
}
