using System;
using System.Collections.Generic;
using System.Globalization;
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

        /// <summary>Debuffs that bleed or destroy.</summary>
        public const string EffectRedColor = OrganColor;

        /// <summary>Debuffs that hurt, shake or break.</summary>
        public const string EffectYellowColor = HeldColor;

        /// <summary>Stamina, as the game's own bar.</summary>
        public const string StaminaColor = "#64B5F6";

        public const string LethalColor = "#FFFFFF";

        /// <summary>Alpha of what is service text or a gap rather than data.</summary>
        public const string DimAlpha = "#66";

        public const string FullAlpha = "#FF";

        /// <summary>Size of the legend and the column header against the rows, %.</summary>
        public const int LegendSizePct = 75;

        public const int PercentScale = 100;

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

        /// <summary>Health still on its way: the damage lag has not delivered it.</summary>
        public const string PendingGlyph = "…";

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

        /// <summary>Between the glyph entries of the legend.</summary>
        public const string LegendGap = "  ";

        /// <summary>The header's size against the rows', as a factor.</summary>
        public static float HeaderScale => LegendSizePct / (float)PercentScale;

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
    /// wound or the overflow of an earlier record, or when it came from the same
    /// projectile chain (the chain's root serial, the part of the journal's chain id
    /// before the slash). A record with no chain — a fall, a blast nobody saw arrive — is
    /// a shot of its own.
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
                string key = null;
                if (h.CentralOf > 0)
                {
                    bySeq.TryGetValue(h.CentralOf, out key);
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

        /// <summary>
        /// The rows of <paramref name="part"/>, in the order of their first records: the
        /// records of one shot gather into one row wherever they lie in the list (a
        /// fragment can land after other shots), a spill of overflow is a row by itself.
        /// </summary>
        public static List<ShotRow> Of(VictimLedger.Victim v, string part, ShotKeys keys)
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
    /// when any record touched it; the energy is the projectile's on arrival at the part,
    /// from the first record that saw it; the organ is the first one struck; debuffs are
    /// every record's.
    /// </summary>
    internal struct Figures
    {
        public float Lost;

        /// <summary>Health the rows have cost but the body has not given up yet (damage lag).</summary>
        public float Pending;
        public float? Wound;
        public float? Blunt;
        public float ArmourLoss;
        public List<VictimLedger.ArmourLayer> Layers;
        public bool ArmourMet;
        public float? EnergyJ;
        public OrganZone Organ;
        public bool Lethal;
        public bool OverflowOut;
        public bool OverflowIn;
        public HitEffect Effects;

        /// <summary>A wound channel was cut.</summary>
        public bool Channel => Wound.HasValue && Wound.Value > 0f;

        public bool Pierced => ArmourMet && Channel;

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
            Pending += LedgerFormat.Finite(h.PendingHp);
            ArmourLoss += LedgerFormat.Finite(h.ArmorLoss);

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

            if (!EnergyJ.HasValue && h.HasImpact)
            {
                EnergyJ = LedgerFormat.Finite(h.EnergyJ);
            }

            if (Organ == OrganZone.None)
            {
                Organ = h.Organ;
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
        /// The tooltip of one hit icon: one row per shot on <paramref name="part"/>, in
        /// order, or only the shot that killed when the icon is the lethal one. Basic is
        /// "how much, did the armour hold, what it left"; extended adds the wound and the
        /// blunt trauma it was dealt as, the armour's slots and the energy on arrival. A run
        /// of alike rows that did nothing shows as one (<see cref="Group"/>). Null when
        /// there is nothing to say, so the caller can leave the game's own text in place.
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

            // how wide the lines other than the table and the legend come out: the window
            // is at least that wide anyway, so the legend may use it
            var serviceEm = 0f;
            void Service(string text)
            {
                lines.Add(Dim(text));
                serviceEm = Math.Max(serviceEm, Measure(text, w));
            }

            if (lethalIcon)
            {
                var shotsHere = 0;
                foreach (var row in all)
                {
                    if (!row.OverflowIn)
                    {
                        shotsHere++;
                    }
                }

                Service(string.Format(CultureInfo.InvariantCulture, w.Text("lethal.of"),
                            Num(keys.Position(rows[rows.Count - 1].Key)), Num(keys.Count)) +
                        LedgerStyle.Separator +
                        string.Format(CultureInfo.InvariantCulture, w.Text("lethal.part"),
                            Num(shotsHere)));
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

                Service(string.Format(CultureInfo.InvariantCulture, w.Text("earlier"), Num(hidden)));
                groups = groups.GetRange(skip, groups.Count - skip);
            }

            var figures = new List<Figures>(groups.Count);
            var spills = false;
            foreach (var g in groups)
            {
                var f = Figures.Of(g);
                figures.Add(f);
                spills |= f.OverflowOut;
            }

            var cells = new List<Cell[]>(groups.Count);
            for (var i = 0; i < groups.Count; i++)
            {
                cells.Add(extended
                    ? ExtendedRow(groups[i], figures[i], spills, w)
                    : BasicRow(groups[i], figures[i], spills, w));
            }

            var header = extended ? ExtendedHeader(w) : BasicHeader(w);
            var columns = Layout(cells, header, w);

            string lastLabel = null;
            var headerDone = header == null;
            for (var i = 0; i < groups.Count; i++)
            {
                var first = groups[i][0].First;
                if (string.IsNullOrEmpty(first.SourceId))
                {
                    lastLabel = null; // a fall or a blast breaks the run of one cartridge
                }
                else if (first.Label != lastLabel)
                {
                    lastLabel = first.Label;
                    Service(string.IsNullOrEmpty(first.Label) ? "?" : first.Label);
                }

                if (!headerDone)
                {
                    lines.Add(Small(Dim(RenderHeader(header, columns))));
                    headerDone = true;
                }

                var line = Render(cells[i], columns, w);
                lines.Add(figures[i].Lethal ? Lethal(line) : line);
            }

            // the legend wraps inside what the table and the lines above it already take
            // up, so it never makes the window wider than the data it explains
            var width = Math.Max(TableWidth(columns), serviceEm);
            foreach (var legend in Wrap(Legend(groups, figures, extended, w), width, w))
            {
                lines.Add(Small(Dim(legend)));
            }

            return string.Join("\n", lines.ToArray());
        }

        /// <summary>From the first column's start to the last one's end, em.</summary>
        private static float TableWidth(Columns columns)
        {
            var end = columns.X[columns.X.Length - 1];
            return end > 0f ? end - LedgerStyle.ColumnGapEm : 0f;
        }

        /// <summary>A legend entry, what separates it from the one before, and the icon it
        /// opens with when the icon can be drawn (its glyph is then not in the text).</summary>
        private struct Chunk
        {
            public string Gap;
            public string Lead;
            public string Text;
        }

        /// <summary>
        /// The legend's entries laid into lines no wider than <paramref name="widthEm"/> at
        /// the legend's size: a line breaks between entries, and an entry wider than a
        /// whole line breaks between its words. A line always takes at least one word.
        /// Widths are its text measured plus its icons counted, the way a row's are.
        /// </summary>
        private static List<string> Wrap(List<Chunk> chunks, float widthEm, LedgerWords w)
        {
            var lines = new List<string>();
            var line = "";
            var plain = "";
            var icons = 0;

            bool Fits(string text, int count) =>
                (Measure(text, w) + count * LedgerStyle.IconEm) * LedgerStyle.HeaderScale <= widthEm;

            void Put(string gap, string lead, string text)
            {
                var piece = (lead ?? "") + text;
                var count = lead != null ? 1 : 0;
                if (line.Length == 0)
                {
                    line = piece;
                    plain = text;
                    icons = count;
                }
                else if (Fits(plain + gap + text, icons + count))
                {
                    line += gap + piece;
                    plain += gap + text;
                    icons += count;
                }
                else
                {
                    lines.Add(line);
                    line = piece;
                    plain = text;
                    icons = count;
                }
            }

            foreach (var chunk in chunks)
            {
                if (Fits(chunk.Text, chunk.Lead != null ? 1 : 0))
                {
                    Put(chunk.Gap, chunk.Lead, chunk.Text);
                    continue;
                }

                // wider than a line by itself: word by word, the first word keeping the gap
                // and the icon
                var words = chunk.Text.Split(' ');
                Put(chunk.Gap, chunk.Lead, words[0]);
                for (var i = 1; i < words.Length; i++)
                {
                    Put(" ", null, words[i]);
                }
            }

            if (line.Length > 0)
            {
                lines.Add(line);
            }

            return lines;
        }

        /// <summary>
        /// The rows as they show. A run of at least <see cref="LedgerStyle.MergeMinRun"/>
        /// adjacent rows of the same cartridge, each of which did nothing worth a row — at
        /// most <see cref="LedgerStyle.MergeNegligibleHp"/> lost, or a spill of overflow —
        /// and left nothing behind (no organ, no death, no debuff, no spill of its own), is
        /// one row: a limb already shot away taking the rest of a burst, a plate stopping
        /// round after round. A spill and a shot never share a run, nor do rows whose armour
        /// did different things (<see cref="Alike"/>). Anything else is a row
        /// of its own.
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
            return (f.Lost <= LedgerStyle.MergeNegligibleHp || r.OverflowIn) &&
                   !(f.Pending > 0f) &&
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

        /// <summary>
        /// Death, a spill from elsewhere, health lost (coloured by what cost it) with a
        /// plus when some of it spilled on, the run's count, the armour, the debuffs, the
        /// organ.
        /// </summary>
        private static Cell[] BasicRow(List<ShotRow> g, Figures f, bool spills, LedgerWords w)
        {
            return new[]
            {
                f.Lethal ? Mark(LedgerStyle.LethalIcon, LedgerStyle.LethalGlyph, null, w) : Text(""),
                f.OverflowIn ? Mark(LedgerStyle.OverflowInIcon, LedgerStyle.OverflowInGlyph, null, w) : Text(""),
                HpCell(f, spills, w),
                Text(g.Count > 1 ? LedgerStyle.MergeGlyph + Num(g.Count) : ""),
                f.ArmourMet ? ArmourCell(f, w) : Text(""),
                EffectsCell(f.Effects, w),
                OrganCell(f.Organ, w),
            };
        }

        /// <summary>The basic view's header: only the columns that are not explained by
        /// their own marks — the health, the armour.</summary>
        private static Cell[] BasicHeader(LedgerWords w)
        {
            return new[]
            {
                Text(""),
                Text(""),
                Text(w.Hp),
                Text(""),
                Text(w.Text("col.armour")),
                Text(""),
                Text(""),
            };
        }

        /// <summary>
        /// The basic row with what was dealt split into wound and blunt trauma, the armour's
        /// slots and the energy on arrival between the armour and the debuffs. Dealt is not
        /// a column of its own — it is the wound and the blunt trauma.
        /// </summary>
        private static Cell[] ExtendedRow(List<ShotRow> g, Figures f, bool spills, LedgerWords w)
        {
            return new[]
            {
                f.Lethal ? Mark(LedgerStyle.LethalIcon, LedgerStyle.LethalGlyph, null, w) : Text(""),
                f.OverflowIn ? Mark(LedgerStyle.OverflowInIcon, LedgerStyle.OverflowInGlyph, null, w) : Text(""),
                HpCell(f, spills, w),
                Text(g.Count > 1 ? LedgerStyle.MergeGlyph + Num(g.Count) : ""),
                f.Wound.HasValue ? Number(Dec(f.Wound.Value)) : Gap(),
                f.Blunt.HasValue ? Number(Dec(f.Blunt.Value)) : Gap(),
                f.ArmourMet ? ArmourCell(f, w) : Gap(),
                SlotCell(f, w),
                g.Count > 1 ? Range(g) : f.EnergyJ.HasValue ? Number(Whole(f.EnergyJ.Value)) : Gap(),
                EffectsCell(f.Effects, w),
                OrganCell(f.Organ, w),
            };
        }

        /// <summary>Short headers — a word no wider than the numbers under it; the
        /// abbreviated ones are spelled out in the legend.</summary>
        private static Cell[] ExtendedHeader(LedgerWords w)
        {
            return new[]
            {
                Text(""),
                Text(""),
                Text(w.Hp),
                Text(""),
                Text(w.Text("col.wound")),
                HeaderMark(LedgerStyle.BluntIcon, "col.blunt", w),
                Text(w.Text("col.armour")),
                Text(w.Text("col.slot")),
                HeaderMark(LedgerStyle.EnergyIcon, "col.energy", w),
                Text(""),
                Text(""),
            };
        }

        /// <summary>
        /// Health lost, coloured by what cost it: an organ red, a wound channel orange, a
        /// blow with no channel yellow, nothing green. A plus after it when some of what
        /// was dealt spilled into other parts; where any row of the table has one, the
        /// rest keep its place, so the figures stay aligned.
        /// </summary>
        private static Cell HpCell(Figures f, bool spills, LedgerWords w)
        {
            var text = Dec(f.Lost);
            var color = text == "0" ? LedgerStyle.NoDamageColor
                : f.Organ != OrganZone.None ? LedgerStyle.OrganColor
                : f.Channel ? LedgerStyle.PiercedColor
                : LedgerStyle.HeldColor;
            var cell = Number(text, color);

            // a hit whose health is still on its way (the damage lag) says so beside the
            // figure: what it shows is what has landed
            if (f.Pending > 0f)
            {
                cell.Rich += LedgerStyle.PendingGlyph;
                cell.Plain += LedgerStyle.PendingGlyph;
            }

            if (!spills)
            {
                return cell;
            }

            var icon = w.Icon?.Invoke(LedgerStyle.OverflowOutIcon);
            if (icon != null)
            {
                // the icon after the number, the place kept by an equal space elsewhere
                cell.Tail = f.OverflowOut
                    ? icon
                    : "<space=" + Em(LedgerStyle.IconEm) + "em>";
                cell.TailEm = LedgerStyle.IconEm;
                return cell;
            }

            var tail = f.OverflowOut ? LedgerStyle.OverflowOutGlyph : " ";
            cell.Rich += tail;
            cell.Plain += tail;
            return cell;
        }

        /// <summary>What the armour did — its icon, or its glyph — and the durability lost
        /// over every piece the shot met.</summary>
        private static Cell ArmourCell(Figures f, LedgerWords w)
        {
            var icon = f.Pierced ? LedgerStyle.PiercedIcon : LedgerStyle.HeldIcon;
            var glyph = f.Pierced ? LedgerStyle.PiercedGlyph : LedgerStyle.HeldGlyph;
            var tag = w.Icon?.Invoke(icon);
            if (tag == null)
            {
                return Number(glyph + " " + Dec(f.ArmourLoss));
            }

            var cell = Number(Dec(f.ArmourLoss));
            cell.Lead = tag;
            cell.LeadEm = LedgerStyle.IconEm;
            return cell;
        }

        /// <summary>The debuffs in their fixed order: the game's icon for each that has one,
        /// the glyph in its colour for the rest.</summary>
        private static Cell EffectsCell(HitEffect effects, LedgerWords w)
        {
            var lead = new StringBuilder();
            var em = 0f;
            foreach (var effect in LedgerEffects.Order)
            {
                if ((effects & effect) == 0)
                {
                    continue;
                }

                if (lead.Length > 0)
                {
                    lead.Append("<space=").Append(Em(LedgerStyle.MarkGapEm)).Append("em>");
                    em += LedgerStyle.MarkGapEm;
                }

                var tag = w.Icon?.Invoke(LedgerStyle.IconOf(effect));
                if (tag != null)
                {
                    lead.Append(tag);
                    em += LedgerStyle.IconEm;
                }
                else
                {
                    var glyph = LedgerStyle.EffectGlyph(effect);
                    lead.Append(Paint(glyph, LedgerStyle.EffectColor(effect)));
                    em += Measure(glyph, w);
                }
            }

            return new Cell { Rich = "", Plain = "", Lead = lead.ToString(), LeadEm = em };
        }

        /// <summary>The organ: its icon, when it can be drawn, and its word in red.</summary>
        private static Cell OrganCell(OrganZone organ, LedgerWords w)
        {
            if (organ == OrganZone.None)
            {
                return Text("");
            }

            var cell = Text(OrganWord(organ, w), LedgerStyle.OrganColor);
            var icon = w.Icon?.Invoke(LedgerStyle.OrganIcon);
            if (icon != null)
            {
                cell.Lead = icon;
                cell.LeadEm = LedgerStyle.IconEm;
            }

            return cell;
        }

        /// <summary>A header: the column's icon when it can be drawn, else its word.</summary>
        private static Cell HeaderMark(string icon, string key, LedgerWords w)
        {
            var tag = w.Icon?.Invoke(icon);
            return tag != null
                ? new Cell { Rich = "", Plain = "", Lead = tag, LeadEm = LedgerStyle.IconEm }
                : Text(w.Text(key));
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
            if (kind != HitKind.Wound && kind != HitKind.Blunt)
            {
                return null;
            }

            return h.HasBabt ? h.WoundHp : h.Blocked ? 0f : h.RawHp;
        }

        internal static float? BluntOf(VictimLedger.Hit h)
        {
            var kind = KindOf(h);
            if (kind != HitKind.Wound && kind != HitKind.Blunt)
            {
                return null;
            }

            return h.HasBabt ? h.BabtHp : h.Blocked ? h.RawHp : (float?)null;
        }

        /// <summary>
        /// The legend's entries: the marks that are in the rows, in groups — the debuffs,
        /// the armour, the spills, the run, death — the abbreviated headers of the extended
        /// view, and what Shift does; laid into lines by <see cref="Wrap"/>. Colour is
        /// never the only carrier: everything coloured has its mark or word explained here
        /// or in the row. A mark drawn as the game's icon is explained by that icon.
        /// </summary>
        private static List<Chunk> Legend(List<List<ShotRow>> groups, List<Figures> figures,
            bool extended, LedgerWords w)
        {
            var effects = HitEffect.None;
            bool held = false, pierced = false, spillOut = false, spillIn = false, pending = false;
            bool merged = false, lethal = false, blunt = false, energy = false, organ = false;
            for (var i = 0; i < groups.Count; i++)
            {
                var f = figures[i];
                effects |= f.Effects;
                held |= f.ArmourMet && !f.Pierced;
                pierced |= f.Pierced;
                spillOut |= f.OverflowOut;
                spillIn |= f.OverflowIn;
                pending |= f.Pending > 0f;
                merged |= groups[i].Count > 1;
                lethal |= f.Lethal;
                organ |= f.Organ != OrganZone.None;
                blunt |= f.Blunt.HasValue;
                energy |= f.EnergyJ.HasValue;
            }

            Chunk Entry(string icon, string glyph, string text)
            {
                var tag = icon != null ? w.Icon?.Invoke(icon) : null;
                return tag != null
                    ? new Chunk { Lead = tag, Text = text }
                    : new Chunk { Text = glyph + " " + text };
            }

            var sections = new List<List<Chunk>>();
            var debuffs = new List<Chunk>();
            foreach (var effect in LedgerEffects.Order)
            {
                if ((effects & effect) != 0)
                {
                    debuffs.Add(Entry(LedgerStyle.IconOf(effect), LedgerStyle.EffectGlyph(effect),
                        w.Text("effect." + effect.ToString().ToLowerInvariant())));
                }
            }

            sections.Add(debuffs);

            var armour = new List<Chunk>();
            if (held) armour.Add(Entry(LedgerStyle.HeldIcon, LedgerStyle.HeldGlyph, w.Text("armour.held")));
            if (pierced) armour.Add(Entry(LedgerStyle.PiercedIcon, LedgerStyle.PiercedGlyph, w.Text("armour.pierced")));
            if (held || pierced) armour.Add(new Chunk { Text = w.Text("armour.loss") });
            sections.Add(armour);

            var spill = new List<Chunk>();
            if (spillOut) spill.Add(Entry(LedgerStyle.OverflowOutIcon, LedgerStyle.OverflowOutGlyph, w.Text("overflow.out")));
            if (spillIn) spill.Add(Entry(LedgerStyle.OverflowInIcon, LedgerStyle.OverflowInGlyph, w.Text("overflow.in")));
            sections.Add(spill);

            var rest = new List<Chunk>();
            if (merged) rest.Add(new Chunk { Text = LedgerStyle.MergeGlyph + "N " + w.Text("merged") });
            if (pending) rest.Add(new Chunk { Text = LedgerStyle.PendingGlyph + " " + w.Text("lag.pending") });
            if (lethal) rest.Add(Entry(LedgerStyle.LethalIcon, LedgerStyle.LethalGlyph, w.Text("lethal")));

            // the organ's word is in the row; only its icon needs saying
            var organIcon = w.Icon?.Invoke(LedgerStyle.OrganIcon);
            if (organ && organIcon != null) rest.Add(new Chunk { Lead = organIcon, Text = w.Text("organ.hit") });
            sections.Add(rest);

            // a header drawn as an icon is named by it, one written as a word is spelled out
            Chunk Header(string icon, string full, string spelled)
            {
                var tag = w.Icon?.Invoke(icon);
                return tag != null
                    ? new Chunk { Lead = tag, Text = w.Text(full) }
                    : new Chunk { Text = w.Text(spelled) };
            }

            var headers = new List<Chunk>();
            if (extended && blunt) headers.Add(Header(LedgerStyle.BluntIcon, "legend.blunt.full", "legend.blunt"));
            if (extended && energy) headers.Add(Header(LedgerStyle.EnergyIcon, "legend.energy.full", "legend.energy"));
            sections.Add(headers);

            sections.Add(new List<Chunk> { new Chunk { Text = w.Text(extended ? "hint.basic" : "hint.details") } });

            var chunks = new List<Chunk>();
            foreach (var section in sections)
            {
                for (var i = 0; i < section.Count; i++)
                {
                    var chunk = section[i];
                    chunk.Gap = chunks.Count == 0 ? ""
                        : i == 0 ? LedgerStyle.Separator
                        : LedgerStyle.LegendGap;
                    chunks.Add(chunk);
                }
            }

            return chunks;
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
                return Gap();
            }

            if (f.Layers.Count == 1)
            {
                var only = SlotWord(f.Layers[0].Slot, w);
                return only != null ? Text(only) : Gap();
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
                          Whole(v.DeathCurMl) + "/" + Whole(v.DeathMaxMl) + " " + w.Text("ml"));
            }

            return lines;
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
        public static string BloodTooltip(List<BleedRow> rows, IReadOnlyList<string> names,
            float? rateNow, LedgerWords w)
        {
            if (w == null)
            {
                return null;
            }

            if (rows == null || rows.Count == 0)
            {
                return Dim(w.Text("blood.none"));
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

            var columns = Layout(cells, header, w);
            var lines = new List<string> { Small(Dim(RenderHeader(header, columns))) };
            for (var i = 0; i < cells.Count; i++)
            {
                var row = Render(cells[i], columns, w);
                lines.Add(i == cells.Count - 1 ? Dim(row) : row);
            }

            return string.Join("\n", lines.ToArray());
        }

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
        /// One cell: its rich text, the text that shows, whether it is a number
        /// (monospaced, right-aligned), whether it only says "no data" — and a lead drawn
        /// before it outside the monospaced run: icons, which a monospaced advance would
        /// squeeze, with how wide the lead sets.
        /// </summary>
        private struct Cell
        {
            public string Rich;
            public string Plain;
            public bool Mono;
            public bool Gap;
            public string Lead;
            public float LeadEm;

            /// <summary>Drawn after the cell, outside the monospaced run: an icon after a
            /// number.</summary>
            public string Tail;
            public float TailEm;

            public bool HasContent => !string.IsNullOrEmpty(Plain) || !string.IsNullOrEmpty(Lead) ||
                                      !string.IsNullOrEmpty(Tail);
        }

        /// <summary>Where each column starts, how wide it is, which way it aligns, em.</summary>
        private sealed class Columns
        {
            public float[] X;
            public float[] Width;
            public bool[] Right;
            public float[] HeaderWidth;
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
            return new Cell { Rich = Paint(rich, color), Plain = text, Mono = true };
        }

        private static Cell Gap()
        {
            return new Cell
            {
                Rich = Dim(LedgerStyle.Missing),
                Plain = LedgerStyle.Missing,
                Mono = true,
                Gap = true,
            };
        }

        /// <summary>A mark: the icon when it can be drawn, else its glyph in its colour.</summary>
        private static Cell Mark(string icon, string glyph, string color, LedgerWords w)
        {
            var tag = w.Icon?.Invoke(icon);
            return tag != null
                ? new Cell { Rich = "", Plain = "", Lead = tag, LeadEm = LedgerStyle.IconEm }
                : Text(glyph, color);
        }

        private static float WidthOf(Cell c, LedgerWords w)
        {
            return c.LeadEm + BodyEm(c, w) + c.TailEm;
        }

        private static float BodyEm(Cell c, LedgerWords w)
        {
            if (string.IsNullOrEmpty(c.Plain))
            {
                return 0f;
            }

            return c.Mono ? c.Plain.Length * LedgerStyle.MonoEm : Measure(c.Plain, w);
        }

        private static float Measure(string text, LedgerWords w)
        {
            var em = w.TextEm != null ? w.TextEm(text) : LedgerWords.EstimateEm(text);
            return float.IsNaN(em) || float.IsInfinity(em) || em < 0f
                ? LedgerWords.EstimateEm(text)
                : em;
        }

        /// <summary>
        /// The columns: each as wide as its widest entry plus a gap. A header does not
        /// widen its column by more than it would otherwise stick out into the gap beside
        /// it — leftwards for a number column, whose header ends where its numbers end,
        /// rightwards for a text column — so a short word over short numbers costs nothing.
        /// A column aligns right when every entry with data in it is a number (a gap is no
        /// vote). A column no row has data in takes no room and loses its header too: a
        /// column of dashes says nothing.
        /// </summary>
        private static Columns Layout(List<Cell[]> rows, Cell[] header, LedgerWords w)
        {
            var count = header?.Length ?? (rows.Count > 0 ? rows[0].Length : 0);
            var width = new float[count];
            var headerWidth = new float[count];
            var right = new bool[count];
            var text = new bool[count];
            var data = new bool[count];
            foreach (var row in rows)
            {
                for (var i = 0; i < count && i < row.Length; i++)
                {
                    width[i] = Math.Max(width[i], WidthOf(row[i], w));
                    var has = row[i].HasContent && !row[i].Gap;
                    data[i] |= has;
                    right[i] |= has && row[i].Mono;
                    text[i] |= has && !row[i].Mono;
                }
            }

            for (var i = 0; i < count; i++)
            {
                right[i] &= !text[i];
                if (!data[i])
                {
                    width[i] = 0f;
                }
            }

            for (var i = 0; i < count; i++)
            {
                if (!data[i] || header == null || !header[i].HasContent)
                {
                    continue;
                }

                headerWidth[i] = WidthOf(header[i], w) * LedgerStyle.HeaderScale;
                var room = (right[i] ? AnyData(data, 0, i) : AnyData(data, i + 1, count))
                    ? LedgerStyle.ColumnGapEm
                    : 0f;
                width[i] = Math.Max(width[i], headerWidth[i] - room);
            }

            var x = new float[count + 1];
            for (var i = 0; i < count; i++)
            {
                x[i + 1] = x[i] + (width[i] > 0f ? width[i] + LedgerStyle.ColumnGapEm : 0f);
            }

            return new Columns { X = x, Width = width, Right = right, HeaderWidth = headerWidth };
        }

        private static bool AnyData(bool[] data, int from, int to)
        {
            for (var i = from; i < to; i++)
            {
                if (data[i])
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>A row of cells at their columns.</summary>
        private static string Render(Cell[] cells, Columns columns, LedgerWords w)
        {
            var sb = new StringBuilder();
            for (var i = 0; i < cells.Length && i < columns.Width.Length; i++)
            {
                var c = cells[i];
                if (!c.HasContent || columns.Width[i] <= 0f)
                {
                    continue;
                }

                var at = columns.Right[i] && c.Mono
                    ? columns.X[i] + columns.Width[i] - WidthOf(c, w)
                    : columns.X[i];
                if (at > 0f)
                {
                    sb.Append("<pos=").Append(Em(at)).Append("em>");
                }

                sb.Append(c.Lead);
                if (!string.IsNullOrEmpty(c.Rich))
                {
                    if (c.Mono)
                    {
                        sb.Append("<mspace=").Append(Em(LedgerStyle.MonoEm)).Append("em>")
                            .Append(c.Rich).Append("</mspace>");
                    }
                    else
                    {
                        sb.Append(c.Rich);
                    }
                }

                sb.Append(c.Tail);
            }

            return sb.ToString();
        }

        /// <summary>
        /// The header line, drawn smaller: its positions are in its own, smaller em, so
        /// the row's are divided by the scale. Over a number column the header ends where
        /// the numbers end.
        /// </summary>
        private static string RenderHeader(Cell[] header, Columns columns)
        {
            var sb = new StringBuilder();
            var scale = LedgerStyle.HeaderScale;
            for (var i = 0; i < header.Length && i < columns.Width.Length; i++)
            {
                var c = header[i];
                if (!c.HasContent || columns.Width[i] <= 0f)
                {
                    continue;
                }

                var at = columns.Right[i]
                    ? columns.X[i] + columns.Width[i] - columns.HeaderWidth[i]
                    : columns.X[i];
                if (at > 0f)
                {
                    sb.Append("<pos=").Append(Em(at / scale)).Append("em>");
                }

                sb.Append(c.Lead).Append(c.Rich);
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

        private static string Small(string text)
        {
            return "<size=" + Num(LedgerStyle.LegendSizePct) + "%>" + text + "</size>";
        }

        private static string Lethal(string row)
        {
            return "<b><color=" + LedgerStyle.LethalColor + ">" + row + "</color></b>";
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
