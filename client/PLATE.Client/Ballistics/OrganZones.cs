using System.Collections.Generic;
using EFT;
using UnityEngine;

namespace PLATE.Client.Ballistics
{
    internal enum OrganZone
    {
        None = 0,
        Heart,
        Liver,

        /// <summary>The spinal cord in the thoracic and upper lumbar column — the strips of SpineTop and SpineDown.</summary>
        Spine,

        /// <summary>The lumbar and sacral spine — the strip of PelvisBack. Never lethal.</summary>
        Lumbar,

        /// <summary>The brain — the core of ParietalHead and BackHead.</summary>
        Brain,

        /// <summary>The cervical cord — the core of BackHead and NeckBack.</summary>
        Cord,

        /// <summary>The spleen — the upper lateral back of the left abdomen. Bleeds; never lethal by itself.</summary>
        Spleen,

        /// <summary>The aorta — a strip along the back of the chest, the left abdomen and the upper pelvis. Bleeds; never lethal outright.</summary>
        Aorta,

        /// <summary>The femoral artery — a core running down the thigh from front-medial to back-medial.</summary>
        Femoral,

        /// <summary>The iliac arteries — the lower front of the pelvis either side of the midline.</summary>
        Iliac,
    }

    /// <summary>
    /// What crossing a zone costs, by kind of tissue. The rules are written per class,
    /// not per organ, so a new zone is a row in <see cref="OrganZones.ClassOf"/> rather
    /// than a new branch in the decision.
    /// </summary>
    internal enum ZoneClass
    {
        None = 0,

        /// <summary>Brain, cervical and thoracic cord: through is death.</summary>
        Cns,

        /// <summary>The heart: death by depth, and traumatic arrest from a cavity beside it.</summary>
        Cardiac,

        /// <summary>A great vessel: opened by any channel across it, it bleeds — it does not kill on the spot.</summary>
        Vessel,

        /// <summary>A solid organ: bleeds by how much of it was involved, and can be avulsed.</summary>
        Organ,

        /// <summary>The lumbar spine: crossing it costs mobility, not life.</summary>
        Mobility,
    }

    /// <summary>
    /// Organs as shares of the hitboxes the game already has — see docs/MODEL.md, "Hitbox
    /// anatomy". No new geometry: a box zone is a box narrowed along its width and its
    /// height, a core zone is a capsule or sphere with a smaller radius. The zones of a
    /// body are built once per hit from its flesh colliders
    /// (<see cref="BodyZoneSet"/>) and the channel is run against every one of them from
    /// wherever it entered the flesh — so a round through the orbit is tested against
    /// the brain, a round through a plate against the liver behind it, and the collider
    /// it happened to enter decides nothing by itself.
    ///
    /// What decides a direct hit is how far the channel runs INSIDE the zone against the
    /// zone's own criterion: half its depth for the heart and the liver (AAST — a
    /// tangential wound of the myocardium is survivable, a perforated ventricle is not),
    /// the full thickness for a spine strip, a set depth into the brain, half the span of
    /// the cord's core.
    ///
    /// Pure geometry — no Unity objects beyond Vector3, so the arithmetic is checkable
    /// without a game.
    /// </summary>
    internal static class OrganZones
    {
        /// <summary>Number of zone kinds, None included — sizes the per-shot memories.</summary>
        public const int Count = 11;

        /// <summary>A zone in world space: a share of a box, or the core of a capsule.</summary>
        internal struct Zone
        {
            public OrganZone Kind;

            /// <summary>Whose pool the zone's collider belongs to.</summary>
            public EBodyPart Part;

            /// <summary>How it was recognised — goes in the journal so a misplaced zone is visible.</summary>
            public string Where;

            public bool IsCore;

            // box zones
            public Anatomy.Frame Frame;

            /// <summary>Centre offset along the width axis, as a fraction of the box width.</summary>
            public float WidthOffset;

            /// <summary>Share of the box width the zone takes up.</summary>
            public float WidthShare;

            /// <summary>Centre offset along the height axis (+ up), as a fraction of the box height.</summary>
            public float HeightOffset;

            /// <summary>Share of the box height the zone takes up.</summary>
            public float HeightShare;

            /// <summary>Centre offset along the depth axis (+ out of the chest), as a fraction of the box depth.</summary>
            public float DepthOffset;

            /// <summary>Share of the box depth the zone takes up.</summary>
            public float DepthShare;

