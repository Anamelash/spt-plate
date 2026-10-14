using System;
using System.Collections.Generic;
using PLATE.Server.Services;

namespace PLATE.Client.Ballistics
{
    /// <summary>
    /// Converts the versioned armour-data DTO into the pure BABT solver input. It is
    /// intentionally strict: protection class never supplies stiffness, while the
    /// established thickness/density/backing chain is reused with separately sourced
    /// material mechanics, form and span. The reduced model has no hit
    /// coordinates, so a resolved construction is a centred effective-mode response;
    /// it cannot predict the spatial change in BFD near an edge or off centre.
    /// </summary>
    public static class BabtConstructionResolver
    {
        public sealed class ResolvedImpactDamage
        {
            public bool Perforated { get; set; }
            public double HoleAreaM2 { get; set; }
            public double FaceCoherentFraction { get; set; }
            public double BackingCoherentFraction { get; set; }
            public bool CoherentFractionsKnown { get; set; }

            /// <summary>
            /// True when this component had an actual local armour decision or an
            /// equivalent exact local-state lookup. Global durability alone is false.
            /// </summary>
            public bool LocalStateResolved { get; set; }

            /// <summary>
            /// Existing ArmorWear retained effective-thickness state. This affects
            /// structural A/D/yield laws but never subtracts physical mass.
            /// </summary>
            public double FaceRetainedThicknessFraction { get; set; } = 1.0;
            public double BackingRetainedThicknessFraction { get; set; } = 1.0;
            public bool BrittleFaceFailed { get; set; }
            public bool OutgoingInventoryComplete { get; set; }
            public double KnownOutgoingEjectedMassKg { get; set; }
            public double RetainedProjectileMassKg { get; set; }
            public string Provenance { get; set; }
        }

        public sealed class SupportingComponent
        {
            public string ArmorTemplateId { get; set; }
            public ResolvedImpactDamage Damage { get; set; }
        }

        internal sealed class ResolvedSupportingComponent
        {
            public AmmoDataCache.PlateGeometry Geometry { get; set; }
            public ResolvedImpactDamage Damage { get; set; }
        }

        internal static bool TryResolveCoupling(AmmoDataCache.PlateGeometry blocker,
            IList<ResolvedSupportingComponent> supports,
            IDictionary<string, AmmoDataCache.MaterialPhysics> materials,
            ResolvedImpactDamage damage, out BabtTransferModel.Coupling coupling,
            out string diagnostic)
        {
            return TryResolveCoupling(blocker, supports, materials, damage, 0, 0,
                out coupling, out diagnostic);
        }

        /// <summary>
        /// Resolves the assembly as the panel reduction of <see cref="BabtModel"/>.
        /// <paramref name="localZoneAreaM2"/> is the area of the rear-face bulge zone on the
        /// panel: the mass of the stack under it is the local zone — the energy cap of a
        /// plate's retained mode, the initial cone of a woven package; zero (or a zone wider
        /// than the panel) makes the whole participating mass the zone, which caps nothing.
        /// <paramref name="coneSpreadTangent"/> is how a package's cone widens with depth.
        /// </summary>
        internal static bool TryResolveCoupling(AmmoDataCache.PlateGeometry blocker,
            IList<ResolvedSupportingComponent> supports,
            IDictionary<string, AmmoDataCache.MaterialPhysics> materials,
            ResolvedImpactDamage damage, double localZoneAreaM2, double coneSpreadTangent,
            out BabtTransferModel.Coupling coupling, out string diagnostic)
        {
            return TryResolveCoupling(blocker, supports, materials, damage, localZoneAreaM2,
                coneSpreadTangent, 0, out coupling, out diagnostic);
        }

