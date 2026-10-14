using System;
using System.IO;
using System.Linq;
using EFT.Ballistics;
using Newtonsoft.Json;
using PLATE.Pipeline.Runtime;
using Xunit;

namespace PLATE.Tests
{
    // These tests consume an evidence artifact produced by the game-side probes.
    // They deliberately do not synthesize a passing trace or call the test validator
    // with hand-written "game" results. Without Unity evidence they explicitly SKIP.
    public sealed class PipelineEvidenceFactAttribute : FactAttribute
    {
        public PipelineEvidenceFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PLATE_PIPELINE_REPORT")))
                Skip = "NOT RUN: PLATE_PIPELINE_REPORT must name evidence captured inside EFT/Unity; desktop CLR cannot execute this pipeline.";
        }
    }

    public sealed class PipelineEvidenceTests : IClassFixture<GameFixture>
    {
        public PipelineEvidenceTests(GameFixture game)
        {
            if (!game.Available) throw new InvalidOperationException("The configured game assembly is required.");
        }

        private static RuntimeReport Read()
        {
            var path = Environment.GetEnvironmentVariable("PLATE_PIPELINE_REPORT");
            Assert.True(File.Exists(path), "Missing actual Unity evidence: " + path);
            var report = JsonConvert.DeserializeObject<RuntimeReport>(File.ReadAllText(path));
            Assert.NotNull(report);
            Assert.Equal(1, report.Schema);
            Assert.Equal(typeof(Shot).Assembly.ManifestModule.ModuleVersionId.ToString(), report.GameMvid);
            Assert.Equal(typeof(PLATE.Client.Plugin).Assembly.ManifestModule.ModuleVersionId.ToString(), report.ClientMvid);
            Assert.Equal("original EFT methods + installed PLATE Harmony hooks", report.Provenance);
            Assert.Empty(report.ObserverErrors);
            Assert.Equal(0, report.DroppedEvents);
            return report;
        }

        [PipelineEvidenceFact]
        public void Controlled_cases_execute_real_ctor_spawn_gate_and_collision_methods()
        {
            var report = Read();
            Assert.True(report.Controlled.Count >= 32, "F10 controlled run is missing or incomplete.");
            var observed = report.Events.Where(e => e.Scope?.StartsWith("controlled/", StringComparison.Ordinal) == true).ToList();
            foreach (var kind in new[] { "create", "damage-ctor", "body-gate", "collision", "dispatch" })
                Assert.Contains(observed, e => e.Kind == kind);
            Assert.DoesNotContain(report.Controlled, r => r.Status == "HARNESS_ERROR");
        }

        [PipelineEvidenceFact]
        public void Plate_only_contacts_do_not_create_wounds_before_flesh()
        {
            var report = Read();
            var observations = report.Events.Where(e => e.Kind == "damage-ctor" && e.Plate).ToList();
            Assert.NotEmpty(observations);
            foreach (var e in observations)
                Assert.True(e.Damage == 0, $"TC-197 event {e.Ordinal}: plate wound={e.Damage:R} before flesh entry.");
        }

        [PipelineEvidenceFact]
        public void Plate_children_start_at_rear_surface_with_post_armor_state()
        {
            var report = Read();
            var checks = report.Controlled.Where(r => r.Test.StartsWith("plate exit origin") ||
                r.Test.StartsWith("oblique plate origin") || r.Test.StartsWith("plate does not charge tissue")).ToList();
            Assert.True(checks.Count >= 9, "The native plate origin/residual matrix was not executed.");
            foreach (var check in checks) Assert.True(check.Status == "PASS", check.Test + ": " + check.Detail);
        }

        [PipelineEvidenceFact]
        public void Pierced_plate_passage_is_not_cancelled_by_future_tissue_depth()
        {
            var checks = Read().Controlled.Where(r => r.Test == "plate passage does not depend on future tissue depth").ToList();
            Assert.NotEmpty(checks);
            foreach (var check in checks) Assert.True(check.Status == "PASS", check.Detail);
        }

        [PipelineEvidenceFact]
        public void First_and_far_ticks_use_the_formed_residual_trajectory()
        {
            var checks = Read().Controlled.Where(r => r.Test.StartsWith("body flight retains exit speed")).ToList();
            Assert.True(checks.Count >= 3, "The first/far tick matrix was not executed.");
            foreach (var check in checks) Assert.True(check.Status == "PASS", check.Test + ": " + check.Detail);
        }

        [PipelineEvidenceFact]
        public void Actual_fragment_spawner_conserves_the_allocated_mass_and_builds_fragment_tables()
        {
            var checks = Read().Controlled.Where(r => r.Test.StartsWith("fragment budget N=")).ToList();
            Assert.True(checks.Count >= 3, "The real fragment-spawner matrix was not executed.");
            foreach (var check in checks) Assert.True(check.Status == "PASS", check.Test + ": " + check.Detail);
        }

        [PipelineEvidenceFact]
        public void Actual_create_clears_reused_object_even_with_identical_seed()
        {
            var checks = Read().Controlled.Where(r => r.Test == "reuse with identical seed clears barrier state").ToList();
            Assert.NotEmpty(checks);
            foreach (var check in checks) Assert.True(check.Status == "PASS", check.Detail);
        }

        [PipelineEvidenceFact]
        public void Real_raid_observations_include_armor_and_actual_health_delivery()
        {
            var observed = Read().Events.Where(e => e.Scope == "raid").ToList();
            foreach (var kind in new[] { "armor-decision", "armor-apply", "damage-ctor", "health-delivery", "health-return" })
                Assert.Contains(observed, e => e.Kind == kind);
        }

        [PipelineEvidenceFact]
        public void Actual_raid_layer_and_health_contracts_hold()
        {
            var observed = Read().Events.Where(e => e.Scope == "raid").ToList();
            Assert.NotEmpty(observed);
            var checks = LiveContracts.Evaluate(observed).ToList();
            Assert.NotEmpty(checks);
            foreach (var check in checks) Assert.True(check.Status == "PASS", check.Test + ": " + check.Detail);
        }

        [PipelineEvidenceFact]
        public void Extended_BABT_does_not_deliver_transfer_estimate_fallback()
        {
            var report = Read();
            Assert.Contains(report.Events, e => e.Scope == "raid" && e.Kind == "health-delivery" && e.Blunt.HasValue);
            Assert.DoesNotContain(report.Events, e => e.Kind == "babt-fallback" && e.BabtMode == "Extended");
        }
    }
}
