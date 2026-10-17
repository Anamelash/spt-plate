using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using PLATE.Client.Ballistics;

namespace PLATE.Client.Overlay
{
    /// <summary>What reached the body: the kind of insult a record is. The screen no
    /// longer names it — the diagnostics log does, and the wound/blunt split reads it.</summary>
    internal enum HitKind
    {
        /// <summary>A projectile went into the body: a wound channel.</summary>
        Wound,

        /// <summary>Armour stopped it; the body took the blow behind it.</summary>
        Blunt,

        /// <summary>A blast wave.</summary>
        Blast,

        /// <summary>Anything else, named by the game's own word for its damage type.</summary>
        Other,
    }

    /// <summary>
    /// How the ledger's text looks: the colours, the glyphs, the column geometry.
    /// Presentation, not physics — none of it is in the cfg. Every colour carries one
    /// meaning and is doubled by text (the organ by its word, the armour by its glyph, a
    /// debuff by its glyph and the legend), so the screen reads in black and white too.
    /// </summary>
    internal static class LedgerStyle
    {
        /// <summary>A row that cost at most this much health, HP, and nothing else did
        /// anything — it may fold into a run of alike ones.</summary>
        public const float MergeNegligibleHp = 1f;

        /// <summary>Fewer alike rows than this stay rows of their own.</summary>
        public const int MergeMinRun = 2;

        /// <summary>Health lost: a critical organ was struck.</summary>
        public const string OrganColor = "#E5484D";

        /// <summary>Health lost through a wound channel — the armour was pierced, or there
        /// was none.</summary>
        public const string PiercedColor = "#F0913A";

        /// <summary>Health lost without a channel: behind armour that held, a blast, a fall,
        /// what spilled over from another part.</summary>
        public const string HeldColor = "#E8C547";

        /// <summary>Nothing lost.</summary>
        public const string NoDamageColor = "#7FC46A";

        /// <summary>Health given back: a row of healing.</summary>
        public const string HealColor = "#7FC46A";

        /// <summary>Debuffs that bleed or destroy.</summary>
        public const string EffectRedColor = OrganColor;

        /// <summary>Debuffs that hurt, shake or break.</summary>
        public const string EffectYellowColor = HeldColor;

        /// <summary>Stamina, as the game's own bar.</summary>
        public const string StaminaColor = "#64B5F6";

        /// <summary>Alpha of what is service text or a gap rather than data.</summary>
        public const string DimAlpha = "#66";

        public const string FullAlpha = "#FF";

        /// <summary>
        /// A tooltip is a column of lines under the cursor; past a screen of them it is no
        /// longer read, only scrolled past. The full list stays in the ledger, and the
        /// tooltip says how many earlier hits it left out.
        /// </summary>
        public const int TooltipMaxLines = 24;

        /// <summary>Advance of one character in a monospaced number cell, em.</summary>
        public const float MonoEm = 0.6f;

        /// <summary>
        /// Estimated advance of one character of ordinary text, em — used only where
        /// nothing can measure the font (the tests); the game measures with the
        /// tooltip's own text object (<see cref="LedgerWords.TextEm"/>).
        /// </summary>
        public const float TextEm = 0.6f;

        /// <summary>Space between two columns, em.</summary>
        public const float ColumnGapEm = 1f;

        public const string Missing = "–";

        /// <summary>The armour stopped it.</summary>
        public const string HeldGlyph = "■";

        /// <summary>It went through the armour.</summary>
        public const string PiercedGlyph = "□";

        /// <summary>A run of alike rows shown as one: ×N.</summary>
        public const string MergeGlyph = "×";

        /// <summary>After the health lost: part of what was dealt spilled into other parts.</summary>
        public const string OverflowOutGlyph = "+";

        /// <summary>Before the health lost: what spilled over here from another part.</summary>
        public const string OverflowInGlyph = "←";

        /// <summary>Between the ends of a range, "433–2080".</summary>
        public const string RangeSeparator = "–";

        /// <summary>Between the pieces of armour one hit went through, "2.5 Г, 0.2 г".</summary>
        public const string LayerSeparator = ", ";

        public const string LethalGlyph = "†";
        public const string BledOutGlyph = "•";

        /// <summary>Between items of one line.</summary>
        public const string Separator = " · ";

        /// <summary>How far an icon advances the text, em: the picture is one em tall and
        /// as wide as its own proportions, and this leaves a little air after it.</summary>
        public const float IconEm = 1.15f;

        /// <summary>Between two debuff marks in a row.</summary>
        public const float MarkGapEm = 0.25f;

        /// <summary>The icon of the killing shot: the game's own lethal-hit icon.</summary>
        public const string LethalIcon = "lethal";

        /// <summary>The armour stopped it / it went through the armour.</summary>
        public const string HeldIcon = "held";

        public const string PiercedIcon = "pierced";

        /// <summary>Part of what was dealt spilled into other parts / spilled here from one.</summary>
        public const string OverflowOutIcon = "overflowout";

        public const string OverflowInIcon = "overflowin";

        /// <summary>A critical organ was struck (beside the organ's word).</summary>
        public const string OrganIcon = "organ";

        /// <summary>The headers of the blunt-trauma and the energy columns.</summary>
        public const string BluntIcon = "blunt";

        public const string EnergyIcon = "energy";

        /// <summary>A debuff's icon id — what <see cref="LedgerWords.Icon"/> is asked for.</summary>
        public static string IconOf(HitEffect effect)
        {
            return effect.ToString().ToLowerInvariant();
        }

        /// <summary>A debuff's glyph, drawn when its icon cannot be — all of them in WGL4,
        /// which the game's fonts and their fallback carry.</summary>
        public static string EffectGlyph(HitEffect effect)
        {
            switch (effect)
            {
                case HitEffect.HeavyBleeding: return "♦";
                case HitEffect.LightBleeding: return "◊";
                case HitEffect.InternalBleeding: return "♥";
                case HitEffect.Fracture: return "‡";
                case HitEffect.Winded: return "≈";
                case HitEffect.Contusion: return "☼";
                case HitEffect.Tremor: return "~";
                case HitEffect.Pain: return "!";
                case HitEffect.PartDestroyed: return "█";
                case HitEffect.Paralysis: return "↓";
                default: return "";
            }
        }

        public static string EffectColor(HitEffect effect)
        {
            switch (effect)
            {
                case HitEffect.HeavyBleeding:
                case HitEffect.LightBleeding:
                case HitEffect.InternalBleeding:
                case HitEffect.PartDestroyed:
                case HitEffect.Paralysis:
                    return EffectRedColor;
                case HitEffect.Winded:
                    return StaminaColor;
                default:
                    return EffectYellowColor;
            }
        }
    }

    /// <summary>
    /// The words the formatter speaks and how wide they come out: its own table, the
    /// game's words for body parts, damage types and the health unit, and a measure of
    /// text in em. Passed in, so the formatter never touches the game — the runtime set
    /// is <see cref="LedgerLocale.Words"/>.
    /// </summary>
    internal sealed class LedgerWords
    {
        public Func<string, string> Text;
        public Func<int, string, string> Plural;
        public Func<string, string> Part;
        public Func<string, string> DamageType;
        public string Hp;

        /// <summary>The rich-text tag drawing an icon (<see cref="LedgerStyle.LethalIcon"/>,
        /// <see cref="LedgerStyle.IconOf"/>…); null when it cannot be drawn and the glyph
        /// stands in. Null itself = glyphs only.</summary>
        public Func<string, string> Icon;

        /// <summary>How wide plain text sets at the rows' size, em.</summary>
        public Func<string, float> TextEm;

        /// <summary>How wide an icon tag sets, em, measured by the label that draws it;
        /// null = <see cref="LedgerStyle.IconEm"/>.</summary>
        public Func<string, float> IconEm;

        /// <summary>The table alone in <paramref name="culture"/>, with parts and damage
        /// types as the ledger stores them, glyphs for icons, and widths estimated
        /// by length — what a test can build without a game.</summary>
        public static LedgerWords Of(string culture)
        {
            return new LedgerWords
            {
                Text = key => LedgerLocale.Get(key, culture),
                Plural = (n, key) => LedgerLocale.Plural(n, key, culture),
                Part = part => part,
                DamageType = type => type,
                Hp = "HP",
                TextEm = EstimateEm,
            };
        }

