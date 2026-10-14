using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using BepInEx;
using BepInEx.Configuration;
using Comfort.Common;
using EFT;
using EFT.Ballistics;
using HarmonyLib;
using Newtonsoft.Json;
using PLATE.Client;
using UnityEngine;

namespace PLATE.Pipeline.Runtime
{
    [BepInPlugin("com.anamelash.plate.pipeline-tests", "PLATE pipeline runtime tests", "1.0.0")]
    [BepInDependency(PLATE.Client.Plugin.Guid)]
    public sealed class Plugin : BaseUnityPlugin
    {
        private ConfigEntry<bool> _enabled;
        private RuntimeReport _report;
        private bool _running;
        private string _reportPath;

        private void Awake()
        {
            _enabled = Config.Bind("Tests", "Enabled", false,
                "Opt-in diagnostic module. F10 runs isolated Unity Shot checks; F11 writes observations from real raid hits.");
            _report = NewReport();
            _reportPath = Path.Combine(BepInEx.Paths.PluginPath, "PLATE.Pipeline.Tests", "results",
                "pipeline-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + ".json");
            LiveObserver.Install(new Harmony("com.anamelash.plate.pipeline-tests.observer"), _report);
            Logger.LogInfo("Runtime tests compiled against real game methods. Disabled by default. No cases passed merely by loading.");
        }

        private void Update()
        {
            LiveObserver.Enabled = _enabled.Value && !_running;
            if (!_enabled.Value || _running) return;
            if (Input.GetKeyDown(KeyCode.F10)) RunControlled();
            if (Input.GetKeyDown(KeyCode.F11)) Save();
        }

        private void RunControlled()
        {
            if (Singleton<GameWorld>.Instance == null)
            {
                Logger.LogWarning("NOT RUN: a running offline raid is required for native Unity collision and trajectory calls.");
                return;
            }
            var required = new[] { PatchTargets.Bullet_Create, PatchTargets.Bullet_Overpenetrate,
                PatchTargets.Bullet_Fragment, PatchTargets.DamageInfo_CtorFromShot, PatchTargets.BodyPart_IsPenetrated };
            if (required.Any(m => m == null || Harmony.GetPatchInfo(m)?.Owners.Contains(PLATE.Client.Plugin.Guid) != true))
            {
                _report.ObserverErrors.Add("HARNESS_ERROR: required production PLATE patch missing; cannot attribute results to the model.");
                Save();
                return;
            }
            var woundType = RuntimeAccess.Type("Ballistics.AmmoDataCache");
            var wound = woundType.GetProperty("Wound", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            if (wound == null || !(bool)wound.GetType().GetProperty("Enabled").GetValue(wound))
            {
                _report.ObserverErrors.Add("HARNESS_ERROR: physical wound data unavailable or disabled; this is not a physics regression result.");
                Save();
                return;
            }
            _running = true;
            LiveObserver.Enabled = true;
            var random = UnityEngine.Random.state;
            try
            {
                foreach (var result in ControlledCases.Run())
                {
                    _report.Controlled.Add(result);
                    Logger.LogInfo(result.Status + " " + result.Test + ": " + result.Detail);
                }
            }
            catch (Exception ex) { _report.ObserverErrors.Add("controlled setup: " + ex); }
            finally
            {
                UnityEngine.Random.state = random;
                _running = false;
                LiveObserver.Enabled = _enabled.Value;
                Save();
            }
        }

        private void Save()
        {
            try
            {
                _report.Live = LiveContracts.Evaluate(_report.Events.Where(e => e.Scope == "raid").ToList()).ToList();
                Directory.CreateDirectory(Path.GetDirectoryName(_reportPath));
                var staging = _reportPath + ".tmp";
                File.WriteAllText(staging, JsonConvert.SerializeObject(_report, Formatting.Indented));
                if (File.Exists(_reportPath)) File.Delete(_reportPath);
                File.Move(staging, _reportPath);
                Logger.LogInfo($"Evidence: {_reportPath}; controlled={_report.Controlled.Count}, live assertions={_report.Live.Count}, " +
                    $"failures={_report.Controlled.Concat(_report.Live).Count(r => r.Status == "FAIL")}, " +
                    $"observer errors={_report.ObserverErrors.Count}. Unobserved scenarios are NOT RUN.");
            }
            catch (Exception ex) { Logger.LogError("cannot save test evidence: " + ex); }
        }

        private void OnDestroy()
        {
            LiveObserver.Enabled = false;
            if (_report != null && _enabled?.Value == true) Save();
        }

        private static RuntimeReport NewReport()
        {
            var game = typeof(Shot).Assembly;
            var client = typeof(PLATE.Client.Plugin).Assembly;
            return new RuntimeReport
            {
                CreatedUtc = DateTime.UtcNow.ToString("O"), GameAssembly = game.Location,
                ClientAssembly = client.Location, GameMvid = game.ManifestModule.ModuleVersionId.ToString(),
                ClientMvid = client.ManifestModule.ModuleVersionId.ToString(),
                GameSha256 = Hash(game.Location), ClientSha256 = Hash(client.Location),
            };
        }

        private static string Hash(string path)
        {
            using (var stream = File.OpenRead(path))
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
        }
    }
}
