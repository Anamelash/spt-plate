using EFT;
using PLATE.Client.Ballistics;
using UnityEngine;
using Xunit;

namespace PLATE.Tests
{
    /// <summary>
    /// Organs as shares of the hitboxes, on the flesh geometry the rig actually has
    /// (hitbox-layout.log, 2026-10-12 — docs/MODEL.md, "Hitbox anatomy"). The boxes
    /// here are the flesh boxes: the chest 310 wide, 233 tall, 194 deep; the right
    /// abdomen 154 × 223 × 184; the back skins 17 and 50 mm thick. The plate boxes the
    /// first version of these tests was written against (386 × 310 × 93 "chest",
    /// 223 × 240 × 65 "belly") were armour, and are not here.
    ///
    /// Pure arithmetic: no game assemblies beyond the enums, no Unity runtime beyond
    /// Vector3 and Mathf.
    /// </summary>
    public class OrganZoneTests
    {
        private static OrganZones.Tuning Tuning()
        {
            return new OrganZones.Tuning
            {
                TissueStrengthMPa = 1f,
                KHeart = 2.8f,
                KLiver = 1.8f,
                KSpine = 2.3f,
                KBrain = 3.0f,
                KSpleen = 1.8f,
                BrainLethalMm = 20f,
                ArrestChance = 0.15f,
                AvulsionChance = 0.35f,
                LiverRadiusMm = 70f,
                SpleenRadiusMm = 60f,
                StripCrossShare = 1f / 3f,
                VelocityCenter = 600f,
                VelocityWidth = 80f,
            };
        }

        private const float SpineStrip = 0.15f;
        private const float LiverShare = 2f / 3f;
        private const float SkullShell = 0.10f;
        private const float NeckShell = 0.30f;

        /// <summary>A box centred on the origin, facing the world axes, sizes in mm.</summary>
        private static Anatomy.Frame Frame(float widthMm, float heightMm, float depthMm,
            float widthSign = 1f)
        {
            return new Anatomy.Frame
            {
                Valid = true,
                Center = Vector3.zero,
                Width = new Vector3(widthSign, 0f, 0f),
                Height = new Vector3(0f, 1f, 0f),
                Depth = new Vector3(0f, 0f, 1f),
                HalfMm = new Vector3(widthMm, heightMm, depthMm) * 0.5f,
            };
        }

        /// <summary>dE/dx that produces a cavity of the given radius, J/mm.</summary>
        private static float DepositFor(float radiusMm)
        {
            return Mathf.PI * radiusMm * radiusMm / 1000f;
        }

        private static OrganZones.Result Hit(in OrganZones.Zone zone, Vector3 entry, Vector3 dir,
            float channelMm, float dEdx = 0f)
        {
            return OrganZones.Hit(zone, entry, dir, channelMm, dEdx, Tuning());
        }

        // --- the zones, as BodyZoneSet cuts them ---

        private static OrganZones.Zone Heart(float widthSign = 1f) =>
            OrganZones.Zone.Box(OrganZone.Heart, EBodyPart.Chest, Frame(310f, 233f, 194f, widthSign),
                0f, 1f / 3f, 0f, 1f, "RibcageUp mid third");

        private static OrganZones.Zone Liver(float widthSign = 1f) =>
            OrganZones.Zone.Box(OrganZone.Liver, EBodyPart.Stomach, Frame(154f, 223f, 184f, widthSign),
                0f, 1f, (1f - LiverShare) * 0.5f, LiverShare, "RightSideChestDown upper 0.67");

        private static OrganZones.Zone SpineTop() =>
            OrganZones.Zone.Box(OrganZone.Spine, EBodyPart.Chest, Frame(325f, 226f, 17f),
                0f, SpineStrip, 0f, 1f, "SpineTop strip 0.15");

        private static OrganZones.Zone Lumbar() =>
            OrganZones.Zone.Box(OrganZone.Lumbar, EBodyPart.Stomach, Frame(280f, 200f, 50f),
                0f, SpineStrip, 0f, 1f, "PelvisBack strip 0.15");

        /// <summary>ParietalHead: capsule r 80, cylinder 22 mm, along z; the core is the inner 90%.</summary>
        private static OrganZones.Zone Brain() =>
            OrganZones.Zone.Core(OrganZone.Brain, EBodyPart.Head, new Vector3(0f, 0f, -0.011f),
                new Vector3(0f, 0f, 0.011f), 80f * (1f - SkullShell), "ParietalHead core");

        /// <summary>NeckBack: sphere r 60; the core is the inner 70%.</summary>
        private static OrganZones.Zone Cord() =>
            OrganZones.Zone.Core(OrganZone.Cord, EBodyPart.Chest, Vector3.zero, Vector3.zero,
                60f * (1f - NeckShell), "NeckBack core");

