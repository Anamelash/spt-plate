using System;
using Comfort.Common;
using EFT;
using EFT.HealthSystem;
using EFT.UI.Health;
using HarmonyLib;
using PLATE.Client.Blood;
using UnityEngine;
using UnityEngine.UI;

namespace PLATE.Client.Patches
{
    /// <summary>
    /// The two blood resources on the Health tab, as the game shows its own: each is a
    /// copy of the vanilla hydration readout — icon, value, a smaller "/max" beside it and,
    /// for the volume, the rate arrow the game uses for a hydration that is changing.
    ///
    /// The pressure, in percent of the resting one, sits in the vanilla _bloodPressure
    /// slot (unused in 0.16.9 — its prefab is a bare "0/0" readout, so the copy is laid
    /// over it and the slot's own graphics are hidden), under the slot's own gauge; the
    /// volume is one row below it, in litres ("5.99/5.99", three digits as the hydration
    /// field prints), under the hydration drop re-coloured to blood. In raid the values come from PlateBloodManager, out of
    /// raid from the profile (/plate/blood-get), on a dead body from its snapshot — and
    /// they are re-read once a second while the tab is open.
    /// </summary>
    internal static class HealthTabPatch
    {
        private static readonly AccessTools.FieldRef<HealthParameterPanel, Color> DefaultColorRef =
            AccessTools.FieldRefAccess<HealthParameterPanel, Color>("_defaultColor");

        private const string PressureRowName = "PLATE_PressureRow";
        private const string VolumeRowName = "PLATE_VolumeRow";

        public static void Apply(Harmony harmony)
        {
            if (PatchTargets.HealthPanel_Show == null)
            {
                Plugin.Log.LogError("[PLATE] HealthTab: Show target not resolved, blood bar skipped");
                return;
            }

            try
            {
                harmony.Patch(PatchTargets.HealthPanel_Show,
                    postfix: new HarmonyMethod(typeof(HealthTabPatch), nameof(ShowPostfix)));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"[PLATE] HealthTab: patch failed: {ex.Message}");
            }
        }

        private static HealthParametersPanel _lastPanel;

        /// <summary>Live update (e.g. a blood bag was used in the stash without reopening
        /// the tab). Safe if the panel has already been destroyed.</summary>
        public static void Refresh()
        {
            if (_lastPanel != null) // Unity null check: a destroyed panel is filtered out
            {
                Bind(_lastPanel, Own);
            }
        }

        /// <summary>
        /// Whose widget this is decides whose blood goes in it. The corpse health tab shows
        /// a dead bot's health in a copy of this same widget, and reading the main player
        /// unconditionally put the player's own blood under the bot's silhouette.
        /// </summary>
        private static void ShowPostfix(HealthParametersPanel __instance,
            IBaseHealthController baseHealthController)
        {
            // a dead body on the after-raid kill list: its blood as it was at death, never
            // the player's (checked first — out of raid the branch below reads as "own")
            var card = Overlay.Aftermath.ByController(baseHealthController);
            if (card != null)
            {
                Bind(__instance, () => card.Blood == null
                    ? (Reading?)null
                    : new Reading(card.Blood.Cur, card.Blood.Max, card.Blood.Pressure, 0f));
                return;
            }

            var owner = (baseHealthController as ActiveHealthController)?.Player;
            var main = Singleton<GameWorld>.Instance?.MainPlayer;
            if (owner == null || main == null || owner.ProfileId == main.ProfileId)
            {
                // the player's own (or the stash's, out of raid): the panel a transfusion
                // has to be able to refresh
                _lastPanel = __instance;
                Bind(__instance, Own);
                return;
            }

            // someone else's — never remembered as _lastPanel, or a transfusion would
            // refresh the bot's rows with the player's blood. No state = never tracked (a
            // body placed by the map, not killed in this raid): empty rows, not made-up ones
            var id = owner.ProfileId;
            Bind(__instance, () =>
            {
                var s = PlateBloodManager.Get(id);
                return s == null
                    ? (Reading?)null
                    : new Reading(s.Cur, s.Max, s.Pressure, s.Dead ? 0f : s.DrainMlSec);
            });
        }

