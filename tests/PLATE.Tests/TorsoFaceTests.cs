using System.Collections.Generic;
using EFT;
using PLATE.Client.Ballistics;
using UnityEngine;
using Xunit;

namespace PLATE.Tests
{
    /// <summary>
    /// The face of a torso box a round entered through, and the panel type that face
    /// answers to (MODEL.md, Hitbox anatomy, rule 7), read off the rig's own boxes rather
    /// than a table. Fractions are Anatomy's: x width with +x the character's right, y
    /// height, z depth with +z out of the chest. The neighbours below are the flesh rig of
    /// hitbox-layout.log: chest 310×233×194 with SpineTop 17 mm behind and the side skins
    /// 11 mm thick over 89 mm of height; abdomen halves 154×223×184 side by side under it
    /// with RibcageLow 28 mm across both fronts and SpineDown 13 mm across both backs;
    /// pelvis with PelvisBack 50 mm behind.
    /// </summary>
    public class TorsoFaceTests
    {
        [Theory]
        [InlineData(0.1f, 0.0f, 0.5f, TorsoFace.Front)]
        [InlineData(-0.2f, 0.3f, -0.5f, TorsoFace.Back)]
        [InlineData(0.5f, 0.0f, 0.1f, TorsoFace.Right)]
        [InlineData(-0.5f, -0.4f, -0.2f, TorsoFace.Left)]
        // through the top face, over the shoulder from behind: the back third of the top
        [InlineData(0.1f, 0.5f, -0.42f, TorsoFace.Back)]
        // through the top face near the front edge
        [InlineData(-0.3f, 0.5f, 0.45f, TorsoFace.Front)]
        // a corner: depth wins the tie
        [InlineData(0.5f, 0.0f, 0.5f, TorsoFace.Front)]
        public void The_face_is_read_from_width_and_depth_never_height(float w, float h, float d,
            TorsoFace expected)
        {
            Assert.Equal(expected, TorsoFacing.FaceOf(new Vector3(w, h, d)));
        }

        /// <summary>A neighbour of a box, by its centre and half extents in millimetres on the box's axes.</summary>
        private static TorsoFacing.Neighbour Near(EBodyPartColliderType type, Vector3 boxMm,
            Vector3 centreMm, Vector3 sizeMm)
        {
            return new TorsoFacing.Neighbour
            {
                Type = type,
                Centre = new Vector3(centreMm.x / boxMm.x, centreMm.y / boxMm.y, centreMm.z / boxMm.z),
                Half = new Vector3(sizeMm.x / boxMm.x, sizeMm.y / boxMm.y, sizeMm.z / boxMm.z) * 0.5f,
            };
        }

        private static readonly Vector3 Chest = new Vector3(310f, 233f, 194f);
        private static readonly Vector3 Half = new Vector3(154f, 223f, 184f);
        private static readonly Vector3 Pelvis = new Vector3(300f, 150f, 200f);

        private static List<TorsoFacing.Neighbour> AroundTheChest()
        {
            return new List<TorsoFacing.Neighbour>
            {
                Near(EBodyPartColliderType.SpineTop, Chest, new Vector3(0f, 0f, -(97f + 8.5f)), new Vector3(310f, 233f, 17f)),
                Near(EBodyPartColliderType.LeftSideChestUp, Chest, new Vector3(-(155f + 5.5f), -40f, 0f), new Vector3(11f, 89f, 194f)),
                Near(EBodyPartColliderType.RightSideChestUp, Chest, new Vector3(155f + 5.5f, -40f, 0f), new Vector3(11f, 89f, 194f)),
                // the abdomen halves below: on the bottom, not on any lateral face
                Near(EBodyPartColliderType.LeftSideChestDown, Chest, new Vector3(-77f, -(116.5f + 111.5f), 0f), Half),
                Near(EBodyPartColliderType.RightSideChestDown, Chest, new Vector3(77f, -(116.5f + 111.5f), 0f), Half),
            };
        }

        private static List<TorsoFacing.Neighbour> AroundTheLeftHalf()
        {
            return new List<TorsoFacing.Neighbour>
            {
                // the front and back skins span both halves: their centres sit on the
                // half's inner edge
                Near(EBodyPartColliderType.RibcageLow, Half, new Vector3(77f, 0f, 92f + 14f), new Vector3(308f, 223f, 28f)),
                Near(EBodyPartColliderType.SpineDown, Half, new Vector3(77f, 0f, -(92f + 6.5f)), new Vector3(308f, 223f, 13f)),
                // the other half abuts on the right
                Near(EBodyPartColliderType.RightSideChestDown, Half, new Vector3(154f, 0f, 0f), Half),
                // the chest above and the pelvis below
                Near(EBodyPartColliderType.RibcageUp, Half, new Vector3(77f, 111.5f + 116.5f, 0f), Chest),
                Near(EBodyPartColliderType.Pelvis, Half, new Vector3(77f, -(111.5f + 75f), 0f), Pelvis),
            };
        }

