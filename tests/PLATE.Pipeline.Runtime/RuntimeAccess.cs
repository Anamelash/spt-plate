using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using EFT.Ballistics;

namespace PLATE.Pipeline.Runtime
{
    // Reflection is only the access boundary to the installed production assembly.
    // No patch callback is invoked directly and no production method is replaced.
    internal static class RuntimeAccess
    {
        private static readonly Assembly Client = typeof(PLATE.Client.Plugin).Assembly;
        internal static Type Type(string name) => Client.GetType("PLATE.Client." + name, true);

        internal static object Call(string type, string method, params object[] args)
        {
            var target = Type(type).GetMethod(method,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (target == null) throw new MissingMethodException(type, method);
            try { return target.Invoke(null, args); }
            catch (TargetInvocationException ex) { throw ex.InnerException ?? ex; }
        }

        internal static object Field(string type, string name) =>
            Type(type).GetField(name, BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Static)?.GetValue(null);

        internal static void SetState(Shot shot, float x, float yaw)
        {
            Call("Ballistics.ProjectileState", "SetX", shot, x);
            Call("Ballistics.ProjectileState", "SetYaw", shot, yaw);
        }

        internal static bool HasState(string method, Shot shot)
        {
            return (bool)Call("Ballistics.ProjectileState", method, shot, 0f);
        }

        internal static void Paid(Shot shot, string item) =>
            Call("Ballistics.ProjectileState", "MarkPanelPaid", shot, item);
        internal static bool IsPaid(Shot shot, string item) =>
            (bool)Call("Ballistics.ProjectileState", "IsPanelPaid", shot, item);
    }

    internal sealed class RuntimeSettings : IDisposable
    {
        private readonly List<Action> _restore = new List<Action>();
        private readonly HashSet<ConfigFile> _files = new HashSet<ConfigFile>();

        internal RuntimeSettings()
        {
            Set("BallisticsEnabled", true);
            Set("PhysDamageModel", true);
            Set("PhysArmorModel", true);
            Set("FragRescale", true);
            Set("TissueSpread", 0f);
            Set("YawSpreadSigma", 0f);
            Set("ZoneShiftMm", 0f);
            Set("BoneChanceForearm", 0f);
            Set("BoneChanceUpperArm", 0f);
            Set("BoneChanceThigh", 0f);
            Set("BoneChanceCalf", 0f);
            Set("FragEnergyShare", 0.4f);
        }

        internal void Set(string name, object value, bool optional = false)
        {
            var entry = RuntimeAccess.Field("PlateClientConfig", name) as ConfigEntryBase;
            if (entry == null)
            {
                if (optional) return;
                throw new MissingFieldException("PlateClientConfig", name);
            }
            if (_files.Add(entry.ConfigFile))
            {
                var save = entry.ConfigFile.SaveOnConfigSet;
                _restore.Add(() => entry.ConfigFile.SaveOnConfigSet = save);
                entry.ConfigFile.SaveOnConfigSet = false;
            }
            var original = entry.BoxedValue;
            _restore.Add(() => entry.BoxedValue = original);
            entry.BoxedValue = value;
        }

        public void Dispose()
        {
            for (var i = _restore.Count - 1; i >= 0; --i) _restore[i]();
        }
    }
}
