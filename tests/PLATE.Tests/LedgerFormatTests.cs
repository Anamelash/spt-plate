using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using PLATE.Client.Ballistics;
using PLATE.Client.Overlay;
using Xunit;

namespace PLATE.Tests
{
    /// <summary>
    /// The ledger as the screen shows it: the hit tooltip in both depths, one row per shot
    /// on a part, and the totals and blood tooltips. Pure strings — a victim is built by
    /// hand, the words come from the ledger's own table, and the rich text is read back
    /// with its tags stripped where only what shows matters.
    /// </summary>
    public class LedgerFormatTests
    {
        private static readonly LedgerWords En = LedgerWords.Of("en");
        private static readonly LedgerWords Ru = LedgerWords.Of("ru");

        private static VictimLedger.Victim Body(params VictimLedger.Hit[] hits)
        {
            var v = new VictimLedger.Victim();
            foreach (var h in hits)
            {
                h.Seq = v.NextSeq++;
                v.Hits.Add(h);
            }

            return v;
        }

        private static int _chain = 100;

        /// <summary>A bullet's first record on the body: a chain of its own.</summary>
        private static VictimLedger.Hit Shot(string part, float hp, string label = "7.62x39 BP")
        {
            return new VictimLedger.Hit
            {
                Part = part,
                Label = label,
                SourceId = "src-" + label,
                TypeName = "Bullet",
                Role = HitRole.Bullet,
                AppliedHp = hp,
                RawHp = hp,
                ChainId = (++_chain).ToString(CultureInfo.InvariantCulture) + "/0",
            };
        }

        /// <summary>The same projectile further on: the chain of <paramref name="of"/>.</summary>
        private static VictimLedger.Hit Next(VictimLedger.Hit of, string part, float hp,
            HitRole role = HitRole.Through)
        {
            var h = Shot(part, hp, of.Label);
            h.Role = role;
            h.ChainId = ShotKeys.ChainRoot(of.ChainId) + "/1";
            return h;
        }

        /// <summary>The chest half of a cavity wound: no chain, tied to its hit by number.</summary>
        private static VictimLedger.Hit Central(VictimLedger.Hit of, float hp)
        {
            return new VictimLedger.Hit
            {
                Part = "Chest", Label = of.Label, SourceId = of.SourceId,
                TypeName = "Bullet", AppliedHp = hp, RawHp = hp, Lethal = true,
                CentralOf = of.Seq,
            };
        }

        /// <summary>What a hit's excess put into another part, as the recorder writes it.</summary>
        private static VictimLedger.Hit Spill(VictimLedger.Hit of, string part, float hp)
        {
            of.OverflowOut = true;
            return new VictimLedger.Hit
            {
                Part = part, Label = of.Label, SourceId = of.SourceId,
                TypeName = VictimLedger.OverflowType, AppliedHp = hp, RawHp = hp,
                ChainId = of.ChainId, CentralOf = of.Seq,
            };
        }

        /// <summary>Stopped by a plate: blunt trauma only.</summary>
        private static VictimLedger.Hit Stop(string part, float blunt, float armour,
            string slot = "Front_plate", string label = "7.62x39 BP")
        {
            var h = Shot(part, blunt, label);
            h.Blocked = true;
            h.HasBabt = true;
            h.BabtHp = blunt;
            h.ArmorLoss = armour;
            h.Armour = new List<VictimLedger.ArmourLayer>
            {
                new VictimLedger.ArmourLayer { Slot = slot, Loss = armour },
            };
            return h;
        }

        /// <summary>What shows: tags out.</summary>
        private static string Visible(string rich)
        {
            return Regex.Replace(rich, "<[^>]*>", "");
        }

        private static string[] Lines(string text)
        {
            return text.Split('\n');
        }

        /// <summary>The table's rows: not a dim line — a service line or the header.</summary>
        private static string[] Rows(string tooltip)
        {
            return Lines(tooltip).Where(l => !l.StartsWith("<alpha=")).ToArray();
        }

        private static string[] VisibleRows(string tooltip)
        {
            return Rows(tooltip).Select(Visible).ToArray();
        }

        /// <summary>The header: the dim line right above the first row.</summary>
        private static string HeaderOf(string tooltip)
        {
            var lines = Lines(tooltip);
            for (var i = 1; i < lines.Length; i++)
            {
                if (!lines[i].StartsWith("<alpha="))
                {
                    return lines[i - 1];
                }
            }

            return null;
        }

        /// <summary>Every line but the header, as it shows.</summary>
        private static string[] WithoutHeader(string tooltip)
        {
            var header = HeaderOf(tooltip);
            return Lines(tooltip).Where(l => l != header).Select(Visible).ToArray();
        }

        /// <summary>The health screen's legend for this body, as it shows.</summary>
        private static string LegendOf(VictimLedger.Victim v, LedgerWords w = null)
        {
            return string.Join(" / ", LedgerFormat.Legend(v, w ?? Ru).Select(Visible));
        }

        /// <summary>A row's cells as they show, split where the columns are laid.</summary>
        private static string[] Cells(string richRow)
        {
            return Regex.Split(richRow, "<pos=[^>]*>").Select(Visible)
                .Select(c => c.Trim()).Where(c => c.Length > 0).ToArray();
        }

        private static string Basic(VictimLedger.Victim v, string part, LedgerWords w = null)
        {
            return LedgerFormat.Tooltip(v, part, false, false, w ?? Ru);
        }

        private static string Extended(VictimLedger.Victim v, string part, LedgerWords w = null)
        {
            return LedgerFormat.Tooltip(v, part, false, true, w ?? Ru);
        }

        // ------------------------------------------------------------------ one row per shot

        /// <summary>
        /// Everything one shot did to one part is one row: the bullet, its continuation
        /// through the part's other hitbox, its fragment — summed. Another shot is another
        /// row, and the same shot on another part is a row there.
        /// </summary>
        [Fact]
        public void A_shot_is_one_row_on_each_part_it_touched()
        {
            var a = Shot("Stomach", 48f);
            var aExit = Next(a, "Stomach", 20f);
            var aPiece = Next(a, "Stomach", 5f, HitRole.Fragment);
            var aLeg = Next(a, "LeftLeg", 7f);
            var b = Shot("Stomach", 30f);
            var v = Body(a, aExit, aPiece, aLeg, b);

            var stomach = VisibleRows(Basic(v, "Stomach"));
            Assert.Equal(2, stomach.Length);
            Assert.Equal("73", Cells(Rows(Basic(v, "Stomach"))[0])[0]);
            Assert.Equal("30", Cells(Rows(Basic(v, "Stomach"))[1])[0]);

            Assert.Single(VisibleRows(Basic(v, "LeftLeg")));
        }

        /// <summary>
        /// A shell is one shot: its pellets on a part are one row — the health, the wound
        /// and the armour summed, the energy every pellet brought — and on another part a
        /// row there, still the same shot. The next shell is another row.
        /// </summary>
        [Fact]
        public void A_volley_is_one_row_on_each_part_it_touched()
        {
            VictimLedger.Hit Pellet(string part, float hp, int volley)
            {
                var h = Shot(part, hp, "12/70 5.25mm buckshot");
                h.HasImpact = true;
                h.EnergyJ = 62f;
                h.Pellets = 8;
                h.Volley = volley;
                h.ArmorLoss = 0.1f;
                h.Armour = new List<VictimLedger.ArmourLayer>
                {
                    new VictimLedger.ArmourLayer { Slot = "Soft_armor_front", Loss = 0.1f },
                };
                return h;
            }

            var p1 = Pellet("Stomach", 1.7f, 1);
            var exit = Next(p1, "Stomach", 0.5f);
            exit.HasImpact = true;
            exit.EnergyJ = 20f;
            exit.Volley = 1;
            var v = Body(p1, exit, Pellet("Stomach", 2.1f, 1), Pellet("Stomach", 4.7f, 1),
                Pellet("LeftLeg", 1.7f, 1), Pellet("Stomach", 3.6f, 6));

            var rows = Rows(Extended(v, "Stomach"));
            Assert.Equal(2, rows.Length);
            var first = Cells(rows[0]);
            Assert.Equal("9", first[0]);       // 1.7 + 0.5 + 2.1 + 4.7
            Assert.Contains("0.3", first);     // three pellets' armour
            Assert.Contains("186", first);     // three pellets, the exit not again
            Assert.Equal("3.6", Cells(rows[1])[0]);

            Assert.Single(Rows(Basic(v, "LeftLeg")));
            Assert.Equal(2, ShotKeys.Of(v).Count);
        }

