using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using PLATE.Client.Ballistics;

namespace PLATE.Client.Overlay
{
    /// <summary>
    /// Which projectile of a shot a hit was, as far as this victim is concerned. A bullet
    /// that went through a wall first is still the bullet arriving here; the "through"
    /// role is kept for the same bullet carrying on from another part of this same body.
    /// </summary>
    internal enum HitRole
    {
        /// <summary>No projectile, or none the instruments saw.</summary>
        None,

        /// <summary>The bullet itself, arriving at this body.</summary>
        Bullet,

        /// <summary>The same bullet further through the body, out of a part it crossed.</summary>
        Through,

        /// <summary>A piece of a bullet that broke up, or of a grenade.</summary>
        Fragment,
    }

    /// <summary>
    /// Every hit every participant took this raid, with the numbers the game never
    /// shows anyone: the health it actually cost, the damage that was asked for, the
    /// wound/BABT split, the armour durability it took, and the projectile's energy and
    /// speed on arrival. Read by the corpse health tab and by the player's own Health tab.
    ///
    /// The game keeps a damage history only for the player and only shows it after the
    /// raid; bots get a statistics manager that records nothing. So the record is kept
    /// here, one list per victim, and a bot is no different from the player in it.
    ///
    /// No Unity and no EFT types on purpose, like <see cref="WallJournal"/>: what is
    /// recorded and how a line reads is decided at a desk, and the patch layer only fills
    /// the fields. The clock and the cap come in as arguments for the same reason.
    /// Formatting is invariant-culture throughout — a tooltip that reads "31,2 HP" on one
    /// machine and "31.2 HP" on another is a locale bug, not a translation.
    /// </summary>
    internal static class VictimLedger
    {
        /// <summary>
        /// One piece of armour a hit went into: the slot it sits in, as the game names it
        /// ("Front_plate", "Soft_armor_left", "Collar"), and the durability it lost. Null
        /// slot = the piece is not in a slot (or nothing could say which).
        /// </summary>
        internal struct ArmourLayer
        {
            public string Slot;
            public float Loss;
        }

        /// <summary>One hit, as the health system received it.</summary>
        internal sealed class Hit
        {
            /// <summary>Per victim, from 1, never reused — dropping old hits keeps the numbers.</summary>
            public int Seq;

            /// <summary>Body part, as the game names it ("Chest").</summary>
            public string Part;

            /// <summary>What did it, as the game names it: the cartridge, or the damage type.</summary>
            public string Label;

            /// <summary>The source's template id, for rebuilding the game's own history.</summary>
            public string SourceId;

            /// <summary>The game's damage type, raw, for rebuilding its history.</summary>
            public int DamageType;

            /// <summary>The same type by name ("Bullet", "Fall") — what decides the kind
            /// of insult the screen names.</summary>
            public string TypeName;

            /// <summary>Which projectile of the shot it was.</summary>
            public HitRole Role;

            /// <summary>The critical organ the channel reached, when that changed the
            /// hit; None otherwise.</summary>
            public OrganZone Organ;

            /// <summary>Whether the blow to the torso cost the main stamina bar anything
            /// (being winded), and how much of it.</summary>
            public bool HasStamina;

            public float StaminaLoss;

            /// <summary>Health actually lost, overflow included. Zero is a result, not a gap.</summary>
            public float AppliedHp;

            /// <summary>Damage as requested of the health system.</summary>
            public float RawHp;

            /// <summary>
            /// Health the hit has cost but the body has not given up yet — the damage lag
            /// (docs/MODEL.md, "Stopping power latency"). Moved into
            /// <see cref="AppliedHp"/> as it lands (<see cref="Deliver"/>); what is still
            /// here when the victim dies never landed.
            /// </summary>
            public float PendingHp;

            /// <summary>Whether the wound/BABT split is known for this hit.</summary>
            public bool HasBabt;

            public float WoundHp;
            public float BabtHp;

            /// <summary>Stopped by armour: what reached the body was blunt.</summary>
            public bool Blocked;

            /// <summary>Armour durability lost across every layer the hit went through.</summary>
            public float ArmorLoss;