        private static List<TorsoFacing.Neighbour> AroundThePelvis()
        {
            return new List<TorsoFacing.Neighbour>
            {
                Near(EBodyPartColliderType.PelvisBack, Pelvis, new Vector3(0f, 0f, -(100f + 25f)), new Vector3(300f, 150f, 50f)),
                Near(EBodyPartColliderType.LeftSideChestDown, Pelvis, new Vector3(-77f, 75f + 111.5f, 0f), Half),
                Near(EBodyPartColliderType.RightSideChestDown, Pelvis, new Vector3(77f, 75f + 111.5f, 0f), Half),
            };
        }

        [Fact]
        public void The_chest_answers_to_the_skin_on_the_face_entered_and_to_itself_in_front()
        {
            var box = EBodyPartColliderType.RibcageUp;
            var around = AroundTheChest();
            Assert.Equal(EBodyPartColliderType.RibcageUp, TorsoFacing.SkinOnFace(box, TorsoFace.Front, around));
            Assert.Equal(EBodyPartColliderType.SpineTop, TorsoFacing.SkinOnFace(box, TorsoFace.Back, around));
            Assert.Equal(EBodyPartColliderType.LeftSideChestUp, TorsoFacing.SkinOnFace(box, TorsoFace.Left, around));
            Assert.Equal(EBodyPartColliderType.RightSideChestUp, TorsoFacing.SkinOnFace(box, TorsoFace.Right, around));
        }

        /// <summary>
        /// No template names the chest's own flank skins: a flank panel named on the
        /// abdomen's side box extends up to the armpit unless the vest does name the
        /// upper type.
        /// </summary>
        [Fact]
        public void A_flank_panel_reaches_the_armpit_unless_the_upper_type_is_worn()
        {
            Assert.Equal(EBodyPartColliderType.LeftSideChestDown,
                TorsoFacing.FlankFallback(EBodyPartColliderType.LeftSideChestUp, false));
            Assert.Equal(EBodyPartColliderType.LeftSideChestUp,
                TorsoFacing.FlankFallback(EBodyPartColliderType.LeftSideChestUp, true));
            Assert.Equal(EBodyPartColliderType.SpineTop,
                TorsoFacing.FlankFallback(EBodyPartColliderType.SpineTop, false));
        }

        [Fact]
        public void An_abdomen_half_answers_to_the_front_and_back_skins_and_to_itself_on_its_outer_flank()
        {
            var box = EBodyPartColliderType.LeftSideChestDown;
            var around = AroundTheLeftHalf();
            Assert.Equal(EBodyPartColliderType.RibcageLow, TorsoFacing.SkinOnFace(box, TorsoFace.Front, around));
            Assert.Equal(EBodyPartColliderType.SpineDown, TorsoFacing.SkinOnFace(box, TorsoFace.Back, around));
            Assert.Equal(EBodyPartColliderType.LeftSideChestDown, TorsoFacing.SkinOnFace(box, TorsoFace.Left, around));
        }

        /// <summary>
        /// The inner face, where the two halves abut, is the middle of the body and no
        /// panel lies there (a raid had a round that came out of the right half stopped by
        /// the LEFT flank panel on its way in).
        /// </summary>
        [Fact]
        public void The_face_where_another_volume_of_flesh_abuts_has_no_panel()
        {
            Assert.Null(TorsoFacing.SkinOnFace(EBodyPartColliderType.LeftSideChestDown, TorsoFace.Right,
                AroundTheLeftHalf()));
        }

        [Fact]
        public void The_pelvis_has_a_back_skin_and_is_itself_everywhere_else()
        {
            var box = EBodyPartColliderType.Pelvis;
            var around = AroundThePelvis();
            Assert.Equal(EBodyPartColliderType.Pelvis, TorsoFacing.SkinOnFace(box, TorsoFace.Front, around));
            Assert.Equal(EBodyPartColliderType.PelvisBack, TorsoFacing.SkinOnFace(box, TorsoFace.Back, around));
            Assert.Equal(EBodyPartColliderType.Pelvis, TorsoFacing.SkinOnFace(box, TorsoFace.Left, around));
            Assert.Equal(EBodyPartColliderType.Pelvis, TorsoFacing.SkinOnFace(box, TorsoFace.Right, around));
        }