        /// <summary>A fragment that lands after other shots still belongs to its shot's
        /// row, which keeps the place of the shot's first record.</summary>
        [Fact]
        public void A_late_fragment_joins_its_shot_s_row()
        {
            var a = Shot("Chest", 10f);
            var b = Shot("Chest", 20f);
            var piece = Next(a, "Chest", 2f, HitRole.Fragment);
            var rows = Rows(Basic(Body(a, b, piece), "Chest"));

            Assert.Equal(2, rows.Length);
            Assert.Equal("12", Cells(rows[0])[0]);
            Assert.Equal("20", Cells(rows[1])[0]);
        }

        /// <summary>
        /// The chest half of a cavity wound is the shot's row on the chest — merged with
        /// the shot's own record there when the bullet reached the chest as well.
        /// </summary>
        [Fact]
        public void A_central_wound_is_its_shot_s_row_on_the_chest()
        {
            var hit = Shot("Stomach", 60f);
            var direct = Next(hit, "Chest", 10f);
            var v = Body(hit, direct);
            var central = Central(hit, 25f);
            central.Seq = v.NextSeq++;
            v.Hits.Add(central);

            var rows = Rows(Basic(v, "Chest"));
            Assert.Single(rows);
            Assert.Contains("35", Cells(rows[0]));
            Assert.StartsWith(LedgerStyle.LethalGlyph, Visible(rows[0]));
        }

        [Fact]
        public void The_chain_root_is_the_serial_before_the_slash()
        {
            Assert.Equal("213", ShotKeys.ChainRoot("213/2"));
            Assert.Equal("213", ShotKeys.ChainRoot("213"));
            Assert.Null(ShotKeys.ChainRoot("-"));
            Assert.Null(ShotKeys.ChainRoot(null));
        }

        /// <summary>No numbers, roles or kinds on a row any more: health first.</summary>
        [Fact]
        public void A_row_carries_no_number_role_or_kind()
        {
            var hit = Shot("Chest", 35.2f);
            var row = Visible(Rows(Basic(Body(hit), "Chest"))[0]);

            Assert.Equal("35.2", row.Trim());
            Assert.DoesNotContain("●", row);
            Assert.DoesNotContain("рана", row);
        }

        [Fact]
        public void The_cartridge_line_appears_only_when_the_cartridge_changes()
        {
            var v = Body(Shot("Chest", 10f, "BP"), Shot("Chest", 12f, "BP"),
                Shot("Chest", 14f, "PS"), Shot("Chest", 16f, "BP"));
            var lines = WithoutHeader(Basic(v, "Chest"));

            Assert.Equal(new[] { "BP", "10", "12", "PS", "14", "BP", "16" },
                lines.Take(7).Select(l => l.Trim()).ToArray());
        }

        /// <summary>
        /// Whatever did it is named, cartridge or not: a fall by its type, a blow by its
        /// weapon — and naming it breaks the run of a cartridge.
        /// </summary>
        [Fact]
        public void A_hit_without_a_cartridge_is_named_too()
        {
            var fall = new VictimLedger.Hit { Part = "Chest", Label = "Fall", TypeName = "Fall", AppliedHp = 3f };
            var blow = new VictimLedger.Hit { Part = "Chest", Label = "Sledgehammer", TypeName = "Melee", AppliedHp = 60f };
            var v = Body(Shot("Chest", 10f, "BP"), fall, blow, Shot("Chest", 12f, "BP"));
            var lines = WithoutHeader(Basic(v, "Chest"));

            Assert.Equal(new[] { "BP", "10", "Fall", "3", "Sledgehammer", "60", "BP", "12" },
                lines.Take(8).Select(l => l.Trim()).ToArray());
        }

        /// <summary>
        /// A delayed hit whose health never landed (the victim died first) shows what was
        /// applied — the armour it went through, pierced — and not the wound and blunt
        /// trauma it never dealt.
        /// </summary>
        [Fact]
        public void An_undelivered_hit_shows_only_what_was_applied()
        {
            var hit = Shot("Stomach", 0f);
            hit.RawHp = 26.7f;
            hit.HasBabt = true;
            hit.WoundHp = 24.3f;
            hit.BabtHp = 2.4f;
            hit.ArmorLoss = 2.1f;
            hit.Armour = new List<VictimLedger.ArmourLayer>
            {
                new VictimLedger.ArmourLayer { Slot = "Soft_armor_back", Loss = 2.1f },
            };
            hit.Undelivered = true;

            var row = Rows(Extended(Body(hit), "Stomach"))[0];
            Assert.DoesNotContain("24.3", row);
            Assert.DoesNotContain("2.4", row);
            Assert.Contains(LedgerStyle.PiercedGlyph, row);
            Assert.Contains("2.1", row);
        }

        [Fact]
        public void Losses_carry_no_sign()
        {
            var hit = Stop("Chest", 4.4f, 3.1f);
            hit.HasStamina = true;
            hit.StaminaLoss = 30f;
            var v = Body(hit, Shot("Chest", 31.2f));
            v.Hits[1].Lethal = true;

            foreach (var extended in new[] { false, true })
            {
                var text = Visible(LedgerFormat.Tooltip(v, "Chest", false, extended, Ru));
                Assert.DoesNotMatch(@"-\d", text);
            }

            Assert.DoesNotMatch(@"-\d", Visible(string.Join("\n", LedgerFormat.Block(v, Ru))));
        }

        // ------------------------------------------------------------------ colour

        private static string HpColour(string richRow)
        {
            var m = Regex.Match(richRow, @"<mspace=[^>]*> *<color=(#[0-9A-F]{6})>[\d.]+</color>");
            Assert.True(m.Success, "no coloured health figure in " + richRow);
            return m.Groups[1].Value;
        }

        /// <summary>
        /// Health lost is coloured by what cost it: an organ red, a wound channel orange —
        /// through armour or with none on the way — a blow with no channel yellow, nothing
        /// green.
        /// </summary>
        [Fact]
        public void Health_is_coloured_by_what_cost_it()
        {
            string Of(VictimLedger.Hit h) => HpColour(Rows(Basic(Body(h), h.Part))[0]);

            var organ = Shot("Chest", 80f);
            organ.Organ = OrganZone.Heart;
            organ.OrganDirect = true;
            Assert.Equal(LedgerStyle.OrganColor, Of(organ));

            Assert.Equal(LedgerStyle.PiercedColor, Of(Shot("Chest", 35f)));

            var pierced = Shot("Chest", 30f);
            pierced.HasBabt = true;
            pierced.WoundHp = 26f;
            pierced.BabtHp = 4f;
            pierced.ArmorLoss = 2.5f;
            Assert.Equal(LedgerStyle.PiercedColor, Of(pierced));

            Assert.Equal(LedgerStyle.HeldColor, Of(Stop("Chest", 4f, 1f)));
            Assert.Equal(LedgerStyle.HeldColor,
                Of(new VictimLedger.Hit { Part = "LeftLeg", TypeName = "Fall", AppliedHp = 7f }));

            Assert.Equal(LedgerStyle.NoDamageColor, Of(Stop("Chest", 0.04f, 1f)));
        }

