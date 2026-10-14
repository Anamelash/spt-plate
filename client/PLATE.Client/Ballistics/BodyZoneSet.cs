using System.Collections.Generic;
using System.Globalization;
using EFT;
using UnityEngine;

namespace PLATE.Client.Ballistics
{
    /// <summary>
    /// A share of a box along its three axes, the way anatomy is written down: width from
    /// the character's own left (0) to their right (1), height from the top of the box,
    /// depth from its front face. "w 0.27..0.59, h 0.35..0.80, d 0.10..0.60" is the heart
    /// in the chest box. This is also the config's spelling, so the table in
    /// docs/MODEL.md, "Hitbox anatomy", and a player's edit read the same.
    /// </summary>
    internal struct ZoneBox
    {
        public float W0, W1, H0, H1, D0, D1;

        public ZoneBox(float w0, float w1, float h0, float h1, float d0, float d1)
        {
            W0 = w0;
            W1 = w1;
            H0 = h0;
            H1 = h1;
            D0 = d0;
            D1 = d1;
        }

        /// <summary>Centre offset along the width (+ right) as a fraction of the box width.</summary>
        public float WidthOffset => 0.5f * (W0 + W1) - 0.5f;

        public float WidthShare => W1 - W0;

        /// <summary>Centre offset along the height (+ up) — measured from the top, so the sign turns.</summary>
        public float HeightOffset => 0.5f - 0.5f * (H0 + H1);

        public float HeightShare => H1 - H0;

        /// <summary>Centre offset along the depth (+ out of the chest) — measured from the front.</summary>
        public float DepthOffset => 0.5f - 0.5f * (D0 + D1);

        public float DepthShare => D1 - D0;

