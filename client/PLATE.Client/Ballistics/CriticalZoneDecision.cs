using System.Collections.Generic;
using EFT;
using UnityEngine;

namespace PLATE.Client.Ballistics
{
    /// <summary>
    /// What a shot has already done to each organ — the per-shot memory the decision
    /// reads and writes. <see cref="ShotSpread"/> is the real one; a test hands in its own.
    /// </summary>
    internal interface IZoneMemory
    {
        bool FirstTouch(int zone);

        bool FirstThrough(int zone);

        bool FirstLethal(int zone);

        float RollFor(int zone, out bool fresh);

        float BleedTopUp(int zone, float mlSec);
    }

    /// <summary>How a lethal zone killed.</summary>
    internal enum LethalCause
    {
        None = 0,
        Geometry,
        Arrest,
        Avulsion,
    }

    /// <summary>
    /// What the zones of one hit decided — see docs/MODEL.md, "Hitbox anatomy" and
    /// "Organs". The rules that used to live inside the patch, moved out so they can be
    /// read and tested without a game: <see cref="Decide"/> takes the zones the channel
    /// met (<see cref="OrganZones.HitAll"/>), the shot's memory and the switches, and
    /// answers with what to do; the patch layer only does it. Nothing here touches a
    /// health controller, a blood state or a journal.
    /// </summary>
    internal sealed class CriticalZoneDecision
    {
        /// <summary>The switches and rates the decision needs from outside.</summary>
        internal struct Options
        {
            /// <summary>This target's organs are critical (section 7 for the player).</summary>
            public bool CritsOn;

            /// <summary>The internal-bleed side of the blood system is running.</summary>
            public bool BloodOn;

            /// <summary>A lumbar lesion paralyses this target (its category's switch).</summary>
            public bool ParalysisOn;

            /// <summary>The pool this wound lands in — a multiplier on another pool's damage is not one.</summary>
            public EBodyPart Pool;

            /// <summary>Impact velocity, m/s — the rolls scale with the high-velocity sigmoid.</summary>
            public float Velocity;

            /// <summary>Bleed rate of an opened liver at resting pressure, ml/s.</summary>
            public float OrganBleedMlSec;

            /// <summary>What a spleen torn at the hilum bleeds, ml/s — its artery opened up.</summary>
            public float SpleenHilumMlSec;

            /// <summary>Share of the hilum's rate an opened spleen bleeds at.</summary>
            public float SpleenBleedShare;

            /// <summary>What an opened aorta or a cardiac wound bleeds, ml/s: the cardiac output.</summary>
            public float AortaBleedMlSec;

            /// <summary>Blood that can go before death, ml — for the journal's "dead in N s".</summary>
            public float ToEmptyMl;
        }

        /// <summary>A bleed the hit opened.</summary>
        internal struct Bleed
        {
            public OrganZone Kind;

            /// <summary>The pool the vessel or organ lives in — not the collider that was entered.</summary>
            public EBodyPart Part;

            /// <summary>Internal bleed to add, ml/s. Zero for an external artery.</summary>
            public float ExtraMlSec;

            /// <summary>An artery a tourniquet can reach: the heavy bleed of this wound runs at the arterial rate.</summary>
            public bool External;

            /// <summary>How the internal bleed stops: a vessel (aorta, heart) or a torn organ.</summary>
            public Blood.WoundClass Class;
        }

        /// <summary>A lethal zone: the damage is floored to what the part has left — the
        /// zone's own part, see <see cref="LethalElsewhere"/>.</summary>
        public bool Lethal;

        public LethalCause Cause;

        /// <summary>The zone that killed, when <see cref="Lethal"/>.</summary>
        public OrganZones.Result LethalHit;

        /// <summary>
        /// The lethal zone lies in another part than the one the wound is charged to —
        /// colliders overlap, so a channel inside one part's chord can already be inside
        /// the next part's zone (the neck's NeckBack and the skull's brain core). The entry
        /// wound stays what it is; the death is delivered to the zone's own part.
        /// </summary>
        public bool LethalElsewhere;

