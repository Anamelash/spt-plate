using UnityEngine;

namespace PLATE.Client.Ballistics
{
    /// <summary>
    /// Where on the plate the round struck, and what that means for the panel's response
    /// and for the body behind it. Pure geometry: nothing here touches the game, the
    /// patch layer casts the rays and reads the collider.
    ///
    /// The transferred BABT reduction keeps one flexural mode, the simply-supported
    /// `sin(πx/a)·sin(πy/b)`, and excites it with a modal factor `phi` that until now was
    /// one — a centre hit, every time. The value of that shape at the actual hit is the
    /// factor: a hit on the plate's edge barely excites the bulge and sends its impulse
    /// into translating the whole plate (which the carrier straps take, not the body).
    ///
    /// The body is not behind every point of a plate. The lower edge of a back plate
    /// hangs below the pelvis, a side plate reaches past the flank; the bulge there pushes
    /// air. What is behind the spot is found by rays along the plate's inward normal — the
    /// direction the bulge moves in, not the projectile's — at the centre of the bulge
    /// footprint and at four points on its rim, and the share of them that meet flesh is
    /// the coupling of the footprint to the body.
    /// </summary>
    internal static class BabtImpactSpot
    {
        /// <summary>Rays per footprint: the centre and four on the rim.</summary>
        public const int SampleCount = 5;

        internal struct Spot
        {
            /// <summary>In-plane position across the plate, -1..1 along each in-plane axis.</summary>
            public float U;

            public float V;

            /// <summary>Value of the retained flexural shape at the hit, 0..1.</summary>
            public float Phi;

            /// <summary>The local axis the plate is thin along — its normal.</summary>
            public int NormalAxis;
        }

        /// <summary>The axis of the smallest half extent: a plate's normal is its thin direction.</summary>
        public static int ThinnestAxis(Vector3 halfExtents)
        {
            var axis = 0;
            if (halfExtents.y < halfExtents[axis])
            {
                axis = 1;
            }

            if (halfExtents.z < halfExtents[axis])
            {
                axis = 2;
            }

            return axis;
        }

        /// <summary>
        /// The modal factor at a hit given in the collider's own frame. The shape is
        /// `sin(π(u+1)/2)·sin(π(v+1)/2)` over the box's in-plane extents, which is
        /// `cos(πu/2)·cos(πv/2)` about the centre: one there, zero on an edge. Points
        /// outside the box (a surface hit resolved a hair past it) are clamped onto it.
        /// </summary>
        public static Spot Resolve(Vector3 local, Vector3 halfExtents)
        {
            var normal = ThinnestAxis(halfExtents);
            var i = normal == 0 ? 1 : 0;
            var j = normal == 2 ? 1 : 2;
            var u = halfExtents[i] > 0f ? Mathf.Clamp(local[i] / halfExtents[i], -1f, 1f) : 0f;
            var v = halfExtents[j] > 0f ? Mathf.Clamp(local[j] / halfExtents[j], -1f, 1f) : 0f;
            var phi = Mathf.Cos(0.5f * Mathf.PI * u) * Mathf.Cos(0.5f * Mathf.PI * v);
            return new Spot
            {
                U = u,
                V = v,
                Phi = Mathf.Clamp01(phi),
                NormalAxis = normal,
            };
        }

        /// <summary>
        /// Radius of the body-contact footprint, m: the bulge on the plate's rear, a few
        /// calibres wide, widened through everything between the plate and the body at the
        /// pad's spread angle.
        /// </summary>
        public static float FootprintRadiusM(float diameterMm, float bulgeCalibres,
            float stackMm, float spreadDeg)
        {
            var bulge = Mathf.Max(0f, diameterMm) * Mathf.Max(0f, bulgeCalibres);
            var spread = Mathf.Max(0f, stackMm) * Mathf.Tan(Mathf.Clamp(spreadDeg, 0f, 89f) *
                                                            Mathf.Deg2Rad);
            return (bulge + spread) / 1000f;
        }

        /// <summary>Two unit vectors in the plane normal to <paramref name="normal"/>.</summary>
        public static void PlaneBasis(Vector3 normal, out Vector3 right, out Vector3 up)
        {
            var n = normal.sqrMagnitude > 1e-12f ? normal.normalized : Vector3.forward;
            var helper = Mathf.Abs(Vector3.Dot(n, Vector3.up)) < 0.9f ? Vector3.up : Vector3.right;
            right = Vector3.Cross(helper, n).normalized;
            up = Vector3.Cross(n, right).normalized;
        }

        /// <summary>
        /// The footprint's sample points: its centre and four points on its rim. Fills
        /// <paramref name="into"/> (at least <see cref="SampleCount"/> long) and returns how
        /// many were written.
        /// </summary>
        public static int SamplePoints(Vector3 centre, Vector3 right, Vector3 up, float radiusM,
            Vector3[] into)
        {
            if (into == null || into.Length < SampleCount)
            {
                return 0;
            }

            into[0] = centre;
            into[1] = centre + right * radiusM;
            into[2] = centre - right * radiusM;
            into[3] = centre + up * radiusM;
            into[4] = centre - up * radiusM;
            return SampleCount;
        }

        /// <summary>The share of the footprint that has body behind it.</summary>
        public static float Coupling(int hits, int samples)
        {
            return samples <= 0 ? 0f : Mathf.Clamp01(hits / (float)samples);
        }
    }
}