        internal static float EstimateEm(string text)
        {
            return (text?.Length ?? 0) * LedgerStyle.TextEm;
        }
    }

    /// <summary>
    /// Which shot each record belongs to. A bullet that crosses two hitboxes, its
    /// fragments, the central wound it carries on to the chest, what its excess spilled
    /// into other parts — all one shot. A record continues a shot when it is the central
    /// wound or the overflow of an earlier record, when it is a pellet of the same volley
    /// (<see cref="VictimLedger.Hit.Volley"/>: a shell is one shot, however many pellets
    /// it put into the body), or when it came from the same projectile chain (the chain's
    /// root serial, the part of the journal's chain id before the slash). A record with
    /// no chain — a fall, a blast nobody saw arrive — is a shot of its own.
    /// </summary>
    internal sealed class ShotKeys
    {
        private readonly Dictionary<VictimLedger.Hit, string> _key =
            new Dictionary<VictimLedger.Hit, string>();

        private readonly List<string> _order = new List<string>();

        /// <summary>How many shots there are.</summary>
        public int Count => _order.Count;

        public string Of(VictimLedger.Hit h)
        {
            return h != null && _key.TryGetValue(h, out var k) ? k : null;
        }

        /// <summary>The shot's place among the body's shots, from 1; 0 when unknown.</summary>
        public int Position(string key)
        {
            return key == null ? 0 : _order.IndexOf(key) + 1;
        }

        public static ShotKeys Of(VictimLedger.Victim v)
        {
            var result = new ShotKeys();
            if (v == null)
            {
                return result;
            }

            var bySeq = new Dictionary<int, string>();
            var seen = new HashSet<string>();
            var unique = 0;
            foreach (var h in v.Hits)
            {
                if (VictimLedger.IsHeal(h))
                {
                    continue; // healing is not a shot: no key, a row of its own
                }

                string key = null;
                if (h.CentralOf > 0)
                {
                    bySeq.TryGetValue(h.CentralOf, out key);
                }

                if (key == null && h.Volley > 0)
                {
                    key = "v" + h.Volley.ToString(CultureInfo.InvariantCulture);
                }

                if (key == null)
                {
                    var root = ChainRoot(h.ChainId);
                    key = root != null
                        ? "c" + root
                        : "u" + (++unique).ToString(CultureInfo.InvariantCulture);
                }

                result._key[h] = key;
                bySeq[h.Seq] = key;
                if (seen.Add(key))
                {
                    result._order.Add(key);
                }
            }

            return result;
        }

        /// <summary>"213/2" → "213"; nothing for a record no chain was seen for.</summary>
        internal static string ChainRoot(string chainId)
        {
            if (string.IsNullOrEmpty(chainId) || chainId == "-")
            {
                return null;
            }

            var slash = chainId.IndexOf('/');
            return slash > 0 ? chainId.Substring(0, slash) : chainId;
        }
    }

    /// <summary>
    /// One row of the tooltip: everything one shot did to one part — the bullet, its
    /// continuation through another hitbox of the part, its fragments, the central wound
    /// it carried here — or one spill of overflow into this part, which is a row of its
    /// own. The figures are worked out over the records (<see cref="Figures"/>).
    /// </summary>
    internal sealed class ShotRow
    {
        public readonly List<VictimLedger.Hit> Records = new List<VictimLedger.Hit>();

        public VictimLedger.Hit First => Records[0];

        /// <summary>What another part's hit spilled into this one.</summary>
        public bool OverflowIn => VictimLedger.IsOverflow(First);

        public string Key;

        /// <summary>The row is healing given back to the part, not a shot.</summary>
        public bool Heal => VictimLedger.IsHeal(First);

        /// <summary>
        /// When the row's result first took effect on the body (the earliest
        /// <c>effective_at</c> of its records); infinity while none of it has.
        /// </summary>
        public float EffectiveAt
        {
            get
            {
                var at = float.PositiveInfinity;
                foreach (var h in Records)
                {
                    if (!float.IsNaN(h.EffectiveAt) && h.EffectiveAt < at)
                    {
                        at = h.EffectiveAt;
                    }
                }

                return at;
            }
        }

        /// <summary>
        /// The rows of <paramref name="part"/>, in the order their results took effect on
        /// the body (<see cref="EffectiveAt"/>) — the ledger's posting order, which with the
        /// damage lag is not the order of the shots: a shot whose health landed after the
        /// part was gone stands after the one that took it. Rows with the same time, or
        /// with none, keep the order of their first records. The records of one shot
        /// gather into one row wherever they lie in the list (a fragment can land after
        /// other shots); a spill of overflow and a run of healing are rows by themselves.
        /// </summary>
        public static List<ShotRow> Of(VictimLedger.Victim v, string part, ShotKeys keys)
        {
            var rows = Gather(v, part, keys);

            // stable: equal times keep the list's order
            return rows.Select((row, i) => (row, i))
                .OrderBy(x => x.row.EffectiveAt).ThenBy(x => x.i)
                .Select(x => x.row).ToList();
        }

        private static List<ShotRow> Gather(VictimLedger.Victim v, string part, ShotKeys keys)
        {
            var rows = new List<ShotRow>();
            if (v == null || part == null)
            {
                return rows;
            }

            var byKey = new Dictionary<string, ShotRow>();
            foreach (var h in v.Hits)
            {
                if (h.Part != part)
                {
                    continue;
                }

                var key = keys.Of(h);
                if (VictimLedger.IsOverflow(h) || key == null)
                {
                    var own = new ShotRow { Key = key };
                    own.Records.Add(h);
                    rows.Add(own);
                    continue;
                }

                if (!byKey.TryGetValue(key, out var row))
                {
                    row = new ShotRow { Key = key };
                    byKey[key] = row;
                    rows.Add(row);
                }

                row.Records.Add(h);
            }

            return rows;
        }
    }

    /// <summary>
    /// What a row — or a run of rows shown as one — adds up to. Health lost is the sum of
    /// what every record cost; the wound and the blunt trauma likewise; the armour is
    /// pierced only where a wound channel came out of it (no channel, not pierced) and met
    /// when any record touched it; the energy is what the projectiles brought on arrival at
    /// the part — each projectile chain counted once, from its first record that saw it, so
    /// a bullet's is its own and a volley's is the sum of its pellets'; the organ is the
    /// first one struck; debuffs are every record's.
    /// </summary>
    internal struct Figures
    {
        public float Lost;

        /// <summary>Health the rows have cost but the body has not given up yet (damage lag).</summary>
        public float? Wound;
        public float? Blunt;
        public float ArmourLoss;
        public List<VictimLedger.ArmourLayer> Layers;
        public bool ArmourMet;
        public float? EnergyJ;
        public OrganZone Organ;

        /// <summary>The channel itself struck <see cref="Organ"/>; false when only the
        /// temporary cavity reached it.</summary>
        public bool OrganDirect;

        /// <summary>Health given back by the healing among the records.</summary>
        public float Healed;

        public bool Lethal;
        public bool OverflowOut;
        public bool OverflowIn;
        public HitEffect Effects;

        /// <summary>A wound channel was cut.</summary>
        public bool Channel => Wound.HasValue && Wound.Value > 0f;

        /// <summary>A channel was cut whose health never landed (the victim died first):
        /// not shown as a wound, but the armour was pierced all the same.</summary>
        public bool UndeliveredChannel;

        public bool Pierced => ArmourMet && (Channel || UndeliveredChannel);

        /// <summary>The projectile chains whose energy on arrival is already counted.</summary>
        private HashSet<string> _energyChains;

        public static Figures Of(IEnumerable<ShotRow> rows)
        {
            var f = new Figures { OverflowIn = true };
            var any = false;
            foreach (var row in rows)
            {
                any = true;
                f.OverflowIn &= row.OverflowIn;
                foreach (var h in row.Records)
                {
                    f.Add(h);
                }
            }

            f.OverflowIn &= any;
            return f;
        }