        /// <summary>The severity multiplier for this wound's pool, 1 when none applies.</summary>
        public float Multiplier = 1f;

        public OrganZone MultiplierZone;

        /// <summary>The multiplier's zone was crossed by the channel, not only reached by the cavity.</summary>
        public bool MultiplierDirect;

        public readonly List<Bleed> Bleeds = new List<Bleed>();

        /// <summary>
        /// The lumbar spine was crossed for the first time by this shot and this target
        /// can be paralysed: the legs are gone. Never a fracture — a fracture is a broken
        /// bone, and the bone broken here is the spine.
        /// </summary>
        public bool Paralyse;

        /// <summary>
        /// A zone did something to this hit that cannot wait: it killed, a channel went
        /// through one, or a roll fired. Read by the damage lag (docs/MODEL.md,
        /// "Stopping power latency").
        /// </summary>
        public bool NoLag;

        /// <summary>The organ the ledger shows for this hit — the last one that changed it.</summary>
        public OrganZone Organ;

        /// <summary>
        /// That organ was struck by the channel itself; false when only the temporary
        /// cavity reached it (a multiplier by overlap, a cardiac arrest beside the heart).
        /// The ledger shows the two apart.
        /// </summary>
        public bool OrganDirect;

        /// <summary>Journal lines, in the order the zones were met.</summary>
        public readonly List<string> Log = new List<string>();