            // core zones: the capsule's segment in world metres and its radius in mm
            public Vector3 CoreA;
            public Vector3 CoreB;
            public float CoreRadiusMm;

            public static Zone Box(OrganZone kind, EBodyPart part, in Anatomy.Frame frame,
                float widthOffset, float widthShare, float heightOffset, float heightShare,
                string where, float depthOffset = 0f, float depthShare = 1f)
            {
                return new Zone
                {
                    Kind = kind,
                    Part = part,
                    Frame = frame,
                    WidthOffset = widthOffset,
                    WidthShare = widthShare,
                    HeightOffset = heightOffset,
                    HeightShare = heightShare,
                    DepthOffset = depthOffset,
                    DepthShare = depthShare,
                    Where = where,
                };
            }

            public static Zone Core(OrganZone kind, EBodyPart part, Vector3 a, Vector3 b,
                float radiusMm, string where)
            {
                return new Zone
                {
                    Kind = kind,
                    Part = part,
                    IsCore = true,
                    CoreA = a,
                    CoreB = b,
                    CoreRadiusMm = radiusMm,
                    Where = where,
                };
            }
        }

        /// <summary>Constants of the cavity and the zone severities.</summary>
        internal struct Tuning
        {
            /// <summary>Radial strength of tissue, MPa — the one constant the cavity radius rests on.</summary>
            public float TissueStrengthMPa;

            /// <summary>Severity of each zone against one lobe of lung, from the AIS squares.</summary>
            public float KHeart;

            public float KLiver;
            public float KSpine;
            public float KBrain;
            public float KSpleen;

            /// <summary>Channel inside the brain's core that is death, mm.</summary>
            public float BrainLethalMm;

            /// <summary>Chance ceiling of traumatic cardiac arrest from a cavity that missed the heart.</summary>
            public float ArrestChance;

            /// <summary>Chance ceiling of avulsing the liver.</summary>
            public float AvulsionChance;

            /// <summary>Half the liver's span, mm — how big a cavity has to be to tear it off.</summary>
            public float LiverRadiusMm;

            /// <summary>Half the spleen's span, mm — the same for its hilum.</summary>
            public float SpleenRadiusMm;

            /// <summary>
            /// Share of a spine strip's thickness a channel has to cross for the column
            /// to count as crossed. A ray that clips a corner of the strip runs a millimetre
            /// of it; that is a graze of the bone, not a transected cord.
            /// </summary>
            public float StripCrossShare;

            /// <summary>Centre of the high-velocity sigmoid, m/s (the wound model's own).</summary>
            public float VelocityCenter;

            /// <summary>Width of that sigmoid, m/s.</summary>
            public float VelocityWidth;
        }

        /// <summary>What the channel did to the zone.</summary>
        internal struct Result
        {
            public OrganZone Kind;
            public EBodyPart Part;
            public string Where;

            /// <summary>Channel length inside the zone, mm.</summary>
            public float PathMm;

            /// <summary>What that had to beat, mm.</summary>
            public float NeedMm;

            /// <summary>Distance from the entry point to where the zone starts, mm.</summary>
            public float ToZoneMm;

            /// <summary>The depth criterion is met.</summary>
            public bool Through;

            /// <summary>And this zone dies of it.</summary>
            public bool Lethal;

            /// <summary>The zone was gone through and what it costs is mobility, not life (the lumbar spine).</summary>
            public bool Cripples;

            /// <summary>Radius of the temporary cavity around the channel, mm.</summary>
            public float TcRadiusMm;

            /// <summary>How close the channel came to the zone, mm — zero when it went through.</summary>
            public float DistanceMm;

            /// <summary>Share of the zone the cavity reaches into, 0..1.</summary>
            public float Overlap;

            /// <summary>Damage multiplier this zone earns.</summary>
            public float Multiplier;

            /// <summary>
            /// How much of the organ this meeting involved, 0..1 — the larger of what the
            /// channel crossed of its depth and what the cavity reached into it. What
            /// bleeding is scaled by: half an organ opened bleeds like half an organ.
            /// </summary>
            public float Involvement;

            /// <summary>The channel at least touched the zone or the cavity reached it.</summary>
            public bool Touched => PathMm > 0f || Overlap > 0f;

            public string Name => Kind.ToString().ToLowerInvariant();
        }