        public override string ToString()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "w {0:0.00}..{1:0.00}, h {2:0.00}..{3:0.00}, d {4:0.00}..{5:0.00}",
                W0, W1, H0, H1, D0, D1);
        }

        /// <summary>
        /// Reads the spelling <see cref="ToString"/> writes. All three axes, each
        /// 0 ≤ from &lt; to ≤ 1, in any order; anything else is refused — a zone with a
        /// typo in it must fall back to the default, not to a box of zero size.
        /// </summary>
        public static bool TryParse(string text, out ZoneBox box)
        {
            box = default;
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            bool w = false, h = false, d = false;
            foreach (var raw in text.Split(','))
            {
                var part = raw.Trim();
                if (part.Length < 2)
                {
                    return false;
                }

                var axis = char.ToLowerInvariant(part[0]);
                var range = part.Substring(1).Trim();
                var dots = range.IndexOf("..", System.StringComparison.Ordinal);
                if (dots <= 0 ||
                    !float.TryParse(range.Substring(0, dots).Trim(), NumberStyles.Float,
                        CultureInfo.InvariantCulture, out var from) ||
                    !float.TryParse(range.Substring(dots + 2).Trim(), NumberStyles.Float,
                        CultureInfo.InvariantCulture, out var to) ||
                    !(from >= 0f) || !(to <= 1f) || !(from < to))
                {
                    return false;
                }

                switch (axis)
                {
                    case 'w': box.W0 = from; box.W1 = to; w = true; break;
                    case 'h': box.H0 = from; box.H1 = to; h = true; break;
                    case 'd': box.D0 = from; box.D1 = to; d = true; break;
                    default: return false;
                }
            }

            return w && h && d;
        }
    }

    /// <summary>
    /// The organ zones of one body, built from its flesh colliders at the moment of a
    /// hit — see docs/MODEL.md, "Hitbox anatomy". Which collider carries which organ is
    /// fixed there; the fractions (how much of the skull is bone, where the heart sits in
    /// the chest box) are the config's, defaults from the same document.
    ///
    /// Plate colliders never contribute: an <c>ArmorPlateCollider</c> reuses a flesh
    /// collider type and a body part, and before this existed the zones were cut out of
    /// whichever box the bullet entered — a plate's included, which put the liver in a
    /// side plate and the heart in a box 386 mm tall. Built fresh per hit because the
    /// bones move; the collider list itself is the wound model's cached one.
    ///
    /// <see cref="Build"/> only measures the colliders; what each one is cut into is
    /// <see cref="BoxZones"/> and <see cref="FemoralCore"/>, pure arithmetic on a frame
    /// or a segment, so the anatomy is checkable without a game.
    /// </summary>
    internal static class BodyZoneSet
    {
        /// <summary>
        /// The shipped geometry of the box zones — docs/MODEL.md, "Hitbox anatomy",
        /// table of zones. One place: the config binds its defaults from here, and a
        /// value that does not parse falls back to here.
        /// </summary>
        internal static class Defaults
        {
            /// <summary>Middle mediastinum: 2nd costal cartilage to 5th intercostal space, two thirds left of the midline, behind the sternum.</summary>
            public static readonly ZoneBox Heart = new ZoneBox(0.27f, 0.59f, 0.35f, 0.80f, 0.10f, 0.60f);

            /// <summary>The left lobe, across the midline into the left abdomen box: its medial upper front.</summary>
            public static readonly ZoneBox LiverLeftLobe = new ZoneBox(0.65f, 1.00f, 0.00f, 0.50f, 0.00f, 0.60f);

            /// <summary>Left upper quadrant under ribs 9–11, posterolateral.</summary>
            public static readonly ZoneBox Spleen = new ZoneBox(0.00f, 0.45f, 0.00f, 0.40f, 0.45f, 1.00f);

            /// <summary>Descending thoracic aorta: left of the midline against the vertebral bodies.</summary>
            public static readonly ZoneBox AortaChest = new ZoneBox(0.43f, 0.51f, 0.30f, 1.00f, 0.72f, 0.88f);

            /// <summary>Abdominal aorta in the left abdomen box: its medial back.</summary>
            public static readonly ZoneBox AortaAbdomen = new ZoneBox(0.88f, 1.00f, 0.00f, 1.00f, 0.70f, 1.00f);

            /// <summary>Abdominal aorta in the pelvis box down to the bifurcation at L4.</summary>
            public static readonly ZoneBox AortaPelvis = new ZoneBox(0.43f, 0.51f, 0.00f, 0.50f, 0.70f, 0.85f);

            /// <summary>Common and external iliac arteries either side of the midline, lower front of the pelvis.</summary>
            public static readonly ZoneBox Iliac = new ZoneBox(0.42f, 0.58f, 0.50f, 1.00f, 0.00f, 0.50f);
        }

        /// <summary>Which share of each shape is the tissue that decides a wound.</summary>
        internal struct Fractions
        {
            /// <summary>Outer share of the skull colliders' radius that is bone and scalp.</summary>
            public float SkullShell;

            /// <summary>Outer share of the neck colliders' radius that is muscle and skin.</summary>
            public float NeckShell;

            /// <summary>Share of a back plate's width that is the spinal column, centred.</summary>
            public float SpineStrip;

            /// <summary>Share of the right abdomen box's height the liver takes, from the top.</summary>
            public float LiverHeightShare;

            public ZoneBox Heart;
            public ZoneBox LiverLeftLobe;
            public ZoneBox Spleen;
            public ZoneBox AortaChest;
            public ZoneBox AortaAbdomen;
            public ZoneBox AortaPelvis;
            public ZoneBox Iliac;

            /// <summary>How far off the thigh's axis the femoral artery runs at the hip, front-medially, in thigh radii.</summary>
            public float FemoralTopOffset;

            /// <summary>The same at the knee, back-medially.</summary>
            public float FemoralBottomOffset;

            /// <summary>Radius of the vessel with its sheath, mm.</summary>
            public float FemoralRadiusMm;
        }

        /// <summary>
        /// The zones of this body. <paramref name="body"/> is the character's root, which
        /// says where up and right are; <paramref name="colliders"/> is every
        /// BodyPartCollider on the rig, plates included — they are skipped here.
        /// </summary>
        public static List<OrganZones.Zone> Build(BodyPartCollider[] colliders, Transform body,
            in Fractions f)
        {
            var zones = new List<OrganZones.Zone>(16);
            if (colliders == null || body == null)
            {
                return zones;
            }

            foreach (var bpc in colliders)
            {
                if (bpc == null || bpc.Collider == null || bpc is ArmorPlateCollider)
                {
                    continue;
                }

                var part = bpc.BodyPartType;
                var type = bpc.BodyPartColliderType;
                switch (type)
                {
                    case EBodyPartColliderType.ParietalHead:
                        AddCore(zones, bpc, OrganZone.Brain, part, f.SkullShell,
                            "ParietalHead core");
                        break;

                    case EBodyPartColliderType.BackHead:
                        // two cores in one collider: the back of the brain, and the top of
                        // the cord inside it
                        AddCore(zones, bpc, OrganZone.Brain, part, f.SkullShell, "BackHead core");
                        AddCore(zones, bpc, OrganZone.Cord, part, f.NeckShell, "BackHead cord core");
                        break;

                    case EBodyPartColliderType.NeckBack:
                        AddCore(zones, bpc, OrganZone.Cord, part, f.NeckShell, "NeckBack core");
                        break;

                    case EBodyPartColliderType.LeftThigh:
                    case EBodyPartColliderType.RightThigh:
                        if (Anatomy.TryRound(bpc.Collider, out var a, out var b, out var rMm) &&
                            FemoralCore(a, b, rMm, body.up, body.right,
                                type == EBodyPartColliderType.RightThigh, part, f, out var femoral))
                        {
                            zones.Add(femoral);
                        }

                        break;

                    default:
                        if (Anatomy.TryDescribe(bpc.Collider, body, out var box) &&
                            Anatomy.TryFrame(box, out var frame))
                        {
                            BoxZones(zones, type, part, frame, f);
                        }

                        break; // not a box on this rig — its zones are simply absent, and the journal shows it
                }
            }

            return zones;
        }

        /// <summary>What a flesh box of this type is cut into. Types with no zone add nothing.</summary>
        public static void BoxZones(List<OrganZones.Zone> zones, EBodyPartColliderType type,
            EBodyPart part, in Anatomy.Frame frame, in Fractions f)
        {
            switch (type)
            {
                case EBodyPartColliderType.RibcageUp:
                    Add(zones, OrganZone.Heart, part, frame, f.Heart, "RibcageUp heart");
                    Add(zones, OrganZone.Aorta, part, frame, f.AortaChest, "RibcageUp aorta");
                    break;

                case EBodyPartColliderType.RightSideChestDown:
                    // the top of the right abdomen, under the diaphragm; the offset
                    // keeps the share against the box's top edge
                    zones.Add(OrganZones.Zone.Box(OrganZone.Liver, part, frame, 0f, 1f,
                        (1f - f.LiverHeightShare) * 0.5f, f.LiverHeightShare,
                        string.Format(CultureInfo.InvariantCulture,
                            "RightSideChestDown upper {0:0.00}", f.LiverHeightShare)));
                    break;

                case EBodyPartColliderType.LeftSideChestDown:
                    Add(zones, OrganZone.Liver, part, frame, f.LiverLeftLobe, "LeftSideChestDown left lobe");
                    Add(zones, OrganZone.Spleen, part, frame, f.Spleen, "LeftSideChestDown spleen");
                    Add(zones, OrganZone.Aorta, part, frame, f.AortaAbdomen, "LeftSideChestDown aorta");
                    break;

                case EBodyPartColliderType.Pelvis:
                    Add(zones, OrganZone.Aorta, part, frame, f.AortaPelvis, "Pelvis aorta");
                    Add(zones, OrganZone.Iliac, part, frame, f.Iliac, "Pelvis iliac");
                    break;

                case EBodyPartColliderType.SpineTop:
                case EBodyPartColliderType.SpineDown:
                    zones.Add(OrganZones.Zone.Box(OrganZone.Spine, part, frame, 0f, f.SpineStrip,
                        0f, 1f, string.Format(CultureInfo.InvariantCulture, "{0} strip {1:0.00}",
                            type, f.SpineStrip)));
                    break;

                case EBodyPartColliderType.PelvisBack:
                    zones.Add(OrganZones.Zone.Box(OrganZone.Lumbar, part, frame, 0f, f.SpineStrip,
                        0f, 1f, string.Format(CultureInfo.InvariantCulture, "PelvisBack strip {0:0.00}",
                            f.SpineStrip)));
                    break;
            }
        }

        private static void Add(List<OrganZones.Zone> zones, OrganZone kind, EBodyPart part,
            in Anatomy.Frame frame, in ZoneBox b, string where)
        {
            zones.Add(OrganZones.Zone.Box(kind, part, frame, b.WidthOffset, b.WidthShare,
                b.HeightOffset, b.HeightShare, where, b.DepthOffset, b.DepthShare));
        }

        /// <summary>
        /// The femoral artery in a thigh capsule. It enters the thigh at the middle of the
        /// inguinal ligament, in front and medial (the femoral triangle), and leaves it
        /// behind the knee through the adductor hiatus, medial and to the back — so the
        /// core is the capsule's segment with each end slid off the axis that way, by a
        /// share of the thigh's radius, at the vessel's own radius. "Medial" is towards
        /// the other leg, "front" is the front of the thigh (<see cref="Anatomy.LimbAxes"/>).
        /// </summary>
        /// <param name="a">One end of the capsule's segment, world metres.</param>
        /// <param name="b">The other end.</param>
        /// <param name="radiusMm">The capsule's radius.</param>
        /// <param name="rightSide">The right thigh — medial is then towards the character's left.</param>
        public static bool FemoralCore(Vector3 a, Vector3 b, float radiusMm, Vector3 bodyUp,
            Vector3 bodyRight, bool rightSide, EBodyPart part, in Fractions f,
            out OrganZones.Zone zone)
        {
            zone = default;
            if (f.FemoralRadiusMm <= 0f || radiusMm <= 0f)
            {
                return false;
            }

            // the hip end is the higher one
            var aIsTop = Vector3.Dot(a, bodyUp) >= Vector3.Dot(b, bodyUp);
            var top = aIsTop ? a : b;
            var bottom = aIsTop ? b : a;
            if (!Anatomy.LimbAxes(top, bottom, bodyRight, out var lateral, out var anterior))
            {
                return false;
            }

            var medial = rightSide ? -lateral : lateral;
            var toTop = (anterior + medial).normalized * (f.FemoralTopOffset * radiusMm / 1000f);
            var toBottom = (medial - anterior).normalized * (f.FemoralBottomOffset * radiusMm / 1000f);

            zone = OrganZones.Zone.Core(OrganZone.Femoral, part, top + toTop, bottom + toBottom,
                f.FemoralRadiusMm, rightSide ? "RightThigh femoral" : "LeftThigh femoral");
            return true;
        }

        private static void AddCore(List<OrganZones.Zone> zones, BodyPartCollider bpc,
            OrganZone kind, EBodyPart part, float shell, string where)
        {
            if (!Anatomy.TryRound(bpc.Collider, out var a, out var b, out var rMm))
            {
                return;
            }

            var core = rMm * Mathf.Clamp01(1f - shell);
            if (core <= 0f)
            {
                return;
            }

            zones.Add(OrganZones.Zone.Core(kind, part, a, b, core, where));
        }
    }
}
