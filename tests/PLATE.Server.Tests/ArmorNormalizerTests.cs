using System.Runtime.CompilerServices;
using PLATE.Server.Config;
using PLATE.Server.Services;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;
using System.Text.Json;
using Xunit;

namespace PLATE.Server.Tests;

/// <summary>
/// The normalizer's pass over a live database, where order matters in a way the
/// static helpers cannot see. Since the Br realignment the game class IS the GOST
/// class, and the label is derived rather than trusted: a published certificate
/// (Rating) outranks everything including downward to 0, a documented construction
/// earns its class against the standard's own rounds, and everything else carries
/// the game's label shifted onto the Br scale under the form's ceiling. These run
/// Run() itself because the static ClassCeiling tests stayed green through a real
/// ordering bug once already.
/// </summary>
public class ArmorNormalizerTests
{
    [Theory]
    // the passport outranks the game's label: the Maska-1Sch is old GOST class 2 = Br2
    [InlineData("maska1sha_level4_helmet_armor_top", ArmorMaterial.ArmoredSteel, 4,
        ArmorMaterial.ArmoredSteel, 2)]
    // ...and it outranks the material correction path too — the aventail the game
    // files under Combined at 5 is certified with its Br2 family
    [InlineData("item_equipment_helmet_lshz2dtm_aventail", ArmorMaterial.Combined, 5,
        ArmorMaterial.Aramid, 2)]
    // ...and it can hold a class the ceiling never could: the Vulkan-5 really is Br4
    [InlineData("lshz5_vulkan5_level5_helmet_armor_top", ArmorMaterial.Combined, 5,
        ArmorMaterial.Combined, 4)]
    // ...and it outranks the model downward to zero: the SSh-68 passport says
    // fragments, not bullets, whatever the model thinks 1.8 mm of steel holds
    [InlineData("ssh68_level3_helmet_armor_top", ArmorMaterial.ArmoredSteel, 3,
        ArmorMaterial.ArmoredSteel, 0)]
    // no product, no construction: the game's label shifts onto the Br scale — the
    // airsoft FAST replica the game calls class 1 is the anti-fragment tier, class 0
    [InlineData("tac_kek_fast_mt_level1_helmet_armor_top", ArmorMaterial.UHMWPE, 1,
        ArmorMaterial.UHMWPE, 0)]
    // a sewn package with no papers keeps the shifted Br2 its own construction holds
    // (the Gzhel's soft package has no published class)
    [InlineData("gjel_level3_soft_armor_front", ArmorMaterial.Aramid, 3,
        ArmorMaterial.Aramid, 2)]
    // the ceiling still guards the next rung: an unknown class-4 sewn package shifts
    // to Br3, but fabric stops at Br2
    [InlineData("unlisted_level4_soft_armor_front", ArmorMaterial.Aramid, 4,
        ArmorMaterial.Aramid, 2)]
    // ...and a passport independently fixes the THOR CRV panels at their NIJ IIIA /
    // Br2 rating
    [InlineData("thorcrv_level3_soft_armor_front", ArmorMaterial.Aramid, 3,
        ArmorMaterial.Aramid, 2)]
    // every Zhuk configuration uses the same Br1 fabric package; the 6a rating belongs
    // to its removable hard panels, not to the garment beneath them
    [InlineData("zhuk6_level3_soft_armor_front", ArmorMaterial.Aramid, 3,
        ArmorMaterial.Aramid, 1)]
    // ...and only a passport lifts past the shift: the Zhuk-3 is certified Br3, its
    // vanilla label read Br2 after the shift, and without the book's Rating the
    // downward-only rule had no way back up
    [InlineData("item_equipment_plate_granit4_zhukBr3_3class_front", ArmorMaterial.UHMWPE, 3,
        ArmorMaterial.UHMWPE, 3)]
    public void The_class_is_derived_rather_than_trusted(string itemName,
        ArmorMaterial gameMaterial, int gameClass,
        ArmorMaterial expectedMaterial, int expectedClass)
    {
        var (normalizer, item) = Fixture(itemName, gameMaterial, gameClass);

        normalizer.Run(new PlateServerConfig(), ModPath());

        Assert.Equal(expectedMaterial, item.Properties!.ArmorMaterial);
        Assert.Equal(expectedClass, (int)(item.Properties!.ArmorClass ?? 0));
    }