            /// <summary>The same per piece of armour, outermost first; null when no
            /// armour was met (or the instruments did not see it).</summary>
            public List<ArmourLayer> Armour;

            /// <summary>Whether the projectile's state on arrival is known.</summary>
            public bool HasImpact;

            public float EnergyJ;
            public float SpeedMs;
            public float PenPower;

            /// <summary>Which projectile chain this was, as the event journal names it.</summary>
            public string ChainId;

            public string AggressorId;

            /// <summary>The hit after which the victim was dead.</summary>
            public bool Lethal;

            /// <summary>The debuffs the hit left (the game's effects that were not there
            /// before it, and the mod's own); attached after the hit is on record, once
            /// everything that reacts to it has run.</summary>
            public HitEffect Effects;

            /// <summary>Part of what the hit dealt spilled over into other parts.</summary>
            public bool OverflowOut;

            /// <summary>
            /// Not a hit of its own but the second half of one: a lethal wound to a cavity
            /// whose pool does not kill, carried on to the chest by the wound model. The
            /// number of the hit it belongs to; 0 for every ordinary hit.
            /// </summary>
            public int CentralOf;
        }

        /// <summary>Everything about one victim.</summary>
        internal sealed class Victim
        {
            public readonly List<Hit> Hits = new List<Hit>();

            /// <summary>Number the next hit gets.</summary>
            public int NextSeq = 1;

            /// <summary>Hits dropped off the front by the cap.</summary>
            public int Dropped;

            /// <summary>Died of blood loss rather than of a hit.</summary>
            public bool Exsanguinated;

            public float DeathCurMl;
            public float DeathMaxMl;

            public Hit LethalHit
            {
                get
                {
                    for (var i = Hits.Count - 1; i >= 0; i--)
                    {
                        if (Hits[i].Lethal)
                        {
                            return Hits[i];
                        }
                    }

                    return null;
                }
            }
        }

        private static readonly Dictionary<string, Victim> Victims =
            new Dictionary<string, Victim>();

        private static readonly IReadOnlyList<Hit> NoHits = new List<Hit>();

        /// <summary>
        /// Ticks of a running condition — bleeding, dehydration, poison — are not hits.
        /// They arrive per frame and per part, and a list of them buries the shots. The
        /// overlay filters with the same rule, so the two never disagree on what a hit is.
        /// </summary>
        public static bool IsChronic(string damageType)
        {
            if (string.IsNullOrEmpty(damageType))
            {
                return false;
            }

            return damageType.Contains("Bleeding") || damageType == "Dehydration" ||
                   damageType == "Exhaustion" || damageType == "Intoxication" ||
                   damageType == "Poison" || damageType == "Radiation" ||
                   damageType == "LethalToxin";
        }

        /// <summary>
        /// Records a hit. The oldest hits go first when the victim has more than
        /// <paramref name="cap"/>; their numbers are not reused.
        /// </summary>
        public static Hit Add(string victimId, Hit hit, int cap)
        {
            if (victimId == null || hit == null)
            {
                return null;
            }

            var v = GetOrAdd(victimId);
            hit.Seq = v.NextSeq++;
            v.Hits.Add(hit);

            var limit = Math.Max(1, cap);
            while (v.Hits.Count > limit)
            {
                v.Hits.RemoveAt(0);
                v.Dropped++;
            }

            return hit;
        }

        /// <summary>
        /// Records the second half of a lethal wound (the chest half of a cavity wound, the
        /// death a zone of another part delivers to its own), tied to the hit it continues —
        /// the victim's latest hit, which the recorder writes before the wound model
        /// applies this half. The overflow rows that hit spilled are written in between
        /// and are skipped: they are not hits. With nothing on record it is kept as an
        /// ordinary entry.
        /// </summary>
        public static Hit AddCentral(string victimId, Hit hit, int cap)
        {
            if (victimId == null || hit == null)
            {
                return null;
            }

            hit.CentralOf = 0;
            var v = Get(victimId);
            for (var i = (v?.Hits.Count ?? 0) - 1; i >= 0; i--)
            {
                if (!IsOverflow(v.Hits[i]))
                {
                    hit.CentralOf = v.Hits[i].Seq;
                    break;
                }
            }

            return Add(victimId, hit, cap);
        }