        /// <summary>What the two rows show.</summary>
        internal readonly struct Reading
        {
            public readonly float Cur;
            public readonly float Max;

            /// <summary>Mean pressure over the resting one; null — out of a raid, derived.</summary>
            public readonly float? Pressure;

            public readonly float DrainMlSec;

            public Reading(float cur, float max, float? pressure, float drainMlSec)
            {
                Cur = cur;
                Max = max;
                Pressure = pressure;
                DrainMlSec = drainMlSec;
            }
        }

        /// <summary>The player's own blood: live in a raid, the profile's out of it.</summary>
        private static Reading? Own()
        {
            var gw = Singleton<GameWorld>.Instance;
            if (gw?.MainPlayer != null)
            {
                var s = PlateBloodManager.Get(gw.MainPlayer.ProfileId);
                return s != null
                    ? new Reading(s.Cur, s.Max, s.Pressure, s.DrainMlSec)
                    : new Reading(PlateClientConfig.BloodVolumeMl, PlateClientConfig.BloodVolumeMl,
                        null, 0f);
            }

            // out of raid — from the profile (with out-of-raid regeneration on the server)
            var saved = BloodSync.GetCached();
            return new Reading((float)(saved?.Cur ?? PlateClientConfig.BloodVolumeMl),
                (float)(saved?.Max ?? PlateClientConfig.BloodVolumeMl), null, 0f);
        }

