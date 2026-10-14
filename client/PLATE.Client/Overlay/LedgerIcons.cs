using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using HarmonyLib;
using TMPro;
using UnityEngine;
using EFT.UI;
using UnityEngine.TextCore;

namespace PLATE.Client.Overlay
{
    /// <summary>
    /// The game's own icons inside the ledger's tooltip text. The tooltip is one
    /// TextMeshPro label, and TextMeshPro draws a picture inline only from a sprite asset —
    /// so one is built here, at first use, from the sprites the game itself draws effects
    /// with (<c>EFTHardSettings.StaticIcons</c>), and given to the tooltip's label. The
    /// formatter then writes <c>&lt;sprite name="…"&gt;</c> where it would have written a
    /// glyph.
    ///
    /// Which sprite stands for what is <see cref="Sources"/>: the game's own where it has
    /// one, the mod's own tiles (painted to match, shipped as PNG in the plugin's icons/
    /// folder and packed into one atlas here) where it has none. An icon the table does
    /// not name, or one whose sprite cannot be had, stays the formatter's glyph — a missing
    /// picture costs the picture, never the row. With `Corpse tab diagnostics` on, every
    /// sprite of StaticIcons is written to ledger-diag/sprites/ once per session.
    /// </summary>
    internal static class LedgerIcons
    {
        /// <summary>
        /// Ledger icon → its picture: a path in StaticIcons (a field and, for a dictionary
        /// or the effect set, the key in it), or <c>file:</c> and a PNG in the plugin's
        /// icons/ folder.
        /// </summary>
        internal static readonly IReadOnlyDictionary<string, string> Sources =
            new Dictionary<string, string>
            {
                [LedgerStyle.LethalIcon] = "DamageResultSprites.Lethal",
                [LedgerStyle.IconOf(HitEffect.HeavyBleeding)] = "EffectIcons.HeavyBleeding",
                [LedgerStyle.IconOf(HitEffect.LightBleeding)] = "EffectIcons.LightBleeding",
                [LedgerStyle.IconOf(HitEffect.Fracture)] = "EffectIcons.Fracture",
                [LedgerStyle.IconOf(HitEffect.Contusion)] = "EffectIcons.Contusion",
                [LedgerStyle.IconOf(HitEffect.Tremor)] = "EffectIcons.Tremor",
                [LedgerStyle.IconOf(HitEffect.Pain)] = "EffectIcons.Pain",
                [LedgerStyle.IconOf(HitEffect.InternalBleeding)] = FilePrefix + "plate_internalbleeding.png",
                [LedgerStyle.IconOf(HitEffect.Winded)] = FilePrefix + "plate_winded.png",
                [LedgerStyle.IconOf(HitEffect.PartDestroyed)] = FilePrefix + "plate_partdestroyed.png",
                [LedgerStyle.IconOf(HitEffect.Paralysis)] = FilePrefix + "plate_paralyzed.png",
                [LedgerStyle.HeldIcon] = FilePrefix + "plate_held.png",
                [LedgerStyle.PiercedIcon] = FilePrefix + "plate_pierced.png",
                [LedgerStyle.OverflowOutIcon] = FilePrefix + "plate_overflowout.png",
                [LedgerStyle.OverflowInIcon] = FilePrefix + "plate_overflowin.png",
                [LedgerStyle.OrganIcon] = FilePrefix + "plate_organ.png",
                [LedgerStyle.BluntIcon] = FilePrefix + "plate_blunt_alt.png",
                [LedgerStyle.EnergyIcon] = FilePrefix + "plate_energy.png",
            };

        private const string FilePrefix = "file:";

        /// <summary>Where the mod's own tiles sit, beside the plugin.</summary>
        private const string IconFolder = "icons";

        /// <summary>Space between tiles in the atlas, px — the mip levels the tooltip's
        /// small size samples must not bleed one tile into the next.</summary>
        private const int AtlasPadding = 8;

        private const int AtlasMaxSize = 2048;

        private const string NamePrefix = "plate_";

        /// <summary>The sprite asset's own units: an icon is this many units tall, and as
        /// tall as the text's size.</summary>
        private const float PointSize = 100f;

        /// <summary>How much of an icon's height stands above the baseline.</summary>
        private const float AscentShare = 0.8f;

        /// <summary>First code point given to the icons; the private-use area, so no
        /// character of any text can ever be taken for one.</summary>
        private const uint FirstCodePoint = 0xE000;

        private static bool _built;
        private static TMP_SpriteAsset _asset;
        private static readonly HashSet<string> Available = new HashSet<string>();
        private static bool _dumped;

