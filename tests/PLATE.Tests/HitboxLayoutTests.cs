using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using PLATE.Client.Overlay;
using UnityEngine;
using Xunit;

namespace PLATE.Tests
{
    /// <summary>
    /// The hitbox layout log: real shapes, not bounding boxes, and signed separations
    /// between them. Every expected number is worked out by hand from the geometry, so
    /// a test failing means the arithmetic is wrong, not that a constant moved.
    ///
    /// Pure arithmetic: Vector3 and Mathf only, no game.
    /// </summary>
    public class HitboxLayoutTests
    {
        private static readonly Vector3 X = new Vector3(1f, 0f, 0f);
        private static readonly Vector3 Y = new Vector3(0f, 1f, 0f);
        private static readonly Vector3 Z = new Vector3(0f, 0f, 1f);
        private static readonly BodyFrame World = new BodyFrame(Vector3.zero, X, Y, Z);

        private const float Tol = 0.05f; // mm

        private static Hitbox Cube(Vector3 centreM, float sideM)
        {
            return HitboxLayout.Box(World, centreM, X, Y, Z, new Vector3(sideM, sideM, sideM));
        }

        private static Hitbox Ball(Vector3 centreM, float rM)
        {
            return HitboxLayout.Sphere(World, centreM, X, Y, Z, rM);
        }

        private static Hitbox Capsule(Vector3 centreM, float rM, float hM, int dir)
        {
            return HitboxLayout.Capsule(World, centreM, X, Y, Z, rM, hM, dir);
        }

        private static void Near(float expected, float actual)
        {
            Assert.InRange(actual, expected - Tol, expected + Tol);
        }

        private static void Along(Vector3 expected, Vector3 actual)
        {
            Assert.True(Vector3.Dot(expected.normalized, actual) > 0.999f,
                $"direction {actual} is not {expected}");
        }

        [Fact]
        public void Two_spheres_are_centre_distance_minus_both_radii()
        {
            var a = Ball(Vector3.zero, 0.1f);
            Near(250f, HitboxLayout.Separation(a, Ball(new Vector3(0.5f, 0f, 0f), 0.15f), out var d));
            Along(X, d);
            Near(-50f, HitboxLayout.Separation(a, Ball(new Vector3(0.2f, 0f, 0f), 0.15f), out d));
            Along(X, d);
        }

        [Fact]
        public void Two_boxes_face_to_face_give_the_gap_or_the_shallowest_overlap()
        {
            var a = Cube(Vector3.zero, 0.2f);
            Near(100f, HitboxLayout.Separation(a, Cube(new Vector3(0.3f, 0.05f, 0f), 0.2f), out var d));
            Along(X, d);

            // overlap 50 mm in x, 150 in y, 200 in z: the shallowest axis wins
            Near(-50f, HitboxLayout.Separation(a, Cube(new Vector3(0.15f, 0.05f, 0f), 0.2f), out d));
            Along(X, d);
        }

        [Fact]
        public void Boxes_meeting_corner_to_corner_are_measured_corner_to_corner()
        {
            var a = Cube(Vector3.zero, 0.2f);
            var s = HitboxLayout.Separation(a, Cube(new Vector3(0.3f, 0.3f, 0f), 0.2f), out var d);
            Near(100f * Mathf.Sqrt(2f), s);
            Along(new Vector3(1f, 1f, 0f), d);
        }

        [Fact]
        public void A_turned_box_is_measured_by_its_shape_not_its_bounding_box()
        {
            var c = Mathf.Cos(Mathf.PI / 4f);
            var turned = HitboxLayout.Box(World, Vector3.zero,
                new Vector3(c, 0f, -c), Y, new Vector3(c, 0f, c), new Vector3(0.2f, 0.2f, 0.2f));

            // the vertical edge reaches x = 100·√2
            Near(100f * Mathf.Sqrt(2f), turned.Extent(X));
            Near(100f, turned.Extent(Y));
            Near(8000f, turned.VolumeMl); // 200 mm cube = 8 l whichever way it faces

            var s = HitboxLayout.Separation(turned, Ball(new Vector3(0.3f, 0f, 0f), 0.05f), out _);
            Near(300f - 100f * Mathf.Sqrt(2f) - 50f, s);
        }

        [Fact]
        public void Parallel_capsules_are_axis_distance_minus_radii()
        {
            var a = Capsule(Vector3.zero, 0.05f, 0.4f, 1);
            Near(100f, HitboxLayout.Separation(a, Capsule(new Vector3(0.2f, 0f, 0f), 0.05f, 0.4f, 1), out var d));
            Along(X, d);
        }

        [Fact]
        public void Crossing_capsules_overlap_by_both_radii_across_their_plane()
        {
            var vertical = Capsule(Vector3.zero, 0.05f, 0.4f, 1);
            var horizontal = Capsule(new Vector3(0f, 0.05f, 0f), 0.05f, 0.4f, 0);
            var s = HitboxLayout.Separation(vertical, horizontal, out var d);
            Near(-100f, s);
            Assert.True(Mathf.Abs(d.z) > 0.999f, $"crossing capsules separate along z, got {d}");
        }

