using System;
using System.Collections;
using System.Collections.Generic;
using EFT;
using EFT.HealthSystem;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.Health;
using EFT.UI.SessionEnd;
using PLATE.Client.Blood;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace PLATE.Client.Overlay
{
    /// <summary>
    /// The after-raid kill list, with the selected victim's health beside it: the list's
    /// panel moves left, and to its right stands a second panel of the same make — the
    /// list panel's own backdrop and padding — holding a copy of the health preview the game
    /// draws on this same canvas for the player's own after-raid treatment. The rows behave
    /// as the game's list rows do: a background under the pointer, the selected one light
    /// with dark text.
    ///
    /// There is no body after the raid. The health comes from the card taken at death
    /// (<see cref="Aftermath"/>), rebuilt into the controller the game builds its own
    /// after-raid health with (<see cref="OfflineHealthController"/>); the hits are the
    /// ledger's, kept past the raid for exactly these victims.
    ///
    /// Lives on the screen as a component: the screen is the game's and is reused; the copy
    /// is made per selection and goes, with the list back in its place, when the screen
    /// closes.
    /// </summary>
    internal sealed class KillListHealthView : MonoBehaviour
    {
        /// <summary>Space between the list's panel and the health panel, in the canvas's units.</summary>
        private const float PanelGap = 12f;

        /// <summary>Clearance between the health panel's edge and the widget, in the canvas's units.</summary>
        private const float PanelInset = 12f;

        private const string HostName = "PLATE_KillListHealth";
        private const string RowSurfaceName = "PLATE_KillRowSurface";

        /// <summary>
        /// A screen's disposables, run by its Close. Protected on the game's side, so read by
        /// name; without it the copy still goes when the screen is disabled.
        /// </summary>
        private static readonly HarmonyLib.AccessTools.FieldRef<UIInputNode, UIParent> ScreenUiRef =
            SafeUiRef();

        private static HarmonyLib.AccessTools.FieldRef<UIInputNode, UIParent> SafeUiRef()
        {
            try
            {
                return HarmonyLib.AccessTools.FieldRefAccess<UIInputNode, UIParent>("UI");
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[PLATE] Kill list health: UIInputNode.UI not found: {ex.Message}");
                return null;
            }
        }

        /// <summary>Kill list screens measured this session, for the diagnostics.</summary>
        private static int _diagShows;

        private const int ShowsToDiagnose = 2;

        private SessionResultKillList _screen;
        private RectTransform _listPanel;
        private Vector2? _listPanelHome;
        private Vector2 _listPanelHomeMin;
        private Vector2 _listPanelHomeMax;
        private RectTransform _host;
        private InventoryScreenHealthPanel _view;
        private OfflineHealthController _controller;
        private Aftermath.Card _card;
        private string _shownId;
        private string _templateSource = "none";
        private float _scale;
        private int _diag;
        private bool _photographed;

        /// <summary>The victim whose health is shown, for the rows to paint themselves by.</summary>
        internal string ShownId => _shownId;

        /// <summary>
        /// The list was filled: when any of its victims has a card, the list makes room and
        /// the first of them opens, so the health panel never stands empty.
        /// </summary>
        public static void OnShow(SessionResultKillList screen)
        {
            if (screen == null)
            {
                return;
            }

            var view = screen.GetComponent<KillListHealthView>();
            if (view == null)
            {
                view = screen.gameObject.AddComponent<KillListHealthView>();
            }

            view._screen = screen;
            view.TearDown();

            // the screen's own disposables run on its Close (and OnDisable covers a screen
            // that is only hidden)
            var ui = ScreenUiRef != null ? ScreenUiRef(screen) : null;
            if (ui != null)
            {
                ui.AddDisposable(view.TearDown);
            }

            if (LedgerDiagnostics.On)
            {
                LedgerDiagnostics.Log($"kill list shown: {Aftermath.Count} cards on hand");
                if (_diagShows < ShowsToDiagnose)
                {
                    view._diag = ++_diagShows;
                }
            }

            var first = view.FirstRowWithCard();
            if (first != null)
            {
                view.Select(first.Id, first.Name);
            }

            if (view._diag > 0)
            {
                LedgerDiagnostics.Run(view.DiagnoseShow());
            }
        }

        /// <summary>Before a row is bound again: its own colours back, so the game binds a clean row.</summary>
        public static void BeforeRow(KillListVictim row)
        {
            var click = row != null ? row.GetComponent<KillRowClick>() : null;
            if (click != null)
            {
                click.Unpaint();
            }
        }

        /// <summary>One row bound to its victim: it learns whose it is, takes the pointer and paints its state.</summary>
        public static void OnRow(KillListVictim row, VictimStats victim)
        {
            if (row == null)
            {
                return;
            }

            var click = row.GetComponent<KillRowClick>();
            if (click == null)
            {
                click = row.gameObject.AddComponent<KillRowClick>();
                click.Surface = Surface(row.transform);
            }

            click.Id = victim?.ProfileId;
            click.Name = victim?.Name;
            var view = row.GetComponentInParent<KillListHealthView>();
            click.Selected = view != null && view.ShownId != null && view.ShownId == click.Id;
            click.Paint();
        }

        /// <summary>
        /// The row's background: behind its text, stretched over the row, taking the pointer
        /// (the row's text may take none of its own — the corpse tab's lesson: nothing a
        /// raycast can hit, no click). Clear at rest; the hover and selection colour it.
        /// </summary>
        private static Image Surface(Transform row)
        {
            var existing = row.Find(RowSurfaceName);
            if (existing != null && existing.GetComponent<Image>() != null)
            {
                return existing.GetComponent<Image>();
            }

            var go = new GameObject(RowSurfaceName, typeof(RectTransform));
            var rect = (RectTransform)go.transform;
            rect.SetParent(row, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            var ignore = go.AddComponent<LayoutElement>();
            ignore.ignoreLayout = true;
            var surface = go.AddComponent<Image>();
            surface.color = KillRowClick.RestColor;
            surface.raycastTarget = true;
            rect.SetAsFirstSibling();
            return surface;
        }

        private KillRowClick FirstRowWithCard()
        {
            var container = _screen != null ? _screen._container : null;
            if (container == null)
            {
                return null;
            }

            for (var i = 0; i < container.childCount; i++)
            {
                var row = container.GetChild(i);
                var click = row.gameObject.activeSelf ? row.GetComponent<KillRowClick>() : null;
                if (click != null && Aftermath.Get(click.Id) != null)
                {
                    return click;
                }
            }

            return null;
        }

        /// <summary>A row was clicked: its victim's health, unless it is already shown.</summary>
        internal void Select(string id, string name)
        {
            if (_screen == null || string.IsNullOrEmpty(id) || (id == _shownId && _view != null))
            {
                return;
            }

            var card = Aftermath.Get(id);
            if (card == null)
            {
                // the health shown stays: a row without a card has nothing to replace it with
                LedgerDiagnostics.Log($"kill list: no card for {name ?? "?"} ({id}); nothing shown");
                return;
            }

            DestroyView();
            if (Build(card))
            {
                _shownId = id;
                if (_diag > 0 && !_photographed)
                {
                    _photographed = true;
                    LedgerDiagnostics.Run(DiagnoseView());
                }
            }

            PaintRows();
        }

        private void PaintRows()
        {
            var container = _screen != null ? _screen._container : null;
            if (container == null)
            {
                return;
            }

            foreach (var row in container.GetComponentsInChildren<KillRowClick>(true))
            {
                row.Selected = _shownId != null && row.Id == _shownId;
                row.Paint();
            }
        }

        /// <summary>The copy for <paramref name="card"/>; false (and nothing left behind) when it cannot be made.</summary>
        private bool Build(Aftermath.Card card)
        {
            try
            {
                var template = Template(out var source);
                _templateSource = source;
                if (template == null)
                {
                    Plugin.Log.LogWarning("[PLATE] Kill list health: no health widget to copy");
                    LedgerDiagnostics.Log("kill list: no health widget template");
                    return false;
                }

                var natural = ((RectTransform)template.transform).rect.size;
                if (!Arrange(natural))
                {
                    return false;
                }

                _controller = Controller(card);
                if (_controller == null)
                {
                    return false;
                }

                _card = card;
                card.Controller = _controller;

                _view = Instantiate(template, _host, false);
                _view.gameObject.name = "PLATE_KillListHealthWidget";
                WidgetCopy.StripMod(_view.gameObject);
                _view.gameObject.SetActive(true);
                var group = _view.GetComponent<CanvasGroup>();
                if (group != null)
                {
                    // the treatment screen fades its parts in; the copy is shown at once
                    group.alpha = 1f;
                }

                var ignore = _view.GetComponent<LayoutElement>();
                if (ignore == null)
                {
                    ignore = _view.gameObject.AddComponent<LayoutElement>();
                }

                ignore.ignoreLayout = true;
                PlaceView((RectTransform)_view.transform, natural);

                var history = CorpseDamageHistory.HasAny(card.Id) ? CorpseDamageHistory.Build(card.Id) : null;

                // no inventory and no skills: the panel reads them only for the carried
                // weight, and the body's after the raid is whatever the player left in it
                _view.Show(_controller, (Inventory)null, (SkillManager)null, history);

                // the body-part bars take medicine dropped on them; nothing is to be applied
                // to a dead body's card
                foreach (var button in _view.GetComponentsInChildren<HealthBarButton>(true))
                {
                    button.enabled = false;
                }

                if (LedgerDiagnostics.On)
                {
                    LedgerDiagnostics.Log(
                        $"kill list: showing {KillListCard(card)}; template {_templateSource} natural {natural} " +
                        $"scale {_scale:0.###}; list panel {LedgerDiagnostics.ScreenRect(_listPanel)}, " +
                        $"health panel {LedgerDiagnostics.ScreenRect(_host)} " +
                        $"history={(history != null ? "ledger" : "none")}");
                }

                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"[PLATE] Kill list health: view failed: {ex}");
                LedgerDiagnostics.Log($"kill list: view failed: {ex.Message}");
                DestroyView();
                return false;
            }
        }

        private static string KillListCard(Aftermath.Card card) => Patches.KillListPatches.Describe(card);

        /// <summary>
        /// The game's after-raid controller, built the way the game builds its own, from the
        /// card: no regeneration (a dead body), then what the profile form cannot carry —
        /// which parts are destroyed, and that it is dead.
        /// </summary>
        private static OfflineHealthController Controller(Aftermath.Card card)
        {
            OfflineHealthController controller;
            try
            {
                controller = new OfflineHealthController(card.Health, null, card.Skills as SkillManager, false);
            }
            catch (Exception ex)
            {
                // an effect the after-raid registry cannot make: the parts without it
                LedgerDiagnostics.Log($"aftermath: effects dropped: {card.Name}: {ex.Message}");
                foreach (var part in card.Health.BodyParts.Values)
                {
                    part?.Effects?.Clear();
                }

                try
                {
                    controller = new OfflineHealthController(card.Health, null, card.Skills as SkillManager, false);
                }
                catch (Exception again)
                {
                    Plugin.Log.LogError($"[PLATE] Kill list health: no controller for {card.Name}: {again}");
                    return null;
                }
            }

            foreach (var kv in controller.BodyState)
            {
                kv.Value.IsDestroyed = card.IsDestroyed(kv.Key);
            }

            controller.IsAlive = false;

            // the mod's statuses: not restorable, so the profile form never carried them
            AfterRaidEffects.Apply(controller, card.ModEffects);
            return controller;
        }

        /// <summary>
        /// The widget to copy: the health preview of the after-raid treatment screen — the one
        /// the game itself draws on this canvas, at this canvas's scale. The inventory
        /// screen's, made for half the menu, only when that one is not there.
        /// </summary>
        private InventoryScreenHealthPanel Template(out string source)
        {
            var endUi = _screen != null ? _screen.GetComponentInParent<SessionEndUI>(true) : null;
            if (endUi == null)
            {
                endUi = SessionEndUI.Instance;
            }

            var treatment = endUi != null && endUi.HealthTreatmentScreen != null
                ? endUi.HealthTreatmentScreen._healthTreatmentView
                : null;
            var preview = treatment != null ? treatment._bodyPreview : null;
            if (preview != null && Usable(preview))
            {
                source = "treatment preview";
                return preview;
            }

            var ui = CommonUI.Instance;
            var items = ui != null && ui.InventoryScreen != null ? ui.InventoryScreen._itemsPanel : null;
            var inventory = items != null ? items._healthPanel : null;
            source = inventory != null ? "inventory widget (no treatment preview)" : "none";
            return inventory;
        }

        private static bool Usable(InventoryScreenHealthPanel panel)
        {
            var size = ((RectTransform)panel.transform).rect.size;
            return size.x > 0f && size.y > 0f;
        }

        /// <summary>
        /// The list's panel and the health panel side by side, centred together on the
        /// screen, both as tall as the list's panel; the health panel wears the list panel's
        /// backdrop. The widget is scaled down to the panel's height (never up), and the pair
        /// narrowed to the screen when it would not fit. The list's own position is kept to
        /// be given back. False when there is no room at all.
        /// </summary>
        private bool Arrange(Vector2 natural)
        {
            var root = (RectTransform)_screen.transform;
            _listPanel = _listPanel != null ? _listPanel : ListPanel();
            if (_listPanel == null || natural.x <= 0f || natural.y <= 0f)
            {
                LedgerDiagnostics.Log("kill list: no list panel to stand beside");
                return false;
            }

            if (_listPanelHome == null)
            {
                _listPanelHome = _listPanel.anchoredPosition;
                _listPanelHomeMin = _listPanel.offsetMin;
                _listPanelHomeMax = _listPanel.offsetMax;
            }

            // both panels reach down to just above the screen's buttons: the list's panel is
            // shorter than the widget it stands beside, and the room below it is empty
            var buttons = _screen._nextButton != null ? _screen._nextButton.transform.parent as RectTransform : null;
            if (buttons != null)
            {
                var corners = new Vector3[4];
                buttons.GetWorldCorners(corners);
                var floor = root.InverseTransformPoint(corners[1]).y + PanelGap;
                var bottom = root.rect.yMin + _listPanel.anchorMin.y * root.rect.height + _listPanel.offsetMin.y;
                if (floor < bottom && floor > root.rect.yMin)
                {
                    _listPanel.offsetMin = new Vector2(_listPanel.offsetMin.x,
                        floor - root.rect.yMin - _listPanel.anchorMin.y * root.rect.height);
                }
            }

            var list = _listPanel.rect.size;
            var inner = list.y - 2f * PanelInset;
            var scale = Mathf.Min(1f, inner / natural.y);
            var room = root.rect.width - list.x - PanelGap - 2f * PanelInset;
            scale = Mathf.Min(scale, room / natural.x);
            if (!(scale > 0f))
            {
                LedgerDiagnostics.Log($"kill list: no room beside the list (screen {root.rect.width:0}, list {list.x:0})");
                return false;
            }

            _scale = scale;
            var health = natural.x * scale + 2f * PanelInset;
            var total = list.x + PanelGap + health;
            var left = root.rect.xMin + (root.rect.width - total) / 2f;
            var anchorX = root.rect.xMin + root.rect.width * _listPanel.anchorMin.x;

            var listCentre = left + list.x * _listPanel.pivot.x;
            _listPanel.anchoredPosition = new Vector2(listCentre - anchorX, _listPanel.anchoredPosition.y);

            EnsureHost();
            _host.anchorMin = _listPanel.anchorMin;
            _host.anchorMax = _listPanel.anchorMax;
            _host.pivot = _listPanel.pivot;
            _host.sizeDelta = new Vector2(health, _listPanel.sizeDelta.y);
            _host.anchoredPosition = new Vector2(
                left + list.x + PanelGap + health * _host.pivot.x - anchorX,
                _listPanel.anchoredPosition.y);
            _host.gameObject.SetActive(true);
            _host.SetAsLastSibling();
            return true;
        }

        /// <summary>The widget at the top of the health panel, centred, scaled as arranged.</summary>
        private void PlaceView(RectTransform view, Vector2 natural)
        {
            view.anchorMin = new Vector2(0.5f, 1f);
            view.anchorMax = new Vector2(0.5f, 1f);
            view.pivot = new Vector2(0.5f, 1f);
            view.sizeDelta = natural;
            view.anchoredPosition = new Vector2(0f, -PanelInset);
            view.localScale = new Vector3(_scale, _scale, 1f);
            view.SetAsLastSibling();
        }

        /// <summary>The health panel: made once per screen, with a copy of the list panel's backdrop.</summary>
        private void EnsureHost()
        {
            if (_host != null)
            {
                return;
            }

            var go = new GameObject(HostName, typeof(RectTransform));
            _host = (RectTransform)go.transform;
            _host.SetParent(_screen.transform, false);
            var ignore = go.AddComponent<LayoutElement>();
            ignore.ignoreLayout = true;

            var source = _listPanel.GetComponent<Image>();
            var backdrop = go.AddComponent<Image>();
            if (source != null)
            {
                backdrop.sprite = source.sprite;
                backdrop.type = source.type;
                backdrop.color = source.color;
                backdrop.material = source.material;
                backdrop.fillCenter = source.fillCenter;
                backdrop.pixelsPerUnitMultiplier = source.pixelsPerUnitMultiplier;
                backdrop.preserveAspect = source.preserveAspect;
            }
            else
            {
                backdrop.enabled = false;
            }

            backdrop.raycastTarget = false;
        }

        /// <summary>The list's panel: the child of the screen that holds the rows' container.</summary>
        private RectTransform ListPanel()
        {
            var t = _screen._container != null ? _screen._container.transform : null;
            while (t != null && t.parent != _screen.transform)
            {
                t = t.parent;
            }

            return t as RectTransform;
        }

        /// <summary>Back to the game's own screen: no copy, no health panel, the list in its place, the rows plain.</summary>
        internal void TearDown()
        {
            DestroyView();
            if (_host != null)
            {
                _host.gameObject.SetActive(false);
            }

            if (_listPanel != null && _listPanelHome != null)
            {
                _listPanel.offsetMin = _listPanelHomeMin;
                _listPanel.offsetMax = _listPanelHomeMax;
                _listPanel.anchoredPosition = _listPanelHome.Value;
            }

            _listPanelHome = null;
            PaintRows();
            _photographed = false;
        }

        private void DestroyView()
        {
            if (_card != null)
            {
                _card.Controller = null;
                _card = null;
            }

            _controller = null;
            _shownId = null;
            if (_view == null)
            {
                _view = null;
                return;
            }

            try
            {
                _view.Close();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[PLATE] Kill list health: closing the view: {ex.Message}");
            }

            Destroy(_view.gameObject);
            _view = null;
        }

        private void OnDisable()
        {
            TearDown();
        }

        private void OnDestroy()
        {
            DestroyView();
        }

        // ------------------------------------------------------------------ diagnostics

        /// <summary>
        /// The screen as it opens (`Corpse tab diagnostics`): its layout and the treatment
        /// preview's, where the list, its buttons and the health panel sit, and whether a
        /// click in the first row reaches it.
        /// </summary>
        private IEnumerator DiagnoseShow()
        {
            yield return LedgerDiagnostics.Settle();
            if (_screen == null || !_screen.gameObject.activeInHierarchy)
            {
                LedgerDiagnostics.Log($"kill list {_diag}: closed before it could be measured");
                yield break;
            }

            var template = Template(out var source);
            LedgerDiagnostics.DumpLayoutOnce(
                ("kill list screen (SessionResultKillList)", _screen.transform, 3),
                ($"kill list health template ({source})", template != null ? template.transform : null, 2));
            LedgerDiagnostics.Log(
                $"kill list {_diag}: {LedgerDiagnostics.CanvasOf(_screen)}; screen {Screen.width}x{Screen.height}");
            LedgerDiagnostics.Log($"  list panel {LedgerDiagnostics.ScreenRect(_listPanel ?? ListPanel())} " +
                                  $"home {(_listPanelHome.HasValue ? _listPanelHome.Value.ToString() : "-")}");
            LedgerDiagnostics.Log($"  health panel {LedgerDiagnostics.ScreenRect(_host)} " +
                                  $"active={(_host != null && _host.gameObject.activeInHierarchy)}");
            LedgerDiagnostics.Log($"  next button {Rect(_screen._nextButton)}; back button {Rect(_screen._backButton)}");
            LedgerDiagnostics.Log($"  template {source} " +
                                  $"{(template != null ? LedgerDiagnostics.ScreenRect((RectTransform)template.transform) : "none")}");

            var rows = 0;
            KillRowClick first = null;
            foreach (var row in _screen._container.GetComponentsInChildren<KillRowClick>(false))
            {
                rows++;
                var card = Aftermath.Get(row.Id);
                LedgerDiagnostics.Log($"  row {row.Name ?? "?"} id={row.Id} card={(card != null ? "yes" : "no")} " +
                                      $"hits={VictimLedger.HitsOf(row.Id).Count} selected={row.Selected}");
                if (first == null)
                {
                    first = row;
                }
            }

            LedgerDiagnostics.Log($"  {rows} rows");
            if (first != null)
            {
                var rect = (RectTransform)first.transform;
                LedgerDiagnostics.Log(
                    $"  first row {LedgerDiagnostics.ScreenRect(rect)}; click: " +
                    LedgerDiagnostics.Probe(LedgerDiagnostics.Center(rect), first.transform));
            }

            LedgerDiagnostics.Photograph($"killlist{_diag}");
        }

        private static string Rect(Component c)
        {
            return c != null ? LedgerDiagnostics.ScreenRect((RectTransform)c.transform) : "none";
        }

        /// <summary>The copy after it first opens: measured, photographed, its tooltips opened.</summary>
        private IEnumerator DiagnoseView()
        {
            yield return LedgerDiagnostics.Settle();
            if (_view == null)
            {
                yield break;
            }

            var widget = LedgerDiagnostics.Widget(_view, $"killlist{_diag}-health", true);
            while (widget.MoveNext())
            {
                yield return widget.Current;
            }
        }

        /// <summary>
        /// A row's pointer: a click selects its victim, and the row shows its state the way
        /// the game's list rows do (the handbook's entity list: a grey background under the
        /// pointer, the selected row light with dark text).
        /// </summary>
        internal sealed class KillRowClick : MonoBehaviour, IPointerClickHandler,
            IPointerEnterHandler, IPointerExitHandler
        {
            /// <summary>No background at rest: the list draws its rows bare.</summary>
            internal static readonly Color RestColor = new Color(0f, 0f, 0f, 0f);

            /// <summary>The game's list row under the pointer (EntityListElement.HoverBackgroundColor).</summary>
            private static readonly Color HoverColor = new Color(0.275f, 0.275f, 0.275f, 0.85f);

            /// <summary>The game's selected list row (EntityListElement._selectedBackgroundColor).</summary>
            private static readonly Color SelectedColor = new Color32(197, 195, 178, byte.MaxValue);

            /// <summary>The text of a selected row (EntityListElement._hoverTextColor).</summary>
            private static readonly Color SelectedTextColor = Color.black;

            public string Id;
            public string Name;
            public Image Surface;
            public bool Selected;

            private bool _hovered;
            private List<KeyValuePair<TMP_Text, Color>> _saved;

            public void Paint()
            {
                if (Surface != null)
                {
                    Surface.color = Selected ? SelectedColor : _hovered ? HoverColor : RestColor;
                }

                if (Selected && _saved == null)
                {
                    _saved = new List<KeyValuePair<TMP_Text, Color>>();
                    foreach (var text in GetComponentsInChildren<TMP_Text>(true))
                    {
                        _saved.Add(new KeyValuePair<TMP_Text, Color>(text, text.color));
                        text.color = SelectedTextColor;
                    }
                }
                else if (!Selected)
                {
                    RestoreText();
                }
            }

            /// <summary>The row as the game left it — before the game binds it again.</summary>
            public void Unpaint()
            {
                RestoreText();
                _hovered = false;
                if (Surface != null)
                {
                    Surface.color = RestColor;
                }
            }

            private void RestoreText()
            {
                if (_saved == null)
                {
                    return;
                }

                foreach (var kv in _saved)
                {
                    if (kv.Key != null)
                    {
                        kv.Key.color = kv.Value;
                    }
                }

                _saved = null;
            }

            public void OnPointerEnter(PointerEventData eventData)
            {
                _hovered = true;
                Paint();
            }

            public void OnPointerExit(PointerEventData eventData)
            {
                _hovered = false;
                Paint();
            }

            public void OnPointerClick(PointerEventData eventData)
            {
                if (eventData != null && eventData.button != PointerEventData.InputButton.Left)
                {
                    return;
                }

                LedgerDiagnostics.Log($"kill row click arrived: {Name ?? "?"} ({Id})");
                try
                {
                    var view = GetComponentInParent<KillListHealthView>();
                    if (view != null)
                    {
                        view.Select(Id, Name);
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError($"[PLATE] Kill list health: {ex.Message}");
                }
            }

            private void OnDisable()
            {
                _hovered = false;
            }
        }
    }
}