        public static Figures Of(ShotRow row)
        {
            return Of(new[] { row });
        }

        private void Add(VictimLedger.Hit h)
        {
            Lost += LedgerFormat.Finite(h.AppliedHp);
            Healed += LedgerFormat.Finite(h.HealedHp);
            ArmourLoss += LedgerFormat.Finite(h.ArmorLoss);
            UndeliveredChannel |= h.Undelivered && !h.Blocked &&
                                  (h.HasBabt ? h.WoundHp > 0f : h.RawHp > 0f);

            var wound = LedgerFormat.WoundOf(h);
            if (wound.HasValue)
            {
                Wound = (Wound ?? 0f) + LedgerFormat.Finite(wound.Value);
            }

            var blunt = LedgerFormat.BluntOf(h);
            if (blunt.HasValue)
            {
                Blunt = (Blunt ?? 0f) + LedgerFormat.Finite(blunt.Value);
            }

            ArmourMet |= h.Blocked || h.ArmorLoss > 0f ||
                         (h.Armour != null && h.Armour.Count > 0) ||
                         (h.HasBabt && h.BabtHp > 0f);
            if (h.Armour != null)
            {
                foreach (var layer in h.Armour)
                {
                    if (Layers == null)
                    {
                        Layers = new List<VictimLedger.ArmourLayer>();
                    }

                    var at = Layers.FindIndex(l => l.Slot == layer.Slot);
                    if (at < 0)
                    {
                        Layers.Add(layer);
                    }
                    else
                    {
                        var sum = Layers[at];
                        sum.Loss += layer.Loss;
                        Layers[at] = sum;
                    }
                }
            }

            // each projectile once, on its arrival: a bullet's later records (its exit
            // through another hitbox, its fragments) share its chain and add nothing; a
            // volley's pellets are chains of their own and add up
            if (h.HasImpact)
            {
                var chain = ShotKeys.ChainRoot(h.ChainId);
                if (chain == null ? !EnergyJ.HasValue : (_energyChains ??= new HashSet<string>()).Add(chain))
                {
                    EnergyJ = (EnergyJ ?? 0f) + LedgerFormat.Finite(h.EnergyJ);
                }
            }

            if (Organ == OrganZone.None)
            {
                Organ = h.Organ;
                OrganDirect = h.OrganDirect;
            }

            Lethal |= h.Lethal;
            OverflowOut |= h.OverflowOut;
            Effects |= LedgerFormat.EffectsOf(h);
        }
    }

    /// <summary>
    /// The ledger on screen: the tooltip of a hit icon in two depths, the totals and the
    /// blood tooltips on the widget's readouts. Pure — the record comes in, rich text for
    /// the game's TextMeshPro goes out; no Unity, no game types, so every rule is checked
    /// at a desk.
    ///
    /// One row is one shot on one part (<see cref="ShotRow"/>): what it cost, what the
    /// armour did, what it left behind, the organ it struck. Columns are laid with
    /// <c>&lt;pos&gt;</c> from widths the caller measures in the tooltip's own font: a
    /// column is as wide as its widest entry, header included. Numbers are monospaced and
    /// right-aligned, and so are the headers above them; text columns are left-aligned.
    /// Only tags of TextMeshPro's core are used — no sprites, whose asset is not
    /// guaranteed — and only glyphs of the WGL4 set the game's fonts and their fallback
    /// carry. Losses are printed without a sign: nothing here ever adds health or
    /// durability. Numbers are invariant: a language changes the words, never the
    /// decimal point.
    /// </summary>
    internal static class LedgerFormat
    {
        /// <summary>What reached the body, from the game's damage type and whether armour
        /// stopped it.</summary>
        public static HitKind KindOf(VictimLedger.Hit h)
        {
            switch (h?.TypeName)
            {
                case "Bullet":
                case "Sniper":
                case "Btr":
                case "GrenadeFragment":
                    return h.Blocked ? HitKind.Blunt : HitKind.Wound;
                case "Explosion":
                case "Landmine":
                case "Artillery":
                case "ThermobaricExplosion":
                    return HitKind.Blast;
                default:
                    return HitKind.Other;
            }
        }

        /// <summary>A record's debuffs: those attached to it, and being winded, which the
        /// record carries as the stamina it cost.</summary>
        internal static HitEffect EffectsOf(VictimLedger.Hit h)
        {
            var effects = h.Effects;
            if (h.HasStamina && h.StaminaLoss > 0f)
            {
                effects |= HitEffect.Winded;
            }

            return effects;
        }

        // ------------------------------------------------------------------ tooltip

        /// <summary>
        /// The tooltip of one hit icon: a header, then one row per shot on
        /// <paramref name="part"/>, in order, or only the shot that killed when the icon is
        /// the lethal one. Basic is "how much, did the armour hold, what it left"; extended
        /// adds the wound and the blunt trauma it was dealt as, the armour's slots and the
        /// energy on arrival. A run of alike rows that did nothing shows as one
        /// (<see cref="Group"/>). No legend: the marks are explained once, on the health
        /// screen (<see cref="Legend"/>). Null when there is nothing to say, so the caller
        /// can leave the game's own text in place.
        /// </summary>
        public static string Tooltip(VictimLedger.Victim v, string part, bool lethalIcon,
            bool extended, LedgerWords w)
        {
            if (v == null || part == null || w == null)
            {
                return null;
            }

            var keys = ShotKeys.Of(v);
            var all = ShotRow.Of(v, part, keys);
            var rows = new List<ShotRow>();
            foreach (var row in all)
            {
                if (!lethalIcon || Figures.Of(row).Lethal)
                {
                    rows.Add(row);
                }
            }

            if (rows.Count == 0)
            {
                return null;
            }

            var lines = new List<string>();
            if (lethalIcon)
            {
                var shotsHere = 0;
                foreach (var row in all)
                {
                    if (!row.OverflowIn && !row.Heal)
                    {
                        shotsHere++;
                    }
                }

                lines.Add(Dim(string.Format(CultureInfo.InvariantCulture, w.Text("lethal.of"),
                                  Num(keys.Position(rows[rows.Count - 1].Key)), Num(keys.Count)) +
                              LedgerStyle.Separator +
                              string.Format(CultureInfo.InvariantCulture, w.Text("lethal.part"),
                                  Num(shotsHere))));
            }

            var groups = Group(rows);
            var skip = groups.Count - LedgerStyle.TooltipMaxLines;
            if (skip > 0)
            {
                var hidden = 0;
                for (var i = 0; i < skip; i++)
                {
                    hidden += groups[i].Count;
                }

                lines.Add(Dim(string.Format(CultureInfo.InvariantCulture, w.Text("earlier"), Num(hidden))));
                groups = groups.GetRange(skip, groups.Count - skip);
            }

            var spec = extended ? ExtendedSpec : BasicSpec;
            var cells = new List<Cell[]>(groups.Count);
            var figures = new List<Figures>(groups.Count);
            foreach (var g in groups)
            {
                var f = Figures.Of(g);
                figures.Add(f);
                cells.Add(RowCells(g, f, extended, w));
            }

            var header = HeaderCells(extended, w);
            var columns = Layout(spec, cells, header, w);

            string lastLabel = null;
            var headerDone = false;
            for (var i = 0; i < groups.Count; i++)
            {
                // what did it — the cartridge, the blade, the fall — once per run of the same
                var first = groups[i][0].First;
                var label = VictimLedger.IsHeal(first) ? w.Text("heal")
                    : string.IsNullOrEmpty(first.Label) ? "?" : first.Label;
                if (label != lastLabel)
                {
                    lastLabel = label;
                    lines.Add(Dim(label));
                }

                if (!headerDone)
                {
                    lines.Add(Dim(RenderHeader(header, columns, w)));
                    headerDone = true;
                }

                lines.Add(Render(cells[i], columns));
            }

            return string.Join("\n", lines.ToArray());
        }

