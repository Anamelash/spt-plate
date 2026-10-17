using System;
using System.Collections;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.DragAndDrop;
using EFT.UI.Health;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace PLATE.Client.Overlay
{
    /// <summary>
    /// A HEALTH tab next to LOOT on the right third of the search screen, showing the dead
    /// bot in a copy of the game's own health widget: silhouette, HP, effects, the hit
    /// icons built from the ledger, the blood-pressure gauge, the ledger's block.
    ///
    /// Lives on the stash panel as a component, because the panel is the game's and is
    /// reused from one search to the next: the tab's objects are made once and kept, the
    /// widget copy is made per search and destroyed when the search screen closes.
    ///
    /// The game's LOOT header is a tab element shown in its disabled state — a lone tab
    /// with nothing to switch to — and a disabled tab blocks no raycasts, so nothing
    /// inside it can be clicked. The two tabs here are therefore copies of that element,
    /// shown as a real pair (one on, one off, hover and press handled by the element
    /// itself), and the original is hidden while they are up and restored after. They look
    /// like the game's because they are the game's prefab; the HEALTH one takes its
    /// pictogram from the inventory screen's own HEALTH tab.
    /// </summary>
    internal sealed class CorpseHealthTab : MonoBehaviour
    {
        private enum Tab
        {
            Loot,
            Health,
        }

        /// <summary>
        /// Space between the two tabs, in the header's own units. The element's backdrop
        /// and stripes reach a few units past its rectangle on each side; this keeps them
        /// from touching.
        /// </summary>
        private const float TabGap = 12f;

        /// <summary>Every search opens on the loot: searching a body is for its loot, and
        /// the health screen is a look the player chooses to take.</summary>
        private const Tab OpeningTab = Tab.Loot;

        /// <summary>The HEALTH pictogram, found once per game.</summary>
        private static Sprite _healthIcon;

        private static string _healthIconSource = "not looked up";

        private ComplexStashPanel _panel;
        private ToggleEFT _vanillaHeader;
        private ToggleEFT _lootTab;
        private ToggleEFT _healthTab;
        private Player _bot;
        private InventoryScreenHealthPanel _view;
        private Tab _tab;

        // how the copy was fitted, for the diagnostics
        private Vector2 _natural;
        private float _scale;
        private float _inset;

        // diagnostics: which body this is (0 = not instrumented) and which tabs of it have
        // been photographed
        private int _diag;
        private readonly HashSet<Tab> _photographed = new HashSet<Tab>();

        /// <summary>A search screen opened on <paramref name="equipment"/>.</summary>
        public static void OnShow(ComplexStashPanel panel, InventoryEquipment equipment)
        {
            if (panel == null)
            {
                return;
            }

            // explicit null checks, not ??: Unity objects compare to null through their own
            // operator, which ?? bypasses
            var tab = panel.GetComponent<CorpseHealthTab>();
            if (tab == null)
            {
                tab = panel.gameObject.AddComponent<CorpseHealthTab>();
            }

            tab._panel = panel;
            tab.TearDown();

            var bot = BotOf(equipment, out var owner, out var killedId);
            if (LedgerDiagnostics.On)
            {
                var blood = bot != null ? Blood.PlateBloodManager.Get(bot.ProfileId) : null;
                LedgerDiagnostics.Log(
                    $"corpse open: owner={owner?.GetType().Name ?? "none"} killed={killedId ?? "-"} " +
                    $"bot={(bot != null ? OverlayHud.NameOf(bot) : "none")} " +
                    $"hits={(bot != null ? VictimLedger.HitsOf(bot.ProfileId).Count : 0)} " +
                    $"blood={(blood != null ? $"{blood.Cur:0}/{blood.Max:0}" : "none")} " +
                    $"opens on {OpeningTab}");
            }

            if (bot == null)
            {
                return; // a body placed by the map, or not a body: no tab
            }

            tab._bot = bot;
            if (!tab.BuildHeader())
            {
                tab._bot = null;
                return;
            }

            tab.Select(OpeningTab, false);

            if (LedgerDiagnostics.TakeCorpseShot(out var number))
            {
                tab._diag = number;
                LedgerDiagnostics.Run(tab.DiagnoseOpen());
            }
        }

        /// <summary>
        /// The search screen is closing — called before the game's own close runs, so
        /// that close finds the panel as the game left it: loot shown, its header back, no
        /// copy laid over anything.
        /// </summary>
        public static void OnClose(ComplexStashPanel panel)
        {
            var tab = panel != null ? panel.GetComponent<CorpseHealthTab>() : null;
            if (tab != null)
            {
                tab.TearDown();
            }
        }

        /// <summary>
        /// The bot this body was. A body knows only the profile it was made from; the
        /// player object stays registered with the world until the raid ends, so the
        /// profile finds it — health, inventory and skills as they were at death.
        /// Bodies the map places from a file never had a player, and have no tab.
        /// </summary>
        private static Player BotOf(InventoryEquipment equipment, out IItemOwner owner,
            out string id)
        {
            owner = equipment?.Parent?.GetOwner();
            id = (owner as CorpseItemController)?.KilledProfileID;
            if (string.IsNullOrEmpty(id))
            {
                return null;
            }

            var world = Singleton<GameWorld>.Instance;
            var player = world != null ? world.GetEverExistedPlayerByID(id) : null;
            return player != null && player.HealthController != null ? player : null;
        }

        // ------------------------------------------------------------------ header

        /// <summary>
        /// The pair of tabs in place of the game's header. Made from the header on first
        /// use and kept; laid out from it every time, since the panel is the game's.
        /// </summary>
        private bool BuildHeader()
        {
            var label = _panel._complexGridName;
            _vanillaHeader = label != null ? label.GetComponentInParent<ToggleEFT>(true) : null;
            if (_vanillaHeader == null)
            {
                LedgerDiagnostics.Log("corpse tab: the LOOT header is not a tab element; no tab");
                return false;
            }

            if (_lootTab == null)
            {
                _lootTab = MakeTab("PLATE_LootTab", "LOOT", false, null,
                    () => Select(Tab.Loot, true));
            }

            if (_healthTab == null)
            {
                _healthTab = MakeTab("PLATE_HealthTab", "HEALTH", true, HealthIcon(),
                    () => Select(Tab.Health, true));
            }

            PlaceTabs();
            _vanillaHeader.gameObject.SetActive(false);
            return true;
        }

        /// <param name="ownIcon">The tab carries a pictogram of its own, <paramref name="icon"/>;
        /// without one it shows none rather than the loot tab's box.</param>
        private ToggleEFT MakeTab(string name, string key, bool ownIcon, Sprite icon,
            Action onClick)
        {
            var go = Instantiate(_vanillaHeader.gameObject, _vanillaHeader.transform.parent, false);
            go.name = name;
            var toggle = go.GetComponent<ToggleEFT>();

            // a copy of a grouped toggle would join the original's group and switch it
            toggle._toggleGroup = null;

            // The element's click surface — a graphic that draws nothing — ships switched
            // off on this header, which the game never lets anyone click, and every image
            // and caption inside it has raycastTarget off. With it off nothing in the tab
            // is a raycast target: the second raid's click dissection listed the backdrop,
            // the stripes and the caption under the pointer, all target=False, and the
            // event system found nothing there. Switched on, the tab takes hover, press
            // and click the way any of the game's toggles does.
            var surface = go.GetComponent<Graphic>();
            if (surface == null)
            {
                surface = go.AddComponent<NonDrawingGraphic>();
            }

            surface.enabled = true;
            surface.raycastTarget = true;

            // the element's own localiser sets every state's label: one key, upper case, as
            // the game writes its tab captions
            var caption = go.GetComponentInChildren<LocalizedText>(true);
            if (caption != null)
            {
                caption._stringCase = EStringCase.Upper;
                caption.LocalizationKey = key;
            }
            else
            {
                foreach (var t in go.GetComponentsInChildren<TextMeshProUGUI>(true))
                {
                    t.text = key.Localized(EStringCase.Upper);
                }
            }

            if (ownIcon)
            {
                SetIcon(go, icon);
            }

            SizeIcons(go);
            FitCaption(go, caption);
            Clickable(go).Handler = onClick;
            return toggle;
        }

        /// <summary>
        /// The element sizes its caption for the word the game put in it. A longer word —
        /// HEALTH in some languages — gets the room it needs, and the tab grows by as much.
        /// </summary>
        private static void FitCaption(GameObject tab, LocalizedText caption)
        {
            var node = caption != null ? caption.transform as RectTransform : null;
            if (node == null)
            {
                return;
            }

            var widest = 0f;
            foreach (var t in node.GetComponentsInChildren<TMP_Text>(true))
            {
                widest = Mathf.Max(widest, t.GetPreferredValues(t.text).x);
            }

            var extra = widest - node.rect.width;
            if (extra <= 0f)
            {
                return;
            }

            var element = node.GetComponent<LayoutElement>();
            if (element != null)
            {
                element.minWidth = Mathf.Max(element.minWidth, widest);
                element.preferredWidth = Mathf.Max(element.preferredWidth, widest);
            }

            node.sizeDelta += new Vector2(extra, 0f);
            var root = (RectTransform)tab.transform;
            root.sizeDelta += new Vector2(extra, 0f);
            var rootElement = root.GetComponent<LayoutElement>();
            if (rootElement != null && rootElement.preferredWidth > 0f)
            {
                rootElement.preferredWidth += extra;
            }
        }

        /// <summary>
        /// Every state's pictogram on the copy, swapped for <paramref name="icon"/>; with no
        /// icon the pictogram slot goes, and the caption moves up into it.
        /// </summary>
        private static void SetIcon(GameObject tab, Sprite icon)
        {
            var node = tab.transform.Find("Icon");
            if (node == null)
            {
                return;
            }

            if (icon == null)
            {
                node.gameObject.SetActive(false);
                return;
            }

            foreach (var image in node.GetComponentsInChildren<Image>(true))
            {
                image.sprite = icon;
                image.preserveAspect = true;
            }
        }

        /// <summary>
        /// The element's on-state pictogram ships with a zero-size rectangle; the game
        /// never shows this element switched on, so nothing ever sized it. Each state's
        /// pictogram gets the size of the largest one beside it.
        /// </summary>
        private static void SizeIcons(GameObject tab)
        {
            var node = tab.transform.Find("Icon");
            if (node == null)
            {
                return;
            }

            var size = Vector2.zero;
            var images = node.GetComponentsInChildren<Image>(true);
            foreach (var image in images)
            {
                var s = image.rectTransform.sizeDelta;
                if (s.x * s.y > size.x * size.y)
                {
                    size = s;
                }
            }

            if (size == Vector2.zero)
            {
                return;
            }

            foreach (var image in images)
            {
                var r = image.rectTransform;
                if (r.anchorMin == r.anchorMax && r.sizeDelta == Vector2.zero)
                {
                    r.sizeDelta = size;
                }
            }
        }

        /// <summary>
        /// The pictogram of the inventory screen's own HEALTH tab, the one along the top.
        /// Its icon is the small image on that tab other than the backdrop the tab swaps on
        /// hover — by name when the prefab names it, else the smallest square-ish one.
        /// Found once; without it the tab stays with the element's own pictogram hidden.
        /// </summary>
        private Sprite HealthIcon()
        {
            if (_healthIcon != null)
            {
                return _healthIcon;
            }

            try
            {
                var screen = _panel.GetComponentInParent<InventoryScreen>(true);
                var tabs = screen != null ? screen._tabDictionary : null;
                if (tabs == null || !tabs.TryGetValue(EInventoryTab.Health, out var tab) || tab == null)
                {
                    _healthIconSource = "no inventory HEALTH tab above the panel";
                    return null;
                }

                Image best = null;
                var bestNamed = false;
                var bestArea = float.MaxValue;
                foreach (var image in tab.GetComponentsInChildren<Image>(true))
                {
                    if (image == null || image.sprite == null || image == tab._targetImage)
                    {
                        continue;
                    }

                    var size = image.rectTransform.rect.size;
                    var area = size.x * size.y;
                    var squareish = size.x > 0f && size.y > 0f &&
                                    size.x / size.y > 0.5f && size.x / size.y < 2f;
                    var named = image.name.IndexOf("icon", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!named && !squareish)
                    {
                        continue;
                    }

                    if ((named && !bestNamed) || (named == bestNamed && area < bestArea))
                    {
                        best = image;
                        bestNamed = named;
                        bestArea = area;
                    }
                }

                _healthIcon = best != null ? best.sprite : null;
                _healthIconSource = best != null
                    ? $"{LedgerDiagnostics.Where(best.gameObject)} sprite \"{best.sprite.name}\""
                    : "no image on the inventory HEALTH tab looked like an icon";
            }
            catch (Exception ex)
            {
                _healthIconSource = "lookup failed: " + ex.Message;
            }

            return _healthIcon;
        }

        /// <summary>Both tabs where the game's header is, side by side.</summary>
        private void PlaceTabs()
        {
            var header = (RectTransform)_vanillaHeader.transform;
            var row = new[]
            {
                (RectTransform)_lootTab.transform,
                (RectTransform)_healthTab.transform,
            };
            foreach (var r in row)
            {
                r.anchorMin = header.anchorMin;
                r.anchorMax = header.anchorMax;
                r.pivot = header.pivot;
                r.localScale = header.localScale;
            }

            row[0].anchoredPosition = header.anchoredPosition;
            for (var i = 1; i < row.Length; i++)
            {
                var before = row[i - 1];
                row[i].anchoredPosition = before.anchoredPosition + new Vector2(
                    before.rect.width * (1f - header.pivot.x) + TabGap +
                    row[i].rect.width * header.pivot.x, 0f);
            }
        }

        // ------------------------------------------------------------------ switching

        private void Select(Tab tab, bool byPlayer)
        {
            if (_bot == null || _panel == null)
            {
                return;
            }

            if (tab == Tab.Health && EnsureView() == null)
            {
                tab = Tab.Loot;
            }

            _tab = tab;
            var health = tab == Tab.Health;

            // only the loot itself goes: the scroll view's frame and backdrop stay, and the
            // copy sits on them the way the loot did
            SetActive(_panel._lootPanel, !health);
            if (_view != null)
            {
                _view.gameObject.SetActive(health);
            }

            _lootTab.Show(health ? ToggleEFT.EToggleState.Off : ToggleEFT.EToggleState.On);
            _healthTab.Show(health ? ToggleEFT.EToggleState.On : ToggleEFT.EToggleState.Off);

            if (byPlayer && _diag > 0 && !_photographed.Contains(tab))
            {
                LedgerDiagnostics.Run(DiagnoseTab(tab));
            }
        }

        /// <summary>
        /// The widget copy, made on first use. The game's own instance — the one its
        /// Health tab shows the player in — is the template; the copy is shown with the
        /// bot's controller, inventory and skills and the ledger's history.
        /// </summary>
        private InventoryScreenHealthPanel EnsureView()
        {
            if (_view != null)
            {
                return _view;
            }

            try
            {
                var items = _panel.GetComponentInParent<ItemsPanel>(true);
                var template = items != null ? items._healthPanel : null;
                var area = _panel._complexPanel != null
                    ? (RectTransform)_panel._complexPanel.transform
                    : null;
                if (template == null || area == null)
                {
                    Plugin.Log.LogWarning("[PLATE] Corpse tab: no health widget to copy");
                    return null;
                }

                var natural = ((RectTransform)template.transform).rect.size;
                _view = Instantiate(template, area, false);
                _view.gameObject.name = "PLATE_CorpseHealth";
                WidgetCopy.StripMod(_view.gameObject);
                Fit((RectTransform)_view.transform, area, natural);

                var history = CorpseDamageHistory.HasAny(_bot.ProfileId)
                    ? CorpseDamageHistory.Build(_bot.ProfileId)
                    : null;
                _view.Show(_bot.HealthController, _bot.Inventory, _bot.Skills, history);

                // the body-part bars accept medicine dropped on them, applied to whoever's
                // controller the widget holds — here a dead bot's. Disabled, so the event
                // system skips them: a medkit dragged onto a corpse's leg stays in the bag
                foreach (var button in _view.GetComponentsInChildren<HealthBarButton>(true))
                {
                    button.enabled = false;
                }

                return _view;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"[PLATE] Corpse tab: health view failed: {ex}");
                DestroyView();
                return null;
            }
        }

        /// <summary>
        /// The copy is laid over the loot area and kept out of its layout. Scaled down to
        /// fit — the widget was drawn for half the screen and gets a third — never up; and
        /// started below the header when the header sits inside the area.
        /// </summary>
        private void Fit(RectTransform view, RectTransform area, Vector2 natural)
        {
            var ignore = view.GetComponent<LayoutElement>();
            if (ignore == null)
            {
                ignore = view.gameObject.AddComponent<LayoutElement>();
            }

            ignore.ignoreLayout = true;

            var top = 0f;
            var header = _vanillaHeader != null ? (RectTransform)_vanillaHeader.transform : null;
            if (header != null)
            {
                var areaCorners = new Vector3[4];
                var headerCorners = new Vector3[4];
                area.GetWorldCorners(areaCorners);
                header.GetWorldCorners(headerCorners);
                var areaTop = areaCorners[1].y;
                var headerBottom = headerCorners[0].y;
                var scaleY = Mathf.Abs(area.lossyScale.y) > 1e-6f ? area.lossyScale.y : 1f;
                if (headerBottom < areaTop && headerBottom > areaCorners[0].y)
                {
                    top = (areaTop - headerBottom) / scaleY;
                }
            }

            _natural = natural;
            _scale = FitInto(view, area, natural, top);
            _inset = top;
        }

        /// <summary>
        /// A widget copy laid in <paramref name="area"/>, <paramref name="top"/> units below
        /// its top edge, centred, at its natural size scaled down to fit and never up. The
        /// kill list lays its copy the same way. Returns the scale.
        /// </summary>
        internal static float FitInto(RectTransform view, RectTransform area, Vector2 natural, float top)
        {
            var room = area.rect.size - new Vector2(0f, top);
            var scale = 1f;
            if (natural.x > 0f && natural.y > 0f && room.x > 0f && room.y > 0f)
            {
                scale = Mathf.Min(1f, Mathf.Min(room.x / natural.x, room.y / natural.y));
            }

            view.anchorMin = new Vector2(0.5f, 1f);
            view.anchorMax = new Vector2(0.5f, 1f);
            view.pivot = new Vector2(0.5f, 1f);
            view.sizeDelta = natural;
            view.anchoredPosition = new Vector2(0f, -top);
            view.localScale = new Vector3(scale, scale, 1f);
            view.SetAsLastSibling();
            return scale;
        }

        /// <summary>Back to the game's own state: loot shown, its header back, no copy.</summary>
        private void TearDown()
        {
            DestroyView();

            if (_panel != null)
            {
                SetActive(_panel._lootPanel, true);
            }

            if (_lootTab != null)
            {
                _lootTab.gameObject.SetActive(false);
            }

            if (_healthTab != null)
            {
                _healthTab.gameObject.SetActive(false);
            }

            if (_vanillaHeader != null)
            {
                _vanillaHeader.gameObject.SetActive(true);
            }

            _bot = null;
            _tab = Tab.Loot;
            _diag = 0;
            _photographed.Clear();
        }

        private void DestroyView()
        {
            if (_view == null)
            {
                _view = null;
                return;
            }

            try
            {
                _view.Close(); // drops its subscriptions to the bot's health controller
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[PLATE] Corpse tab: closing the health view: {ex.Message}");
            }

            Destroy(_view.gameObject);
            _view = null;
        }

        private void OnDestroy()
        {
            DestroyView();
        }

        private static void SetActive(Transform t, bool active)
        {
            if (t != null && t.gameObject.activeSelf != active)
            {
                t.gameObject.SetActive(active);
            }
        }

        private static TabClick Clickable(GameObject go)
        {
            var click = go.GetComponent<TabClick>();
            return click != null ? click : go.AddComponent<TabClick>();
        }

        /// <summary>
        /// With `Corpse tab diagnostics` on, every press over the panel is dissected — what
        /// the event system would hand it to, and why each graphic under the pointer did or
        /// did not take it. The clicks themselves come only through the event system: the
        /// mouse poller that stood in while the copies' click surface was switched off (see
        /// MakeTab) went once a raid showed every click arriving there.
        /// </summary>
        private void Update()
        {
            if (!LedgerDiagnostics.On || _bot == null || _lootTab == null ||
                _healthTab == null || !Input.GetMouseButtonDown(0))
            {
                return;
            }

            LedgerDiagnostics.Click(Input.mousePosition, _panel,
                (RectTransform)_lootTab.transform, (RectTransform)_healthTab.transform,
                TabUnderPointer()?.ToString() ?? "none");
        }

        private Tab? TabUnderPointer()
        {
            var cam = LedgerDiagnostics.CameraOf(_panel);
            var pointer = (Vector2)Input.mousePosition;
            if (Under(_healthTab, pointer, cam))
            {
                return Tab.Health;
            }

            if (Under(_lootTab, pointer, cam))
            {
                return Tab.Loot;
            }

            return null;
        }

        private static bool Under(ToggleEFT tab, Vector2 pointer, Camera cam)
        {
            return tab != null && tab.gameObject.activeInHierarchy &&
                   RectTransformUtility.RectangleContainsScreenPoint(
                       (RectTransform)tab.transform, pointer, cam);
        }

        // ------------------------------------------------------------------ diagnostics

        private bool Alive => _panel != null && _bot != null && _panel.gameObject.activeInHierarchy;

        /// <summary>
        /// One body as it opens (`Corpse tab diagnostics`): the panel's layout, where the
        /// two tabs landed and whether a click on each reaches its handler, and a
        /// photograph of the tab it opened on. The other tab is measured and photographed
        /// when the player switches to it — nothing is switched on the player's behalf.
        /// </summary>
        private IEnumerator DiagnoseOpen()
        {
            yield return LedgerDiagnostics.Settle();
            if (!Alive)
            {
                LedgerDiagnostics.Log($"corpse {_diag}: closed before it could be measured");
                yield break;
            }

            var items = _panel.GetComponentInParent<ItemsPanel>(true);
            LedgerDiagnostics.DumpLayoutOnce(
                ("search panel (ComplexStashPanel)", _panel.transform, 3),
                ("health widget template (ItemsPanel._healthPanel)",
                    items != null && items._healthPanel != null ? items._healthPanel.transform : null, 2));
            LogHeader();

            var routine = DiagnoseTab(_tab);
            while (routine.MoveNext())
            {
                yield return routine.Current;
            }
        }

        /// <summary>The tab now showing, measured and photographed once per body.</summary>
        private IEnumerator DiagnoseTab(Tab tab)
        {
            _photographed.Add(tab);
            for (var i = 0; i < LedgerDiagnostics.Frames; i++)
            {
                yield return null;
            }

            if (!Alive || _tab != tab)
            {
                yield break;
            }

            LogTab(tab);
            if (tab == Tab.Health && _view != null)
            {
                // the widget's own measurements, its photograph and a hit tooltip's
                var widget = LedgerDiagnostics.Widget(_view, $"corpse{_diag}-Health", true);
                while (widget.MoveNext())
                {
                    yield return widget.Current;
                }
            }
            else
            {
                LedgerDiagnostics.Photograph($"corpse{_diag}-{tab}");
            }
        }

        private void LogHeader()
        {
            LedgerDiagnostics.Log(
                $"corpse {_diag}: {LedgerDiagnostics.CanvasOf(_panel)}; screen {Screen.width}x{Screen.height}");
            LedgerDiagnostics.Log(
                $"  game header {LedgerDiagnostics.ScreenRect(_vanillaHeader != null ? (RectTransform)_vanillaHeader.transform : null)}");
            LedgerDiagnostics.Log($"  HEALTH pictogram: {_healthIconSource}");
            if (_healthTab != null)
            {
                LedgerDiagnostics.Log(
                    $"  canvases above HEALTH: {LedgerDiagnostics.CanvasChain(_healthTab.transform)}");
            }
            LogTabElement("LOOT", _lootTab);
            LogTabElement("HEALTH", _healthTab);
        }

        private static void LogTabElement(string name, ToggleEFT tab)
        {
            if (tab == null)
            {
                LedgerDiagnostics.Log($"  {name} tab: none");
                return;
            }

            var rect = (RectTransform)tab.transform;
            var caption = tab.GetComponentInChildren<LocalizedText>(true);
            LedgerDiagnostics.Log(
                $"  {name} tab {LedgerDiagnostics.ScreenRect(rect)} on={tab.IsOn} " +
                $"caption \"{(caption != null ? caption.FormattedText : "-")}\"");
            LedgerDiagnostics.Log(
                $"  click on {name}: {LedgerDiagnostics.Probe(LedgerDiagnostics.Center(rect), tab.transform)}");
        }

        private void LogTab(Tab tab)
        {
            LedgerDiagnostics.Log(
                $"corpse {_diag}: {tab} shown; loot active={Active(_panel._lootPanel)} " +
                $"scroll view active={Active(_panel._containersPanel != null ? _panel._containersPanel.transform : null)} " +
                $"copy active={Active(_view != null ? _view.transform : null)}");

            var area = _panel._complexPanel != null ? (RectTransform)_panel._complexPanel.transform : null;
            LedgerDiagnostics.Log($"  area (_complexPanel) {LedgerDiagnostics.ScreenRect(area)}");
            if (tab == Tab.Health && _view != null)
            {
                var view = (RectTransform)_view.transform;
                LedgerDiagnostics.Log(
                    $"  copy {LedgerDiagnostics.ScreenRect(view)} natural {_natural} scale {_scale:0.###} " +
                    $"header inset {_inset:0.#}");
            }

            LogTabElement("LOOT", _lootTab);
            LogTabElement("HEALTH", _healthTab);
        }

        private static string Active(Transform t)
        {
            return t == null ? "none" : t.gameObject.activeInHierarchy ? "yes" : "no";
        }

        /// <summary>A tab's click, as an action.</summary>
        internal sealed class TabClick : MonoBehaviour, IPointerClickHandler
        {
            public Action Handler;

            public void OnPointerClick(PointerEventData eventData)
            {
                if (eventData != null && eventData.button != PointerEventData.InputButton.Left)
                {
                    return;
                }

                // whether the event system ever delivers a click here is exactly what the
                // first raids could not tell
                LedgerDiagnostics.Log($"tab click arrived through the event system: {name}");
                try
                {
                    Handler?.Invoke();
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError($"[PLATE] Corpse tab: {ex.Message}");
                }
            }
        }
    }
}
