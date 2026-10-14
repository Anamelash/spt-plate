using System;
using System.Collections.Generic;
using EFT;
using EFT.UI;
using EFT.UI.Health;
using PLATE.Client.Blood;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace PLATE.Client.Overlay
{
    /// <summary>
    /// What the ledger adds to a health widget — the player's own Health tab and the corpse
    /// tab's copy alike — without drawing anything over it: a DETAILS checkbox in the
    /// widget's top-left corner (which view the hit tooltips open in), and tooltips on two
    /// of the widget's own readouts — the blood-pressure gauge (where the blood went, per
    /// body part) and the overall health (the hit totals and what killed). The readouts
    /// are the game's; a transparent surface on each catches the pointer.
    ///
    /// Everything here creates itself and looks nothing up beyond the widget it is handed
    /// — the rule the blood HUD was built under after a version that borrowed a menu
    /// widget and silently never appeared.
    /// </summary>
    internal static class LedgerWidgetExtras
    {
        private const string BloodTipName = "PLATE_BloodTip";
        private const string HealthTipName = "PLATE_HealthTip";

        /// <summary>
        /// Puts the extras on <paramref name="panel"/> for <paramref name="owner"/>, or takes
        /// them away when there is nobody (a menu screen, the ledger switched off). Called on
        /// every Show of the widget, so the same objects are reused.
        /// </summary>
        public static void Attach(InventoryScreenHealthPanel panel, Player owner)
        {
            if (panel == null)
            {
                return;
            }

            var on = owner?.ProfileId != null && PlateClientConfig.CorpseHealthTab.Value;
            LedgerDetailsCheckbox.Ensure(panel, on, owner);

            var parameters = panel._parametersPanel;
            if (parameters == null)
            {
                return;
            }

            LedgerHoverTip.Ensure(parameters._bloodPressure, BloodTipName,
                on && PlateClientConfig.BloodEnabled.Value, () => BloodText(owner));
            var id = owner?.ProfileId;
            LedgerHoverTip.Ensure(parameters._overallHealth, HealthTipName, on,
                () => TotalsText(id));
        }

        /// <summary>The surfaces, for the diagnostics to measure and hover.</summary>
        internal static GameObject BloodSurface(InventoryScreenHealthPanel panel) =>
            Surface(panel?._parametersPanel?._bloodPressure, BloodTipName);

        internal static GameObject HealthSurface(InventoryScreenHealthPanel panel) =>
            Surface(panel?._parametersPanel?._overallHealth, HealthTipName);

        private static GameObject Surface(Component host, string name)
        {
            var t = host != null ? host.transform.Find(name) : null;
            return t != null ? t.gameObject : null;
        }

        /// <summary>
        /// The blood tooltip: every part that bled, how fast now, how long, how much out of
        /// the body and into it. A dead body reads as it was when it died.
        /// </summary>
        internal static string BloodText(Player owner)
        {
            var s = owner?.ProfileId != null ? PlateBloodManager.Get(owner.ProfileId) : null;
            if (s == null)
            {
                return null;
            }

            var words = LedgerLocale.Words(LedgerTooltipSwitch.Measure());
            var alive = owner.HealthController != null && owner.HealthController.IsAlive;
            var rows = LedgerFormat.Bleeds(s.LostExternalMl, s.LostInternalMl, s.BleedSince,
                s.BleedLast, s.PartRateAtLast, Time.time, alive, PlateBloodManager.BleedEpisodeGapSec);
            return LedgerFormat.BloodTooltip(rows, PartNames(words),
                alive ? s.DrainMlSec : (float?)null, words);
        }

        /// <summary>The totals tooltip: the hits and what killed; nothing when there is
        /// nothing on record.</summary>
        internal static string TotalsText(string profileId)
        {
            var lines = LedgerFormat.Block(VictimLedger.Get(profileId), LedgerLocale.Words());
            return lines.Count == 0 ? null : string.Join("\n", lines.ToArray());
        }

        /// <summary>Body part names by slot, as the screen names them, in the client's
        /// language. Common holds what no part could be named for.</summary>
        private static string[] PartNames(LedgerWords words)
        {
            var names = new string[PlateBloodManager.PartSlots];
            for (var i = 0; i < names.Length; i++)
            {
                names[i] = i == (int)EBodyPart.Common
                    ? words.Text("blood.other")
                    : words.Part(((EBodyPart)i).ToString());
            }

            return names;
        }

        /// <summary>
        /// The font of the widget's own body-part labels ("HEAD", "THORAX"): what is added
        /// reads as part of the screen it sits on, at the size that screen labels things.
        /// </summary>
        internal static TMP_Text BorrowFont(InventoryScreenHealthPanel panel)
        {
            TMP_Text best = null;
            if (panel._head != null)
            {
                foreach (var t in panel._head.GetComponentsInChildren<TMP_Text>(true))
                {
                    if (t != null && t.font != null && (best == null || t.fontSize > best.fontSize))
                    {
                        best = t;
                    }
                }
            }

            if (best != null)
            {
                return best;
            }

            foreach (var t in panel.GetComponentsInChildren<TMP_Text>(true))
            {
                if (t != null && t.font != null)
                {
                    return t;
                }
            }

            return null;
        }
    }

    /// <summary>
    /// A tooltip on one of the widget's readouts: a transparent surface stretched over it
    /// takes the pointer, and while it is on the readout the game's tooltip shows the text
    /// built for it, rebuilt once a second — the blood numbers move while a body bleeds.
    /// </summary>
    internal sealed class LedgerHoverTip : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        /// <summary>How often an open tooltip is rebuilt, s.</summary>
        private const float RefreshSec = 1f;

        private Func<string> _text;
        private bool _hovered;
        private float _nextAt;
        private string _shown;

        public static void Ensure(Component host, string name, bool on, Func<string> text)
        {
            if (host == null)
            {
                return;
            }

            var existing = host.transform.Find(name);
            if (!on)
            {
                if (existing != null)
                {
                    existing.gameObject.SetActive(false);
                }

                return;
            }

            GameObject go;
            if (existing == null)
            {
                go = new GameObject(name, typeof(RectTransform));
                var rect = (RectTransform)go.transform;
                rect.SetParent(host.transform, false);
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = Vector2.zero;
                rect.offsetMax = Vector2.zero;

                // the readout's own images take no pointer; this draws nothing and does
                var surface = go.AddComponent<NonDrawingGraphic>();
                surface.raycastTarget = true;
                go.AddComponent<LedgerHoverTip>();
            }
            else
            {
                go = existing.gameObject;
            }

            go.transform.SetAsLastSibling();
            var tip = go.GetComponent<LedgerHoverTip>();
            tip._text = text;
            go.SetActive(true);
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            _hovered = true;
            _shown = null;
            Show(true);
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            Hide();
        }

        private void Update()
        {
            if (_hovered && Time.unscaledTime >= _nextAt)
            {
                Show(false);
            }
        }

        private void OnDisable()
        {
            Hide();
        }

        private void Show(bool open)
        {
            _nextAt = Time.unscaledTime + RefreshSec;
            try
            {
                var text = _text?.Invoke();
                var tooltip = ItemUiContext.Instance != null ? ItemUiContext.Instance.Tooltip : null;
                if (tooltip == null || string.IsNullOrEmpty(text))
                {
                    return;
                }

                if (open)
                {
                    float? maxWidth = -1f;
                    tooltip.Show(text, null, 0f, maxWidth);
                }
                else if (text != _shown)
                {
                    tooltip.SetText(text);
                }

                _shown = text;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"[PLATE] Ledger tooltip: {ex.Message}");
                _text = null;
            }
        }

        private void Hide()
        {
            if (!_hovered)
            {
                return;
            }

            _hovered = false;
            _shown = null;
            var tooltip = ItemUiContext.Instance != null ? ItemUiContext.Instance.Tooltip : null;
            if (tooltip != null)
            {
                tooltip.Close();
            }
        }
    }

    /// <summary>
    /// The DETAILS checkbox in the widget's top-left corner: which view the hit tooltips
    /// open in (`Ledger details`; Shift over an icon still shows the other). A box drawn
    /// from four borders and a fill — no texture, nothing borrowed but the widget's font —
    /// and the caption beside it. Clicking it flips the setting; a change made in F12
    /// shows on it at once.
    /// </summary>
    internal sealed class LedgerDetailsCheckbox : MonoBehaviour, IPointerClickHandler,
        IPointerEnterHandler, IPointerExitHandler
    {
        private const string ObjectName = "PLATE_LedgerDetails";

        /// <summary>Clearance from the widget's top and left edges, in its own units.</summary>
        private const float Inset = 6f;

        /// <summary>The box's side against the caption's font size.</summary>
        private const float BoxShare = 0.8f;

        /// <summary>The border's thickness against the box's side.</summary>
        private const float BorderShare = 0.12f;

        /// <summary>How far the "on" fill sits inside the box, against its side.</summary>
        private const float FillInsetShare = 0.25f;

        /// <summary>Space between the box and its caption, against the font size.</summary>
        private const float GapShare = 0.4f;

        /// <summary>Opacity at rest and under the pointer.</summary>
        private const float IdleAlpha = 0.7f;

        private const float HoverAlpha = 1f;

        private Image _fill;
        private Graphic[] _drawn;
        private TMP_Text _caption;
        private Color _color = Color.white;
        private bool? _shown;
        private bool _hovered;

        /// <summary>Whose widget this is — for the diagnostics, which find the widget's
        /// tooltips through it.</summary>
        internal Player Owner { get; private set; }

        public static void Ensure(InventoryScreenHealthPanel panel, bool on, Player owner)
        {
            var existing = panel.transform.Find(ObjectName);
            var box = existing != null ? existing.GetComponent<LedgerDetailsCheckbox>() : null;
            if (!on)
            {
                if (box != null)
                {
                    box.gameObject.SetActive(false);
                }

                return;
            }

            if (box == null)
            {
                box = Create(panel);
            }

            box.Owner = owner;
            box._caption.text = LedgerLocale.Get("details", LedgerLocale.Culture).ToUpperInvariant();
            box.Layout();
            box._shown = null;
            box.gameObject.SetActive(true);
            box.Refresh();
        }

        private static LedgerDetailsCheckbox Create(InventoryScreenHealthPanel panel)
        {
            var go = new GameObject(ObjectName, typeof(RectTransform));
            var root = (RectTransform)go.transform;
            root.SetParent(panel.transform, false);
            root.anchorMin = new Vector2(0f, 1f);
            root.anchorMax = new Vector2(0f, 1f);
            root.pivot = new Vector2(0f, 1f);
            root.anchoredPosition = new Vector2(Inset, -Inset);

            // the click surface: the box and its caption, drawing nothing of its own
            var surface = go.AddComponent<NonDrawingGraphic>();
            surface.raycastTarget = true;

            var view = go.AddComponent<LedgerDetailsCheckbox>();
            var font = LedgerWidgetExtras.BorrowFont(panel);
            if (font != null)
            {
                view._color = font.color;
            }

            var drawn = new List<Graphic>();
            for (var i = 0; i < 4; i++)
            {
                drawn.Add(Solid(root, "Border" + i));
            }

            view._fill = Solid(root, "Fill");
            drawn.Add(view._fill);

            var captionGo = new GameObject("Caption", typeof(RectTransform), typeof(TextMeshProUGUI));
            var caption = captionGo.GetComponent<TextMeshProUGUI>();
            captionGo.transform.SetParent(root, false);
            if (font != null)
            {
                caption.font = font.font;
                caption.fontSharedMaterial = font.fontSharedMaterial;
                caption.fontSize = font.fontSize;
            }

            caption.alignment = TextAlignmentOptions.MidlineLeft;
            caption.enableWordWrapping = false;
            caption.raycastTarget = false;
            caption.richText = false;
            drawn.Add(caption);

            view._caption = caption;
            view._drawn = drawn.ToArray();
            return view;
        }

        private static Image Solid(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var image = go.GetComponent<Image>();
            image.raycastTarget = false;
            var rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(0f, 0.5f);
            rect.anchorMax = new Vector2(0f, 0.5f);
            rect.pivot = new Vector2(0f, 0.5f);
            return image;
        }

        /// <summary>Box, borders, fill and caption laid out from the caption's size.</summary>
        private void Layout()
        {
            var size = _caption.fontSize;
            var side = size * BoxShare;
            var border = Mathf.Max(1f, side * BorderShare);
            var gap = size * GapShare;
            var captionWidth = _caption.GetPreferredValues(_caption.text).x;
            var height = Mathf.Max(side, _caption.GetPreferredValues(_caption.text).y);

            var root = (RectTransform)transform;
            root.sizeDelta = new Vector2(side + gap + captionWidth, height);

            // top, bottom, left, right — each anchored to the left edge, mid-height
            Place(_drawn[0], new Vector2(0f, side / 2f - border / 2f), new Vector2(side, border));
            Place(_drawn[1], new Vector2(0f, -side / 2f + border / 2f), new Vector2(side, border));
            Place(_drawn[2], Vector2.zero, new Vector2(border, side));
            Place(_drawn[3], new Vector2(side - border, 0f), new Vector2(border, side));

            var inset = side * FillInsetShare;
            Place(_fill, new Vector2(inset, 0f), new Vector2(side - 2f * inset, side - 2f * inset));

            var captionRect = _caption.rectTransform;
            captionRect.anchorMin = new Vector2(0f, 0.5f);
            captionRect.anchorMax = new Vector2(0f, 0.5f);
            captionRect.pivot = new Vector2(0f, 0.5f);
            captionRect.anchoredPosition = new Vector2(side + gap, 0f);
            captionRect.sizeDelta = new Vector2(captionWidth, height);
        }

        private static void Place(Graphic g, Vector2 at, Vector2 size)
        {
            g.rectTransform.anchoredPosition = at;
            g.rectTransform.sizeDelta = size;
        }

        private void Update()
        {
            if (_shown != PlateClientConfig.LedgerDetails.Value)
            {
                Refresh();
            }
        }

        private void Refresh()
        {
            var on = PlateClientConfig.LedgerDetails.Value;
            _shown = on;
            _fill.enabled = on;
            var color = _color;
            color.a *= _hovered ? HoverAlpha : IdleAlpha;
            foreach (var g in _drawn)
            {
                g.color = color;
            }
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData != null && eventData.button != PointerEventData.InputButton.Left)
            {
                return;
            }

            PlateClientConfig.LedgerDetails.Value = !PlateClientConfig.LedgerDetails.Value;
            Refresh();
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            _hovered = true;
            Refresh();
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            _hovered = false;
            Refresh();
        }
    }
}