        /// <summary>
        /// The rows as they show. A run of at least <see cref="LedgerStyle.MergeMinRun"/>
        /// adjacent rows of the same cartridge, each of which did nothing worth a row — at
        /// most <see cref="LedgerStyle.MergeNegligibleHp"/> lost, or a spill of overflow —
        /// and left nothing behind (no organ, no death, no debuff, no spill of its own), is
        /// one row: a limb already shot away taking the rest of a burst, a plate stopping
        /// round after round. A spill and a shot never share a run, nor do rows whose armour
        /// did different things (<see cref="Alike"/>). Anything else is a row of its own.
        /// </summary>
        internal static List<List<ShotRow>> Group(List<ShotRow> rows)
        {
            var groups = new List<List<ShotRow>>();
            var run = new List<ShotRow>();

            void Flush()
            {
                if (run.Count >= LedgerStyle.MergeMinRun)
                {
                    groups.Add(new List<ShotRow>(run));
                }
                else
                {
                    foreach (var r in run)
                    {
                        groups.Add(new List<ShotRow> { r });
                    }
                }

                run.Clear();
            }

            foreach (var r in rows)
            {
                if (!Negligible(r))
                {
                    Flush();
                    groups.Add(new List<ShotRow> { r });
                    continue;
                }

                if (run.Count > 0 && !Alike(run[0], r))
                {
                    Flush();
                }

                run.Add(r);
            }

            Flush();
            return groups;
        }

        private static bool Negligible(ShotRow r)
        {
            var f = Figures.Of(r);
            return !r.Heal && (f.Lost <= LedgerStyle.MergeNegligibleHp || r.OverflowIn) &&
                   f.Organ == OrganZone.None && !f.Lethal && !f.OverflowOut &&
                   f.Effects == HitEffect.None;
        }

        /// <summary>Same cartridge, both spills or both shots, and the armour did the same
        /// — none on the way, held, pierced: a run's armour mark speaks for every row in it.</summary>
        private static bool Alike(ShotRow a, ShotRow b)
        {
            if (a.First.Label != b.First.Label || a.OverflowIn != b.OverflowIn)
            {
                return false;
            }

            var fa = Figures.Of(a);
            var fb = Figures.Of(b);
            return fa.ArmourMet == fb.ArmourMet && fa.Pierced == fb.Pierced;
        }

        // ------------------------------------------------------------------ the table's columns

        /// <summary>
        /// What a column holds, which decides how it is laid: words from its left edge,
        /// numbers to its right edge (padded inside the monospaced run, so they line up by
        /// construction), marks — the game's icons or the glyphs that stand in for them —
        /// from its left edge, each mark in a column of its own so that nothing measured
        /// wrong in one can push anything else.
        /// </summary>
        private enum ColumnKind
        {
            Text,
            Number,
            Mark,
        }

        /// <summary>A column: its kind, and whether it hangs on the one before it with only
        /// a mark's gap (the armour's mark and what it lost, the organ's icon and its word,
        /// the health and its spill).</summary>
        private struct ColumnSpec
        {
            public ColumnKind Kind;
            public bool Tight;

            public static ColumnSpec Of(ColumnKind kind, bool tight = false)
            {
                return new ColumnSpec { Kind = kind, Tight = tight };
            }
        }

        // the basic row: death, a spill from elsewhere, health (and its spill on), the run's
        // count, the armour's mark and loss, the debuffs, the organ's icon and word
        private const int BLethal = 0, BInflow = 1, BHp = 2, BSpill = 3, BRun = 4,
            BArmourMark = 5, BArmour = 6, BEffects = 7, BOrganMark = 8, BOrgan = 9;

        private static readonly ColumnSpec[] BasicSpec =
        {
            ColumnSpec.Of(ColumnKind.Mark),
            ColumnSpec.Of(ColumnKind.Mark),
            ColumnSpec.Of(ColumnKind.Number),
            ColumnSpec.Of(ColumnKind.Mark, tight: true),
            ColumnSpec.Of(ColumnKind.Text),
            ColumnSpec.Of(ColumnKind.Mark),
            ColumnSpec.Of(ColumnKind.Number, tight: true),
            ColumnSpec.Of(ColumnKind.Mark),
            ColumnSpec.Of(ColumnKind.Mark),
            ColumnSpec.Of(ColumnKind.Text, tight: true),
        };

        // the extended row: the basic one with the wound and the blunt trauma after the run,
        // the slots after the armour's loss and the energy after the slots
        private const int XLethal = 0, XInflow = 1, XHp = 2, XSpill = 3, XRun = 4, XWound = 5,
            XBlunt = 6, XArmourMark = 7, XArmour = 8, XSlot = 9, XEnergy = 10, XEffects = 11,
            XOrganMark = 12, XOrgan = 13;

        private static readonly ColumnSpec[] ExtendedSpec =
        {
            ColumnSpec.Of(ColumnKind.Mark),
            ColumnSpec.Of(ColumnKind.Mark),
            ColumnSpec.Of(ColumnKind.Number),
            ColumnSpec.Of(ColumnKind.Mark, tight: true),
            ColumnSpec.Of(ColumnKind.Text),
            ColumnSpec.Of(ColumnKind.Number),
            ColumnSpec.Of(ColumnKind.Number),
            ColumnSpec.Of(ColumnKind.Mark),
            ColumnSpec.Of(ColumnKind.Number, tight: true),
            ColumnSpec.Of(ColumnKind.Text, tight: true),
            ColumnSpec.Of(ColumnKind.Number),
            ColumnSpec.Of(ColumnKind.Mark),
            ColumnSpec.Of(ColumnKind.Mark),
            ColumnSpec.Of(ColumnKind.Text, tight: true),
        };

        private static Cell[] RowCells(List<ShotRow> g, Figures f, bool extended, LedgerWords w)
        {
            var cells = new Cell[extended ? ExtendedSpec.Length : BasicSpec.Length];
            for (var i = 0; i < cells.Length; i++)
            {
                cells[i] = Empty();
            }

            cells[extended ? XLethal : BLethal] = f.Lethal
                ? MarkCell(w, (LedgerStyle.LethalIcon, LedgerStyle.LethalGlyph, null))
                : Empty();
            cells[extended ? XInflow : BInflow] = f.OverflowIn
                ? MarkCell(w, (LedgerStyle.OverflowInIcon, LedgerStyle.OverflowInGlyph, null))
                : Empty();
            cells[extended ? XHp : BHp] = HpCell(f);
            cells[extended ? XSpill : BSpill] = f.OverflowOut
                ? MarkCell(w, (LedgerStyle.OverflowOutIcon, LedgerStyle.OverflowOutGlyph, null))
                : Empty();
            cells[extended ? XRun : BRun] = g.Count > 1
                ? Text(LedgerStyle.MergeGlyph + Num(g.Count))
                : Empty();

            if (f.ArmourMet)
            {
                cells[extended ? XArmourMark : BArmourMark] = f.Pierced
                    ? MarkCell(w, (LedgerStyle.PiercedIcon, LedgerStyle.PiercedGlyph, null))
                    : MarkCell(w, (LedgerStyle.HeldIcon, LedgerStyle.HeldGlyph, null));
                cells[extended ? XArmour : BArmour] = Number(Dec(f.ArmourLoss));
            }
            else if (extended)
            {
                cells[XArmour] = Gap();
            }

            cells[extended ? XEffects : BEffects] = EffectsCell(f.Effects, w);
            if (f.Organ != OrganZone.None)
            {
                cells[extended ? XOrganMark : BOrganMark] =
                    MarkCell(w, (LedgerStyle.OrganIcon, null, null));
                cells[extended ? XOrgan : BOrgan] = Text(OrganWord(f.Organ, w),
                    f.OrganDirect ? LedgerStyle.OrganColor : LedgerStyle.PiercedColor);
            }

            if (extended)
            {
                cells[XWound] = f.Wound.HasValue ? Number(Dec(f.Wound.Value)) : Gap();
                cells[XBlunt] = f.Blunt.HasValue ? Number(Dec(f.Blunt.Value)) : Gap();
                cells[XSlot] = SlotCell(f, w);
                cells[XEnergy] = g.Count > 1
                    ? Range(g)
                    : f.EnergyJ.HasValue ? Number(Whole(f.EnergyJ.Value)) : Gap();
            }

            return cells;
        }

