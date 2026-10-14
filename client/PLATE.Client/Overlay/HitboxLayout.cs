using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace PLATE.Client.Overlay
{
    internal enum HitboxShape
    {
        Box,
        Capsule,
        Sphere,
    }

    /// <summary>
    /// The character's own axes: X to their right, Y up, Z forward, origin at the root
    /// transform (the feet). Everything the layout log prints is in this frame and in
    /// millimetres, so two hitboxes can be compared without knowing where on the map
    /// the character stood or which way they faced.
    /// </summary>
    internal struct BodyFrame
    {
        public const float MmPerM = 1000f;

        public Vector3 Origin;
        public Vector3 Right;
        public Vector3 Up;
        public Vector3 Forward;

        public BodyFrame(Vector3 origin, Vector3 right, Vector3 up, Vector3 forward)
        {
            Origin = origin;
            Right = right.normalized;
            Up = up.normalized;
            Forward = forward.normalized;
        }

        /// <summary>
        /// A frame read off the skeleton itself rather than off a transform: up runs from
        /// the pelvis to the head, right from the left hip to the right hip (made
        /// perpendicular to up), forward is their cross product. For a rig whose space is
        /// not the character's — a bind pose kept in the mesh's own axes — this is the
        /// only frame there is. The origin is the pelvis; callers that want the feet on
        /// the floor shift it afterwards with <see cref="WithFloorAt"/>.
        /// </summary>
        public static bool FromLandmarks(Vector3 pelvis, Vector3 head, Vector3 leftHip,
            Vector3 rightHip, out BodyFrame frame)
        {
            frame = default;
            var up = head - pelvis;
            var right = rightHip - leftHip;
            if (up.sqrMagnitude <= 1e-8f || right.sqrMagnitude <= 1e-8f)
            {
                return false;
            }

            up.Normalize();
            right -= up * Vector3.Dot(right, up);
            if (right.sqrMagnitude <= 1e-8f)
            {
                return false;
            }

            right.Normalize();
            frame = new BodyFrame(pelvis, right, up, Vector3.Cross(right, up));
            return true;
        }

        /// <summary>The same frame with its origin moved down the up axis by <paramref name="mm"/>.</summary>
        public BodyFrame WithFloorAt(float mm)
        {
            return new BodyFrame(Origin + Up * (mm / MmPerM), Right, Up, Forward);
        }

        /// <summary>World point (m) → body frame (mm).</summary>
        public Vector3 Point(Vector3 world)
        {
            return Vector(world - Origin);
        }

        /// <summary>World vector (m) → body frame (mm); length is kept.</summary>
        public Vector3 Vector(Vector3 world)
        {
            return new Vector3(
                Vector3.Dot(world, Right),
                Vector3.Dot(world, Up),
                Vector3.Dot(world, Forward)) * MmPerM;
        }
    }

    /// <summary>
    /// One hitbox as the physics engine sees it, in the body frame (mm). A box keeps its
    /// three half-axis vectors, a capsule its core segment and radius, a sphere its
    /// centre and radius — the shape itself, not the box drawn around it.
    /// </summary>
    internal sealed class Hitbox
    {
        public string Name;
        public string Part;
        public string Bone;
        public string Flags = "";
        public HitboxShape Shape;

        /// <summary>Collider component class (BodyPartCollider, ArmorPlateCollider, …).</summary>
        public string Class = "";

        /// <summary>EArmorPlateCollider of a plate collider; null for flesh. A plate
        /// reuses a flesh collider type (the SAPI back plate is "SpineTop"), so without
        /// this the two cannot be told apart.</summary>
        public string Plate;

        /// <summary>False for a collider whose GameObject is inactive (a plate slot with
        /// no plate in it). Described, but left out of overlaps and gaps.</summary>
        public bool Active = true;

        /// <summary>Extra lines the reader side wants printed under this hitbox.</summary>
        public List<string> Notes = new List<string>();

        /// <summary>Label unique within one character (two Ears share a name).</summary>
        public string Label;

        public Vector3 Center;

        /// <summary>Box: half-axis vectors for local x, y, z.</summary>
        public Vector3[] Half = new Vector3[3];

        /// <summary>Capsule: ends of the core segment; sphere: both equal the centre.</summary>
        public Vector3 SegA;
        public Vector3 SegB;

        /// <summary>Capsule and sphere radius; 0 for a box.</summary>
        public float Radius;

        /// <summary>Largest |cos| between two box axes — 0 when the box is a true box.
        /// A skewed parent scale turns it into a parallelepiped, and the closest-point
        /// arithmetic below assumes right angles.</summary>
        public float Skew;

        public float VolumeMl
        {
            get
            {
                const float mm3PerMl = 1000f;
                switch (Shape)
                {
                    case HitboxShape.Box:
                        // the triple product: exact for a skewed box as well
                        return 8f * Mathf.Abs(Vector3.Dot(Half[0], Vector3.Cross(Half[1], Half[2]))) /
                               mm3PerMl;
                    case HitboxShape.Capsule:
                        var cyl = (SegB - SegA).magnitude;
                        return (Mathf.PI * Radius * Radius * cyl +
                                4f / 3f * Mathf.PI * Radius * Radius * Radius) / mm3PerMl;
                    default:
                        return 4f / 3f * Mathf.PI * Radius * Radius * Radius / mm3PerMl;
                }
            }
        }

        /// <summary>Half the shape's thickness along a unit direction.</summary>
        public float Extent(Vector3 u)
        {
            if (Shape == HitboxShape.Box)
            {
                return Mathf.Abs(Vector3.Dot(Half[0], u)) +
                       Mathf.Abs(Vector3.Dot(Half[1], u)) +
                       Mathf.Abs(Vector3.Dot(Half[2], u));
            }

            return Mathf.Abs(Vector3.Dot(SegB - SegA, u)) * 0.5f + Radius;
        }

        /// <summary>Support of the core (box, segment or point) without the radius.</summary>
        internal float CoreSupport(Vector3 u)
        {
            if (Shape == HitboxShape.Box)
            {
                return Vector3.Dot(Center, u) + Extent(u);
            }

            return Mathf.Max(Vector3.Dot(SegA, u), Vector3.Dot(SegB, u));
        }

        /// <summary>Nearest point of the core to p (p itself when inside a box).</summary>
        internal Vector3 CoreClosest(Vector3 p)
        {
            if (Shape == HitboxShape.Box)
            {
                var d = p - Center;
                var q = Center;
                for (var i = 0; i < 3; i++)
                {
                    var len = Half[i].magnitude;
                    if (len <= 0f)
                    {
                        continue;
                    }

                    var e = Half[i] / len;
                    q += e * Mathf.Clamp(Vector3.Dot(d, e), -len, len);
                }

                return q;
            }

            var ab = SegB - SegA;
            var l2 = ab.sqrMagnitude;
            if (l2 <= 0f)
            {
                return SegA;
            }

            return SegA + ab * Mathf.Clamp01(Vector3.Dot(p - SegA, ab) / l2);
        }

        /// <summary>Edge and face directions of the core — the axes SAT has to try.</summary>
        internal IEnumerable<Vector3> CoreAxes()
        {
            if (Shape == HitboxShape.Box)
            {
                foreach (var h in Half)
                {
                    if (h.sqrMagnitude > 0f)
                    {
                        yield return h.normalized;
                    }
                }
            }
            else if ((SegB - SegA).sqrMagnitude > 0f)
            {
                yield return (SegB - SegA).normalized;
            }
        }
    }

    /// <summary>
    /// Where the hitboxes of one character actually are and how they sit against each
    /// other. Pure arithmetic over UnityEngine.Vector3 — no EFT types, no physics calls —
    /// so it runs in tests without a game.
    ///
    /// The shapes follow PhysX's own scaling rules: a box takes the full transform; a
    /// capsule's radius scales by the larger of the two cross-axis scales and its height
    /// by the axis scale, and when the height is no more than the diameter it is a
    /// sphere; a sphere scales by the largest axis scale.
    ///
    /// Separation between two hitboxes is signed: positive is the gap between the
    /// surfaces, negative is how deep they overlap (the shortest move that would pull
    /// them apart). Every shape is a convex core — box, segment, point — grown by a
    /// radius, so the gap is the core distance minus both radii (exact, by alternating
    /// projection), and when the cores themselves intersect the depth is the core
    /// penetration plus both radii, found over the separating-axis set (face normals and
    /// edge cross products), which is exact for these cores.
    /// </summary>
    internal static class HitboxLayout
    {
        /// <summary>Core distance below which the cores count as touching, mm.</summary>
        private const float CoreTouchMm = 1e-3f;

        /// <summary>Alternating projection stops when a step moves less than this, mm.</summary>
        private const float ProjectionStepMm = 1e-5f;

        private const int ProjectionMaxIter = 2000;

        /// <summary>How many non-overlapping neighbours each hitbox lists.</summary>
        public const int NearestShown = 3;

        /// <summary>Lowest point of any active hitbox along the frame's up axis, mm —
        /// where the floor is when the frame's origin is not at the feet.</summary>
        public static float FloorMm(IList<Hitbox> boxes)
        {
            var floor = float.MaxValue;
            foreach (var h in boxes)
            {
                if (h.Active)
                {
                    floor = Mathf.Min(floor, h.Center.y - h.Extent(Vector3.up));
                }
            }

            return floor == float.MaxValue ? 0f : floor;
        }

        public static Hitbox Box(BodyFrame f, Vector3 centerWorld,
            Vector3 axisX, Vector3 axisY, Vector3 axisZ, Vector3 size)
        {
            var h = new Hitbox { Shape = HitboxShape.Box, Center = f.Point(centerWorld) };
            h.Half[0] = f.Vector(axisX) * (Mathf.Abs(size.x) * 0.5f);
            h.Half[1] = f.Vector(axisY) * (Mathf.Abs(size.y) * 0.5f);
            h.Half[2] = f.Vector(axisZ) * (Mathf.Abs(size.z) * 0.5f);
            h.SegA = h.SegB = h.Center;

            var skew = 0f;
            for (var i = 0; i < 3; i++)
            {
                for (var j = i + 1; j < 3; j++)
                {
                    if (h.Half[i].sqrMagnitude > 0f && h.Half[j].sqrMagnitude > 0f)
                    {
                        skew = Mathf.Max(skew,
                            Mathf.Abs(Vector3.Dot(h.Half[i].normalized, h.Half[j].normalized)));
                    }
                }
            }

            h.Skew = skew;
            return h;
        }

        /// <param name="axisX">World vector of one local unit along x (TransformVector), m.</param>
        /// <param name="direction">CapsuleCollider.direction: 0 = x, 1 = y, 2 = z.</param>
        public static Hitbox Capsule(BodyFrame f, Vector3 centerWorld,
            Vector3 axisX, Vector3 axisY, Vector3 axisZ,
            float radius, float height, int direction)
        {
            var axes = new[] { axisX, axisY, axisZ };
            var dir = Mathf.Clamp(direction, 0, 2);
            var cross = 0f;
            for (var i = 0; i < 3; i++)
            {
                if (i != dir)
                {
                    cross = Mathf.Max(cross, axes[i].magnitude);
                }
            }

            var h = new Hitbox { Shape = HitboxShape.Capsule, Center = f.Point(centerWorld) };
            var axisBody = f.Vector(axes[dir]);
            var rMm = Mathf.Abs(radius) * cross * BodyFrame.MmPerM;
            var halfHeightMm = axisBody.magnitude * Mathf.Abs(height) * 0.5f;
            var halfCyl = Mathf.Max(0f, halfHeightMm - rMm);
            var u = axisBody.sqrMagnitude > 0f ? axisBody.normalized : Vector3.up;

            h.Radius = rMm;
            h.SegA = h.Center - u * halfCyl;
            h.SegB = h.Center + u * halfCyl;
            if (halfCyl <= 0f)
            {
                h.Shape = HitboxShape.Sphere; // PhysX: height ≤ diameter is a sphere
            }

            return h;
        }

        public static Hitbox Sphere(BodyFrame f, Vector3 centerWorld,
            Vector3 axisX, Vector3 axisY, Vector3 axisZ, float radius)
        {
            var scale = Mathf.Max(axisX.magnitude, Mathf.Max(axisY.magnitude, axisZ.magnitude));
            var h = new Hitbox { Shape = HitboxShape.Sphere, Center = f.Point(centerWorld) };
            h.Radius = Mathf.Abs(radius) * scale * BodyFrame.MmPerM;
            h.SegA = h.SegB = h.Center;
            return h;
        }

        /// <summary>
        /// Signed surface separation, mm: &gt; 0 gap, &lt; 0 overlap depth.
        /// <paramref name="towardB"/> is the unit direction from A to B — along it B lies
        /// beyond A, and along it A would have to move back to clear B.
        /// </summary>
        public static float Separation(Hitbox a, Hitbox b, out Vector3 towardB)
        {
            var core = CoreDistance(a, b, out var pa, out var pb);
            if (core > CoreTouchMm)
            {
                towardB = (pb - pa) / core;
                return core - a.Radius - b.Radius;
            }

            var depth = CoreDepth(a, b, out towardB);
            return -(Mathf.Max(depth, 0f) + a.Radius + b.Radius);
        }

        /// <summary>Distance between the cores by alternating projection (exact for convex sets).</summary>
        private static float CoreDistance(Hitbox a, Hitbox b, out Vector3 pa, out Vector3 pb)
        {
            pa = a.CoreClosest(b.Center);
            pb = b.CoreClosest(pa);
            for (var i = 0; i < ProjectionMaxIter; i++)
            {
                var na = a.CoreClosest(pb);
                var nb = b.CoreClosest(na);
                var moved = (na - pa).magnitude + (nb - pb).magnitude;
                pa = na;
                pb = nb;
                if (moved < ProjectionStepMm)
                {
                    break;
                }
            }

            return (pb - pa).magnitude;
        }

        /// <summary>
        /// Penetration of two intersecting cores: the minimum over the separating-axis
        /// candidates of h_A(u) + h_B(−u), the support of the Minkowski difference. Any
        /// direction gives an upper bound, so extra candidates are harmless; the face
        /// normals and edge crosses make it exact for boxes, segments and points.
        /// </summary>
        private static float CoreDepth(Hitbox a, Hitbox b, out Vector3 towardB)
        {
            var cand = new List<Vector3> { Vector3.right, Vector3.up, Vector3.forward };
            var axA = a.CoreAxes().ToList();
            var axB = b.CoreAxes().ToList();
            cand.AddRange(axA);
            cand.AddRange(axB);
            foreach (var x in axA)
            {
                foreach (var y in axB)
                {
                    var c = Vector3.Cross(x, y);
                    if (c.sqrMagnitude > 1e-8f)
                    {
                        cand.Add(c.normalized);
                    }
                }

                // a segment through a point or a sphere: any perpendicular will do
                var p = Vector3.Cross(x, Mathf.Abs(x.x) < 0.9f ? Vector3.right : Vector3.up);
                cand.Add(p.normalized);
            }

            foreach (var y in axB)
            {
                var p = Vector3.Cross(y, Mathf.Abs(y.x) < 0.9f ? Vector3.right : Vector3.up);
                cand.Add(p.normalized);
            }

            var best = float.MaxValue;
            towardB = Vector3.right;
            foreach (var n in cand)
            {
                for (var s = -1; s <= 1; s += 2)
                {
                    var u = n * s;
                    var v = a.CoreSupport(u) + b.CoreSupport(-u);
                    if (v < best)
                    {
                        best = v;
                        towardB = u;
                    }
                }
            }

            return best;
        }

        /// <summary>
        /// A plate is named by its plate type (SpineTop@Plate_Granit_SAPI_back), never by
        /// a side: the flesh SpineTop and the back plate share a type and would otherwise
        /// read as a left and a right one. Duplicate flesh names (the two Ears) get a
        /// side, or a number when both sit on one side.
        /// </summary>
        public static void AssignLabels(IList<Hitbox> boxes)
        {
            foreach (var p in boxes.Where(h => h.Plate != null))
            {
                p.Label = p.Name + "@" + p.Plate;
            }

            foreach (var g in boxes.Where(h => h.Plate == null).GroupBy(h => h.Name))
            {
                var list = g.ToList();
                if (list.Count == 1)
                {
                    list[0].Label = list[0].Name;
                    continue;
                }

                var sided = list.Count == 2 && list[0].Center.x * list[1].Center.x < 0f;
                var n = 1;
                foreach (var h in list.OrderBy(h => h.Center.x))
                {
                    h.Label = sided
                        ? h.Name + (h.Center.x < 0f ? "(L)" : "(R)")
                        : h.Name + "#" + n++;
                }
            }
        }

        /// <summary>
        /// The layout as text: each hitbox top to bottom with its real dimensions,
        /// centre, span along the body axes, orientation, and then everything it overlaps
        /// plus its nearest neighbours by surface gap.
        /// </summary>
        public static List<string> Describe(IList<Hitbox> boxes)
        {
            AssignLabels(boxes);
            var ordered = boxes.OrderByDescending(h => h.Center.y).ToList();
            var lines = new List<string> { PoseSummary(boxes) };
            var overlaps = 0;

            foreach (var h in ordered)
            {
                var plate = h.Plate != null ? " PLATE" : "";
                lines.Add($"{h.Label} [{h.Part}]{plate} {Dimensions(h)}, {F(h.VolumeMl / 1000f, "0.000")} l" +
                          $"  class={h.Class} bone={h.Bone}{h.Flags}");
                lines.Add($"    centre {V(h.Center)} mm; span " +
                          $"X {Span(h, Vector3.right, h.Center.x)}  " +
                          $"Y {Span(h, Vector3.up, h.Center.y)}  " +
                          $"Z {Span(h, Vector3.forward, h.Center.z)}");
                lines.Add("    " + Orientation(h));
                foreach (var n in h.Notes)
                {
                    lines.Add("    " + n);
                }

                if (!h.Active)
                {
                    lines.Add("    inactive: left out of overlaps and gaps");
                    continue;
                }

                var rel = new List<(Hitbox o, float s, Vector3 d)>();
                foreach (var o in ordered)
                {
                    if (!ReferenceEquals(o, h) && o.Active)
                    {
                        var s = Separation(h, o, out var d);
                        rel.Add((o, s, d));
                    }
                }

                var over = rel.Where(r => r.s < 0f).OrderBy(r => r.s).ToList();
                overlaps += over.Count;
                var near = rel.Where(r => r.s >= 0f).OrderBy(r => r.s).Take(NearestShown).ToList();
                lines.Add("    overlaps: " + (over.Count == 0
                    ? "none"
                    : string.Join("; ", over.Select(r =>
                        $"{r.o.Label} by {F(-r.s, "0.0")} mm, lies {Dir(r.d)}"))));
                lines.Add("    nearest: " + (near.Count == 0
                    ? "none"
                    : string.Join("; ", near.Select(r =>
                        $"{r.o.Label} gap {F(r.s, "0.0")} mm, lies {Dir(r.d)}"))));
            }

            lines.Add($"pairs overlapping: {overlaps / 2}; flesh volume by part (overlaps counted in each box): " +
                      string.Join(", ", ordered.Where(h => h.Active && h.Plate == null).GroupBy(h => h.Part)
                          .Select(g => $"{g.Key} {F(g.Sum(h => h.VolumeMl) / 1000f, "0.00")} l")));
            return lines;
        }

        /// <summary>Upper arms within this of horizontal (and pointing sideways) read as a T-pose.</summary>
        private const float TPoseArmDeg = 20f;

        /// <summary>The share of an upper arm's axis along X that counts as "sideways".</summary>
        private const float TPoseLateral = 0.9f;

        /// <summary>Thighs within this of vertical read as straight legs.</summary>
        private const float StraightLegDeg = 15f;

        /// <summary>
        /// One line that says which pose the rig is in, so dumps taken at different
        /// moments can be compared at a glance: each limb capsule's angle (arms against
        /// the horizontal, legs against the vertical, plus how much of the arm points
        /// sideways), the flesh chest box's tilt off vertical and twist off the
        /// character's facing, and a verdict. A T-pose is arms out flat and legs straight.
        /// </summary>
        public static string PoseSummary(IList<Hitbox> boxes)
        {
            Hitbox Flesh(string name) =>
                boxes.FirstOrDefault(h => h.Name == name && h.Plate == null && h.Active);

            string Arm(string name, out bool flat)
            {
                flat = false;
                var h = Flesh(name);
                if (h == null || (h.SegB - h.SegA).sqrMagnitude <= 0f)
                {
                    return $"{name} -";
                }

                var u = (h.SegB - h.SegA).normalized;
                var deg = Mathf.Asin(Mathf.Clamp01(Mathf.Abs(u.y))) * Mathf.Rad2Deg;
                var lat = Mathf.Abs(u.x);
                flat = deg < TPoseArmDeg && lat > TPoseLateral;
                return $"{name} {F(deg, "0")}° off horizontal, lateral {F(lat, "0.00")}";
            }

            string Leg(string name, out bool straight)
            {
                straight = false;
                var h = Flesh(name);
                if (h == null || (h.SegB - h.SegA).sqrMagnitude <= 0f)
                {
                    return $"{name} -";
                }

                var u = (h.SegB - h.SegA).normalized;
                var deg = Mathf.Acos(Mathf.Clamp01(Mathf.Abs(u.y))) * Mathf.Rad2Deg;
                straight = deg < StraightLegDeg;
                return $"{name} {F(deg, "0")}° off vertical";
            }

            var parts = new List<string>
            {
                Arm("LeftUpperArm", out var la),
                Arm("RightUpperArm", out var ra),
                Arm("LeftForearm", out _),
                Arm("RightForearm", out _),
                Leg("LeftThigh", out var lt),
                Leg("RightThigh", out var rt),
                Leg("LeftCalf", out _),
                Leg("RightCalf", out _),
            };

            var chest = Flesh("RibcageUp");
            if (chest != null && chest.Shape == HitboxShape.Box)
            {
                var up = chest.Half.OrderByDescending(v => Mathf.Abs(v.normalized.y)).First().normalized;
                var side = chest.Half.OrderByDescending(v => Mathf.Abs(v.normalized.x)).First().normalized;
                var tilt = Mathf.Acos(Mathf.Clamp01(Mathf.Abs(up.y))) * Mathf.Rad2Deg;
                var twist = Mathf.Atan2(side.z, side.x) * Mathf.Rad2Deg;
                if (twist > 90f)
                {
                    twist -= 180f;
                }
                else if (twist < -90f)
                {
                    twist += 180f;
                }

                parts.Add($"chest tilt {F(tilt, "0")}° twist {F(twist, "+0;-0")}°");
            }

            var verdict = la && ra && lt && rt ? "T-POSE-LIKE"
                : la || ra ? "one arm out"
                : "posed";
            return $"pose: {verdict} | " + string.Join(" | ", parts);
        }

        internal static string Dimensions(Hitbox h)
        {
            switch (h.Shape)
            {
                case HitboxShape.Box:
                    var skew = h.Skew > 1e-3f ? $" (skewed, max cos {F(h.Skew, "0.000")})" : "";
                    return $"box {F(2f * h.Half[0].magnitude, "0")} x {F(2f * h.Half[1].magnitude, "0")} x " +
                           $"{F(2f * h.Half[2].magnitude, "0")} mm (local x/y/z){skew}";
                case HitboxShape.Capsule:
                    var cyl = (h.SegB - h.SegA).magnitude;
                    return $"capsule r {F(h.Radius, "0")}, length {F(cyl + 2f * h.Radius, "0")} mm " +
                           $"(cylinder {F(cyl, "0")})";
                default:
                    return $"sphere r {F(h.Radius, "0")} mm";
            }
        }

        internal static string Orientation(Hitbox h)
        {
            switch (h.Shape)
            {
                case HitboxShape.Box:
                    var names = new[] { "x", "y", "z" };
                    return "axes " + string.Join(" | ", Enumerable.Range(0, 3).Select(i =>
                        $"{names[i]} {F(2f * h.Half[i].magnitude, "0")} {Axis(h.Half[i])}"));
                case HitboxShape.Capsule:
                    return $"axis {Axis(h.SegB - h.SegA)}; core ends {V(h.SegA)} .. {V(h.SegB)} mm";
                default:
                    return "orientation: none (sphere)";
            }
        }

        /// <summary>"-Y 3.2° (+0.05,-1.00,+0.02)": nearest body axis, angle off it, unit vector.</summary>
        internal static string Axis(Vector3 v)
        {
            if (v.sqrMagnitude <= 0f)
            {
                return "-";
            }

            var u = v.normalized;
            var ax = Mathf.Abs(u.x);
            var ay = Mathf.Abs(u.y);
            var az = Mathf.Abs(u.z);
            string name;
            float c;
            if (ax >= ay && ax >= az)
            {
                name = u.x >= 0f ? "+X" : "-X";
                c = ax;
            }
            else if (ay >= az)
            {
                name = u.y >= 0f ? "+Y" : "-Y";
                c = ay;
            }
            else
            {
                name = u.z >= 0f ? "+Z" : "-Z";
                c = az;
            }

            var deg = Mathf.Acos(Mathf.Clamp01(c)) * Mathf.Rad2Deg;
            return $"-> {name} {F(deg, "0.0")}° ({F(u.x, "+0.00;-0.00")},{F(u.y, "+0.00;-0.00")},{F(u.z, "+0.00;-0.00")})";
        }

        private static string Dir(Vector3 d)
        {
            return "toward " + Axis(d).Substring(3);
        }

        private static string Span(Hitbox h, Vector3 u, float c)
        {
            var e = h.Extent(u);
            return $"{F(c - e, "+0;-0")}..{F(c + e, "+0;-0")}";
        }

        private static string V(Vector3 v)
        {
            return $"({F(v.x, "+0;-0")},{F(v.y, "+0;-0")},{F(v.z, "+0;-0")})";
        }

        private static string F(float x, string fmt)
        {
            return x.ToString(fmt, CultureInfo.InvariantCulture);
        }
    }
}