        // ------------------------------------------------------------------ armour

        /// <summary>
        /// The armour held unless a wound channel came out of it: blunt trauma with a
        /// durability loss but no wound is a hold even without the game's block, and a
        /// shot with no armour on its way has no armour mark at all.
        /// </summary>
        [Fact]
        public void The_armour_is_pierced_only_where_a_channel_came_out_of_it()
        {
            string Mark(VictimLedger.Hit h) => string.Join(" ", Cells(Rows(Basic(Body(h), "Chest"))[0]).Skip(1));

            var through = Shot("Chest", 30f);
            through.HasBabt = true;
            through.WoundHp = 27f;
            through.BabtHp = 3f;
            through.ArmorLoss = 2.5f;
            Assert.Equal(LedgerStyle.PiercedGlyph + " 2.5", Mark(through));

            var noChannel = Shot("Chest", 3f);
            noChannel.HasBabt = true;
            noChannel.WoundHp = 0f;
            noChannel.BabtHp = 3f;
            noChannel.ArmorLoss = 1.5f;
            Assert.Equal(LedgerStyle.HeldGlyph + " 1.5", Mark(noChannel));

            Assert.Equal(LedgerStyle.HeldGlyph + " 0", Mark(Stop("Chest", 0.4f, 0f)));

            Assert.Single(Cells(Rows(Basic(Body(Shot("Chest", 30f)), "Chest"))[0]));
        }

        /// <summary>The basic view says what the armour lost; which pieces — the slots —
        /// is the extended view's.</summary>
        [Fact]
        public void Slots_are_the_extended_view_s()
        {
            var hit = Shot("Chest", 30f);
            hit.HasBabt = true;
            hit.WoundHp = 30f;
            hit.ArmorLoss = 2.7f;
            hit.Armour = new List<VictimLedger.ArmourLayer>
            {
                new VictimLedger.ArmourLayer { Slot = "Front_plate", Loss = 2.5f },
                new VictimLedger.ArmourLayer { Slot = "soft_armor_front", Loss = 0.2f },
            };
            var v = Body(hit);

            Assert.DoesNotContain("Г", Visible(Rows(Basic(v, "Chest"))[0]));
            Assert.Contains("2.5 Г, 0.2 г", Cells(Rows(Extended(v, "Chest"))[0]));

            var single = Body(Stop("Chest", 1f, 0.4f));
            Assert.Contains("Г", Cells(Rows(Extended(single, "Chest"))[0]));
        }

        [Fact]
        public void Slot_words_follow_the_game_s_ids()
        {
            Assert.Equal("п", LedgerFormat.SlotWord("soft_armor_right", Ru)); // the game's own case
            Assert.Equal("Л", LedgerFormat.SlotWord("Left_side_plate", Ru));
            Assert.Equal("вор.", LedgerFormat.SlotWord("Collar", Ru));
            Assert.Equal("пах", LedgerFormat.SlotWord("Groin", Ru));
            Assert.Equal("забр.", LedgerFormat.SlotWord("mod_equipment_001", Ru));
            Assert.Equal("Some_new_slot", LedgerFormat.SlotWord("Some_new_slot", Ru));
            Assert.Null(LedgerFormat.SlotWord(null, Ru));
        }

        // ------------------------------------------------------------------ marks

        [Fact]
        public void A_lethal_row_starts_with_the_dagger()
        {
            var hit = Shot("Head", 35f);
            hit.Lethal = true;
            var row = Rows(Basic(Body(Shot("Head", 5f), hit), "Head"))[1];

            Assert.StartsWith(LedgerStyle.LethalGlyph, Visible(row));
            Assert.DoesNotContain("<b>", row); // bold would set the row wider than it was laid
        }

        /// <summary>
        /// A spill: the hit whose excess went on has a plus right after its health, and the
        /// figures of the other rows keep their place; what arrived elsewhere is a row of
        /// that part marked as arriving, and two such rows fold into one.
        /// </summary>
        [Fact]
        public void A_spill_is_a_plus_at_its_source_and_a_marked_row_where_it_landed()
        {
            var a = Shot("Stomach", 20f);
            var b = Shot("Stomach", 15f);
            var v = Body(Shot("Stomach", 30f), a, b);
            var spillA = Spill(a, "Chest", 12f);
            spillA.Seq = v.NextSeq++;
            v.Hits.Add(spillA);
            var spillB = Spill(b, "Chest", 9f);
            spillB.Seq = v.NextSeq++;
            v.Hits.Add(spillB);

            var stomach = Rows(Basic(v, "Stomach"));
            Assert.Equal("30", Cells(stomach[0])[0]);
            Assert.Equal(new[] { "20", LedgerStyle.OverflowOutGlyph }, Cells(stomach[1]));
            Assert.Equal(PosOf(stomach[0], "30"), PosOf(stomach[1], "20"), 3);

            var chest = Rows(Basic(v, "Chest"));
            Assert.Single(chest);
            var cells = Cells(chest[0]);
            Assert.Equal(LedgerStyle.OverflowInGlyph, cells[0]);
            Assert.Equal("21", cells[1]);
            Assert.Equal(LedgerStyle.MergeGlyph + "2", cells[2]);
        }

        private static float PosOf(string richRow, string text)
        {
            var at = richRow.IndexOf(text, StringComparison.Ordinal);
            var matches = Regex.Matches(richRow.Substring(0, at), @"<pos=([\d.]+)em>");
            return matches.Count == 0
                ? 0f
                : float.Parse(matches[matches.Count - 1].Groups[1].Value,
                    CultureInfo.InvariantCulture);
        }

        /// <summary>The organ is the row's last word, red; the debuffs stand before it in
        /// a fixed order, each in its colour, being winded read from the stamina.</summary>
        [Fact]
        public void Debuffs_in_their_order_then_the_organ()
        {
            var hit = Shot("Stomach", 40f);
            hit.Effects = HitEffect.Pain | HitEffect.Fracture | HitEffect.HeavyBleeding;
            hit.HasStamina = true;
            hit.StaminaLoss = 20f;
            hit.Organ = OrganZone.Liver;
            hit.OrganDirect = true;

            var row = Rows(Basic(Body(hit), "Stomach"))[0];
            var cells = Cells(row);

            Assert.Equal("♦‡≈!", cells[cells.Length - 2]);
            Assert.Equal("печень", cells[cells.Length - 1]);
            Assert.Contains("<color=" + LedgerStyle.EffectRedColor + ">♦</color>", row);
            Assert.Contains("<color=" + LedgerStyle.StaminaColor + ">≈</color>", row);
            Assert.Contains("<color=" + LedgerStyle.OrganColor + ">печень</color>", row);
        }

        [Fact]
        public void Every_debuff_has_a_glyph_a_colour_and_a_word()
        {
            foreach (var effect in LedgerEffects.Order)
            {
                Assert.False(string.IsNullOrEmpty(LedgerStyle.EffectGlyph(effect)), effect.ToString());
                Assert.StartsWith("#", LedgerStyle.EffectColor(effect));
                var key = "effect." + effect.ToString().ToLowerInvariant();
                Assert.NotEqual(key, LedgerLocale.Get(key, "en"));
                Assert.NotEqual(key, LedgerLocale.Get(key, "ru"));
            }

            Assert.Equal(Enum.GetValues(typeof(HitEffect)).Length - 1, LedgerEffects.Order.Length);
        }