    /// <summary>
    /// A documented construction with no certificate earns its class from the
    /// standard's own rounds: the Korund-VM is 6.3 mm of 44S with a published alloy
    /// grade, and it holds every Бр4 cartridge at test velocity while the Бр5 pair
    /// beats it — which is exactly what its (deliberately unstated here) certificate
    /// says it does.
    /// </summary>
    [Fact]
    public void A_documented_construction_earns_its_class()
    {
        var (normalizer, item) = Fixture(
            "korund_level5_soft_armor_front", ArmorMaterial.ArmoredSteel, 5);

        normalizer.Run(new PlateServerConfig(), ModPath());

        Assert.Equal(4, (int)(item.Properties!.ArmorClass ?? 0));
    }

    /// <summary>
    /// And it earns only DOWNWARD: a lift is a certificate's to make, never the
    /// model's. The live case that forced the rule — the 6B2's 1.25 mm titanium
    /// panels, which the engine read a rifle class strong — has since gained its real
    /// passport, so the guard runs on a crafted twin of that construction: a thin
    /// titanium entry with no Rating, planted in the test's own copy of the book
    /// (Load reads the modPath file, and a loaded entry wins over the shipped ones).
    /// </summary>
    [Fact]
    public void The_model_never_lifts_a_class_on_its_own()
    {
        var path = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(), "plate-tests", "armor-normalizer-lift");
        Directory.CreateDirectory(path);
        File.WriteAllText(System.IO.Path.Combine(path, "ammo-reference.jsonc"),
            """
            {
              "ArmorPlates": {
                "liftbait": { "Prototype": "1.25 mm titanium over a package, no papers",
                              "Material": "Titan", "ThicknessMm": 1.25, "BackingMm": 7.6,
                              "Source": "test twin of the 6B2 construction" }
              },
              "Version": 9999
            }
            """);

        var (normalizer, item) = Fixture(
            "liftbait_level2_soft_armor_front", ArmorMaterial.Titan, 2);

        normalizer.Run(new PlateServerConfig(), path);