        /// <summary>
        /// The same with the round's own footprint, <paramref name="projectileAreaM2"/>: a
        /// woven package's cone starts there — at the round, with the fabric under it and
        /// the round itself riding the apex — not at a plate's rear-face bulge. Zero keeps
        /// the bulge zone for the cone too.
        /// </summary>
        internal static bool TryResolveCoupling(AmmoDataCache.PlateGeometry blocker,
            IList<ResolvedSupportingComponent> supports,
            IDictionary<string, AmmoDataCache.MaterialPhysics> materials,
            ResolvedImpactDamage damage, double localZoneAreaM2, double coneSpreadTangent,
            double projectileAreaM2,
            out BabtTransferModel.Coupling coupling, out string diagnostic)
        {
            coupling = null;
            if (blocker == null || materials == null || damage == null)
            {
                diagnostic = "BABT construction, material table and resolved damage state are required.";
                return false;
            }
            if (!Finite(damage.HoleAreaM2) || damage.HoleAreaM2 < 0 ||
                (damage.CoherentFractionsKnown &&
                 (!UnitFraction(damage.FaceCoherentFraction) ||
                  !UnitFraction(damage.BackingCoherentFraction))) ||
                !UnitFraction(damage.FaceRetainedThicknessFraction) ||
                !UnitFraction(damage.BackingRetainedThicknessFraction) ||
                !Finite(damage.KnownOutgoingEjectedMassKg) ||
                damage.KnownOutgoingEjectedMassKg < 0 ||
                !Finite(damage.RetainedProjectileMassKg) ||
                damage.RetainedProjectileMassKg < 0)
            {
                diagnostic = "Resolved hole area, coherence and retained-thickness fractions must be finite and in range.";
                return false;
            }
            if (string.IsNullOrWhiteSpace(damage.Provenance))
            {
                diagnostic = "Resolved post-impact damage state has no provenance.";
                return false;
            }

            var widthM = blocker.BabtWidthMm / 1000.0;
            var heightM = blocker.BabtHeightMm / 1000.0;
            if (!PositiveFinite(widthM) || !PositiveFinite(heightM) ||
                string.IsNullOrWhiteSpace(blocker.BabtGeometrySource) ||
                !KnownEvidence(blocker.BabtGeometryStatus))
            {
                diagnostic = "The blocker has no finite, sourced BABT flexural span.";
                return false;
            }
            if (damage.HoleAreaM2 > widthM * heightM)
            {
                diagnostic = "The resolved perforation area exceeds the construction span area.";
                return false;
            }

            var layers = new List<BabtModel.Layer>();
            var provenance = new List<string>();
            var dampingMassSum = 0.0;
            var dampingWeighted = 0.0;
            var physicalMass = 0.0;
            ResolveCoherence(damage, widthM * heightM,
                out var faceFraction, out var backingFraction);
            var netSection = Math.Max(0, 1.0 - damage.HoleAreaM2 / (widthM * heightM));
            if (damage.Perforated && blocker.BabtForm != "BrittleFace" &&
                faceFraction > netSection + 1e-9)
            {
                diagnostic = "Post-pierce face coherence does not include the resolved hole-area net-section loss.";
                return false;
            }
            if (damage.Perforated && blocker.B > 0 &&
                backingFraction > netSection + 1e-9)
            {
                diagnostic = "Post-pierce backing coherence does not include the resolved hole-area net-section loss.";
                return false;
            }
            if (!TryAppendComponent(blocker, materials, faceFraction,
                    backingFraction, damage.FaceRetainedThicknessFraction,
                    damage.BackingRetainedThicknessFraction, damage.BrittleFaceFailed,
                    layers, provenance, ref physicalMass,
                    ref dampingMassSum, ref dampingWeighted,
                    out diagnostic))
            {
                return false;
            }

            // the mass under the bulge zone: every component's mass is proportional to its
            // area, so the share of it inside the zone is the area ratio; the same under the
            // round's own footprint, where a woven package's cone starts
            var footprintMass = physicalMass * ZoneShare(localZoneAreaM2, widthM * heightM);
            var roundFootprintMass = physicalMass * ZoneShare(projectileAreaM2, widthM * heightM);

            if (supports != null)
            {
                for (var i = 0; i < supports.Count; i++)
                {
                    var support = supports[i];
                    if (support?.Geometry == null || support.Damage == null)
                    {
                        diagnostic = $"Supporting armour component {i} is missing from the payload.";
                        return false;
                    }
                    if (!support.Damage.LocalStateResolved)
                    {
                        diagnostic = $"Supporting armour component {i} has no resolved local hit state; global durability is not a stiffness fraction.";
                        return false;
                    }
                    if (!ValidateDamage(support.Damage, out diagnostic))
                    {
                        diagnostic = $"Supporting armour component {i}: {diagnostic}";
                        return false;
                    }
                    if (!TryComponentArea(support.Geometry, out var supportArea))
                    {
                        diagnostic = $"Supporting armour component {i} has no physical area.";
                        return false;
                    }
                    if (support.Damage.HoleAreaM2 > supportArea)
                    {
                        diagnostic = $"Supporting armour component {i}: resolved perforation area exceeds its construction area.";
                        return false;
                    }
                    ResolveCoherence(support.Damage, supportArea,
                        out var supportFace, out var supportBacking);
                    var supportNetSection = Math.Max(0,
                        1.0 - support.Damage.HoleAreaM2 / supportArea);
                    if (support.Damage.Perforated &&
                        support.Geometry.BabtForm != "BrittleFace" &&
                        supportFace > supportNetSection + 1e-9)
                    {
                        diagnostic = $"Supporting armour component {i}: post-pierce face coherence omits the resolved hole-area net-section loss.";
                        return false;
                    }
                    if (support.Damage.Perforated && support.Geometry.B > 0 &&
                        supportBacking > supportNetSection + 1e-9)
                    {
                        diagnostic = $"Supporting armour component {i}: post-pierce backing coherence omits the resolved hole-area net-section loss.";
                        return false;
                    }
                    var massBefore = physicalMass;
                    if (!TryAppendComponent(support.Geometry, materials, supportFace,
                            supportBacking, support.Damage.FaceRetainedThicknessFraction,
                            support.Damage.BackingRetainedThicknessFraction,
                            support.Damage.BrittleFaceFailed,
                            layers, provenance, ref physicalMass, ref dampingMassSum,
                            ref dampingWeighted, out diagnostic))
                    {
                        diagnostic = $"Supporting armour component {i}: {diagnostic}";
                        return false;
                    }
                    footprintMass += (physicalMass - massBefore) *
                                     ZoneShare(localZoneAreaM2, supportArea);
                    roundFootprintMass += (physicalMass - massBefore) *
                                          ZoneShare(projectileAreaM2, supportArea);
                }
            }

            var knownEjectedMass = damage.KnownOutgoingEjectedMassKg;
            var retainedProjectileMass = damage.RetainedProjectileMassKg;
            var outgoingComplete = damage.OutgoingInventoryComplete;
            if (supports != null)
            {
                for (var i = 0; i < supports.Count; i++)
                {
                    knownEjectedMass += supports[i].Damage.KnownOutgoingEjectedMassKg;
                    retainedProjectileMass += supports[i].Damage.RetainedProjectileMassKg;
                    outgoingComplete &= supports[i].Damage.OutgoingInventoryComplete;
                }
            }
            var participatingMass = physicalMass - knownEjectedMass + retainedProjectileMass;
            if (!PositiveFinite(participatingMass) ||
                knownEjectedMass > physicalMass)
            {
                diagnostic = "Known ejecta exceeds pristine assembly mass or leaves no participating mass.";
                return false;
            }
            if (layers.Count == 0)
            {
                diagnostic = "The post-impact assembly retains mass but has no coherent stiffness branch.";
                return false;
            }

            // the local zone is the stack under the bulge zone, the ejecta left that zone
            // and the retained projectile rides in it. Without a zone (or with one the
            // panel does not fill) the whole participating mass is the zone: no cap on a
            // plate's mode, a package's cone at its membrane-mode share
            var localMass = footprintMass - knownEjectedMass + retainedProjectileMass;
            var zoneSplit = localZoneAreaM2 > 0 && PositiveFinite(localMass) &&
                            localMass < participatingMass;
            if (!zoneSplit)
            {
                localMass = participatingMass;
            }
            var stiffness = ReducedLinearStiffness(layers, widthM, heightM);
            if (!Finite(stiffness) || stiffness < 0)
            {
                diagnostic = "The reduced construction stiffness calculation is non-finite.";
                return false;
            }
            var zeta = dampingMassSum > 0 ? dampingWeighted / dampingMassSum : 0;
            var construction = new BabtModel.Construction
            {
                WidthM = widthM,
                HeightM = heightM,
                ParticipatingMassKg = participatingMass,
                LocalZoneMassKg = localMass,
                RetainedProjectileMassKg = retainedProjectileMass,
                ArealMassKgM2 = (participatingMass - retainedProjectileMass) / (widthM * heightM),
                LocalZoneRadiusM = localZoneAreaM2 > 0 ? Math.Sqrt(localZoneAreaM2 / Math.PI) : 0.0,
                ConeSpreadTangent = Finite(coneSpreadTangent) && coneSpreadTangent > 0 ? coneSpreadTangent : 0.0,
                Boundary = BabtModel.BoundaryCondition.SimplySupported,
                Layers = layers.ToArray(),
                Readiness = BabtModel.Readiness.Provisional,
            };
            // a woven package's cone starts at the round: the fabric under the round's own
            // footprint plus the round it kept, spreading from the round's radius. Fabric
            // leaves no plug, so nothing is subtracted; a footprint the panel does not fill
            // keeps the bulge zone
            var kinematics = BabtModel.KinematicsOf(construction);
            var roundStart = kinematics == BabtModel.Kinematics.Cone && projectileAreaM2 > 0 &&
                             PositiveFinite(roundFootprintMass + retainedProjectileMass) &&
                             roundFootprintMass + retainedProjectileMass < participatingMass;
            if (roundStart)
            {
                localMass = roundFootprintMass + retainedProjectileMass;
                zoneSplit = true;
                construction.LocalZoneMassKg = localMass;
                construction.LocalZoneRadiusM = Math.Sqrt(projectileAreaM2 / Math.PI);
            }

            // critical damping of the flexural coordinate is set by its reduced mass: the
            // mode's generalised mass for a plate, the cone against the rest for a package
            var reducedMass = kinematics == BabtModel.Kinematics.PlateMode
                ? BabtModel.ModalMassKg(construction)
                : BabtModel.ConeMassKg(construction, 0.0) *
                  (participatingMass - BabtModel.ConeMassKg(construction, 0.0)) / participatingMass;
            var damping = stiffness > 0 && zeta > 0
                ? 2.0 * zeta * Math.Sqrt(stiffness * reducedMass)
                : 0;
            if (!Finite(damping))
            {
                diagnostic = "The reduced construction damping calculation is non-finite.";
                return false;
            }
            construction.FlexuralDampingNsPerM = damping;

            var constructionProvenance = string.Join("; ", provenance) +
                $"; span: {blocker.BabtGeometryStatus}, {blocker.BabtGeometrySource}; " +
                $"M={participatingMass:0.####}kg participating" +
                (roundStart
                    ? $", m_zone={localMass:0.####}kg the fabric under the round's {projectileAreaM2 * 1e4:0.##}cm2 footprint plus the retained round: the cone starts at the round"
                    : zoneSplit
                        ? $", m_zone={localMass:0.####}kg the stack under the {localZoneAreaM2 * 1e4:0.#}cm2 bulge zone (ejecta out, retained projectile in)"
                        : ", no bulge zone resolved (or it covers the panel): the whole mass is the zone") +
                (kinematics == BabtModel.Kinematics.PlateMode
                    ? $"; plate: translation plus the momentum-free sin·sin mode (modal mass {BabtModel.ModalMassKg(construction):0.####}kg), the zone capping the mode's energy"
                    : $"; package: a cone of the zone's mass growing at tan={construction.ConeSpreadTangent:0.##} per metre of depth against the membrane") +
                "; simply-supported span and the shape value at the hit are engineering estimates" +
                (!outgoingComplete
                    ? "; unknown ejecta makes retained mass participation an upper-bound estimate"
                    : "");
            construction.Provenance = constructionProvenance;
            coupling = new BabtTransferModel.Coupling
            {
                PostImpactConstruction = construction,
                ImpactModeFactor = 1,
                OutgoingInventoryComplete = outgoingComplete,
                Provenance = constructionProvenance + "; damage: " + damage.Provenance,
                Readiness = BabtModel.Readiness.Provisional,
            };
            diagnostic = supports != null && supports.Count > 0
                ? "BABT coupling resolved from the penetration construction plus exact support components; shared-mode kinematics and centre impact are provisional."
                : "BABT coupling resolved from the established penetration construction; centre impact and support are provisional.";
            return true;
        }