        /// <summary>
        /// The header, in both views and at the rows' own size: short words over what is not
        /// self-evident — the health, the armour; in the extended view the wound, the blunt
        /// trauma and the energy (their icons, where the game's or the mod's exist), the
        /// slot. Marks and the organ name themselves.
        /// </summary>
        private static Cell[] HeaderCells(bool extended, LedgerWords w)
        {
            var cells = new Cell[extended ? ExtendedSpec.Length : BasicSpec.Length];
            for (var i = 0; i < cells.Length; i++)
            {
                cells[i] = Empty();
            }

            cells[extended ? XHp : BHp] = Text(w.Hp);
            cells[extended ? XArmour : BArmour] = Text(w.Text("col.armour"));
            if (extended)
            {
                cells[XWound] = Text(w.Text("col.wound"));
                cells[XBlunt] = HeaderMark(LedgerStyle.BluntIcon, "col.blunt", w);
                cells[XEnergy] = HeaderMark(LedgerStyle.EnergyIcon, "col.energy", w);
            }

            return cells;
        }

        /// <summary>
        /// Health lost, coloured by what cost it: an organ the channel struck red, a wound
        /// channel orange — an organ only the temporary cavity reached among them — a blow
        /// with no channel yellow, nothing green. Nothing else shares its cell — the spill on
        /// is a column of its own, so every figure ends on the same line.
        /// </summary>
        private static Cell HpCell(Figures f)
        {
            if (f.Healed > 0f && f.Lost <= 0f)
            {
                return Number("+" + Dec(f.Healed), LedgerStyle.HealColor);
            }

            var text = Dec(f.Lost);
            var color = text == "0" ? LedgerStyle.NoDamageColor
                : f.Organ != OrganZone.None && f.OrganDirect ? LedgerStyle.OrganColor
                : f.Channel || f.Organ != OrganZone.None ? LedgerStyle.PiercedColor
                : LedgerStyle.HeldColor;
            return Number(text, color);
        }

        /// <summary>The debuffs in their fixed order: the icon for each that has one, the
        /// glyph in its colour for the rest.</summary>
        private static Cell EffectsCell(HitEffect effects, LedgerWords w)
        {
            var marks = new List<(string Icon, string Glyph, string Color)>();
            foreach (var effect in LedgerEffects.Order)
            {
                if ((effects & effect) != 0)
                {
                    marks.Add((LedgerStyle.IconOf(effect), LedgerStyle.EffectGlyph(effect),
                        LedgerStyle.EffectColor(effect)));
                }
            }

            return marks.Count == 0 ? Empty() : MarkCell(w, marks.ToArray());
        }

        /// <summary>A header: the column's icon when it can be drawn, else its word.</summary>
        private static Cell HeaderMark(string icon, string key, LedgerWords w)
        {
            var tag = w.Icon?.Invoke(icon);
            return tag != null ? MarkCell(w, (icon, null, null)) : Text(w.Text(key));
        }

        /// <summary>
        /// What was dealt as wound and as blunt trauma, for a projectile; nothing for the
        /// rest. Without the split the whole of it is the one or the other: a stop is all
        /// blunt, a hit through no armour all wound. Null blunt = no armour was there to
        /// make any.
        /// </summary>
        internal static float? WoundOf(VictimLedger.Hit h)
        {
            var kind = KindOf(h);
            if (h.Undelivered || (kind != HitKind.Wound && kind != HitKind.Blunt))
            {
                return null;
            }

            return h.HasBabt ? h.WoundHp : h.Blocked ? 0f : h.RawHp;
        }

        internal static float? BluntOf(VictimLedger.Hit h)
        {
            var kind = KindOf(h);
            if (h.Undelivered || (kind != HitKind.Wound && kind != HitKind.Blunt))
            {
                return null;
            }

            return h.HasBabt ? h.BabtHp : h.Blocked ? h.RawHp : (float?)null;
        }

        // ------------------------------------------------------------------ legend

        /// <summary>
        /// The legend of the health screen, shown beside the tooltips rather than inside
        /// them: one line per mark the tooltips of this body can show — the debuffs it
        /// took, what the armour did, the spills, the folded runs, death, the organ, and
        /// the extended view's icon headers. Colour is never the only carrier: everything
        /// coloured has its mark or word explained here or in the row. Empty when there is
        /// nothing on record.
        /// </summary>
        public static List<string> Legend(VictimLedger.Victim v, LedgerWords w)
        {
            var lines = new List<string>();
            if (v == null || w == null || v.Hits.Count == 0)
            {
                return lines;
            }

            var keys = ShotKeys.Of(v);
            var effects = HitEffect.None;
            bool held = false, pierced = false, spillOut = false, spillIn = false;
            bool merged = false, lethal = false, organ = false, blunt = false, energy = false;

            var parts = new HashSet<string>();
            foreach (var h in v.Hits)
            {
                parts.Add(h.Part);
            }

            foreach (var part in parts)
            {
                foreach (var g in Group(ShotRow.Of(v, part, keys)))
                {
                    var f = Figures.Of(g);
                    effects |= f.Effects;
                    held |= f.ArmourMet && !f.Pierced;
                    pierced |= f.Pierced;
                    spillOut |= f.OverflowOut;
                    spillIn |= f.OverflowIn;
                    merged |= g.Count > 1;
                    lethal |= f.Lethal;
                    organ |= f.Organ != OrganZone.None;
                    blunt |= f.Blunt.HasValue;
                    energy |= f.EnergyJ.HasValue;
                }
            }

            void Entry(string icon, string glyph, string text)
            {
                var tag = icon != null ? w.Icon?.Invoke(icon) : null;
                if (tag != null)
                {
                    lines.Add(tag + " " + text);
                }
                else if (glyph != null)
                {
                    lines.Add(glyph + " " + text);
                }
            }

            foreach (var effect in LedgerEffects.Order)
            {
                if ((effects & effect) != 0)
                {
                    Entry(LedgerStyle.IconOf(effect), LedgerStyle.EffectGlyph(effect),
                        w.Text("effect." + effect.ToString().ToLowerInvariant()));
                }
            }

            if (held) Entry(LedgerStyle.HeldIcon, LedgerStyle.HeldGlyph, w.Text("armour.held"));
            if (pierced) Entry(LedgerStyle.PiercedIcon, LedgerStyle.PiercedGlyph, w.Text("armour.pierced"));
            if (spillOut) Entry(LedgerStyle.OverflowOutIcon, LedgerStyle.OverflowOutGlyph, w.Text("overflow.out"));
            if (spillIn) Entry(LedgerStyle.OverflowInIcon, LedgerStyle.OverflowInGlyph, w.Text("overflow.in"));
            if (merged) lines.Add(LedgerStyle.MergeGlyph + "N " + w.Text("merged"));
            if (lethal) Entry(LedgerStyle.LethalIcon, LedgerStyle.LethalGlyph, w.Text("lethal"));
            if (organ) Entry(LedgerStyle.OrganIcon, null, w.Text("organ.hit"));


            // the extended view's headers: an icon is named here, a short word spelled out
            if (blunt)
            {
                if (w.Icon?.Invoke(LedgerStyle.BluntIcon) != null)
                {
                    Entry(LedgerStyle.BluntIcon, null, w.Text("legend.blunt.full"));
                }
                else
                {
                    lines.Add(w.Text("legend.blunt"));
                }
            }

            if (energy)
            {
                if (w.Icon?.Invoke(LedgerStyle.EnergyIcon) != null)
                {
                    Entry(LedgerStyle.EnergyIcon, null, w.Text("legend.energy.full"));
                }
                else
                {
                    lines.Add(w.Text("legend.energy"));
                }
            }

            lines.Add(w.Text("hint.basic"));

            return lines;
        }

        // ------------------------------------------------------------------ armour