        /// <summary>
        /// Records what a hit's excess did to another part: the health system's overflow,
        /// which never passes through ApplyDamage and so is invisible to the recorder's
        /// hook. Tied to the hit it spilled from the way a central wound is; the type name
        /// is "Overflow", the label and chain are the hit's. A part destroyed this way has
        /// its row. The source is marked as one that spilled.
        /// </summary>
        public static Hit AddOverflow(string victimId, Hit source, string part, float hp, int cap)
        {
            if (victimId == null || source == null || part == null || !(hp > 0f))
            {
                return null;
            }

            source.OverflowOut = true;
            return Add(victimId, new Hit
            {
                Part = part,
                Label = source.Label,
                SourceId = source.SourceId,
                DamageType = source.DamageType,
                TypeName = OverflowType,
                Role = HitRole.None,
                AppliedHp = hp,
                RawHp = hp,
                ChainId = source.ChainId,
                AggressorId = source.AggressorId,
                CentralOf = source.Seq,
            }, cap);
        }

        /// <summary>Whether a record is the health system's overflow rather than a hit.</summary>
        public static bool IsOverflow(Hit h)
        {
            return h?.TypeName == OverflowType;
        }

        internal const string OverflowType = "Overflow";

        /// <summary>
        /// Puts the debuffs one delivery caused on the records it left, numbered from
        /// <paramref name="fromSeq"/> on: each on the record of its own part when the
        /// delivery left one there (a part its overflow destroyed), otherwise on the first —
        /// the hit itself (a contusion of the head from a blow to the chest is still that
        /// blow's). <paramref name="unplaced"/> goes to the first. The record that took
        /// anything, or null when the delivery left none (a body already dead, a silent
        /// continuation).
        /// </summary>
        public static Hit AttachEffects(string victimId, int fromSeq,
            List<LedgerEffects.Placed> placed, HitEffect unplaced)
        {
            var v = Get(victimId);
            if (v == null)
            {
                return null;
            }

            Hit first = null;
            foreach (var h in v.Hits)
            {
                if (h.Seq >= fromSeq)
                {
                    first = h;
                    break;
                }
            }

            if (first == null)
            {
                return null;
            }

            first.Effects |= unplaced;
            if (placed != null)
            {
                foreach (var p in placed)
                {
                    var target = first;
                    foreach (var h in v.Hits)
                    {
                        if (h.Seq >= fromSeq && h.Part == p.Part)
                        {
                            target = h;
                            break;
                        }
                    }

                    target.Effects |= p.Effect;
                }
            }

            return first;
        }

        /// <summary>
        /// The last hit was the one that killed. Once per victim: the game reports a death
        /// twice, and the second report must not move the mark to whatever came after.
        /// </summary>
        public static bool MarkLethal(string victimId)
        {
            if (victimId == null || !Victims.TryGetValue(victimId, out var v) ||
                v.Hits.Count == 0 || v.Exsanguinated || v.LethalHit != null)
            {
                return false;
            }

            v.Hits[v.Hits.Count - 1].Lethal = true;
            return true;
        }

        /// <summary>
        /// This hit was the one that killed — named by its number, because with the damage
        /// lag the death arrives when a hit's health lands, and by then later hits may be on
        /// record. Once per victim, like <see cref="MarkLethal(string)"/>; false when the
        /// hit is no longer on record (the cap dropped it) or a death already is.
        /// </summary>
        public static bool MarkLethal(string victimId, int seq)
        {
            if (victimId == null || !Victims.TryGetValue(victimId, out var v) ||
                v.Exsanguinated || v.LethalHit != null)
            {
                return false;
            }

            var hit = Find(v, seq);
            if (hit == null)
            {
                return false;
            }

            hit.Lethal = true;
            return true;
        }