        /// <summary>A skin that has drifted off the face plane by more than the tolerance is not on it.</summary>
        [Fact]
        public void A_skin_standing_off_the_face_is_not_on_it()
        {
            var away = new List<TorsoFacing.Neighbour>
            {
                Near(EBodyPartColliderType.SpineTop, Chest, new Vector3(0f, 0f, -(97f + 8.5f + 40f)), new Vector3(310f, 233f, 17f)),
            };
            Assert.Equal(EBodyPartColliderType.RibcageUp,
                TorsoFacing.SkinOnFace(EBodyPartColliderType.RibcageUp, TorsoFace.Back, away));
        }

        /// <summary>Two skins on one face: the one covering more of it answers.</summary>
        [Fact]
        public void The_skin_covering_most_of_the_face_answers()
        {
            var two = new List<TorsoFacing.Neighbour>
            {
                Near(EBodyPartColliderType.SpineTop, Chest, new Vector3(0f, 0f, -(97f + 8.5f)), new Vector3(310f, 233f, 17f)),
                Near(EBodyPartColliderType.NeckBack, Chest, new Vector3(0f, 100f, -(97f + 8.5f)), new Vector3(100f, 60f, 17f)),
            };
            Assert.Equal(EBodyPartColliderType.SpineTop,
                TorsoFacing.SkinOnFace(EBodyPartColliderType.RibcageUp, TorsoFace.Back, two));
        }

        [Theory]
        [InlineData(EBodyPartColliderType.SpineTop)]
        [InlineData(EBodyPartColliderType.SpineDown)]
        [InlineData(EBodyPartColliderType.RibcageLow)]
        [InlineData(EBodyPartColliderType.PelvisBack)]
        [InlineData(EBodyPartColliderType.LeftSideChestUp)]
        [InlineData(EBodyPartColliderType.LeftUpperArm)]
        [InlineData(EBodyPartColliderType.ParietalHead)]
        public void Skins_capsules_and_the_head_are_their_own_type_whatever_the_face(EBodyPartColliderType type)
        {
            Assert.False(TorsoFacing.IsVolumeBox(type));
            foreach (TorsoFace face in System.Enum.GetValues(typeof(TorsoFace)))
            {
                Assert.Equal(type, TorsoFacing.SkinOnFace(type, face, AroundTheChest()));
            }
        }

        [Fact]
        public void Only_the_four_volume_boxes_have_faces()
        {
            Assert.True(TorsoFacing.IsVolumeBox(EBodyPartColliderType.RibcageUp));
            Assert.True(TorsoFacing.IsVolumeBox(EBodyPartColliderType.LeftSideChestDown));
            Assert.True(TorsoFacing.IsVolumeBox(EBodyPartColliderType.RightSideChestDown));
            Assert.True(TorsoFacing.IsVolumeBox(EBodyPartColliderType.Pelvis));
        }

        /// <summary>The frame arithmetic the patch layer feeds the rule with: a box seen from another's axes.</summary>
        [Fact]
        public void A_neighbour_is_measured_on_the_boxs_own_axes()
        {
            var chest = new Anatomy.Frame
            {
                Valid = true, Center = Vector3.zero,
                Width = Vector3.right, Height = Vector3.up, Depth = Vector3.forward,
                HalfMm = Chest * 0.5f,
            };
            // SpineTop behind the chest, 17 mm thick, its own axes turned so that its
            // local width runs along the chest's depth
            var spine = new Anatomy.Frame
            {
                Valid = true, Center = new Vector3(0f, 0f, -(0.097f + 0.0085f)),
                Width = Vector3.forward, Height = Vector3.up, Depth = Vector3.right,
                HalfMm = new Vector3(8.5f, 116.5f, 155f),
            };

            var centre = Anatomy.CentreFractions(chest, spine.Center);
            var half = Anatomy.ExtentFractions(chest, spine);

            Assert.Equal(-(97f + 8.5f) / 194f, centre.z, 4);
            Assert.Equal(0f, centre.x, 4);
            Assert.Equal(8.5f / 194f, half.z, 4);
            Assert.Equal(0.5f, half.x, 4);
            Assert.Equal(0.5f, half.y, 4);
        }
    }
}