        Assert.True((int)(item.Properties!.ArmorClass ?? 0) <= 1,
            "a vanilla class-2 panel may keep Br1 or fall, but the model must not lift it");
    }

    /// <summary>
    /// The re-rating must not cost the item its construction: the documented
    /// thickness still comes through for the ballistic limit.
    /// </summary>
    [Fact]
    public void A_re_rated_helmet_keeps_its_documented_thickness()
    {
        var (normalizer, item) = Fixture(
            "ops_core_fastMT_level4_helmet_armor_top", ArmorMaterial.Combined, 4);

        normalizer.Run(new PlateServerConfig(), ModPath());

        Assert.Equal(ArmorMaterial.Aramid, item.Properties!.ArmorMaterial);
        Assert.Equal(6.43, normalizer.ThicknessByTemplate[item.Id], 3);
    }

    /// <summary>
    /// Zhuk-6a differs from the press vest in its hard panels, not in the aramid cover.
    /// Its passport therefore has to select the Br1 package even though the game stamps
    /// the built-in zones class 3.
    /// </summary>
    [Fact]
    public void Every_Zhuk_configuration_uses_the_same_class_one_fabric_package()
    {
        var (normalizer, item) = Fixture(
            "zhuk6_level3_soft_armor_front", ArmorMaterial.Aramid, 3);

        normalizer.Run(new PlateServerConfig(), ModPath());

        Assert.Equal(1, (int)(item.Properties!.ArmorClass ?? 0));
        Assert.Equal(5.5, normalizer.ThicknessByTemplate[item.Id], 1);
    }

    /// <summary>
    /// Fence's plate-existence table ships rungs 3..6 and FenceService indexes it by
    /// the plate's class directly — a Бр2 plate crashed the trader refresh. The
    /// extension gives every class 0..6 a rung, each missing one reading the nearest
    /// shipped rung's value, and touches nothing that exists.
    /// </summary>
    [Fact]
    public void The_fence_table_gains_a_rung_for_every_class_the_scale_knows()
    {
        var chances = new Dictionary<string, double>
        {
            ["3"] = 100, ["4"] = 87, ["5"] = 60, ["6"] = 15,
        };

        var added = ArmorNormalizer.ExtendFencePlateChances(chances);

        Assert.Equal(["0", "1", "2"], added);
        Assert.Equal(100, chances["0"]);
        Assert.Equal(100, chances["1"]);
        Assert.Equal(100, chances["2"]);
        Assert.Equal(87, chances["4"]);
        Assert.Equal(7, chances.Count);

        // and an empty table stays empty: there is no edge to extend
        var empty = new Dictionary<string, double>();
        Assert.Empty(ArmorNormalizer.ExtendFencePlateChances(empty));
        Assert.Empty(empty);
    }

    /// <summary>
    /// Running the pass twice must answer the same as running it once: the fallback
    /// shifts the game's label, and an unpinned second pass would shift the shifted.
    /// </summary>
    [Fact]
    public void A_second_pass_changes_nothing()
    {
        var (normalizer, item) = Fixture(
            "tac_kek_fast_mt_level1_helmet_armor_top", ArmorMaterial.UHMWPE, 1);

        normalizer.Run(new PlateServerConfig(), ModPath());
        var after = (int)(item.Properties!.ArmorClass ?? 0);
        normalizer.Run(new PlateServerConfig(), ModPath());

        Assert.Equal(after, (int)(item.Properties!.ArmorClass ?? 0));
    }

    [Fact]
    public void Armor_wire_reuses_plate_geometry_and_adds_only_babt_form_span_and_provenance()
    {
        var (normalizer, item) = Fixture(
            "item_equipment_plate_SAPI_AR500_legacy", ArmorMaterial.ArmoredSteel, 4);
        item.Properties!.Width = 2;
        item.Properties.Height = 3;

        normalizer.Run(new PlateServerConfig(), ModPath());

        using var json = JsonDocument.Parse(PLATE.Server.Routes.PlateArmorData.Json);
        var plate = json.RootElement.GetProperty("Plates").GetProperty(ItemId.ToString());
        Assert.Equal(6.35, plate.GetProperty("T").GetDouble(), 3);
        Assert.Equal("ArmoredSteel", plate.GetProperty("M").GetString());
        Assert.Equal("IsotropicPlate", plate.GetProperty("BabtForm").GetString());
        Assert.Equal(254, plate.GetProperty("BabtWidthMm").GetDouble());
        Assert.Equal(318, plate.GetProperty("BabtHeightMm").GetDouble());
        Assert.Equal("Estimated", plate.GetProperty("BabtGeometryStatus").GetString());
        Assert.Equal("Product", plate.GetProperty("ConstructionOrigin").GetString());

        var material = json.RootElement.GetProperty("Materials")
            .GetProperty("ArmoredSteel");
        Assert.Equal(1250, material.GetProperty("YieldMPa").GetDouble());
        Assert.Equal(210, material.GetProperty("YoungModulusGPa")
            .GetProperty("Value").GetDouble());
        Assert.Equal("Estimated", material.GetProperty("YoungModulusGPa")
            .GetProperty("Status").GetString());
        var numerics = json.RootElement.GetProperty("BabtNumerics");
        Assert.Equal(0.00002, numerics.GetProperty("TimeStepS")
            .GetProperty("Value").GetDouble());
        Assert.Equal("Estimated", numerics.GetProperty("MaximumRelativeEnergyError")
            .GetProperty("Status").GetString());
    }

    [Fact]
    public void Integrated_soft_wire_keeps_the_existing_package_density_and_form()
    {
        var (normalizer, item) = Fixture(
            "iotv_gen4_a_level3_soft_armor_front", ArmorMaterial.Aramid, 3);

        normalizer.Run(new PlateServerConfig(), ModPath());

        using var json = JsonDocument.Parse(PLATE.Server.Routes.PlateArmorData.Json);
        var plate = json.RootElement.GetProperty("Plates").GetProperty(ItemId.ToString());
        Assert.Equal(7.6, plate.GetProperty("T").GetDouble(), 3);
        Assert.Equal("SoftWoven", plate.GetProperty("BabtForm").GetString());
        Assert.Equal(0.4375, plate.GetProperty("P").GetDouble(), 4);
        Assert.Equal(254, plate.GetProperty("BabtWidthMm").GetDouble());
        Assert.Equal(305, plate.GetProperty("BabtHeightMm").GetDouble());
    }

    /// <summary>
    /// A rigid insert sewn into a soft-armour slot — the 6B5-15 ceramic front, the
    /// Kora-Kulon steel front — is cut to the same carrier pocket as a woven pack, so it
    /// gets the same estimated span. Without one it had no area, no mass and no
    /// mechanical BABT response: 46 refusals in one raid were these four templates.
    /// </summary>
    [Theory]
    [InlineData("6b5-15_level4_soft_armor_front", ArmorMaterial.Ceramic, 4, "BrittleFace", 254, 305)]
    [InlineData("kora_kulon_level3_soft_armor_front", ArmorMaterial.ArmoredSteel, 3, "IsotropicPlate", 254, 305)]
    [InlineData("6b3TM_level2_soft_armor_groin_back", ArmorMaterial.Titan, 2, "IsotropicPlate", 203, 152)]
    public void Integrated_hard_inserts_get_the_carrier_cut_as_their_span(string itemName,
        ArmorMaterial material, int cls, string form, double widthMm, double heightMm)
    {
        var (normalizer, _) = Fixture(itemName, material, cls);

        normalizer.Run(new PlateServerConfig(), ModPath());

        using var json = JsonDocument.Parse(PLATE.Server.Routes.PlateArmorData.Json);
        var plate = json.RootElement.GetProperty("Plates").GetProperty(ItemId.ToString());
        Assert.Equal(form, plate.GetProperty("BabtForm").GetString());
        Assert.Equal(widthMm, plate.GetProperty("BabtWidthMm").GetDouble());
        Assert.Equal(heightMm, plate.GetProperty("BabtHeightMm").GetDouble());
        Assert.Equal("Estimated", plate.GetProperty("BabtGeometryStatus").GetString());
    }

    private static readonly MongoId ItemId = new("6f0000000000000000000001");

    /// <summary>A database with a single armour zone item wearing the game's numbers.</summary>
    private static (ArmorNormalizer Normalizer, TemplateItem Item) Fixture(
        string itemName, ArmorMaterial material, int cls)
    {
        var item = new TemplateItem
        {
            Id = ItemId,
            Name = itemName,
            Properties = new TemplateItemProperties
            {
                ArmorMaterial = material,
                ArmorClass = cls,
            },
        };

        var items = new Dictionary<MongoId, TemplateItem> { [ItemId] = item };
        var templateTable = (TemplateTable)RuntimeHelpers.GetUninitializedObject(typeof(TemplateTable));
        typeof(TemplateTable).GetProperty(nameof(TemplateTable.Items))!.SetValue(templateTable, items);

        var normalizer = new ArmorNormalizer(
            templateTable,
            new ReferenceBook(new TestLogger<ReferenceBook>()),
            new TestLogger<ArmorNormalizer>());

        return (normalizer, item);
    }

    /// <summary>Somewhere for the shipped reference book to be written to and read back.</summary>
    private static string ModPath()
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "plate-tests", "armor-normalizer");
        Directory.CreateDirectory(path);
        return path;
    }
}