        private static bool TryAppendComponent(AmmoDataCache.PlateGeometry plate,
            IDictionary<string, AmmoDataCache.MaterialPhysics> materials,
            double faceFraction, double backingFraction,
            double faceRetainedThickness, double backingRetainedThickness,
            bool brittleFaceFailed,
            ICollection<BabtModel.Layer> layers,
            ICollection<string> provenance, ref double physicalMass,
            ref double dampingMassSum,
            ref double dampingWeighted, out string diagnostic)
        {
            diagnostic = null;
            if (!PositiveFinite(plate.T) || string.IsNullOrWhiteSpace(plate.M) ||
                !materials.TryGetValue(plate.M, out var material) || material == null)
            {
                diagnostic = "Construction thickness or material is missing.";
                return false;
            }
            if (!PositiveFinite(material.DensityGCm3))
            {
                diagnostic = $"Material '{plate.M}' has no finite positive density.";
                return false;
            }
            if (!Finite(plate.P) || plate.P < 0 || plate.P > 1)
            {
                diagnostic = "Construction density ratio/packing is non-finite or outside [0, 1].";
                return false;
            }
            if (!Finite(plate.B) || plate.B < 0)
            {
                diagnostic = "Construction backing thickness is non-finite or negative.";
                return false;
            }
            if (!Finite(plate.Y) || plate.Y < 0)
            {
                diagnostic = "Construction yield-strength override is non-finite or negative.";
                return false;
            }
            if (string.IsNullOrWhiteSpace(plate.ConstructionSource))
            {
                diagnostic = "Construction thickness/backing has no provenance.";
                return false;
            }

            var packed = PositiveFinite(plate.P) ? Math.Min(plate.P, 1) : 1;
            if (!TryComponentArea(plate, out var componentArea))
            {
                diagnostic = "The component has no finite physical area for mass participation.";
                return false;
            }
            physicalMass += material.DensityGCm3 * 1000.0 * packed *
                            plate.T / 1000.0 * componentArea;
            if (!TryBuildLayer(plate.M, plate.BabtForm, plate.T, packed,
                    plate.Y > 0 ? plate.Y : material.YieldMPa,
                    material, faceFraction, faceRetainedThickness, brittleFaceFailed,
                    false, out var face, out var dampingRatio, out diagnostic))
            {
                return false;
            }
            if (face != null)
            {
                face.BondedToPrevious = false;
                layers.Add(face);
                AddDampingWeight(face, dampingRatio, ref dampingMassSum, ref dampingWeighted);
                provenance.Add($"{plate.M} face: {plate.ConstructionOrigin}, {plate.ConstructionSource}; " +
                               $"form={plate.BabtForm}, density-ratio/packing={packed:0.####}, " +
                               $"coherent-net-section={faceFraction:0.####}, retained-thickness={faceRetainedThickness:0.####}; stiffness uses A proportional to f, D proportional to f^3 and metal yield moment proportional to f^2; damage mapping is provisional" +
                               (packed < 0.999 && (plate.BabtForm == "IsotropicPlate" ||
                                                  plate.BabtForm == "BrittleFace")
                                   ? "; item density override is reused for physical mass while elastic constants remain the generic material estimate"
                                   : ""));
            }

            if (plate.B > 0)
            {
                if (!Finite(plate.BP) || plate.BP < 0 || plate.BP > 1)
                {
                    diagnostic = "Backing packing fraction is non-finite or outside [0, 1].";
                    return false;
                }
                var backingKey = string.IsNullOrWhiteSpace(plate.BM) ? "Aramid" : plate.BM;
                if (!materials.TryGetValue(backingKey, out var backingMaterial) || backingMaterial == null)
                {
                    diagnostic = $"Backing material '{backingKey}' is absent from the material table.";
                    return false;
                }
                if (!PositiveFinite(backingMaterial.DensityGCm3))
                {
                    diagnostic = $"Backing material '{backingKey}' has no finite positive density.";
                    return false;
                }
                var backingPacked = PositiveFinite(plate.BP)
                    ? Math.Min(plate.BP, 1)
                    : backingKey.Equals("Aramid", StringComparison.OrdinalIgnoreCase)
                        ? BallisticLimit.SewnPacked
                        : 1;
                physicalMass += backingMaterial.DensityGCm3 * 1000.0 * backingPacked *
                                plate.B / 1000.0 * componentArea;
                if (!TryBuildLayer(backingKey, plate.BabtBackingForm, plate.B,
                        backingPacked, backingMaterial.YieldMPa, backingMaterial,
                        backingFraction, backingRetainedThickness, false, true, out var backing,
                        out var backingDamping, out diagnostic))
                {
                    return false;
                }
                if (backing != null)
                {
                    backing.BondedToPrevious = plate.BabtBackingForm == "BondedLaminate" &&
                                               face != null;
                    layers.Add(backing);
                    AddDampingWeight(backing, backingDamping,
                        ref dampingMassSum, ref dampingWeighted);
                    provenance.Add($"{backingKey} intrinsic backing: {plate.ConstructionSource}; " +
                                   $"form={plate.BabtBackingForm}, packing={backingPacked:0.####}, " +
                                   $"coherent-net-section={backingFraction:0.####}, retained-thickness={backingRetainedThickness:0.####}; stiffness uses the form-specific retained-thickness law; damage mapping is provisional");
                }
            }

            if (face == null && plate.B <= 0)
            {
                diagnostic = "The component has no coherent post-impact face or backing layer.";
                return false;
            }
            return true;
        }

        private static bool TryBuildLayer(string name, string form, double thicknessMm,
            double packed, double yieldMpa, AmmoDataCache.MaterialPhysics material,
            double coherentFraction, double effectiveThicknessFraction,
            bool excludeBrittle, bool backing,
            out BabtModel.Layer layer, out double dampingRatio, out string diagnostic)
        {
            layer = null;
            dampingRatio = 0;
            diagnostic = null;
            if (!PositiveFinite(coherentFraction) || effectiveThicknessFraction <= 0)
            {
                return true;
            }
            if (form == "BrittleFace" && excludeBrittle)
            {
                return true;
            }
            if (!TryEvidence(material.StructuralDampingRatio, true,
                    out dampingRatio, out var dampingSource))
            {
                diagnostic = $"Material '{name}' has no sourced structural damping ratio.";
                return false;
            }
            if (!PositiveFinite(material.DensityGCm3) || !PositiveFinite(packed) || packed > 1 ||
                !PositiveFinite(material.FailureStrain))
            {
                diagnostic = $"Material '{name}' has invalid density, packing or failure strain.";
                return false;
            }

            var layerForm = BabtModel.LayerForm.MetalPlate;
            var young = 0.0;
            var poisson = 0.0;
            var extensional = 0.0;
            var flexural = 0.0;
            var membrane = 0.0;
            var mechanicalEvidence = "";
            if (form == "IsotropicPlate" || form == "BrittleFace")
            {
                layerForm = form == "BrittleFace"
                    ? BabtModel.LayerForm.BrittleFace
                    : BabtModel.LayerForm.MetalPlate;
                if (!TryEvidence(material.YoungModulusGPa, false, out var eGpa,
                        out var eSource) ||
                    !TryEvidence(material.PoissonRatio, true, out poisson,
                        out var nuSource))
                {
                    diagnostic = $"Material '{name}' lacks sourced isotropic elastic properties.";
                    return false;
                }
                if (poisson <= -1 || poisson >= 0.5)
                {
                    diagnostic = $"Material '{name}' has a Poisson ratio outside (-1, 0.5).";
                    return false;
                }
                young = eGpa * 1e9;
                mechanicalEvidence = "; E: " + eSource + "; nu: " + nuSource;
                if (layerForm == BabtModel.LayerForm.MetalPlate &&
                    (!PositiveFinite(yieldMpa) || material.FailureStrain <= yieldMpa * 1e6 / young))
                {
                    diagnostic = $"Metal '{name}' lacks a valid yield/failure-strain domain.";
                    return false;
                }
            }
            else if (form == "BondedLaminate")
            {
                layerForm = BabtModel.LayerForm.RigidLaminate;
                if (!TryEvidence(material.RigidLaminateModulusGPa, false,
                        out var laminateGpa, out var laminateSource) ||
                    !TryEvidence(material.RigidLaminatePoissonRatio, true,
                        out poisson, out var laminateNuSource))
                {
                    diagnostic = $"Material '{name}' lacks a sourced effective laminate modulus.";
                    return false;
                }
                mechanicalEvidence = "; effective package E: " + laminateSource +
                                     "; effective package nu: " + laminateNuSource;
                if (poisson <= -1 || poisson >= 0.5)
                {
                    diagnostic = $"Material '{name}' has a laminate Poisson ratio outside (-1, 0.5).";
                    return false;
                }
                var h = thicknessMm / 1000.0;
                var effectiveE = laminateGpa * 1e9 * packed;
                var denominator = 1.0 - poisson * poisson;
                extensional = effectiveE * h / denominator;
                flexural = effectiveE * h * h * h / (12.0 * denominator);
            }
            else if (form == "SoftWoven" || form == "SoftUd")
            {
                layerForm = BabtModel.LayerForm.SoftFabric;
                if (!PositiveFinite(material.FibreTensileMPa))
                {
                    diagnostic = $"Soft package '{name}' lacks fibre tensile strength.";
                    return false;
                }
                var secant = material.FibreTensileMPa * 1e6 / material.FailureStrain;
                // Both woven cloth and a balanced 0/90 UD package place about half
                // of their fibre in either principal direction. A single UD ply has
                // no isotropic radial membrane reduction and is outside this form.
                var orientationShare = 0.5;
                membrane = secant * packed * orientationShare * thicknessMm / 1000.0;
            }
            else
            {
                diagnostic = $"BABT form '{form ?? "missing"}' is unsupported.";
                return false;
            }

            layer = new BabtModel.Layer
            {
                Name = (backing ? "backing " : "face ") + name,
                Form = layerForm,
                State = BabtModel.LayerState.Intact,
                ThicknessM = thicknessMm / 1000.0,
                DensityKgM3 = material.DensityGCm3 * 1000.0 * packed,
                YoungModulusPa = young,
                PoissonRatio = poisson,
                ExtensionalStiffnessNPerM = extensional,
                FlexuralRigidityNm = flexural,
                YieldStrengthPa = yieldMpa * 1e6,
                FailureStrain = material.FailureStrain,
                MembraneStiffnessNPerM = membrane,
                CoherentFraction = coherentFraction,
                EffectiveThicknessFraction = effectiveThicknessFraction,
                Provenance = (material.Class ?? "") + " material; " +
                             (MaterialSource(material) ?? "material-table properties") +
                             mechanicalEvidence +
                             "; damping: " + dampingSource +
                             (layerForm == BabtModel.LayerForm.SoftFabric
                                 ? "; membrane A estimated as (fibre tensile/failure strain)*packing*0.5*h for woven or balanced 0/90 package; no yarn modulus is used, and layup/crimp/high-rate package response remains provisional"
                                 : layerForm == BabtModel.LayerForm.RigidLaminate
                                     ? "; A and D reduced from sourced effective package modulus, packing and physical thickness"
                                     : ""),
                Readiness = BabtModel.Readiness.Provisional,
            };
            return true;
        }