        /// <summary>
        /// A parked part of a delayed hit has been delivered: <paramref name="hp"/> is what
        /// it actually took, <paramref name="parked"/> what was parked (the same when
        /// omitted). The parked amount stops being pending whatever landed — a part
        /// already destroyed takes nothing, and that delivery is over all the same; a
        /// record left "pending" for ever is what the corpse tab showed as "0…".
        /// The record, or null when it is no longer on record.
        /// </summary>
        public static Hit Deliver(string victimId, int seq, float hp, float? parked = null)
        {
            var hit = Find(Get(victimId), seq);
            if (hit == null || !(hp >= 0f))
            {
                return hit;
            }

            hit.AppliedHp += hp;
            hit.PendingHp = Math.Max(0f, hit.PendingHp - Math.Max(hp, parked ?? hp));
            return hit;
        }

        /// <summary>
        /// A delayed hit's health that will not land after all (the victim died first, the
        /// raid ended): no longer pending. What it would have cost stays visible in RawHp.
        /// </summary>
        public static void Abandon(string victimId, int seq)
        {
            var hit = Find(Get(victimId), seq);
            if (hit != null)
            {
                hit.PendingHp = 0f;
            }
        }

        private static Hit Find(Victim v, int seq)
        {
            if (v == null || seq <= 0)
            {
                return null;
            }

            for (var i = v.Hits.Count - 1; i >= 0; i--)
            {
                if (v.Hits[i].Seq == seq)
                {
                    return v.Hits[i];
                }
            }

            return null;
        }

        /// <summary>
        /// Died of blood loss: no hit killed, so none is marked, and the volume at the
        /// moment of death is kept instead. A victim nobody shot can bleed out too (a
        /// blast, a fall), so this creates the record if there was none.
        /// </summary>
        public static void MarkExsanguination(string victimId, float curMl, float maxMl)
        {
            if (victimId == null)
            {
                return;
            }

            var v = GetOrAdd(victimId);
            if (v.Exsanguinated || v.LethalHit != null)
            {
                return;
            }

            v.Exsanguinated = true;
            v.DeathCurMl = curMl;
            v.DeathMaxMl = maxMl;
        }

        public static Victim Get(string victimId)
        {
            return victimId != null && Victims.TryGetValue(victimId, out var v) ? v : null;
        }

        /// <summary>Everyone on record, for the diagnostics' raid summary.</summary>
        public static IEnumerable<KeyValuePair<string, Victim>> All => Victims;

        public static IReadOnlyList<Hit> HitsOf(string victimId)
        {
            return Get(victimId)?.Hits ?? NoHits;
        }

        /// <summary>
        /// One hit, one line, for the diagnostics log — plain English and grep-friendly;
        /// the screen's text is <see cref="LedgerFormat"/>'s:
        /// <c>#3 5.45x39mm BP gs: -31.2 HP (raw 40.5) | wound 36.1 + BABT 4.4 | armor -3.1 | 1480 J 847 m/s pen 45</c>.
        /// The wound/BABT split and the armour appear when the hit had them; the
        /// projectile's state is "-" when nothing was recorded on arrival (a fall, a hit
        /// whose bullet the instruments never saw).
        /// </summary>
        public static string Line(Hit h)
        {
            var sb = new StringBuilder();
            sb.Append('#').Append(Num(h.Seq)).Append(' ')
                .Append(string.IsNullOrEmpty(h.Label) ? "?" : h.Label)
                .Append(": ").Append(Loss(h.AppliedHp)).Append(" HP (raw ")
                .Append(Dec(h.RawHp)).Append(')');

            if (h.PendingHp > 0f)
            {
                sb.Append(" LAG ").Append(Dec(h.PendingHp));
            }

            if (h.Blocked)
            {
                sb.Append(" BLUNT");
            }

            if (h.CentralOf > 0)
            {
                sb.Append(" | central wound of #").Append(Num(h.CentralOf));
            }

            if (h.HasBabt)
            {
                sb.Append(" | wound ").Append(Dec(h.WoundHp))
                    .Append(" + BABT ").Append(Dec(h.BabtHp));
            }

            // a block that took no durability is still a block the armour made
            if (h.Blocked || h.ArmorLoss > 0f)
            {
                sb.Append(" | armor ").Append(Loss(h.ArmorLoss));
            }

            sb.Append(" | ");
            if (h.HasImpact)
            {
                sb.Append(Whole(h.EnergyJ)).Append(" J ")
                    .Append(Whole(h.SpeedMs)).Append(" m/s pen ")
                    .Append(Dec(h.PenPower));
            }
            else
            {
                sb.Append('-');
            }

            if (h.Lethal)
            {
                sb.Append(" | LETHAL");
            }

            return sb.ToString();
        }