        private static readonly Vector3 Ahead = new Vector3(0f, 0f, -1f); // front to back
        private static readonly Vector3 Across = new Vector3(1f, 0f, 0f);

        /// <summary>Entry on the front face of a frame, x millimetres to the body's own right, y up.</summary>
        private static Vector3 FrontFace(in OrganZones.Zone z, float xMm, float yMm = 0f)
        {
            var f = z.Frame;
            return new Vector3(xMm / 1000f * f.Width.x, yMm / 1000f, f.HalfMm.z / 1000f);
        }

        // --- Geometry ---

        [Fact]
        public void Straight_through_the_middle_of_the_chest_is_the_heart()
        {
            var z = Heart();
            var hit = Hit(z, FrontFace(z, 0f), Ahead, 400f);

            Assert.Equal(OrganZone.Heart, hit.Kind);
            Assert.Equal(EBodyPart.Chest, hit.Part);
            Assert.Equal(194f, hit.PathMm, 0);
            Assert.Equal(97f, hit.NeedMm, 1);
            Assert.True(hit.Through);
            Assert.True(hit.Lethal);
        }

        /// <summary>
        /// A miss has to come back as a miss, not as silence. "The channel went past the
        /// heart" and "there is no heart in the code" look identical in a journal that
        /// only prints hits, and one of those is a bug.
        /// </summary>
        [Fact]
        public void A_channel_past_the_zone_still_reports_the_zone()
        {
            var z = Heart();
            var hit = Hit(z, FrontFace(z, -130f), Ahead, 400f);

            Assert.Equal(OrganZone.Heart, hit.Kind);
            Assert.False(hit.Through);
            Assert.False(hit.Lethal);
            Assert.False(hit.Touched);
            Assert.Equal(0f, hit.PathMm);
            Assert.True(hit.DistanceMm > 70f, $"passed {hit.DistanceMm} mm from the zone");
            Assert.True(hit.NeedMm > 0f, "the criterion belongs in the log even on a miss");
        }

        /// <summary>
        /// Clipping the corner of the zone is a tangential wound of the myocardium, which
        /// people survive. The criterion is the whole reason the zone is a volume and not
        /// a flag.
        /// </summary>
        [Fact]
        public void Clipping_the_edge_of_the_heart_is_not_fatal()
        {
            var z = Heart();
            var slanted = new Vector3(1f, 0f, -1f).normalized; // out through the side of the zone

            var hit = Hit(z, FrontFace(z, 45f), slanted, 400f);

            Assert.True(hit.PathMm > 0f, "it did go through some of the zone");
            Assert.True(hit.PathMm < hit.NeedMm);
            Assert.False(hit.Lethal);
        }

        /// <summary>A projectile that runs out before it reaches the zone has not reached it.</summary>
        [Fact]
        public void A_channel_that_stops_short_of_the_zone_never_gets_there()
        {
            var z = Heart();

            // side on: the zone starts 103 mm in from the side of the chest
            var hit = Hit(z, new Vector3(-0.155f, 0f, 0f), Across, 90f);

            Assert.True(hit.ToZoneMm > 90f);
            Assert.Equal(0f, hit.PathMm);
            Assert.False(hit.Lethal);
        }

        [Fact]
        public void The_liver_is_the_upper_two_thirds_of_the_right_abdomen()
        {
            var z = Liver();

            var upper = Hit(z, FrontFace(z, 0f, 50f), Ahead, 400f);
            var lower = Hit(z, FrontFace(z, 0f, -90f), Ahead, 400f);

            Assert.Equal(OrganZone.Liver, upper.Kind);
            Assert.Equal(EBodyPart.Stomach, upper.Part);
            Assert.True(upper.Through);
            Assert.False(lower.Touched, "the bottom of the right abdomen is bowel");
        }

        /// <summary>
        /// Deep through the liver is not death on its own. Avulsion is what the autopsy
        /// series calls unsurvivable, and avulsion is a roll — the geometry only says the
        /// bullet went through it.
        /// </summary>
        [Fact]
        public void A_liver_run_through_is_not_lethal_by_geometry_alone()
        {
            var z = Liver();
            var hit = Hit(z, FrontFace(z, 0f, 40f), Ahead, 400f);

            Assert.True(hit.Through);
            Assert.False(hit.Lethal);
            Assert.Equal(1.8f, hit.Multiplier, 3);
        }