        private static string MaterialSource(AmmoDataCache.MaterialPhysics material)
        {
            // Legacy material wire did not carry its broad penetration source. The
            // mechanical parameter objects above carry the required exact citations.
            if (!string.IsNullOrWhiteSpace(material?.Source)) return material.Source;
            if (!string.IsNullOrWhiteSpace(material?.YoungModulusGPa?.Source))
                return material.YoungModulusGPa.Source;
            return material?.RigidLaminateModulusGPa?.Source;
        }

        private static void AddDampingWeight(BabtModel.Layer layer, double ratio,
            ref double massSum, ref double weighted)
        {
            var arealMass = layer.DensityKgM3 * layer.ThicknessM * layer.CoherentFraction;
            massSum += arealMass;
            weighted += arealMass * ratio;
        }

        /// <summary>The share of a component's area (and so of its mass) inside the bulge zone, 0..1.</summary>
        private static double ZoneShare(double zoneAreaM2, double componentAreaM2)
        {
            if (!PositiveFinite(zoneAreaM2) || !PositiveFinite(componentAreaM2))
            {
                return 0;
            }
            return Math.Min(1.0, zoneAreaM2 / componentAreaM2);
        }

        private static bool TryComponentArea(AmmoDataCache.PlateGeometry plate,
            out double areaM2)
        {
            areaM2 = plate.BabtWidthMm * plate.BabtHeightMm / 1e6;
            return PositiveFinite(areaM2) && KnownEvidence(plate.BabtGeometryStatus) &&
                   !string.IsNullOrWhiteSpace(plate.BabtGeometrySource);
        }

        private static double ReducedLinearStiffness(IList<BabtModel.Layer> layers,
            double widthM, double heightM)
        {
            var area = widthM * heightM;
            var lambda = Math.PI * Math.PI / (widthM * widthM) +
                         Math.PI * Math.PI / (heightM * heightM);
            var modalFactor = area * lambda * lambda / 4.0;
            var stiffness = 0.0;
            var first = 0;
            while (first < layers.Count)
            {
                var end = first + 1;
                while (end < layers.Count && layers[end].BondedToPrevious) end++;
                if (layers[first].Form == BabtModel.LayerForm.SoftFabric)
                {
                    first = end;
                    continue;
                }

                var thickness = 0.0;
                var sumA = 0.0;
                var sumAz = 0.0;
                for (var i = first; i < end; i++)
                {
                    var layer = layers[i];
                    var a = ExtensionalStiffness(layer);
                    var centre = thickness + layer.ThicknessM / 2.0;
                    thickness += layer.ThicknessM;
                    sumA += a;
                    sumAz += a * centre;
                }
                if (!(sumA > 0) || !Finite(sumA)) return double.NaN;
                var neutral = sumAz / sumA;
                var z = 0.0;
                for (var i = first; i < end; i++)
                {
                    var layer = layers[i];
                    var centre = z + layer.ThicknessM / 2.0;
                    var a = ExtensionalStiffness(layer);
                    stiffness += (IntrinsicFlexuralRigidity(layer) +
                                  a * (centre - neutral) * (centre - neutral)) * modalFactor;
                    z += layer.ThicknessM;
                }
                first = end;
            }
            return stiffness;
        }

        private static double ExtensionalStiffness(BabtModel.Layer layer)
        {
            if (layer.Form == BabtModel.LayerForm.RigidLaminate)
                return layer.ExtensionalStiffnessNPerM * layer.CoherentFraction *
                       layer.EffectiveThicknessFraction;
            return layer.YoungModulusPa * layer.ThicknessM * layer.CoherentFraction *
                   layer.EffectiveThicknessFraction /
                   (1.0 - layer.PoissonRatio * layer.PoissonRatio);
        }

        private static double IntrinsicFlexuralRigidity(BabtModel.Layer layer)
        {
            var f = layer.EffectiveThicknessFraction;
            if (layer.Form == BabtModel.LayerForm.RigidLaminate)
                return layer.FlexuralRigidityNm * layer.CoherentFraction * f * f * f;
            return layer.YoungModulusPa * layer.ThicknessM * layer.ThicknessM *
                   layer.ThicknessM * layer.CoherentFraction * f * f * f /
                   (12.0 * (1.0 - layer.PoissonRatio * layer.PoissonRatio));
        }

        private static bool TryEvidence(AmmoDataCache.BabtParameter parameter,
            bool allowZero, out double value, out string source)
        {
            value = parameter?.Value ?? double.NaN;
            source = parameter?.Source;
            return Finite(value) && (allowZero ? value >= 0 : value > 0) &&
                   !string.IsNullOrWhiteSpace(source) && KnownEvidence(parameter.Status);
        }