        // ------------------------------------------------------------------ merging

        /// <summary>
        /// Two or more rows in a row that did nothing worth a row — a limb already shot
        /// away taking the rest of a burst — are one: how many, the sums.
        /// </summary>
        [Fact]
        public void From_two_alike_rows_that_did_nothing_are_one()
        {
            var v = Body(Shot("LeftArm", 60f), Shot("LeftArm", 0.3f), Shot("LeftArm", 0.4f),
                Shot("LeftArm", 0.2f));
            var rows = Rows(Basic(v, "LeftArm"));

            Assert.Equal(2, rows.Length);
            Assert.Equal(new[] { "0.9", LedgerStyle.MergeGlyph + "3" }, Cells(rows[1]));

            // two are enough
            var pair = Body(Shot("Chest", 0f), Shot("Chest", 1f));
            Assert.Single(LedgerFormat.Group(ShotRow.Of(pair, "Chest", ShotKeys.Of(pair))));
        }

        [Fact]
        public void A_single_negligible_row_stays_a_row()
        {
            var v = Body(Shot("Chest", 30f), Shot("Chest", 0.3f), Shot("Chest", 30f));
            Assert.Equal(3, Rows(Basic(v, "Chest")).Length);
        }

        /// <summary>
        /// A debuff, an organ, a death, a spill, another cartridge — anything that makes a
        /// row worth reading — breaks the run; so does a row of overflow beside a shot.
        /// </summary>
        [Fact]
        public void What_left_something_or_differs_breaks_the_run()
        {
            VictimLedger.Hit Zero() => Shot("Chest", 0f);

            var bled = Zero();
            bled.Effects = HitEffect.LightBleeding;
            var organ = Zero();
            organ.Organ = OrganZone.Heart;
            organ.OrganDirect = true;
            var dead = Zero();
            dead.Lethal = true;
            var spilled = Zero();
            spilled.OverflowOut = true;
            var other = Shot("Chest", 0f, "PS");

            foreach (var breaker in new[] { bled, organ, dead, spilled, other })
            {
                var v = Body(Zero(), breaker, Zero());
                Assert.Equal(3, Rows(Basic(v, "Chest")).Length);
            }

            var src = Shot("Stomach", 50f);
            var mixed = Body(src, Shot("Chest", 0.2f));
            var spill = Spill(src, "Chest", 0.5f);
            spill.Seq = mixed.NextSeq++;
            mixed.Hits.Add(spill);
            Assert.Equal(2, Rows(Basic(mixed, "Chest")).Length);
        }

        [Fact]
        public void A_merged_run_sums_its_armour()
        {
            var v = Body(Stop("Chest", 0.2f, 0.4f), Stop("Chest", 0.5f, 0.6f), Stop("Chest", 0.1f, 0.3f));

            var cells = Cells(Rows(Basic(v, "Chest"))[0]);
            Assert.Equal(new[] { "0.8", LedgerStyle.MergeGlyph + "3", LedgerStyle.HeldGlyph, "1.3" },
                cells);
        }

        /// <summary>
        /// A run's armour mark speaks for every row in it: a plate's stop does not fold into
        /// bullets that met no armour, nor into one that went through.
        /// </summary>
        [Fact]
        public void Rows_whose_armour_did_different_things_do_not_fold()
        {
            var through = Shot("Chest", 0.5f);
            through.HasBabt = true;
            through.WoundHp = 0.5f;
            through.ArmorLoss = 0.6f;

            Assert.Equal(2, Rows(Basic(Body(Stop("Chest", 0.2f, 0.4f), Shot("Chest", 0.3f)), "Chest")).Length);
            Assert.Equal(2, Rows(Basic(Body(Stop("Chest", 0.2f, 0.4f), through), "Chest")).Length);
        }

        [Fact]
        public void The_cap_counts_the_rows_a_hidden_run_held()
        {
            var hits = new List<VictimLedger.Hit>();
            for (var i = 0; i < 5; i++)
            {
                hits.Add(Shot("Chest", 0f));
            }

            for (var i = 0; i < LedgerStyle.TooltipMaxLines; i++)
            {
                hits.Add(Shot("Chest", 10f));
            }

            var first = Visible(Lines(Basic(Body(hits.ToArray()), "Chest", En))[0]);
            Assert.Equal("5 earlier hits not shown", first);
        }

        // ------------------------------------------------------------------ extended

        /// <summary>
        /// The extended view adds what was dealt — the wound and the blunt trauma — the
        /// armour's slots (hung on its loss, under its header) and the energy on arrival,
        /// before the debuffs and the organ, under short headers.
        /// </summary>
        [Fact]
        public void The_extended_view_adds_wound_blunt_slots_and_energy()
        {
            var hit = Shot("Chest", 35.2f);
            hit.HasBabt = true;
            hit.WoundHp = 30f;
            hit.BabtHp = 5.2f;
            hit.ArmorLoss = 4.2f;
            hit.Armour = new List<VictimLedger.ArmourLayer>
            {
                new VictimLedger.ArmourLayer { Slot = "Front_plate", Loss = 4.2f },
            };
            hit.HasImpact = true;
            hit.EnergyJ = 1480f;
            hit.Effects = HitEffect.HeavyBleeding;
            hit.Organ = OrganZone.Liver;
            hit.OrganDirect = true;

            var text = Extended(Body(hit), "Chest");
            Assert.Equal(new[] { "HP", "рана", "заброн.", "броня", "Дж" }, Cells(HeaderOf(text)));
            Assert.Equal(new[] { "35.2", "30", "5.2", LedgerStyle.PiercedGlyph, "4.2", "Г", "1480", "♦", "печень" },
                Cells(Rows(text)[0]));
        }

        /// <summary>The basic view has a header too: the health and the armour — the other
        /// columns are explained by their own marks.</summary>
        [Fact]
        public void The_basic_view_has_a_header()
        {
            var text = Basic(Body(Stop("Chest", 2f, 1f), Shot("Chest", 30f)), "Chest");
            Assert.Equal(new[] { "HP", "броня" }, Cells(HeaderOf(text)));
        }

        /// <summary>The header is drawn at the rows' own size — the same em the columns
        /// were laid in — and the rows are never bold, which would set them wider.</summary>
        [Fact]
        public void Header_and_rows_share_one_size()
        {
            var hit = Stop("Chest", 30f, 1f);
            hit.Lethal = true;
            var text = Basic(Body(hit), "Chest");

            Assert.DoesNotContain("<size=", text);
            Assert.DoesNotContain("<b>", text);
        }

        [Fact]
        public void A_column_no_row_has_data_for_is_left_out()
        {
            var bare = Shot("Chest", 12f);
            Assert.Equal(new[] { "HP", "рана" }, Cells(HeaderOf(Extended(Body(bare), "Chest"))));
        }

        /// <summary>
        /// A header reaches half a gap into its free side before it widens its column:
        /// "wound" over "30" leaves the blunt column where the data alone (plus that half
        /// gap) puts it, not where the whole word would.
        /// </summary>
        [Fact]
        public void A_header_widens_its_column_only_past_half_a_gap()
        {
            const float perChar = 0.5f;
            var words = LedgerWords.Of("en");
            words.TextEm = text => text.Length * perChar;

            var hit = Shot("Chest", 30f);
            hit.HasBabt = true;
            hit.WoundHp = 26f;
            hit.BabtHp = 4f;
            hit.ArmorLoss = 1f;
            var row = Rows(LedgerFormat.Tooltip(Body(hit), "Chest", false, true, words))[0];

            var woundAt = PosBefore(row, "26");
            var bluntAt = PosBefore(row, ">4<");
            var header = "wound".Length * perChar;
            Assert.Equal(woundAt + header - LedgerStyle.ColumnGapEm / 2f + LedgerStyle.ColumnGapEm,
                bluntAt, 2);
        }