        /// <summary>
        /// Walks the zones nearest first. The first lethal one ends the walk — what lies
        /// behind a fatal wound changes nothing — and everything before it has already
        /// opened its bleeds.
        /// </summary>
        public static CriticalZoneDecision Decide(IList<OrganZones.Result> hits,
            IZoneMemory memory, in OrganZones.Tuning tuning, in Options options)
        {
            var d = new CriticalZoneDecision();

            foreach (var hit in hits)
            {
                if (!hit.Touched)
                {
                    continue; // passed clear of it: eight silent lines a hit is noise
                }

                // counted per organ rather than per zone: the brain is two cores and the
                // cord two strips and a core, and one bullet through one brain is one
                var zone = (int)hit.Kind;
                OrganZones.Tally(hit.Kind,
                    touched: memory.FirstTouch(zone),
                    through: hit.Through && memory.FirstThrough(zone),
                    lethal: hit.Lethal && memory.FirstLethal(zone));

                if (hit.Through)
                {
                    d.NoLag = true;
                }

                var head = $"  ZONE {hit.Name} ({hit.Where}): PC {hit.PathMm:0}/{hit.NeedMm:0} mm" +
                           (hit.ToZoneMm > 1f ? $" from {hit.ToZoneMm:0} mm in" : "") +
                           (hit.Through ? " deep" : "");

                // section 7: this target's organs deposit ordinary flesh damage and nothing
                // more. The zone was still resolved and is still reported, and an opened
                // organ still bleeds — that is the bleeding chance, not this switch.
                if (!options.CritsOn)
                {
                    d.Log.Add(head + " -> crits off for this target");
                    if (hit.Through)
                    {
                        d.NoteOrgan(hit, options, true); // opened all the same, only not critical
                    }

                    d.OpenBleed(hit, memory, options, false);
                    continue;
                }

                if (hit.Lethal)
                {
                    d.Log.Add(head + " -> LETHAL");
                    d.Kill(hit, LethalCause.Geometry, options);
                    return d;
                }

                d.Log.Add(head + (hit.Through ? "" : " -> no") +
                          $", TC r={hit.TcRadiusMm:0} mm at {hit.DistanceMm:0} mm, " +
                          $"overlap {hit.Overlap:0.00}");

                // --- the rolls, and either of them can still end it ---

                var arrest = OrganZones.ArrestChance(hit, options.Velocity, tuning);
                if (arrest > 0f && d.Roll(memory, hit.Kind, arrest, "arrest"))
                {
                    d.Log.Add("    -> LETHAL (traumatic cardiac arrest)");
                    OrganZones.Tally(hit.Kind, false, false, memory.FirstLethal(zone));
                    d.Kill(hit, LethalCause.Arrest, options);
                    return d;
                }

                // A liver torn off its ligaments and veins is what the autopsy series
                // calls unsurvivable. A spleen torn at its hilum opens the splenic artery
                // and vein where they leave the trunk: a bleed at the liver's rate, not a
                // death on the spot.
                var fullRate = false;
                var avulsion = OrganZones.AvulsionChance(hit, options.Velocity, tuning);
                if (avulsion > 0f && d.Roll(memory, hit.Kind, avulsion, "avulsion"))
                {
                    if (hit.Kind == OrganZone.Liver)
                    {
                        d.Log.Add("    -> LETHAL (liver avulsed)");
                        OrganZones.Tally(hit.Kind, false, false, memory.FirstLethal(zone));
                        d.Kill(hit, LethalCause.Avulsion, options);
                        return d;
                    }

                    d.Log.Add($"    -> {hit.Name} avulsed: hilum torn, bleeding at the full organ rate");
                    fullRate = true;
                }

                if (hit.Through)
                {
                    d.NoteOrgan(hit, options, true);
                }

                // the lumbar spine: crossed, and what it costs is the legs
                if (hit.Cripples && memory.FirstThrough(zone + OrganZones.Count))
                {
                    d.Paralyse = options.ParalysisOn;
                    d.Log.Add(options.ParalysisOn
                        ? "    -> lumbar spine crossed: paralysed"
                        : "    -> lumbar spine crossed: paralysis off for this target");
                }

                if (hit.Multiplier > 1.001f)
                {
                    if (hit.Part == options.Pool)
                    {
                        if (hit.Multiplier > d.Multiplier)
                        {
                            d.Multiplier = hit.Multiplier;
                            d.MultiplierZone = hit.Kind;
                            d.MultiplierDirect = hit.Through;
                        }
                    }
                    else
                    {
                        d.Log.Add(
                            $"    x{hit.Multiplier:0.00} not applied: a {hit.Part} zone, the wound is {options.Pool}'s");
                    }
                }

                d.OpenBleed(hit, memory, options, fullRate);
            }

            if (d.Multiplier > 1.001f)
            {
                OrganZones.TallyMultiplier(d.MultiplierZone);
                d.Organ = d.MultiplierZone;
                d.OrganDirect = d.MultiplierDirect;
            }

            return d;
        }

        private void Kill(in OrganZones.Result hit, LethalCause cause, in Options o)
        {
            Lethal = true;
            Cause = cause;
            LethalHit = hit;
            LethalElsewhere = hit.Part != o.Pool;

            // an arrest is the cavity beside the heart; geometry and avulsion need the channel
            NoteOrgan(hit, o, cause != LethalCause.Arrest);
            NoLag = true;
        }

        /// <summary>
        /// The organ goes on this hit's row only when it is in the part the wound is
        /// charged to: a brain reached along a chest channel is the head's row, and a
        /// chest row that says "brain" while the head stays whole reads as a lie.
        /// </summary>
        private void NoteOrgan(in OrganZones.Result hit, in Options o, bool direct)
        {
            if (hit.Part == o.Pool)
            {
                Organ = hit.Kind;
                OrganDirect = direct;
            }
        }

