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

            /// <summary>The channel itself struck <see cref="Organ"/>; false when only the
            /// temporary cavity reached it.</summary>
            public bool OrganDirect;

            /// <summary>
            /// When the hit happened and its result was worked out, game seconds — the
            /// record's <c>created_at</c>. The list is in the order of these.
            /// </summary>
            public float CreatedAt = float.NaN;

            /// <summary>
            /// When that result was applied to the body's health — the record's
            /// <c>effective_at</c>, its posting: the hit itself for an ordinary one, the last
            /// delivery for one the damage lag delayed (docs/MODEL.md, "Stopping power
            /// latency"), the last tick for a run of healing. NaN while none of it has
            /// landed. The screen orders by these: two hits on one part took the part's
            /// health in this order, and the one that landed after the part was gone took
            /// nothing.
            /// </summary>
            public float EffectiveAt = float.NaN;

            /// <summary>Health given back to the part — a record of healing
            /// (<see cref="IsHeal"/>), never a hit's.</summary>
            public float HealedHp;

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

            /// <summary>
            /// A delayed hit none of whose health ever landed: the victim died first. The
            /// wound and the blunt trauma it would have dealt stay in the record (the armour
            /// was still pierced by a channel) but are not shown — the ledger shows what was
            /// applied. See <see cref="Abandon"/>.
            /// </summary>
            public bool Undelivered;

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

            /// <summary>Projectiles the cartridge fires — above one for buckshot and
            /// flechettes, whose pellets each arrive as a hit of their own. Zero when the
            /// projectile was not seen arriving.</summary>
            public int Pellets;

            /// <summary>
            /// The volley the pellet belongs to: the number of the volley's first record,
            /// shared by every pellet of the same cartridge from the same shooter that
            /// arrives within <see cref="VolleyWindow"/> of it; 0 for anything that is not a
            /// pellet. The screen shows a volley on a part as one row.
            /// </summary>
            public int Volley;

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

            /// <summary>How the circulation killed — collapse, oxygen debt or the volume backstop.</summary>
            public Blood.BloodDeath BloodDeath;

            /// <summary>The volley pellets are being gathered into: its first record,
            /// which supplies the cartridge, the shooter and the time the window opened.</summary>
            public Hit OpenVolley;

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
        /// Records a hit. The body keeps every record of what brought it down: a record
        /// that changed the body (<see cref="ChangedBody"/>) is never dropped. The cap
        /// bounds only the records that changed nothing of it — a round into a limb
        /// already shot away, a plate stopping round after round: when there are more
        /// than <paramref name="cap"/> of those, the oldest go, the ones that left nothing
        /// at all before the ones that at least cost the armour. Numbers are not reused.
        /// </summary>
        public static Hit Add(string victimId, Hit hit, int cap)
        {
            if (victimId == null || hit == null)
            {
                return null;
            }

            var v = GetOrAdd(victimId);
            hit.Seq = v.NextSeq++;
            JoinVolley(v, hit);
            v.Hits.Add(hit);
            Trim(v, Math.Max(1, cap));
            return hit;
        }

        /// <summary>
        /// How long after a volley's first pellet the others of the same cartridge from the
        /// same shooter still count as that volley, seconds. A shell's pellets leave the
        /// muzzle together and arrive within a few milliseconds of each other at any range
        /// a shotgun is used at; the next shell of the fastest semi-automatic shotgun comes
        /// well over a tenth of a second later.
        /// </summary>
        internal const float VolleyWindow = 0.1f;

        /// <summary>
        /// A pellet joins the open volley when it is of the same cartridge, from the same
        /// shooter, within <see cref="VolleyWindow"/> of the volley's first pellet; any
        /// other pellet opens a volley of its own. What spills or carries on from a pellet
        /// (overflow, a central wound) follows its source through the shot key, not here.
        /// </summary>
        private static void JoinVolley(Victim v, Hit hit)
        {
            hit.Volley = 0;
            if (hit.Pellets <= 1 || hit.CentralOf > 0 || IsOverflow(hit) || IsHeal(hit))
            {
                return;
            }

            var open = v.OpenVolley;
            if (open != null && open.SourceId == hit.SourceId && open.AggressorId == hit.AggressorId &&
                hit.CreatedAt >= open.CreatedAt && hit.CreatedAt - open.CreatedAt <= VolleyWindow)
            {
                hit.Volley = open.Volley;
                return;
            }

            hit.Volley = hit.Seq;
            v.OpenVolley = hit;
        }

        private static void Trim(Victim v, int cap)
        {
            var idle = 0;
            foreach (var h in v.Hits)
            {
                if (!ChangedBody(h))
                {
                    idle++;
                }
            }

            while (idle > cap)
            {
                var at = v.Hits.FindIndex(h => !ChangedBody(h) && !TouchedArmour(h));
                if (at < 0)
                {
                    at = v.Hits.FindIndex(h => !ChangedBody(h));
                }

                v.Hits.RemoveAt(at);
                v.Dropped++;
                idle--;
            }
        }

        /// <summary>
        /// What the hit did to the body, or will: health taken or still on its way (the
        /// damage lag), a debuff, stamina, the death, health spilled into another part.
        /// The newest record is still to be told its debuffs, but it is the newest, and
        /// the oldest go first.
        /// </summary>
        internal static bool ChangedBody(Hit h)
        {
            return h.AppliedHp > 0f || h.PendingHp > 0f || h.Lethal || h.Effects != HitEffect.None ||
                   (h.HasStamina && h.StaminaLoss > 0f) || h.OverflowOut || h.HealedHp > 0f;
        }

        private static bool TouchedArmour(Hit h)
        {
            return h.Blocked || h.ArmorLoss > 0f || (h.Armour != null && h.Armour.Count > 0);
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
                if (!IsOverflow(v.Hits[i]) && !IsHeal(v.Hits[i]))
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
                CreatedAt = source.CreatedAt,
                EffectiveAt = source.EffectiveAt,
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

        /// <summary>Whether a record is healing given back to a part rather than a hit.</summary>
        public static bool IsHeal(Hit h)
        {
            return h?.TypeName == HealType;
        }

        internal const string HealType = "Heal";

        /// <summary>Whether a hit on record took or is to take health from the part — what
        /// keeps its hit icon on screen after the part was healed back to full.</summary>
        public static bool HasDamage(string victimId, string part)
        {
            var v = Get(victimId);
            return v != null && part != null &&
                   v.Hits.Exists(h => h.Part == part && !IsHeal(h) && (h.AppliedHp > 0f || h.PendingHp > 0f));
        }

        /// <summary>
        /// Records health given back to a part — a medkit, a stimulant, a regeneration tick,
        /// surgery restoring a destroyed part. Only on a part that lost health to a hit on
        /// record: the ledger is the story of the wounds, and healing is the part of it that
        /// explains a part at full health beside the debuffs its hits left. A run of healing
        /// is one record: when the part's latest record (by <see cref="Hit.EffectiveAt"/>)
        /// is healing, this is added to it and moves its <c>effective_at</c> on. The record
        /// healed, or null when there was nothing to record.
        /// </summary>
        public static Hit AddHeal(string victimId, string part, float hp, float at, int cap)
        {
            var v = Get(victimId);
            if (v == null || part == null || !(hp > 0f))
            {
                return null;
            }

            Hit latest = null;
            var wounded = false;
            foreach (var h in v.Hits)
            {
                if (h.Part != part)
                {
                    continue;
                }

                wounded |= !IsHeal(h) && h.AppliedHp > 0f;
                if (!float.IsNaN(h.EffectiveAt) &&
                    (latest == null || h.EffectiveAt >= latest.EffectiveAt))
                {
                    latest = h;
                }
            }

            if (!wounded)
            {
                return null;
            }

            if (IsHeal(latest))
            {
                latest.HealedHp += hp;
                latest.EffectiveAt = at;
                return latest;
            }

            return Add(victimId, new Hit
            {
                Part = part,
                TypeName = HealType,
                HealedHp = hp,
                CreatedAt = at,
                EffectiveAt = at,
            }, cap);
        }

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

            return Attach(v, first, h => h.Seq >= fromSeq, placed, unplaced);
        }

        /// <summary>
        /// The same for a delayed hit's health landing later (the damage lag): what the
        /// landing caused — the part it destroyed, the bleeding that came with that — goes
        /// on the record of its own part among the hit's (<paramref name="hitSeq"/>), the
        /// row the landing was bound to (<paramref name="rowSeq"/>, a spill's) and the
        /// spill rows the landing wrote (from <paramref name="fromSeq"/> on); otherwise on
        /// the hit. The record that took anything, or null when the hit is not on record.
        /// </summary>
        public static Hit AttachDelivered(string victimId, int hitSeq, int rowSeq, int fromSeq,
            List<LedgerEffects.Placed> placed)
        {
            var v = Get(victimId);
            var first = Find(v, hitSeq);
            if (first == null)
            {
                return null;
            }

            return Attach(v, first,
                h => h.Seq == hitSeq || h.Seq == rowSeq || h.Seq >= fromSeq,
                placed, HitEffect.None);
        }

        private static Hit Attach(Victim v, Hit first, Func<Hit, bool> ofDelivery,
            List<LedgerEffects.Placed> placed, HitEffect unplaced)
        {
            if (first == null)
            {
                return null;
            }

            first.Effects |= unplaced;
            if (placed != null)
            {
                foreach (var p in placed)
                {
                    var target = first.Part == p.Part ? first : null;
                    if (target == null)
                    {
                        foreach (var h in v.Hits)
                        {
                            if (ofDelivery(h) && h.Part == p.Part)
                            {
                                target = h;
                                break;
                            }
                        }
                    }

                    (target ?? first).Effects |= p.Effect;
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
                v.Exsanguinated || v.LethalHit != null)
            {
                return false;
            }

            // the last hit — healing recorded after it is not what killed
            for (var i = v.Hits.Count - 1; i >= 0; i--)
            {
                if (!IsHeal(v.Hits[i]))
                {
                    v.Hits[i].Lethal = true;
                    return true;
                }
            }

            return false;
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
        public static Hit Deliver(string victimId, int seq, float hp, float? parked = null,
            float? at = null)
        {
            var hit = Find(Get(victimId), seq);
            if (hit == null || !(hp >= 0f))
            {
                return hit;
            }

            if (at.HasValue)
            {
                hit.EffectiveAt = at.Value;
            }

            hit.AppliedHp += hp;
            hit.PendingHp = Math.Max(0f, hit.PendingHp - Math.Max(hp, parked ?? hp));
            return hit;
        }

        /// <summary>What became of a record whose delayed health will not land.</summary>
        internal enum Abandoned
        {
            /// <summary>No such record (never written, or capped off).</summary>
            None,

            /// <summary>Other parked health of it is still on its way.</summary>
            StillPending,

            /// <summary>Some of it landed earlier: the record stands as it is.</summary>
            PartlyLanded,

            /// <summary>Nothing of its health landed, but something else of it did — the
            /// armour it went through, a stop, a debuff, the stamina: the record stays,
            /// without the damage it never dealt.</summary>
            Kept,

            /// <summary>Nothing of it ever reached the body: the record is gone.</summary>
            Removed,
        }

        /// <summary>
        /// A delayed hit's health that will not land after all (the victim died first, the
        /// raid ended). The ledger is what was applied, so what did not land is not in it:
        /// once nothing of the record is pending and nothing of its health landed, it is
        /// <see cref="Hit.Undelivered"/> — and gone altogether when the hit left nothing
        /// else either. A spill row removed this way takes its mark off its source.
        /// <paramref name="parked"/> is the amount given up; all of it when omitted.
        /// </summary>
        public static Abandoned Abandon(string victimId, int seq, float? parked = null)
        {
            var v = Get(victimId);
            var hit = Find(v, seq);
            if (hit == null)
            {
                return Abandoned.None;
            }

            hit.PendingHp = parked.HasValue ? Math.Max(0f, hit.PendingHp - parked.Value) : 0f;
            if (hit.PendingHp > 0f)
            {
                return Abandoned.StillPending;
            }

            if (hit.AppliedHp > 0f)
            {
                return Abandoned.PartlyLanded;
            }

            hit.Undelivered = true;
            if (!LeftNothing(hit))
            {
                return Abandoned.Kept;
            }

            v.Hits.Remove(hit);
            if (IsOverflow(hit))
            {
                var source = Find(v, hit.CentralOf);
                if (source != null && !v.Hits.Exists(h => IsOverflow(h) && h.CentralOf == source.Seq))
                {
                    source.OverflowOut = false;

                    // the source gave up its own health first and was kept for the spill
                    // still on its way; with that gone too, it left nothing
                    if (source.Undelivered && source.PendingHp <= 0f && LeftNothing(source))
                    {
                        v.Hits.Remove(source);
                    }
                }
            }

            return Abandoned.Removed;
        }

        /// <summary>Nothing of the hit reached anything: no health, no armour met, no stop,
        /// no debuff, no stamina, no death.</summary>
        private static bool LeftNothing(Hit h)
        {
            return !ChangedBody(h) && !TouchedArmour(h);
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
        /// blast, a fall), so this creates the record if there was none. The cause says
        /// which death of the circulation it was.
        /// </summary>
        public static void MarkExsanguination(string victimId, float curMl, float maxMl,
            Blood.BloodDeath cause = Blood.BloodDeath.Volume)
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
            v.BloodDeath = cause;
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
            if (IsHeal(h))
            {
                return sb.Append('#').Append(Num(h.Seq)).Append(" heal: +")
                    .Append(Dec(h.HealedHp)).Append(" HP").ToString();
            }

            sb.Append('#').Append(Num(h.Seq)).Append(' ')
                .Append(string.IsNullOrEmpty(h.Label) ? "?" : h.Label)
                .Append(": ").Append(Loss(h.AppliedHp)).Append(" HP (raw ")
                .Append(Dec(h.RawHp)).Append(')');

            if (h.PendingHp > 0f)
            {
                sb.Append(" LAG ").Append(Dec(h.PendingHp));
            }

            if (h.Undelivered)
            {
                sb.Append(" UNDELIVERED");
            }

            // effective_at, where it is not created_at: the health landed later than the hit
            if (!float.IsNaN(h.CreatedAt) && !float.IsNaN(h.EffectiveAt) && h.EffectiveAt != h.CreatedAt)
            {
                sb.Append(" landed +").Append((h.EffectiveAt - h.CreatedAt)
                    .ToString("0.00", CultureInfo.InvariantCulture)).Append("s");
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

            var hits = v.Hits.FindAll(h => !IsHeal(h));
            if (hits.Count > 0)
            {
                float hp = 0f, babt = 0f, armor = 0f, healed = 0f;
                var blocked = 0;
                foreach (var h in v.Hits)
                {
                    healed += h.HealedHp;
                }

                foreach (var h in hits)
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
                sb.Append(Num(hits.Count)).Append(hits.Count == 1 ? " hit" : " hits")
                    .Append(" | ").Append(Loss(hp)).Append(" HP");
                if (healed > 0f)
                {
                    sb.Append(" | healed +").Append(Dec(healed)).Append(" HP");
                }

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
                lines.Add("Bled out at " + Whole(v.DeathCurMl) + "/" + Whole(v.DeathMaxMl) + " ml" +
                          (v.BloodDeath == Blood.BloodDeath.Volume
                              ? ""
                              : " (" + v.BloodDeath + ")"));
            }

            return lines;
        }

        /// <summary>Raid boundary: nothing here outlives the world it was recorded in.</summary>
        public static void Clear()
        {
            Victims.Clear();
        }

        /// <summary>
        /// Raid end: the victims named stay — the after-raid kill list shows them — and
        /// everyone else goes. What stays is not touched. The rest goes at the next raid's
        /// start (<see cref="Clear"/>).
        /// </summary>
        public static void Retain(IEnumerable<string> victimIds)
        {
            var keep = new HashSet<string>();
            if (victimIds != null)
            {
                foreach (var id in victimIds)
                {
                    if (id != null)
                    {
                        keep.Add(id);
                    }
                }
            }

            var drop = new List<string>();
            foreach (var id in Victims.Keys)
            {
                if (!keep.Contains(id))
                {
                    drop.Add(id);
                }
            }

            foreach (var id in drop)
            {
                Victims.Remove(id);
            }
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