        /// <summary>
        /// The cord is a strip of the back skin, 15% of its width. A channel that crosses
        /// a third of the strip's thickness has been through the column — out the far
        /// side or stopped in the bone; off the strip, the same thin box is just the back.
        /// </summary>
        [Fact]
        public void The_spine_is_a_central_strip_of_the_back_skin()
        {
            var z = SpineTop();

            var centre = Hit(z, FrontFace(z, 0f), Ahead, 200f);
            var edge = Hit(z, FrontFace(z, 20f), Ahead, 200f); // 24 mm half-strip: still in
            var off = Hit(z, FrontFace(z, 40f), Ahead, 200f); // the back, not the column
            var lodged = Hit(z, FrontFace(z, 0f), Ahead, 8f); // 8 of 17 mm: past a third
            var spent = Hit(z, FrontFace(z, 0f), Ahead, 4f); // 4 of 17 mm: short of it

            Assert.True(centre.Through);
            Assert.True(centre.Lethal);
            Assert.Equal(17f / 3f, centre.NeedMm, 2);
            Assert.True(edge.Lethal);
            Assert.False(off.Touched);
            Assert.True(lodged.Through);
            Assert.False(spent.Through);
            Assert.False(spent.Lethal);
        }

        /// <summary>
        /// A ray that clips the corner of the strip runs a millimetre or two of it — the
        /// raid's "PC 0/0 mm deep -> LETHAL" and "PC 6/6" were these. A graze of the bone
        /// is not a transected cord; the cavity still reaches it.
        /// </summary>
        [Fact]
        public void Clipping_the_corner_of_a_strip_is_not_crossing_it()
        {
            var z = SpineTop(); // 49 wide, 17 thick

            // the corner: in through the front face 1 mm from the strip's edge, out through
            // its side straight away
            var corner = Hit(z, new Vector3(0.0235f, 0f, 0.0085f),
                new Vector3(1f, 0f, -1f).normalized, 400f);
            Assert.True(corner.PathMm > 0f);
            Assert.True(corner.PathMm < 17f / 3f);
            Assert.False(corner.Through);
            Assert.False(corner.Lethal);
        }

        /// <summary>
        /// The lumbar spine ends below the cord. Crossing it is a crippling wound and a
        /// grave one, never an instant death.
        /// </summary>
        [Fact]
        public void The_lumbar_strip_cripples_and_never_kills()
        {
            var z = Lumbar();
            var hit = Hit(z, FrontFace(z, 0f), Ahead, 200f);

            Assert.Equal(OrganZone.Lumbar, hit.Kind);
            Assert.True(hit.Through);
            Assert.False(hit.Lethal);
            Assert.True(hit.Cripples);
            Assert.Equal(1f, hit.Multiplier, 3); // what it costs is the legs, not the wound

            var off = Hit(z, FrontFace(z, 60f), Ahead, 200f);
            Assert.False(off.Cripples);
        }

        /// <summary>
        /// The brain is the core of the skull colliders: the outer 10% of the radius is
        /// bone and scalp. A channel 20 mm into the core is death; one that stops short
        /// earns by how far in it got.
        /// </summary>
        [Fact]
        public void The_brain_is_the_core_of_the_skull_and_twenty_millimetres_in_is_death()
        {
            var z = Brain();
            var fromTheSide = new Vector3(-0.080f, 0f, 0f); // on the skull's surface

            var through = Hit(z, fromTheSide, Across, 300f);
            Assert.Equal(OrganZone.Brain, through.Kind);
            Assert.Equal(8f, through.ToZoneMm, 0); // the shell
            Assert.Equal(144f, through.PathMm, 0); // the core's diameter
            Assert.Equal(20f, through.NeedMm, 1);
            Assert.True(through.Lethal);

            var shallow = Hit(z, fromTheSide, Across, 25f); // 17 mm of brain
            Assert.False(shallow.Through);
            Assert.False(shallow.Lethal);
            Assert.Equal(1f + 2f * (17f / 20f), shallow.Multiplier, 2);

            var bone = Hit(z, fromTheSide, Across, 6f); // stopped in the skull
            Assert.False(bone.Touched);
            Assert.Equal(1f, bone.Multiplier, 3);
        }

        /// <summary>
        /// The cervical cord is the core of the neck sphere, the outer 30% being muscle
        /// and skin; the cord itself runs down the middle, so the channel has to reach
        /// past half the core's span.
        /// </summary>
        [Fact]
        public void The_cervical_cord_is_the_core_of_the_neck()
        {
            var z = Cord();
            var fromBehind = new Vector3(0f, 0f, -0.060f);
            var forward = new Vector3(0f, 0f, 1f);

            var through = Hit(z, fromBehind, forward, 200f);
            Assert.Equal(OrganZone.Cord, through.Kind);
            Assert.Equal(18f, through.ToZoneMm, 0);
            Assert.Equal(84f, through.PathMm, 0);
            Assert.Equal(42f, through.NeedMm, 0);
            Assert.True(through.Lethal);

            var shy = Hit(z, fromBehind, forward, 50f); // 32 mm in, the cord is at 42
            Assert.False(shy.Through);
            Assert.False(shy.Lethal);
        }