        /// <summary>The rich-text tag for an icon, or null when it is drawn as a glyph.</summary>
        public static string Tag(string icon)
        {
            Ensure();
            return icon != null && Available.Contains(icon)
                ? "<sprite name=\"" + NamePrefix + icon + "\">"
                : null;
        }

        /// <summary>
        /// Gives the game's tooltip label the icons. Its own sprite asset, if it had one,
        /// stays reachable as a fallback, so nothing the game writes there loses a sprite.
        /// </summary>
        public static void BindTooltip(TMP_Text label)
        {
            Ensure();
            if (label == null || _asset == null || label.spriteAsset == _asset)
            {
                return;
            }

            try
            {
                var previous = label.spriteAsset ?? TMP_Settings.defaultSpriteAsset;
                if (previous != null && previous != _asset &&
                    !_asset.fallbackSpriteAssets.Contains(previous))
                {
                    _asset.fallbackSpriteAssets.Add(previous);
                }

                label.spriteAsset = _asset;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"[PLATE] Ledger icons: binding the tooltip failed: {ex.Message}");
            }
        }

        private static void Ensure()
        {
            if (_built)
            {
                return;
            }

            _built = true;
            var log = new StringBuilder("[PLATE] Ledger icons:");
            try
            {
                var icons = EFTHardSettings.Instance != null ? EFTHardSettings.Instance.StaticIcons : null;
                if (icons == null)
                {
                    log.Append(" StaticIcons not loaded, glyphs only");
                    return;
                }

                var shader = Shader.Find("TextMeshPro/Sprite") ??
                             TMP_Settings.defaultSpriteAsset?.material?.shader;
                if (shader == null)
                {
                    log.Append(" no TextMeshPro sprite shader, glyphs only");
                    return;
                }

                // one asset per texture the sprites come from; the first is the label's,
                // the others its fallbacks
                var byTexture = new Dictionary<Texture, TMP_SpriteAsset>();
                var code = FirstCodePoint;

                TMP_SpriteAsset AssetFor(Texture texture)
                {
                    if (!byTexture.TryGetValue(texture, out var asset))
                    {
                        asset = NewAsset(texture, shader);
                        byTexture[texture] = asset;
                        if (_asset == null)
                        {
                            _asset = asset;
                        }
                        else
                        {
                            _asset.fallbackSpriteAssets.Add(asset);
                        }
                    }

                    return asset;
                }

                var files = new List<KeyValuePair<string, Texture2D>>();
                foreach (var source in Sources)
                {
                    if (source.Value.StartsWith(FilePrefix, StringComparison.Ordinal))
                    {
                        var tile = LoadTile(source.Value.Substring(FilePrefix.Length), log);
                        if (tile != null)
                        {
                            files.Add(new KeyValuePair<string, Texture2D>(source.Key, tile));
                        }
                        else
                        {
                            log.Append($" {source.Key}: no file {source.Value};");
                        }

                        continue;
                    }

                    var sprite = Resolve(icons, source.Value);
                    if (sprite == null || sprite.texture == null)
                    {
                        log.Append($" {source.Key}: no sprite at {source.Value};");
                        continue;
                    }

                    Rect rect;
                    try
                    {
                        rect = sprite.textureRect; // throws for a tightly packed sprite
                    }
                    catch (Exception ex)
                    {
                        log.Append($" {source.Key}: {sprite.name} has no rectangle ({ex.Message});");
                        continue;
                    }

                    AddSprite(AssetFor(sprite.texture), sprite, rect, NamePrefix + source.Key, code++);
                    Available.Add(source.Key);
                    log.Append($" {source.Key}={sprite.name}@{sprite.texture.name}" +
                               $"[{rect.x:0},{rect.y:0} {rect.width:0}x{rect.height:0}];");
                }

                // the mod's own tiles: one atlas, mipmapped — a 64 px tile is drawn at the
                // size of a letter
                if (files.Count > 0)
                {
                    var atlas = new Texture2D(1, 1, TextureFormat.RGBA32, true)
                    {
                        name = "PLATE ledger tiles",
                        filterMode = FilterMode.Trilinear,
                        wrapMode = TextureWrapMode.Clamp,
                    };
                    var tiles = new Texture2D[files.Count];
                    for (var i = 0; i < tiles.Length; i++)
                    {
                        tiles[i] = files[i].Value;
                    }

                    var uv = atlas.PackTextures(tiles, AtlasPadding, AtlasMaxSize, false);
                    var asset = AssetFor(atlas);
                    for (var i = 0; i < files.Count; i++)
                    {
                        var rect = new Rect(uv[i].x * atlas.width, uv[i].y * atlas.height,
                            uv[i].width * atlas.width, uv[i].height * atlas.height);
                        AddSprite(asset, null, rect, NamePrefix + files[i].Key, code++);
                        Available.Add(files[i].Key);
                        UnityEngine.Object.Destroy(tiles[i]);
                    }

                    log.Append($" {files.Count} tile(s) packed {atlas.width}x{atlas.height};");
                }

                foreach (var asset in byTexture.Values)
                {
                    asset.UpdateLookupTables();
                }

                log.Append($" {Available.Count}/{Sources.Count} from {byTexture.Count} texture(s)");
            }
            catch (Exception ex)
            {
                Available.Clear();
                _asset = null;
                log.Append($" build failed, glyphs only: {ex}");
            }
            finally
            {
                Plugin.Log.LogInfo(log.ToString());
                if (LedgerDiagnostics.On)
                {
                    LedgerDiagnostics.Log(log.ToString());
                }
            }
        }

