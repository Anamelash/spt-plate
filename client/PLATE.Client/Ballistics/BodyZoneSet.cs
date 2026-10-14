using System.Collections.Generic;
using EFT;
using UnityEngine;

namespace PLATE.Client.Ballistics
{
    /// <summary>
    /// The organ zones of one body, built from its flesh colliders at the moment of a
    /// hit — see docs/MODEL.md, "Hitbox anatomy". Which collider carries which organ is
    /// fixed there; the fractions (how much of the skull is bone, how wide the spine
    /// strip is) are the config's, defaults from the same document.
    ///
    /// Plate colliders never contribute: an <c>ArmorPlateCollider</c> reuses a flesh
    /// collider type and a body part, and before this existed the zones were cut out of
    /// whichever box the bullet entered — a plate's included, which put the liver in a
    /// side plate and the heart in a box 386 mm tall. Built fresh per hit because the
    /// bones move; the collider list itself is the wound model's cached one.
    /// </summary>
    internal static class BodyZoneSet
    {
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
        }

        /// <summary>
        /// The zones of this body. <paramref name="body"/> is the character's root, which
        /// says where up and right are; <paramref name="colliders"/> is every
        /// BodyPartCollider on the rig, plates included — they are skipped here.
        /// </summary>
        public static List<OrganZones.Zone> Build(BodyPartCollider[] colliders, Transform body,
            in Fractions f)
        {
            var zones = new List<OrganZones.Zone>(8);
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
                switch (bpc.BodyPartColliderType)
                {
                    case EBodyPartColliderType.RibcageUp:
                        AddBox(zones, bpc, body, OrganZone.Heart, part, 0f, 1f / 3f, 0f, 1f,
                            "RibcageUp mid third");
                        break;

                    case EBodyPartColliderType.RightSideChestDown:
                        // the top of the right abdomen, under the diaphragm; the offset
                        // keeps the share against the box's top edge
                        AddBox(zones, bpc, body, OrganZone.Liver, part, 0f, 1f,
                            (1f - f.LiverHeightShare) * 0.5f, f.LiverHeightShare,
                            $"RightSideChestDown upper {f.LiverHeightShare:0.00}");
                        break;

                    case EBodyPartColliderType.SpineTop:
                    case EBodyPartColliderType.SpineDown:
                        AddBox(zones, bpc, body, OrganZone.Spine, part, 0f, f.SpineStrip, 0f, 1f,
                            $"{bpc.BodyPartColliderType} strip {f.SpineStrip:0.00}");
                        break;

                    case EBodyPartColliderType.PelvisBack:
                        AddBox(zones, bpc, body, OrganZone.Lumbar, part, 0f, f.SpineStrip, 0f, 1f,
                            $"PelvisBack strip {f.SpineStrip:0.00}");
                        break;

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
                }
            }

            return zones;
        }

        private static void AddBox(List<OrganZones.Zone> zones, BodyPartCollider bpc,
            Transform body, OrganZone kind, EBodyPart part, float widthOffset,
            float widthShare, float heightOffset, float heightShare, string where)
        {
            if (!Anatomy.TryDescribe(bpc.Collider, body, out var box) ||
                !Anatomy.TryFrame(box, out var frame))
            {
                return; // not a box on this rig — the zone is simply absent, and the journal shows it
            }

            zones.Add(OrganZones.Zone.Box(kind, part, frame, widthOffset, widthShare,
                heightOffset, heightShare, where));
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
