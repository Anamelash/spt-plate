using PLATE.Client.Ballistics;
using UnityEngine;
using Xunit;

namespace PLATE.Tests
{
    /// <summary>
    /// The impact spot is geometry and nothing else, so every expectation here is worked
    /// out by hand on a plate box of 386 x 93 x 310 mm (the SAPI chest collider), thin
    /// along y.
    /// </summary>
    public class BabtImpactSpotTests
    {
        private static readonly Vector3 Half = new Vector3(0.193f, 0.0465f, 0.155f);

        [Fact]
        public void The_plate_normal_is_its_thin_axis()
        {
            Assert.Equal(1, BabtImpactSpot.ThinnestAxis(Half));
            Assert.Equal(2, BabtImpactSpot.ThinnestAxis(new Vector3(0.2f, 0.2f, 0.01f)));
            Assert.Equal(0, BabtImpactSpot.ThinnestAxis(new Vector3(0.01f, 0.2f, 0.2f)));
        }

        [Fact]
        public void A_centre_hit_excites_the_whole_mode_and_an_edge_hit_none_of_it()
        {
            var centre = BabtImpactSpot.Resolve(new Vector3(0f, 0.03f, 0f), Half);
            Assert.Equal(1f, centre.Phi, 5);
            Assert.Equal(1, centre.NormalAxis);

            var edge = BabtImpactSpot.Resolve(new Vector3(0.193f, 0f, 0f), Half);
            Assert.Equal(0f, edge.Phi, 5);

            var corner = BabtImpactSpot.Resolve(new Vector3(0.193f, 0f, 0.155f), Half);
            Assert.Equal(0f, corner.Phi, 5);
        }

        /// <summary>Half way out along one axis the shape is cos(π/4); along both it is cos²(π/4) = 1/2.</summary>
        [Fact]
        public void The_shape_is_the_product_of_two_half_cosines()
        {
            var oneAxis = BabtImpactSpot.Resolve(new Vector3(0.0965f, 0f, 0f), Half);
            Assert.Equal(0.5f, oneAxis.U, 3);
            Assert.Equal(Mathf.Cos(Mathf.PI / 4f), oneAxis.Phi, 4);

            var both = BabtImpactSpot.Resolve(new Vector3(0.0965f, 0f, 0.0775f), Half);
            Assert.Equal(0.5f, both.Phi, 4);
        }

        [Fact]
        public void A_point_resolved_past_the_box_is_clamped_onto_its_edge()
        {
            var outside = BabtImpactSpot.Resolve(new Vector3(0.25f, 0f, -0.4f), Half);
            Assert.Equal(1f, outside.U, 5);
            Assert.Equal(-1f, outside.V, 5);
            Assert.Equal(0f, outside.Phi, 5);
        }

        /// <summary>2.5 calibres of 7.85 mm is 19.6 mm; 7 mm of pad at 45° adds 7 mm.</summary>
        [Fact]
        public void The_footprint_grows_from_the_bulge_through_the_pad()
        {
            var bare = BabtImpactSpot.FootprintRadiusM(7.85f, 2.5f, 0f, 45f);
            var padded = BabtImpactSpot.FootprintRadiusM(7.85f, 2.5f, 7f, 45f);
            Assert.Equal(0.019625f, bare, 6);
            Assert.Equal(0.026625f, padded, 5);
            Assert.True(BabtImpactSpot.FootprintRadiusM(7.85f, 2.5f, 7f, 60f) > padded);
        }

        [Fact]
        public void The_five_samples_sit_at_the_centre_and_on_the_rim()
        {
            BabtImpactSpot.PlaneBasis(Vector3.forward, out var right, out var up);
            Assert.Equal(0f, Vector3.Dot(right, Vector3.forward), 5);
            Assert.Equal(0f, Vector3.Dot(up, Vector3.forward), 5);
            Assert.Equal(0f, Vector3.Dot(right, up), 5);

            var points = new Vector3[BabtImpactSpot.SampleCount];
            var centre = new Vector3(1f, 2f, 3f);
            Assert.Equal(5, BabtImpactSpot.SamplePoints(centre, right, up, 0.03f, points));
            Assert.Equal(centre, points[0]);
            for (var i = 1; i < points.Length; i++)
            {
                Assert.Equal(0.03f, (points[i] - centre).magnitude, 5);
                Assert.Equal(0f, Vector3.Dot(points[i] - centre, Vector3.forward), 5);
            }

            Assert.Equal(0, BabtImpactSpot.SamplePoints(centre, right, up, 0.03f, new Vector3[2]));
        }

        [Fact]
        public void Coupling_is_the_share_of_samples_with_body_behind_them()
        {
            Assert.Equal(1f, BabtImpactSpot.Coupling(5, 5), 5);
            Assert.Equal(0.6f, BabtImpactSpot.Coupling(3, 5), 5);
            Assert.Equal(0f, BabtImpactSpot.Coupling(0, 5), 5);
            Assert.Equal(0f, BabtImpactSpot.Coupling(3, 0), 5);
        }
    }
}