        /// <summary>
        /// The ledger in two lines at most, for the diagnostics log: the totals, and how
        /// the victim died if they did. Empty when there is nothing on record.
        /// <paramref name="partName"/> turns the game's body-part name into another name;
        /// as stored when absent. The screen's block is <see cref="LedgerFormat.Block"/>.
        /// </summary>
        public static List<string> Summary(string victimId, Func<string, string> partName = null)
        {
            var lines = new List<string>();
            var v = Get(victimId);
            if (v == null)
            {
                return lines;
            }

            if (v.Hits.Count > 0)
            {
                float hp = 0f, babt = 0f, armor = 0f;
                var blocked = 0;
                foreach (var h in v.Hits)
                {
                    hp += h.AppliedHp;
                    armor += h.ArmorLoss;
                    if (h.HasBabt)
                    {
                        babt += h.BabtHp;
                    }

                    if (h.Blocked)
                    {
                        blocked++;
                    }
                }

                var sb = new StringBuilder();
                sb.Append(Num(v.Hits.Count)).Append(v.Hits.Count == 1 ? " hit" : " hits")
                    .Append(" | ").Append(Loss(hp)).Append(" HP");
                if (blocked > 0)
                {
                    sb.Append(" | ").Append(Num(blocked)).Append(" blocked");
                }

                if (babt > 0f)
                {
                    sb.Append(" | BABT ").Append(Dec(babt)).Append(" HP");
                }

                if (armor > 0f)
                {
                    sb.Append(" | armor ").Append(Loss(armor));
                }

                if (v.Dropped > 0)
                {
                    sb.Append(" | ").Append(Num(v.Dropped)).Append(" earlier not kept");
                }

                lines.Add(sb.ToString());
            }

            var lethal = v.LethalHit;
            if (lethal != null)
            {
                var part = partName != null ? partName(lethal.Part) : lethal.Part;
                lines.Add("Killed by #" + Num(lethal.Seq) + " " + part + ": " +
                          (string.IsNullOrEmpty(lethal.Label) ? "?" : lethal.Label) +
                          " (" + Loss(lethal.AppliedHp) + " HP)" +
                          (lethal.CentralOf > 0 ? ", central wound of #" + Num(lethal.CentralOf) : ""));
            }
            else if (v.Exsanguinated)
            {
                lines.Add("Bled out at " + Whole(v.DeathCurMl) + "/" + Whole(v.DeathMaxMl) + " ml");
            }

            return lines;
        }

        /// <summary>Raid boundary: nothing here outlives the world it was recorded in.</summary>
        public static void Clear()
        {
            Victims.Clear();
        }

        private static Victim GetOrAdd(string victimId)
        {
            if (!Victims.TryGetValue(victimId, out var v))
            {
                v = new Victim();
                Victims[victimId] = v;
            }

            return v;
        }

        private static string Dec(float value)
        {
            return Finite(value).ToString("0.#", CultureInfo.InvariantCulture);
        }

        /// <summary>A loss, signed as one: "-31.2", and a bare "0" rather than "-0".</summary>
        private static string Loss(float value)
        {
            var text = Dec(value);
            return text == "0" ? text : "-" + text;
        }

        private static string Whole(float value)
        {
            return Finite(value).ToString("0", CultureInfo.InvariantCulture);
        }

        private static string Num(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        private static float Finite(float value)
        {
            return float.IsNaN(value) || float.IsInfinity(value) ? 0f : value;
        }
    }
}
