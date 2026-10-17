using System;
using System.Globalization;
using System.Linq;
using System.Text;
using EFT;
using EFT.HealthSystem;
using PLATE.Client.Overlay;
using UnityEngine;

namespace PLATE.Client.Blood
{
    /// <summary>
    /// Registers the mod's own health effects with the game. The game finds its effects
    /// by reflection over the nested classes of <c>ActiveHealthController</c> once, at
    /// type load, and keeps what it found in plain dictionaries — so a class of the
    /// mod's is unknown to it, and teaching it is four entries:
    /// the byte code that tags the effect in a health sync packet
    /// (<c>HealthHelper.EffectTypeCode</c>, both directions), the constructor it is
    /// rebuilt with from a stored profile (<c>EffectActivator&lt;ActiveHealthController&gt;</c>),
    /// its display name (<c>HealthHelper._effectNames</c>) — and its icon
    /// (<c>StaticIcons.EffectIcons</c>), without which the health panel simply leaves it
    /// out. The approach is the one EFTEffectManager takes; its registration is not used
    /// because it registers for the local player's controller only, and paralysis is
    /// mostly a bot's.
    ///
    /// The effect is not restorable, so <c>ActiveHealthController.Store</c> never writes
    /// it to the profile and the server never sees its name.
    /// </summary>
    internal static class CustomEffects
    {
        /// <summary>The icon beside the plugin, in the ledger's icons/ folder.</summary>
        private const string ParalysisIconFile = "plate_paralyzed.png";

        private static bool _registered;
        private static bool _iconTried;

        public static bool Registered => _registered;

        /// <summary>The byte the effect is tagged with, once registered.</summary>
        public static byte ParalysisCode { get; private set; }

        private static bool _internalRegistered;

        public static bool InternalBleedingRegistered => _internalRegistered;

        /// <summary>The byte the internal bleeding effect is tagged with, once registered.</summary>
        public static byte InternalBleedingCode { get; private set; }

        /// <summary>The internal bleeding icon, the ledger's own tile.</summary>
        private const string InternalBleedingIconFile = "plate_internalbleeding.png";

        /// <summary>
        /// Puts the effects in the game's registries — paralysis first, then internal
        /// bleeding, so each takes the same code on every client. Called once from the
        /// plugin's start, before any raid; safe to call again. Fails closed: an effect the
        /// game cannot name is never added (see <see cref="CrippleSystem.Paralyse"/>,
        /// <see cref="PlateBloodManager.AddInternal"/>).
        /// </summary>
        public static void Register()
        {
            if (!_registered && TryRegister<PlateParalysis>(PlateParalysis.TypeName,
                    typeof(IPlateParalysis), "Paralysis", out var paralysis))
            {
                ParalysisCode = paralysis;
                _registered = true;
            }

            if (!_internalRegistered && TryRegister<PlateInternalBleeding>(PlateInternalBleeding.TypeName,
                    typeof(IPlateInternalBleeding), "InternalBleeding", out var internalBleeding))
            {
                InternalBleedingCode = internalBleeding;
                _internalRegistered = true;
            }

            // and the twins that show them after the raid
            AfterRaidEffects.Register();
        }