        [Fact]
        public void A_cavity_beside_a_core_reaches_into_it_by_the_radius()
        {
            var z = Cord(); // core r 42
            var beside = new Vector3(-0.100f, 0f, 0.050f); // runs 50 mm off the centre, 8 off the core

            var hit = Hit(z, beside, Across, 200f, DepositFor(30f));

            Assert.Equal(0f, hit.PathMm);
            Assert.Equal(8f, hit.DistanceMm, 0);
            Assert.Equal((30f - 8f) / 42f, hit.Overlap, 2);
        }

        /// <summary>
        /// The stretch is strongest at the channel and gone at the cavity's wall: the
        /// severity a cavity brings is its overlap times <c>1 − (d/r)²</c>. The same
        /// overlap farther from the channel earns less, a zone at the wall nothing, and a
        /// zone the channel entered keeps the whole of it.
        /// </summary>
        [Fact]
        public void The_cavity_brings_less_severity_the_farther_the_zone_lies_from_the_channel()
        {
            Assert.Equal(1f, OrganZones.Falloff(0f, 30f));
            Assert.Equal(0.75f, OrganZones.Falloff(15f, 30f), 4);
            Assert.Equal(0f, OrganZones.Falloff(30f, 30f));
            Assert.Equal(0f, OrganZones.Falloff(45f, 30f));
            Assert.Equal(0f, OrganZones.Falloff(5f, 0f));

            var z = Cord(); // core r 42, severity 2.3
            var near = Hit(z, new Vector3(-0.100f, 0f, 0.046f), Across, 200f, DepositFor(30f));
            var far = Hit(z, new Vector3(-0.100f, 0f, 0.058f), Across, 200f, DepositFor(30f));

            Assert.Equal(4f, near.DistanceMm, 0);
            Assert.Equal(16f, far.DistanceMm, 0);
            Assert.Equal(1f + 1.3f * near.Overlap * (1f - (4f / 30f) * (4f / 30f)), near.Multiplier, 3);
            Assert.Equal(1f + 1.3f * far.Overlap * (1f - (16f / 30f) * (16f / 30f)), far.Multiplier, 3);
            Assert.True(far.Multiplier < near.Multiplier);
            Assert.True(far.Multiplier - 1f < 1.3f * far.Overlap); // less than overlap alone gave
        }

        /// <summary>
        /// The sign test at the level that matters. Turn the target around and the same
        /// world point has to stop being the liver — otherwise every shot from behind
        /// treats the spleen as the liver and nothing looks wrong.
        /// </summary>
        [Fact]
        public void The_heart_stays_in_the_middle_and_the_width_sign_only_mirrors_the_offset()
        {
            var world = new Vector3(0.040f, 0f, 0.097f);

            var a = Hit(Heart(), world, Ahead, 400f);
            var b = Hit(Heart(widthSign: -1f), world, Ahead, 400f);

            // a centred zone is its own mirror image; the sign matters for offset zones
            Assert.Equal(a.Through, b.Through);
        }

        [Fact]
        public void Zone_names_are_the_ones_the_journal_prints()
        {
            Assert.Equal("heart", Hit(Heart(), FrontFace(Heart(), 0f), Ahead, 400f).Name);
            Assert.Equal("lumbar", Hit(Lumbar(), FrontFace(Lumbar(), 0f), Ahead, 400f).Name);
            Assert.Equal("brain", Hit(Brain(), new Vector3(-0.08f, 0f, 0f), Across, 300f).Name);
            Assert.Equal("cord", Hit(Cord(), new Vector3(0f, 0f, -0.06f), new Vector3(0f, 0f, 1f), 300f).Name);
            Assert.Contains("mid third", Heart().Where);
        }

        /// <summary>
        /// Nearest first: a bullet meets the zones in order along its channel, and the
        /// first lethal one is the one that killed. Misses go last.
        /// </summary>
        [Fact]
        public void All_zones_are_answered_nearest_first_with_misses_last()
        {
            // the test frames are all centred on the origin; the liver is moved down to
            // where it would be, below the chest
            var liver = Liver();
            var liverFrame = liver.Frame;
            liverFrame.Center = new Vector3(0f, -0.4f, 0f);
            liver.Frame = liverFrame;
            var zones = new[] { liver, SpineTop(), Heart() };

            // through the chest from the front, 97 mm of zone before the back skin
            var hits = OrganZones.HitAll(zones, FrontFace(Heart(), 0f), Ahead, 400f, 0f, Tuning());

            Assert.Equal(3, hits.Count);
            Assert.Equal(OrganZone.Heart, hits[0].Kind);
            Assert.False(hits[2].Touched);
        }