        /// <summary>
        /// Which pieces the shot met, as slots: one piece by its slot alone (<c>Г</c>),
        /// several each with what it lost (<c>2.5 Г, 0.2 г</c>). A gap when no piece is on
        /// record.
        /// </summary>
        private static Cell SlotCell(Figures f, LedgerWords w)
        {
            if (f.Layers == null || f.Layers.Count == 0)
            {
                return TextGap();
            }

            if (f.Layers.Count == 1)
            {
                var only = SlotWord(f.Layers[0].Slot, w);
                return only != null ? Text(only) : TextGap();
            }

            var parts = new string[f.Layers.Count];
            for (var i = 0; i < f.Layers.Count; i++)
            {
                var slot = SlotWord(f.Layers[i].Slot, w);
                parts[i] = Dec(f.Layers[i].Loss) + (slot != null ? " " + slot : "");
            }

            return Text(string.Join(LedgerStyle.LayerSeparator, parts));
        }

        /// <summary>
        /// A slot as the screen writes it: F/B/L/R for plates and the same in lower case for
        /// the built-in packs (in Russian Г/С/Л/П), a short word for the rest (collar,
        /// groin, a helmet's parts). The game's id is matched without regard to case — it
        /// spells some of its own slots in lower case — and every visor slot of a helmet is
        /// one visor. A slot the table does not know shows as its id; none shows nothing.
        /// </summary>
        internal static string SlotWord(string slot, LedgerWords w)
        {
            if (string.IsNullOrEmpty(slot))
            {
                return null;
            }

            var id = slot.ToLowerInvariant();
            if (id.StartsWith(VisorSlotPrefix, StringComparison.Ordinal))
            {
                id = VisorSlotPrefix;
            }

            var key = SlotKeyPrefix + id;
            var word = w.Text(key);
            return string.IsNullOrEmpty(word) || word == key ? slot : word;
        }

        private const string SlotKeyPrefix = "slot.";

        /// <summary>A helmet's visor sits in mod_equipment, mod_equipment_000, …</summary>
        private const string VisorSlotPrefix = "mod_equipment";

        /// <summary>The range of the energy on arrival over a run, "min–max"; a gap when no
        /// row of the run saw its projectile arrive.</summary>
        private static Cell Range(List<ShotRow> g)
        {
            float? min = null, max = null;
            foreach (var row in g)
            {
                var energy = Figures.Of(row).EnergyJ;
                if (!energy.HasValue)
                {
                    continue;
                }

                min = Math.Min(min ?? energy.Value, energy.Value);
                max = Math.Max(max ?? energy.Value, energy.Value);
            }

            if (!min.HasValue)
            {
                return Gap();
            }

            var low = Whole(min.Value);
            var high = Whole(max.Value);
            return Number(low == high ? low : low + LedgerStyle.RangeSeparator + high);
        }

        // ------------------------------------------------------------------ block

        /// <summary>
        /// The totals tooltip on the widget's overall health, two lines at most: the
        /// totals, and how the body died — the part, the cartridge, what that shot cost the
        /// part and the organ it struck — or the volume it bled out at. Empty when there is
        /// nothing. (The blood per part is the blood tooltip's.)
        /// </summary>
        public static List<string> Block(VictimLedger.Victim v, LedgerWords w)
        {
            var lines = new List<string>();
            if (w == null)
            {
                return lines;
            }

            var keys = ShotKeys.Of(v);
            if (v != null && v.Hits.Count > 0)
            {
                float hp = 0f, armour = 0f, stamina = 0f;
                var bluntShots = new HashSet<string>();
                foreach (var h in v.Hits)
                {
                    hp += Finite(h.AppliedHp);
                    armour += Finite(h.ArmorLoss);
                    if (h.HasStamina)
                    {
                        stamina += Finite(h.StaminaLoss);
                    }

                    if (KindOf(h) == HitKind.Blunt)
                    {
                        bluntShots.Add(keys.Of(h));
                    }
                }

                var items = new List<string>
                {
                    Num(keys.Count) + " " + w.Plural(keys.Count, "hits"),
                    Dec(hp) + " " + w.Hp,
                };
                if (bluntShots.Count > 0)
                {
                    items.Add(Num(bluntShots.Count) + " " + w.Text("block.blunt"));
                }

                if (Dec(armour) != "0")
                {
                    items.Add(w.Text("col.armour") + " " + Dec(armour));
                }

                if (Whole(stamina) != "0")
                {
                    items.Add(Paint(w.Text("block.stamina") + " " + Whole(stamina),
                        LedgerStyle.StaminaColor));
                }

                if (v.Dropped > 0)
                {
                    items.Add(string.Format(CultureInfo.InvariantCulture, w.Text("earlier"),
                        Num(v.Dropped)));
                }

                lines.Add(string.Join(LedgerStyle.Separator, items.ToArray()));
            }

            var lethal = v?.LethalHit;
            if (lethal != null)
            {
                // the killing shot's row on the part it died through
                var lost = Finite(lethal.AppliedHp);
                var organ = lethal.Organ;
                foreach (var row in ShotRow.Of(v, lethal.Part, keys))
                {
                    if (row.Records.Contains(lethal))
                    {
                        var f = Figures.Of(row);
                        lost = f.Lost;
                        organ = f.Organ;
                        break;
                    }
                }

                if (organ == OrganZone.None)
                {
                    organ = OrganOfShot(v, keys, lethal);
                }

                lines.Add((w.Icon?.Invoke(LedgerStyle.LethalIcon) ?? LedgerStyle.LethalGlyph + " ") + (w.Part(lethal.Part) ?? lethal.Part) +
                          LedgerStyle.Separator +
                          (string.IsNullOrEmpty(lethal.Label) ? "?" : lethal.Label) +
                          LedgerStyle.Separator + Dec(lost) +
                          (organ != OrganZone.None
                              ? " " + (w.Icon?.Invoke(LedgerStyle.OrganIcon) ?? "") + Paint(OrganWord(organ, w), LedgerStyle.OrganColor)
                              : ""));
            }
            else if (v != null && v.Exsanguinated)
            {
                lines.Add(LedgerStyle.BledOutGlyph + " " + w.Text("bledOut") + " " +
                          Whole(v.DeathCurMl) + "/" + Whole(v.DeathMaxMl) + " " + w.Text("ml") +
                          BloodDeathWord(v.BloodDeath, w));
            }

            return lines;
        }

        /// <summary>Which death of the circulation it was, after a separator; nothing for the
        /// volume backstop, which the volume beside it already says.</summary>
        private static string BloodDeathWord(Blood.BloodDeath cause, LedgerWords w)
        {
            switch (cause)
            {
                case Blood.BloodDeath.Collapse:
                    return LedgerStyle.Separator + w.Text("bledOut.collapse");
                case Blood.BloodDeath.OxygenDebt:
                    return LedgerStyle.Separator + w.Text("bledOut.debt");
                default:
                    return "";
            }
        }

        /// <summary>The first organ the killing shot struck anywhere on the body — the
        /// cavity a central wound continues from, the part a bullet crossed first.</summary>
        private static OrganZone OrganOfShot(VictimLedger.Victim v, ShotKeys keys,
            VictimLedger.Hit lethal)
        {
            var shot = keys.Of(lethal);
            foreach (var h in v.Hits)
            {
                if (h.Organ != OrganZone.None && keys.Of(h) == shot)
                {
                    return h.Organ;
                }
            }

            return OrganZone.None;
        }

        // ------------------------------------------------------------------ blood

        /// <summary>One body part's blood, as the blood tooltip shows it.</summary>
        internal struct BleedRow
        {
            /// <summary>Index into the per-part books (the game's body part order).</summary>
            public int Slot;

            /// <summary>Blood leaving the part, ml/s; null when it is not bleeding (a body:
            /// was not bleeding when it died).</summary>
            public float? RateMlSec;

            /// <summary>How long its bleed has gone on — or went on, once stopped.</summary>
            public float Seconds;

            public float ExternalMl;
            public float InternalMl;
        }

