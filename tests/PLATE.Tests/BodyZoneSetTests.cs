using System.Collections.Generic;
using System.Linq;
using EFT;
using PLATE.Client.Ballistics;
using UnityEngine;
using Xunit;

namespace PLATE.Tests
{
    /// <summary>
    /// Where the zones are cut from the flesh boxes (docs/MODEL.md, "Hitbox anatomy",
    /// table of zones): every zone lies where the anatomy puts it, on the box sizes the
    /// rig actually has (hitbox-layout.log, 2026-10-14). The boxes are centred on the
    /// origin, width along +x = the character's right, height +y, depth +z = out of the
    /// chest. Channels are fired the way a bullet would go and the zone that answers is
    /// checked, rather than the fractions read back.
    /// </summary>
    public class BodyZoneSetTests
    {
        private static BodyZoneSet.Fractions Shipped() => new BodyZoneSet.Fractions
        {
            SkullShell = 0.10f,
            NeckShell = 0.30f,
            SpineStrip = 0.15f,
            LiverHeightShare = 0.667f,
            Heart = BodyZoneSet.Defaults.Heart,
            LiverLeftLobe = BodyZoneSet.Defaults.LiverLeftLobe,
            Spleen = BodyZoneSet.Defaults.Spleen,
            AortaChest = BodyZoneSet.Defaults.AortaChest,
            AortaAbdomen = BodyZoneSet.Defaults.AortaAbdomen,
            AortaPelvis = BodyZoneSet.Defaults.AortaPelvis,
            Iliac = BodyZoneSet.Defaults.Iliac,
            FemoralTopOffset = 0.65f,
            FemoralBottomOffset = 0.50f,
            FemoralRadiusMm = 15f,
        };

        private static OrganZones.Tuning Tuning() => new OrganZones.Tuning
        {
            TissueStrengthMPa = 1f,
            KHeart = 2.8f,
            KLiver = 1.8f,
            KSpine = 2.3f,
            KBrain = 3f,
            KSpleen = 1.8f,
            BrainLethalMm = 20f,
            VelocityCenter = 600f,
            VelocityWidth = 80f,
        };

        private static Anatomy.Frame Box(float w, float h, float d) => new Anatomy.Frame
        {
            Valid = true,
            Center = Vector3.zero,
            Width = Vector3.right,
            Height = Vector3.up,
            Depth = Vector3.forward,
            HalfMm = new Vector3(w, h, d) * 0.5f,
        };

        private static List<OrganZones.Zone> Cut(EBodyPartColliderType type, EBodyPart part,
            Anatomy.Frame frame)
        {
            var zones = new List<OrganZones.Zone>();
            BodyZoneSet.BoxZones(zones, type, part, frame, Shipped());
            return zones;
        }

        private static Vector3 Mm(float x, float y, float z) => new Vector3(x, y, z) / 1000f;

        /// <summary>The zones a channel goes through, nearest first.</summary>
        private static OrganZone[] Crossed(List<OrganZones.Zone> zones, Vector3 entry,
            Vector3 dir, float channelMm = 600f)
        {
            return OrganZones.HitAll(zones, entry, dir, channelMm, 0f, Tuning())
                .Where(r => r.Through).Select(r => r.Kind).ToArray();
        }

        private static readonly Vector3 FrontToBack = Vector3.back;

        // --- the chest: RibcageUp 310 × 233 × 194 ---

