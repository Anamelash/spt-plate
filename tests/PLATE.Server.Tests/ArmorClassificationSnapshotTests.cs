using System.Text;
using System.Text.Json;
using PLATE.Server.Services;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using Xunit;

namespace PLATE.Server.Tests;

/// <summary>
/// Every armour template of the installed game, classified, against a committed
/// snapshot. The classifier reads three signs — the parent node, the zones, the name —
/// with a precedence between them, and a change to that precedence once turned 26
/// plate-carrier panels into plates: they lost their soft construction and every hit on
/// them bruised nothing, found only in a raid. The snapshot turns that into a diff before
/// the raid. Skipped without the game; with the snapshot file absent it is recorded and
/// the test fails once so the recording is looked at and committed.
/// </summary>
public class ArmorClassificationSnapshotTests
{
    private const string ItemsPath = @"SPT_Runtime\SPT_Data\database\templates\items.json";
    private const string SnapshotName = "armor-classification.snapshot.txt";

    [Fact]
    public void Every_armour_template_of_the_installed_game_classifies_as_recorded()
    {
        var items = System.IO.Path.Combine(GameDir.Path, ItemsPath);
        if (!File.Exists(items))
        {
            return; // no game: nothing to classify
        }

        var lines = new List<string>();
        using (var document = JsonDocument.Parse(File.ReadAllText(items)))
        {
            foreach (var entry in document.RootElement.EnumerateObject())
            {
                var template = entry.Value;
                if (!template.TryGetProperty("_props", out var props)) continue;
                var bodyZones = Zones(props, "armorColliders");
                var plateZones = Zones(props, "armorPlateColliders");
                var parent = template.TryGetProperty("_parent", out var p) ? p.GetString() ?? "" : "";
                var armourNode = parent == ArmorNormalizer.ArmorPlateClassId ||
                                 parent == ArmorNormalizer.BuiltInInsertsClassId;
                if (bodyZones.Length == 0 && plateZones.Length == 0 && !armourNode) continue;

                var name = template.TryGetProperty("_name", out var n) ? n.GetString() ?? "" : "";
                var item = new TemplateItem
                {
                    Id = new MongoId(entry.Name),
                    Name = name,
                    Parent = parent.Length == 24 ? new MongoId(parent) : default,
                    Properties = new TemplateItemProperties
                    {
                        ArmorColliders = bodyZones,
                        ArmorPlateColliders = plateZones,
                    },
                };
                lines.Add($"{entry.Name}\t{name}\t{ArmorNormalizer.Classify(item)}");
            }
        }
        lines.Sort(StringComparer.Ordinal);
        Assert.NotEmpty(lines);

        var snapshotPath = System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", SnapshotName);
        var sourcePath = System.IO.Path.GetFullPath(System.IO.Path.Combine(AppContext.BaseDirectory,
            "..", "..", "Fixtures", SnapshotName));
        if (!File.Exists(snapshotPath) && !File.Exists(sourcePath))
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(sourcePath)!);
            File.WriteAllLines(sourcePath, lines, new UTF8Encoding(false));
            Assert.Fail($"No classification snapshot was committed; one has been recorded at {sourcePath} " +
                        $"({lines.Count} templates). Read it, then commit it.");
        }

        var recorded = File.ReadAllLines(File.Exists(snapshotPath) ? snapshotPath : sourcePath)
            .Where(l => l.Length > 0).ToList();
        var recordedById = recorded.ToDictionary(l => l.Split('\t')[0], l => l);
        var nowById = lines.ToDictionary(l => l.Split('\t')[0], l => l);
        var changed = new List<string>();
        foreach (var (id, line) in nowById)
        {
            if (!recordedById.TryGetValue(id, out var was))
            {
                changed.Add("new: " + line);
            }
            else if (was != line)
            {
                changed.Add("was: " + was + "\n  now: " + line);
            }
        }
        foreach (var (id, line) in recordedById)
        {
            if (!nowById.ContainsKey(id)) changed.Add("gone: " + line);
        }

        Assert.True(changed.Count == 0,
            $"{changed.Count} armour template(s) classify differently from the snapshot:\n" +
            string.Join("\n", changed.Take(40)) +
            (changed.Count > 40 ? $"\n... and {changed.Count - 40} more" : "") +
            "\nIf the change is intended, re-record the snapshot (delete it and run the test).");
    }

    private static string[] Zones(JsonElement props, string field)
    {
        if (!props.TryGetProperty(field, out var zones) || zones.ValueKind != JsonValueKind.Array)
        {
            return [];
        }
        return zones.EnumerateArray().Select(z => z.GetString() ?? "").Where(z => z.Length > 0).ToArray();
    }
}
