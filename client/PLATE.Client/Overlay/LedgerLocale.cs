using System;
using System.Collections.Generic;
using EFT;
using EFT.UI;

namespace PLATE.Client.Overlay
{
    /// <summary>
    /// The ledger's own words in the client's language: the column names, the debuffs,
    /// the legend. Words the game already has — its unit "HP", body parts, damage
    /// types, cartridge names — are the game's, through its own keys; only what the game
    /// has no key for lives here.
    ///
    /// One table per language, English the fallback, every key in one place, so adding a
    /// language is one more table. Read directly by the client's culture rather than
    /// registered with the game's localisation: <c>LocalizationManager.UpdateLocales</c>
    /// marks a language it had not loaded yet as loaded, and the game would then skip
    /// fetching that language's own texts when the player switches to it.
    ///
    /// Numbers are not formatted here: the ledger prints them invariant everywhere, so a
    /// language changes the words and never the decimal point.
    /// </summary>
    internal static class LedgerLocale
    {
        internal const string Fallback = "en";

        /// <summary>Plural forms are written in one value, separated by this.</summary>
        internal const char FormSeparator = '|';

        internal static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Tables =
            new Dictionary<string, IReadOnlyDictionary<string, string>>
            {
                ["en"] = new Dictionary<string, string>
                {
                    ["col.wound"] = "wound",
                    ["col.blunt"] = "blunt",
                    ["col.armour"] = "armour",
                    ["col.energy"] = "J",
                    ["legend.blunt"] = "blunt — behind-armour trauma",
                    ["legend.energy"] = "J — energy on arrival",
                    ["legend.blunt.full"] = "behind-armour trauma",
                    ["legend.energy.full"] = "energy on arrival, J",
                    ["organ.hit"] = "critical organ struck",
                    ["heal"] = "healing",
                    ["effect.heavybleeding"] = "heavy bleeding",
                    ["effect.lightbleeding"] = "light bleeding",
                    ["effect.internalbleeding"] = "internal bleeding",
                    ["effect.fracture"] = "fracture",
                    ["effect.winded"] = "winded",
                    ["effect.contusion"] = "contusion",
                    ["effect.tremor"] = "tremor",
                    ["effect.pain"] = "pain",
                    ["effect.partdestroyed"] = "part destroyed",
                    ["effect.paralysis"] = "paralysed",
                    ["armour.held"] = "armour held",
                    ["armour.pierced"] = "armour pierced",
                    ["overflow.out"] = "part of the damage spilled into other parts",
                    ["overflow.in"] = "spilled over from another part",
                    ["merged"] = "alike hits with no effect",
                    ["lethal"] = "lethal",
                    ["block.blunt"] = "blunt",
                    ["block.stamina"] = "stamina",
                    ["organ.heart"] = "heart",
                    ["organ.liver"] = "liver",
                    ["organ.spine"] = "spine",
                    ["organ.lumbar"] = "lumbar spine",
                    ["organ.brain"] = "brain",
                    ["organ.cord"] = "cervical cord",
                    ["organ.spleen"] = "spleen",
                    ["organ.aorta"] = "aorta",
                    ["organ.femoral"] = "femoral artery",
                    ["organ.iliac"] = "iliac artery",
                    ["hits"] = "hit|hits",
                    ["bledOut"] = "bled out at",
                    ["bledOut.collapse"] = "circulatory collapse",
                    ["bledOut.debt"] = "irreversible shock",
                    ["blood.volume"] = "blood",
                    ["blood.pressure"] = "pressure",
                    ["earlier"] = "{0} earlier hits not shown",
                    ["hint.basic"] = "Shift — basic",
                    ["lethal.of"] = "shot {0} of {1}",
                    ["lethal.part"] = "{0} on this part",
                    ["blood.col.part"] = "part",
                    ["blood.col.rate"] = "ml/s",
                    ["blood.col.time"] = "bleeding for",
                    ["blood.col.ext"] = "out, ml",
                    ["blood.col.int"] = "inside, ml",
                    ["blood.total"] = "total",
                    ["blood.none"] = "no blood lost",
                    ["blood.other"] = "other",
                    ["ml"] = "ml",
                    ["l"] = "L",
                    ["details"] = "details",
                    ["legend"] = "legend",
                    ["slot.front_plate"] = "F",
                    ["slot.back_plate"] = "B",
                    ["slot.left_side_plate"] = "L",
                    ["slot.right_side_plate"] = "R",
                    ["slot.soft_armor_front"] = "f",
                    ["slot.soft_armor_back"] = "b",
                    ["slot.soft_armor_left"] = "l",
                    ["slot.soft_armor_right"] = "r",
                    ["slot.collar"] = "col.",
                    ["slot.groin"] = "groin",
                    ["slot.groin_back"] = "groin b.",
                    ["slot.shoulder_l"] = "sh. l",
                    ["slot.shoulder_r"] = "sh. r",
                    ["slot.helmet_top"] = "top",
                    ["slot.helmet_back"] = "nape",
                    ["slot.helmet_ears"] = "ears",
                    ["slot.helmet_eyes"] = "eyes",
                    ["slot.helmet_jaw"] = "jaw",
                    ["slot.headwear"] = "helmet",
                    ["slot.facecover"] = "mask",
                    ["slot.eyewear"] = "glasses",
                    ["slot.mod_equipment"] = "visor",
                    ["slot.armorvest"] = "vest",
                    ["slot.tacticalvest"] = "rig",
                },
                ["ru"] = new Dictionary<string, string>
                {
                    ["col.wound"] = "рана",
                    ["col.blunt"] = "заброн.",
                    ["col.armour"] = "броня",
                    ["col.energy"] = "Дж",
                    ["legend.blunt"] = "заброн. — заброневая травма",
                    ["legend.energy"] = "Дж — энергия на входе",
                    ["legend.blunt.full"] = "заброневая травма",
                    ["legend.energy.full"] = "энергия на входе, Дж",
                    ["organ.hit"] = "задет критический орган",
                    ["heal"] = "лечение",
                    ["effect.heavybleeding"] = "тяжёлое кровотечение",
                    ["effect.lightbleeding"] = "лёгкое кровотечение",
                    ["effect.internalbleeding"] = "внутреннее кровотечение",
                    ["effect.fracture"] = "перелом",
                    ["effect.winded"] = "сбито дыхание",
                    ["effect.contusion"] = "контузия",
                    ["effect.tremor"] = "тремор",
                    ["effect.pain"] = "боль",
                    ["effect.partdestroyed"] = "часть уничтожена",
                    ["effect.paralysis"] = "паралич",
                    ["armour.held"] = "броня удержала",
                    ["armour.pierced"] = "броня пробита",
                    ["overflow.out"] = "часть урона ушла в другие части",
                    ["overflow.in"] = "перелив из другой части",
                    ["merged"] = "однотипных попаданий без последствий",
                    ["lethal"] = "смертельное",
                    ["block.blunt"] = "заброн.",
                    ["block.stamina"] = "выносливость",
                    ["organ.heart"] = "сердце",
                    ["organ.liver"] = "печень",
                    ["organ.spine"] = "позвоночник",
                    ["organ.lumbar"] = "поясн. отдел",
                    ["organ.brain"] = "мозг",
                    ["organ.cord"] = "спинной мозг",
                    ["organ.spleen"] = "селезёнка",
                    ["organ.aorta"] = "аорта",
                    ["organ.femoral"] = "артерия бедра",
                    ["organ.iliac"] = "артерия таза",
                    ["hits"] = "попадание|попадания|попаданий",
                    ["bledOut"] = "истёк кровью при",
                    ["bledOut.collapse"] = "коллапс кровообращения",
                    ["bledOut.debt"] = "необратимый шок",
                    ["blood.volume"] = "кровь",
                    ["blood.pressure"] = "давление",
                    ["earlier"] = "ранних попаданий скрыто: {0}",
                    ["hint.basic"] = "Shift — кратко",
                    ["lethal.of"] = "выстрел {0} из {1}",
                    ["lethal.part"] = "в эту часть: {0}",
                    ["blood.col.part"] = "часть",
                    ["blood.col.rate"] = "мл/с",
                    ["blood.col.time"] = "кровоточит",
                    ["blood.col.ext"] = "наружу, мл",
                    ["blood.col.int"] = "внутрь, мл",
                    ["blood.total"] = "итого",
                    ["blood.none"] = "кровопотери нет",
                    ["blood.other"] = "прочее",
                    ["ml"] = "мл",
                    ["l"] = "л",
                    ["details"] = "подробно",
                    ["legend"] = "легенда",
                    ["slot.front_plate"] = "Г",
                    ["slot.back_plate"] = "С",
                    ["slot.left_side_plate"] = "Л",
                    ["slot.right_side_plate"] = "П",
                    ["slot.soft_armor_front"] = "г",
                    ["slot.soft_armor_back"] = "с",
                    ["slot.soft_armor_left"] = "л",
                    ["slot.soft_armor_right"] = "п",
                    ["slot.collar"] = "вор.",
                    ["slot.groin"] = "пах",
                    ["slot.groin_back"] = "пах сз.",
                    ["slot.shoulder_l"] = "плеч. л",
                    ["slot.shoulder_r"] = "плеч. п",
                    ["slot.helmet_top"] = "верх",
                    ["slot.helmet_back"] = "зат.",
                    ["slot.helmet_ears"] = "уши",
                    ["slot.helmet_eyes"] = "глаза",
                    ["slot.helmet_jaw"] = "чел.",
                    ["slot.headwear"] = "шлем",
                    ["slot.facecover"] = "маска",
                    ["slot.eyewear"] = "очки",
                    ["slot.mod_equipment"] = "забр.",
                    ["slot.armorvest"] = "бронеж.",
                    ["slot.tacticalvest"] = "разгр.",
                },
            };

