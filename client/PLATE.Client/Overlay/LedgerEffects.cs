using System;
using System.Collections.Generic;

namespace PLATE.Client.Overlay
{
    /// <summary>
    /// What a hit left on the body besides the health it cost: the debuffs the ledger
    /// shows next to the row. Flags, in the order the row prints them.
    /// </summary>
    [Flags]
    internal enum HitEffect
    {
        None = 0,
        HeavyBleeding = 1 << 0,
        LightBleeding = 1 << 1,

        /// <summary>The mod's own internal bleed — not an effect of the game's.</summary>
        InternalBleeding = 1 << 2,

        Fracture = 1 << 3,

        /// <summary>The blow cost the main stamina bar (read from the record, not the
        /// effect list).</summary>
        Winded = 1 << 4,

        Contusion = 1 << 5,
        Tremor = 1 << 6,
        Pain = 1 << 7,

        /// <summary>The part the row is on was destroyed by this hit.</summary>
        PartDestroyed = 1 << 8,

        /// <summary>The mod's own effect: the lumbar spine crossed, the legs gone.</summary>
        Paralysis = 1 << 9,
    }

    /// <summary>
    /// The debuffs one hit added, worked out from what the health controller had before
    /// and after it. The game's own effect-added event is dead in this build and
    /// <c>AddEffect&lt;T&gt;</c> is an open generic, so the effect list is read instead:
    /// every effect carries an id from a counter that only grows, and an id that was not
    /// there before the hit is an effect the hit made. An effect the hit only prolonged
    /// (a second fracture on a broken leg) is not new, and is not shown as new.
    ///
    /// Pure — the patch layer hands in ids, type names and parts — so the rules are
    /// checked without a game.
    /// </summary>
    internal static class LedgerEffects
    {
        /// <summary>One effect as the controller lists it.</summary>
        internal struct Seen
        {
            public int Id;

            /// <summary>The effect's class name, "HeavyBleeding".</summary>
            public string Type;

            /// <summary>The body part it is on, as the game names it.</summary>
            public string Part;

            /// <summary>Over already (the game's residual state): kept in the list for a
            /// moment, standing for nothing on the body.</summary>
            public bool Over;
        }

        /// <summary>A debuff to put on a row: the row on its part, if the hit left one.</summary>
        internal struct Placed
        {
            public HitEffect Effect;
            public string Part;
        }

        /// <summary>All the debuffs in the order a row prints them.</summary>
        internal static readonly HitEffect[] Order =
        {
            HitEffect.HeavyBleeding, HitEffect.LightBleeding, HitEffect.InternalBleeding,
            HitEffect.Paralysis, HitEffect.Fracture, HitEffect.Winded, HitEffect.Contusion,
            HitEffect.Tremor, HitEffect.Pain, HitEffect.PartDestroyed,
        };

        /// <summary>The debuff an effect of the game's is, by its class name; None for
        /// everything the ledger does not show (buffs, the wound marker, stimulants…).</summary>
        public static HitEffect Of(string type)
        {
            switch (type)
            {
                case "HeavyBleeding": return HitEffect.HeavyBleeding;
                case "LightBleeding": return HitEffect.LightBleeding;
                case "Fracture": return HitEffect.Fracture;
                case "Contusion": return HitEffect.Contusion;
                case "Tremor": return HitEffect.Tremor;
                case "Pain": return HitEffect.Pain;
                case "PlateParalysis": return HitEffect.Paralysis;
                case "PlateInternalBleeding": return HitEffect.InternalBleeding;
                case "StaminaZero": return HitEffect.Winded; // the game's, put on by the mod
                default: return HitEffect.None;
            }
        }

        /// <summary>
        /// The debuffs among <paramref name="after"/> whose ids were not in
        /// <paramref name="before"/> and that no hit has claimed yet. Each one found is
        /// claimed: a hit delivered from inside another hit's chain (the chest half of a
        /// cavity wound) closes its window first, and what it took is not the outer hit's.
        /// </summary>
        public static List<Placed> Diff(ICollection<int> before, IEnumerable<Seen> after,
            ICollection<int> claimed)
        {
            return Diff(before, null, after, claimed);
        }

        /// <summary>
        /// As <see cref="Diff(ICollection{int}, IEnumerable{Seen}, ICollection{int})"/>, from
        /// the effects as they were — and a debuff the part already carried is not one this hit
        /// left, even under a new id. The game renews some debuffs on every blow by making a
        /// new one (pain, on every hit): the raid of 2026-10-15 had pain on a thousand rows,
        /// and every pellet of a burst into an arm already shot away stood as a row of its own,
        /// since a row with a debuff never folds into a run. A renewed debuff is still claimed,
        /// so no other window of the same moment takes it either.
        /// </summary>
        public static List<Placed> Diff(IEnumerable<Seen> before, IEnumerable<Seen> after,
            ICollection<int> claimed)
        {
            var ids = new HashSet<int>();
            var carried = new HashSet<string>();
            if (before != null)
            {
                foreach (var e in before)
                {
                    ids.Add(e.Id);
                    if (!e.Over && Of(e.Type) != HitEffect.None)
                    {
                        carried.Add(KindOf(e));
                    }
                }
            }

            return Diff(ids, carried, after, claimed);
        }

        private static string KindOf(Seen e)
        {
            return KindOf(e.Type, e.Part);
        }

        private static string KindOf(string type, string part)
        {
            return type + "|" + part;
        }

        private static List<Placed> Diff(ICollection<int> before, ICollection<string> carried,
            IEnumerable<Seen> after, ICollection<int> claimed)
        {
            var found = new List<Placed>();
            if (after == null)
            {
                return found;
            }

            foreach (var e in after)
            {
                var effect = Of(e.Type);
                if (effect == HitEffect.None || (before != null && before.Contains(e.Id)) ||
                    (claimed != null && claimed.Contains(e.Id)))
                {
                    continue;
                }

                claimed?.Add(e.Id);
                if (carried != null && carried.Contains(KindOf(e)))
                {
                    continue; // renewed on a part that already had it
                }

                // a light bleed laid on a part that already bleeds heavily: the game rolls
                // one on every hit, and a limb shot away takes the rest of a burst each with
                // a light bleed of its own (the raid of 2026-10-16: seven rows of an arm at
                // 0 HP, none folding) — the heavy one is what the part carries
                if (effect == HitEffect.LightBleeding && carried != null &&
                    carried.Contains(KindOf("HeavyBleeding", e.Part)))
                {
                    continue;
                }

                found.Add(new Placed { Effect = effect, Part = e.Part });
            }

            return found;
        }

        /// <summary>
        /// The parts that went from standing to destroyed, as bits of
        /// <paramref name="before"/>/<paramref name="after"/> (bit i = part i), less those
        /// already claimed; claims what it finds, by the same rule as <see cref="Diff"/>.
        /// </summary>
        public static List<Placed> Destroyed(int before, int after, ref int claimed,
            Func<int, string> partName)
        {
            var found = new List<Placed>();
            var fresh = after & ~before & ~claimed;
            claimed |= fresh;
            for (var i = 0; fresh >> i != 0 && i < 31; i++)
            {
                if ((fresh & (1 << i)) != 0)
                {
                    found.Add(new Placed
                    {
                        Effect = HitEffect.PartDestroyed,
                        Part = partName != null ? partName(i) : null,
                    });
                }
            }

            return found;
        }
    }
}