        private static TMP_SpriteAsset NewAsset(Texture texture, Shader shader)
        {
            var asset = ScriptableObject.CreateInstance<TMP_SpriteAsset>();
            asset.name = "PLATE ledger icons " + texture.name;
            asset.hashCode = TMP_TextUtilities.GetSimpleHashCode(asset.name);
            asset.spriteSheet = texture;
            asset.material = new Material(shader) { mainTexture = texture };
            asset.materialHashCode = TMP_TextUtilities.GetSimpleHashCode(asset.material.name);
            asset.fallbackSpriteAssets = new List<TMP_SpriteAsset>();

            // a blank version makes the asset "upgrade" itself from the legacy sprite list
            // on first use, wiping the tables; the face info sets the icons' size
            AccessTools.Field(typeof(TMP_SpriteAsset), "m_Version").SetValue(asset, "1.1.0");
            AccessTools.Field(typeof(TMP_SpriteAsset), "m_FaceInfo").SetValue(asset, new FaceInfo
            {
                pointSize = (int)PointSize,
                scale = 1f,
                lineHeight = PointSize,
                ascentLine = PointSize * AscentShare,
                descentLine = -PointSize * (1f - AscentShare),
                baseline = 0f,
            });
            return asset;
        }

        /// <summary>One of the mod's own tiles from the icons/ folder beside the plugin;
        /// null when the file is missing or is not an image.</summary>
        internal static Texture2D LoadTile(string file, StringBuilder log)
        {
            try
            {
                var dir = Path.GetDirectoryName(typeof(LedgerIcons).Assembly.Location);
                var path = Path.Combine(Path.Combine(dir ?? "", IconFolder), file);
                if (!File.Exists(path))
                {
                    return null;
                }

                var tile = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = file };
                if (tile.LoadImage(File.ReadAllBytes(path)))
                {
                    return tile;
                }

                UnityEngine.Object.Destroy(tile);
                log.Append($" {file} is not an image;");
            }
            catch (Exception ex)
            {
                log.Append($" {file}: {ex.Message};");
            }