        /// <summary>
        /// Figures line up by construction: each is padded inside its monospaced run to its
        /// column's widest, and every cell of a column starts at the same place.
        /// </summary>
        [Fact]
        public void Figures_of_a_column_end_on_one_line()
        {
            var text = Basic(Body(Shot("Chest", 3.4f), Shot("Chest", 70.9f), Shot("Chest", 0f)), "Chest");
            var rows = Rows(text);
            var starts = rows.Select(r => PosOf(r, "<mspace")).Distinct().ToArray();
            Assert.Single(starts);

            var figures = rows.Select(r => Regex.Match(r, "<mspace=[^>]*>([^<]*)<").Groups[1].Value +
                                           Regex.Match(r, "<color=[^>]*>([^<]*)</color>").Groups[1].Value)
                .ToArray();
            Assert.All(figures, f => Assert.Equal(4, f.Length)); // " 3.4", "70.9", "   0"
        }

        // ------------------------------------------------------------------ icons

        private static LedgerWords WithIcons(string culture, params string[] drawn)
        {
            var words = LedgerWords.Of(culture);
            words.Icon = id => drawn.Contains(id) ? "<sprite name=\"plate_" + id + "\">" : null;
            return words;
        }

        /// <summary>
        /// Where there is an icon, the row draws it — the lethal mark, a debuff, the armour —
        /// and where there is none, the glyph stands in. A mark never shares a cell with a
        /// figure: the armour's icon and its loss are two columns.
        /// </summary>
        [Fact]
        public void Icons_stand_where_they_exist_and_glyphs_where_they_do_not()
        {
            var words = WithIcons("ru", LedgerStyle.LethalIcon, LedgerStyle.HeldIcon,
                LedgerStyle.IconOf(HitEffect.HeavyBleeding));
            var hit = Stop("Chest", 30f, 1f);
            hit.Effects = HitEffect.HeavyBleeding | HitEffect.InternalBleeding;
            hit.Lethal = true;

            var row = Rows(Basic(Body(hit), "Chest", words))[0];

            Assert.Contains("<sprite name=\"plate_lethal\">", row);
            Assert.DoesNotContain(LedgerStyle.LethalGlyph, row);
            Assert.Contains("<sprite name=\"plate_held\"><pos=", row);
            Assert.DoesNotContain(LedgerStyle.HeldGlyph, row);
            Assert.Contains("<sprite name=\"plate_heavybleeding\">", row);
            Assert.Contains(LedgerStyle.EffectGlyph(HitEffect.InternalBleeding), row); // no icon
        }

        /// <summary>A mark column is as wide as its icons set: the column hung on it starts
        /// a mark's gap after the icon's width.</summary>
        [Fact]
        public void An_icon_is_laid_by_its_own_width()
        {
            var words = WithIcons("en", LedgerStyle.HeldIcon);
            words.IconEm = tag => 1.4f; // as the tooltip's label would measure it
            var row = Rows(Basic(Body(Stop("Chest", 2f, 12.5f)), "Chest", words))[0];

            var markAt = PosBefore(row, "<sprite name=\"plate_held\">");
            Assert.Equal(markAt + 1.4f + LedgerStyle.MarkGapEm, PosBefore(row, "12.5"), 2);
        }

        /// <summary>The spill out is a column of its own right after the figure: the
        /// figures of every row keep their place whether a row spilled or not.</summary>
        [Fact]
        public void Spill_icons_keep_the_figures_aligned()
        {
            var words = WithIcons("ru", LedgerStyle.OverflowOutIcon, LedgerStyle.OverflowInIcon);
            var a = Shot("Stomach", 20f);
            var v = Body(Shot("Stomach", 30f), a);
            var spill = Spill(a, "Chest", 12f);
            spill.Seq = v.NextSeq++;
            v.Hits.Add(spill);

            var stomach = Rows(Basic(v, "Stomach", words));
            Assert.Contains("<sprite name=\"plate_overflowout\">", stomach[1]);
            Assert.DoesNotContain("<sprite", stomach[0]);
            Assert.Equal(PosOf(stomach[0], "30"), PosOf(stomach[1], "20"), 3);

            Assert.StartsWith("<sprite name=\"plate_overflowin\">", Rows(Basic(v, "Chest", words))[0]);
        }

        [Fact]
        public void The_organ_has_its_icon_beside_its_word()
        {
            var words = WithIcons("ru", LedgerStyle.OrganIcon);
            var hit = Shot("Chest", 80f);
            hit.Organ = OrganZone.Heart;
            hit.OrganDirect = true;

            var row = Rows(Basic(Body(hit), "Chest", words))[0];
            Assert.Contains("<sprite name=\"plate_organ\">", row);
            Assert.Contains("<color=" + LedgerStyle.OrganColor + ">сердце</color>", row);
            Assert.True(row.IndexOf("plate_organ", StringComparison.Ordinal) <
                        row.IndexOf("сердце", StringComparison.Ordinal));
        }

        /// <summary>
        /// An organ only the temporary cavity reached is not an organ struck: its health and
        /// its word are in the channel's orange; red is the channel's own. Nothing else
        /// marks it.
        /// </summary>
        [Fact]
        public void An_organ_the_cavity_reached_is_orange()
        {
            var direct = Shot("Chest", 80f);
            direct.Organ = OrganZone.Heart;
            direct.OrganDirect = true;
            var cavity = Shot("Stomach", 30f);
            cavity.Organ = OrganZone.Liver;

            var red = Rows(Basic(Body(direct), "Chest"))[0];
            Assert.Contains("<color=" + LedgerStyle.OrganColor + ">80</color>", red);
            Assert.Contains("<color=" + LedgerStyle.OrganColor + ">сердце</color>", red);

            var orange = Rows(Basic(Body(cavity), "Stomach"))[0];
            Assert.Contains("<color=" + LedgerStyle.PiercedColor + ">30</color>", orange);
            Assert.Contains("<color=" + LedgerStyle.PiercedColor + ">печень</color>", orange);
            Assert.DoesNotContain(LedgerStyle.OrganColor, orange);
        }

        /// <summary>
        /// Rows stand in the order their results were applied to the body — effective_at,
        /// the ledger's posting — not in the order of the shots. Two shots made together
        /// whose health landed apart: the one that emptied the part comes first, the one
        /// that landed on a part already gone after it, with its nothing. Equal or missing
        /// times keep the record order, and still pending goes last. The times themselves
        /// are not shown.
        /// </summary>
        [Fact]
        public void Rows_are_in_the_order_their_health_landed()
        {
            var first = Shot("LeftArm", 0f, "9x19 RIP");
            first.RawHp = 34.2f;
            first.CreatedAt = 6.2f;
            first.EffectiveAt = 9.7f;
            var second = Shot("LeftArm", 44.8f, "9x19 RIP");
            second.RawHp = 61.2f;
            second.CreatedAt = 6.2f;
            second.EffectiveAt = 9.5f;
            var pending = Shot("LeftArm", 0f, "9x19 AP 6.3");
            pending.CreatedAt = 5f;
            pending.PendingHp = 10f;

            var rows = VisibleRows(Extended(Body(first, second, pending), "LeftArm"));
            Assert.StartsWith("44.8", rows[0].Trim());
            Assert.StartsWith("0", rows[1].Trim());
            Assert.StartsWith("0", rows[2].Trim());
            Assert.DoesNotContain("9.5", string.Join("\n", rows));
            Assert.DoesNotContain("6.2", string.Join("\n", rows));

            // no times at all: the record order
            var a = Shot("RightArm", 10f, "A");
            var b = Shot("RightArm", 20f, "B");
            var untimed = Rows(Basic(Body(a, b), "RightArm"));
            Assert.StartsWith("10", Visible(untimed[0]).Trim());
            Assert.StartsWith("20", Visible(untimed[1]).Trim());
        }