        /// <summary>
        /// One draw per organ per shot, tested against every meeting with that organ.
        ///
        /// A bullet that walks through both RibcageUp boxes is still one bullet, so it
        /// does not get two rolls. But it must not be judged on the first meeting either:
        /// clipping the edge of the heart at 1% and then crossing it at 13% has to come
        /// out at 13. Keeping the number and re-testing it does exactly that —
        /// P(u &lt; a) then P(u &lt; b) on one u is P(u &lt; max(a, b)).
        /// </summary>
        private bool Roll(IZoneMemory memory, OrganZone kind, float chance, string what)
        {
            var value = memory.RollFor((int)kind, out var fresh);
            var fired = value < chance;

            // printed whatever happens: a mechanic with a probability in it cannot be
            // debugged from the times it fired
            Log.Add($"    {what} {chance * 100f:0.0}% rolled {value:0.00}" +
                    (fresh ? "" : " (this shot's draw)") +
                    " -> " + (fired ? "yes" : "no"));
            OrganZones.TallyRoll(kind, fired);
            if (fired)
            {
                NoLag = true;
            }

            return fired;
        }

        /// <summary>
        /// The bleed an organ or a great vessel opens. A channel through the liver opens
        /// the full rate — the retrohepatic vena cava runs through the organ, which is why
        /// these wounds kill and why nothing can be pressed on to stop them. The
        /// mediastinum is the same argument with the aorta and the vena cava in it, and
        /// the aorta itself is the cardiac output with nothing to stop it. The spleen
        /// bleeds at a share: its artery is the size of a pencil lead, not of a thumb.
        ///
        /// The femoral and iliac arteries are external: opened by a channel across them,
        /// the heavy bleed of this wound is certain and runs at the arterial rate — a
        /// tourniquet still reaches the femoral, nothing reaches the iliac.
        /// </summary>
        /// <param name="fullRate">Bleed at the full organ rate whatever the organ's own share (an avulsed hilum).</param>
        private void OpenBleed(in OrganZones.Result hit, IZoneMemory memory, in Options o,
            bool fullRate)
        {
            var kind = hit.Kind;
            if (kind == OrganZone.Femoral || kind == OrganZone.Iliac)
            {
                // the cavity does not transect an artery; the channel does. Once per shot,
                // on the second bank — the first one's "through" is the tally's.
                if (hit.Through && memory.FirstThrough((int)kind + OrganZones.Count))
                {
                    if (hit.Part == o.Pool)
                    {
                        Organ = kind; // the row of the part the artery is in
                        OrganDirect = true;
                    }

                    Bleeds.Add(new Bleed { Kind = kind, Part = hit.Part, External = true });
                    Log.Add($"    + {hit.Name} artery opened: heavy bleed at the arterial rate");
                }

                return;
            }

            if (!o.BloodOn)
            {
                return;
            }

            // the organ's own rate at resting pressure: the liver's parenchyma, the spleen's
            // share of its opened hilum (all of it when torn there), the cardiac output for
            // the aorta and the heart — a vessel, which a clot closes less completely
            float full;
            float own;
            var cls = Blood.WoundClass.Parenchyma;
            switch (kind)
            {
                case OrganZone.Liver: full = o.OrganBleedMlSec; own = 1f; break;
                case OrganZone.Spleen: full = o.SpleenHilumMlSec; own = o.SpleenBleedShare; break;
                case OrganZone.Heart:
                case OrganZone.Aorta:
                    full = o.AortaBleedMlSec;
                    own = 1f;
                    cls = Blood.WoundClass.Vessel;
                    break;
                default: return; // the cord and the brain have no vessel of their own here
            }

            var rate = full * (fullRate ? 1f : own) * hit.Involvement;

            // One organ can be met more than once by one shot. Only what this meeting
            // opens beyond what the shot has already opened, so a graze followed by a
            // run-through ends at the run-through's rate instead of their sum.
            var extra = memory.BleedTopUp((int)kind, rate);
            if (extra <= 0.5f)
            {
                return;
            }

            Bleeds.Add(new Bleed { Kind = kind, Part = hit.Part, ExtraMlSec = extra, Class = cls });
            Log.Add($"    + internal bleed {extra:0.#} ml/s" +
                    (extra < rate - 0.05f ? $" (up to {rate:0.#} for this organ)" : "") +
                    $" ({o.ToEmptyMl:0} ml in {o.ToEmptyMl / rate:0} s)");
        }
    }
}