        [Fact]
        public void A_capsule_through_a_box_overlaps_by_the_core_depth_plus_its_radius()
        {
            // core segment x = 80 mm, y -50..+300 mm, through a 200 mm cube at the origin:
            // the cheapest way out is 20 mm along +x, plus the 10 mm radius
            var cap = Capsule(new Vector3(0.08f, 0.125f, 0f), 0.01f, 0.37f, 1);
            var box = Cube(Vector3.zero, 0.2f);
            var s = HitboxLayout.Separation(cap, box, out var d);
            Near(-30f, s);
            Along(-X, d); // the box lies toward -x of the capsule
        }

        [Fact]
        public void Separation_is_symmetric_and_points_the_other_way_back()
        {
            var a = Capsule(new Vector3(0.02f, 0.1f, 0.03f), 0.04f, 0.3f, 2);
            var b = Cube(new Vector3(0.15f, 0.12f, -0.05f), 0.12f);
            var ab = HitboxLayout.Separation(a, b, out var dab);
            var ba = HitboxLayout.Separation(b, a, out var dba);
            Near(ab, ba);
            Assert.True(Vector3.Dot(dab, dba) < -0.99f);
        }

        [Fact]
        public void A_capsule_scales_its_radius_by_the_wider_cross_axis_like_PhysX()
        {
            var cap = HitboxLayout.Capsule(World, Vector3.zero,
                new Vector3(2f, 0f, 0f), Y, new Vector3(0f, 0f, 3f), 0.01f, 0.1f, 1);
            Assert.Equal(HitboxShape.Capsule, cap.Shape);
            Near(30f, cap.Radius);
            Near(-20f, cap.SegA.y);
            Near(20f, cap.SegB.y);
            Near(50f, cap.Extent(Y)); // half the scaled height: 20 of cylinder + 30 of cap
            Near(30f, cap.Extent(X));
        }

        [Fact]
        public void A_capsule_no_longer_than_its_diameter_is_a_sphere()
        {
            var cap = HitboxLayout.Capsule(World, Vector3.zero,
                new Vector3(2f, 0f, 0f), Y, new Vector3(0f, 0f, 3f), 0.01f, 0.05f, 1);
            Assert.Equal(HitboxShape.Sphere, cap.Shape);
            Assert.Equal(cap.SegA, cap.SegB);
            Near(30f, cap.Radius);
        }

        [Fact]
        public void The_body_frame_is_the_characters_own_right_up_forward()
        {
            // facing world -x, standing at (10, 0, 5): their right is world +z
            var f = new BodyFrame(new Vector3(10f, 0f, 5f), Z, Y, -X);
            var p = f.Point(new Vector3(10f, 1.5f, 5.2f));
            Near(200f, p.x);
            Near(1500f, p.y);
            Near(0f, p.z);
        }

        [Fact]
        public void A_frame_read_off_the_skeleton_stands_the_body_up_whatever_the_mesh_axes()
        {
            // the raid's bind space: the body lay along -Z (head at Z -1.69 m, pelvis at
            // -1.07), hips either side on X, and "forward" was +Y
            var pelvis = new Vector3(0f, 0.025f, -1.065f);
            var head = new Vector3(0f, 0.028f, -1.688f);
            var lHip = new Vector3(-0.128f, 0.021f, -0.738f);
            var rHip = new Vector3(0.128f, 0.021f, -0.738f);
            Assert.True(BodyFrame.FromLandmarks(pelvis, head, lHip, rHip, out var f));

            Along(-Z, f.Up);
            Along(X, f.Right);
            var headMm = f.Point(head);
            Near(0f, headMm.x);
            Near(623f, headMm.y);

            // forward = right × up (left-handed, as Unity's X × Y = Z): for X right and
            // -Z up that is +Y in mesh space — the way the bind pose's forearms pointed
            Along(Y, f.Forward);
        }

        [Fact]
        public void The_floor_is_the_lowest_point_of_any_active_hitbox_and_moves_the_origin()
        {
            var a = Ball(new Vector3(0f, 0.5f, 0f), 0.1f);
            var b = Ball(new Vector3(0f, 1.0f, 0f), 0.1f);
            var inactive = Ball(new Vector3(0f, -2f, 0f), 0.1f);
            inactive.Active = false;
            var boxes = new List<Hitbox> { a, b, inactive };
            Near(400f, HitboxLayout.FloorMm(boxes));

            var shifted = World.WithFloorAt(400f);
            Near(100f, shifted.Point(new Vector3(0f, 0.5f, 0f)).y);
        }

        [Fact]
        public void Degenerate_landmarks_give_no_frame()
        {
            var p = Vector3.zero;
            Assert.False(BodyFrame.FromLandmarks(p, p, -X, X, out _)); // no height
            Assert.False(BodyFrame.FromLandmarks(p, Y, Y, 2f * Y, out _)); // hips along up
        }