        /// <summary>
        /// Runs the channel through one zone. Always answers — a channel that misses the
        /// zone comes back with Through false and the distance it passed at, because
        /// "the zone was not touched" and "there is no zone here" are different answers
        /// and the journal has to tell them apart.
        /// </summary>
        /// <param name="entryWorld">Where the projectile entered the flesh.</param>
        /// <param name="dirWorld">Direction of travel.</param>
        /// <param name="channelMm">How far the projectile gets in tissue from that entry.</param>
        /// <param name="dEdxJPerMm">Energy the projectile leaves per mm of that path.</param>
        /// <param name="zoneShiftMm">Where this body's organs sit against the rig's, mm
        /// along the width — one skeleton, many people. Box zones only.</param>
        public static Result Hit(in Zone zone, Vector3 entryWorld, Vector3 dirWorld,
            float channelMm, float dEdxJPerMm, in Tuning tuning, float zoneShiftMm = 0f)
        {
            var result = new Result
            {
                Kind = zone.Kind,
                Part = zone.Part,
                Where = zone.Where,
                Multiplier = 1f,
                TcRadiusMm = CavityRadiusMm(dEdxJPerMm, tuning.TissueStrengthMPa),
            };

            bool crossed;
            float enter, exit, halfSpanMm, depthMm;

            if (zone.IsCore)
            {
                // the core in millimetres about its own first end
                var a = Vector3.zero;
                var b = (zone.CoreB - zone.CoreA) * 1000f;
                var origin = (entryWorld - zone.CoreA) * 1000f;
                var dir = dirWorld.sqrMagnitude > 1e-12f ? dirWorld.normalized : Vector3.forward;
                var r = zone.CoreRadiusMm;

                var reach = (origin - 0.5f * b).magnitude + 0.5f * b.magnitude + r;
                var travelled = Mathf.Max(Mathf.Min(channelMm, reach), 0f);
                result.DistanceMm = Anatomy.SegmentToCapsule(origin, dir, travelled, a, b, r);
                halfSpanMm = Mathf.Max(r, 1f);
                depthMm = 2f * r;
                crossed = Anatomy.RayCapsule(origin, dir, a, b, r, out enter, out exit);
            }
            else
            {
                var frame = zone.Frame;
                var origin = Anatomy.ToFrameMm(frame, entryWorld);
                var dir = Anatomy.DirInFrame(frame, dirWorld);

                // the zone is the same box narrowed along width and height and slid; moving
                // the origin the other way is the same thing and keeps the box centred. The
                // per-shot shift rides along with it, so a hit at the edge of a zone becomes
                // a probability instead of a step at a box boundary.
                origin.x -= zone.WidthOffset * frame.WidthMm + zoneShiftMm;
                origin.y -= zone.HeightOffset * frame.HeightMm;
                origin.z -= zone.DepthOffset * frame.DepthMm;
                var half = new Vector3(frame.HalfMm.x * zone.WidthShare,
                    frame.HalfMm.y * zone.HeightShare, frame.HalfMm.z * zone.DepthShare);

                var travelled = Mathf.Max(Mathf.Min(channelMm, Reach(origin, dir, half)), 0f);
                result.DistanceMm = Anatomy.SegmentToBox(origin, dir, travelled, half);

                // How far the cavity has to reach to have the whole zone inside it: the
                // narrowest way across it. Not the width — a spine strip is 49 mm wide and
                // 17 mm thick, and it is the 17 that a cavity has to sweep to engulf it.
                halfSpanMm = Mathf.Max(Mathf.Min(half.x, Mathf.Min(half.y, half.z)), 1f);
                depthMm = 2f * half.z; // the zone's own depth: the heart is not the chest
                crossed = Anatomy.RayBox(origin, dir, half, out enter, out exit);
            }

            result.Overlap = Mathf.Clamp01((result.TcRadiusMm - result.DistanceMm) / halfSpanMm);

            if (!crossed)
            {
                result.NeedMm = Criterion(zone.Kind, depthMm, 0f, tuning);

                // how much of the stretch is left where the zone begins: the channel is
                // the cavity's axis, and the farther the zone lies from it the less of the
                // organ's severity the stretch brings (see Falloff)
                result.Multiplier = Reached(zone.Kind, tuning,
                    result.Overlap * Falloff(result.DistanceMm, result.TcRadiusMm));

                // the channel went past, so whatever of the organ was involved was
                // reached by the cavity and by nothing else
                result.Involvement = result.Overlap;
                return result;
            }

            var tEnter = Mathf.Max(enter, 0f);
            var span = Mathf.Max(exit - tEnter, 0f); // what the geometry offers
            var path = Mathf.Max(Mathf.Min(exit, channelMm) - tEnter, 0f); // what the bullet takes

            result.ToZoneMm = tEnter;
            result.PathMm = path;
            result.NeedMm = Criterion(zone.Kind, depthMm, span, tuning);

            // A spine strip is the exception the thickness buys us: it is 13-50 mm of
            // collider standing for the column, and a channel that crosses a set share of
            // its thickness has gone through the cord — whether it then came out the far
            // side or stopped in the bone. A corner clipped for a millimetre has not. The
            // other kinds are a depth to beat.
            result.Through = IsStrip(zone.Kind)
                ? path > 0f && path >= result.NeedMm - 0.01f
                : path > result.NeedMm;

            // The liver's outcome is not death by itself — avulsion is what the autopsy
            // series calls unsurvivable, and that is a roll, not a geometry test. The
            // lumbar spine ends below the cord: what it costs is mobility. A great vessel
            // opened is a bleed, and the bleed is what kills — in tens of seconds, not now.
            result.Lethal = result.Through && IsLethalKind(zone.Kind);
            result.Cripples = result.Through && ClassOf(zone.Kind) == ZoneClass.Mobility;

            // A channel that went through the organ has already done the worst the
            // multiplier describes; one that only stretched it gets the share it reached.
            // The brain is the exception: its "through" is death, so a channel into it
            // that stopped short earns by how far in it got, not only by the cavity —
            // 17 mm of brain is not nothing.
            var reached = zone.Kind == OrganZone.Brain
                ? Mathf.Max(result.Overlap, Mathf.Clamp01(path / Mathf.Max(result.NeedMm, 1f)))
                : result.Overlap;
            result.Multiplier = result.Lethal ? 1f
                : result.Through ? K(zone.Kind, tuning)
                : Reached(zone.Kind, tuning, reached);

            // A strip has no depth to be part-way through, so only the cavity says how
            // much of it was involved. For the others, a channel across half the organ's
            // depth involves half of it, and going through involves all of it.
            result.Involvement = IsStrip(zone.Kind)
                ? result.Overlap
                : result.Through
                    ? 1f
                    : Mathf.Max(result.Overlap,
                        Mathf.Clamp01(result.PathMm / Mathf.Max(2f * result.NeedMm, 1f)));
            return result;
        }

