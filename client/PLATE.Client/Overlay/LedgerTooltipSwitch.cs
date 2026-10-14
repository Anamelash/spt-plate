using System;
using EFT.UI;
using EFT.UI.Health;
using UnityEngine;
using UnityEngine.EventSystems;

namespace PLATE.Client.Overlay
{
    /// <summary>
    /// Both depths of one hit icon's tooltip, and Shift between them. The icon shows
    /// whatever its own text field holds when the pointer enters it; this keeps that field
    /// on the view the player wants — `Ledger details`, inverted while Shift is held — and,
    /// while the tooltip is open, swaps the text in place the moment Shift changes.
    ///
    /// Lives on the icon, which the game reuses from one panel to the next: every Show
    /// re-arms it with that icon's texts, and an icon the ledger has nothing for is
    /// disarmed so it cannot write an earlier body's lines over the game's own.
    /// </summary>
    internal sealed class LedgerTooltipSwitch : MonoBehaviour
    {
        private string _basic;
        private string _extended;
        private Action<string> _store;
        private HoverTrigger _trigger;
        private bool _hovered;
        private bool? _showing;

        public static void Attach(DamageIcon icon, string basic, string extended,
            Action<string> store)
        {
            if (icon == null || store == null)
            {
                return;
            }

            var sw = icon.GetComponent<LedgerTooltipSwitch>();
            if (sw == null)
            {
                sw = icon.gameObject.AddComponent<LedgerTooltipSwitch>();
            }

            sw._basic = basic;
            sw._extended = extended ?? basic;
            sw._store = store;
            sw._showing = null;
            sw.Subscribe();
            sw.Apply(true);
        }

        /// <summary>The ledger has nothing for this icon now: the game's text stays.</summary>
        public static void Detach(DamageIcon icon)
        {
            var sw = icon != null ? icon.GetComponent<LedgerTooltipSwitch>() : null;
            if (sw != null)
            {
                sw._basic = null;
                sw._extended = null;
                sw._store = null;
                sw._showing = null;
            }
        }

        /// <summary>A string any font sets at some width — a label that measures it as
        /// nothing has not got a font to measure with yet.</summary>
        private const string MeasureProbe = "0";

        /// <summary>
        /// Text measured in em by the game's tooltip label: the font and size every ledger
        /// tooltip is drawn in, with the fallbacks its glyphs come from. Null when there is
        /// no label or it measures nothing yet — the formatter then estimates from length.
        /// </summary>
        internal static Func<string, float> Measure()
        {
            try
            {
                var context = ItemUiContext.Instance;
                var label = context != null && context.Tooltip != null ? context.Tooltip._label : null;
                if (label == null || !(label.fontSize > 0f) ||
                    !(label.GetPreferredValues(MeasureProbe).x > 0f))
                {
                    return null;
                }

                var size = label.fontSize;
                return text => string.IsNullOrEmpty(text)
                    ? 0f
                    : label.GetPreferredValues(text).x / size;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"[PLATE] Ledger tooltip measure: {ex.Message}");
                return null;
            }
        }

        private static bool WantDetails =>
            PlateClientConfig.LedgerDetails.Value ^
            (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift));

        private bool Armed => _store != null && _basic != null &&
                              PlateClientConfig.CorpseHealthTab.Value;

        private void Subscribe()
        {
            if (_trigger != null)
            {
                return;
            }

            // the icon adds its trigger in its own Awake and subscribes first, so on enter
            // its handler shows the field and this one corrects it if Shift says otherwise
            _trigger = GetComponent<HoverTrigger>();
            if (_trigger == null)
            {
                return;
            }

            _trigger.OnHoverStart += OnEnter;
            _trigger.OnHoverEnd += OnExit;
        }

        private void OnEnter(PointerEventData _)
        {
            _hovered = true;
            Apply(true);
        }

        private void OnExit(PointerEventData _)
        {
            _hovered = false;
        }

        private void Update()
        {
            if (_hovered)
            {
                Apply(false);
            }
        }

        private void Apply(bool force)
        {
            if (!Armed)
            {
                return;
            }

            try
            {
                var want = WantDetails;
                if (!force && _showing == want)
                {
                    return;
                }

                var text = want ? _extended : _basic;
                _store(text);
                _showing = want;
                if (_hovered)
                {
                    var tooltip = ItemUiContext.Instance != null ? ItemUiContext.Instance.Tooltip : null;
                    if (tooltip != null)
                    {
                        tooltip.SetText(text);
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"[PLATE] Ledger tooltip switch: {ex.Message}");
                _store = null;
            }
        }

        private void OnDestroy()
        {
            if (_trigger != null)
            {
                _trigger.OnHoverStart -= OnEnter;
                _trigger.OnHoverEnd -= OnExit;
            }
        }
    }
}