        [Fact]
        public void The_heart_sits_left_of_the_midline_behind_the_sternum()
        {
            var zones = Cut(EBodyPartColliderType.RibcageUp, EBodyPart.Chest, Box(310f, 233f, 194f));
            Assert.Contains(zones, z => z.Kind == OrganZone.Heart);

            // front to back, 3 cm to the character's left of the midline, mid-chest
            Assert.Contains(OrganZone.Heart, Crossed(zones, Mm(-30f, 0f, 97f), FrontToBack));
            // well to their right: lung, no heart
            Assert.DoesNotContain(OrganZone.Heart, Crossed(zones, Mm(60f, 0f, 97f), FrontToBack));
            // above the second rib: lung and great vessels' roots, not the heart
            Assert.DoesNotContain(OrganZone.Heart, Crossed(zones, Mm(-30f, 100f, 97f), FrontToBack));
            // a pistol round that stops in the sternum region does not reach it
            Assert.Empty(Crossed(zones, Mm(-30f, 0f, 97f), FrontToBack, 15f));
        }

        [Fact]
        public void The_heart_is_about_a_litre_not_a_third_of_the_chest()
        {
            var zone = Cut(EBodyPartColliderType.RibcageUp, EBodyPart.Chest, Box(310f, 233f, 194f))
                .Single(z => z.Kind == OrganZone.Heart);
            var litres = 310f * zone.WidthShare * 233f * zone.HeightShare * 194f * zone.DepthShare / 1e6f;
            Assert.InRange(litres, 0.8f, 1.2f);
        }

        [Fact]
        public void The_thoracic_aorta_lies_against_the_spine_left_of_the_midline()
        {
            var zones = Cut(EBodyPartColliderType.RibcageUp, EBodyPart.Chest, Box(310f, 233f, 194f));

            // from behind, just left of the midline: the aorta comes first
            var fromBehind = Crossed(zones, Mm(-10f, -20f, -97f), Vector3.forward);
            Assert.Equal(OrganZone.Aorta, fromBehind.First());

            // to the right of the spine there is none
            Assert.DoesNotContain(OrganZone.Aorta, Crossed(zones, Mm(40f, -20f, -97f), Vector3.forward));
        }

        // --- the left abdomen: LeftSideChestDown 154 × 223 × 184, the midline at +x ---

        [Fact]
        public void The_left_abdomen_carries_the_left_lobe_the_spleen_and_the_aorta()
        {
            var zones = Cut(EBodyPartColliderType.LeftSideChestDown, EBodyPart.Stomach,
                Box(154f, 223f, 184f));
            Assert.Equal(new[] { OrganZone.Liver, OrganZone.Spleen, OrganZone.Aorta },
                zones.Select(z => z.Kind).ToArray());

            // front, near the midline, high: the left lobe of the liver
            Assert.Contains(OrganZone.Liver, Crossed(zones, Mm(50f, 60f, 92f), FrontToBack));
            // front, far left, high: no liver
            Assert.DoesNotContain(OrganZone.Liver, Crossed(zones, Mm(-50f, 60f, 92f), FrontToBack));

            // from the character's left flank, high and towards the back: the spleen
            Assert.Equal(OrganZone.Spleen,
                Crossed(zones, Mm(-77f, 60f, -40f), Vector3.right).First());
            // the same flank low down: none
            Assert.DoesNotContain(OrganZone.Spleen,
                Crossed(zones, Mm(-77f, -60f, -40f), Vector3.right));

            // from behind, at the midline: the aorta
            Assert.Contains(OrganZone.Aorta, Crossed(zones, Mm(70f, -50f, -92f), Vector3.forward));
        }

        [Fact]
        public void The_right_abdomen_is_still_the_liver_on_its_height_share()
        {
            var zones = Cut(EBodyPartColliderType.RightSideChestDown, EBodyPart.Stomach,
                Box(154f, 223f, 184f));
            var liver = Assert.Single(zones);
            Assert.Equal(OrganZone.Liver, liver.Kind);
            Assert.Equal(0.667f, liver.HeightShare, 3);
            Assert.Equal(1f, liver.DepthShare, 3);
        }

        // --- the pelvis: Pelvis 280 × 200 × 200 ---