        /// <summary>
        /// Every zone of a body against one channel, nearest first — the order a bullet
        /// meets them in, so the first lethal one is the one that killed. Misses come
        /// last, by how far they passed.
        /// </summary>
        public static List<Result> HitAll(IList<Zone> zones, Vector3 entryWorld,
            Vector3 dirWorld, float channelMm, float dEdxJPerMm, in Tuning tuning,
            float zoneShiftMm = 0f)
        {
            var results = new List<Result>(zones.Count);
            foreach (var z in zones)
            {
                results.Add(Hit(z, entryWorld, dirWorld, channelMm, dEdxJPerMm, tuning, zoneShiftMm));
            }

            results.Sort((x, y) =>
            {
                var xHit = x.PathMm > 0f;
                var yHit = y.PathMm > 0f;
                if (xHit != yHit)
                {
                    return xHit ? -1 : 1;
                }

                return xHit
                    ? x.ToZoneMm.CompareTo(y.ToZoneMm)
                    : x.DistanceMm.CompareTo(y.DistanceMm);
            });
            return results;
        }

        private static bool IsStrip(OrganZone kind)
        {
            return kind == OrganZone.Spine || kind == OrganZone.Lumbar;
        }

        private static bool IsLethalKind(OrganZone kind)
        {
            var c = ClassOf(kind);
            return c == ZoneClass.Cns || c == ZoneClass.Cardiac;
        }

        /// <summary>What crossing this kind of zone costs — see <see cref="ZoneClass"/>.</summary>
        public static ZoneClass ClassOf(OrganZone kind)
        {
            switch (kind)
            {
                case OrganZone.Brain:
                case OrganZone.Cord:
                case OrganZone.Spine: return ZoneClass.Cns;
                case OrganZone.Heart: return ZoneClass.Cardiac;
                case OrganZone.Aorta:
                case OrganZone.Femoral:
                case OrganZone.Iliac: return ZoneClass.Vessel;
                case OrganZone.Liver:
                case OrganZone.Spleen: return ZoneClass.Organ;
                case OrganZone.Lumbar: return ZoneClass.Mobility;
                default: return ZoneClass.None;
            }
        }

