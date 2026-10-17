using System;
using System.Collections.Generic;
using EFT.UI.Health;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace PLATE.Client.Blood
{
    /// <summary>
    /// The game's own pictures for the two blood resources: the Health tab's blood-pressure
    /// gauge, and the hydration drop re-coloured to blood.
    ///
    /// The pressure slot of the parameters panel does not wire its picture to
    /// <see cref="HealthParameterPanel._icon"/> — the field is empty and the gauge is a plain
    /// child image — so the sprite is read off the slot's children.
    ///
    /// The drop is a coloured sprite, not a white one: a UI tint multiplies it, and blue
    /// multiplied by red is near black. It is redrawn instead with every pixel's hue set to
    /// the configured one, keeping its own saturation, value and alpha.
    /// </summary>
    internal static class GameIcons
    {
        /// <summary>The gauge once any panel has given it up — the HUD reads it from here
        /// before it searches the loaded objects itself.</summary>
        public static Sprite Pressure { get; private set; }

        private static bool _loggedSlot;

        /// <summary>The gauge of a parameters panel's pressure slot; null when it has none.</summary>
        public static Sprite PressureOf(HealthParameterPanel slot)
        {
            var found = IconOf(slot);
            if (!_loggedSlot && slot != null)
            {
                _loggedSlot = true;
                Plugin.Verbose("[PLATE] Pressure slot images: " + Describe(slot) +
                                   "; gauge = " + (found != null ? found.name + " (" + found.sprite.name + ")" : "none"));
            }

            if (found != null)
            {
                Pressure = found.sprite;
            }

            return found != null ? found.sprite : null;
        }

        /// <summary>
        /// The picture of a parameter readout. The game's prefabs leave
        /// <see cref="HealthParameterPanel._icon"/> empty on the pressure slot and on the
        /// hydration row alike — the picture is a child image called "Icon" — so the field is
        /// only the first place looked: then a child called an icon, then any picture, never
        /// a glow, a buff arrow or what the mod hung on the panel. Null when there is none.
        /// </summary>
        public static Image IconOf(HealthParameterPanel panel)
        {
            if (panel == null)
            {
                return null;
            }

            if (panel._icon != null && panel._icon.sprite != null)
            {
                return panel._icon;
            }

            var buffable = panel as BuffableHealthParameterPanel;
            Image named = null;
            Image any = null;
            foreach (var image in panel.GetComponentsInChildren<Image>(true))
            {
                if (image == null || image.sprite == null || image == panel._glow ||
                    image == panel._statusOkGlow ||
                    (buffable != null && (image == buffable._upBuffArrow || image == buffable._downBuffArrow)) ||
                    OwnedByMod(image.transform, panel.transform))
                {
                    continue;
                }

                if (any == null)
                {
                    any = image;
                }

                if (named == null && image.name.IndexOf("icon", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    named = image;
                }
            }

            return named != null ? named : any;
        }

        private static bool OwnedByMod(Transform t, Transform root)
        {
            for (; t != null && t != root; t = t.parent)
            {
                if (t.name.StartsWith("PLATE_", StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static string Describe(HealthParameterPanel slot)
        {
            var parts = new List<string>();
            foreach (var image in slot.GetComponentsInChildren<Image>(true))
            {
                parts.Add(image.name + "=" + (image.sprite != null ? image.sprite.name : "null"));
            }

            return parts.Count > 0 ? string.Join(", ", parts.ToArray()) : "none";
        }

        private static readonly Dictionary<int, KeyValuePair<float, Sprite>> Recoloured =
            new Dictionary<int, KeyValuePair<float, Sprite>>();

        /// <summary>
        /// The sprite with every pixel's hue set to <paramref name="hue"/> (0..1). Kept per
        /// source sprite until the hue moves. The source texture is an unreadable atlas, so
        /// the GPU copies it into a readable one first. Null when that copy cannot be made —
        /// the caller then keeps the original.
        /// </summary>
        public static Sprite Recolour(Sprite source, float hue)
        {
            if (source == null)
            {
                return null;
            }

            var key = source.GetInstanceID();
            if (Recoloured.TryGetValue(key, out var cached) && Mathf.Approximately(cached.Key, hue) &&
                cached.Value != null)
            {
                return cached.Value;
            }

            Rect rect;
            try
            {
                rect = source.textureRect; // throws for a tightly packed atlas sprite
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[PLATE] Drop recolour: {source.name} has no texture rect: {ex.Message}");
                return null;
            }

            var texture = source.texture;
            var width = Mathf.RoundToInt(rect.width);
            var height = Mathf.RoundToInt(rect.height);
            if (texture == null || width <= 0 || height <= 0)
            {
                return null;
            }

            var rt = RenderTexture.GetTemporary(texture.width, texture.height, 0,
                RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
            var previous = RenderTexture.active;
            Texture2D copy;
            try
            {
                Graphics.Blit(texture, rt);
                RenderTexture.active = rt;
                copy = new Texture2D(width, height, TextureFormat.RGBA32, false)
                {
                    filterMode = texture.filterMode,
                    wrapMode = TextureWrapMode.Clamp,
                };
                copy.ReadPixels(new Rect(rect.x, rect.y, width, height), 0, 0, false);
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(rt);
            }

            var pixels = copy.GetPixels();
            for (var i = 0; i < pixels.Length; i++)
            {
                var c = pixels[i];
                Color.RGBToHSV(c, out _, out var s, out var v);
                var shifted = Color.HSVToRGB(hue, s, v);
                shifted.a = c.a;
                pixels[i] = shifted;
            }

            copy.SetPixels(pixels);
            copy.Apply(false, true);

            var pivot = new Vector2(source.pivot.x / source.rect.width, source.pivot.y / source.rect.height);
            var sprite = Sprite.Create(copy, new Rect(0f, 0f, width, height), pivot,
                source.pixelsPerUnit, 0, SpriteMeshType.FullRect, source.border);
            sprite.name = source.name + "_PLATE_hue";

            if (cached.Value != null)
            {
                Object.Destroy(cached.Value.texture);
                Object.Destroy(cached.Value);
            }

            Recoloured[key] = new KeyValuePair<float, Sprite>(hue, sprite);
            return sprite;
        }
    }
}