        [Fact]
        public void The_pelvis_carries_the_aorta_above_and_the_iliacs_below_in_front()
        {
            var zones = Cut(EBodyPartColliderType.Pelvis, EBodyPart.Stomach, Box(280f, 200f, 200f));

            // low, front, beside the midline: an iliac artery
            Assert.Contains(OrganZone.Iliac, Crossed(zones, Mm(-15f, -50f, 100f), FrontToBack));
            // high: the aorta, no iliac
            var high = Crossed(zones, Mm(-5f, 50f, 100f), FrontToBack);
            Assert.Contains(OrganZone.Aorta, high);
            Assert.DoesNotContain(OrganZone.Iliac, high);
            // the hip, far to the side: neither
            Assert.Empty(Crossed(zones, Mm(110f, -50f, 100f), FrontToBack));
        }

        [Fact]
        public void The_back_skins_are_strips_and_other_boxes_carry_nothing()
        {
            Assert.Equal(OrganZone.Spine,
                Assert.Single(Cut(EBodyPartColliderType.SpineTop, EBodyPart.Chest, Box(325f, 226f, 17f))).Kind);
            Assert.Equal(OrganZone.Lumbar,
                Assert.Single(Cut(EBodyPartColliderType.PelvisBack, EBodyPart.Stomach, Box(280f, 200f, 50f))).Kind);
            Assert.Empty(Cut(EBodyPartColliderType.RibcageLow, EBodyPart.Stomach, Box(325f, 213f, 28f)));
            Assert.Empty(Cut(EBodyPartColliderType.LeftUpperArm, EBodyPart.LeftArm, Box(80f, 300f, 80f)));
        }

        // --- the thigh: a capsule r 100, the femoral artery a core inside it ---

        /// <summary>A standing right thigh: hip at +250 mm, knee at -250 mm, radius 100.</summary>
        private static OrganZones.Zone RightFemoral()
        {
            Assert.True(BodyZoneSet.FemoralCore(Mm(0f, 250f, 0f), Mm(0f, -250f, 0f), 100f,
                Vector3.up, Vector3.right, rightSide: true, EBodyPart.RightLeg, Shipped(),
                out var zone));
            return zone;
        }

        [Fact]
        public void The_femoral_runs_front_medial_at_the_hip_and_back_medial_at_the_knee()
        {
            var z = RightFemoral();
            Assert.Equal(OrganZone.Femoral, z.Kind);
            Assert.Equal(15f, z.CoreRadiusMm);

            // medial on the right thigh is the character's left (-x), front is +z
            var top = z.CoreA.y > z.CoreB.y ? z.CoreA : z.CoreB;
            var bottom = z.CoreA.y > z.CoreB.y ? z.CoreB : z.CoreA;
            Assert.True(top.x < 0f && top.z > 0f);
            Assert.True(bottom.x < 0f && bottom.z < 0f);
            Assert.Equal(65f, new Vector2(top.x, top.z).magnitude * 1000f, 0);
            Assert.Equal(50f, new Vector2(bottom.x, bottom.z).magnitude * 1000f, 0);

            // the left thigh is the mirror image
            Assert.True(BodyZoneSet.FemoralCore(Mm(0f, 250f, 0f), Mm(0f, -250f, 0f), 100f,
                Vector3.up, Vector3.right, rightSide: false, EBodyPart.LeftLeg, Shipped(),
                out var left));
            var leftTop = left.CoreA.y > left.CoreB.y ? left.CoreA : left.CoreB;
            Assert.True(leftTop.x > 0f && leftTop.z > 0f);
        }

        /// <summary>
        /// 7.62 front to back through the upper third of the thigh, front-medially: the
        /// artery. The same round through the outside of the thigh: muscle and bone, no
        /// artery — the roll this replaces could not tell those apart.
        /// </summary>
        [Fact]
        public void A_channel_through_the_upper_inner_thigh_opens_the_artery_and_the_outer_does_not()
        {
            var zones = new List<OrganZones.Zone> { RightFemoral() };

            Assert.Contains(OrganZone.Femoral, Crossed(zones, Mm(-40f, 150f, 100f), FrontToBack, 200f));
            Assert.Empty(Crossed(zones, Mm(50f, 150f, 100f), FrontToBack, 200f));
        }

