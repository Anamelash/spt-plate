using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using EFT.UI;
using EFT.UI.Health;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace PLATE.Client.Overlay
{
    /// <summary>
    /// Instruments the hit ledger and the two screens it draws on (`Corpse tab
    /// diagnostics`, section 6).
    ///
    /// A raid is the only place these screens exist, and a raid is expensive: so one raid
    /// has to bring back everything needed to judge them. What the recorder wrote, hit by
    /// hit; whether the blood books close at every death; where on screen each piece of
    /// the corpse tab ended up, and what a click at the middle of each one would actually
    /// land on; what every hit tooltip was rewritten to; and photographs of both tabs and
    /// of a tooltip, so the layout is judged by looking rather than by reasoning about
    /// numbers.
    ///
    /// Everything goes into `ledger-diag.log` and `ledger-diag/` next to the plugin,
    /// buffered and flushed once a second, like the event journal.
    /// </summary>
    internal static class LedgerDiagnostics
    {
        private const string FileName = "ledger-diag.log";
        private const string ShotFolder = "ledger-diag";

        /// <summary>Bodies photographed per game: enough to compare two, not a disk full.</summary>
        private const int CorpsesToPhotograph = 2;

        /// <summary>The inventory screen fades and lays itself out over a few frames;
        /// measuring or photographing before that measures the animation.</summary>
        private const float SettleSec = 0.6f;

        /// <summary>Frames between switching a tab and measuring it: one for the layout
        /// rebuild, one for the canvas to draw it.</summary>
        private const int LayoutFrames = 2;

        private static readonly List<string> Buffer = new List<string>();
        private static string _dir;
        private static float _nextFlush;
        private static int _corpsesPhotographed;
        private static int _raid = 1;
        private static bool _selfPhotographed;
        private static bool _selfHitPhotographed;
        private static readonly HashSet<string> Dumped = new HashSet<string>();
        private static Runner _runner;

        public static bool On => PlateClientConfig.CorpseTabDiagnostics.Value;

        // ------------------------------------------------------------------ journal

        public static void Log(string line)
        {
            if (!On)
            {
                return;
            }

            Buffer.Add($"[{DateTime.Now:HH:mm:ss.f}] {line}");
        }

        public static void FlushTick(float now)
        {
            if (now < _nextFlush)
            {
                return;
            }

            _nextFlush = now + 1f;
            Flush();
        }

        public static void Flush()
        {
            if (Buffer.Count == 0)
            {
                return;
            }

            try
            {
                var dir = Dir();
                File.AppendAllLines(Path.Combine(dir, FileName), Buffer);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"[PLATE] ledger diagnostics write failed: {ex.Message}");
            }

            Buffer.Clear();
        }

        /// <summary>A folder under ledger-diag/, created.</summary>
        internal static string Folder(string name)
        {
            var dir = Path.Combine(Dir(), ShotFolder, name);
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static string Dir()
        {
            if (_dir != null)
            {
                return _dir;
            }

            var dir = Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location);
            if (string.IsNullOrEmpty(dir))
            {
                dir = Path.Combine(BepInEx.Paths.PluginPath, "PLATE");
            }

            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, FileName),
                $"{Environment.NewLine}===== session {DateTime.Now:yyyy-MM-dd HH:mm:ss} " +
                $"(PLATE {Plugin.Version}) screen {Screen.width}x{Screen.height} ====={Environment.NewLine}");
            _dir = dir;
            return dir;
        }

        // ------------------------------------------------------------------ recorder

        public static void Hit(string victim, VictimLedger.Hit hit, string damageType)
        {
            if (!On)
            {
                return;
            }

            Log($"hit {victim} {hit.Part} {VictimLedger.Line(hit)} | type={damageType} " +
                $"src={hit.SourceId ?? "-"} chain={hit.ChainId ?? "-"} " +
                $"volley={(hit.Volley > 0 ? "#" + hit.Volley : "-")} by={hit.AggressorId ?? "-"} " +
                $"role={hit.Role} kind={LedgerFormat.KindOf(hit)} organ={hit.Organ} " +
                $"armour={(hit.Armour == null ? "-" : string.Join(",", hit.Armour.ConvertAll(l => (l.Slot ?? "?") + ":" + l.Loss.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)).ToArray()))} " +
                $"stamina={(hit.HasStamina ? hit.StaminaLoss.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) : "-")} " +
                $"overflow={(hit.OverflowOut ? "out" : VictimLedger.IsOverflow(hit) ? "in" : "-")}");
        }

        /// <summary>
        /// The debuffs one delivery put on its records, once everything that reacts to the
        /// hit has run — a line of its own, because the hit's line is written before them.
        /// </summary>
        public static void Effects(string victim, string profileId,
            IReadOnlyDictionary<int, HitEffect> before)
        {
            if (!On || before == null)
            {
                return;
            }

            foreach (var h in VictimLedger.HitsOf(profileId))
            {
                if (before.TryGetValue(h.Seq, out var was) && h.Effects != was)
                {
                    Log($"effects {victim} #{h.Seq} {h.Part} effects={h.Effects.ToString().Replace(", ", "|")}");
                }
            }
        }

        public static void Death(string victim, string profileId, string how)
        {
            if (!On)
            {
                return;
            }

            Log($"death {victim}: {how}");
            foreach (var line in VictimLedger.Summary(profileId))
            {
                Log("  " + line);
            }

            var s = Blood.PlateBloodManager.Get(profileId);
            Log("  blood: " + (s == null
                ? "not tracked"
                : BloodAudit(s.LostExternalMl, s.LostInternalMl, s.Cur, s.Max)));
        }

        /// <summary>
        /// Whether the per-part books close: what the parts lost against how far the
        /// volume fell. A difference is not by itself a fault — regeneration, a
        /// transfusion, a volume restored from the profile or the death-disabled pin all
        /// move the volume without a part losing anything — but its size says which.
        /// </summary>
        internal static string BloodAudit(IReadOnlyList<float> external,
            IReadOnlyList<float> internalMl, float cur, float max)
        {
            double ext = 0, inner = 0;
            foreach (var ml in external)
            {
                ext += ml;
            }

            foreach (var ml in internalMl)
            {
                inner += ml;
            }

            var lost = ext + inner;
            var drop = max - cur;
            return string.Format(CultureInfo.InvariantCulture,
                "{0:0}/{1:0} ml; lost by part {2:0.0} (ext {3:0.0}, int {4:0.0}) vs volume " +
                "drop {5:0.0}, diff {6:0.0}", cur, max, lost, ext, inner, drop, drop - lost);
        }

        /// <summary>The raid's totals, written before the ledger is cleared.</summary>
        public static void RaidEnd()
        {
            if (On)
            {
                int victims = 0, hits = 0, impact = 0, blocked = 0, blockedArmor = 0, babt = 0,
                    lethal = 0, bled = 0, dropped = 0;
                foreach (var kv in VictimLedger.All)
                {
                    victims++;
                    dropped += kv.Value.Dropped;
                    if (kv.Value.LethalHit != null)
                    {
                        lethal++;
                    }

                    if (kv.Value.Exsanguinated)
                    {
                        bled++;
                    }

                    foreach (var h in kv.Value.Hits)
                    {
                        hits++;
                        if (h.HasImpact) impact++;
                        if (h.Blocked) blocked++;
                        if (h.Blocked && h.ArmorLoss > 0f) blockedArmor++;
                        if (h.HasBabt) babt++;
                    }
                }

                Log($"raid {_raid} summary: {victims} victims, {hits} hits ({impact} with impact, " +
                    $"{blocked} blocked of which {blockedArmor} cost armor, {babt} with BABT split), " +
                    $"{lethal} killed by a hit, {bled} bled out, {dropped} dropped by the cap");
                foreach (var line in PatchStats.Report())
                {
                    if (line.Contains("ledger:") || line.Contains("BulletDegradePostfix") ||
                        line.Contains("ArmorApplyDamagePostfix"))
                    {
                        Log("  " + line.Trim());
                    }
                }
            }

            Flush();
            _raid++;
            _selfPhotographed = false;
            _selfHitPhotographed = false;
        }

        // ------------------------------------------------------------------ screens

        /// <summary>Whether this body gets photographed; counts it if so.</summary>
        public static bool TakeCorpseShot(out int number)
        {
            number = _corpsesPhotographed + 1;
            if (!On || _corpsesPhotographed >= CorpsesToPhotograph)
            {
                return false;
            }

            _corpsesPhotographed++;
            return true;
        }

        /// <summary>
        /// Whether the player's own tab gets photographed: once a raid as first opened,
        /// and once more the first time it opens with hits on record — the first shows
        /// where the block sits, the second whether the icons and tooltips came out.
        /// </summary>
        public static bool TakeSelfShot(bool withHits)
        {
            if (!On)
            {
                return false;
            }

            if (withHits && !_selfHitPhotographed)
            {
                _selfHitPhotographed = true;
                _selfPhotographed = true;
                return true;
            }

            if (!_selfPhotographed)
            {
                _selfPhotographed = true;
                return true;
            }

            return false;
        }

        public static int Raid => _raid;

        public static CustomYieldInstruction Settle()
        {
            return new WaitForSecondsRealtime(SettleSec);
        }

        /// <summary>Frames to wait after switching a tab: <see cref="LayoutFrames"/>.</summary>
        public static int Frames => LayoutFrames;

        /// <summary>
        /// One health widget, measured and (optionally) photographed: where it is, where
        /// the ledger block sits and what text it covers, which hit icons were drawn, and
        /// — with a photograph — the first icon's tooltip opened by a simulated hover.
        /// Used for the player's own tab and for the corpse tab's copy alike.
        /// </summary>
        public static IEnumerator Widget(InventoryScreenHealthPanel panel, string tag,
            bool photograph, bool settle = false)
        {
            if (settle)
            {
                yield return Settle();
            }

            if (panel == null || !panel.gameObject.activeInHierarchy)
            {
                Log($"widget {tag}: closed before it could be measured");
                yield break;
            }

            DumpLayoutOnce(("health widget", panel.transform, 4));

            var silhouette = panel._silhouette != null
                ? panel._silhouette.transform as RectTransform
                : null;
            Log($"widget {tag}: {ScreenRect(panel.transform as RectTransform)} " +
                $"{CanvasOf(panel)}; silhouette {ScreenRect(silhouette)}");

            // the extras: where each sits, what it covers, and whether the pointer reaches it
            var checkbox = panel.transform.Find(LedgerCheckbox.DetailsName);
            var legendBox = panel.transform.Find(LedgerCheckbox.LegendName);
            var blood = LedgerWidgetExtras.BloodSurface(panel);
            var health = LedgerWidgetExtras.HealthSurface(panel);
            foreach (var (name, go) in new[]
                     {
                         ("details checkbox", checkbox != null ? checkbox.gameObject : null),
                         ("legend checkbox", legendBox != null ? legendBox.gameObject : null),
                         ("blood tooltip surface", blood),
                         ("health tooltip surface", health),
                         ("legend block", LedgerWidgetExtras.LegendBlock(panel)),
                     })
            {
                var rect = go != null ? go.transform as RectTransform : null;
                Log($"  {name} {ScreenRect(rect)} active={(go != null && go.activeInHierarchy)}" +
                    (rect != null && go.activeInHierarchy
                        ? $"; covers: {Overlaps(rect, panel.transform)}; probe: {Probe(Center(rect))}"
                        : ""));
            }

            Log($"  blood tooltip: {Oneline(blood != null ? Owner(panel, LedgerWidgetExtras.BloodText) : null)}");
            Log($"  health tooltip: {Oneline(health != null ? Owner(panel, p => LedgerWidgetExtras.TotalsText(p?.Id)) : null)}");

            Log($"  hit icons {Icons(panel, out var first)}");
            if (!photograph)
            {
                yield break;
            }

            Photograph(tag);
            for (var i = 0; i < LayoutFrames; i++)
            {
                yield return null;
            }

            if (first == null || panel == null || !panel.gameObject.activeInHierarchy)
            {
                yield break;
            }

            Hover(first, true);
            for (var i = 0; i < LayoutFrames; i++)
            {
                yield return null;
            }

            Photograph(tag + "-tooltip");
            TooltipLayout(tag);
            yield return null;
            Hover(first, false);

            // the two readout tooltips, the same way
            foreach (var (name, surface) in new[]
                     {
                         ("blood", LedgerWidgetExtras.BloodSurface(panel)),
                         ("totals", LedgerWidgetExtras.HealthSurface(panel)),
                     })
            {
                if (surface == null || !surface.activeInHierarchy || panel == null ||
                    !panel.gameObject.activeInHierarchy)
                {
                    continue;
                }

                Hover(surface, true);
                for (var i = 0; i < LayoutFrames; i++)
                {
                    yield return null;
                }

                Photograph(tag + "-" + name);
                yield return null;
                Hover(surface, false);
            }
        }

        /// <summary>
        /// The open tooltip's columns, planned against drawn: for every <c>&lt;pos&gt;</c> the
        /// formatter wrote, the x of the first element after it as TextMeshPro laid it out,
        /// in em of the label's size. A column that drifts by more than a tenth of an em is
        /// named — the alignment complaint of raid 2026-10-14, answered with numbers.
        /// </summary>
        private static void TooltipLayout(string tag)
        {
            try
            {
                var tooltip = ItemUiContext.Instance != null ? ItemUiContext.Instance.Tooltip : null;
                var label = tooltip != null ? tooltip._label : null;
                if (label == null || string.IsNullOrEmpty(label.text) || !(label.fontSize > 0f))
                {
                    Log($"layout {tag}: no tooltip label");
                    return;
                }

                label.ForceMeshUpdate();
                var info = label.textInfo;
                var left = label.rectTransform.rect.xMin + label.margin.x;
                var worst = 0f;
                var sb = new StringBuilder();
                foreach (var stop in PlannedStops(label.text))
                {
                    if (stop.Element >= info.characterCount)
                    {
                        continue;
                    }

                    var drawn = (info.characterInfo[stop.Element].origin - left) / label.fontSize;
                    var drift = drawn - stop.Em;
                    worst = Math.Max(worst, Math.Abs(drift));
                    if (Math.Abs(drift) > LayoutDriftEm)
                    {
                        sb.Append($" L{stop.Line}:{stop.Em.ToString("0.00", CultureInfo.InvariantCulture)}" +
                                  $"->{drawn.ToString("0.00", CultureInfo.InvariantCulture)}");
                    }
                }

                Log($"layout {tag}: size {label.fontSize:0.#}, worst drift " +
                    $"{worst.ToString("0.00", CultureInfo.InvariantCulture)} em" +
                    (sb.Length > 0 ? ";" + sb : "; every column where planned"));
            }
            catch (Exception ex)
            {
                Log($"layout {tag}: {ex.Message}");
            }
        }

        /// <summary>A drift above this, em, is a column out of place.</summary>
        private const float LayoutDriftEm = 0.1f;

        /// <summary>One <c>&lt;pos&gt;</c> of a rich text: its line, where it puts the next
        /// element, em, and that element's index as TextMeshPro counts them (every character
        /// of the source, line breaks included, a sprite as one, tags as none).</summary>
        internal struct PlannedStop
        {
            public int Line;
            public float Em;
            public int Element;
        }

        internal static List<PlannedStop> PlannedStops(string rich)
        {
            var stops = new List<PlannedStop>();
            if (string.IsNullOrEmpty(rich))
            {
                return stops;
            }

            var element = 0;
            var line = 0;
            for (var i = 0; i < rich.Length; i++)
            {
                var c = rich[i];
                if (c == '<')
                {
                    var end = rich.IndexOf('>', i);
                    if (end < 0)
                    {
                        break;
                    }

                    var tag = rich.Substring(i + 1, end - i - 1);
                    if (tag.StartsWith("pos=", StringComparison.Ordinal) && tag.EndsWith("em", StringComparison.Ordinal) &&
                        float.TryParse(tag.Substring(4, tag.Length - 6), NumberStyles.Float,
                            CultureInfo.InvariantCulture, out var em))
                    {
                        stops.Add(new PlannedStop { Line = line, Em = em, Element = element });
                    }
                    else if (tag.StartsWith("sprite", StringComparison.Ordinal))
                    {
                        element++;
                    }

                    i = end;
                    continue;
                }

                if (c == '\n')
                {
                    line++;
                }

                element++;
            }

            return stops;
        }

        /// <summary>Whose widget it is, as the extras know it — then a text built for them.</summary>
        private static string Owner(InventoryScreenHealthPanel panel, Func<LedgerSubject, string> build)
        {
            var checkbox = panel != null ? panel.GetComponentInChildren<LedgerCheckbox>(true) : null;
            var owner = checkbox != null ? checkbox.Owner : null;
            return owner != null ? build(owner) : null;
        }

        private static string Oneline(string text)
        {
            return text == null ? "-" : System.Text.RegularExpressions.Regex.Replace(text, "<[^>]*>", "")
                .Replace("\n", " / ");
        }

        public static void Run(IEnumerator routine)
        {
            if (_runner == null)
            {
                var go = new GameObject("PLATE_LedgerDiagnostics");
                UnityEngine.Object.DontDestroyOnLoad(go);
                _runner = go.AddComponent<Runner>();
            }

            _runner.StartCoroutine(Guard(routine));
        }

        /// <summary>A failing probe must not take anything else with it.</summary>
        private static IEnumerator Guard(IEnumerator routine)
        {
            while (true)
            {
                object current;
                try
                {
                    if (!routine.MoveNext())
                    {
                        yield break;
                    }

                    current = routine.Current;
                }
                catch (Exception ex)
                {
                    Log("diagnostics routine failed: " + ex);
                    yield break;
                }

                yield return current;
            }
        }

        /// <summary>The screen as it is at the end of this frame, into ledger-diag/.</summary>
        public static void Photograph(string name)
        {
            try
            {
                var dir = Path.Combine(Dir(), ShotFolder);
                Directory.CreateDirectory(dir);
                var file = Path.Combine(dir, $"{DateTime.Now:HHmmss}-{name}.png");
                ScreenCapture.CaptureScreenshot(file);
                Log($"screenshot {file}");
            }
            catch (Exception ex)
            {
                Log($"screenshot {name} failed: {ex.Message}");
            }
        }

        /// <summary>Hovers <paramref name="target"/> the way the pointer would, so its
        /// tooltip opens for a photograph; and leaves it again.</summary>
        public static void Hover(GameObject target, bool enter)
        {
            var es = EventSystem.current;
            if (target == null || es == null)
            {
                return;
            }

            var data = new PointerEventData(es) { position = Center(target.transform as RectTransform) };
            if (enter)
            {
                ExecuteEvents.Execute(target, data, ExecuteEvents.pointerEnterHandler);
            }
            else
            {
                ExecuteEvents.Execute(target, data, ExecuteEvents.pointerExitHandler);
            }
        }

        /// <summary>
        /// Where a rectangle is on screen, in pixels: <c>(x0,y0)-(x1,y1) WxH</c>, origin
        /// bottom-left as Unity counts it.
        /// </summary>
        public static string ScreenRect(RectTransform rect)
        {
            if (rect == null)
            {
                return "none";
            }

            var r = ScreenRectOf(rect);
            return string.Format(CultureInfo.InvariantCulture,
                "({0:0},{1:0})-({2:0},{3:0}) {4:0}x{5:0}{6}", r.xMin, r.yMin, r.xMax, r.yMax,
                r.width, r.height, rect.gameObject.activeInHierarchy ? "" : " (inactive)");
        }

        public static Rect ScreenRectOf(RectTransform rect)
        {
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            var cam = CameraOf(rect);
            var a = RectTransformUtility.WorldToScreenPoint(cam, corners[0]);
            var b = RectTransformUtility.WorldToScreenPoint(cam, corners[2]);
            return Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y),
                Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
        }

        public static Vector2 Center(RectTransform rect)
        {
            return rect == null ? Vector2.zero : ScreenRectOf(rect).center;
        }

        /// <summary>
        /// What a click at this point would hit: the topmost raycast target, and the
        /// object that would actually receive the click after the event bubbles up from
        /// it. "Our label is under something" reads straight off this line.
        /// </summary>
        public static string Probe(Vector2 screen)
        {
            var es = EventSystem.current;
            if (es == null)
            {
                return "no EventSystem";
            }

            var results = new List<RaycastResult>();
            es.RaycastAll(new PointerEventData(es) { position = screen }, results);
            if (results.Count == 0)
            {
                return string.Format(CultureInfo.InvariantCulture,
                    "at ({0:0},{1:0}): nothing", screen.x, screen.y);
            }

            var top = results[0].gameObject;
            var click = ExecuteEvents.GetEventHandler<IPointerClickHandler>(top);
            var next = string.Join(" ; ", results.Skip(1).Take(2)
                .Select(r => Where(r.gameObject)).ToArray());
            return string.Format(CultureInfo.InvariantCulture,
                "at ({0:0},{1:0}): top={2} click->{3} [{4} hits; then {5}]",
                screen.x, screen.y, Where(top), Where(click), results.Count,
                next.Length > 0 ? next : "-");
        }

        /// <summary>
        /// <see cref="Probe(Vector2)"/>, plus what on <paramref name="subject"/>'s own path
        /// up the hierarchy keeps it from being clicked: a canvas group that blocks no
        /// raycasts, is not interactable or is invisible. A disabled toggle element sets
        /// exactly that on itself, and it read as "nothing there" until this said why.
        /// </summary>
        public static string Probe(Vector2 screen, Transform subject)
        {
            return Probe(screen) + " | blocked by: " + Blockers(subject);
        }

        public static string Blockers(Transform subject)
        {
            var found = new List<string>();
            for (var t = subject; t != null; t = t.parent)
            {
                foreach (var group in t.GetComponents<CanvasGroup>())
                {
                    if (group == null || !group.enabled)
                    {
                        continue;
                    }

                    if (!group.blocksRaycasts || !group.interactable || group.alpha <= 0f)
                    {
                        found.Add(string.Format(CultureInfo.InvariantCulture,
                            "{0}(raycasts={1} interactable={2} alpha={3:0.##})", t.name,
                            group.blocksRaycasts, group.interactable, group.alpha));
                    }

                    if (group.ignoreParentGroups)
                    {
                        return found.Count == 0 ? "nothing" : string.Join(" ; ", found.ToArray());
                    }
                }
            }

            return found.Count == 0 ? "nothing" : string.Join(" ; ", found.ToArray());
        }

        /// <summary>The last three names on an object's path — enough to find it in the dump.</summary>
        public static string Where(GameObject go)
        {
            if (go == null)
            {
                return "none";
            }

            var names = new List<string>();
            for (var t = go.transform; t != null && names.Count < 3; t = t.parent)
            {
                names.Insert(0, t.name);
            }

            return string.Join("/", names.ToArray());
        }

        /// <summary>
        /// Every piece of text inside <paramref name="scope"/> that the block's rectangle
        /// lies on top of — the one question about placing text over a widget nobody
        /// here has seen.
        /// </summary>
        public static string Overlaps(RectTransform block, Transform scope)
        {
            if (block == null || scope == null)
            {
                return "-";
            }

            var mine = ScreenRectOf(block);
            var hits = new List<string>();
            foreach (var text in scope.GetComponentsInChildren<TMP_Text>(false))
            {
                if (text == null || text.transform == block ||
                    text.transform.IsChildOf(block) || string.IsNullOrEmpty(text.text))
                {
                    continue;
                }

                if (ScreenRectOf(text.rectTransform).Overlaps(mine))
                {
                    hits.Add($"{Where(text.gameObject)} \"{Short(text.text)}\"");
                }
            }

            return hits.Count == 0 ? "none" : string.Join(" ; ", hits.ToArray());
        }

        /// <summary>The hit icons a health widget actually drew, by body part.</summary>
        public static string Icons(Component widget, out GameObject first)
        {
            first = null;
            if (widget == null)
            {
                return "-";
            }

            var parts = new List<string>();
            foreach (var icon in widget.GetComponentsInChildren<DamageIcon>(false))
            {
                if (first == null)
                {
                    first = icon.gameObject;
                }

                var panel = icon.transform.parent;
                parts.Add(panel != null && panel.parent != null ? panel.parent.name : "?");
            }

            return parts.Count == 0
                ? "none drawn"
                : $"{parts.Count}: " + string.Join(", ", parts.ToArray());
        }

        public static string CanvasOf(Component c)
        {
            var canvas = c != null ? c.GetComponentInParent<Canvas>() : null;
            if (canvas == null)
            {
                return "no canvas";
            }

            var root = canvas.rootCanvas;
            var scaler = root.GetComponent<CanvasScaler>();
            return string.Format(CultureInfo.InvariantCulture,
                "canvas {0} mode={1} scale={2:0.###}{3}", root.name, root.renderMode,
                root.scaleFactor, scaler != null
                    ? $" scaler={scaler.uiScaleMode} ref={scaler.referenceResolution}"
                    : "");
        }

        /// <summary>
        /// The hierarchy under <paramref name="root"/>, with anchors, sizes and the
        /// components on each node. Once per game: a prefab nobody has seen is placed into,
        /// and this is the map of it.
        /// </summary>
        public static void DumpLayoutOnce(params (string Title, Transform Root, int Depth)[] trees)
        {
            if (!On)
            {
                return;
            }

            foreach (var tree in trees)
            {
                if (tree.Root == null || !Dumped.Add(tree.Title))
                {
                    continue;
                }

                var sb = new StringBuilder();
                DumpInto(sb, tree.Root, 0, tree.Depth);
                Log($"layout {tree.Title}:\n{sb}");
            }
        }

        private static void DumpInto(StringBuilder sb, Transform t, int depth, int maxDepth)
        {
            if (t == null || depth > maxDepth)
            {
                return;
            }

            sb.Append(' ', depth * 2).Append(t.name).Append(t.gameObject.activeSelf ? "" : " (off)");
            if (t is RectTransform r)
            {
                sb.Append(" anchors ").Append(r.anchorMin).Append('-').Append(r.anchorMax)
                    .Append(" pivot ").Append(r.pivot)
                    .Append(" rect ").Append(r.rect.size).Append(" scale ").Append(r.localScale)
                    .Append(" screen ").Append(ScreenRect(r));
            }

            foreach (var c in t.GetComponents<Component>())
            {
                if (c != null && !(c is Transform))
                {
                    sb.Append(' ').Append(c.GetType().Name);
                }
            }

            sb.Append('\n');
            for (var i = 0; i < t.childCount; i++)
            {
                DumpInto(sb, t.GetChild(i), depth + 1, maxDepth);
            }
        }

        /// <summary>Clicks dissected per game: enough to see the pattern, not a log full of them.</summary>
        private const int ClicksToDissect = 12;

        private static int _clicksDissected;

        /// <summary>
        /// One left-button press over the search panel, taken apart: where the pointer
        /// really was against the two tabs' rectangles, what the event system's raycast
        /// found there, and — independently of it — every graphic of the canvas under the
        /// pointer with the reason each one would or would not take the click. Plus the
        /// canvases and raycasters between the tab and the root. The event system's own
        /// answer read "nothing" over tabs that were plainly there; this is what says why.
        /// </summary>
        public static void Click(Vector2 pointer, Component panel, RectTransform loot,
            RectTransform health, string tabUnder)
        {
            if (!On || _clicksDissected >= ClicksToDissect)
            {
                return;
            }

            _clicksDissected++;
            try
            {
                var es = EventSystem.current;
                Log(string.Format(CultureInfo.InvariantCulture,
                    "click {0} at ({1:0},{2:0}) screen {3}x{4}: tab under pointer={5}; LOOT {6}; HEALTH {7}",
                    _clicksDissected, pointer.x, pointer.y, Screen.width, Screen.height, tabUnder,
                    ScreenRect(loot), ScreenRect(health)));
                Log($"  event system: {(es != null ? es.name : "none")} enabled={(es != null && es.isActiveAndEnabled)} " +
                    $"module={(es != null && es.currentInputModule != null ? es.currentInputModule.GetType().Name : "none")} " +
                    $"over UI={(es != null && es.IsPointerOverGameObject())}");
                Log($"  raycast: {Probe(pointer, health)}");
                Log($"  canvases above HEALTH: {CanvasChain(health)}");
                Log($"  graphics under pointer: {Scan(pointer, panel)}");
            }
            catch (Exception ex)
            {
                Log("  click dissection failed: " + ex.Message);
            }
        }

        /// <summary>Every canvas from <paramref name="t"/> up, with its raycaster if any.</summary>
        public static string CanvasChain(Transform t)
        {
            var found = new List<string>();
            for (var node = t; node != null; node = node.parent)
            {
                var canvas = node.GetComponent<Canvas>();
                if (canvas == null)
                {
                    continue;
                }

                var raycaster = node.GetComponent<BaseRaycaster>();
                found.Add($"{node.name}(enabled={canvas.isActiveAndEnabled} override={canvas.overrideSorting} " +
                          $"order={canvas.sortingOrder} raycaster={(raycaster != null ? raycaster.GetType().Name + (raycaster.isActiveAndEnabled ? "" : " OFF") : "none")})");
            }

            return found.Count == 0 ? "none" : string.Join(" <- ", found.ToArray());
        }

        /// <summary>
        /// The graphics of the root canvas whose rectangle holds the point, top first, each
        /// with whether a raycast would take it and, if not, what refuses it: not a raycast
        /// target, culled, never drawn (depth -1), or a filter on its way up — a mask, a
        /// canvas group, an alpha test — named.
        /// </summary>
        private static string Scan(Vector2 pointer, Component panel)
        {
            var canvas = panel.GetComponentInParent<Canvas>();
            canvas = canvas != null ? canvas.rootCanvas : null;
            if (canvas == null)
            {
                return "no canvas";
            }

            var cam = CameraOf(panel);
            var hits = new List<Graphic>();
            foreach (var g in canvas.GetComponentsInChildren<Graphic>(false))
            {
                if (g != null && g.isActiveAndEnabled &&
                    RectTransformUtility.RectangleContainsScreenPoint(g.rectTransform, pointer, cam))
                {
                    hits.Add(g);
                }
            }

            if (hits.Count == 0)
            {
                return "none";
            }

            hits.Sort((a, b) => b.depth.CompareTo(a.depth));
            var lines = new List<string>();
            foreach (var g in hits.Take(8))
            {
                var take = g.raycastTarget && !g.canvasRenderer.cull && g.depth != -1 &&
                           g.Raycast(pointer, cam);
                lines.Add($"{Where(g.gameObject)}[{g.GetType().Name} d={g.depth} " +
                          $"target={g.raycastTarget} takes={take}" +
                          (take || !g.raycastTarget ? "" : $" refused by {Refuser(g, pointer, cam)}") + "]");
            }

            return $"{hits.Count}: " + string.Join(" ; ", lines.ToArray());
        }

        /// <summary>What on the way up from <paramref name="g"/> refuses the point.</summary>
        private static string Refuser(Graphic g, Vector2 pointer, Camera cam)
        {
            if (g.canvasRenderer.cull)
            {
                return "culling";
            }

            if (g.depth == -1)
            {
                return "not drawn yet (depth -1)";
            }

            for (var t = g.transform; t != null; t = t.parent)
            {
                foreach (var c in t.GetComponents<Component>())
                {
                    if (c is ICanvasRaycastFilter filter && c is Behaviour b && b.isActiveAndEnabled &&
                        !filter.IsRaycastLocationValid(pointer, cam))
                    {
                        return $"{c.GetType().Name} on {t.name}";
                    }
                }
            }

            return "graphic's own test";
        }

        public static Camera CameraOf(Component c)
        {
            var canvas = c.GetComponentInParent<Canvas>();
            canvas = canvas != null ? canvas.rootCanvas : null;
            return canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay
                ? null
                : canvas.worldCamera;
        }

        private static string Short(string text)
        {
            var oneLine = text.Replace('\n', ' ');
            return oneLine.Length <= 40 ? oneLine : oneLine.Substring(0, 40) + "…";
        }

        /// <summary>Hosts the coroutines; lives for the whole game.</summary>
        private sealed class Runner : MonoBehaviour
        {
        }
    }
}