        /// <summary>
        /// Radius of the temporary cavity, mm. The channel drives tissue radially until
        /// the work spent equals the energy given up over that length:
        /// dE/dx = pi r^2 sigma. One constant, tied to published cavity diameters —
        /// 7.62x51 comes out near 60 mm of radius, 9x19 near 30.
        /// </summary>
        public static float CavityRadiusMm(float dEdxJPerMm, float sigmaMPa)
        {
            if (dEdxJPerMm <= 0f || sigmaMPa <= 0f)
            {
                return 0f;
            }

            return Mathf.Sqrt(1000f * dEdxJPerMm / (Mathf.PI * sigmaMPa));
        }

        /// <summary>
        /// Traumatic cardiac arrest: a cavity that passed beside the heart rather than
        /// through it can still stop it. Needs rifle velocities — a pistol's cavity is
        /// small and slow, and the heart rides it out.
        /// </summary>
        public static float ArrestChance(in Result r, float velocity, in Tuning t)
        {
            if (r.Kind != OrganZone.Heart || r.Through || r.Overlap <= 0f)
            {
                return 0f;
            }

            return t.ArrestChance * r.Overlap * HighVelocity(velocity, t);
        }

        /// <summary>
        /// Avulsion: the ligaments and hepatic veins tearing, which is what the autopsy
        /// series lists as unsurvivable — not a through-and-through. That is damage by
        /// stretching, and the liver has the worst tolerance of it of any organ: dense,
        /// friable, and it does not give. So the chance comes from the cavity, not the
        /// channel.
        /// </summary>
        public static float AvulsionChance(in Result r, float velocity, in Tuning t)
        {
            var radius = r.Kind == OrganZone.Liver ? t.LiverRadiusMm
                : r.Kind == OrganZone.Spleen ? t.SpleenRadiusMm
                : 0f;
            if (!r.Through || radius <= 0f)
            {
                return 0f;
            }

            return t.AvulsionChance * HighVelocity(velocity, t) *
                   Mathf.Min(1f, r.TcRadiusMm / radius);
        }

        /// <summary>Fackler's high-velocity boundary: below it tissue absorbs the stretch elastically.</summary>
        public static float HighVelocity(float velocity, in Tuning t)
        {
            var width = Mathf.Max(t.VelocityWidth, 1f);
            return 1f / (1f + Mathf.Exp(-(velocity - t.VelocityCenter) / width));
        }

        private static float K(OrganZone kind, in Tuning t)
        {
            switch (kind)
            {
                case OrganZone.Heart: return t.KHeart;
                case OrganZone.Liver: return t.KLiver;
                case OrganZone.Spine:
                case OrganZone.Cord: return t.KSpine;
                case OrganZone.Brain: return t.KBrain;
                case OrganZone.Spleen: return t.KSpleen;
                // a vessel's cost is the bleed, and the lumbar spine's the legs (paralysis):
                // neither is a multiplier on the wound
                default: return 1f;
            }
        }

        private static float Reached(OrganZone kind, in Tuning t, float overlap)
        {
            return 1f + (K(kind, t) - 1f) * Mathf.Clamp01(overlap);
        }

        /// <summary>
        /// What the stretch still does at <paramref name="distanceMm"/> from the channel,
        /// as a share of what it does on the channel: <c>1 − (d/r)²</c>, one on the channel,
        /// none at the cavity's wall <paramref name="cavityRadiusMm"/>. The tissue nearest
        /// the bullet is driven farthest; a zone the cavity only grazes at its edge is
        /// barely moved. A zone the channel entered is at distance zero and keeps all of it.
        /// </summary>
        public static float Falloff(float distanceMm, float cavityRadiusMm)
        {
            if (!(cavityRadiusMm > 0f))
            {
                return 0f;
            }

            var share = Mathf.Max(distanceMm, 0f) / cavityRadiusMm;
            return Mathf.Clamp01(1f - share * share);
        }