        /// <summary>The key in <paramref name="culture"/>'s table, else in English, else
        /// the key itself — a missing word shows as its key, not as nothing.</summary>
        public static string Get(string key, string culture)
        {
            if (key == null)
            {
                return "";
            }

            if (culture != null && Tables.TryGetValue(culture, out var table) &&
                table.TryGetValue(key, out var text))
            {
                return text;
            }

            return Tables[Fallback].TryGetValue(key, out var english) ? english : key;
        }

        /// <summary>
        /// The form of a counted word for <paramref name="n"/>. Russian has three (1, 2–4,
        /// 5–20 and the rest by the last digits), English two; a language without its own
        /// table counts in English.
        /// </summary>
        public static string Plural(int n, string key, string culture)
        {
            var hasOwn = culture != null && Tables.TryGetValue(culture, out var own) &&
                         own.ContainsKey(key);
            var forms = Get(key, hasOwn ? culture : Fallback).Split(FormSeparator);
            var form = PluralForm(n, hasOwn ? culture : Fallback);
            return forms[Math.Min(form, forms.Length - 1)];
        }

        internal static int PluralForm(int n, string culture)
        {
            n = Math.Abs(n);
            if (culture == "ru")
            {
                var last = n % 10;
                var lastTwo = n % 100;
                if (last == 1 && lastTwo != 11)
                {
                    return 0;
                }

                return last >= 2 && last <= 4 && (lastTwo < 12 || lastTwo > 14) ? 1 : 2;
            }

            return n == 1 ? 0 : 1;
        }