        private static bool TryRegister<T>(string typeName, Type marker, string what, out byte code)
            where T : ActiveHealthController.Effect, new()
        {
            code = 0;
            try
            {
                var toByte = HealthHelper.EffectTypeCode._typeToByte;
                var toType = HealthHelper.EffectTypeCode._byteToType;
                if (toByte.TryGetValue(typeName, out var existing))
                {
                    code = existing; // registered already in this domain
                }
                else
                {
                    // the game numbers its effects from 0 upward by name; the mod's take
                    // the first free code from the top, where nothing of the game's will
                    // reach before it has twice as many effects as now
                    var free = -1;
                    for (var c = byte.MaxValue; c > 0; c--)
                    {
                        if (!toType.ContainsKey((byte)c))
                        {
                            free = c;
                            break;
                        }
                    }

                    if (free < 0)
                    {
                        Plugin.Log.LogError($"[PLATE] {what}: no free effect code, effect disabled");
                        return false;
                    }

                    code = (byte)free;
                    toByte[typeName] = code;
                    toType[code] = typeName;
                }

                HealthHelper.EffectActivator<ActiveHealthController>._constructors[typeName] = () => new T();
                HealthHelper._effectNames[marker] = what;
                Plugin.Verbose($"[PLATE] {what} registered as effect code {code}");
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"[PLATE] {what} registration failed, effect disabled: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Gives the health panel the effect's icon. The game fills its icon table when its
        /// settings asset deserializes, so this waits until that asset exists and runs on
        /// the main thread (from the plugin's update, and again when the effect starts).
        /// A missing file leaves the effect without an icon, which the panel copes with by
        /// not drawing it; the ledger and the behaviour do not depend on it.
        /// </summary>
        public static void EnsureIcon()
        {
            if (_iconTried)
            {
                return;
            }

            System.Collections.Generic.Dictionary<Type, Sprite> icons;
            try
            {
                // the game's UI is up: its settings and icons are loaded by then (asking
                // EFTHardSettings for them earlier, during loading, throws)
                if (EFT.UI.ItemUiContext.Instance == null)
                {
                    return;
                }

                var settings = EFTHardSettings.Instance;
                icons = settings != null ? settings.StaticIcons?.EffectIcons?.EffectIcons : null;
            }
            catch
            {
                icons = null;
            }

            if (icons == null)
            {
                return; // not loaded yet: ask again next frame
            }

            _iconTried = true;
            SetIcon(icons, typeof(IPlateParalysis), ParalysisIconFile, "Paralysis", replace: false);
            SetIcon(icons, typeof(IPlateInternalBleeding), InternalBleedingIconFile, "InternalBleeding",
                replace: false);

            // the game's own StaminaZero — stamina to nothing, which the mod puts on a body
            // winded by behind-armour trauma and on one short of blood — has neither an
            // icon nor a name of its own in the game: the panel drew a placeholder and the
            // class name. It is being winded, and shows as the ledger shows it
            SetIcon(icons, typeof(IStaminaZeroEffect), WindedIconFile, "StaminaZero", replace: true);
        }

        /// <summary>The icon of being winded, the ledger's own tile.</summary>
        private const string WindedIconFile = "plate_winded.png";

        private static void SetIcon(System.Collections.Generic.Dictionary<Type, Sprite> icons,
            Type effect, string file, string what, bool replace)
        {
            try
            {
                if (!replace && icons.ContainsKey(effect))
                {
                    return;
                }

                var log = new StringBuilder();
                var tile = LedgerIcons.LoadTile(file, log);
                if (tile == null)
                {
                    Plugin.Log.LogWarning($"[PLATE] {what} icon not loaded ({file}){log}");
                    return;
                }

                icons[effect] = Sprite.Create(tile,
                    new Rect(0f, 0f, tile.width, tile.height), new Vector2(0.5f, 0.5f));
                Plugin.Verbose($"[PLATE] {what} icon registered");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[PLATE] {what} icon failed: {ex.Message}");
            }
        }

        private static string _namesCulture;
        private static float _namesCheckedAt = float.NegativeInfinity;

        /// <summary>
        /// The panel names an effect by <c>HealthHelper._effectNames</c> passed through the
        /// game's localization; StaminaZero's entry is a key the game never translated, so
        /// it read "StaminaZeroEffect". The entry is given the ledger's word for being
        /// winded in the client's language — a string the localization does not know comes
        /// back unchanged — and again whenever the language changes. Once a second, once
        /// the game's UI is up.
        /// </summary>
        public static void RefreshNames()
        {
            var now = Time.unscaledTime;
            if (now - _namesCheckedAt < 1f)
            {
                return;
            }

            _namesCheckedAt = now;
            try
            {
                if (EFT.UI.ItemUiContext.Instance == null)
                {
                    return;
                }

                var culture = LedgerLocale.Culture;
                if (culture == _namesCulture)
                {
                    return;
                }

                _namesCulture = culture;
                HealthHelper._effectNames[typeof(IStaminaZeroEffect)] = EffectName("effect.winded", culture);
                HealthHelper._effectNames[typeof(IPlateParalysis)] = EffectName("effect.paralysis", culture);
                HealthHelper._effectNames[typeof(IPlateInternalBleeding)] = EffectName("effect.internalbleeding", culture);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[PLATE] StaminaZero name failed: {ex.Message}");
            }
        }

        /// <summary>The effect's name in the client's language.</summary>
        /// <summary>
        /// An effect's name as the health panel shows it: the ledger's word with a capital,
        /// as the game writes its own ("Тяжёлое кровотечение") — the ledger's rows and
        /// legend use the same words in the middle of a line, in lower case.
        /// </summary>
        internal static string EffectName(string key, string culture)
        {
            var word = LedgerLocale.Get(key, culture);
            if (string.IsNullOrEmpty(word))
            {
                return word;
            }

            CultureInfo ci;
            try
            {
                ci = CultureInfo.GetCultureInfo(culture ?? "en");
            }
            catch (CultureNotFoundException)
            {
                ci = CultureInfo.InvariantCulture;
            }

            return char.ToUpper(word[0], ci) + word.Substring(1);
        }
        public static string ParalysisWord()
        {
            return EffectName("effect.paralysis", LedgerLocale.Culture);
        }

        /// <summary>Internal bleeding's name in the client's language.</summary>
        public static string InternalBleedingWord()
        {
            return EffectName("effect.internalbleeding", LedgerLocale.Culture);
        }

        /// <summary>One line for the start-up log: what the game now knows about the effect.</summary>
        public static string Describe()
        {
            return Describe("paralysis", _registered, ParalysisCode, PlateParalysis.TypeName) + "; " +
                   Describe("internal bleeding", _internalRegistered, InternalBleedingCode,
                       PlateInternalBleeding.TypeName);
        }

        private static string Describe(string what, bool registered, byte code, string typeName)
        {
            if (!registered)
            {
                return what + ": not registered";
            }

            var resolves = HealthHelper.EffectTypeCode._byteToType.TryGetValue(code, out var name) &&
                           name == typeName;
            var collisions = HealthHelper.EffectTypeCode._typeToByte.Count(kv => kv.Value == code);
            return $"{what}: code {code}, resolves={resolves}, holders={collisions}";
        }
    }
}