        /// <summary>
        /// Seated, the thigh runs forward and its front faces up: the artery has to follow
        /// the limb, not the character's forward.
        /// </summary>
        [Fact]
        public void The_femoral_follows_a_thigh_that_is_not_vertical()
        {
            // hip at the origin, knee 500 mm forward
            Assert.True(BodyZoneSet.FemoralCore(Mm(0f, 0f, 0f), Mm(0f, 0f, 500f), 100f,
                Vector3.up, Vector3.right, rightSide: true, EBodyPart.RightLeg, Shipped(),
                out var z));

            var hip = z.CoreA.z < z.CoreB.z ? z.CoreA : z.CoreB;
            Assert.True(hip.y > 0f, "front of a seated thigh faces up");
            Assert.True(hip.x < 0f, "medial is still towards the other leg");
        }

        [Fact]
        public void Limb_axes_of_a_standing_thigh_are_the_body_s_own()
        {
            Assert.True(Anatomy.LimbAxes(Vector3.up, Vector3.zero, Vector3.right,
                out var lateral, out var anterior));
            Assert.Equal(1f, Vector3.Dot(lateral, Vector3.right), 3);
            Assert.Equal(1f, Vector3.Dot(anterior, Vector3.forward), 3);

            Assert.False(Anatomy.LimbAxes(Vector3.zero, Vector3.zero, Vector3.right, out _, out _));
            Assert.False(Anatomy.LimbAxes(Vector3.right, Vector3.zero, Vector3.right, out _, out _));
        }

        // --- the config spelling ---

        [Fact]
        public void Zone_boxes_read_back_what_they_write()
        {
            foreach (var box in new[]
                     {
                         BodyZoneSet.Defaults.Heart, BodyZoneSet.Defaults.LiverLeftLobe,
                         BodyZoneSet.Defaults.Spleen, BodyZoneSet.Defaults.AortaChest,
                         BodyZoneSet.Defaults.AortaAbdomen, BodyZoneSet.Defaults.AortaPelvis,
                         BodyZoneSet.Defaults.Iliac,
                     })
            {
                Assert.True(ZoneBox.TryParse(box.ToString(), out var back), box.ToString());
                Assert.Equal(box.ToString(), back.ToString());
            }

            Assert.Equal("w 0.27..0.59, h 0.35..0.80, d 0.10..0.60", BodyZoneSet.Defaults.Heart.ToString());
            Assert.True(ZoneBox.TryParse("d 0.1..0.6,W 0.27..0.59 , h 0.35..0.8", out var any));
            Assert.Equal(0.32f, any.WidthShare, 3);
        }

        [Theory]
        [InlineData("")]
        [InlineData("w 0.27..0.59, h 0.35..0.80")] // an axis missing
        [InlineData("w 0.59..0.27, h 0.35..0.80, d 0.10..0.60")] // backwards
        [InlineData("w 0.27..1.20, h 0.35..0.80, d 0.10..0.60")] // past the box
        [InlineData("w 0,27..0,59, h 0.35..0.80, d 0.10..0.60")] // a locale's comma
        [InlineData("x 0.27..0.59, h 0.35..0.80, d 0.10..0.60")] // no such axis
        public void A_zone_box_with_a_typo_is_refused(string text)
        {
            Assert.False(ZoneBox.TryParse(text, out _));
        }

        [Fact]
        public void Offsets_are_the_box_centre_in_the_zone_rules_signs()
        {
            var heart = BodyZoneSet.Defaults.Heart;
            Assert.Equal(-0.07f, heart.WidthOffset, 3); // left of the midline
            Assert.Equal(-0.075f, heart.HeightOffset, 3); // a little below the middle
            Assert.Equal(0.15f, heart.DepthOffset, 3); // towards the front
        }
    }
}