        /// <summary>The client's language as the game names it ("ru", "en"); English
        /// when the game cannot say.</summary>
        public static string Culture
        {
            get
            {
                try
                {
                    var culture = LocalizationManager.Instance.Culture;
                    return string.IsNullOrEmpty(culture) ? Fallback : culture;
                }
                catch
                {
                    return Fallback;
                }
            }
        }

        /// <summary>
        /// Everything the formatter needs to speak the client's language: this table in
        /// the current culture, and the game's own words for body parts, damage types and
        /// its health unit. Built per use — a language switch takes effect on the next
        /// tooltip. <paramref name="textEm"/> measures text in the font it will be drawn
        /// in; without one, widths are estimated from length. Icons are the game's own
        /// (<see cref="LedgerIcons"/>), and the game's tooltip label is given them here,
        /// before any text that names one reaches it.
        /// </summary>
        public static LedgerWords Words(Func<string, float> textEm = null)
        {
            var culture = Culture;
            try
            {
                var context = ItemUiContext.Instance;
                if (context != null && context.Tooltip != null)
                {
                    LedgerIcons.BindTooltip(context.Tooltip._label);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"[PLATE] Ledger icons: {ex.Message}");
            }

            return new LedgerWords
            {
                Text = key => Get(key, culture),
                Plural = (n, key) => Plural(n, key, culture),
                Part = part => Lower(GameWord(part)),
                DamageType = type => Lower(GameWord("DamageType_" + type, type)),
                Hp = GameWord("HP"),
                Icon = LedgerIcons.Tag,
                // the label measures an icon tag the way it draws it, sprite asset and all
                IconEm = textEm,
                TextEm = textEm ?? LedgerWords.EstimateEm,
            };
        }

        /// <summary>A word in the game's locale; <paramref name="otherwise"/> when the
        /// game has no entry (it hands an unknown key back unchanged).</summary>
        private static string GameWord(string key, string otherwise = null)
        {
            if (string.IsNullOrEmpty(key))
            {
                return otherwise ?? key;
            }

            try
            {
                var text = key.Localized();
                return string.IsNullOrEmpty(text) || text == key ? otherwise ?? key : text;
            }
            catch
            {
                return otherwise ?? key;
            }
        }

        // the game writes body parts in capitals for its labels; inside a sentence they
        // read as words
        private static string Lower(string text)
        {
            return string.IsNullOrEmpty(text) ? text : text.ToLowerInvariant();
        }
    }
}