        /// <summary>
        /// Healing is a row of its own under its own word, the health it gave back in green
        /// with a plus; it is not a shot (the shot count and the lethal line skip it) and it
        /// never folds into a run of hits.
        /// </summary>
        [Fact]
        public void Healing_is_a_row_of_its_own()
        {
            var hit = Shot("LeftLeg", 63.4f, "9x39 SP-6");
            hit.CreatedAt = hit.EffectiveAt = 1f;
            var heal = new VictimLedger.Hit
            {
                Part = "LeftLeg", TypeName = VictimLedger.HealType, HealedHp = 63.4f,
                CreatedAt = 10f, EffectiveAt = 26f,
            };
            var v = Body(hit, heal);

            var tip = Basic(v, "LeftLeg");
            Assert.Contains(LedgerLocale.Get("heal", "ru"), Visible(tip));
            var row = Rows(tip)[1];
            Assert.Contains("<color=" + LedgerStyle.HealColor + ">+63.4</color>", row);
            Assert.Equal(1, ShotKeys.Of(v).Count);
            Assert.StartsWith("1 ", Visible(LedgerFormat.Block(v, Ru)[0]));
        }

        /// <summary>The blunt and the energy columns are headed by their icons.</summary>
        [Fact]
        public void Icons_head_the_blunt_and_energy_columns()
        {
            var words = WithIcons("ru", LedgerStyle.BluntIcon, LedgerStyle.EnergyIcon);
            var hit = Stop("Chest", 2f, 1f);
            hit.HasImpact = true;
            hit.EnergyJ = 266f;

            var header = HeaderOf(Extended(Body(hit), "Chest", words));
            Assert.Contains("<sprite name=\"plate_blunt\">", header);
            Assert.Contains("<sprite name=\"plate_energy\">", header);
            Assert.DoesNotContain("заброн.", Visible(header));
            Assert.DoesNotContain("Дж", Visible(header));
        }

        // ------------------------------------------------------------------ legend

        /// <summary>
        /// The legend is the health screen's, not the tooltip's: one line per mark the
        /// tooltips of this body can show, and nothing else.
        /// </summary>
        [Fact]
        public void The_legend_names_only_what_this_body_s_rows_use()
        {
            var hit = Shot("Stomach", 40f);
            hit.Effects = HitEffect.HeavyBleeding | HitEffect.Fracture;
            var v = Body(hit, Stop("Chest", 2f, 1f));

            var legend = LegendOf(v);
            Assert.Contains("♦ тяжёлое кровотечение", legend);
            Assert.Contains("‡ перелом", legend);
            Assert.Contains(LedgerStyle.HeldGlyph + " броня удержала", legend);
            Assert.Contains("заброн. — заброневая травма", legend); // the header, spelled out
            Assert.DoesNotContain("лёгкое", legend);
            Assert.DoesNotContain(LedgerStyle.PiercedGlyph, legend);
            Assert.DoesNotContain("перелив", legend);
            Assert.DoesNotContain("смертельное", legend);
            Assert.EndsWith("Shift — кратко", legend);

            Assert.DoesNotContain("<size=", Basic(v, "Stomach"));
            Assert.DoesNotContain("Shift", Visible(Basic(v, "Stomach")));
            Assert.Empty(LedgerFormat.Legend(new VictimLedger.Victim(), Ru));
        }

        /// <summary>A mark drawn as an icon is explained by that icon, an icon header by its
        /// full name.</summary>
        [Fact]
        public void The_legend_explains_icons_by_their_icons()
        {
            var words = WithIcons("ru", LedgerStyle.IconOf(HitEffect.HeavyBleeding),
                LedgerStyle.OrganIcon, LedgerStyle.BluntIcon, LedgerStyle.EnergyIcon);
            var hit = Stop("Chest", 4f, 1f);
            hit.Effects = HitEffect.HeavyBleeding | HitEffect.InternalBleeding;
            hit.HasImpact = true;
            hit.EnergyJ = 900f;
            var organ = Shot("Stomach", 50f);
            organ.Organ = OrganZone.Liver;
            organ.OrganDirect = true;

            var legend = string.Join("\n", LedgerFormat.Legend(Body(hit, organ), words));
            Assert.Contains("<sprite name=\"plate_heavybleeding\"> тяжёлое кровотечение", legend);
            Assert.Contains(LedgerStyle.EffectGlyph(HitEffect.InternalBleeding) + " внутреннее", legend);
            Assert.Contains("<sprite name=\"plate_organ\"> задет критический орган", legend);
            Assert.Contains("<sprite name=\"plate_blunt\"> заброневая травма", legend);
            Assert.Contains("<sprite name=\"plate_energy\"> энергия на входе", legend);
        }

        [Fact]
        public void A_merged_run_shows_the_range_of_its_energy()
        {
            var a = Stop("Chest", 0.2f, 0.1f);
            a.HasImpact = true;
            a.EnergyJ = 433f;
            var b = Stop("Chest", 0.3f, 0.1f);
            b.HasImpact = true;
            b.EnergyJ = 2080f;

            Assert.Contains("433" + LedgerStyle.RangeSeparator + "2080",
                Cells(Rows(Extended(Body(a, b), "Chest"))[0]));
        }

        // ------------------------------------------------------------------ columns

