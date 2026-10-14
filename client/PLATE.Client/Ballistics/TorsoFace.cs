using System.Collections.Generic;
using EFT;
using UnityEngine;

namespace PLATE.Client.Ballistics
{
    /// <summary>Which face of a torso box a round entered through.</summary>
    public enum TorsoFace
    {
        Front,
        Back,
        Left,
        Right,
    }

    /// <summary>
    /// The panel type a flesh entry answers to (MODEL.md, Hitbox anatomy, rule 7). The
    /// engine names a vest's panels on collider types and applies whichever type the
    /// round touched first; the back and the flanks are told apart from the front only by
    /// thin skins laid on the volume boxes — SpineTop 17 mm on the back of RibcageUp, the
    /// side skins on 89 of its 233 mm of height — and everything that enters a volume box
    /// past its skins (over the shoulder from behind, through the flank above the skin,
    /// through the bottom) is read as a front hit. Here the face entered decides, and
    /// what answers on a face is read off the rig itself: the skin that lies on that face,
    /// nothing where another volume of flesh abuts it (an interior face), and the box's
    /// own type where the face is the body's surface and carries no skin. No table of
    /// faces to keep in step with the rig. Pure, so the rule can be tested without one.
    /// </summary>
    internal static class TorsoFacing
    {
        /// <summary>
        /// A flesh box seen from the volume box the round entered: its centre and half
        /// extents as fractions of that box's own size, on that box's own axes (x width
        /// to the character's right, y height up, z depth out of the chest).
        /// </summary>
        public struct Neighbour
        {
            public EBodyPartColliderType Type;
            public Vector3 Centre;
            public Vector3 Half;
        }

        /// <summary>
        /// How far from the face plane a neighbour's near surface may sit and still count as
        /// lying on it, as a fraction of the box's size: skins are modelled flush but the
        /// rig places them by hand.
        /// </summary>
        public const float AbutTolerance = 0.1f;

        /// <summary>
        /// The boxes that are volumes with faces of their own. The skins and the capsules
        /// answer to their own type: a skin is one face already.
        /// </summary>
        public static bool IsVolumeBox(EBodyPartColliderType type)
        {
            return type == EBodyPartColliderType.RibcageUp ||
                   type == EBodyPartColliderType.LeftSideChestDown ||
                   type == EBodyPartColliderType.RightSideChestDown ||
                   type == EBodyPartColliderType.Pelvis;
        }

        /// <summary>
        /// The face from the entry point's signed fractions in the box (Anatomy.Fractions:
        /// x width with +x the character's right, z depth with +z out of the chest). Height
        /// does not decide — a round through the top face is a front or a back hit by
        /// where on the top it came in; ties go to depth.
        /// </summary>
        public static TorsoFace FaceOf(Vector3 fractions)
        {
            if (Mathf.Abs(fractions.z) >= Mathf.Abs(fractions.x))
            {
                return fractions.z >= 0f ? TorsoFace.Front : TorsoFace.Back;
            }

            return fractions.x >= 0f ? TorsoFace.Right : TorsoFace.Left;
        }

        /// <summary>
        /// What answers on a face of <paramref name="box"/>, read off its neighbours: the
        /// skin lying on that face (the one covering most of it when several do), null when
        /// another volume of flesh abuts it — the middle of the body, where no panel lies —
        /// and the box's own type when the face is the body's surface with no skin on it
        /// (the chest's front, an abdomen half's outer flank, the groin).
        /// </summary>
        public static EBodyPartColliderType? SkinOnFace(EBodyPartColliderType box, TorsoFace face,
            IList<Neighbour> neighbours)
        {
            if (!IsVolumeBox(box))
            {
                return box;
            }

            var axis = face == TorsoFace.Front || face == TorsoFace.Back ? 2 : 0;
            var side = face == TorsoFace.Front || face == TorsoFace.Right ? 1f : -1f;
            EBodyPartColliderType? skin = null;
            var skinCover = 0f;
            var abutted = false;
            for (var i = 0; neighbours != null && i < neighbours.Count; i++)
            {
                var n = neighbours[i];
                var centre = n.Centre[axis] * side;
                var near = centre - n.Half[axis];
                // on this side of the box, its near surface at the face plane
                if (centre <= 0f || near < 0.5f - AbutTolerance || near > 0.5f + AbutTolerance)
                {
                    continue;
                }

                var cover = 1f;
                for (var k = 0; k < 3 && cover > 0f; k++)
                {
                    if (k == axis) continue;
                    var low = Mathf.Max(-0.5f, n.Centre[k] - n.Half[k]);
                    var high = Mathf.Min(0.5f, n.Centre[k] + n.Half[k]);
                    cover *= Mathf.Max(0f, high - low);
                }
                if (cover <= 0f)
                {
                    continue;
                }

                if (IsVolumeBox(n.Type))
                {
                    abutted = true;
                }
                else if (cover > skinCover)
                {
                    skinCover = cover;
                    skin = n.Type;
                }
            }

            if (skin.HasValue) return skin;
            return abutted ? null : (EBodyPartColliderType?)box;
        }

        /// <summary>
        /// The chest's own flank skins exist on the rig but no template in the database
        /// names them: a flank panel named on the abdomen's side box extends up to the
        /// armpit unless the vest does name the upper type.
        /// </summary>
        public static EBodyPartColliderType FlankFallback(EBodyPartColliderType skin, bool hasUpperFlankPanel)
        {
            if (hasUpperFlankPanel) return skin;
            if (skin == EBodyPartColliderType.LeftSideChestUp) return EBodyPartColliderType.LeftSideChestDown;
            if (skin == EBodyPartColliderType.RightSideChestUp) return EBodyPartColliderType.RightSideChestDown;
            return skin;
        }
    }
}