        [Fact]
        public void A_pair_on_both_sides_gets_left_and_right_labels()
        {
            var l = Ball(new Vector3(-0.08f, 1.6f, 0f), 0.03f);
            var r = Ball(new Vector3(0.08f, 1.6f, 0f), 0.03f);
            l.Name = r.Name = "Ears";
            HitboxLayout.AssignLabels(new List<Hitbox> { r, l });
            Assert.Equal("Ears(L)", l.Label);
            Assert.Equal("Ears(R)", r.Label);
        }

        [Fact]
        public void A_plate_is_named_by_its_plate_type_not_given_a_side()
        {
            // the raid case: the flesh SpineTop on the spine and the SAPI back plate
            // behind it, on opposite sides of x = 0 — once read as "SpineTop(L)/(R)"
            var flesh = Cube(new Vector3(0.009f, 1.39f, -0.005f), 0.2f);
            var plate = Cube(new Vector3(-0.021f, 1.27f, -0.05f), 0.2f);
            flesh.Name = plate.Name = "SpineTop";
            plate.Plate = "Plate_Granit_SAPI_back";
            HitboxLayout.AssignLabels(new List<Hitbox> { flesh, plate });
            Assert.Equal("SpineTop", flesh.Label);
            Assert.Equal("SpineTop@Plate_Granit_SAPI_back", plate.Label);
        }

        [Fact]
        public void An_inactive_collider_is_described_but_kept_out_of_the_relations()
        {
            var a = Cube(Vector3.zero, 0.2f);
            var b = Cube(new Vector3(0.1f, 0f, 0f), 0.2f);
            var empty = Cube(new Vector3(0.05f, 0f, 0f), 0.2f);
            a.Name = "A";
            b.Name = "B";
            empty.Name = "Slot";
            empty.Active = false;
            foreach (var h in new[] { a, b, empty })
            {
                h.Part = "Chest";
                h.Bone = "bone";
            }

            var text = string.Join("\n", HitboxLayout.Describe(new List<Hitbox> { a, b, empty }));
            Assert.Contains("inactive: left out of overlaps and gaps", text);
            Assert.DoesNotContain("Slot by", text);
            Assert.Contains("pairs overlapping: 1", text);
        }

        private static List<Hitbox> Limbs(Vector3 armAxis, Vector3 legAxis)
        {
            Hitbox Limb(string name, Vector3 centre, Vector3 axis)
            {
                var h = Capsule(centre, 0.05f, 0.3f, 1);
                var half = axis.normalized * 100f; // mm, any length will do for an angle
                h.SegA = h.Center - half;
                h.SegB = h.Center + half;
                h.Name = name;
                return h;
            }

            return new List<Hitbox>
            {
                Limb("LeftUpperArm", new Vector3(-0.3f, 1.4f, 0f), armAxis),
                Limb("RightUpperArm", new Vector3(0.3f, 1.4f, 0f), armAxis),
                Limb("LeftThigh", new Vector3(-0.1f, 0.7f, 0f), legAxis),
                Limb("RightThigh", new Vector3(0.1f, 0.7f, 0f), legAxis),
            };
        }

        [Fact]
        public void Arms_out_flat_and_straight_legs_read_as_a_T_pose()
        {
            Assert.StartsWith("pose: T-POSE-LIKE", HitboxLayout.PoseSummary(Limbs(X, Y)));
        }

        [Fact]
        public void Arms_down_are_not_a_T_pose()
        {
            var s = HitboxLayout.PoseSummary(Limbs(new Vector3(0.2f, -1f, 0.1f), Y));
            Assert.StartsWith("pose: posed", s);
            Assert.Contains("LeftUpperArm 77° off horizontal", s);
        }

        [Fact]
        public void An_arm_pointing_forward_is_flat_but_not_out()
        {
            // horizontal, but along the facing: a rifle hold, not a T
            var s = HitboxLayout.PoseSummary(Limbs(Z, Y));
            Assert.StartsWith("pose: posed", s);
            Assert.Contains("lateral 0.00", s);
        }

        [Fact]
        public void The_text_is_culture_invariant_and_names_overlaps_and_gaps()
        {
            var old = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("ru-RU");
                var a = Cube(new Vector3(0f, 1.2f, 0f), 0.2f);
                var b = Cube(new Vector3(0.15f, 1.25f, 0f), 0.2f);
                var c = Ball(new Vector3(0f, 1.6f, 0f), 0.07f);
                a.Name = "RibcageUp";
                b.Name = "RightSideChestDown";
                c.Name = "HeadCommon";
                foreach (var h in new[] { a, b, c })
                {
                    h.Part = "Chest";
                    h.Bone = "bone";
                }

                var lines = HitboxLayout.Describe(new List<Hitbox> { a, b, c });
                var text = string.Join("\n", lines);
                Assert.DoesNotMatch(new Regex(@"\d,\d"), text);
                Assert.StartsWith("pose:", lines[0]);
                Assert.StartsWith("HeadCommon", lines[1]); // top to bottom
                Assert.Contains("RightSideChestDown by 50.0 mm, lies toward +X 0.0°", text);
                Assert.Contains("gap", text);
                Assert.Contains("pairs overlapping: 1", text);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = old;
            }
        }
    }
}