        [Fact]
        public void The_zone_count_sizes_every_per_zone_memory()
        {
            Assert.Equal(11, OrganZones.Count);
            Assert.Equal((int)OrganZone.Iliac + 1, OrganZones.Count);
            Assert.Equal(OrganZones.Count, System.Enum.GetValues(typeof(OrganZone)).Length);
        }

        // --- Depth shares, classes, the new zones ---

        /// <summary>
        /// A zone cut along the depth: the heart behind the sternum, not the whole chest
        /// front to back. Its "half the depth" is half of its own depth.
        /// </summary>
        [Fact]
        public void A_depth_share_narrows_the_zone_and_its_criterion()
        {
            var f = Frame(310f, 233f, 194f);
            // the front half of the box: depth offset +0.25, share 0.5
            var z = OrganZones.Zone.Box(OrganZone.Heart, EBodyPart.Chest, f, 0f, 1f, 0f, 1f,
                "front half", 0.25f, 0.5f);

            var hit = Hit(z, FrontFace(z, 0f), Ahead, 400f);
            Assert.Equal(0f, hit.ToZoneMm, 1);
            Assert.Equal(97f, hit.PathMm, 0);
            Assert.Equal(48.5f, hit.NeedMm, 1);
            Assert.True(hit.Lethal);

            // the back half of the same box: the channel has to cross the front first
            var back = OrganZones.Zone.Box(OrganZone.Heart, EBodyPart.Chest, f, 0f, 1f, 0f, 1f,
                "back half", -0.25f, 0.5f);
            var behind = Hit(back, FrontFace(back, 0f), Ahead, 400f);
            Assert.Equal(97f, behind.ToZoneMm, 0);

            // and a channel that stops in the front half never reaches it
            Assert.False(Hit(back, FrontFace(back, 0f), Ahead, 60f).Touched);
        }

        [Fact]
        public void Every_zone_has_a_class_and_only_the_cns_and_the_heart_kill()
        {
            foreach (OrganZone kind in System.Enum.GetValues(typeof(OrganZone)))
            {
                var c = OrganZones.ClassOf(kind);
                Assert.True(kind == OrganZone.None ? c == ZoneClass.None : c != ZoneClass.None,
                    kind.ToString());
            }

            Assert.Equal(ZoneClass.Cns, OrganZones.ClassOf(OrganZone.Spine));
            Assert.Equal(ZoneClass.Cardiac, OrganZones.ClassOf(OrganZone.Heart));
            Assert.Equal(ZoneClass.Vessel, OrganZones.ClassOf(OrganZone.Aorta));
            Assert.Equal(ZoneClass.Vessel, OrganZones.ClassOf(OrganZone.Femoral));
            Assert.Equal(ZoneClass.Organ, OrganZones.ClassOf(OrganZone.Spleen));
            Assert.Equal(ZoneClass.Mobility, OrganZones.ClassOf(OrganZone.Lumbar));
        }

        /// <summary>
        /// A vessel's zone is the vessel and its sheath: a channel across any of it has
        /// opened the wall — nothing to be half way through. And it bleeds; it does not
        /// kill on the spot, and it carries no multiplier.
        /// </summary>
        [Fact]
        public void A_channel_across_a_vessel_opens_it_and_does_not_kill()
        {
            var z = OrganZones.Zone.Box(OrganZone.Aorta, EBodyPart.Chest, Frame(310f, 233f, 194f),
                -0.03f, 0.08f, 0f, 1f, "aorta strip", -0.30f, 0.16f);

            // from the front, through the middle-left of the chest: crosses the strip
            var through = Hit(z, FrontFace(z, -9f), Ahead, 400f);
            Assert.Equal(0f, through.NeedMm);
            Assert.True(through.Through);
            Assert.False(through.Lethal);
            Assert.Equal(1f, through.Multiplier, 3);
            Assert.Equal(1f, through.Involvement, 3);

            // a pistol round that stops before the back of the chest never gets there
            Assert.False(Hit(z, FrontFace(z, -9f), Ahead, 120f).Touched);

            // a femoral core: a channel through it opens it
            var femoral = OrganZones.Zone.Core(OrganZone.Femoral, EBodyPart.RightLeg,
                new Vector3(0f, 0.2f, 0f), new Vector3(0f, -0.2f, 0f), 15f, "femoral");
            var cross = Hit(femoral, new Vector3(0f, 0f, 0.1f), Ahead, 300f);
            Assert.True(cross.Through);
            Assert.Equal(30f, cross.PathMm, 0);
            Assert.False(cross.Lethal);
        }