        /// <summary>
        /// The parts that lost blood or are bleeding, from the per-part books, in body
        /// order. A dead body bleeds no more: its "now" is the last moment anything left
        /// it, so what was bleeding when it died still reads as bleeding, at the rate it
        /// had. <paramref name="gapSec"/> is how long a pause ends a bleed.
        /// </summary>
        internal static List<BleedRow> Bleeds(float[] external, float[] internalMl, float[] since,
            float[] last, float[] rateAtLast, float now, bool alive, float gapSec)
        {
            var rows = new List<BleedRow>();
            if (external == null || internalMl == null || since == null || last == null ||
                rateAtLast == null)
            {
                return rows;
            }

            var n = Math.Min(Math.Min(external.Length, internalMl.Length),
                Math.Min(Math.Min(since.Length, last.Length), rateAtLast.Length));
            var reference = now;
            if (!alive)
            {
                reference = NoTime;
                for (var p = 0; p < n; p++)
                {
                    reference = Math.Max(reference, last[p]);
                }
            }

            for (var p = 0; p < n; p++)
            {
                var bleeding = last[p] >= 0f && reference - last[p] <= gapSec;
                var lost = Finite(external[p]) + Finite(internalMl[p]);
                if (Whole(lost) == "0" && !bleeding)
                {
                    continue;
                }

                var end = bleeding && alive ? now : last[p];
                rows.Add(new BleedRow
                {
                    Slot = p,
                    RateMlSec = bleeding ? Finite(rateAtLast[p]) : (float?)null,
                    Seconds = since[p] >= 0f && end >= since[p] ? end - since[p] : 0f,
                    ExternalMl = Finite(external[p]),
                    InternalMl = Finite(internalMl[p]),
                });
            }

            return rows;
        }

        /// <summary>
        /// The blood tooltip, in the hit tooltip's columns: each part that bled, how fast
        /// it is losing blood now, how long it has bled, how much went out of the body and
        /// how much into it; a total under them. <paramref name="names"/> are the parts as
        /// the screen names them, by slot; <paramref name="rateNow"/> is the body's whole
        /// loss right now, null for a dead body.
        /// </summary>
        private static readonly ColumnSpec[] BloodSpec =
        {
            ColumnSpec.Of(ColumnKind.Text),
            ColumnSpec.Of(ColumnKind.Number),
            ColumnSpec.Of(ColumnKind.Number),
            ColumnSpec.Of(ColumnKind.Number),
            ColumnSpec.Of(ColumnKind.Number),
        };

        public static string BloodTooltip(List<BleedRow> rows, IReadOnlyList<string> names,
            float? rateNow, LedgerWords w, string vitals = null)
        {
            if (w == null)
            {
                return null;
            }

            var head = string.IsNullOrEmpty(vitals) ? "" : vitals + "\n";
            if (rows == null || rows.Count == 0)
            {
                return head + Dim(w.Text("blood.none"));
            }

            var cells = new List<Cell[]>(rows.Count + 1);
            float external = 0f, inside = 0f;
            foreach (var r in rows)
            {
                external += r.ExternalMl;
                inside += r.InternalMl;
                var name = names != null && r.Slot < names.Count ? names[r.Slot] : Num(r.Slot);
                cells.Add(new[]
                {
                    Text(name),
                    r.RateMlSec.HasValue ? Number(Dec(r.RateMlSec.Value)) : Gap(),
                    r.Seconds > 0f ? Number(Clock(r.Seconds)) : Gap(),
                    Number(Whole(r.ExternalMl), dim: Whole(r.ExternalMl) == "0"),
                    Number(Whole(r.InternalMl), dim: Whole(r.InternalMl) == "0"),
                });
            }

            var total = new[]
            {
                Text(w.Text("blood.total")),
                rateNow.HasValue ? Number(Dec(rateNow.Value)) : Gap(),
                Gap(),
                Number(Whole(external), dim: Whole(external) == "0"),
                Number(Whole(inside), dim: Whole(inside) == "0"),
            };
            cells.Add(total);

            var header = new[]
            {
                Text(w.Text("blood.col.part")),
                Text(w.Text("blood.col.rate")),
                Text(w.Text("blood.col.time")),
                Text(w.Text("blood.col.ext")),
                Text(w.Text("blood.col.int")),
            };

            var columns = Layout(BloodSpec, cells, header, w);
            var lines = new List<string> { Dim(RenderHeader(header, columns, w)) };
            for (var i = 0; i < cells.Count; i++)
            {
                var row = Render(cells[i], columns);
                lines.Add(i == cells.Count - 1 ? Dim(row) : row);
            }

            return head + string.Join("\n", lines.ToArray());
        }

        /// <summary>
        /// The blood tooltip's head line — the two resources side by side, as the Health tab
        /// shows them: <c>blood 4.50/5.99 L · pressure 95%</c>, the volume in litres to the
        /// hundredth, the pressure in percent of the resting one and painted as a warning
        /// under the shock line.
        /// </summary>
        public static string Vitals(float curMl, float maxMl, float pressureShare, float shockShare,
            LedgerWords w)
        {
            if (w == null)
            {
                return null;
            }

            var pressure = Whole(pressureShare * PercentScale) + "%";
            return w.Text("blood.volume") + " " + Blood.BloodReadout.Liters(curMl) + "/" +
                   Blood.BloodReadout.Liters(maxMl) + " " + w.Text("l") + LedgerStyle.Separator + w.Text("blood.pressure") + " " +
                   (pressureShare < shockShare ? Paint(pressure, LedgerStyle.OrganColor) : pressure);
        }

        private const float PercentScale = 100f;

        /// <summary>Minutes and seconds, "0:41", "12:05".</summary>
        internal static string Clock(float seconds)
        {
            var whole = (int)Math.Floor(Math.Max(0f, Finite(seconds)));
            return Num(whole / SecondsPerMinute) + ":" +
                   (whole % SecondsPerMinute).ToString("00", CultureInfo.InvariantCulture);
        }

        private const int SecondsPerMinute = 60;

        /// <summary>The books' "never": a part that has not bled has this as its times.</summary>
        private const float NoTime = -1f;


        // ------------------------------------------------------------------ columns

        /// <summary>
        /// One cell: its rich text and the text that shows (what a word is measured by, what
        /// a number is padded by); for a mark cell, how wide its marks set, worked out where
        /// they were made; whether it only says "no data".
        /// </summary>
        private struct Cell
        {
            public string Rich;
            public string Plain;
            public float MarkEm;
            public bool Gap;

            public bool HasContent => !string.IsNullOrEmpty(Rich);
        }

        /// <summary>Where each column starts, how wide it is, em; how many characters a
        /// number column's figures are padded to; the header's width and where its span
        /// starts (a column hung on the one before shares its header room).</summary>
        private sealed class Columns
        {
            public ColumnSpec[] Spec;
            public float[] X;
            public float[] Width;
            public int[] Chars;
            public float[] HeaderWidth;
            public int[] SpanStart;
        }

        private static Cell Empty()
        {
            return new Cell { Rich = "", Plain = "" };
        }

        private static Cell Text(string text, string color = null)
        {
            text = text ?? "";
            return new Cell { Rich = Paint(text, color), Plain = text };
        }

        private static Cell Number(string text, string color = null, bool dim = false)
        {
            text = text ?? "";
            var rich = dim ? Dim(text) : text;
            return new Cell { Rich = Paint(rich, color), Plain = text };
        }

        /// <summary>No data, in a number column: a dash, padded like a figure.</summary>
        private static Cell Gap()
        {
            return new Cell
            {
                Rich = Dim(LedgerStyle.Missing),
                Plain = LedgerStyle.Missing,
                Gap = true,
            };
        }

        /// <summary>No data, in a word column.</summary>
        private static Cell TextGap()
        {
            var cell = Gap();
            return cell;
        }

        /// <summary>
        /// A cell of marks: each the icon when it can be drawn, else its glyph in its colour
        /// (a mark with neither is left out), a mark's gap between them. Its width is the
        /// icons as the tooltip's own label sets them (<see cref="LedgerWords.IconEm"/>) and
        /// the glyphs measured.
        /// </summary>
        private static Cell MarkCell(LedgerWords w, params (string Icon, string Glyph, string Color)[] marks)
        {
            var rich = new StringBuilder();
            var em = 0f;
            foreach (var mark in marks)
            {
                var tag = mark.Icon != null ? w.Icon?.Invoke(mark.Icon) : null;
                if (tag == null && string.IsNullOrEmpty(mark.Glyph))
                {
                    continue;
                }

                if (rich.Length > 0)
                {
                    rich.Append("<space=").Append(Em(LedgerStyle.MarkGapEm)).Append("em>");
                    em += LedgerStyle.MarkGapEm;
                }

                if (tag != null)
                {
                    rich.Append(tag);
                    em += IconWidth(tag, w);
                }
                else
                {
                    rich.Append(Paint(mark.Glyph, mark.Color));
                    em += Measure(mark.Glyph, w);
                }
            }

            return new Cell { Rich = rich.ToString(), Plain = "", MarkEm = em };
        }

