using System.Text;
using System.Text.RegularExpressions;
using PLATE.Server.Config;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Common.Models.Logging;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace PLATE.Server.Services;

/// <summary>
/// Armour construction: matches the armour in the database against the reference book
/// of real products and reports what is covered.
///
/// The game describes armour by a class number and a material. The class is a
/// consequence of the construction rather than its cause, and the one physical
/// quantity that decides everything — how thick the hard element actually is — exists
/// nowhere in the data. This pass is where that gets attached, keyed by the product
/// the item is modelled on rather than by its class.
///
/// For now it only corrects materials that are wrong and writes the coverage report;
/// the thickness it resolves is what the ballistic-limit model will consume.
/// </summary>
[Injectable]
public class ArmorNormalizer(
    TemplateTable templateTable,
    ReferenceBook referenceBook,
    ISptLogger<ArmorNormalizer> logger)
{
    /// <summary>One-line result for the startup summary; null if the module did not run.</summary>
    public string? Summary { get; private set; }

    /// <summary>Resolved thickness per armour template id — what the ballistic limit runs on.</summary>
    public IReadOnlyDictionary<string, double> ThicknessByTemplate => _thickness;

    private readonly Dictionary<string, double> _thickness = new();

    /// <summary>
    /// Resolved density per armour template id, where the entry states one. This is the
    /// density-of-form finding carried through to the client: a sewn package is 0.63
    /// g/cm³ against aramid's own 1.44, so 44% of it is fibre and only that fraction
    /// does any work. Without it every vest package in the game reads as solid aramid.
    /// </summary>
    private readonly Dictionary<string, double> _density = new();

    /// <summary>
    /// Fibre backing behind the face, per item: thickness in mm and the material key.
    /// Only items whose book entry states a backing appear here.
    /// </summary>
    private readonly Dictionary<string, (double Mm, string Material)> _backing = new();

    /// <summary>
    /// Per-item alloy, where the product names one the game's material cannot express.
    /// Keyed by item id, same as the tables above.
    /// </summary>
    private readonly Dictionary<string, (double Shear, double Yield, double Hv)> _grade = new();

    private sealed record BabtMetadata(string Form, string BackingForm, double WidthMm,
        double HeightMm, string GeometryStatus, string GeometrySource,
        string ConstructionOrigin, string ConstructionSource, string Kind);

    /// <summary>
    /// Per-item bridge from the established penetration construction to BABT. It adds
    /// form and reduced spans, while thickness, density, backing and grade remain in
    /// their existing tables.
    /// </summary>
    private readonly Dictionary<string, BabtMetadata> _babtMetadata = new();

    /// <summary>
    /// Explicit BABT assemblies per item. This table is deliberately independent of
    /// _thickness: a value inferred for penetration from mass or class is not evidence
    /// for plate dimensions, support, laminate coupling or rear-face deflection.
    /// </summary>
    private readonly Dictionary<string, (string Key, ReferenceBook.BabtConstructionRef Profile)> _babt = new();

    /// <summary>How many items carried a class their construction cannot hold.</summary>
    private int _reRated;

    /// <summary>
    /// The class each item wore when this normalizer first saw it. The fallback path
    /// shifts the game's label onto the Br scale, and shifting an already-shifted
    /// label would walk it down one per pass — this pins the pass to the original,
    /// keeping Run idempotent the way the rest of the normalizer is.
    /// </summary>
    private readonly Dictionary<string, int> _declared = new();

    private int Declared(string itemId, int cls)
    {
        if (!_declared.TryGetValue(itemId, out var d))
        {
            _declared[itemId] = d = cls;
        }

        return d;
    }

    /// <summary>
    /// "6b5-16_level3_soft_armor_front" and "granit4_5class_back" both name a product.
    /// No word boundary after the marker: what follows it is an underscore, which is a
    /// word character, so \b never matches there and the cut silently never happens.
    /// </summary>
    private static readonly Regex ProductCut =
        new(@"_(level\d+|\d+\s*class).*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>
    /// Plate face area by inventory footprint, mm². The grid is the only size the game
    /// carries, so it maps onto the standard plate sizes it is drawn from: a side plate,
    /// a square plate, a SAPI-sized one. Only used to turn mass into thickness, and a
    /// plate that lands in the wrong bucket is off by the ratio of two real plate sizes,
    /// not by an order of magnitude.
    /// </summary>
    private static readonly Dictionary<string, double> PlateAreaMm2 = new()
    {
        ["1x1"] = 152 * 152.0,  // small square insert
        ["2x1"] = 203 * 152.0,  // side plate, 8x6 in
        ["2x2"] = 254 * 254.0,  // 10x10 in
        ["2x3"] = 254 * 318.0,  // 10x12.5 in, SAPI cut
    };

    /// <summary>Where an item's construction came from, in descending order of trust.</summary>
    private enum Origin
    {
        /// <summary>The real product, from published specifications.</summary>
        Product,

        /// <summary>The reference construction for its material and rating.</summary>
        Reference,

        /// <summary>Worked out from the item's own mass.</summary>
        Mass,

        /// <summary>Nothing applied; it behaves exactly as the game shipped it.</summary>
        None,
    }

    /// <summary>
    /// What kind of armour an item is. The four are made by different people out of
    /// different things — a helmet shell, a rifle plate, the package sewn into a
    /// carrier, and a mask or a pair of glasses — and reading them apart is the only
    /// way to see which of them the reference book still has nothing real to say about.
    /// </summary>
    public enum Kind
    {
        Helmet,
        Plate,
        VestComponent,
        Other,
    }

    private sealed class Row
    {
        public required string Product;
        public required string Material;
        public Kind Kind;
        public int Class;
        public int Zones;
        public double ThicknessMm;
        public string Prototype = "";
        public string Source = "";
        public string MaterialWas = "";
        public Origin From = Origin.None;

        /// <summary>Which reference answered, e.g. "Aramid/2". Empty unless From is Reference.</summary>
        public string ReferenceKey = "";

        /// <summary>Rating the item shipped with, when the material's ceiling took it down.</summary>
        public int CappedFrom;

        /// <summary>What the search for this one turned up, when it was not a figure.</summary>
        public string Note = "";
    }

    /// <summary>A reference entry together with the key that found it, for the report.</summary>
    private sealed record Resolved(ReferenceBook.ArmorPlateRef Ref, string Key);

    public void Run(PlateServerConfig cfg, string modPath)
    {
        _thickness.Clear();
        _density.Clear();
        _backing.Clear();
        _grade.Clear();
        _babt.Clear();
        _babtMetadata.Clear();
        var items = templateTable.Items;
        if (items == null)
        {
            logger.Error("[PLATE] ArmorNormalizer: item DB unavailable");
            return;
        }

        var reference = referenceBook.Load(modPath);
        if (reference.ArmorMaterials.Count == 0)
        {
            logger.Error("[PLATE] ArmorNormalizer: no material reference data, skipped");
            return;
        }

        // what a card weight is worth here: another mod may have rescaled every card
        var massScale = items.TryGetValue(MassAnchor.GearTpl, out var anchor)
            ? MassAnchor.Scale(anchor.Properties?.Weight ?? 0, MassAnchor.GearKg)
            : 1;

        var known = new Dictionary<string, Row>();
        var unknown = new Dictionary<string, Row>();

        foreach (var item in items.Values)
        {
            var p = item.Properties;
            var material = p?.ArmorMaterial?.ToString();
            if (p == null || string.IsNullOrEmpty(material) || (p.ArmorClass ?? 0) <= 0)
            {
                continue;
            }

            // no documented product, but a plate carries its own mass, and mass over
            // density over face area is a thickness. Most of the armour here is invented
            // for the game and has no specification to look up — this is the only honest
            // number available for it, and it is still physics rather than a guess
            var itemName = item.Name ?? "";
            if (IsTemplate(itemName))
            {
                continue;
            }
            var kind = Classify(item);

            var product = Product(itemName);
            var spec = ProductSpec(reference, itemName, product, out var specKey);
            var babt = BabtSpec(reference, itemName, product);
            if (babt != null)
            {
                _babt[item.Id] = babt.Value;
            }
            var cls = (int)(p.ArmorClass ?? 0);

            // an entry with no thickness is not a documented product — the maker says
            // what it stops, or what it is made of, and nothing about how much of it
            // there is. Both are still worth more than the game's own answer: the
            // reference is read at their rating, and out of their material
            var stated = spec is { ThicknessMm: <= 0 } ? spec : null;
            spec = stated == null ? spec : null;

            // the game is right about the material far more often than not, so this
            // corrects the exceptions rather than overriding everything. Whichever
            // kind of entry answered, the correction has to land before the ceiling
            // below reads the material: a shell the game files under Combined is the
            // aramid the book says it is, and it caps like aramid
            var corrected = stated ?? spec;
            var was = "";
            if (corrected != null && corrected.Material.Length > 0 && corrected.Material != material)
            {
                was = material;
                material = corrected.Material;
                p.ArmorMaterial = Enum.TryParse<SPTarkov.Server.Core.Models.Enums.ArmorMaterial>(
                    material, out var known2) ? known2 : p.ArmorMaterial;
            }

            // A class is a Br number now, and the label is derived rather than trusted:
            // the game's own scale ran one rung high — its 2..6 stood for Бр1..Бр5,
            // with class 1 an anti-fragment tier below every standard, and that tier is
            // class 0 here. Three answers, in descending order of trust. A published
            // certificate (Rating, already in Br terms) outranks everything, in both
            // directions — down to 0 (the SSh-68 is rated for fragments whatever the
            // model thinks its steel holds) and up past the shift (the Vulkan-5 really
            // is Br4). A documented construction EARNS its class against the standard's
            // own rounds, at the passport reading (every round of the rung stopped at
            // its test velocity: the strict zero-of-five margin solves rung
            // thicknesses, but judging items by it would eat documented certificates
            // through the model's recorded shortfalls) — and only DOWNWARD from the
            // shifted label: a lift is a certificate's to make, never the model's,
            // whose optimistic branches would otherwise hand 1.25 mm of titanium a
            // rifle rating. Anything else carries the game's label shifted onto the Br
            // scale, held under the form's ceiling. Player tuning does not enter —
            // certification is judged at the reference constants, or a config knob
            // would relabel items.
            var ceiling = spec is { Plate: true } || stated is { Plate: true }
                ? int.MaxValue
                : ClassCeiling(kind, material);
            var declared = Declared(item.Id, cls);
            var shifted = Math.Clamp(declared - 1, 0, Math.Min(ceiling, 6));

            int earned;
            if (corrected?.Rating is { } passport)
            {
                earned = passport;
            }
            else if (spec != null && TryEarnedClass(reference, material, spec) is { } fromConstruction)
            {
                earned = Math.Min(fromConstruction, shifted);
            }
            else
            {
                earned = shifted;
            }

            if (cls != earned)
            {
                cls = earned;
                p.ArmorClass = cls;
                _reRated++;
            }

            // a plate the game invented has no product to look up, but there is a real
            // plate of the same rating doing the same job, and that is what it stands in
            // for — looked up at the class the item now carries, so the label and the
            // construction cannot disagree. Mass only decides it when even that is missing
            var byClass = spec == null
                ? ClassReference(reference, kind, itemName, material, cls)
                : null;
            var derived = spec == null && byClass == null
                ? DeriveThickness(itemName, p, material, reference, massScale)
                : 0;

            var target = spec != null || byClass != null || derived > 0 ? known : unknown;

            // a documented product is one plate however many zones wear it, but two
            // plates that merely share a product name are two plates: "granit4" covers a
            // front and a side of different mass, and collapsing them keeps whichever
            // was read last
            var perItem = derived > 0 || byClass != null;
            var rowKey = perItem ? itemName : spec != null ? specKey : product;

            if (!target.TryGetValue(rowKey, out var row))
            {
                row = new Row
                {
                    Product = perItem ? Shorten(itemName) : rowKey,
                    Material = material,
                    MaterialWas = was,
                    Kind = kind,
                    Class = cls,
                    CappedFrom = cls != declared ? declared : 0,
                    Note = Note(reference, itemName, product),
                };
                target[rowKey] = row;
            }

            row.Zones++;

            if (spec == null)
            {
                if (byClass != null)
                {
                    row.From = Origin.Reference;
                    row.ReferenceKey = byClass.Key;
                    row.Prototype = stated?.Prototype.Length > 0 ? stated.Prototype : byClass.Ref.Prototype;
                    row.ThicknessMm = byClass.Ref.ThicknessMm;
                    row.Source = byClass.Ref.Source;
                    _thickness[item.Id] = byClass.Ref.ThicknessMm;
                    _density[item.Id] = byClass.Ref.DensityGCm3;
                    if (byClass.Ref.BackingMm > 0)
                    {
                        _backing[item.Id] = (byClass.Ref.BackingMm, byClass.Ref.BackingMaterial);
                    }

                    if (stated != null)
                    {
                        row.Note = stated.Source;
                    }
                }
                else if (derived > 0)
                {
                    row.From = Origin.Mass;
                    row.ThicknessMm = derived;
                    row.Source = $"{MassAnchor.Real(p.Weight ?? 0, massScale):N2} kg over a {p.Width}x{p.Height} face";
                    _thickness[item.Id] = derived;
                }

                if (byClass != null || derived > 0)
                {
                    RememberBabtMetadata(item.Id, itemName, kind, p, material, reference,
                        byClass?.Ref, row.From, row.Source);
                }

                continue;
            }

            row.From = Origin.Product;
            row.Prototype = spec.Prototype;
            row.Source = spec.Source;
            row.ThicknessMm = spec.ThicknessMm;
            _thickness[item.Id] = spec.ThicknessMm;
            _density[item.Id] = spec.DensityGCm3;
            if (spec.BackingMm > 0)
            {
                _backing[item.Id] = (spec.BackingMm, spec.BackingMaterial);
            }

            if (spec.ShearMPa > 0 || spec.YieldMPa > 0 || spec.HardnessHv > 0)
            {
                _grade[item.Id] = (spec.ShearMPa, spec.YieldMPa, spec.HardnessHv);
            }

            RememberBabtMetadata(item.Id, itemName, kind, p, material, reference,
                spec, Origin.Product, spec.Source);
        }

        WriteReport(modPath, reference, known, unknown);
        Routes.PlateArmorData.Json = BuildMachineData(items, reference);
        Summary = $"{known.Count}/{known.Count + unknown.Count} armour products";
        logger.Debug($"[PLATE] ArmorNormalizer: {known.Count} products with construction data, " +
                     $"{unknown.Count} on their class, " +
                     $"{_thickness.Count} items carrying a thickness for the ballistic limit, " +
                     $"{_reRated} re-rated to what their material can hold");
    }

    /// <summary>
    /// What the client needs to run a ballistic limit at the moment of a hit: the
    /// thickness of every item this pass could resolve, and the physics of every
    /// material the reference book describes. Neither exists in the game's own data —
    /// the client sees a class number and a material enum and nothing else — so without
    /// this the ballistic limit has nothing to work on and every hit falls back to the
    /// class threshold. An item that is absent here is exactly that case.
    /// </summary>
    private string BuildMachineData(IDictionary<SPTarkov.Server.Core.Models.Common.MongoId,
            TemplateItem> items,
        ReferenceBook.AmmoReference reference)
    {
        var plates = new Dictionary<string, object>();
        foreach (var (id, thickness) in _thickness)
        {
            if (thickness <= 0 || !items.TryGetValue(id, out var item))
            {
                continue;
            }

            var material = item.Properties?.ArmorMaterial?.ToString() ?? "";
            var fibre = reference.ArmorMaterials.TryGetValue(material, out var physics)
                ? physics.DensityGCm3
                : 0;
            var own = _density.TryGetValue(id, out var d) ? d : 0;

            var backing = _backing.TryGetValue(id, out var bk) ? bk : (Mm: 0.0, Material: "");
            var grade = _grade.TryGetValue(id, out var g) ? g : (Shear: 0.0, Yield: 0.0, Hv: 0.0);
            _babtMetadata.TryGetValue(id, out var babtMetadata);

            plates[id.ToString()] = new
            {
                T = Math.Round(thickness, 3),
                M = material,

                // the alloy, where the product names one the eight game materials cannot
                // tell apart; zero means "whatever the material says"
                S = Math.Round(grade.Shear, 1),
                Y = Math.Round(grade.Yield, 1),
                H = Math.Round(grade.Hv, 1),

                // effective item density divided by the game's broad material-row
                // density: sewn-package packing or a product-specific solid density
                // (for example B4C carried under the game's generic Ceramic enum)
                P = own > 0 && fibre > 0 ? Math.Round(Math.Min(own / fibre, 1), 4) : 1,

                // the fibre panel behind the face; empty material means aramid, the
                // dominant case for Russian packages and helmet liners
                B = Math.Round(backing.Mm, 3),
                BM = backing.Material ?? "",
                BP = BackingPackedFraction(backing.Material ?? "", backing.Mm),

                // BABT reuses T/M/P/B/BM/S/Y/H above. These fields only describe
                // construction form, reduced span and provenance that penetration does
                // not need. Descriptive names keep external/older readers harmless.
                BabtForm = babtMetadata?.Form ?? "",
                BabtBackingForm = babtMetadata?.BackingForm ?? "",
                BabtWidthMm = babtMetadata?.WidthMm ?? 0,
                BabtHeightMm = babtMetadata?.HeightMm ?? 0,
                BabtGeometryStatus = babtMetadata?.GeometryStatus ?? "Missing",
                BabtGeometrySource = babtMetadata?.GeometrySource ?? "",
                ConstructionOrigin = babtMetadata?.ConstructionOrigin ?? "",
                ConstructionSource = babtMetadata?.ConstructionSource ?? "",
                ItemKind = babtMetadata?.Kind ?? "",
            };
        }

        var materials = reference.ArmorMaterials.ToDictionary(
            kv => kv.Key,
            kv => (object)new
            {
                kv.Value.Class,
                kv.Value.FailureMode,
                kv.Value.DensityGCm3,
                kv.Value.ShearMPa,
                kv.Value.YieldMPa,
                kv.Value.CompressiveMPa,
                kv.Value.FibreTensileMPa,
                kv.Value.FailureStrain,
                kv.Value.HardnessHv,
                kv.Value.Source,
                kv.Value.YoungModulusGPa,
                kv.Value.PoissonRatio,
                kv.Value.RigidLaminateModulusGPa,
                kv.Value.RigidLaminatePoissonRatio,
                kv.Value.StructuralDampingRatio,
            });

        var constructions = _babt.ToDictionary(kv => kv.Key, kv => (object)new
        {
            ProfileKey = kv.Value.Key,
            Profile = kv.Value.Profile,
        });

        return System.Text.Json.JsonSerializer.Serialize(new
        {
            Plates = plates,
            Materials = materials,
            BabtSchemaVersion = reference.BabtSchemaVersion,
            BabtConstructions = constructions,
            BabtImpactProfiles = reference.BabtImpactProfiles ?? new(),
            BabtBodyProfiles = reference.BabtBodyProfiles ?? new(),
            BabtNumerics = reference.BabtNumerics ?? new(),
            BabtWitness = reference.BabtWitness ?? new(),
        });
    }

    private static double BackingPackedFraction(string material, double thicknessMm)
    {
        if (thicknessMm <= 0)
        {
            return 0;
        }

        var key = string.IsNullOrEmpty(material) ? "Aramid" : material;
        return key.Equals("Aramid", StringComparison.OrdinalIgnoreCase)
            ? BallisticLimit.SewnPacked
            : 1;
    }

    private void RememberBabtMetadata(string itemId, string itemName, Kind kind,
        TemplateItemProperties p, string material, ReferenceBook.AmmoReference reference,
        ReferenceBook.ArmorPlateRef? construction, Origin origin, string constructionSource)
    {
        var form = !string.IsNullOrWhiteSpace(construction?.BabtForm)
            ? construction.BabtForm
            : ResolveBabtForm(reference, itemName, material, kind);
        var backingMaterial = construction is { BackingMm: > 0 }
            ? construction.BackingMaterial
            : _backing.TryGetValue(itemId, out var backing) ? backing.Material : "";
        var backingForm = string.IsNullOrEmpty(backingMaterial)
            ? (_backing.ContainsKey(itemId) ? "SoftWoven" : "")
            : backingMaterial.Equals("UHMWPE", StringComparison.OrdinalIgnoreCase)
                ? "BondedLaminate"
                : backingMaterial.Equals("Aramid", StringComparison.OrdinalIgnoreCase)
                    ? "SoftWoven"
                    : "Unsupported";

        var width = construction?.BabtWidthMm ?? 0;
        var height = construction?.BabtHeightMm ?? 0;
        var geometryStatus = "Missing";
        var geometrySource = construction?.BabtGeometrySource ?? "";
        if (width > 0 && height > 0 && !string.IsNullOrWhiteSpace(geometrySource))
        {
            geometryStatus = "Measured";
        }
        else if (kind == Kind.Plate && TryPlateDimensions(p, out width, out height))
        {
            geometryStatus = "Estimated";
            geometrySource = $"inventory footprint {p.Width}x{p.Height} mapped to the existing nominal plate-size convention";
        }
        else if (kind == Kind.VestComponent && IsSupportedPanelForm(form))
        {
            // the span is the carrier's cut, and the cut is the same whether the insert
            // sewn into it is a woven pack or a titanium/ceramic/laminate plate — the
            // 6B5 and Kora-Kulon fronts are rigid inserts in a soft-armour slot, and
            // without a span they had no area, no mass and no mechanical response
            IntegratedPanelDimensions(itemName, out width, out height);
            geometryStatus = "Estimated";
            geometrySource = form == "SoftWoven"
                ? "rectangular equivalent soft-panel span; 254 x 305 mm torso-panel baseline with smaller side/groin/arm reductions; actual carrier cut and edge stitching are unavailable"
                : "integrated hard insert; rectangular equivalent of the carrier cut, same zone baseline as the soft panel; actual insert outline and edge support are unavailable";
        }
        else
        {
            width = 0;
            height = 0;
            geometrySource = kind == Kind.Helmet
                ? "curved helmet shells have no supported flat rectangular span"
                : "no physical flexural span is available for this item form";
        }

        _babtMetadata[itemId] = new BabtMetadata(form, backingForm, width, height,
            geometryStatus, geometrySource, origin.ToString(), constructionSource ?? "",
            kind.ToString());
    }

    private static string ResolveBabtForm(ReferenceBook.AmmoReference reference,
        string itemName, string material, Kind kind)
    {
        if (!reference.ArmorMaterials.TryGetValue(material, out var physics))
        {
            return "Unsupported";
        }

        if (material.Equals("Combined", StringComparison.OrdinalIgnoreCase))
        {
            return "UnsupportedLayerStack";
        }

        return physics.Class switch
        {
            "Ductile" => "IsotropicPlate",
            "Brittle" => "BrittleFace",
            "Fibrous" when kind is Kind.Plate or Kind.Helmet => "BondedLaminate",
            "Fibrous" when kind == Kind.VestComponent => "SoftWoven",
            "Fibrous" => IsRigid(kind, itemName, material) ? "BondedLaminate" : "SoftWoven",
            _ => "Unsupported",
        };
    }

    private static bool TryPlateDimensions(TemplateItemProperties p,
        out double widthMm, out double heightMm)
    {
        var footprint = $"{p.Width}x{p.Height}";
        switch (footprint)
        {
            case "1x1": widthMm = 152; heightMm = 152; return true;
            case "2x1": widthMm = 203; heightMm = 152; return true;
            case "2x2": widthMm = 254; heightMm = 254; return true;
            case "2x3": widthMm = 254; heightMm = 318; return true;
            default: widthMm = 0; heightMm = 0; return false;
        }
    }

    /// <summary>
    /// Forms the flat-panel reduction can carry for a vest insert. Combined stacks and
    /// anything unresolved stay without a span, and the resolver refuses them on form.
    /// </summary>
    private static bool IsSupportedPanelForm(string form)
    {
        return form is "SoftWoven" or "IsotropicPlate" or "BrittleFace" or "BondedLaminate";
    }

    private static void IntegratedPanelDimensions(string itemName,
        out double widthMm, out double heightMm)
    {
        var tokens = itemName.Split(['_', '-', ' '],
            StringSplitOptions.RemoveEmptyEntries);
        bool Has(string token) => tokens.Any(part =>
            part.Equals(token, StringComparison.OrdinalIgnoreCase));
        if (Has("side") || Has("groin") || Has("arm") || Has("shoulder"))
        {
            widthMm = 203;
            heightMm = 152;
            return;
        }
        if (Has("collar") || Has("neck") || Has("throat"))
        {
            widthMm = 152;
            heightMm = 152;
            return;
        }

        widthMm = 254;
        heightMm = 305;
    }

    /// <summary>
    /// BABT profiles use the same exact-name-before-product lookup as armour products,
    /// but never borrow ArmorByClass/SoftArmor/HelmetShells. Those are penetration
    /// representatives; treating one as a deformation test would make class predict BFD.
    /// </summary>
    private static (string Key, ReferenceBook.BabtConstructionRef Profile)? BabtSpec(
        ReferenceBook.AmmoReference reference, string itemName, string product)
    {
        if (reference.BabtConstructions != null &&
            reference.BabtConstructions.TryGetValue(itemName, out var exact) && exact != null)
        {
            return (itemName, exact);
        }

        return reference.BabtConstructions != null &&
               reference.BabtConstructions.TryGetValue(product, out var byProduct) && byProduct != null
            ? (product, byProduct)
            : null;
    }

    /// <summary>
    /// Thickness of the hard element from the plate's own mass: t = m·hardFraction /
    /// (ρ·A). Returns 0 when the item has no mass of its own — soft armour built into a
    /// vest weighs nothing here, its mass lives on the vest. The card weight is taken back
    /// to a mass first (<see cref="MassAnchor"/>): a weight multiplier from another mod
    /// would otherwise thin every plate that has no product behind it.
    /// </summary>
    private static double DeriveThickness(string itemName, TemplateItemProperties p,
        string material, ReferenceBook.AmmoReference reference, double massScale)
    {
        // plates only. The face-area convention is about plates, and a balaclava run
        // through it came out as 17 mm of polyethylene: its mass is fabric spread over
        // a head, not a hard element spread over a plate
        if (!itemName.StartsWith("item_equipment_plate_", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        var kg = MassAnchor.Real(p.Weight ?? 0, massScale);
        if (kg <= 0 || !reference.ArmorMaterials.TryGetValue(material, out var m) ||
            m.DensityGCm3 <= 0)
        {
            return 0;
        }

        var footprint = $"{p.Width}x{p.Height}";
        if (!PlateAreaMm2.TryGetValue(footprint, out var areaMm2))
        {
            return 0;
        }

        // kg -> g, g/cm³ -> g/mm³
        var hardGrams = kg * 1000.0 * m.HardMassFraction;
        var densityGMm3 = m.DensityGCm3 / 1000.0;
        return hardGrams / (densityGMm3 * areaMm2);
    }

    /// <summary>
    /// The documented product for an item, and the key that found it. The item's own
    /// name answers first so that a product whose zones really do differ can name them
    /// one at a time — "granit4" is a class 5 ceramic front, a class 4 steel one and a
    /// class 3 polyethylene Zhuk insert, all under the one name — while the product key
    /// still covers everything that is genuinely one plate worn in four places.
    /// </summary>
    public static ReferenceBook.ArmorPlateRef? ProductSpec(ReferenceBook.AmmoReference reference,
        string itemName, string product, out string key)
    {
        key = Shorten(itemName);
        if (reference.ArmorPlates.TryGetValue(key, out var byName))
        {
            return byName;
        }

        key = product;
        return reference.ArmorPlates.TryGetValue(product, out var byProduct) ? byProduct : null;
    }

    /// <summary>
    /// Template stubs the game clones its real inserts from, and one development item.
    /// `level2_soft_armor_front` and its siblings live under the BuiltInInserts node and
    /// nothing in the database references them: every vest carries its own copy named
    /// `&lt;vest&gt;_level3_soft_armor_&lt;zone&gt;`. `helmet_all_exeptNeck` weighs nothing, is
    /// marked Not_exist, has empty locale strings and borrows a body-armour prefab.
    /// Giving any of them a construction would be describing furniture.
    /// </summary>
    public static bool IsTemplate(string itemName)
    {
        return itemName.StartsWith("level2_", StringComparison.OrdinalIgnoreCase)
               || itemName.StartsWith("level3_", StringComparison.OrdinalIgnoreCase)
               || itemName.Equals("helmet_all_exeptNeck", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Which of the four things an item is. Order matters: a vest and a helmet can
    /// share a product name — UNTAR is both — and the zone suffix is what tells them
    /// apart.
    /// </summary>
    /// <summary>The game's ArmorPlate class: every plate is its direct child.</summary>
    public const string ArmorPlateClassId = "644120aa86ffbe10ee032b6f";

    /// <summary>The game's BuiltInInserts class (under ArmorPlate): vest and helmet panels.</summary>
    public const string BuiltInInsertsClassId = "65649eb40bf0ed77b8044453";

    private static readonly HashSet<string> HeadColliders = new(StringComparer.OrdinalIgnoreCase)
    {
        "HeadCommon", "ParietalHead", "BackHead", "Ears", "Eyes", "Jaw", "NeckFront", "NeckBack",
    };

    /// <summary>
    /// What the item is, read from the template before the name: a modded clone is
    /// named "[Pack]_(whatever the pack calls it)" by CustomItemService and the name
    /// says nothing (the Hesco plates of Epic's AIO fell through to Other, lost their
    /// span and got no blunt trauma at all) — the same lesson as the barrel classifier.
    /// A direct child of ArmorPlate is a plate; a child of BuiltInInserts is a panel, a
    /// helmet's where its zones are the head's; a template protecting plate zones and
    /// no body zones is a plate whatever its parent. The name decides the rest.
    /// </summary>
    public static Kind Classify(TemplateItem item)
    {
        var itemName = item.Name ?? "";
        var parent = item.Parent.ToString();
        var p = item.Properties;
        var plateZones = p?.ArmorPlateColliders?.Any() == true;
        var bodyZones = p?.ArmorColliders?.Any() == true;

        // the insert node first: a plate carrier's sewn-in panel (Slick, Strandhogg,
        // Tactec...) is named on the plate slot flags and on no body zone, and read by
        // zones alone it would pass for a plate — and lose its soft-panel construction
        if (parent == BuiltInInsertsClassId)
        {
            var onTheHead = bodyZones && p!.ArmorColliders!.All(HeadColliders.Contains);
            return onTheHead || itemName.Contains("helmet", StringComparison.OrdinalIgnoreCase) ||
                   itemName.Contains("visor", StringComparison.OrdinalIgnoreCase)
                ? Kind.Helmet
                : Kind.VestComponent;
        }

        if (parent == ArmorPlateClassId || (plateZones && !bodyZones))
        {
            return Kind.Plate;
        }

        return Classify(itemName);
    }

    /// <summary>By name alone — the fallback, and what the vanilla naming makes true.</summary>
    public static Kind Classify(string itemName)
    {
        const StringComparison ic = StringComparison.OrdinalIgnoreCase;

        if (itemName.StartsWith("item_equipment_plate_", ic))
        {
            return Kind.Plate;
        }

        if (itemName.Contains("helmet", ic) || itemName.Contains("visor", ic))
        {
            return Kind.Helmet;
        }

        return itemName.Contains("soft_armor", ic) ? Kind.VestComponent : Kind.Other;
    }

    /// <summary>
    /// The real armour of this rating, or null when we have not named one. Three
    /// objects of the same rating are three different things — 20 mm of monolithic
    /// polyethylene, an 11 mm pressed shell, a 7 mm sewn package — so which table
    /// answers matters more than the rating does.
    /// </summary>
    /// <param name="rating">
    /// The rating to read at — the maker's where they state one, and already inside
    /// what the material can hold either way.
    /// </param>
    private static Resolved? ClassReference(ReferenceBook.AmmoReference reference,
        Kind kind, string itemName, string material, int rating)
    {
        var key = $"{material}/{rating}";

        if (kind == Kind.Plate)
        {
            // through the resolver: a rung that names a representative product IS that
            // product's construction, backing and all
            var plate = reference.ResolveByClass(key);
            return plate != null ? new Resolved(plate, key) : null;
        }

        var table = IsRigid(kind, itemName, material) ? reference.HelmetShells : reference.SoftArmor;
        return table.TryGetValue(key, out var entry) ? new Resolved(entry, key) : null;
    }

    /// <summary>
    /// Why the search for this one came back empty, or nothing if nobody has looked.
    /// Keyed the same way the product table is — the item's own name, then the product.
    /// </summary>
    private static string Note(ReferenceBook.AmmoReference reference, string itemName, string product)
    {
        if (reference.NoRealSpecs.TryGetValue(Shorten(itemName), out var byName))
        {
            return byName;
        }

        return reference.NoRealSpecs.TryGetValue(product, out var byProduct) ? byProduct : "";
    }

    /// <summary>The materials that come both as a pressed laminate and as loose fabric.</summary>
    private static readonly string[] Fibrous = ["Aramid", "UHMWPE"];

    /// <summary>
    /// Headwear the game arms that is genuinely cloth. Everything else worn on the head
    /// — a helmet, a visor, a face mask — is pressed into a rigid shell, so the list
    /// runs this way round: fabric is the exception and has to be named.
    /// </summary>
    private static readonly string[] Woven =
        ["balaclava", "bomber", "hood", "shemagh", "bandana", "beanie"];

    /// <summary>
    /// Whether the armour is a rigid element rather than a sewn package. A rigid
    /// element is rigid wherever it is worn — nobody sews a package out of steel — so
    /// anything that is not fibre is one. Fibre is the material that comes both ways: a
    /// vest insert is stitched, and a helmet or a mask is prepreg pressed under heat
    /// into a laminate that fails as a solid.
    /// </summary>
    private static bool IsRigid(string itemName, string material)
    {
        return IsRigid(Classify(itemName), itemName, material);
    }

    private static bool IsRigid(Kind kind, string itemName, string material)
    {
        if (!Fibrous.Contains(material, StringComparer.OrdinalIgnoreCase))
        {
            return true;
        }

        return kind switch
        {
            Kind.Helmet => true,
            Kind.VestComponent or Kind.Plate => false,
            _ => !Woven.Any(w => itemName.Contains(w, StringComparison.OrdinalIgnoreCase)),
        };
    }

    /// <summary>
    /// The highest class this item can hold, given what it is made of and the form it
    /// is made in. <see cref="int.MaxValue"/> where nothing caps it.
    ///
    /// A plate is exempt, and deliberately: the hard insert is where the rifle
    /// protection lives, a 23 mm pressed polyethylene Zhuk really is certified Br3, and
    /// a plate that is rated above its construction is caught by its thickness in the
    /// ballistic limit rather than by a ceiling here. A hard element the game files
    /// under some other slot is exempt too, but only where the reference book says so
    /// (<see cref="ReferenceBook.ArmorPlateRef.Plate"/>) — the name cannot tell.
    /// </summary>
    public static int ClassCeiling(string itemName, string material)
    {
        return ClassCeiling(Classify(itemName), material);
    }

    public static int ClassCeiling(Kind kind, string material)
    {
        return kind == Kind.Plate
            ? int.MaxValue
            : Ceiling(material);
    }

    /// <summary>
    /// The rating a material can actually reach in that form, in Br terms (= game
    /// classes). Both a woven package and a resin-bonded fibre shell stop at Br2. Br2
    /// is the IIIA-weight pistol tier that a sewn package can reach; Br3 introduces a
    /// hardened core, and getting there with aramid alone would take around 200 mm of
    /// it. That is why rifle protection in a vest lives in the plates, and why a helmet
    /// past Br2 gains a metal or ceramic element instead of more fibre. A visor is
    /// polycarbonate and laminate whatever it is bolted to, Br1 at best. Metal and
    /// ceramic are not capped at all: a shell really is thicker on a heavier helmet.
    /// </summary>
    private static int Ceiling(string material)
    {
        if (material.Equals("Glass", StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        if (!Fibrous.Contains(material, StringComparer.OrdinalIgnoreCase))
        {
            return int.MaxValue;
        }

        return 2;
    }

    /// <summary>
    /// Fence's plate-existence table (trader.json, chancePlateExistsInArmorPercent) is
    /// keyed by plate class, and vanilla ships rungs 3..6 — the game's own assumption
    /// that no plate sits lower. The realignment makes lower-class plates real, and
    /// FenceService indexes the dictionary directly: a Бр2 plate in an assort crashed
    /// the trader refresh with a KeyNotFoundException. Every class the scale knows gets
    /// a rung; each missing one reads the nearest shipped rung's value — no number of
    /// ours, just the table's own edge extended. Returns the keys it added.
    /// </summary>
    public static List<string> ExtendFencePlateChances(Dictionary<string, double> chances)
    {
        var added = new List<string>();
        var known = chances.Keys
            .Select(k => int.TryParse(k, out var c) ? (int?)c : null)
            .OfType<int>()
            .ToList();
        if (known.Count == 0)
        {
            return added;
        }

        for (var cls = 0; cls <= 6; cls++)
        {
            var key = cls.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (chances.ContainsKey(key))
            {
                continue;
            }

            var nearest = known.OrderBy(c => Math.Abs(c - cls)).ThenBy(c => c).First();
            chances[key] = chances[
                nearest.ToString(System.Globalization.CultureInfo.InvariantCulture)];
            added.Add(key);
        }

        return added;
    }

    /// <summary>
    /// The class a documented construction earns against the standard's own rounds:
    /// the highest rung whose EVERY certification cartridge it stops at the test
    /// velocity, head-on and undamaged, at the reference tuning. 0 — it holds not even
    /// Бр1, the anti-fragment tier. Null — the book cannot judge it (no material
    /// physics, no thickness, or a stale book with no certification table), and the
    /// caller falls back to the shifted label.
    /// </summary>
    private static int? TryEarnedClass(ReferenceBook.AmmoReference reference, string material,
        ReferenceBook.ArmorPlateRef entry)
    {
        var built = BuildBarrier(reference, material, entry);
        if (built == null || entry.ThicknessMm <= 0 || reference.Certification.Count == 0)
        {
            return null;
        }

        var barrier = built.Value;
        var tuning = BallisticLimit.Tuning.Default;
        for (var cls = 6; cls >= 1; cls--)
        {
            if (!reference.Certification.TryGetValue(ReferenceBook.AmmoReference.GostRung(cls),
                    out var rounds) || rounds == null || rounds.Count == 0)
            {
                continue;
            }

            var holds = rounds.All(r => BallisticLimit.V50(barrier,
                BallisticLimit.Driving(r.MassG, r.DiaMm, r.CoreAreaFrac, r.CoreMassFrac,
                    r.CoreHardnessHv, tuning),
                1.0, r.VelocityMs, tuning) >= r.VelocityMs);
            if (holds)
            {
                return cls;
            }
        }

        return 0;
    }

    /// <summary>
    /// The barrier a documented product presents to a certification round — the same
    /// assembly the test fixture and the client's ballistic limit make: the material's
    /// physics under the product's own thickness, density, alloy grade and backing.
    /// Null when the material has no physics in the book.
    /// </summary>
    private static BallisticLimit.Barrier? BuildBarrier(ReferenceBook.AmmoReference reference,
        string material, ReferenceBook.ArmorPlateRef entry)
    {
        if (string.IsNullOrEmpty(material) ||
            !reference.ArmorMaterials.TryGetValue(material, out var physics))
        {
            return null;
        }

        // only the fibre in a package does any work, and a sewn one is mostly air; a
        // product may also carry its own density when the material table is wrong for
        // it (boron carbide against the table's alumina)
        var density = entry.DensityGCm3 > 0 ? entry.DensityGCm3 : physics.DensityGCm3;
        var barrier = new BallisticLimit.Barrier
        {
            Class = physics.Class,
            FailureMode = physics.FailureMode,
            ThicknessMm = entry.ThicknessMm,
            ShearMPa = entry.ShearMPa > 0 ? entry.ShearMPa : physics.ShearMPa,
            YieldMPa = entry.YieldMPa > 0 ? entry.YieldMPa : physics.YieldMPa,
            CompressiveMPa = physics.CompressiveMPa,
            FibreTensileMPa = physics.FibreTensileMPa,
            FailureStrain = physics.FailureStrain,
            HardnessHv = entry.HardnessHv > 0 ? entry.HardnessHv : physics.HardnessHv,
            DensityGCm3 = density,
            PackedFraction = physics.DensityGCm3 > 0 ? density / physics.DensityGCm3 : 1,
        };

        if (entry.BackingMm > 0 && reference.ArmorMaterials.TryGetValue(
                string.IsNullOrEmpty(entry.BackingMaterial) ? "Aramid" : entry.BackingMaterial,
                out var backing))
        {
            barrier.BackingMm = entry.BackingMm;
            barrier.BackingTensileMPa = backing.FibreTensileMPa;
            barrier.BackingStrain = backing.FailureStrain;
            // same rule the client applies: a stitched screen is mostly air
            barrier.BackingPacked = string.IsNullOrEmpty(entry.BackingMaterial) ||
                                    entry.BackingMaterial == "Aramid"
                ? BallisticLimit.SewnPacked
                : 1;
        }

        return barrier;
    }

    /// <summary>Drops the shared prefix so the report reads as plate names.</summary>
    private static string Shorten(string itemName)
    {
        const string platePrefix = "item_equipment_plate_";
        return itemName.StartsWith(platePrefix, StringComparison.OrdinalIgnoreCase)
            ? itemName.Substring(platePrefix.Length)
            : itemName;
    }

    /// <summary>
    /// The product an item belongs to: everything before the class or level marker. One
    /// vest's front, back, side and groin are the same plate, and naming them
    /// separately in the reference would be four ways to get the same figure wrong.
    /// </summary>
    public static string Product(string name)
    {
        const string platePrefix = "item_equipment_plate_";
        if (name.StartsWith(platePrefix, StringComparison.OrdinalIgnoreCase))
        {
            name = name.Substring(platePrefix.Length);
        }

        return ProductCut.Replace(name, "").TrimEnd('_');
    }

    /// <summary>
    /// Does an item live up to the class the game prints on it?
    ///
    /// Two independent things now say how thick a plate is. The reference book says what
    /// the real product measures, from its published mass and rated area. The class ladder
    /// says what it takes to stop the cartridge that class is certified against, bracketed
    /// from both sides by the ballistic limit. Where the first is well under the second,
    /// the game has given an item a class its construction does not support — and with a
    /// ballistic limit that is no longer a note in a document, it is how the item behaves.
    ///
    /// This is the audit for it, and it belongs in the report rather than in a test:
    /// the class is the game's, so only a running server knows it.
    /// </summary>
    private static void WriteClassAudit(StringBuilder sb, ReferenceBook.AmmoReference reference,
        List<Row> all)
    {
        var short_ = new List<(Row Row, double Needs)>();
        foreach (var row in all.Where(r => r.From == Origin.Product && r.ThicknessMm > 0))
        {
            var rung = reference.ResolveByClass($"{row.Material}/{row.Class}");
            if (rung == null || rung.ThicknessMm <= 0)
            {
                continue;
            }

            // 10% of slack: the rungs are picked inside a bracket, not on its edge
            if (row.ThicknessMm < rung.ThicknessMm * 0.9)
            {
                short_.Add((row, rung.ThicknessMm));
            }
        }

        sb.AppendLine();
        sb.AppendLine("## Items that do not live up to their class");
        sb.AppendLine();

        if (short_.Count == 0)
        {
            sb.AppendLine("None: every documented item is at least as thick as the class the "
                          + "game gives it needs to stop its own test cartridge.");
            return;
        }

        sb.AppendLine("The reference book measures these from the real product; the class ladder "
                      + "says what it takes to stop what that class is certified against. Where "
                      + "the two disagree the item now behaves like its construction and not like "
                      + "its label.");
        sb.AppendLine();

        // A helmet is not a plate and the ladder is a plate ladder. Nobody certifies a
        // helmet against a rifle - a IIIA shell that the game calls class 4 is not a
        // model error, it is the game being generous, and it was already documented one
        // item at a time in stage one. Keeping the two apart is the difference between a
        // finding and a wall of noise.
        var plates = short_.Where(x => x.Row.Kind == Kind.Plate).ToList();
        var rest = short_.Where(x => x.Row.Kind != Kind.Plate).ToList();

        void Table(string title, string blurb, List<(Row Row, double Needs)> rows)
        {
            if (rows.Count == 0)
            {
                return;
            }

            sb.AppendLine($"### {title}");
            sb.AppendLine();
            sb.AppendLine(blurb);
            sb.AppendLine();
            sb.AppendLine("| Item | Material | Class | Measures | Its class needs |");
            sb.AppendLine("|---|---|---|---|---|");
            foreach (var (row, needs) in rows.OrderByDescending(x => x.Needs / x.Row.ThicknessMm))
            {
                sb.AppendLine($"| {row.Product} | {row.Material} | {row.Class} | "
                              + $"{row.ThicknessMm:N1} mm | {needs:N1} mm |");
            }

            sb.AppendLine();
        }

        Table("Plates", "These are the ones worth arguing about: a plate is exactly the thing "
                        + "the ladder is calibrated for, so a plate that comes up short is either "
                        + "mismeasured or genuinely rated above itself.", plates);

        // The rest is helmets, visors and vest packages measured against a ladder built
        // for plates, and there are hundreds of them. Nobody certifies a helmet against
        // a rifle cartridge: a IIIA shell the game calls class 4 is the game being
        // generous, which stage one already recorded item by item. A count says as much
        // as three hundred rows would.
        if (rest.Count > 0)
        {
            sb.AppendLine("### Everything else");
            sb.AppendLine();
            sb.AppendLine($"{rest.Count} helmets, visors and vest packages come in under the "
                          + "plate of their class, and the list is not reproduced because it "
                          + "is not a finding. Nobody certifies a helmet against a rifle "
                          + "cartridge; a IIIA shell the game calls class 4 has the right "
                          + "construction and the game's label, and each of those was recorded "
                          + "against its own product when it was researched.");
        }
    }

    private void WriteReport(string modPath, ReferenceBook.AmmoReference reference,
        Dictionary<string, Row> known, Dictionary<string, Row> unknown)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# PLATE armour construction report — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine();
        sb.AppendLine("The game describes armour by a class and a material. The class is a "
                      + "consequence of the construction, not its cause, and the thickness of the "
                      + "hard element — the quantity that actually decides what stops what — is "
                      + "not in the data at all. This is where it comes from.");
        sb.AppendLine();

        sb.AppendLine("## Material properties in use");
        sb.AppendLine();
        sb.AppendLine("| Material | Fails by | Density | Strength | Source |");
        sb.AppendLine("|---|---|---|---|---|");
        foreach (var (name, m) in reference.ArmorMaterials.OrderBy(kv => kv.Key))
        {
            var strength = m.Class switch
            {
                "Ductile" => $"yield {m.YieldMPa:N0} / shear {m.ShearMPa:N0} MPa",
                "Brittle" => $"compressive {m.CompressiveMPa:N0} MPa",
                "Fibrous" => $"tensile {m.FibreTensileMPa:N0} MPa, ε {m.FailureStrain:P1}",
                _ => "—",
            };
            var mechanism = m.Class switch
            {
                "Ductile" => "plugging and hole growth",
                "Brittle" => "fracture conoid, erodes the core",
                "Fibrous" => "a stretching cone of fibre",
                _ => m.Class,
            };
            sb.AppendLine($"| {name} | {mechanism} | {m.DensityGCm3:N2} g/cm³ | {strength} | {m.Source} |");
        }

        var all = known.Values.Concat(unknown.Values).ToList();

        sb.AppendLine();
        sb.AppendLine("## Where each figure came from");
        sb.AppendLine();
        sb.AppendLine("| | The real product | A reference construction | Its own mass | Nothing |");
        sb.AppendLine("|---|---|---|---|---|");
        foreach (var kind in Kinds)
        {
            var of = all.Where(r => r.Kind == kind).ToList();
            sb.AppendLine($"| {Title(kind)} | {of.Count(r => r.From == Origin.Product)} | "
                          + $"{of.Count(r => r.From == Origin.Reference)} | "
                          + $"{of.Count(r => r.From == Origin.Mass)} | "
                          + $"{of.Count(r => r.From == Origin.None)} |");
        }

        sb.AppendLine($"| **All {all.Count}** | **{all.Count(r => r.From == Origin.Product)}** | "
                      + $"**{all.Count(r => r.From == Origin.Reference)}** | "
                      + $"**{all.Count(r => r.From == Origin.Mass)}** | "
                      + $"**{all.Count(r => r.From == Origin.None)}** |");
        sb.AppendLine();
        sb.AppendLine("Left to right is descending trust: published specifications for the thing "
                      + "the item is modelled on, then the real armour of its material and rating, "
                      + "then physics off a weight other mods can rewrite, then nothing at all.");

        if (_reRated > 0)
        {
            sb.AppendLine();
            sb.AppendLine($"{_reRated} items shipped with a class their material cannot hold in "
                          + "the form they are made in — a sewn aramid package stamped class 3, a "
                          + "polycarbonate visor stamped 4 — and now carry the class it can. The "
                          + "class column shows both. Nothing else about them changed: the "
                          + "construction was already being read at the ceiling, and this is the "
                          + "label catching up with it. Plates are exempt; a rifle plate rated "
                          + "above its construction is answered by its thickness, not by a rule.");
        }

        WriteClassAudit(sb, reference, all);

        var onReference = all.Where(r => r.From == Origin.Reference).ToList();
        var searched = onReference.Count(r => r.Note.Length > 0);
        var untouched = onReference.Where(r => r.Note.Length == 0)
            .GroupBy(r => r.Kind)
            .OrderByDescending(g => g.Count())
            .Select(g => $"{g.Count()} {Title(g.Key).ToLowerInvariant()}")
            .ToList();

        sb.AppendLine();
        sb.AppendLine($"Of the {onReference.Count} on a reference, {searched} have been looked into "
                      + "and had nothing to give — `Looked up` says what was found instead. Nobody "
                      + "has gone looking for: "
                      + (untouched.Count > 0 ? string.Join(", ", untouched) + "." : "nothing, "
                          + "every one of them has been searched for."));

        foreach (var kind in Kinds)
        {
            var of = all.Where(r => r.Kind == kind).ToList();
            sb.AppendLine();
            sb.AppendLine($"## {Title(kind)} ({of.Count})");
            sb.AppendLine();
            sb.AppendLine(Blurb(kind));

            foreach (var origin in Origins)
            {
                Section(sb, origin, of.Where(r => r.From == origin));
            }
        }

        try
        {
            File.WriteAllText(System.IO.Path.Combine(modPath, "plate-armor-report.md"), sb.ToString());
        }
        catch (Exception ex)
        {
            logger.Warning($"[PLATE] Could not write the armour report: {ex.Message}");
        }
    }

    private static readonly Kind[] Kinds =
        [Kind.Helmet, Kind.Plate, Kind.VestComponent, Kind.Other];

    private static readonly Origin[] Origins =
        [Origin.Product, Origin.Reference, Origin.Mass, Origin.None];

    private static string Title(Kind kind) => kind switch
    {
        Kind.Helmet => "Helmets",
        Kind.Plate => "Plates",
        Kind.VestComponent => "Vest components",
        _ => "Other",
    };

    private static string Blurb(Kind kind) => kind switch
    {
        Kind.Helmet =>
            "Shells, visors, mandibles and appliques. Manufacturers publish a mass and a "
            + "rating rather than a thickness, so a documented helmet is its shell mass over "
            + "the area it covers — which reproduces the published areal density, the "
            + "quantity that actually decides what gets through.",
        Kind.Plate =>
            "The hard inserts. The only armour in the game that carries a mass of its own, "
            + "so the only kind that can fall back on physics when nothing else is known.",
        Kind.VestComponent =>
            "The woven package sewn into a carrier. A vest without plates is certified as "
            + "class 2 whatever the game prints on it, and the package is the same fabric at "
            + "every rating above that.",
        _ =>
            "Masks, glasses, balaclavas and headgear that is armour only by the game's "
            + "reckoning.",
    };

    private static string Heading(Origin origin) => origin switch
    {
        Origin.Product => "From the real product",
        Origin.Reference => "From a reference construction",
        Origin.Mass => "From its own mass",
        _ => "Not normalized",
    };

    private static string Blurb(Origin origin) => origin switch
    {
        Origin.Product =>
            "Published specifications for the product the item is modelled on. These are the "
            + "figures to trust, and the ones worth growing.",
        Origin.Reference =>
            "No documented product, so the item takes the real armour of its material and "
            + "rating. `Reference` names exactly which entry answered.",
        Origin.Mass =>
            "Neither a documented product nor a reference, but the item carries a mass, and "
            + "mass over density over face area is a thickness. Weakest of the three: any mod "
            + "that scales item weight moves these figures with it.",
        _ =>
            "Nothing was applied; these behave exactly as the game shipped them. Each is an "
            + "invitation to add its material and thickness to `ammo-reference.jsonc`.",
    };

    /// <summary>
    /// The class the item now carries, and the one it shipped with where the material's
    /// ceiling took it down. Read the same way as the material column: what the game
    /// said, then what it is.
    /// </summary>
    private static string Rating(Row r)
    {
        return r.CappedFrom > 0 ? $"{r.CappedFrom} → **{r.Class}**" : r.Class.ToString();
    }

    private static void Section(StringBuilder sb, Origin origin, IEnumerable<Row> rows)
    {
        var list = rows.OrderBy(r => r.Material).ThenByDescending(r => r.Class)
            .ThenBy(r => r.Product).ToList();

        if (list.Count == 0)
        {
            return;
        }

        sb.AppendLine();
        sb.AppendLine($"### {Heading(origin)} ({list.Count})");
        sb.AppendLine();
        sb.AppendLine(Blurb(origin));
        sb.AppendLine();

        if (origin == Origin.None)
        {
            sb.AppendLine("| Item | Material | Class | Zones |");
            sb.AppendLine("|---|---|---|---|");
            foreach (var r in list)
            {
                sb.AppendLine($"| {r.Product} | {r.Material} | {Rating(r)} | {r.Zones} |");
            }

            return;
        }

        var withReference = origin == Origin.Reference;
        sb.AppendLine(withReference
            ? "| Item | Material | Class | Reference | Construction | Thickness | Looked up |"
            : "| Item | Material | Class | Construction | Thickness | Zones | Source |");
        sb.AppendLine("|---|---|---|---|---|---|---|");

        foreach (var r in list)
        {
            var material = r.MaterialWas.Length > 0
                ? $"{r.MaterialWas} → **{r.Material}**"
                : r.Material;

            if (withReference)
            {
                sb.AppendLine($"| {r.Product} | {material} | {Rating(r)} | `{r.ReferenceKey}` | " +
                              $"{r.Prototype} | {r.ThicknessMm:N1} mm | {r.Note} |");
            }
            else
            {
                sb.AppendLine($"| {r.Product} | {material} | {Rating(r)} | {r.Prototype} | " +
                              $"{r.ThicknessMm:N1} mm | {r.Zones} | {r.Source} |");
            }
        }
    }
}