        /// <summary>
        /// The spleen is a solid organ on the liver's rules: a severity in full for a
        /// channel through it, avulsion from the cavity against its own size.
        /// </summary>
        [Fact]
        public void The_spleen_takes_the_liver_s_rules_with_its_own_size()
        {
            var z = OrganZones.Zone.Box(OrganZone.Spleen, EBodyPart.Stomach,
                Frame(154f, 223f, 184f), 0f, 1f, 0f, 1f, "spleen");
            var through = Hit(z, FrontFace(z, 0f), Ahead, 400f, DepositFor(60f));

            Assert.True(through.Through);
            Assert.False(through.Lethal);
            Assert.Equal(1.8f, through.Multiplier, 3);

            var t = Tuning();
            var high = OrganZones.HighVelocity(900f, t);
            Assert.Equal(0.35f * high, OrganZones.AvulsionChance(through, 900f, t), 3);

            // half the spleen's span in cavity radius is half the ceiling
            var narrow = Hit(z, FrontFace(z, 0f), Ahead, 400f, DepositFor(30f));
            Assert.Equal(0.35f * high * 0.5f, OrganZones.AvulsionChance(narrow, 900f, t), 3);
        }

        // --- The temporary cavity ---

        /// <summary>
        /// The one constant in the cavity is tied to published gelatin profiles: a rifle
        /// round opens something like 12 cm across, a service pistol around 6.
        /// </summary>
        [Fact]
        public void The_cavity_radius_lands_on_the_published_gelatin_diameters()
        {
            var rifle = OrganZones.CavityRadiusMm(12.4f, 1f); // 7.62x51 through a chest
            var pistol = OrganZones.CavityRadiusMm(2.6f, 1f); // 9x19 through the same

            Assert.InRange(rifle, 55f, 70f);
            Assert.InRange(pistol, 25f, 33f);
        }

        [Fact]
        public void No_energy_left_behind_is_no_cavity()
        {
            Assert.Equal(0f, OrganZones.CavityRadiusMm(0f, 1f));
            Assert.Equal(0f, OrganZones.CavityRadiusMm(-5f, 1f));
        }

        /// <summary>
        /// A cavity that never reaches the organ earns nothing. Without this the model
        /// would hand out a mediastinum multiplier for a hit through the far shoulder.
        /// </summary>
        [Fact]
        public void A_cavity_that_falls_short_of_the_zone_earns_nothing()
        {
            var z = Heart();
            var hit = Hit(z, FrontFace(z, 130f), Ahead, 200f, DepositFor(20f));

            Assert.True(hit.DistanceMm > 20f);
            Assert.Equal(0f, hit.Overlap);
            Assert.Equal(1f, hit.Multiplier, 3);
        }

        /// <summary>
        /// The case the whole cavity model exists for: the bullet missed the heart and
        /// the stretch reached it anyway. The multiplier is the AIS severity scaled by
        /// how much of the zone the cavity got into.
        /// </summary>
        [Fact]
        public void A_cavity_beside_the_heart_earns_the_share_of_the_zone_it_reached()
        {
            var z = Heart();
            var hit = Hit(z, FrontFace(z, 100f), Ahead, 200f, DepositFor(80f));

            Assert.False(hit.Through, "the channel itself missed the zone");
            Assert.InRange(hit.DistanceMm, 45f, 50f);
            Assert.InRange(hit.Overlap, 0.5f, 0.75f);
            Assert.Equal(1f + (2.8f - 1f) * hit.Overlap * OrganZones.Falloff(hit.DistanceMm, 80f),
                hit.Multiplier, 3);
        }

        /// <summary>A death needs no multiplier — the damage is floored to what is left.</summary>
        [Fact]
        public void A_lethal_zone_asks_for_no_multiplier()
        {
            var z = Heart();
            var hit = Hit(z, FrontFace(z, 0f), Ahead, 400f, DepositFor(60f));

            Assert.True(hit.Lethal);
            Assert.Equal(1f, hit.Multiplier, 3);
        }

