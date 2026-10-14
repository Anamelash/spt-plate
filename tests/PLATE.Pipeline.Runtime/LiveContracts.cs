using System;
using System.Collections.Generic;
using System.Linq;

namespace PLATE.Pipeline.Runtime
{
    // Contracts consume only recorded game output and independently stated physical
    // invariants. No call to a PLATE model is made while determining expected results.
    public static class LiveContracts
    {
        public static IEnumerable<RuntimeResult> Evaluate(IReadOnlyList<PipelineEvent> events)
        {
            foreach (var e in events)
            {
                if (e.Error != null)
                {
                    yield return new RuntimeResult { Test = "observer evidence", Cases = new[] { "TC-209", "TC-212" },
                        Status = "HARNESS_ERROR", Detail = e.Error };
                    continue;
                }
                if (e.Kind == "damage-ctor" && e.Plate)
                    yield return Result("no wound at plate contact", new[] { "TC-004", "TC-039", "TC-197" },
                        e.Damage == 0, $"plate DamageInfo.Damage={e.Damage:R}; tissue has not been entered", e);

                if (e.Kind == "child-ready" && e.Plate && e.Continuation.HasValue)
                    yield return Result("first flesh behind plate remains unpaid", new[] { "TC-029", "TC-095", "TC-099" },
                        e.Continuation == false, "post-plate child was marked as continuation of an already paid tissue wound", e);

                if (e.Kind == "create" && e.In != null)
                {
                    if (e.ExpectedPlateOrigin != null)
                        yield return Result("plate child rear origin", new[] { "TC-006", "TC-007", "TC-008", "TC-154" },
                            Distance(e.ExpectedPlateOrigin, e.Out.Position) <= 0.0015,
                            $"distance to independent rear-surface+2mm origin={Distance(e.ExpectedPlateOrigin, e.Out.Position):R}m", e);
                    if (e.Plate && e.In.State == "DeviationHit")
                        yield return Result("plate spawn preserves post-armor speed", new[] { "TC-005", "TC-011", "TC-021", "TC-154" },
                            Near(e.In.Speed, e.Out.Speed, 0.01),
                            $"post-armor {e.In.Speed:R}m/s -> born {e.Out.Speed:R}m/s before flesh", e);
                    if (e.TableSpeed.HasValue)
                        yield return Result("trajectory formed from launch state", new[] { "TC-154", "TC-155", "TC-156", "TC-157" },
                            Near(e.Out.Speed, e.TableSpeed.Value, 0.01) &&
                            Near(e.Out.MassG, e.TableMassG ?? double.NaN, 1e-5) &&
                            Near(e.Out.DiameterMm, e.TableDiameterMm ?? double.NaN, 1e-5),
                            "trajectory zero state must equal final Create parameters", e);
                }

                if (e.Kind == "armor-decision" && e.In != null && e.Out != null)
                {
                    yield return Result("armor is passive", new[] { "TC-018", "TC-019", "TC-034", "TC-109", "TC-110" },
                        Finite(e.Out.EnergyJ) && e.Out.EnergyJ <= e.In.EnergyJ + 0.01 &&
                        e.Out.MassG <= e.In.MassG + 1e-5 && e.Out.MassG >= 0 && e.Out.DiameterMm >= 0,
                        $"E {e.In.EnergyJ:R}->{e.Out.EnergyJ:R}J, mass {e.In.MassG:R}->{e.Out.MassG:R}g", e);
                    if (e.In.BlockedBy != null && e.In.BlockedBy != e.Item)
                        yield return Result("no direct armor decision after stop", new[] { "TC-020", "TC-035", "TC-040", "TC-216" },
                            false, $"{e.Item} evaluated after stop by {e.In.BlockedBy}", e);
                    var earlier = events.Where(p => p.Ordinal < e.Ordinal && p.Kind == "armor-decision" &&
                        p.Out?.Generation == e.In.Generation && p.Contact == e.Contact && e.Contact != 0).LastOrDefault();
                    if (earlier != null)
                        yield return Result("armor state continuity", new[] { "TC-018", "TC-019", "TC-036", "TC-038", "TC-111", "TC-112" },
                            SameState(earlier.Out, e.In), "same-collision second layer must consume preceding output", e);
                }

                if (e.Kind == "armor-apply")
                    yield return Result("armor durability is bounded", new[] { "TC-016", "TC-031", "TC-219", "TC-220" },
                        Finite(e.DurabilityAfter) && e.DurabilityAfter >= 0 &&
                        e.DurabilityAfter <= e.DurabilityBefore + 1e-5,
                        $"durability {e.DurabilityBefore:R}->{e.DurabilityAfter:R}", e);

                if (e.Kind == "babt-fallback" && e.BabtMode == "Extended")
                    yield return Result("Extended refusal must not substitute estimate trauma", new[] { "TC-112", "TC-122", "TC-123" },
                        false, $"actual Extended path used {e.BabtOutcome}; B={e.Blunt:R}", e);

                if (e.Kind == "health-delivery")
                {
                    if (e.Wound.HasValue && e.Blunt.HasValue)
                    {
                        yield return Result("wound plus BABT once at health", new[] { "TC-124", "TC-188", "TC-196", "TC-211" },
                            Near(e.Damage, e.Wound.Value + e.Blunt.Value, 1e-3),
                            $"requested {e.Damage:R}, W={e.Wound:R}, B={e.Blunt:R}", e);
                        if (e.Plate)
                            yield return Result("plate health has no wound component", new[] { "TC-001", "TC-017", "TC-036", "TC-197" },
                                e.Wound == 0, $"W={e.Wound:R} delivered from plate before flesh", e);
                    }
                    yield return Result("finite nonnegative health request", new[] { "TC-179", "TC-187", "TC-205" },
                        Finite(e.Damage) && e.Damage >= 0, $"damage={e.Damage:R}", e);
                }
            }
        }

        private static RuntimeResult Result(string name, string[] cases, bool pass, string detail, PipelineEvent e) =>
            new RuntimeResult { Test = name + $" event={e.Ordinal} shot={e.Out?.Generation ?? e.In?.Generation}",
                Cases = cases, Status = pass ? "PASS" : "FAIL", Detail = detail };

        private static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
        private static bool Near(double a, double b, double t) => Finite(a) && Finite(b) && Math.Abs(a - b) <= t;
        private static bool SameState(ProjectileSnapshot a, ProjectileSnapshot b) =>
            Near(a.MassG, b.MassG, 1e-5) && Near(a.DiameterMm, b.DiameterMm, 1e-5) &&
            Near(a.Speed, b.Speed, 0.01) && Near(a.X, b.X, 1e-5);
        private static double Distance(double[] a, double[] b)
        {
            if (a == null || b == null || a.Length != 3 || b.Length != 3) return double.PositiveInfinity;
            return Math.Sqrt(a.Select((v, i) => (v - b[i]) * (v - b[i])).Sum());
        }
    }
}