        private static bool KnownEvidence(string status)
        {
            return string.Equals(status, "Measured", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(status, "Estimated", StringComparison.OrdinalIgnoreCase);
        }

        private static bool UnitFraction(double value)
        {
            return Finite(value) && value >= 0 && value <= 1;
        }

        private static bool ValidateDamage(ResolvedImpactDamage damage,
            out string diagnostic)
        {
            if (damage == null || !Finite(damage.HoleAreaM2) || damage.HoleAreaM2 < 0 ||
                (damage.CoherentFractionsKnown &&
                 (!UnitFraction(damage.FaceCoherentFraction) ||
                  !UnitFraction(damage.BackingCoherentFraction))) ||
                !UnitFraction(damage.FaceRetainedThicknessFraction) ||
                !UnitFraction(damage.BackingRetainedThicknessFraction) ||
                !Finite(damage.KnownOutgoingEjectedMassKg) ||
                damage.KnownOutgoingEjectedMassKg < 0 ||
                !Finite(damage.RetainedProjectileMassKg) ||
                damage.RetainedProjectileMassKg < 0 ||
                string.IsNullOrWhiteSpace(damage.Provenance))
            {
                diagnostic = "Resolved component damage is missing, non-finite, out of range or unsourced.";
                return false;
            }
            diagnostic = null;
            return true;
        }

        private static void ResolveCoherence(ResolvedImpactDamage damage, double areaM2,
            out double face, out double backing)
        {
            if (damage.CoherentFractionsKnown)
            {
                face = damage.FaceCoherentFraction;
                backing = damage.BackingCoherentFraction;
                return;
            }

            var netSection = damage.Perforated
                ? Math.Max(0, 1.0 - damage.HoleAreaM2 / areaM2)
                : 1.0;
            face = netSection;
            backing = netSection;
        }

        private static bool PositiveFinite(double value)
        {
            return Finite(value) && value > 0;
        }

        internal static bool TryResolve(AmmoDataCache.BabtConstructionEnvelope envelope,
            out BabtModel.Construction construction, out string diagnostic)
        {
            construction = null;
            var p = envelope?.Profile;
            if (p == null)
            {
                diagnostic = "BABT construction payload is null.";
                return false;
            }

            var gaps = new List<string>();
            var readiness = BabtModel.Readiness.Calibrated;
            if (string.IsNullOrWhiteSpace(p.Source)) gaps.Add("construction composition has no source");
            var width = Required(p.WidthMm, "construction width", gaps, ref readiness);
            var height = Required(p.HeightMm, "construction height", gaps, ref readiness);
            // the profile's two masses are the local zone and the rest of the panel
            var localMass = Required(p.LocalEffectiveMassKg, "local effective mass", gaps, ref readiness);
            var rigidMass = Required(p.RigidEffectiveMassKg, "rigid effective mass", gaps, ref readiness);
            var flexuralDamping = RequiredNonnegative(p.FlexuralDampingNsPerM, "flexural damping", gaps,
                ref readiness);
            var curvature = RequiredNonnegative(p.CurvatureRadiusMm, "construction curvature", gaps,
                ref readiness);
            if (curvature > 0)
            {
                gaps.Add("curved shells are outside the flat simply-supported reduction");
            }
            if (HasPositive(p.EdgeStiffnessNPerM) || HasPositive(p.EdgeDampingNsPerM))
            {
                gaps.Add("elastic carrier edge support is not represented by SimplySupported");
            }
            if (HasPositive(p.PadThicknessMm) || HasPositive(p.PadModulusMPa))
            {
                gaps.Add("construction-local pad data must be resolved through an applicable body profile");
            }

            if (!string.Equals(p.Support, "SimplySupported", StringComparison.OrdinalIgnoreCase))
            {
                gaps.Add(string.IsNullOrWhiteSpace(p.Support)
                    ? "boundary condition is missing"
                    : $"boundary condition '{p.Support}' is unsupported");
            }

            var layers = new List<BabtModel.Layer>();
            if (p.Layers == null || p.Layers.Count == 0)
            {
                gaps.Add("construction has no physical layers");
            }
            else
            {
                for (var i = 0; i < p.Layers.Count; i++)
                {
                    var layer = ResolveLayer(p.Layers[i], i, gaps, ref readiness);
                    if (layer != null)
                    {
                        layers.Add(layer);
                    }
                }
            }
            ValidateKind(p.Kind, layers, gaps);

            if (gaps.Count > 0)
            {
                diagnostic = string.Join("; ", gaps);
                return false;
            }

            construction = new BabtModel.Construction
            {
                WidthM = width / 1000.0,
                HeightM = height / 1000.0,
                ParticipatingMassKg = localMass + rigidMass,
                LocalZoneMassKg = localMass,
                ArealMassKgM2 = (localMass + rigidMass) / (width * height / 1e6),
                FlexuralDampingNsPerM = flexuralDamping,
                Boundary = BabtModel.BoundaryCondition.SimplySupported,
                Layers = layers.ToArray(),
                Provenance = Provenance(envelope.ProfileKey, p.Source, p.Notes),
                Readiness = readiness,
            };
            diagnostic = readiness == BabtModel.Readiness.Calibrated
                ? "BABT construction resolved from measured inputs for a centred effective-mode response; off-centre/edge BFD is unsupported."
                : "BABT construction resolved with explicitly identified estimates for a centred effective-mode response; off-centre/edge BFD is unsupported.";
            return true;
        }

        private static BabtModel.Layer ResolveLayer(AmmoDataCache.BabtLayerProfile p, int index,
            ICollection<string> gaps, ref BabtModel.Readiness readiness)
        {
            if (p == null)
            {
                gaps.Add($"layer {index}: payload is null");
                return null;
            }

            var prefix = $"layer {index} ({p.Material ?? "unnamed"})";
            if (string.IsNullOrWhiteSpace(p.Source)) gaps.Add(prefix + ": layer composition has no source");
            if (!TryForm(p.Form, out var form))
            {
                gaps.Add($"{prefix}: form '{p.Form ?? "missing"}' is unsupported");
                return null;
            }

            var h = Required(p.ThicknessMm, prefix + " thickness", gaps, ref readiness);
            var rho = Required(p.DensityKgM3, prefix + " density", gaps, ref readiness);
            var e = 0.0;
            var nu = 0.0;
            var a = 0.0;
            var d = 0.0;
            var membrane = 0.0;
            var yield = 0.0;
            var failure = Required(p.FailureStrain, prefix + " failure strain", gaps, ref readiness);

            switch (form)
            {
                case BabtModel.LayerForm.MetalPlate:
                    e = Required(p.YoungModulusGPa, prefix + " Young modulus", gaps, ref readiness) * 1e9;
                    nu = RequiredPoisson(p.PoissonRatio, prefix + " Poisson ratio", gaps, ref readiness);
                    yield = Required(p.YieldStrengthMPa, prefix + " yield strength", gaps, ref readiness) * 1e6;
                    if (e > 0 && yield > 0 && failure <= yield / e)
                    {
                        gaps.Add(prefix + " failure strain must exceed elastic yield strain");
                    }
                    break;
                case BabtModel.LayerForm.BrittleFace:
                    e = Required(p.YoungModulusGPa, prefix + " Young modulus", gaps, ref readiness) * 1e9;
                    nu = RequiredPoisson(p.PoissonRatio, prefix + " Poisson ratio", gaps, ref readiness);
                    break;
                case BabtModel.LayerForm.RigidLaminate:
                    a = Required(p.ExtensionalStiffnessNPerM, prefix + " extensional stiffness", gaps,
                        ref readiness);
                    d = Required(p.FlexuralRigidityNm, prefix + " flexural rigidity", gaps, ref readiness);
                    break;
                case BabtModel.LayerForm.SoftFabric:
                    membrane = Required(p.MembraneStiffnessNPerM, prefix + " membrane stiffness", gaps,
                        ref readiness);
                    break;
            }

            return new BabtModel.Layer
            {
                Name = string.IsNullOrWhiteSpace(p.Material) ? $"layer {index}" : p.Material,
                Form = form,
                State = BabtModel.LayerState.Intact,
                ThicknessM = h / 1000.0,
                DensityKgM3 = rho,
                YoungModulusPa = e,
                PoissonRatio = nu,
                ExtensionalStiffnessNPerM = a,
                FlexuralRigidityNm = d,
                YieldStrengthPa = yield,
                MembraneStiffnessNPerM = membrane,
                FailureStrain = failure,
                BondedToPrevious = p.BondedToPrevious,
                Provenance = Provenance(p.Material, p.Source, null),
                Readiness = readiness,
            };
        }

        private static bool TryForm(string form, out BabtModel.LayerForm value)
        {
            if (string.Equals(form, "IsotropicPlate", StringComparison.OrdinalIgnoreCase))
            {
                value = BabtModel.LayerForm.MetalPlate;
                return true;
            }
            if (string.Equals(form, "BondedLaminate", StringComparison.OrdinalIgnoreCase))
            {
                value = BabtModel.LayerForm.RigidLaminate;
                return true;
            }
            if (string.Equals(form, "SoftWoven", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(form, "SoftUd", StringComparison.OrdinalIgnoreCase))
            {
                value = BabtModel.LayerForm.SoftFabric;
                return true;
            }
            if (string.Equals(form, "BrittleFace", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(form, "GlassPly", StringComparison.OrdinalIgnoreCase))
            {
                value = BabtModel.LayerForm.BrittleFace;
                return true;
            }

            value = default;
            return false;
        }

        private static void ValidateKind(string kind, IList<BabtModel.Layer> layers,
            ICollection<string> gaps)
        {
            bool All(BabtModel.LayerForm form)
            {
                if (layers.Count == 0) return false;
                for (var i = 0; i < layers.Count; i++) if (layers[i].Form != form) return false;
                return true;
            }

            switch (kind)
            {
                case "MetalPlate":
                    if (!All(BabtModel.LayerForm.MetalPlate)) gaps.Add("MetalPlate requires only metal plate layers");
                    break;
                case "BondedFibreLaminate":
                    if (!All(BabtModel.LayerForm.RigidLaminate)) gaps.Add("BondedFibreLaminate requires measured rigid-laminate layers");
                    break;
                case "SoftIntegrated":
                    if (!All(BabtModel.LayerForm.SoftFabric)) gaps.Add("SoftIntegrated requires soft-fabric package layers");
                    break;
                case "CeramicComposite":
                    if (layers.Count < 2 || layers[0].Form != BabtModel.LayerForm.BrittleFace)
                        gaps.Add("CeramicComposite requires a brittle face and an explicit backing layer");
                    break;
                case "LayerStack":
                    if (layers.Count == 0) gaps.Add("LayerStack requires an ordered physical layer stack");
                    break;
                case "GlassLaminate":
                    if (layers.Count < 2 || layers[0].Form != BabtModel.LayerForm.BrittleFace)
                        gaps.Add("GlassLaminate requires explicit glass plies and interlayers");
                    break;
                default:
                    gaps.Add($"construction kind '{kind ?? "missing"}' is unsupported");
                    break;
            }
        }

        private static double Required(AmmoDataCache.BabtParameter p, string name,
            ICollection<string> gaps, ref BabtModel.Readiness readiness)
        {
            if (p?.Value == null || !Finite(p.Value.Value) || p.Value <= 0 ||
                !Evidence(p, ref readiness))
            {
                gaps.Add(Gap(name, p));
                return 0;
            }
            return p.Value.Value;
        }

        private static double RequiredPoisson(AmmoDataCache.BabtParameter p, string name,
            ICollection<string> gaps, ref BabtModel.Readiness readiness)
        {
            if (p?.Value == null || !Finite(p.Value.Value) || !Evidence(p, ref readiness))
            {
                gaps.Add(Gap(name, p));
                return 0;
            }
            var value = p.Value.Value;
            if (value <= -1 || value >= 0.5)
            {
                gaps.Add(name + " must be greater than -1 and below 0.5");
                return 0;
            }
            return value;
        }

        internal static bool TryResolveNumerics(AmmoDataCache.BabtNumericsProfile profile,
            out BabtModel.Numerics numerics, out string diagnostic)
        {
            numerics = null;
            if (profile == null)
            {
                diagnostic = "No BABT numerical integration policy is authored.";
                return false;
            }

            var gaps = new List<string>();
            var readiness = BabtModel.Readiness.Calibrated;
            if (string.IsNullOrWhiteSpace(profile.Source))
            {
                gaps.Add("BABT numerical policy has no provenance");
            }
            var dt = Required(profile.TimeStepS, "integration time step", gaps, ref readiness);
            var duration = Required(profile.SimulationDurationS, "simulation duration", gaps, ref readiness);
            var maxStepsRaw = Required(profile.MaximumIntegrationSteps,
                "maximum integration steps", gaps, ref readiness);
            var stepsPerPeriod = Required(profile.MinimumStepsPerPeriod,
                "minimum steps per period", gaps, ref readiness);
            var energyError = Required(profile.MaximumRelativeEnergyError,
                "maximum relative energy error", gaps, ref readiness);
            var settledVelocity = RequiredNonnegative(profile.SettledVelocityToleranceMps,
                "settled velocity tolerance", gaps, ref readiness);
            var settledForce = RequiredNonnegative(profile.SettledForceToleranceN,
                "settled force tolerance", gaps, ref readiness);
            if (maxStepsRaw > int.MaxValue ||
                Math.Abs(maxStepsRaw - Math.Round(maxStepsRaw)) > 1e-9)
            {
                gaps.Add("maximum integration steps must be a positive integer in Int32 range");
            }
            if (dt > 0 && duration > 0 && maxStepsRaw > 0 &&
                Math.Ceiling(duration / dt) > maxStepsRaw)
            {
                gaps.Add("simulation duration divided by time step exceeds the workload ceiling");
            }
            if (gaps.Count > 0)
            {
                diagnostic = string.Join("; ", gaps);
                return false;
            }

            numerics = new BabtModel.Numerics
            {
                TimeStepS = dt,
                SimulationDurationS = duration,
                MaximumIntegrationSteps = (int)Math.Round(maxStepsRaw),
                MinimumStepsPerPeriod = stepsPerPeriod,
                MaximumRelativeEnergyError = energyError,
                SettledVelocityToleranceMps = settledVelocity,
                SettledForceToleranceN = settledForce,
                Provenance = profile.Source + "; " +
                    "dt: " + EvidenceSummary(profile.TimeStepS) + "; horizon: " +
                    EvidenceSummary(profile.SimulationDurationS) + "; max steps: " +
                    EvidenceSummary(profile.MaximumIntegrationSteps) + "; steps/period: " +
                    EvidenceSummary(profile.MinimumStepsPerPeriod) + "; energy error: " +
                    EvidenceSummary(profile.MaximumRelativeEnergyError) + "; settled velocity: " +
                    EvidenceSummary(profile.SettledVelocityToleranceMps) + "; settled force: " +
                    EvidenceSummary(profile.SettledForceToleranceN),
                Readiness = readiness,
            };
            diagnostic = "BABT numerical verification policy resolved.";
            return true;
        }

        private static string EvidenceSummary(AmmoDataCache.BabtParameter parameter)
        {
            var source = !string.IsNullOrWhiteSpace(parameter?.Source)
                ? parameter.Source
                : !string.IsNullOrWhiteSpace(parameter?.Reason)
                    ? parameter.Reason
                    : "no provenance";
            return (parameter?.Status ?? "Missing") + ", " +
                   source;
        }

        internal static bool TryResolveImpact(
            IDictionary<string, AmmoDataCache.BabtImpactProfile> profiles,
            string constructionKey, string ammoTemplateId, double projectileMassKg,
            double projectileDiameterM, double normalVelocityMps, double contactAreaM2,
            bool perforates, out BabtModel.Impact impact, out string diagnostic)
        {
            impact = null;
            if (profiles == null || profiles.Count == 0)
            {
                diagnostic = "No validated BABT projectile-contact profiles are authored.";
                return false;
            }

            var matches = new List<KeyValuePair<string, AmmoDataCache.BabtImpactProfile>>();
            foreach (var pair in profiles)
            {
                var p = pair.Value;
                if (p != null && Contains(p.ConstructionKeys, constructionKey) &&
                    Contains(p.AmmoKeys, ammoTemplateId))
                {
                    matches.Add(pair);
                }
            }
            if (matches.Count == 0)
            {
                diagnostic = "No BABT contact profile applies to this exact construction and ammunition.";
                return false;
            }
            var applicable = new List<KeyValuePair<string, AmmoDataCache.BabtImpactProfile>>();
            var exclusions = new List<string>();
            for (var i = 0; i < matches.Count; i++)
            {
                if (EnvelopeContains(matches[i].Value, projectileMassKg, projectileDiameterM,
                        normalVelocityMps, out var why))
                {
                    applicable.Add(matches[i]);
                }
                else
                {
                    exclusions.Add(matches[i].Key + ": " + why);
                }
            }
            if (applicable.Count == 0)
            {
                diagnostic = "No matching BABT contact profile contains this runtime impact: " +
                             string.Join("; ", exclusions);
                return false;
            }
            if (applicable.Count > 1)
            {
                diagnostic = "Overlapping BABT contact profiles claim this construction, ammunition and impact envelope.";
                return false;
            }

            var selected = applicable[0];
            var gaps = new List<string>();
            var readiness = BabtModel.Readiness.Calibrated;
            var p2 = selected.Value;
            if (string.IsNullOrWhiteSpace(p2.Source)) gaps.Add("impact/contact profile has no source");
            var minMass = Required(p2.MinProjectileMassG, "minimum projectile mass", gaps, ref readiness) / 1000.0;
            var maxMass = Required(p2.MaxProjectileMassG, "maximum projectile mass", gaps, ref readiness) / 1000.0;
            var minDia = Required(p2.MinProjectileDiameterMm, "minimum projectile diameter", gaps, ref readiness) / 1000.0;
            var maxDia = Required(p2.MaxProjectileDiameterMm, "maximum projectile diameter", gaps, ref readiness) / 1000.0;
            var minVelocity = Required(p2.MinNormalVelocityMps, "minimum normal velocity", gaps, ref readiness);
            var maxVelocity = Required(p2.MaxNormalVelocityMps, "maximum normal velocity", gaps, ref readiness);
            var stiffness = Required(p2.ProjectileContactStiffnessNPerM, "projectile contact stiffness", gaps, ref readiness);
            var damping = RequiredNonnegative(p2.ProjectileContactDampingNsPerM,
                "projectile contact damping", gaps, ref readiness);
            var dt = Required(p2.TimeStepS, "integration time step", gaps, ref readiness);
            var duration = Required(p2.SimulationDurationS, "simulation duration", gaps, ref readiness);
            var maxStepsRaw = Required(p2.MaximumIntegrationSteps, "maximum integration steps", gaps, ref readiness);
            var stepsPerPeriod = Required(p2.MinimumStepsPerPeriod, "minimum steps per period", gaps, ref readiness);
            var energyError = Required(p2.MaximumRelativeEnergyError, "maximum relative energy error", gaps,
                ref readiness);
            var settledVelocity = RequiredNonnegative(p2.SettledVelocityToleranceMps,
                "settled velocity tolerance", gaps, ref readiness);
            var settledForce = RequiredNonnegative(p2.SettledForceToleranceN,
                "settled force tolerance", gaps, ref readiness);

            if (maxMass < minMass || maxDia < minDia || maxVelocity < minVelocity)
            {
                gaps.Add("impact applicability envelope is inverted");
            }
            if (Math.Abs(maxStepsRaw - Math.Round(maxStepsRaw)) > 1e-9 || maxStepsRaw > int.MaxValue)
            {
                gaps.Add("maximum integration steps must be a positive integer");
            }
            if (projectileMassKg < minMass || projectileMassKg > maxMass ||
                projectileDiameterM < minDia || projectileDiameterM > maxDia ||
                normalVelocityMps < minVelocity || normalVelocityMps > maxVelocity)
            {
                gaps.Add("runtime impact lies outside the authored mass/diameter/normal-speed envelope");
            }
            if (!Finite(projectileMassKg) || !Finite(projectileDiameterM) ||
                !Finite(normalVelocityMps) || !Finite(contactAreaM2) ||
                projectileMassKg <= 0 || projectileDiameterM <= 0 ||
                normalVelocityMps <= 0 || contactAreaM2 <= 0)
            {
                gaps.Add("runtime projectile mass, diameter, normal velocity and contact area must be positive");
            }
            if (gaps.Count > 0)
            {
                diagnostic = string.Join("; ", gaps);
                return false;
            }

            impact = new BabtModel.Impact
            {
                ProjectileMassKg = projectileMassKg,
                NormalVelocityMps = normalVelocityMps,
                ProjectileContactStiffnessNPerM = stiffness,
                ProjectileContactDampingNsPerM = damping,
                ContactAreaM2 = contactAreaM2,
                TimeStepS = dt,
                SimulationDurationS = duration,
                MaximumIntegrationSteps = (int)Math.Round(maxStepsRaw),
                MinimumStepsPerPeriod = stepsPerPeriod,
                MaximumRelativeEnergyError = energyError,
                SettledVelocityToleranceMps = settledVelocity,
                SettledForceToleranceN = settledForce,
                ApplicabilityMinNormalVelocityMps = minVelocity,
                ApplicabilityMaxNormalVelocityMps = maxVelocity,
                Perforates = perforates,
                Provenance = selected.Key + ": " + (p2.Source ?? "") +
                             "; contact K/C: " +
                             EvidenceSummary(p2.ProjectileContactStiffnessNPerM) +
                             " / " + EvidenceSummary(p2.ProjectileContactDampingNsPerM) +
                             "; numerical controls: " + EvidenceSummary(p2.TimeStepS) +
                             " / " + EvidenceSummary(p2.SimulationDurationS),
                Readiness = readiness,
            };
            diagnostic = "BABT impact/contact profile resolved inside its authored envelope.";
            return true;
        }

        /// <summary>
        /// The regional body as the lumped chain of <see cref="BabtModel.BodyProfile"/>:
        /// skin stiffness → wall mass → visco-elastic stage → free torso. Every parameter
        /// is read from the profile with its evidence; nothing is derived from the footprint
        /// or from a gameplay setting, so the force on the body is the force a pendulum's
        /// load cell would read, not a solver constant.
        /// </summary>
        /// <summary>
        /// The witness behind a woven panel's cone: the rigid-plastic medium the
        /// backface-signature standard is written in, its yield pressure derived in the
        /// core from the calibration drop the book publishes. Nothing is inferred: a drop
        /// without its mass, sphere, height or dent is a gap.
        /// </summary>
        internal static bool TryResolveWitness(AmmoDataCache.BabtWitnessProfile p,
            double effectiveAreaM2, out BabtModel.BodyProfile witness, out string diagnostic)
        {
            witness = null;
            if (p == null)
            {
                diagnostic = "No BABT witness is authored.";
                return false;
            }
            if (!PositiveFinite(effectiveAreaM2))
            {
                diagnostic = "Resolved construction contact area must be finite and positive.";
                return false;
            }

            var gaps = new List<string>();
            var readiness = BabtModel.Readiness.Provisional;
            if (string.IsNullOrWhiteSpace(p.Source)) gaps.Add("witness has no source");
            var mass = Required(p.DropMassKg, "witness drop mass", gaps, ref readiness);
            var diameterMm = Required(p.SphereDiameterMm, "witness drop sphere diameter", gaps, ref readiness);
            var height = Required(p.DropHeightM, "witness drop height", gaps, ref readiness);
            var dentMm = Required(p.IndentationMm, "witness calibration indentation", gaps, ref readiness);
            if (gaps.Count > 0)
            {
                diagnostic = string.Join("; ", gaps);
                return false;
            }

            var pressure = BabtModel.WitnessYieldPressurePa(mass, diameterMm / 1000.0, height, dentMm / 1000.0);
            if (!PositiveFinite(pressure))
            {
                diagnostic = "The witness calibration drop does not define a yield pressure.";
                return false;
            }

            witness = new BabtModel.BodyProfile
            {
                WitnessYieldPressurePa = pressure,
                EffectiveContactAreaM2 = effectiveAreaM2,
                Provenance = "witness: " + p.Source +
                             $"; yield pressure {pressure / 1e6:0.###} MPa from the calibration drop " +
                             $"({mass:0.###} kg, {diameterMm:0.#} mm sphere, {height:0.##} m, {dentMm:0.#} mm dent)" +
                             $"; contact area={effectiveAreaM2:0.######} m2 from resolved construction",
                Readiness = BabtModel.Readiness.Provisional,
            };
            diagnostic = "BABT witness resolved from the backface-signature standard's calibration drop.";
            return true;
        }

        internal static bool TryResolveBody(
            IDictionary<string, AmmoDataCache.BabtBodyProfile> profiles,
            string region, double effectiveAreaM2,
            out BabtModel.BodyProfile body, out string diagnostic)
        {
            body = null;
            if (profiles == null || string.IsNullOrWhiteSpace(region) ||
                !profiles.TryGetValue(region, out var p) || p == null)
            {
                diagnostic = $"No BABT body profile is authored for region '{region ?? "missing"}'.";
                return false;
            }
            if (!PositiveFinite(effectiveAreaM2))
            {
                diagnostic = "Resolved construction contact area must be finite and positive.";
                return false;
            }

            var gaps = new List<string>();
            var readiness = BabtModel.Readiness.Provisional;
            if (string.IsNullOrWhiteSpace(p.Source)) gaps.Add("body/contact profile has no source");
            var chain = ResolveChain(p, gaps, ref readiness);
            if (gaps.Count > 0)
            {
                diagnostic = string.Join("; ", gaps);
                return false;
            }

            chain.EffectiveContactAreaM2 = effectiveAreaM2;
            chain.Provenance = region + ": " + p.Source + ChainEvidence(p) +
                               $"; contact area={effectiveAreaM2:0.######} m2 from resolved construction";
            chain.Readiness = BabtModel.Readiness.Provisional;
            body = chain;
            diagnostic = "BABT body profile resolved as an explicitly sourced lumped chain.";
            return true;
        }

        internal static bool TryResolveBody(
            IDictionary<string, AmmoDataCache.BabtBodyProfile> profiles,
            string region, string constructionKey, string padKey,
            out BabtModel.BodyProfile body, out string diagnostic)
        {
            body = null;
            if (profiles == null || string.IsNullOrWhiteSpace(region) ||
                !profiles.TryGetValue(region, out var p) || p == null)
            {
                diagnostic = $"No BABT body profile is authored for region '{region ?? "missing"}'.";
                return false;
            }
            if (!Contains(p.ConstructionKeys, constructionKey))
            {
                diagnostic = "The body profile was not validated with this exact armour construction.";
                return false;
            }
            if (!Contains(p.PadKeys, padKey))
            {
                diagnostic = "The body profile was not validated with this exact pad/liner stack.";
                return false;
            }

            var gaps = new List<string>();
            var readiness = BabtModel.Readiness.Calibrated;
            if (string.IsNullOrWhiteSpace(p.Source)) gaps.Add("body/contact profile has no source");
            var chain = ResolveChain(p, gaps, ref readiness);
            var area = Required(p.EffectiveContactAreaM2, "effective body contact area", gaps, ref readiness);
            if (gaps.Count > 0)
            {
                diagnostic = string.Join("; ", gaps);
                return false;
            }

            chain.EffectiveContactAreaM2 = area;
            chain.Provenance = region + ": " + (p.Source ?? "");
            chain.Readiness = readiness;
            body = chain;
            diagnostic = "BABT body/contact profile resolved for the exact construction and pad stack.";
            return true;
        }

        private static BabtModel.BodyProfile ResolveChain(AmmoDataCache.BabtBodyProfile p,
            ICollection<string> gaps, ref BabtModel.Readiness readiness)
        {
            var wall = Required(p.WallMassKg, "body wall mass", gaps, ref readiness);
            var skin = Required(p.SkinStiffnessNPerM, "skin stiffness", gaps, ref readiness);
            var stage = Required(p.StageStiffnessNPerM, "stage stiffness", gaps, ref readiness);
            var stiffeningMm = RequiredNonnegative(p.StageStiffeningDeflectionMm,
                "stage stiffening deflection", gaps, ref readiness);
            var stiffeningFactor = stiffeningMm > 0
                ? Required(p.StageStiffeningFactor, "stage stiffening factor", gaps, ref readiness)
                : 1.0;
            var compression = RequiredNonnegative(p.StageCompressionDampingNsPerM,
                "stage compression damping", gaps, ref readiness);
            var extension = RequiredNonnegative(p.StageExtensionDampingNsPerM,
                "stage extension damping", gaps, ref readiness);
            var viscoelasticK = RequiredNonnegative(p.ViscoelasticStiffnessNPerM,
                "viscoelastic branch stiffness", gaps, ref readiness);
            var viscoelasticC = RequiredNonnegative(p.ViscoelasticDampingNsPerM,
                "viscoelastic branch damping", gaps, ref readiness);
            var torso = Required(p.TorsoMassKg, "torso mass", gaps, ref readiness);
            var gapMm = RequiredNonnegative(p.InitialGapMm, "initial plate/body gap", gaps, ref readiness);
            if (stiffeningMm > 0 && stiffeningFactor < 1.0)
                gaps.Add("stage stiffening factor must be at least one");
            if ((viscoelasticK > 0) != (viscoelasticC > 0))
                gaps.Add("a viscoelastic branch needs both its spring and its damper, or neither");
            return new BabtModel.BodyProfile
            {
                WallMassKg = wall,
                SkinStiffnessNPerM = skin,
                StageStiffnessNPerM = stage,
                StageStiffeningDeflectionM = stiffeningMm / 1000.0,
                StageStiffeningFactor = stiffeningFactor,
                StageCompressionDampingNsPerM = compression,
                StageExtensionDampingNsPerM = extension,
                ViscoelasticStiffnessNPerM = viscoelasticK,
                ViscoelasticDampingNsPerM = viscoelasticC,
                TorsoMassKg = torso,
                InitialGapM = gapMm / 1000.0,
            };
        }

        private static string ChainEvidence(AmmoDataCache.BabtBodyProfile p)
        {
            return "; wall: " + EvidenceSummary(p.WallMassKg) +
                   "; skin: " + EvidenceSummary(p.SkinStiffnessNPerM) +
                   "; stage K: " + EvidenceSummary(p.StageStiffnessNPerM) +
                   "; stage C: " + EvidenceSummary(p.StageCompressionDampingNsPerM) +
                   " / " + EvidenceSummary(p.StageExtensionDampingNsPerM) +
                   "; torso: " + EvidenceSummary(p.TorsoMassKg) +
                   "; initial gap: " + EvidenceSummary(p.InitialGapMm);
        }

        private static bool Contains(string[] values, string sought)
        {
            if (values == null || string.IsNullOrWhiteSpace(sought)) return false;
            for (var i = 0; i < values.Length; i++)
            {
                if (string.Equals(values[i], sought, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static bool EnvelopeContains(AmmoDataCache.BabtImpactProfile p,
            double massKg, double diameterM, double velocityMps, out string diagnostic)
        {
            if (!PlainPositive(p.MinProjectileMassG, out var minMass) ||
                !PlainPositive(p.MaxProjectileMassG, out var maxMass) ||
                !PlainPositive(p.MinProjectileDiameterMm, out var minDia) ||
                !PlainPositive(p.MaxProjectileDiameterMm, out var maxDia) ||
                !PlainPositive(p.MinNormalVelocityMps, out var minVelocity) ||
                !PlainPositive(p.MaxNormalVelocityMps, out var maxVelocity))
            {
                diagnostic = "applicability envelope has a missing, non-finite or unsourced bound";
                return false;
            }
            if (maxMass < minMass || maxDia < minDia || maxVelocity < minVelocity)
            {
                diagnostic = "applicability envelope is inverted";
                return false;
            }
            var inside = massKg >= minMass / 1000.0 && massKg <= maxMass / 1000.0 &&
                         diameterM >= minDia / 1000.0 && diameterM <= maxDia / 1000.0 &&
                         velocityMps >= minVelocity && velocityMps <= maxVelocity;
            diagnostic = inside ? "inside" : "outside mass/diameter/normal-speed bounds";
            return inside;
        }

        private static bool PlainPositive(AmmoDataCache.BabtParameter p, out double value)
        {
            value = p?.Value ?? 0;
            if (!Finite(value) || value <= 0 || string.IsNullOrWhiteSpace(p?.Source)) return false;
            return string.Equals(p.Status, "Measured", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(p.Status, "Estimated", StringComparison.OrdinalIgnoreCase);
        }

        private static bool HasPositive(AmmoDataCache.BabtParameter p) => p?.Value is > 0;

        private static double RequiredNonnegative(AmmoDataCache.BabtParameter p, string name,
            ICollection<string> gaps, ref BabtModel.Readiness readiness)
        {
            if (p?.Value == null || !Finite(p.Value.Value) || p.Value < 0 ||
                !Evidence(p, ref readiness))
            {
                gaps.Add(Gap(name, p));
                return 0;
            }
            return p.Value.Value;
        }

        private static bool Finite(double value) =>
            !double.IsNaN(value) && !double.IsInfinity(value);

        private static bool Evidence(AmmoDataCache.BabtParameter p,
            ref BabtModel.Readiness readiness)
        {
            if (string.Equals(p.Status, "Measured", StringComparison.OrdinalIgnoreCase))
            {
                return !string.IsNullOrWhiteSpace(p.Source);
            }
            if (string.Equals(p.Status, "Estimated", StringComparison.OrdinalIgnoreCase))
            {
                readiness = BabtModel.Readiness.Provisional;
                return !string.IsNullOrWhiteSpace(p.Source);
            }
            return false;
        }

        private static string Gap(string name, AmmoDataCache.BabtParameter p)
        {
            if (!string.IsNullOrWhiteSpace(p?.Reason))
            {
                return name + ": " + p.Reason;
            }
            if (p?.Value != null && string.IsNullOrWhiteSpace(p.Source))
            {
                return name + ": value has no source";
            }
            return name + ": missing measured or estimated value";
        }

        private static string Provenance(string name, string source, string notes)
        {
            var result = string.IsNullOrWhiteSpace(name) ? "unnamed profile" : name;
            if (!string.IsNullOrWhiteSpace(source)) result += ": " + source;
            if (!string.IsNullOrWhiteSpace(notes)) result += " (" + notes + ")";
            return result;
        }
    }
}