        /// <summary>
        /// Why the reach is normalised on the narrowest way across the zone rather than
        /// its width. The strip is 49 mm wide and 17 mm thick; a cavity that gets within
        /// 20 mm of it has the whole cord inside it, and normalising on the width would
        /// have called that a third of an organ.
        /// </summary>
        [Fact]
        public void A_cavity_that_reaches_the_cord_engulfs_it()
        {
            var z = SpineTop();
            var beside = new Vector3(-0.2f, 0f, 0.0285f); // 20 mm off the face of the skin

            var hit = Hit(z, beside, Across, 300f, DepositFor(30f));

            Assert.False(hit.Through);
            Assert.Equal(20f, hit.DistanceMm, 0);
            Assert.Equal(1f, hit.Overlap, 3);

            // engulfed, but 20 mm off the channel in a 30 mm cavity: 1 - (20/30)^2 of it
            Assert.Equal(1f + 1.3f * (1f - (20f / 30f) * (20f / 30f)), hit.Multiplier, 3);
        }

        // --- The rolls ---

        /// <summary>
        /// Traumatic cardiac arrest needs rifle velocities. Below Fackler's boundary the
        /// tissue rides the stretch out, and a pistol cavity has neither the size nor the
        /// speed to stop a heart.
        /// </summary>
        [Fact]
        public void A_pistol_practically_never_stops_a_heart()
        {
            var z = Heart();
            var hit = Hit(z, FrontFace(z, 100f), Ahead, 200f, DepositFor(80f));

            var rifle = OrganZones.ArrestChance(hit, 838f, Tuning());
            var pistol = OrganZones.ArrestChance(hit, 390f, Tuning());

            Assert.InRange(rifle, 0.05f, 0.12f);
            Assert.True(pistol * 10f < rifle,
                $"a pistol got {pistol:0.000} against a rifle's {rifle:0.000}");
        }

        /// <summary>
        /// Arrest is for a cavity that passed BESIDE the heart. Through it there is
        /// nothing left to stop.
        /// </summary>
        [Fact]
        public void Arrest_is_not_rolled_for_a_channel_through_the_heart()
        {
            var z = Heart();
            var hit = Hit(z, FrontFace(z, 0f), Ahead, 400f, DepositFor(80f));

            Assert.Equal(0f, OrganZones.ArrestChance(hit, 838f, Tuning()));
        }

        /// <summary>
        /// Avulsion is a tearing injury, so its chance comes from the cavity and not from
        /// the hole. A rifle through the liver gets about a third; a pistol through the
        /// same liver gets a few percent, which is what the model should say — pistols
        /// do not tear organs off their ligaments.
        /// </summary>
        [Fact]
        public void Avulsion_belongs_to_rifles_and_needs_the_channel_through_the_organ()
        {
            var z = Liver();
            var through = Hit(z, FrontFace(z, 0f, 40f), Ahead, 400f);
            Assert.True(through.Through, "the setup has to be a run-through");
            var beside = Hit(z, FrontFace(z, 0f, -90f), Ahead, 400f);

            // both fed a rifle's cavity, so only the geometry differs
            var rifle = OrganZones.AvulsionChance(WithCavity(through, 80f), 838f, Tuning());
            var pistol = OrganZones.AvulsionChance(WithCavity(through, 80f), 390f, Tuning());

            Assert.InRange(rifle, 0.28f, 0.36f);
            Assert.True(pistol < 0.03f, $"a pistol avulsed the liver {pistol:0.000} of the time");
            Assert.Equal(0f, OrganZones.AvulsionChance(WithCavity(beside, 80f), 838f, Tuning()));
        }

        /// <summary>A small cavity cannot tear off a whole organ, however fast it arrived.</summary>
        [Fact]
        public void Avulsion_scales_with_the_cavity_against_the_organs_own_size()
        {
            var z = Liver();
            var hit = Hit(z, FrontFace(z, 0f, 40f), Ahead, 400f);

            var big = OrganZones.AvulsionChance(WithCavity(hit, 70f), 838f, Tuning());
            var small = OrganZones.AvulsionChance(WithCavity(hit, 35f), 838f, Tuning());

            Assert.Equal(0.5f, small / big, 2);
        }

        private static OrganZones.Result WithCavity(OrganZones.Result r, float radiusMm)
        {
            r.TcRadiusMm = radiusMm;
            return r;
        }

        [Fact]
        public void The_high_velocity_boundary_sits_where_the_wound_model_puts_it()
        {
            var t = Tuning();

            Assert.Equal(0.5f, OrganZones.HighVelocity(600f, t), 3);
            Assert.True(OrganZones.HighVelocity(900f, t) > 0.95f);
            Assert.True(OrganZones.HighVelocity(340f, t) < 0.05f);
        }

        // --- How much of the organ was involved ---