        private static float PosBefore(string line, string text)
        {
            var at = line.IndexOf(text, StringComparison.Ordinal);
            Assert.True(at >= 0, $"'{text}' not in {line}");
            var matches = Regex.Matches(line.Substring(0, at), @"<pos=([\d.]+)em>");
            Assert.True(matches.Count > 0, $"no position before '{text}'");
            return float.Parse(matches[matches.Count - 1].Groups[1].Value,
                CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// A number column and its header end at the same place, and a column is as wide
        /// as its widest entry: the widths come from the measure the caller passes, here a
        /// fixed advance per character, with the header measured at the size it is drawn.
        /// </summary>
        [Fact]
        public void Number_headers_end_where_their_numbers_end()
        {
            const float perChar = 0.5f;
            var words = LedgerWords.Of("en");
            words.TextEm = text => text.Length * perChar;

            var hit = Shot("Chest", 12f);
            hit.HasImpact = true;
            hit.EnergyJ = 776f;
            hit.Effects = HitEffect.Pain;
            var text = LedgerFormat.Tooltip(Body(hit), "Chest", false, true, words);
            var header = HeaderOf(text);
            var row = Rows(text)[0];

            var headerEnd = PosBefore(header, "J") + "J".Length * perChar;
            var valueEnd = PosBefore(row, "776") + "776".Length * LedgerStyle.MonoEm;
            Assert.Equal(headerEnd, valueEnd, 1);

            // the debuffs start a gap after the energy column ends, not further
            Assert.Equal(valueEnd + LedgerStyle.ColumnGapEm, PosBefore(row, "!"), 1);
        }

        [Fact]
        public void A_measure_that_fails_falls_back_to_an_estimate()
        {
            var words = LedgerWords.Of("en");
            words.TextEm = text => float.NaN;
            var text = LedgerFormat.Tooltip(Body(Shot("Chest", 12f)), "Chest", false, true, words);
            Assert.DoesNotContain("NaN", text);
        }

        // ------------------------------------------------------------------ tooltip as a whole

        [Fact]
        public void A_long_list_keeps_the_latest_rows_and_says_what_it_left_out()
        {
            var hits = new List<VictimLedger.Hit>();
            var total = LedgerStyle.TooltipMaxLines + 6;
            for (var i = 0; i < total; i++)
            {
                hits.Add(Shot("Chest", 10f + i)); // enough to stay rows of their own
            }

            var text = Basic(Body(hits.ToArray()), "Chest", En);
            Assert.Equal("6 earlier hits not shown", Visible(Lines(text)[0]));
            Assert.Equal(LedgerStyle.TooltipMaxLines, Rows(text).Length);
            Assert.Equal((10 + total - 1).ToString(CultureInfo.InvariantCulture),
                Cells(Rows(text).Last())[0]);
        }

        [Fact]
        public void The_lethal_icon_shows_only_the_killer_and_where_it_stands()
        {
            var first = Shot("Chest", 10f);
            var v = Body(first, Next(first, "Chest", 4f), Shot("Head", 5f), Shot("Chest", 40f));
            v.Hits[3].Lethal = true;

            var lines = Lines(LedgerFormat.Tooltip(v, "Chest", true, false, Ru)).Select(Visible).ToArray();

            Assert.Equal("выстрел 3 из 3" + LedgerStyle.Separator + "в эту часть: 2", lines[0]);
            var rows = VisibleRows(LedgerFormat.Tooltip(v, "Chest", true, false, Ru));
            Assert.Single(rows);
            Assert.Contains("40", rows[0]);

            Assert.Null(LedgerFormat.Tooltip(v, "Head", true, false, En));
            Assert.Null(LedgerFormat.Tooltip(v, "RightArm", false, false, En));
            Assert.Null(LedgerFormat.Tooltip(null, "Chest", false, false, En));
        }

        [Fact]
        public void Numbers_stay_invariant_under_russian_words_and_a_comma_locale()
        {
            var saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("ru-RU");
                var hit = Shot("Chest", 31.24f);
                hit.HasBabt = true;
                hit.WoundHp = 26.1f;
                hit.BabtHp = 5.14f;
                hit.ArmorLoss = 1f;
                var row = Visible(Rows(Extended(Body(hit), "Chest"))[0]);

                Assert.Contains("31.2", row);
                Assert.Contains("26.1", row);
                Assert.DoesNotContain(",", row);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [Theory]
        [InlineData("Bullet", false, (int)HitKind.Wound)]
        [InlineData("Bullet", true, (int)HitKind.Blunt)]
        [InlineData("Sniper", false, (int)HitKind.Wound)]
        [InlineData("GrenadeFragment", false, (int)HitKind.Wound)]
        [InlineData("GrenadeFragment", true, (int)HitKind.Blunt)]
        [InlineData("Explosion", false, (int)HitKind.Blast)]
        [InlineData("Landmine", false, (int)HitKind.Blast)]
        [InlineData("Fall", false, (int)HitKind.Other)]
        [InlineData(null, false, (int)HitKind.Other)]
        public void The_kind_comes_from_the_damage_type_and_the_block(string type, bool blocked,
            int kind)
        {
            Assert.Equal((HitKind)kind, LedgerFormat.KindOf(new VictimLedger.Hit
            {
                TypeName = type, Blocked = blocked,
            }));
        }

        // ------------------------------------------------------------------ block

        [Theory]
        [InlineData(1, "1 попадание")]
        [InlineData(3, "3 попадания")]
        [InlineData(11, "11 попаданий")]
        [InlineData(21, "21 попадание")]
        public void The_block_counts_shots_in_the_language_s_own_plural(int n, string expected)
        {
            var hits = new List<VictimLedger.Hit>();
            for (var i = 0; i < n; i++)
            {
                var hit = Shot("Chest", 1f);
                hits.Add(hit);
                hits.Add(Next(hit, "Chest", 1f)); // continuations are not counted
            }

            var first = Visible(LedgerFormat.Block(Body(hits.ToArray()), Ru)[0]);
            Assert.StartsWith(expected + LedgerStyle.Separator, first);
        }

        /// <summary>
        /// The totals, then the killer: the part, the cartridge, what that shot cost the part
        /// and the organ it struck on the way — no shot numbers anywhere.
        /// </summary>
        [Fact]
        public void The_totals_tooltip_has_the_totals_then_the_killer()
        {
            var blunt = Stop("Chest", 4f, 3f);
            blunt.HasStamina = true;
            blunt.StaminaLoss = 80f;
            var hit = Shot("Stomach", 64.7f);
            var exit = Next(hit, "Stomach", 1.8f);
            exit.Organ = OrganZone.Spine;
            exit.OrganDirect = true;
            var v = Body(blunt, hit, exit);
            var central = Central(exit, 85f);
            central.Seq = v.NextSeq++;
            v.Hits.Add(central);

            var lines = LedgerFormat.Block(v, Ru);

            Assert.Equal(2, lines.Count);
            Assert.Equal("2 попадания · 155.5 HP · 1 заброн. · броня 3 · выносливость 80",
                Visible(lines[0]));
            Assert.Contains("<color=" + LedgerStyle.StaminaColor + ">", lines[0]);

            Assert.Equal(LedgerStyle.LethalGlyph + " Chest" + LedgerStyle.Separator +
                         "7.62x39 BP" + LedgerStyle.Separator + "85 позвоночник",
                Visible(lines[1]));
            Assert.Contains("<color=" + LedgerStyle.OrganColor + ">позвоночник</color>", lines[1]);
        }

        // ------------------------------------------------------------------ blood

        private const float Gap = 3f;

        private static float[] Slots(params (int Slot, float Value)[] set)
        {
            var a = new float[8];
            foreach (var (slot, value) in set)
            {
                a[slot] = value;
            }

            return a;
        }

        private static float[] Never() => Enumerable.Repeat(-1f, 8).ToArray();

        /// <summary>
        /// The live body: a part bleeding now has its rate and has bled from its start until
        /// now; a part that stopped has no rate and the length of the bleed it had; a part
        /// that lost nothing and is not bleeding is not a row.
        /// </summary>
        [Fact]
        public void Live_bleeds_read_their_rate_and_how_long()
        {
            const int chest = 1, stomach = 2, leftLeg = 5;
            var since = Never();
            var last = Never();
            since[stomach] = 100f; last[stomach] = 160f; // bleeding now
            since[leftLeg] = 50f; last[leftLeg] = 80f;   // stopped at 80
            var rows = LedgerFormat.Bleeds(
                Slots((stomach, 2f), (leftLeg, 120f)),
                Slots((stomach, 266f)),
                since, last, Slots((stomach, 80f), (leftLeg, 16f)),
                now: 161f, alive: true, gapSec: Gap);

            Assert.Equal(new[] { stomach, leftLeg }, rows.Select(r => r.Slot).ToArray());
            Assert.Equal(80f, rows[0].RateMlSec);
            Assert.Equal(61f, rows[0].Seconds, 3);
            Assert.Null(rows[1].RateMlSec);
            Assert.Equal(30f, rows[1].Seconds, 3);
            Assert.DoesNotContain(rows, r => r.Slot == chest);
        }

        /// <summary>
        /// A body bleeds no more: what was bleeding when it died reads as bleeding at the
        /// rate it had then, for as long as it bled — measured to its last drop, not to now.
        /// </summary>
        [Fact]
        public void A_dead_body_reads_as_it_was_when_it_died()
        {
            const int stomach = 2, leftLeg = 5;
            var since = Never();
            var last = Never();
            since[stomach] = 100f; last[stomach] = 160f; // bleeding at death
            since[leftLeg] = 50f; last[leftLeg] = 80f;   // long stopped by then
            var rows = LedgerFormat.Bleeds(Slots((stomach, 300f), (leftLeg, 120f)),
                Slots(), since, last, Slots((stomach, 80f), (leftLeg, 16f)),
                now: 900f, alive: false, gapSec: Gap);

            Assert.Equal(80f, rows[0].RateMlSec);
            Assert.Equal(60f, rows[0].Seconds, 3);
            Assert.Null(rows[1].RateMlSec);
        }

        [Fact]
        public void The_blood_tooltip_is_a_table_with_a_total()
        {
            const int stomach = 2, leftLeg = 5;
            var rows = new List<LedgerFormat.BleedRow>
            {
                new LedgerFormat.BleedRow { Slot = stomach, RateMlSec = 80f, Seconds = 45f, ExternalMl = 2f, InternalMl = 266f },
                new LedgerFormat.BleedRow { Slot = leftLeg, Seconds = 72f, ExternalMl = 120f },
            };
            var names = new[] { "голова", "грудь", "живот", "л.рук", "п.рук", "л.нога", "п.нога", "прочее" };

            var lines = Lines(LedgerFormat.BloodTooltip(rows, names, 80f, Ru));

            Assert.Equal(4, lines.Length); // header, two parts, total
            Assert.Equal(new[] { "часть", "мл/с", "кровоточит", "наружу, мл", "внутрь, мл" },
                Cells(lines[0]));
            Assert.Equal(new[] { "живот", "80", "0:45", "2", "266" }, Cells(lines[1]));
            Assert.Equal(new[] { "л.нога", LedgerStyle.Missing, "1:12", "120", "0" }, Cells(lines[2]));
            Assert.Equal(new[] { "итого", "80", LedgerStyle.Missing, "122", "266" }, Cells(lines[3]));

            // a dead body has no rate now
            var dead = Lines(LedgerFormat.BloodTooltip(rows, names, null, Ru));
            Assert.Equal(LedgerStyle.Missing, Cells(dead[3])[1]);

            Assert.Equal("кровопотери нет",
                Visible(LedgerFormat.BloodTooltip(new List<LedgerFormat.BleedRow>(), names, 0f, Ru)));
        }

        [Theory]
        [InlineData(0f, "0:00")]
        [InlineData(41.9f, "0:41")]
        [InlineData(135f, "2:15")]
        [InlineData(725f, "12:05")]
        public void Bleeding_time_reads_in_minutes_and_seconds(float seconds, string expected)
        {
            Assert.Equal(expected, LedgerFormat.Clock(seconds));
        }

        [Fact]
        public void A_body_that_bled_out_says_so_instead_of_a_killer()
        {
            var v = Body(Shot("LeftLeg", 25f));
            v.Exsanguinated = true;
            v.DeathCurMl = 2410f;
            v.DeathMaxMl = 5000f;

            var lines = LedgerFormat.Block(v, Ru);
            Assert.Equal(LedgerStyle.BledOutGlyph + " истёк кровью при 2410/5000 мл", lines[1]);
        }

        [Fact]
        public void A_block_with_nothing_on_record_is_empty()
        {
            Assert.Empty(LedgerFormat.Block(null, En));
            Assert.Empty(LedgerFormat.Block(new VictimLedger.Victim(), En));
        }

        /// <summary>
        /// Every word the formatter asks for is in the English table: a key that is not
        /// would print as itself on every client.
        /// </summary>
        [Fact]
        public void Every_word_the_formatter_uses_is_in_the_table()
        {
            var missing = new HashSet<string>();
            var en = LedgerLocale.Tables[LedgerLocale.Fallback];
            var words = LedgerWords.Of("en");
            words.Text = key =>
            {
                if (!en.ContainsKey(key))
                {
                    missing.Add(key);
                }

                return LedgerLocale.Get(key, "en");
            };
            words.Plural = (n, key) =>
            {
                if (!en.ContainsKey(key))
                {
                    missing.Add(key);
                }

                return LedgerLocale.Plural(n, key, "en");
            };

            var blunt = Stop("Chest", 4f, 1f);
            var exit = Next(blunt, "Chest", 2f);
            var other = Shot("Chest", 3f);
            other.ArmorLoss = 1f; // pierced
            other.Armour = new List<VictimLedger.ArmourLayer>
            {
                new VictimLedger.ArmourLayer { Slot = "Front_plate", Loss = 0.5f },
                new VictimLedger.ArmourLayer { Slot = "Soft_armor_front", Loss = 0.5f },
            };
            other.Effects = (HitEffect)((1 << LedgerEffects.Order.Length) - 1); // every debuff
            var piece = Next(blunt, "Chest", 2f, HitRole.Fragment);
            piece.Organ = OrganZone.Heart;
            piece.OrganDirect = true;
            var source = Shot("Stomach", 50f);
            var v = Body(blunt, exit, other, piece, Shot("Chest", 0f), Shot("Chest", 0f), source);
            var spill = Spill(source, "Chest", 10f);
            spill.Seq = v.NextSeq++;
            v.Hits.Add(spill);
            var central = Central(source, 85f);
            central.Seq = v.NextSeq++;
            v.Hits.Add(central);
            v.Dropped = 3;

            foreach (var part in new[] { "Chest", "Stomach" })
            {
                foreach (var extended in new[] { false, true })
                {
                    foreach (var lethal in new[] { false, true })
                    {
                        LedgerFormat.Tooltip(v, part, lethal, extended, words);
                    }
                }
            }

            // and once more with every icon drawn: the legend then names them in other words
            words.Icon = id => "<sprite name=\"plate_" + id + "\">";
            foreach (var part in new[] { "Chest", "Stomach" })
            {
                foreach (var extended in new[] { false, true })
                {
                    LedgerFormat.Tooltip(v, part, false, extended, words);
                }
            }

            LedgerFormat.Block(v, words);
            LedgerFormat.Legend(v, words);
            words.Icon = null;
            central.Lethal = false;
            v.Exsanguinated = true;
            LedgerFormat.Block(v, words);
            LedgerFormat.Legend(v, words);

            var bleeds = new List<LedgerFormat.BleedRow>
            {
                new LedgerFormat.BleedRow { Slot = 2, RateMlSec = 5f, Seconds = 10f, ExternalMl = 50f },
            };
            LedgerFormat.BloodTooltip(bleeds, null, 5f, words);
            LedgerFormat.BloodTooltip(new List<LedgerFormat.BleedRow>(), null, 0f, words);

            Assert.Empty(missing);
        }

        /// <summary>
        /// The diagnostics compare where the formatter put each column with where
        /// TextMeshPro drew it; for that they count elements as TextMeshPro does — every
        /// character, line breaks included, a sprite as one, every other tag as none.
        /// </summary>
        [Fact]
        public void Planned_columns_are_read_back_by_element()
        {
            var stops = LedgerDiagnostics.PlannedStops(
                "<alpha=#66>HP<alpha=#FF>\n<sprite name=\"plate_lethal\"><pos=2.5em><mspace=0.6em> 3.4</mspace>" +
                "<pos=6em><color=#E5484D>ab</color>");

            Assert.Equal(2, stops.Count);
            Assert.Equal(1, stops[0].Line);
            Assert.Equal(2.5f, stops[0].Em, 3);
            Assert.Equal(4, stops[0].Element); // "H", "P", "\n", the sprite
            Assert.Equal(6f, stops[1].Em, 3);
            Assert.Equal(8, stops[1].Element); // then " 3.4"
        }
    }
}