        /// <summary>
        /// How far along the ray it is still worth measuring: past the far side of the
        /// zone the distance only grows, and a channel a metre long would otherwise drag
        /// the search out into the open.
        /// </summary>
        private static float Reach(Vector3 origin, Vector3 dir, Vector3 half)
        {
            var span = new Vector3(Mathf.Abs(origin.x) + half.x, Mathf.Abs(origin.y) + half.y,
                Mathf.Abs(origin.z) + half.z);
            return span.magnitude;
        }

        /// <summary>
        /// What the channel inside the zone has to beat. Heart and liver: half the zone's
        /// depth. A strip: a share of its thickness (the skin's own depth). The brain: a set depth into
        /// the core — a skull defeated and the bullet into the substance. The cervical
        /// cord: half the span of the core along the ray, which is where the cord itself
        /// runs. A vessel: nothing — its zone is the vessel and its sheath, and a channel
        /// that crosses any of it has opened the wall.
        /// </summary>
        private static float Criterion(OrganZone kind, float depthMm, float spanMm, in Tuning t)
        {
            if (ClassOf(kind) == ZoneClass.Vessel)
            {
                return 0f;
            }

            switch (kind)
            {
                case OrganZone.Spine:
                case OrganZone.Lumbar: return depthMm * Mathf.Clamp01(t.StripCrossShare);
                case OrganZone.Brain: return t.BrainLethalMm;
                case OrganZone.Cord: return spanMm * 0.5f;
                default: return depthMm * 0.5f;
            }
        }

        // --- Raid tally ---
        //
        // A mechanic that sometimes kills outright cannot be judged by feel, and the
        // per-hit lines are too many to count by hand. The design has a target for these
        // numbers — 35% of deaths at the moment of the hit against 52% over the minutes
        // that follow — and this is where it gets checked.

        private static readonly int[] Touched = new int[Count];
        private static readonly int[] Through = new int[Count];
        private static readonly int[] Lethal = new int[Count];
        private static readonly int[] Multiplied = new int[Count];
        private static readonly int[] Rolled = new int[Count];
        private static readonly int[] RollsFired = new int[Count];
        private static int _central;

        /// <summary>
        /// Counts organs, not collider boxes. One organ can be several zones — the brain
        /// is two cores, the cord two strips and a core — so the caller says which of
        /// these is the first time this shot did it, and a projectile crossing the same
        /// organ twice counts once.
        /// </summary>
        public static void Tally(OrganZone kind, bool touched, bool through, bool lethal)
        {
            var i = (int)kind;
            if (i <= 0 || i >= Touched.Length)
            {
                return;
            }

            if (touched)
            {
                Touched[i]++;
            }

            if (through)
            {
                Through[i]++;
            }

            if (lethal)
            {
                Lethal[i]++;
            }
        }

        /// <summary>A zone that raised the damage of a hit.</summary>
        public static void TallyMultiplier(OrganZone kind)
        {
            Bump(Multiplied, kind);
        }

        /// <summary>
        /// A roll made and how it came out. Both, always: a mechanic with a probability
        /// in it cannot be judged from the times it fired, and a rate is the only way to
        /// tell a chance that is too high from one that simply got asked a lot.
        /// </summary>
        public static void TallyRoll(OrganZone kind, bool fired)
        {
            Bump(Rolled, kind);
            if (fired)
            {
                Bump(RollsFired, kind);
            }
        }

        /// <summary>A lethal zone outside the chest and head pools that had to reach the chest.</summary>
        public static void TallyCentral()
        {
            _central++;
        }

        private static void Bump(int[] counter, OrganZone kind)
        {
            var i = (int)kind;
            if (i > 0 && i < counter.Length)
            {
                counter[i]++;
            }
        }

        public static IEnumerable<string> Report()
        {
            yield return "-- organ zones      entered   deep  fatal   xN   rolls (fired)";
            for (var i = 1; i < Touched.Length; i++)
            {
                yield return $"  {((OrganZone)i).ToString().ToLowerInvariant(),-16}" +
                             $"{Touched[i],5} {Through[i],6} {Lethal[i],6} {Multiplied[i],4} " +
                             $"{Rolled[i],7} ({RollsFired[i]})";
            }

            yield return $"  central damage dealt to the chest: {_central}";
        }

        public static void ResetTally()
        {
            for (var i = 0; i < Touched.Length; i++)
            {
                Touched[i] = 0;
                Through[i] = 0;
                Lethal[i] = 0;
                Multiplied[i] = 0;
                Rolled[i] = 0;
                RollsFired[i] = 0;
            }

            _central = 0;
        }
    }
}