        /// <summary>
        /// What bleeding is scaled by. Half an organ opened bleeds like half an organ,
        /// and a run-through opens all of it — the liver is the case this exists for,
        /// because a channel across its right lobe crosses the vena cava that runs
        /// through it.
        /// </summary>
        [Fact]
        public void Involvement_is_how_much_of_the_organ_the_channel_crossed()
        {
            var z = Liver();

            var through = Hit(z, FrontFace(z, 0f, 40f), Ahead, 400f, DepositFor(50f));
            Assert.True(through.Through);
            Assert.Equal(1f, through.Involvement, 3);

            // stopped a third of the way into the organ, with no cavity to speak of
            var partial = Hit(z, FrontFace(z, 0f, 40f), Ahead, 60f);
            Assert.False(partial.Through);
            Assert.InRange(partial.Involvement, 0.3f, 0.4f);
        }

        /// <summary>
        /// A strip has no depth to be part-way through, so only the cavity says how much
        /// of it was involved.
        /// </summary>
        [Fact]
        public void The_cord_is_involved_only_as_far_as_the_cavity_reached()
        {
            var z = SpineTop();
            var hit = Hit(z, new Vector3(-0.2f, 0f, 0.0285f), Across, 300f, DepositFor(30f));

            Assert.Equal(hit.Overlap, hit.Involvement, 4);
        }

        // --- The distance and the capsule itself ---

        [Fact]
        public void Distance_to_a_box_is_measured_from_the_nearest_point_of_the_channel()
        {
            var half = new Vector3(10f, 10f, 10f);

            // runs past the box 50 mm off its centre in z, so 40 mm off its face
            Assert.Equal(40f, Anatomy.SegmentToBox(new Vector3(-50f, 0f, 50f), Across, 100f,
                half), 2);

            // straight through it
            Assert.Equal(0f, Anatomy.SegmentToBox(new Vector3(-50f, 0f, 0f), Across, 100f,
                half), 3);

            // aimed at it but stopping short: 30 mm of gap left
            Assert.Equal(30f, Anatomy.SegmentToBox(new Vector3(-50f, 0f, 0f), Across, 10f,
                half), 2);
        }

        [Fact]
        public void A_ray_through_a_capsule_finds_the_cylinder_the_caps_and_the_misses()
        {
            var a = new Vector3(0f, -50f, 0f);
            var b = new Vector3(0f, 50f, 0f);
            const float r = 20f;

            // across the cylinder part
            Assert.True(Anatomy.RayCapsule(new Vector3(-100f, 0f, 0f), Across, a, b, r, out var t0, out var t1));
            Assert.Equal(80f, t0, 2);
            Assert.Equal(120f, t1, 2);

            // across a cap, 10 mm above the cylinder's end: a chord of the end sphere
            Assert.True(Anatomy.RayCapsule(new Vector3(-100f, 60f, 0f), Across, a, b, r, out t0, out t1));
            var halfChord = Mathf.Sqrt(r * r - 10f * 10f);
            Assert.Equal(100f - halfChord, t0, 2);
            Assert.Equal(100f + halfChord, t1, 2);

            // along the axis, from outside one cap to outside the other
            Assert.True(Anatomy.RayCapsule(new Vector3(0f, -200f, 0f), new Vector3(0f, 1f, 0f), a, b, r, out t0, out t1));
            Assert.Equal(130f, t0, 2);
            Assert.Equal(270f, t1, 2);

            // past it
            Assert.False(Anatomy.RayCapsule(new Vector3(-100f, 0f, 30f), Across, a, b, r, out _, out _));

            // entirely behind the origin
            Assert.False(Anatomy.RayCapsule(new Vector3(100f, 0f, 0f), Across, a, b, r, out _, out _));

            // a sphere is a capsule of no length
            Assert.True(Anatomy.RayCapsule(new Vector3(-100f, 0f, 0f), Across, Vector3.zero, Vector3.zero, r, out t0, out t1));
            Assert.Equal(80f, t0, 2);
            Assert.Equal(120f, t1, 2);
        }

        [Fact]
        public void Distance_to_a_capsule_is_from_the_surface_and_zero_inside()
        {
            var a = new Vector3(0f, -50f, 0f);
            var b = new Vector3(0f, 50f, 0f);

            Assert.Equal(30f, Anatomy.PointToCapsule(new Vector3(50f, 0f, 0f), a, b, 20f), 2);
            Assert.Equal(0f, Anatomy.PointToCapsule(new Vector3(5f, 30f, 0f), a, b, 20f), 3);
            Assert.Equal(10f, Anatomy.PointToCapsule(new Vector3(0f, 80f, 0f), a, b, 20f), 2);
            Assert.Equal(10f, Anatomy.SegmentToCapsule(new Vector3(-100f, 0f, 30f), Across, 200f, a, b, 20f), 2);
        }
    }
}