        private static float IconWidth(string tag, LedgerWords w)
        {
            var em = w.IconEm != null ? w.IconEm(tag) : LedgerStyle.IconEm;
            return float.IsNaN(em) || float.IsInfinity(em) || em <= 0f ? LedgerStyle.IconEm : em;
        }

        private static float WidthOf(Cell c, ColumnKind kind, LedgerWords w)
        {
            if (!c.HasContent)
            {
                return 0f;
            }

            switch (kind)
            {
                case ColumnKind.Number:
                    return c.Plain.Length * LedgerStyle.MonoEm;
                case ColumnKind.Mark:
                    return c.MarkEm;
                default:
                    return c.MarkEm > 0f ? c.MarkEm : Measure(c.Plain, w);
            }
        }

        private static float Measure(string text, LedgerWords w)
        {
            var em = w.TextEm != null ? w.TextEm(text) : LedgerWords.EstimateEm(text);
            return float.IsNaN(em) || float.IsInfinity(em) || em < 0f
                ? LedgerWords.EstimateEm(text)
                : em;
        }

        /// <summary>
        /// The columns: each as wide as its widest entry. A column no row has data in
        /// takes no room and loses its header too — a column of dashes says nothing. A
        /// header sits over its column and over the columns hung on it (the armour's mark
        /// and its loss share "armour"); when it is wider than that span the column widens.
        /// Columns are a column gap apart, a hung column a mark's gap from its neighbour.
        /// </summary>
        private static Columns Layout(ColumnSpec[] spec, List<Cell[]> rows, Cell[] header, LedgerWords w)
        {
            var count = spec.Length;
            var width = new float[count];
            var chars = new int[count];
            var data = new bool[count];
            foreach (var row in rows)
            {
                for (var i = 0; i < count && i < row.Length; i++)
                {
                    var cell = row[i];
                    if (!cell.HasContent)
                    {
                        continue;
                    }

                    data[i] |= !cell.Gap;
                    width[i] = Math.Max(width[i], WidthOf(cell, spec[i].Kind, w));
                    if (spec[i].Kind == ColumnKind.Number)
                    {
                        chars[i] = Math.Max(chars[i], cell.Plain.Length);
                    }
                }
            }

            for (var i = 0; i < count; i++)
            {
                if (!data[i])
                {
                    width[i] = 0f;
                    chars[i] = 0;
                }
            }

            // a column hung on the one before shares its header room
            var spanStart = new int[count];
            for (var i = 0; i < count; i++)
            {
                spanStart[i] = i;
                for (var j = i; j > 0 && spec[j].Tight && data[j - 1]; j--)
                {
                    spanStart[i] = j - 1;
                }
            }

            float GapBefore(int i, bool anyBefore) =>
                !anyBefore ? 0f : spec[i].Tight ? LedgerStyle.MarkGapEm : LedgerStyle.ColumnGapEm;

            var headerWidth = new float[count];
            if (header != null)
            {
                for (var i = 0; i < count && i < header.Length; i++)
                {
                    if (!data[i] || !header[i].HasContent)
                    {
                        continue;
                    }

                    headerWidth[i] = WidthOf(header[i],
                        header[i].MarkEm > 0f ? ColumnKind.Mark : ColumnKind.Text, w);
                    var span = width[i];
                    for (var j = spanStart[i]; j < i; j++)
                    {
                        span += width[j] + GapBefore(j + 1, true);
                    }

                    // a header may reach half a gap past its span on its free side — left of a
                    // right-aligned one, right of a left-aligned one — and no further, so two
                    // headers never meet; only what still does not fit widens the column
                    var right = spec[i].Kind == ColumnKind.Number;
                    var room = (right ? AnyData(data, 0, spanStart[i]) : AnyData(data, i + 1, count))
                        ? LedgerStyle.ColumnGapEm / 2f
                        : 0f;
                    if (headerWidth[i] > span + room)
                    {
                        width[i] += headerWidth[i] - span - room;
                    }
                }
            }

            var x = new float[count];
            var at = 0f;
            var any = false;
            for (var i = 0; i < count; i++)
            {
                if (!data[i])
                {
                    x[i] = at;
                    continue;
                }

                at += GapBefore(i, any);
                x[i] = at;
                at += width[i];
                any = true;
            }

            return new Columns
            {
                Spec = spec,
                X = x,
                Width = width,
                Chars = chars,
                HeaderWidth = headerWidth,
                SpanStart = spanStart,
            };
        }

        private static bool AnyData(bool[] data, int from, int to)
        {
            for (var i = from; i < to && i < data.Length; i++)
            {
                if (data[i])
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// A row of cells, each placed at its column's left edge. A figure is padded on
        /// the left inside its monospaced run to its column's character count, so every
        /// figure of a column ends on the same line whatever the font does.
        /// </summary>
        private static string Render(Cell[] cells, Columns columns)
        {
            var sb = new StringBuilder();
            for (var i = 0; i < cells.Length && i < columns.Width.Length; i++)
            {
                var c = cells[i];
                if (!c.HasContent || columns.Width[i] <= 0f)
                {
                    continue;
                }

                if (columns.X[i] > 0f)
                {
                    sb.Append("<pos=").Append(Em(columns.X[i])).Append("em>");
                }

                if (columns.Spec[i].Kind == ColumnKind.Number)
                {
                    var pad = Math.Max(0, columns.Chars[i] - c.Plain.Length);
                    sb.Append("<mspace=").Append(Em(LedgerStyle.MonoEm)).Append("em>")
                        .Append(' ', pad).Append(c.Rich).Append("</mspace>");
                }
                else
                {
                    sb.Append(c.Rich);
                }
            }

            return sb.ToString();
        }

        /// <summary>
        /// The header line, at the rows' own size: over a number column it ends where the
        /// figures end, over anything else it starts where its span starts.
        /// </summary>
        private static string RenderHeader(Cell[] header, Columns columns, LedgerWords w)
        {
            var sb = new StringBuilder();
            for (var i = 0; i < header.Length && i < columns.Width.Length; i++)
            {
                var c = header[i];
                if (!c.HasContent || columns.Width[i] <= 0f)
                {
                    continue;
                }

                var at = columns.Spec[i].Kind == ColumnKind.Number
                    ? columns.X[i] + columns.Width[i] - columns.HeaderWidth[i]
                    : columns.X[columns.SpanStart[i]];
                if (at > 0f)
                {
                    sb.Append("<pos=").Append(Em(at)).Append("em>");
                }

                sb.Append(c.Rich);
            }

            return sb.ToString();
        }

        // ------------------------------------------------------------------ words and numbers

        private static string OrganWord(OrganZone organ, LedgerWords w)
        {
            return w.Text("organ." + organ.ToString().ToLowerInvariant());
        }

        private static string Paint(string text, string color)
        {
            return color == null ? text : "<color=" + color + ">" + text + "</color>";
        }

        private static string Dim(string text)
        {
            return "<alpha=" + LedgerStyle.DimAlpha + ">" + text + "<alpha=" + LedgerStyle.FullAlpha + ">";
        }

        private static string Em(float value)
        {
            return value.ToString("0.##", CultureInfo.InvariantCulture);
        }

        private static string Dec(float value)
        {
            return Finite(value).ToString("0.#", CultureInfo.InvariantCulture);
        }

        private static string Whole(float value)
        {
            return Finite(value).ToString("0", CultureInfo.InvariantCulture);
        }

        private static string Num(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        internal static float Finite(float value)
        {
            return float.IsNaN(value) || float.IsInfinity(value) ? 0f : value;
        }
    }
}
