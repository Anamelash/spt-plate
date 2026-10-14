using System;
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

        /// <summary>
        /// Puts the effect in the game's registries. Called once from the plugin's start,
        /// before any raid; safe to call again. Fails closed: an effect the game cannot
        /// name is never added (see <see cref="CrippleSystem.Paralyse"/>).
        /// </summary>
        public static void Register()
        {
            if (_registered)
            {
                return;
            }

            try
            {
                var toByte = HealthHelper.EffectTypeCode._typeToByte;
                var toType = HealthHelper.EffectTypeCode._byteToType;
                if (toByte.TryGetValue(PlateParalysis.TypeName, out var existing))
                {
                    ParalysisCode = existing; // registered already in this domain
                }
                else
                {
                    // the game numbers its effects from 0 upward by name; the mod's take
                    // the first free code from the top, where nothing of the game's will
                    // reach before it has twice as many effects as now
                    var code = -1;
                    for (var c = byte.MaxValue; c > 0; c--)
                    {
                        if (!toType.ContainsKey((byte)c))
                        {
                            code = c;
                            break;
                        }
                    }

                    if (code < 0)
                    {
                        Plugin.Log.LogError("[PLATE] Paralysis: no free effect code, effect disabled");
                        return;
                    }

                    ParalysisCode = (byte)code;
                    toByte[PlateParalysis.TypeName] = ParalysisCode;
                    toType[ParalysisCode] = PlateParalysis.TypeName;
                }

                HealthHelper.EffectActivator<ActiveHealthController>._constructors[PlateParalysis.TypeName] =
                    () => new PlateParalysis();
                HealthHelper._effectNames[typeof(IPlateParalysis)] = "Paralysis";
                _registered = true;
                Plugin.Log.LogInfo($"[PLATE] Paralysis registered as effect code {ParalysisCode}");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"[PLATE] Paralysis registration failed, effect disabled: {ex.Message}");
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
            try
            {
                if (icons.ContainsKey(typeof(IPlateParalysis)))
                {
                    return;
                }

                var log = new StringBuilder();
                var tile = LedgerIcons.LoadTile(ParalysisIconFile, log);
                if (tile == null)
                {
                    Plugin.Log.LogWarning($"[PLATE] Paralysis icon not loaded ({ParalysisIconFile}){log}");
                    return;
                }

                icons[typeof(IPlateParalysis)] = Sprite.Create(tile,
                    new Rect(0f, 0f, tile.width, tile.height), new Vector2(0.5f, 0.5f));
                Plugin.Log.LogInfo("[PLATE] Paralysis icon registered");
            }
            catch (Exception ex)
            {
                _iconTried = true;
                Plugin.Log.LogWarning($"[PLATE] Paralysis icon failed: {ex.Message}");
            }
        }

        /// <summary>The effect's name in the client's language.</summary>
        public static string ParalysisWord()
        {
            return LedgerLocale.Get("effect.paralysis", LedgerLocale.Culture);
        }

        /// <summary>One line for the start-up log: what the game now knows about the effect.</summary>
        public static string Describe()
        {
            if (!_registered)
            {
                return "paralysis: not registered";
            }

            var resolves = HealthHelper.EffectTypeCode._byteToType.TryGetValue(ParalysisCode, out var name) &&
                           name == PlateParalysis.TypeName;
            var collisions = HealthHelper.EffectTypeCode._typeToByte
                .Count(kv => kv.Value == ParalysisCode);
            return $"paralysis: code {ParalysisCode}, resolves={resolves}, holders={collisions}";
        }
    }
}