        /// <summary>Builds the rows once per panel, gives them their source, shows them now.</summary>
        private static void Bind(HealthParametersPanel parameters, Func<Reading?> source)
        {
            if (!PlateClientConfig.BloodEnabled.Value)
            {
                return;
            }

            try
            {
                var rows = BloodRows.Ensure(parameters);
                if (rows == null)
                {
                    return;
                }

                rows.Source = source;
                rows.Render();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"[PLATE] HealthTab blood rows: {ex}");
            }
        }

        /// <summary>
        /// The two rows of one parameters panel and their once-a-second refresh. Lives on
        /// the pressure row, so it goes with the panel it was built on.
        /// </summary>
        internal sealed class BloodRows : MonoBehaviour
        {
            /// <summary>How often an open tab re-reads the blood, s — the game's own
            /// readouts tick at this rate (HealthParametersPanel.UPDATE_INTERVAL).</summary>
            private const float RefreshSec = 1f;

            public Func<Reading?> Source;
            private HealthParameterPanel _slot;
            private BuffableHealthParameterPanel _pressure;
            private BuffableHealthParameterPanel _volume;
            private Image _drop;
            private Sprite _dropSource;
            private float _dropHue = float.NaN;
            private static float _loggedDropHue = float.NaN;
            private Layout _pressureLayout;
            private Layout _volumeLayout;
            private float _next;

            /// <summary>
            /// Where the copy's value, "/max" and rate sit as the prefab built them. The
            /// hydration value field is three digits wide and the volume has four, so the
            /// value is widened to what it prints and the two beside it move along.
            /// </summary>
            private struct Layout
            {
                public RectTransform Current;
                public RectTransform Max;
                public RectTransform Buff;
                public float Width;
                public float MaxX;
                public float BuffX;

                public static Layout Of(BuffableHealthParameterPanel p) => new Layout
                {
                    Current = p._currentValue != null ? p._currentValue.rectTransform : null,
                    Max = p._maxValue != null ? p._maxValue.rectTransform : null,
                    Buff = p._buffValue != null ? p._buffValue.rectTransform : null,
                    Width = p._currentValue != null ? p._currentValue.rectTransform.sizeDelta.x : 0f,
                    MaxX = p._maxValue != null ? p._maxValue.rectTransform.anchoredPosition.x : 0f,
                    BuffX = p._buffValue != null ? p._buffValue.rectTransform.anchoredPosition.x : 0f,
                };

                public void Widen(BuffableHealthParameterPanel p)
                {
                    if (Current == null)
                    {
                        return;
                    }

                    var need = Mathf.Max(Width, p._currentValue.preferredWidth);
                    var shift = need - Width;
                    Current.sizeDelta = new Vector2(need, Current.sizeDelta.y);
                    if (Max != null)
                    {
                        Max.anchoredPosition = new Vector2(MaxX + shift, Max.anchoredPosition.y);
                    }

                    if (Buff != null)
                    {
                        Buff.anchoredPosition = new Vector2(BuffX + shift, Buff.anchoredPosition.y);
                    }
                }
            }

            private static bool _logged;

            /// <summary>The rows of this panel, built from its hydration readout on first use.</summary>
            public static BloodRows Ensure(HealthParametersPanel parameters)
            {
                var slot = parameters._bloodPressure;
                var hydration = parameters._hydration;
                if (slot == null || hydration == null)
                {
                    return null;
                }

                var existing = slot.transform.Find(PressureRowName);
                if (existing != null)
                {
                    return existing.GetComponent<BloodRows>();
                }

                var slotDefault = DefaultColorRef(slot);

                // the pressure: a hydration readout laid over the slot, with the slot's icon
                var pressure = Copy(hydration, slot.transform, PressureRowName);
                var pressureRect = (RectTransform)pressure.transform;
                pressureRect.anchorMin = Vector2.zero;
                pressureRect.anchorMax = Vector2.one;
                pressureRect.offsetMin = Vector2.zero;
                pressureRect.offsetMax = Vector2.zero;
                DefaultColorRef(pressure) = slotDefault;
                // the slot's gauge, read before its graphics are hidden; with none found the
                // copy shows no icon rather than the hydration drop it was copied with
                var gauge = GameIcons.PressureOf(slot);
                var pressureIcon = GameIcons.IconOf(pressure);
                if (pressureIcon != null)
                {
                    pressureIcon.sprite = gauge;
                    pressureIcon.preserveAspect = true;
                    pressureIcon.enabled = gauge != null;
                }

                // the slot's own graphics are the bare "0/0" readout — hidden, but not the
                // things the mod hung on the slot (the ledger's blood tooltip)
                foreach (Transform child in slot.transform)
                {
                    if (!child.name.StartsWith("PLATE_", StringComparison.Ordinal))
                    {
                        child.gameObject.SetActive(false);
                    }
                }

                // the volume: one row below, at the pitch the game spaces its own rows by
                var volume = Copy(hydration, slot.transform.parent, VolumeRowName);
                var slotRect = (RectTransform)slot.transform;
                var volumeRect = (RectTransform)volume.transform;
                volumeRect.anchorMin = slotRect.anchorMin;
                volumeRect.anchorMax = slotRect.anchorMax;
                volumeRect.pivot = slotRect.pivot;
                volumeRect.sizeDelta = slotRect.sizeDelta;
                var pitch = parameters._temperature != null
                    ? ((RectTransform)parameters._temperature.transform).anchoredPosition.y -
                      slotRect.anchoredPosition.y
                    : slotRect.rect.height;
                volumeRect.anchoredPosition = slotRect.anchoredPosition - new Vector2(0f, pitch);
                DefaultColorRef(volume) = slotDefault;

                // the drop is redrawn in the blood hue and keeps it whatever the value does:
                // the game colours an icon with its value, so the copy is told it has none
                var drop = GameIcons.IconOf(volume);
                volume._icon = null;

                var rows = pressure.gameObject.AddComponent<BloodRows>();
                rows._slot = slot;
                rows._pressure = pressure;
                rows._volume = volume;
                rows._drop = drop;
                rows._dropSource = drop != null ? drop.sprite : null;
                rows._pressureLayout = Layout.Of(pressure);
                rows._volumeLayout = Layout.Of(volume);

                if (!_logged)
                {
                    _logged = true;
                    Plugin.Verbose($"[PLATE] Health tab: blood rows from {hydration.name}; " +
                                       $"pressure over {slot.name} {slotRect.anchoredPosition}, " +
                                       $"volume at {volumeRect.anchoredPosition} (row pitch {pitch:0.#}); " +
                                       $"pressure icon {(pressureIcon != null ? pressureIcon.name : "none")} = " +
                                       $"{(gauge != null ? gauge.name : "none")}, " +
                                       $"drop {(drop != null && drop.sprite != null ? drop.sprite.name : "none")}");
                }

                return rows;
            }

            /// <summary>A copy of the hydration readout: no glow (it lights up elsewhere on
            /// this prefab), no buff showing, nothing that takes the pointer from the ledger's
            /// tooltip surface.</summary>
            private static BuffableHealthParameterPanel Copy(BuffableHealthParameterPanel source,
                Transform parent, string name)
            {
                var go = Instantiate(source.gameObject, parent, false);
                go.name = name;
                go.SetActive(true);
                var copy = go.GetComponent<BuffableHealthParameterPanel>();
                if (copy._glow != null)
                {
                    copy._glow.gameObject.SetActive(false);
                    copy._glow = null;
                }

                if (copy._statusOkGlow != null)
                {
                    copy._statusOkGlow.gameObject.SetActive(false);
                    copy._statusOkGlow = null;
                }

                copy.SetBuffValue(0f, false);
                foreach (var graphic in go.GetComponentsInChildren<Graphic>(true))
                {
                    graphic.raycastTarget = false;
                }

                return copy;
            }

            private void Update()
            {
                if (Time.unscaledTime < _next)
                {
                    return;
                }

                _next = Time.unscaledTime + RefreshSec;
                Render();
            }

            public void Render()
            {
                var reading = Source?.Invoke();
                var show = reading.HasValue && reading.Value.Max > 0f;
                _pressure.gameObject.SetActive(show);
                _volume.gameObject.SetActive(show);
                _slot.gameObject.SetActive(true);
                if (!show)
                {
                    return;
                }

                var r = reading.Value;

                // out of a raid nothing ticks: the body has rested at its volume, and its
                // pressure is the one the reflex settles at
                var tuning = PlateBloodManager.CirculationTuning();
                var share = Mathf.Clamp01(r.Cur / r.Max);
                var p = r.Pressure ?? Circulation.Steady(share, tuning).Pressure;

                // percent of the resting pressure, a warning under the shock line
                _pressure.SetParameterValue(
                    new ValueStruct { Current = p * 100f, Maximum = 100f },
                    PlateBloodManager.ShockLineShare() * 100f, 0, false, true);
                _pressureLayout.Widen(_pressure);

                // the volume in litres, a warning from the tier the HUD warns at. The game
                // prints a whole number and "/max" without decimals, so both are written over
                // in "d.dd" — and it compares the whole part with the threshold, so the
                // warning is decided here. The bleed as the game shows a falling hydration —
                // a red arrow and the rate, in ml/s
                const float l = BloodReadout.MlPerLiter;
                _volume.SetParameterValue(new ValueStruct { Current = r.Cur / l, Maximum = r.Max / l },
                    -1f, 0, false, true);
                _volume.SetWarningColor(r.Cur <= r.Max * PlateClientConfig.ThresholdTier2.Value, false);
                if (_volume._currentValue != null)
                {
                    _volume._currentValue.SetMonospaceText(BloodReadout.Liters(r.Cur));
                }

                if (_volume._maxValue != null)
                {
                    _volume._maxValue.SetMonospaceText("/" + BloodReadout.Liters(r.Max));
                }

                _volumeLayout.Widen(_volume);
                var bleeding = r.DrainMlSec >= BloodReadout.RateEpsilon;
                _volume.SetBuffValue(bleeding ? -r.DrainMlSec : 0f, bleeding);
                PaintDrop();
            }

            /// <summary>The drop in the configured blood hue, redrawn when the hue moves.</summary>
            private void PaintDrop()
            {
                var hue = PlateClientConfig.HudIconHue.Value;
                if (_drop == null || _dropSource == null || Mathf.Approximately(hue, _dropHue))
                {
                    return;
                }

                _dropHue = hue;
                var recoloured = GameIcons.Recolour(_dropSource, hue);
                if (recoloured != null)
                {
                    _drop.sprite = recoloured;
                    _drop.color = Color.white;
                }
                else
                {
                    // no readable copy: a tint is the best there is
                    _drop.sprite = _dropSource;
                    _drop.color = BloodHudView.DropColor(false);
                }

                if (!Mathf.Approximately(hue, _loggedDropHue))
                {
                    _loggedDropHue = hue;
                    Plugin.Verbose($"[PLATE] Health tab drop: {_dropSource.name} " +
                                       (recoloured != null ? $"re-coloured to hue {hue:0.##}" : "tinted (no readable copy)"));
                }
            }
        }
    }
}