            return null;
        }

        private static void AddSprite(TMP_SpriteAsset asset, Sprite sprite, Rect rect, string name,
            uint code)
        {
            // every icon fits a one-em square, centred, and advances the same: the
            // formatter lays columns by IconEm and must not have to know a sprite's shape
            var aspect = rect.height > 0f ? rect.width / rect.height : 1f;
            var width = aspect >= 1f ? PointSize : PointSize * aspect;
            var height = aspect >= 1f ? PointSize / aspect : PointSize;
            var index = (uint)asset.spriteGlyphTable.Count;
            var glyph = new TMP_SpriteGlyph(index,
                new GlyphMetrics(width, height, (PointSize - width) / 2f,
                    PointSize * AscentShare - (PointSize - height) / 2f, PointSize * LedgerStyle.IconEm),
                new GlyphRect((int)rect.x, (int)rect.y, (int)rect.width, (int)rect.height),
                1f, 0, sprite);
            asset.spriteGlyphTable.Add(glyph);
            asset.spriteCharacterTable.Add(new TMP_SpriteCharacter(code, asset, glyph) { name = name });
        }

        /// <summary>"EffectIcons.Fracture", "DamageResultSprites.Lethal", "YesCheck": a
        /// field of StaticIcons, then a field of it or a key of the dictionary it is.</summary>
        internal static Sprite Resolve(object icons, string path)
        {
            object at = icons;
            foreach (var step in path.Split('.'))
            {
                if (at == null)
                {
                    return null;
                }

                if (at is IDictionary dict)
                {
                    object found = null;
                    foreach (DictionaryEntry entry in dict)
                    {
                        if (entry.Key?.ToString() == step)
                        {
                            found = entry.Value;
                            break;
                        }
                    }

                    at = found;
                    continue;
                }

                var field = AccessTools.Field(at.GetType(), step);
                at = field?.GetValue(at);
            }

            return at as Sprite;
        }

        // ------------------------------------------------------------------ diagnostics

        /// <summary>
        /// Every sprite StaticIcons holds — the effect set, each enum-keyed dictionary, the
        /// loose ones — as PNG under ledger-diag/sprites/, named by the path
        /// <see cref="Sources"/> takes, with an index of textures and rectangles. Once a
        /// session, with the diagnostics on. The textures are not readable, so each is
        /// copied through a render target first.
        /// </summary>
        public static void DumpOnce()
        {
            if (_dumped || !LedgerDiagnostics.On)
            {
                return;
            }

            StaticIcons icons;
            try
            {
                // the game's UI is up: its settings and icons are loaded by then
                if (ItemUiContext.Instance == null)
                {
                    return;
                }

                icons = EFTHardSettings.Instance != null ? EFTHardSettings.Instance.StaticIcons : null;
            }
            catch
            {
                icons = null;
            }

            if (icons == null)
            {
                return; // not loaded yet: try again next frame
            }

            _dumped = true;
            var sprites = new List<KeyValuePair<string, Sprite>>();
            try
            {
                Collect(icons, sprites);
                var dir = LedgerDiagnostics.Folder("sprites");
                var index = new StringBuilder();
                var copies = new Dictionary<Texture, Texture2D>();
                foreach (var pair in sprites)
                {
                    index.Append(pair.Key).Append('\t');
                    try
                    {
                        var s = pair.Value;
                        var rect = s.textureRect;
                        index.Append(s.name).Append('\t').Append(s.texture.name).Append(' ')
                            .Append(s.texture.width).Append('x').Append(s.texture.height).Append('\t')
                            .Append($"{rect.x:0},{rect.y:0} {rect.width:0}x{rect.height:0}").Append('\t')
                            .Append(s.packed ? "packed " + s.packingMode : "unpacked");
                        if (!copies.TryGetValue(s.texture, out var copy))
                        {
                            copy = Readable(s.texture);
                            copies[s.texture] = copy;
                        }

                        var w = Mathf.Max(1, (int)rect.width);
                        var h = Mathf.Max(1, (int)rect.height);
                        var png = new Texture2D(w, h, TextureFormat.RGBA32, false);
                        png.SetPixels(copy.GetPixels((int)rect.x, (int)rect.y, w, h));
                        png.Apply();
                        File.WriteAllBytes(Path.Combine(dir, pair.Key + ".png"), png.EncodeToPNG());
                        UnityEngine.Object.Destroy(png);
                    }
                    catch (Exception ex)
                    {
                        index.Append("\tFAILED ").Append(ex.Message);
                    }

                    index.AppendLine();
                }

                foreach (var copy in copies.Values)
                {
                    UnityEngine.Object.Destroy(copy);
                }

                File.WriteAllText(Path.Combine(dir, "sprites.txt"), index.ToString());
                LedgerDiagnostics.Log($"sprites: {sprites.Count} written to {dir}");
            }
            catch (Exception ex)
            {
                LedgerDiagnostics.Log($"sprites: dump failed after {sprites.Count}: {ex}");
            }
        }

        private static void Collect(object icons, List<KeyValuePair<string, Sprite>> into)
        {
            foreach (var field in icons.GetType().GetFields(BindingFlags.Instance |
                                                             BindingFlags.Public | BindingFlags.NonPublic))
            {
                var value = field.GetValue(icons);
                if (value is Sprite sprite)
                {
                    into.Add(new KeyValuePair<string, Sprite>(field.Name, sprite));
                }
                else if (value is IDictionary dict)
                {
                    foreach (DictionaryEntry entry in dict)
                    {
                        if (entry.Value is Sprite s)
                        {
                            into.Add(new KeyValuePair<string, Sprite>(field.Name + "." + entry.Key, s));
                        }
                    }
                }
                else if (value != null && value.GetType().DeclaringType == icons.GetType())
                {
                    // the effect set: a class of named sprite fields
                    foreach (var inner in value.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public))
                    {
                        if (inner.GetValue(value) is Sprite s)
                        {
                            into.Add(new KeyValuePair<string, Sprite>(field.Name + "." + inner.Name, s));
                        }
                    }
                }
            }
        }

        private static Texture2D Readable(Texture texture)
        {
            var rt = RenderTexture.GetTemporary(texture.width, texture.height, 0,
                RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var previous = RenderTexture.active;
            try
            {
                Graphics.Blit(texture, rt);
                RenderTexture.active = rt;
                var copy = new Texture2D(texture.width, texture.height, TextureFormat.RGBA32, false);
                copy.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0);
                copy.Apply();
                return copy;
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(rt);
            }
        }
    }
}
