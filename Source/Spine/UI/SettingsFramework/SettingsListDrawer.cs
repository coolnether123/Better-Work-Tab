using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Xml;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Spine.Harmony.Infrastructure;
using Spine.UI.ContextualSettings;
using UnityEngine;
using Verse;

namespace Spine.UI.SettingsFramework
{
    /// <summary>
    /// Draws a scrollable list of hierarchical settings with search and view toggles.
    /// </summary>
    public class SettingsListDrawer
    {
        private const float ResetIconSlotWidth = 26f;
        private const float ResetButtonSize = 20f;
        private const float ClearFilterIconSize = 16f;
        private const float ClearFilterIconGap = 6f;
        private const float FooterHeight = 34f;
        private const float ToolbarGap = 8f;
        private const float LightSectionTopSpace = 10f;
        private const float LightSectionBottomSpace = 4f;
        private const float FocusHighlightSeconds = 2.5f;
        private const float SearchResultDoubleClickMaxSeconds = 0.25f;
        private const float SearchResultDoubleClickMoveTolerance = 5f;
        private const float SupersessionAffordanceSlotWidth = 22f;
        private const float SupersessionAffordanceSize = 18f;
        private const float ResetGutterGap = 2f;
        private const float ControlColumnFraction = 0.52f;
        private const float HeaderCheckboxSlotWidth = 32f;
        private const float ScrollbarWidth = 16f;
        private const float ScrollbarGutter = 12f;

        private static Texture2D ResetIcon;
        private static Texture2D ClearIcon;

        private readonly SettingsHierarchy _hierarchy;
        private Vector2 _scrollPosition;
        private float _lastListScrollY;
        private readonly HashSet<string> _drawnNumericControls = new HashSet<string>(StringComparer.Ordinal);
        private string _searchQuery = string.Empty;
        private readonly SettingsSearchWidget _searchWidget = new SettingsSearchWidget();
        private readonly HashSet<string> _expandedSections = new HashSet<string>(StringComparer.Ordinal) { "" };
        private SettingsDocument.Section _currentSection;
        private readonly SettingsDocumentCache _documentCache = new SettingsDocumentCache();
        private readonly List<SettingsFilterDefinition> _primaryCategories = new List<SettingsFilterDefinition>();
        private IReadOnlyList<SettingsFilterDefinition> _categoryFilters;
        internal bool RequireContextualBinding { get; set; }
        internal bool HasContextualBinding { get; set; }
        private MeasuredRows _measuredRows;
        private SettingsDocument _jumpedDocument;
        private float _jumpedScroll;
        private float _listWheelRemainder;
        private float _railWheelRemainder;
        private RailLayout _railLayout;
        private int _expansionRevision;
        private bool _revealCurrentSection;
        private SettingsFilterDefinition _jumpCategory;
        private SettingsFilterDefinition _jumpChild;
        private bool _sectionJumpPending;
        private float _headingFlashUntil;
        private SettingsSearchPosition _searchPosition;
        // The toolbar scope is also read by existing consumer search adapters.
        private SettingsFilterDefinition _activeFilter;
        private SettingsFilterDefinition _toolbarFilter;
        private bool _showNavigation;
        private Vector2 _categoryScrollPosition;
        private string _requestedFocusSettingId;
        private SettingsFilterDefinition _requestedContextFilter;
        private float _measuredListWidth;
        private bool _useLightSectionStyle;
        private string _pendingFocusSettingId;
        private string _highlightedSettingId;
        private float _highlightStartedAt;
        private SettingsViewMode? _pendingContextViewMode;
        private string _lastSearchClickSettingId;
        private float _lastSearchClickTime = -1f;
        private Vector2 _lastSearchClickPosition;
        private TransferMode _transferMode;
        private readonly HashSet<string> _forceVisibleDisabledAncestorIds =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<SettingsListDrawer, Dialog_ModSettings> HoveredPreviewWindows =
            new Dictionary<SettingsListDrawer, Dialog_ModSettings>();
        private static bool _previewCloseHookAttempted;
        private static bool _previewCloseHookInstalled;
        private SettingDefinition _hoveredColorPreviewDefinition;
        private object _hoveredColorPreviewSettingsObject;
        private Color _hoveredColorPreviewOriginal;
        private bool _hoveredColorPreviewActive;
        private bool _hoveredColorPreviewObservedThisDraw;

        /// <summary>
        /// Gets or sets the current scroll position. Used for preserving scroll state across drawer recreations.
        /// </summary>
        public Vector2 ScrollPosition
        {
            get => _scrollPosition;
            set => _scrollPosition = value;
        }

        /// <summary>
        /// Pixels of indentation per hierarchy level.
        /// </summary>
        public float IndentPerLevel { get; set; } = 20f;

        /// <summary>
        /// Height of each row.
        /// </summary>
        public float RowHeight { get; set; } = 32f;

        /// <summary>
        /// Callback to translate labels.
        /// </summary>
        public Func<SettingDefinition, string> GetLabel { get; set; }

        /// <summary>
        /// Callback to translate tooltips.
        /// </summary>
        public Func<SettingDefinition, string> GetTooltip { get; set; }

        /// <summary>
        /// Display text for the Simple view toggle.
        /// </summary>
        public string SimpleLabel { get; set; } = "Simple";

        /// <summary>
        /// Display text for the Advanced view toggle.
        /// </summary>
        public string AdvancedLabel { get; set; } = "Advanced";

        /// <summary>
        /// Display text when no settings match.
        /// </summary>
        public string NoResultsLabel { get; set; } = "No results";

        /// <summary>
        /// Label for the color edit button.
        /// </summary>
        public string EditColorLabel { get; set; } = "Edit";

        /// <summary>
        /// Additional guidance appended to color-setting tooltips when live preview is available.
        /// </summary>
        public string ColorPreviewTooltip { get; set; }

        /// <summary>
        /// Optional host-owned target for semantic color previews.
        /// </summary>
        public ISettingColorPreviewSink ColorPreviewSink { get; set; }

        /// <summary>
        /// Optional host-owned transaction for applying a color preview to real setting state.
        /// </summary>
        public ISettingColorPreviewTransactionSink ColorPreviewTransactionSink { get; set; }

        /// <summary>
        /// When true, changed field-backed settings show a small per-row reset button.
        /// </summary>
        public bool ShowResetIcons { get; set; } = true;

        /// <summary>
        /// Tooltip for per-setting reset buttons.
        /// </summary>
        public string ResetToDefaultLabel { get; set; } = "Reset to default";

        /// <summary>Color used for the explanation shown under a suppressed row.</summary>
        public Color SuppressionNoticeColor { get; set; } = new Color(0.72f, 0.66f, 0.44f, 1f);

        /// <summary>Color used for links shown in a suppression explanation.</summary>
        public Color SuppressionLinkColor { get; set; } = new Color(0.62f, 0.76f, 1f, 1f);

        /// <summary>Tooltip shown for a link to the setting suppressing a row.</summary>
        public string SuppressionLinkTooltip { get; set; } = "Go to the setting that is overriding this one.";

        /// <summary>Compact label shown while a row with active supersessions is hovered.</summary>
        public string SupersessionAffordanceLabel { get; set; } = "\u21c6";

        /// <summary>Tooltip for the supersession affordance.</summary>
        public string SupersessionAffordanceTooltip { get; set; } =
            "This setting overrides other settings. Click to see which settings are affected.";

        /// <summary>Description shown above affected-setting choices.</summary>
        public string SupersessionMenuDescription { get; set; } =
            "Choose an affected setting to jump to its row.";

        /// <summary>
        /// Pulse color used when a context jump or search double-click focuses a setting row.
        /// </summary>
        public Color FocusHighlightColor { get; set; } = new Color(1f, 0.78f, 0.18f, 1f);

        /// <summary>
        /// Optional filters shown by the toolbar filter button.
        /// </summary>
        public IReadOnlyList<SettingsFilterDefinition> Filters { get; set; } = LegacyReadOnlyCollections.EmptyList<SettingsFilterDefinition>();

        /// <summary>
        /// Toolbar label shown when no filter is active.
        /// </summary>
        public string FilterLabel { get; set; } = "Filter";

        /// <summary>
        /// Menu label that clears the active filter.
        /// </summary>
        public string AllSettingsFilterLabel { get; set; } = "All settings";

        /// <summary>One line under the settings list. Null or empty draws nothing.
        /// {0} displays the current gesture name and makes the line open the gesture menu.</summary>
        public string ContextualHintLabel { get; set; }
        internal string ContextualHintTooltip { get; set; } = "Click to change this shortcut. Pick another option if Alt-click is taken by your desktop (some Linux desktops use it to move windows) or by another mod.";
        internal string ContextualGestureCurrentFormat { get; set; } = "{0} (current)";
        internal string[] ContextualGestureLabels { get; set; } = new[] { "Alt-click", "Ctrl+Shift-click", "Middle-click" };

        /// <summary>Optional import/export actions shown below the settings list.</summary>
        public SettingsImportExportActions ImportExportActions { get; set; }

        /// <summary>
        /// Optional callback invoked when a row's tooltip is actually hovered.
        /// </summary>
        public Action<SettingDefinition, object> OnSettingTooltipViewed { get; set; }

        /// <summary>Optional callback invoked when the player clicks a settings row.</summary>
        public Action<SettingDefinition, object> OnSettingInteracted { get; set; }

        /// <summary>
        /// Optional preview callback for non-color rows.
        /// </summary>
        public Action<SettingDefinition, object, object> OnSettingPreview { get; set; }

        /// <summary>
        /// Creates a new drawer for a hierarchy.
        /// </summary>
        public SettingsListDrawer(SettingsHierarchy hierarchy)
        {
            _hierarchy = hierarchy ?? throw new ArgumentNullException(nameof(hierarchy));
        }

        public void ApplyContextFilter(SettingsFilterDefinition filter, string targetSettingId)
        {
            if (filter == null)
            {
                return;
            }

            _requestedContextFilter = filter;
            _requestedFocusSettingId = targetSettingId;
        }

        internal void PrepareContextNavigation(
            ContextualSettingsTarget requestedTarget,
            object settingsObject)
        {
            _sectionJumpPending = false;
            _searchPosition = default(SettingsSearchPosition);
            ContextualNavigationPlan plan = SettingsPrimaryNavigation.Resolve(requestedTarget, _hierarchy, settingsObject);
            if (plan.IsRoot)
            {
                _currentSection = null;
                _forceVisibleDisabledAncestorIds.Clear();
                ClearActiveFilter();
                ClearSearch();
                _scrollPosition = Vector2.zero;
                _pendingFocusSettingId = null;
                _highlightedSettingId = null;
                _pendingContextViewMode = null;
                return;
            }

            ClearActiveFilter();
            ClearSearch();
            _forceVisibleDisabledAncestorIds.Clear();
            _pendingFocusSettingId = plan.TargetId;
            _highlightedSettingId = null;
            _pendingContextViewMode =
                ShowsViewModes() && !plan.UseSimpleView
                    ? SettingsViewMode.Advanced
                    : (SettingsViewMode?)null;
        }

        /// <summary>
        /// Draws the full UI for the settings list including search and view toggle.
        /// </summary>
        public void Draw(
            Rect rect,
            object settingsObject,
            ref SettingsViewMode viewMode,
            Action onSettingsChanged = null)
        {
            if (settingsObject == null)
            {
                return;
            }

            if (_requestedContextFilter != null)
            {
                string requestedId = _requestedFocusSettingId;
                SettingsFilterDefinition requestedFilter = _requestedContextFilter;
                _requestedFocusSettingId = null;
                _requestedContextFilter = null;
                if (!string.IsNullOrEmpty(requestedId))
                    PrepareContextNavigation(ContextualSettingsTarget.Exact(requestedId), settingsObject);
                else
                {
                    _pendingFocusSettingId = null;
                    ClearSearch();
                }
                bool advancedBridge = requestedFilter.Category == "Spine.Settings.Context.Advanced";
                SettingDefinition target = _hierarchy.GetById(_pendingFocusSettingId);
                if (!advancedBridge || PrimaryCategories().Count == 0)
                    ApplyFilter(requestedFilter);
                if (advancedBridge && target?.ShowInAdvancedView == true)
                {
                    _pendingContextViewMode = SettingsViewMode.Advanced;
                }
            }

            if (_pendingContextViewMode.HasValue)
            {
                viewMode = _pendingContextViewMode.Value;
                _pendingContextViewMode = null;
            }

            bool drawHeader = ShouldDrawHeader();
            float listStartY = rect.y;
            if (drawHeader)
            {
                const float headerHeight = 30f;
                Rect headerRect = new Rect(
                    rect.x,
                    rect.y,
                    rect.width,
                    headerHeight);
                DrawHeader(headerRect, ref viewMode);
                listStartY = headerRect.yMax + 10f;
            }
            else
            {
                ClearSearch();
            }

            bool drawFooter = ImportExportActions?.HasAnyAction == true;
            float availableHeight = rect.yMax - listStartY;
            bool drawHint = (!RequireContextualBinding || HasContextualBinding) && ContextualHintPolicy.ReservedHeight(ContextualHintLabel, availableHeight, RowHeight) > 0f;
            float footerSpace = SettingsPresentationPolicy.FooterRows(drawFooter, drawHint) *
                (drawFooter ? FooterHeight + 8f : ContextualHintPolicy.Height + ContextualHintPolicy.Gap);
            Rect listRect = new Rect(rect.x, listStartY, rect.width, availableHeight - footerSpace);
            try
            {
                _hoveredColorPreviewObservedThisDraw = false;
                if (ShowsViewModes())
                    DrawSettingsList(listRect, settingsObject, ref viewMode, onSettingsChanged);
                else
                {
                    SettingsViewMode effectiveMode = SettingsViewMode.All;
                    DrawSettingsList(listRect, settingsObject, ref effectiveMode, onSettingsChanged);
                }
            }
            finally
            {
                if (!_hoveredColorPreviewObservedThisDraw)
                {
                    EndHoveredColorPreview();
                }

                _hoveredColorPreviewObservedThisDraw = false;
            }

            float hintInset = 0f;
            if (drawFooter)
            {
                var footer = new Rect(rect.x, rect.yMax - FooterHeight, rect.width, FooterHeight);
                hintInset = DrawImportExportFooter(footer);
            }

            if (drawHint && rect.width > hintInset)
                DrawContextualHint(new Rect(rect.x + hintInset, rect.yMax - ContextualHintPolicy.Height,
                    rect.width - hintInset, ContextualHintPolicy.Height));
        }

        private void DrawContextualHint(Rect rect)
        {
            var font = Text.Font;
            var anchor = Text.Anchor;
            bool wrap = Text.WordWrap;
            Color color = GUI.color;
            try
            {
                var current = SpineUiPreferenceStore.Gesture;
                bool interactive = ContextualHintPolicy.IsInteractive(ContextualHintLabel);
                Text.Font = GameFont.Small;
                Text.Anchor = TextAnchor.MiddleLeft;
                Text.WordWrap = false;
                string hint = ContextualHintPolicy.Format(ContextualHintLabel, ContextualGestureLabels[(int)current]);
                if (interactive) hint += " (change)";
                rect.width = Mathf.Min(rect.width, Mathf.Ceil(Text.CalcSize(hint).x) + 2f);
                hint = hint.Truncate(rect.width);
                float shade = interactive && Mouse.IsOver(rect) ? 0.95f : 0.75f;
                GUI.color = new Color(shade, shade, shade);
                Widgets.Label(rect, hint);
                if (!interactive) return;
                TooltipHandler.TipRegion(rect, ContextualHintTooltip);
                if (!Widgets.ButtonInvisible(rect)) return;
                var options = new List<FloatMenuOption>();
                for (int i = 0; i < ContextualGestureLabels.Length; i++)
                {
                    var gesture = (ContextualGesture)i;
                    string label = ContextualGestureLabels[i];
                    if (gesture == current) label = ContextualHintPolicy.Format(ContextualGestureCurrentFormat, label);
                    options.Add(new FloatMenuOption(label, () => SpineUiPreferenceStore.Gesture = gesture));
                }
                // This menu is anchored to the hint's left edge. A click near its right
                // edge can be farther away than the stock menu's automatic dismissal distance.
                var menu = new FloatMenu(options) { vanishIfMouseDistant = false };
                Find.WindowStack.Add(menu);
                menu.windowRect.position = GestureMenuPosition(rect.position, menu.windowRect.height, Prefs.UIScale);
            }
            finally
            {
                Text.Font = font;
                Text.Anchor = anchor;
                Text.WordWrap = wrap;
                GUI.color = color;
            }
        }

        private static Vector2 GestureMenuPosition(Vector2 hintPosition, float menuHeight, float scale)
        {
            Vector2 origin = ContextualSettingsService.ScreenRect(new Rect(hintPosition, Vector2.zero)).position / scale;
            return new Vector2(origin.x, Mathf.Max(0f, origin.y - menuHeight - 2f));
        }

        private List<SettingsFilterDefinition> PrimaryCategories()
        {
            if (!ReferenceEquals(_categoryFilters, Filters))
            {
                _categoryFilters = Filters;
                _primaryCategories.Clear();
                if (Filters != null)
                    foreach (var filter in Filters)
                        if (SettingsPrimaryNavigation.IsCategory(filter)) _primaryCategories.Add(filter);
            }
            return _primaryCategories;
        }

        private void SelectCategory(SettingsFilterDefinition category, SettingsFilterDefinition child = null)
        {
            _jumpCategory = category;
            _jumpChild = child;
            _sectionJumpPending = true;
            ExpandCategory(category);
        }

        private void ExpandCategory(SettingsFilterDefinition category)
        {
            if (_expandedSections.Add(category?.Id ?? "")) _expansionRevision++;
        }

        private Rect NavigationContentRect(Rect rect)
        {
            float width = SettingsPrimaryNavigation.SidebarWidth(rect.width);
            return width == 0f
                ? new Rect(rect.x, rect.y + RowHeight + ToolbarGap, rect.width,
                    Mathf.Max(0f, rect.height - RowHeight - ToolbarGap))
                : new Rect(rect.x + width + ToolbarGap, rect.y,
                    Mathf.Max(0f, rect.width - width - ToolbarGap), rect.height);
        }

        private void DrawPrimaryNavigation(Rect rect, SettingsDocument document, bool clearSearch = false)
        {
            void Jump(SettingsFilterDefinition category, SettingsFilterDefinition child = null)
            {
                if (clearSearch) ClearSearch();
                SelectCategory(category, child);
            }

            float navigationWidth = SettingsPrimaryNavigation.SidebarWidth(rect.width);
            Rect navigationRect = SnapViewport(new Rect(rect.x, rect.y, navigationWidth, rect.height));
            if (_railLayout == null || !_railLayout.Matches(document, navigationRect, _expansionRevision))
                _railLayout = new RailLayout(document, navigationRect, _expandedSections, _expansionRevision);
            var entries = _railLayout.Entries;
            if (navigationWidth == 0f)
            {
                string label = _currentSection?.Label ?? AllSettingsFilterLabel;
                if (Widgets.ButtonText(new Rect(rect.x, rect.y, rect.width, RowHeight), label))
                {
                    var options = new List<FloatMenuOption>();
                    foreach (var entry in entries.Where(entry => entry.Child == null))
                    {
                        options.Add(new FloatMenuOption(entry.Section.Label,
                            () => Jump(entry.Category)));
                        foreach (var section in document.Sections.Where(section =>
                            ReferenceEquals(section.Category, entry.Category) && section.Child != null))
                        {
                            options.Add(new FloatMenuOption("    " + section.Label,
                                () => Jump(section.Category, section.Child)));
                        }
                    }
                    Find.WindowStack.Add(new FloatMenu(options));
                }
                return;
            }

            float width = _railLayout.Width;
            SettingsScrollGeometry geometry = _railLayout.Geometry;
            bool railOverflows = _railLayout.Overflows;
            int activeIndex = entries.FindIndex(entry => _currentSection != null &&
                ReferenceEquals(entry.Category, _currentSection.Category) && ReferenceEquals(entry.Child, _currentSection.Child));
            if (activeIndex < 0 && _currentSection != null)
                activeIndex = entries.FindIndex(entry => ReferenceEquals(entry.Category, _currentSection.Category));

            if (_revealCurrentSection && activeIndex >= 0)
            {
                _categoryScrollPosition.y = SettingsPrimaryNavigation.RevealScroll(_categoryScrollPosition.y,
                    geometry.Edges[activeIndex], geometry.RowHeight(activeIndex), navigationRect.height, geometry.Height);
                _revealCurrentSection = false;
            }

            bool pointerInRail = Mouse.IsOver(new Rect(navigationRect.x, navigationRect.y, width, navigationRect.height));
            BeginPixelScroll(navigationRect, ref _categoryScrollPosition, ref _railWheelRemainder, geometry.Height, railOverflows);
            try
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    NavigationRow entry = entries[i];
                    Rect row = new Rect(0f, geometry.Edges[i], width, geometry.RowHeight(i));
                    if (!OverlapsViewport(row.yMin, row.yMax, _categoryScrollPosition.y, navigationRect.height))
                        continue;
                    bool active = i == activeIndex;
                    if (active)
                    {
                        Widgets.DrawHighlight(row);
                        float markerWidth = 3f * SettingsPrimaryNavigation.RailDividerWidth(Prefs.UIScale);
                        Widgets.DrawBoxSolid(new Rect(row.x, row.y + 2f, markerWidth, row.height - 4f),
                            new Color(0.77f, 0.63f, 0.39f));
                    }
                    else if (PointerOverVisibleControl(pointerInRail, row)) Widgets.DrawLightHighlight(row);
                    if (entry.HasChildren)
                        DrawNavigationDisclosure(entry.Category, row);

                    Color previous = GUI.color;
                    GUI.color = active ? Color.white : new Color(0.77f, 0.77f, 0.74f);
                    Widgets.Label(new Rect(row.x + entry.Inset, row.y + 4f, row.width - entry.Inset - 6f, row.height - 8f),
                        entry.Label);
                    GUI.color = previous;
                    Rect labelHit = entry.HasChildren ? new Rect(row.x + 24f, row.y, row.width - 24f, row.height) : row;
                    if (Widgets.ButtonInvisible(labelHit)) Jump(entry.Category, entry.Child);
                    string tooltip = (entry.Child ?? entry.Category)?.Tooltip;
                    if (pointerInRail && !string.IsNullOrEmpty(tooltip)) TooltipHandler.TipRegion(labelHit, tooltip);
                }
            }
            finally
            {
                EndPixelScroll();
            }

            float dividerWidth = SettingsPrimaryNavigation.RailDividerWidth(Prefs.UIScale);
            Widgets.DrawBoxSolid(new Rect(navigationRect.xMax, navigationRect.y, dividerWidth, navigationRect.height),
                new Color(0.7f, 0.7f, 0.7f, 0.24f));
        }

        private sealed class RailLayout
        {
            internal readonly List<NavigationRow> Entries = new List<NavigationRow>();
            internal readonly SettingsScrollGeometry Geometry;
            internal readonly float Width;
            internal readonly bool Overflows;
            private readonly SettingsDocument _document;
            private readonly Vector2 _size;
            private readonly float _scale;
            private readonly int _revision;

            internal RailLayout(SettingsDocument document, Rect viewport, HashSet<string> expanded, int revision)
            {
                _document = document;
                _size = viewport.size;
                _scale = Prefs.UIScale;
                _revision = revision;
                foreach (var group in document.Sections.GroupBy(section => section.Category))
                {
                    var parent = group.FirstOrDefault(section => section.Child == null);
                    bool hasChildren = group.Any(section => section.Child != null);
                    if (parent != null) Entries.Add(new NavigationRow(parent, hasChildren));
                    if (expanded.Contains(group.Key?.Id ?? ""))
                        foreach (var section in group)
                            if (section.Child != null) Entries.Add(new NavigationRow(section, false));
                }

                if (viewport.width <= 0f) return;
                Width = Mathf.Max(1f, viewport.width - 4f);
                Geometry = MeasureRail(Entries, Width);
                Overflows = Geometry.Height > viewport.height;
                if (Overflows)
                {
                    Width = ScrollContentWidth(viewport.width, true);
                    Geometry = MeasureRail(Entries, Width);
                }
            }

            internal bool Matches(SettingsDocument document, Rect viewport, int revision) =>
                ReferenceEquals(_document, document) && _size.Equals(viewport.size) &&
                _scale == Prefs.UIScale && _revision == revision;
        }

        private static SettingsScrollGeometry MeasureRail(List<NavigationRow> entries, float width) =>
            new SettingsScrollGeometry(entries.Select(entry => Mathf.Max(26f,
                MeasureText(entry.Label, width - entry.Inset - 6f, GameFont.Small) + 8f)), Prefs.UIScale);

        private void DrawNavigationDisclosure(SettingsFilterDefinition category, Rect row)
        {
            var disclosure = new Rect(row.x, row.y, 24f, row.height);
            string id = category?.Id ?? "";
            bool expanded = _expandedSections.Contains(id);
            float scale = Prefs.UIScale;
            float pixel = 1f / scale;
            float centerX = SettingsScrollGeometry.Snap(disclosure.center.x, scale);
            float centerY = SettingsScrollGeometry.Snap(disclosure.center.y, scale);
            int radius = Mathf.Max(1, Mathf.RoundToInt(3f * scale));
            var color = new Color(0.72f, 0.72f, 0.72f);

            // Draw the triangle in local pixels so the scroll pane keeps its clip transform.
            for (int step = 0; step <= radius; step++)
            {
                float halfSpan = (radius - step) * pixel;
                float advance = (step - radius / 2) * pixel;
                var stroke = expanded
                    ? new Rect(centerX - halfSpan, centerY + advance, 2f * halfSpan + pixel, pixel)
                    : new Rect(centerX + advance, centerY - halfSpan, pixel, 2f * halfSpan + pixel);
                Widgets.DrawBoxSolid(stroke, color);
            }

            if (!Widgets.ButtonInvisible(disclosure)) return;
            if (!_expandedSections.Remove(id)) _expandedSections.Add(id);
            _expansionRevision++;
        }

        private sealed class NavigationRow
        {
            internal readonly SettingsDocument.Section Section;
            internal readonly bool HasChildren;
            internal SettingsFilterDefinition Category => Section.Category;
            internal SettingsFilterDefinition Child => Section.Child;
            internal float Inset => Child == null ? 24f : 40f;
            internal string Label => (Child ?? Category)?.NavigationLabel ?? Section.Label;

            internal NavigationRow(SettingsDocument.Section section, bool hasChildren)
            {
                Section = section;
                HasChildren = hasChildren;
            }
        }

        private void DrawHeader(Rect rect, ref SettingsViewMode viewMode)
        {
            bool showSearch = SettingsPresentationPolicy.ShowSearch(
                _hierarchy.SettingCount);
            bool showViewModes = ShowsViewModes();
            bool hasFilters = ShowsToolbarFilters();

            float toggleWidth = showViewModes ? 200f : 0f;
            float filterWidth = hasFilters ? 150f : 0f;
            const float filterToModeGap = 13f;
            float gaps = (hasFilters ? ToolbarGap + filterToModeGap : showViewModes ? ToolbarGap : 0f);
            float searchWidth = showSearch
                ? Mathf.Max(0f, rect.width - toggleWidth - filterWidth - gaps)
                : 0f;
            Rect searchRect = new Rect(rect.x, rect.y, searchWidth, rect.height);
            float filterX = showSearch
                ? searchRect.xMax + ToolbarGap
                : rect.x;
            Rect filterRect = new Rect(filterX, rect.y, filterWidth, rect.height);
            Rect toggleRect = new Rect(rect.xMax - 200f, rect.y, 200f, rect.height);

            if (showSearch)
            {
                _searchWidget.OnGUI(searchRect, () => { }, ClearSearch);
                _searchQuery = _searchWidget.filter.Text ?? string.Empty;
            }
            else
            {
                ClearSearch();
            }

            if (hasFilters)
            {
                DrawFilterButton(filterRect);
            }

            if (showViewModes)
            {
                DrawViewToggle(toggleRect, ref viewMode);
            }
        }

        private bool ShowsViewModes() => SettingsPresentationPolicy.ShowViewModes(
            Filters, _hierarchy.SettingCount, _hierarchy.AdvancedOnlySettingCount);

        private bool ShowsToolbarFilters() => _toolbarFilter != null ||
            (SettingsPresentationPolicy.ShowFilters(_hierarchy.SettingCount) ||
                SettingsPresentationPolicy.HasPrimaryNavigation(Filters)) && Filters != null && Filters.Any(IsToolbarChoice);

        private bool ShouldDrawHeader()
        {
            return SettingsPresentationPolicy.ShowSearch(_hierarchy.SettingCount) ||
                ShowsViewModes() || ShowsToolbarFilters();
        }

        private void DrawFilterButton(Rect rect)
        {
            // The button reflects only its own filter; tree selection never relabels it.
            string label = _toolbarFilter != null ? _toolbarFilter.Label : FilterLabel;
            Event evt = Event.current;
            if (_toolbarFilter != null &&
                evt != null &&
                evt.type == EventType.MouseDown &&
                evt.button == 1 &&
                rect.Contains(evt.mousePosition))
            {
                ClearToolbarFilter();
                evt.Use();
                return;
            }

            if (!Widgets.ButtonText(rect, label))
            {
                if (_toolbarFilter != null && !string.IsNullOrEmpty(_toolbarFilter.Tooltip))
                {
                    TooltipHandler.TipRegion(rect, _toolbarFilter.Tooltip);
                }

                return;
            }

            var options = new List<FloatMenuOption>
            {
                new FloatMenuOption(AllSettingsFilterLabel, ClearToolbarFilter)
            };

            if (HasFilterCategories())
            {
                AddFilterCategoryOptions(options);
                Find.WindowStack.Add(new FloatMenu(options));
                return;
            }

            foreach (var filter in Filters)
            {
                if (!IsToolbarChoice(filter))
                {
                    continue;
                }

                var localFilter = filter;
                options.Add(new FloatMenuOption(localFilter.Label ?? localFilter.Id, () => ApplyFilter(localFilter)));
            }

            Find.WindowStack.Add(new FloatMenu(options));
        }

        private static bool IsToolbarChoice(SettingsFilterDefinition filter)
        {
            return filter != null &&
                !SettingsPrimaryNavigation.IsCategory(filter);
        }

        private bool HasFilterCategories()
        {
            foreach (var filter in Filters)
            {
                if (IsToolbarChoice(filter) &&
                    (!string.IsNullOrEmpty(filter.Category) || !string.IsNullOrEmpty(filter.CategoryLabel)))
                {
                    return true;
                }
            }

            return false;
        }

        private void AddFilterCategoryOptions(List<FloatMenuOption> options)
        {
            var categories = new List<FilterCategory>();
            foreach (var filter in Filters)
            {
                if (!IsToolbarChoice(filter))
                {
                    continue;
                }

                string id = string.IsNullOrEmpty(filter.Category) ? "other" : filter.Category;
                string label = string.IsNullOrEmpty(filter.CategoryLabel) ? id : filter.CategoryLabel;
                FilterCategory category = categories.Find(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));
                if (category == null)
                {
                    category = new FilterCategory(id, label);
                    categories.Add(category);
                }

                category.Filters.Add(filter);
            }

            foreach (var category in categories)
            {
                var localCategory = category;
                options.Add(new FloatMenuOption(localCategory.Label, () => OpenFilterCategoryMenu(localCategory)));
            }
        }

        private void OpenFilterCategoryMenu(FilterCategory category)
        {
            if (category == null)
            {
                return;
            }

            var options = new List<FloatMenuOption>();

            foreach (var filter in category.Filters)
            {
                if (filter == null)
                {
                    continue;
                }

                var localFilter = filter;
                options.Add(new FloatMenuOption(localFilter.Label ?? localFilter.Id, () => ApplyFilter(localFilter)));
            }

            Find.WindowStack.Add(new FloatMenu(options));
        }

        private sealed class FilterCategory
        {
            internal readonly string Id;
            internal readonly string Label;
            internal readonly List<SettingsFilterDefinition> Filters = new List<SettingsFilterDefinition>();

            internal FilterCategory(string id, string label)
            {
                Id = id;
                Label = label;
            }
        }

        /// <summary>
        /// Draws the simple/advanced view toggle buttons.
        /// </summary>
        private void DrawViewToggle(Rect rect, ref SettingsViewMode viewMode)
        {
            // Full toolbar height keeps the toggle's edges on the search and filter baseline.
            const float segmentGap = 1f;
            float segmentWidth = Mathf.Max(0f, (rect.width - segmentGap) / 2f);
            Rect simpleRect = new Rect(rect.x, rect.y, segmentWidth, rect.height);
            Rect advancedRect = new Rect(rect.xMax - segmentWidth, rect.y, segmentWidth, rect.height);

            if (DrawViewSegment(simpleRect, SimpleLabel, viewMode == SettingsViewMode.Simple))
                viewMode = SettingsViewMode.Simple;

            if (DrawViewSegment(advancedRect, AdvancedLabel, viewMode != SettingsViewMode.Simple))
                viewMode = SettingsViewMode.Advanced;
            TooltipHandler.TipRegion(advancedRect, "Show advanced settings and the section tree.");
        }

        private static bool DrawViewSegment(Rect rect, string label, bool selected)
        {
            if (!selected) return Widgets.ButtonText(rect, label);

            Color previous = GUI.color;
            GUI.color = new Color(1f, 0.92f, 0.74f);
            bool clicked = Widgets.ButtonText(rect, label);
            GUI.color = previous;
            Widgets.DrawHighlightSelected(rect.ContractedBy(1f));
            return clicked;
        }

        private const float PinnedBandGap = 6f;
        private readonly List<SettingDefinition> _pinnedTop =
            new List<SettingDefinition>();
        private readonly List<SettingDefinition> _pinnedBottom =
            new List<SettingDefinition>();
        private readonly List<SettingDefinition> _scrollingSettings =
            new List<SettingDefinition>();

        /// <summary>
        /// Draws the scrollable list of settings.
        /// </summary>
        private void DrawSettingsList(
            Rect rect,
            object settingsObject,
            ref SettingsViewMode viewMode,
            Action onSettingsChanged)
        {
            List<SettingsFilterDefinition> categories = PrimaryCategories();
            _showNavigation = viewMode == SettingsViewMode.Advanced && categories.Count > 0;
            _useLightSectionStyle = true;
            bool isSearching = !LegacyBcl.IsNullOrWhiteSpace(_searchQuery);
            if (categories.Count > 0)
                _scrollPosition.y = _searchPosition.Update(isSearching, _scrollPosition.y);
            if (!string.IsNullOrEmpty(_pendingFocusSettingId))
                RevealDisabledAncestorChain(_pendingFocusSettingId);

            var visibleSettings = BuildVisibleSettings(settingsObject, viewMode, isSearching);
            SettingsPinLayout.Partition(visibleSettings, _pinnedTop, _pinnedBottom, _scrollingSettings);
            bool pixelScroll = _showNavigation && _scrollingSettings.Count > 0;
            Rect fullRect = rect;
            bool showSearchRail = _showNavigation && isSearching && _scrollingSettings.Count == 0;
            if (pixelScroll || showSearchRail) rect = SnapViewport(NavigationContentRect(rect));
            _measuredListWidth = ScrollContentWidth(rect.width, pixelScroll);
            if (showSearchRail)
            {
                _currentSection = null;
                var unfiltered = BuildVisibleSettings(settingsObject, viewMode, useSearch: false);
                unfiltered.RemoveAll(setting => setting.Pin == SettingPin.Top || setting.Pin == SettingPin.Bottom);
                DrawPrimaryNavigation(fullRect, GetNavigationDocument(categories, settingsObject, viewMode,
                    query: string.Empty, scope: _toolbarFilter, searching: false, navigationRows: unfiltered), clearSearch: true);
            }
            if (visibleSettings.Count == 0)
            {
                _drawnNumericControls.Clear();
                _currentSection = null;
                if (!showSearchRail) _documentCache.Invalidate();
                DrawEmptyState(rect, settingsObject, ref viewMode);
                return;
            }

            Rect listRect = PartitionPinnedEntries(rect, visibleSettings, settingsObject, onSettingsChanged);
            if (_scrollingSettings.Count == 0)
            {
                _drawnNumericControls.Clear();
                _currentSection = null;
                if (!showSearchRail) _documentCache.Invalidate();
                return;
            }

            SettingsDocument document = null;
            if (pixelScroll)
            {
                document = GetNavigationDocument(categories, settingsObject, viewMode, _searchQuery, _toolbarFilter, isSearching);
                DrawPrimaryNavigation(fullRect, document);
                listRect = SnapViewport(listRect);
            }
            else if (!showSearchRail) _documentCache.Invalidate();

            List<SettingDefinition> rows = document?.Rows ?? _scrollingSettings;
            // Labels and suppression notices can change with another mod or a preview.
            if (_measuredRows == null || !_measuredRows.Matches(this, document, rows, settingsObject, isSearching))
                _measuredRows = new MeasuredRows(this, document, rows, settingsObject, isSearching);

            var depths = _measuredRows.Depths;
            var heights = _measuredRows.Heights;
            var sectionColors = _measuredRows.SectionColors;
            var navigationHeadings = _measuredRows.Headings;
            SettingsScrollGeometry geometry = _measuredRows.Geometry;
            float clearFilterRowHeight = _toolbarFilter != null ? RowHeight + 8f : 0f;
            float rowsHeight = geometry?.Height ?? heights.Sum();
            float viewHeight = rowsHeight + clearFilterRowHeight;
            bool jumped = false;
            if (pixelScroll)
            {
                float leadingSpace = _useLightSectionStyle ? LightSectionTopSpace : 0f;
                float lastHeading = _measuredRows.LastHeadingIndex < 0
                    ? 0f : geometry.HeadingTop(_measuredRows.LastHeadingIndex, leadingSpace);
                viewHeight = geometry.ContentHeight(listRect.height, lastHeading, clearFilterRowHeight);
                if (_sectionJumpPending)
                {
                    int anchor = document.Anchor(_jumpCategory, _jumpChild);
                    if (anchor >= 0)
                    {
                        _scrollPosition.y = _jumpCategory == null && _jumpChild == null
                            ? 0f : geometry.HeadingTop(anchor, leadingSpace);
                        jumped = true;
                        _headingFlashUntil = Time.realtimeSinceStartup + 1f;
                    }
                    _sectionJumpPending = false;
                }
            }

            if (!string.IsNullOrEmpty(_pendingFocusSettingId))
            {
                int focus = rows.FindIndex(row => string.Equals(row.Id, _pendingFocusSettingId, StringComparison.OrdinalIgnoreCase));
                if (focus >= 0)
                {
                    float top = pixelScroll ? geometry.Edges[focus] : heights.Take(focus).Sum();
                    float height = pixelScroll ? geometry.RowHeight(focus) : heights[focus];
                    _scrollPosition.y = ContextualPresentationMath.CenteredScroll(top, listRect.height, height, viewHeight);
                    FocusSetting(_pendingFocusSettingId);
                }
                _pendingFocusSettingId = null;
            }

            Rect viewRect = new Rect(0f, 0f, _measuredListWidth, viewHeight);
            Rect listContent = new Rect(listRect.x, listRect.y, _measuredListWidth, listRect.height);
            bool pointerInList = Mouse.IsOver(listContent);
            Rect? previousClip = ContextualSettingsService.SettingsClip;
            Rect screenClip = ContextualSettingsService.ScreenRect(listContent);
            if (previousClip.HasValue)
                screenClip = ContextualSettingsService.Intersect(screenClip, previousClip.Value);
            if (pixelScroll)
                BeginPixelScroll(listRect, ref _scrollPosition, ref _listWheelRemainder, viewHeight);
            else
                Widgets.BeginScrollView(listRect, ref _scrollPosition, viewRect);

            ReleaseNumericFocusAfterScroll();
            _drawnNumericControls.Clear();

            int flashRow = -1;
            float flash = _headingFlashUntil - Time.realtimeSinceStartup;
            if (pixelScroll && flash > 0f)
                flashRow = document.Anchor(_jumpCategory, _jumpChild);

            ContextualSettingsService.SettingsClip = screenClip;
            try
            {
                if (pixelScroll)
                {
                    if (jumped)
                    {
                        _jumpedDocument = document;
                        _jumpedScroll = _scrollPosition.y;
                    }
                    else if (_scrollPosition.y != _jumpedScroll)
                        _jumpedDocument = null;

                    int rowIndex = ReferenceEquals(_jumpedDocument, document)
                        ? document.Anchor(_jumpCategory, _jumpChild)
                        : geometry.IndexAt(_scrollPosition.y + listRect.height * 0.2f);
                    SettingsDocument.Section section = document.SectionAt(rowIndex);
                    if (section != null && (_currentSection == null ||
                        !ReferenceEquals(section.Category, _currentSection.Category) ||
                        !ReferenceEquals(section.Child, _currentSection.Child)))
                    {
                        ExpandCategory(section.Category);
                        _revealCurrentSection = true;
                    }
                    _currentSection = section;
                }
                else
                {
                    _currentSection = null;
                    _jumpedDocument = null;
                }

                float panelY = 0f;
                for (int index = 0; !_useLightSectionStyle && index < rows.Count; index++)
                {
                    SettingDefinition candidate = rows[index];
                    if (StartsSectionPanel(candidate))
                    {
                        float panelEndY = panelY + heights[index];
                        for (int childIndex = index + 1; childIndex < rows.Count; childIndex++)
                        {
                            SettingDefinition child = rows[childIndex];
                            if (!_hierarchy.GetAncestors(child).Any(ancestor => ancestor.Id == candidate.Id))
                                break;
                            panelEndY += heights[childIndex];
                        }

                        float panelInset = _hierarchy.GetDepth(candidate) * IndentPerLevel;
                        SettingWidgets.DrawSectionPanel(
                            new Rect(panelInset, panelY + 2f, Mathf.Max(0f, viewRect.width - panelInset),
                                Mathf.Max(0f, panelEndY - panelY - 4f)), RowHeight - 4f, candidate.HeaderColor);
                    }
                    panelY += heights[index];
                }

                float curY = 0f;
                for (int i = 0; i < rows.Count; i++)
                {
                    SettingDefinition def = rows[i];
                    SettingsDocument.Section heading = navigationHeadings?[i];
                    bool generated = heading?.HasGeneratedHeading == true;
                    float top = pixelScroll ? geometry.Edges[i] : curY;
                    float height = pixelScroll ? geometry.RowHeight(i) : heights[i];
                    curY += height;
                    if (!OverlapsViewport(top, top + height, _scrollPosition.y, listRect.height)) continue;

                    bool disabledByAncestor = _hierarchy.IsDisabledByAncestor(def, settingsObject);
                    SettingSuppression suppression = def.GetActiveSuppression(settingsObject);
                    SettingSuppression inheritedSuppression = suppression ?? GetActiveAncestorSuppression(def, settingsObject);
                    bool disabled = (disabledByAncestor || inheritedSuppression != null) && !IsFocusedForcedVisibleSetting(def);
                    float topPadding = _measuredRows.TopPadding[i];
                    Rect rowRect = new Rect(0f, top + topPadding, viewRect.width, height - topPadding);
                    Event evt = Event.current;
                    if (!generated && pointerInList && evt != null && evt.type == EventType.MouseDown && evt.button == 0 && rowRect.Contains(evt.mousePosition))
                        OnSettingInteracted?.Invoke(def, settingsObject);

                    if (!generated && isSearching && pointerInList)
                        TryHandleSearchResultDoubleClick(rowRect, def, settingsObject, viewMode, rect.height);

                    if (i == flashRow && heading != null)
                        Widgets.DrawBoxSolid(new Rect(rowRect.x, rowRect.y + LightSectionTopSpace,
                            rowRect.width, rowRect.height - LightSectionTopSpace - LightSectionBottomSpace),
                            new Color(0.81f, 0.61f, 0.33f, 0.18f * Mathf.Clamp01(flash)));

                    DrawFocusedSettingHighlight(rowRect, def, depths[i]);
                    DrawSettingRow(rowRect, def, settingsObject, disabled, suppression, depths[i], sectionColors[i],
                        onSettingsChanged, heading?.HeadingLabel ?? GetSettingLabel(def),
                        pixelScroll ? SettingsDocument.HeadingStyle(true, heading, depths[i]) : (SettingsHeadingStyle?)null,
                        _measuredRows.SuppressionHeights[i], pointerInList, _drawnNumericControls);
                }

                if (_toolbarFilter != null)
                    DrawClearFilterRow(new Rect(0f, rowsHeight + 4f, viewRect.width, RowHeight));
            }
            finally
            {
                ContextualSettingsService.SettingsClip = previousClip;
                if (pixelScroll) EndPixelScroll();
                else Widgets.EndScrollView();
            }
        }

        private static bool OverlapsViewport(float start, float end, float scroll, float height) =>
            height > 0f && end > scroll && start < scroll + height;

        private static bool PointerOverVisibleControl(bool pointerInViewport, Rect rect) =>
            pointerInViewport && Mouse.IsOver(rect);

        private void ReleaseNumericFocusAfterScroll()
        {
            if (_lastListScrollY == _scrollPosition.y) return;
            _lastListScrollY = _scrollPosition.y;
            if (_drawnNumericControls.Contains(GUI.GetNameOfFocusedControl()))
                GUIUtility.keyboardControl = 0;
        }

        private SettingsDocument GetNavigationDocument(List<SettingsFilterDefinition> categories,
            object settingsObject, SettingsViewMode viewMode, string query, SettingsFilterDefinition scope, bool searching,
            List<SettingDefinition> navigationRows = null)
        {
            var rows = navigationRows ?? _scrollingSettings;
            float scale = Prefs.UIScale;
            if (!_documentCache.Matches(rows, settingsObject, Filters, scope,
                query, viewMode, _measuredListWidth, scale))
            {
                var document = new SettingsDocument(rows, categories, Filters,
                    (setting, filter) => FilterMatchDistance(setting, settingsObject, filter),
                    AllSettingsFilterLabel, searching);
                _documentCache.Store(document, rows, settingsObject, Filters, scope,
                    query, viewMode, _measuredListWidth, scale);
            }
            return _documentCache.Document;
        }

        private sealed class MeasuredRows
        {
            internal readonly int[] Depths;
            internal readonly float[] Heights;
            internal readonly float[] TopPadding;
            internal readonly float[] SuppressionHeights;
            internal readonly Color?[] SectionColors;
            internal readonly SettingsDocument.Section[] Headings;
            internal readonly SettingsScrollGeometry Geometry;
            internal readonly int LastHeadingIndex;
            private readonly SettingsDocument _document;
            private readonly RowText[] _texts;
            private readonly SettingDefinition[] _rows;
            private readonly float _width;
            private readonly float _scale;
            private readonly bool _searching;
            private readonly bool _showReset;
            private readonly float _rowHeight;
            private readonly float _indent;

            internal MeasuredRows(SettingsListDrawer drawer, SettingsDocument document,
                List<SettingDefinition> rows, object settingsObject, bool searching)
            {
                _document = document;
                _rows = rows.ToArray();
                _width = drawer._measuredListWidth;
                _scale = Prefs.UIScale;
                _searching = searching;
                _rowHeight = drawer.RowHeight;
                _indent = drawer.IndentPerLevel;
                _showReset = drawer.ShowResetIcons;
                Depths = new int[rows.Count];
                Heights = new float[rows.Count];
                TopPadding = new float[rows.Count];
                SuppressionHeights = new float[rows.Count];
                SectionColors = new Color?[rows.Count];
                Headings = document != null ? new SettingsDocument.Section[rows.Count] : null;
                _texts = new RowText[rows.Count];
                SettingDefinition activeHeading = null;
                int headingDepth = 0;
                int nextSection = 0;
                LastHeadingIndex = -1;
                for (int i = 0; i < rows.Count; i++)
                {
                    while (document != null && nextSection < document.Sections.Count &&
                        document.Sections[nextSection].Start == i)
                    {
                        activeHeading = null;
                        var section = document.Sections[nextSection++];
                        if (section.HasHeading)
                        {
                            Headings[i] = section;
                            LastHeadingIndex = i;
                        }
                    }
                    SettingsDocument.Section heading = Headings?[i];
                    SettingDefinition row = rows[i];
                    int depth = drawer._hierarchy.GetDepth(row);
                    bool startsSection = StartsSectionPanel(row);
                    Depths[i] = document != null && (searching || heading != null)
                        ? 0
                        : !startsSection && activeHeading != null ? Mathf.Max(depth, headingDepth + 1) : depth;
                    var style = document == null ? (SettingsHeadingStyle?)null : SettingsDocument.HeadingStyle(true, heading, Depths[i]);
                    var text = new RowText(drawer, row, settingsObject, heading?.HeadingLabel);
                    _texts[i] = text;
                    SuppressionHeights[i] = drawer.MeasureSuppressionHeight(row, text);
                    if (document != null && row.Type == SettingType.Button)
                    {
                        bool continuesButtonGroup = i > 0 && rows[i - 1].Type == SettingType.Button &&
                            heading == null;
                        TopPadding[i] = SettingsScrollGeometry.Snap(continuesButtonGroup ? 6f : 8f, Prefs.UIScale);
                    }
                    Heights[i] = drawer.MeasureRowHeight(row, settingsObject,
                        document == null ? depth : Depths[i], text.Label, style, SuppressionHeights[i]) + TopPadding[i];
                    SectionColors[i] = activeHeading?.HeaderColor;
                    if (startsSection)
                    {
                        activeHeading = row;
                        headingDepth = Depths[i];
                    }
                }
                Geometry = document != null ? new SettingsScrollGeometry(Heights, Prefs.UIScale) : null;
            }

            internal bool Matches(SettingsListDrawer drawer, SettingsDocument document, List<SettingDefinition> rows, object settingsObject, bool searching)
            {
                if (!ReferenceEquals(_document, document) || _showReset != drawer.ShowResetIcons ||
                    _rowHeight != drawer.RowHeight || _indent != drawer.IndentPerLevel || _width != drawer._measuredListWidth ||
                    _scale != Prefs.UIScale || _searching != searching || _rows.Length != rows.Count)
                    return false;

                for (int i = 0; i < _texts.Length; i++)
                {
                    if (!ReferenceEquals(_rows[i], rows[i])) return false;
                    var text = new RowText(drawer, rows[i], settingsObject, Headings?[i]?.HeadingLabel);
                    if (!_texts[i].Matches(text)) return false;
                }
                return true;
            }
        }

        private readonly struct RowText
        {
            internal readonly string Label;
            internal readonly string Reason;
            internal readonly string SuppressionLink;
            internal readonly string ExternalLink;

            internal RowText(SettingsListDrawer drawer, SettingDefinition row, object settings, string label)
            {
                Label = label ?? drawer.GetSettingLabel(row);
                SettingSuppression suppression = row.GetActiveSuppression(settings);
                Reason = suppression?.ResolveReason(settings);
                SuppressionLink = null;
                ExternalLink = null;
                if (string.IsNullOrEmpty(Reason)) return;
                var suppressor = drawer._hierarchy.GetById(suppression.SuppressorSettingId);
                if (suppressor != null) SuppressionLink = suppression.LinkLabel ?? drawer.GetSettingLabel(suppressor);
                if (HasExternalSuppressionAction(suppression)) ExternalLink = suppression.ExternalActionLabel ?? "Open";
            }

            internal bool Matches(RowText text) => Label == text.Label && Reason == text.Reason &&
                SuppressionLink == text.SuppressionLink && ExternalLink == text.ExternalLink;
        }

        private static Rect SnapViewport(Rect rect)
        {
            float scale = Prefs.UIScale;
            Vector2 screenOrigin = ContextualSettingsService.ScreenRect(new Rect(Vector2.zero, Vector2.zero)).position / scale;
            return Rect.MinMaxRect(
                SettingsScrollGeometry.Snap(screenOrigin.x + rect.xMin, scale) - screenOrigin.x,
                SettingsScrollGeometry.Snap(screenOrigin.y + rect.yMin, scale) - screenOrigin.y,
                SettingsScrollGeometry.Snap(screenOrigin.x + rect.xMax, scale) - screenOrigin.x,
                SettingsScrollGeometry.Snap(screenOrigin.y + rect.yMax, scale) - screenOrigin.y);
        }

        private static float ScrollContentWidth(float viewportWidth, bool pixelScroll)
        {
            float scale = Prefs.UIScale;
            float scrollbarWidth = pixelScroll ? SettingsScrollGeometry.Snap(ScrollbarWidth, scale) : ScrollbarWidth;
            // Reserve both spaces even when there is no scroll thumb.
            return Mathf.Max(1f, viewportWidth - scrollbarWidth - SettingsScrollGeometry.Snap(ScrollbarGutter, scale));
        }

        private static void BeginPixelScroll(Rect viewport, ref Vector2 position, ref float wheelRemainder, float contentHeight, bool reserveScrollbar = true)
        {
            float scale = Prefs.UIScale;
            float width = SettingsScrollGeometry.Snap(ScrollbarWidth, scale);
            Event evt = Event.current;
            if (contentHeight > viewport.height && evt != null &&
                evt.type == EventType.ScrollWheel && viewport.Contains(evt.mousePosition))
            {
                position.y = SettingsScrollGeometry.WheelEvent(position.y, evt.delta.y, scale, ref wheelRemainder);
                evt.Use();
            }

            position.y = SettingsScrollGeometry.Clamp(position.y, contentHeight, viewport.height, scale);
            if (contentHeight > viewport.height)
            {
                var bar = new Rect(viewport.xMax - width, viewport.y, width, viewport.height);
                float next = GUI.VerticalScrollbar(bar, position.y, viewport.height, 0f, contentHeight);
                position.y = SettingsScrollGeometry.Clamp(next, contentHeight, viewport.height, scale);
            }

            // Keep the stationary viewport clip and the translated content origin on the pixel grid.
            if (reserveScrollbar) viewport.width = ScrollContentWidth(viewport.width, true);
            GUI.BeginGroup(viewport);
            try
            {
                GUI.BeginGroup(new Rect(0f, -position.y, viewport.width, contentHeight));
            }
            catch
            {
                GUI.EndGroup();
                throw;
            }
        }

        private static void EndPixelScroll()
        {
            GUI.EndGroup();
            GUI.EndGroup();
        }

        private static bool StartsSectionPanel(SettingDefinition definition) => SettingsDocument.StartsSection(definition);

        /// <summary>
        /// Splits entries into pinned bands and the scrolling remainder, draws the
        /// bands, and returns the rect the scrolling list should occupy. Pinning is
        /// abandoned wholesale when the bands would consume more than half the page,
        /// so a page can never pin away the list it belongs to.
        /// </summary>
        private Rect PartitionPinnedEntries(
            Rect rect,
            List<SettingDefinition> visibleSettings,
            object settingsObject,
            Action onSettingsChanged)
        {
            if (_pinnedTop.Count == 0 && _pinnedBottom.Count == 0) return rect;

            float topHeight = MeasureTotalHeight(_pinnedTop, settingsObject);
            float bottomHeight = MeasureTotalHeight(_pinnedBottom, settingsObject);
            if (!SettingsPinLayout.Fits(topHeight, bottomHeight, PinnedBandGap, rect.height))
            {
                _pinnedTop.Clear();
                _pinnedBottom.Clear();
                _scrollingSettings.Clear();
                _scrollingSettings.AddRange(visibleSettings);
                return rect;
            }

            Rect listRect = rect;
            if (topHeight > 0f)
            {
                DrawPinnedBand(
                    new Rect(rect.x, rect.y, rect.width, topHeight),
                    _pinnedTop,
                    settingsObject,
                    onSettingsChanged);
                Widgets.DrawLineHorizontal(
                    rect.x,
                    rect.y + topHeight + (PinnedBandGap / 2f),
                    rect.width);
                listRect.yMin += topHeight + PinnedBandGap;
            }

            if (bottomHeight > 0f)
            {
                float bandY = rect.yMax - bottomHeight;
                DrawPinnedBand(
                    new Rect(rect.x, bandY, rect.width, bottomHeight),
                    _pinnedBottom,
                    settingsObject,
                    onSettingsChanged);
                Widgets.DrawBoxSolid(new Rect(rect.x, bandY - PinnedBandGap, rect.width, 1f / Prefs.UIScale),
                    new Color(0.72f, 0.72f, 0.69f, 0.25f));
                listRect.yMax -= bottomHeight + PinnedBandGap;
            }

            return listRect;
        }

        /// <summary>
        /// Draws pinned entries directly, outside any scroll view.
        /// </summary>
        private void DrawPinnedBand(
            Rect bandRect,
            List<SettingDefinition> entries,
            object settingsObject,
            Action onSettingsChanged)
        {
            float curY = bandRect.y;
            for (int index = 0; index < entries.Count; index++)
            {
                SettingDefinition def = entries[index];
                float rowHeight = MeasureRowHeight(def, settingsObject);
                Rect rowRect = new Rect(
                    bandRect.x,
                    curY,
                    _measuredListWidth,
                    rowHeight);
                bool disabledByAncestor =
                    _hierarchy.IsDisabledByAncestor(def, settingsObject);
                SettingSuppression suppression = def.GetActiveSuppression(settingsObject);
                SettingSuppression inheritedSuppression = suppression ??
                    GetActiveAncestorSuppression(def, settingsObject);
                bool allowFocusedDisabledInteraction =
                    (disabledByAncestor || inheritedSuppression != null) &&
                    IsFocusedForcedVisibleSetting(def);

                if (string.Equals(def.Id, _pendingFocusSettingId, StringComparison.OrdinalIgnoreCase))
                {
                    FocusSetting(_pendingFocusSettingId);
                    _pendingFocusSettingId = null;
                }
                DrawFocusedSettingHighlight(rowRect, def, _hierarchy.GetDepth(def));
                DrawSettingRow(
                    rowRect,
                    def,
                    settingsObject,
                    (disabledByAncestor || inheritedSuppression != null) &&
                        !allowFocusedDisabledInteraction,
                    suppression,
                    _hierarchy.GetDepth(def),
                    null,
                    onSettingsChanged);
                curY += rowHeight;
            }
        }

        /// <summary>
        /// Draws a single setting row with indentation and disabled state.
        /// </summary>
        private void DrawSettingRow(
            Rect rect,
            SettingDefinition def,
            object settingsObject,
            bool isDisabledByParent,
            SettingSuppression suppression,
            int depth,
            Color? sectionColor,
            Action onSettingsChanged,
            string headingLabel = null,
            SettingsHeadingStyle? headingStyle = null,
            float? suppressionHeight = null,
            bool pointerInViewport = true,
            HashSet<string> drawnNumericControls = null)
        {
            string suppressionReason = suppression?.ResolveReason(settingsObject);
            if (_useLightSectionStyle && StartsSectionPanel(def))
            {
                rect.y += LightSectionTopSpace;
                rect.height -= LightSectionTopSpace + LightSectionBottomSpace;
            }

            bool hasNotice = !string.IsNullOrEmpty(suppressionReason);
            Rect controlRow = hasNotice
                ? new Rect(rect.x, rect.y, rect.width, rect.height - (suppressionHeight ?? MeasureSuppressionHeight(def, new RowText(this, def, settingsObject, headingLabel))))
                : rect;

            float gutter = LeftGutter();
            float indent = gutter + depth * IndentPerLevel;
            Rect contentRect = new Rect(controlRow.x + indent, controlRow.y, controlRow.width - indent, controlRow.height);
            if (PointerOverVisibleControl(pointerInViewport, rect))
            {
                Widgets.DrawHighlight(GetPanelRowRect(rect, def, depth));
            }

            bool disabled = isDisabledByParent || suppression != null;
            string label = headingLabel ?? GetSettingLabel(def);
            string tooltip = BuildTooltip(def);
            if (def.Type == SettingType.Color)
                tooltip = AppendTooltip(tooltip, ColorPreviewTooltip);
            if (!pointerInViewport) tooltip = null;

            FieldInfo field = null;
            if (!string.IsNullOrEmpty(def.FieldName))
            {
                field = settingsObject.GetType().GetField(def.FieldName,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            }

            bool isHovered = PointerOverVisibleControl(pointerInViewport, controlRow);
            IReadOnlyList<SettingSupersession> supersessions = LegacyReadOnlyCollections.EmptyList<SettingSupersession>();
            IReadOnlyList<SettingDefinition> supersededSettings = LegacyReadOnlyCollections.EmptyList<SettingDefinition>();
            if (isHovered && def.Supersessions != null && def.Supersessions.Count > 0)
            {
                supersessions = def.GetActiveSupersessions(settingsObject);
                supersededSettings = ResolveSupersededSettings(supersessions);
            }

            bool reserveResetSlot = ShowResetIcons && IsResettable(def, field);
            Rect visibleResetRect = default(Rect);
            bool hasVisibleReset = false;
            if (reserveResetSlot)
            {
                Rect resetRect;
                if (_useLightSectionStyle)
                {
                    // Every depth resets from the gutter, so a parent never shifts right of its children.
                    resetRect = new Rect(
                        contentRect.x - ResetButtonSize - ResetGutterGap,
                        contentRect.y + ((contentRect.height - ResetButtonSize) / 2f),
                        ResetButtonSize,
                        ResetButtonSize);
                }
                else if (depth > 0)
                {
                    resetRect = new Rect(
                        contentRect.x - ResetButtonSize,
                        contentRect.y + ((contentRect.height - ResetButtonSize) / 2f),
                        ResetButtonSize,
                        ResetButtonSize);
                }
                else
                {
                    resetRect = new Rect(
                        contentRect.x,
                        contentRect.y + ((contentRect.height - ResetButtonSize) / 2f),
                        ResetButtonSize,
                        ResetButtonSize);
                    contentRect.x += ResetIconSlotWidth;
                    contentRect.width = Mathf.Max(0f, contentRect.width - ResetIconSlotWidth);
                }

                if (HasNonDefaultValue(field, settingsObject, def))
                {
                    visibleResetRect = resetRect;
                    hasVisibleReset = true;
                    DrawResetButton(resetRect, disabled, pointerInViewport, () =>
                    {
                        if (ReferenceEquals(def, _hoveredColorPreviewDefinition))
                            EndHoveredColorPreview();
                        if (ResetSettingToDefault(field, settingsObject, def))
                        {
                            HandleSettingChanged(def, settingsObject, onSettingsChanged);
                        }
                    });
                }
            }

            if (supersededSettings.Count > 0)
            {
                contentRect.width = Mathf.Max(0f, contentRect.width - SupersessionAffordanceSlotWidth);
            }

            if (!disabled && isHovered && def.Type != SettingType.ReadOnly)
            {
                NotifySettingPreview(def, settingsObject, field);
            }

            bool subsection = _useLightSectionStyle &&
                (headingStyle ?? SettingsDocument.HeadingStyle(false, null, depth)) == SettingsHeadingStyle.Inline;
            if (_useLightSectionStyle)
            {
                // One control column for every depth: indentation moves labels, never controls.
                SettingWidgets.BeginControlColumn(ControlColumnLeft(controlRow.x, controlRow.width));
            }

            try
            {
                switch (def.Type)
                {
                    case SettingType.Bool:
                        if (LegacyBcl.IsNotNull(field) && object.Equals(field.FieldType, typeof(bool)))
                        {
                            bool boolValue = (bool)field.GetValue(settingsObject);
                            bool changed = (def.EmphasizeAsHeader || def.ControlsChildVisibility) && subsection
                                ? SettingWidgets.DrawSubsectionHeaderBool(
                                    contentRect,
                                    label,
                                    ref boolValue,
                                    sectionColor ?? def.HeaderColor,
                                    tooltip,
                                    disabled)
                                : def.EmphasizeAsHeader || def.ControlsChildVisibility
                                ? SettingWidgets.DrawHeaderBool(
                                    contentRect,
                                    label,
                                    ref boolValue,
                                    sectionColor ?? def.HeaderColor,
                                    tooltip,
                                    disabled,
                                    _useLightSectionStyle, headingStyle == SettingsHeadingStyle.Tree)
                                : SettingWidgets.DrawBool(
                                    contentRect,
                                    label,
                                    ref boolValue,
                                    tooltip,
                                    disabled);
                            if (changed)
                            {
                                field.SetValue(settingsObject, boolValue);
                                HandleSettingChanged(def, settingsObject, onSettingsChanged);
                                NotifySettingPreview(def, settingsObject, field);
                            }
                        }
                        break;
                    case SettingType.Int:
                        if (LegacyBcl.IsNotNull(field) && object.Equals(field.FieldType, typeof(int)))
                        {
                            int intValue = (int)field.GetValue(settingsObject);
                            int min = def.MinValue.HasValue
                                ? Mathf.RoundToInt(def.MinValue.Value)
                                : int.MinValue;
                            int max = def.MaxValue.HasValue
                                ? Mathf.RoundToInt(def.MaxValue.Value)
                                : int.MaxValue;
                            if (min > max)
                            {
                                int temporary = min;
                                min = max;
                                max = temporary;
                            }

                            if (SettingWidgets.DrawInt(contentRect, label, ref intValue, min, max, tooltip, disabled))
                            {
                                field.SetValue(settingsObject, intValue);
                                HandleSettingChanged(def, settingsObject, onSettingsChanged);
                                NotifySettingPreview(def, settingsObject, field);
                            }
                        }
                        break;
                    case SettingType.NumericInt:
                        if (LegacyBcl.IsNotNull(field) && object.Equals(field.FieldType, typeof(int)))
                        {
                            int intValue = (int)field.GetValue(settingsObject);
                            int min = def.MinValue.HasValue
                                ? Mathf.RoundToInt(def.MinValue.Value)
                                : int.MinValue;
                            int max = def.MaxValue.HasValue
                                ? Mathf.RoundToInt(def.MaxValue.Value)
                                : int.MaxValue;
                            if (min > max)
                            {
                                int temporary = min;
                                min = max;
                                max = temporary;
                            }

                            if (SettingWidgets.DrawNumericInt(contentRect, label, ref intValue, min, max, tooltip,
                                disabled, drawnNumericControls))
                            {
                                field.SetValue(settingsObject, intValue);
                                HandleSettingChanged(def, settingsObject, onSettingsChanged);
                                NotifySettingPreview(def, settingsObject, field);
                            }
                        }
                        break;
                    case SettingType.Float:
                        if (LegacyBcl.IsNotNull(field) &&
                            (object.Equals(field.FieldType, typeof(float)) || object.Equals(field.FieldType, typeof(double))))
                        {
                            float floatValue = Convert.ToSingle(field.GetValue(settingsObject));
                            float min = def.MinValue ?? 0f;
                            float max = def.MaxValue ?? 1f;
                            if (min > max)
                            {
                                float temporary = min;
                                min = max;
                                max = temporary;
                            }

                            if (SettingWidgets.DrawFloat(
                                    contentRect,
                                    label,
                                    ref floatValue,
                                    min,
                                    max,
                                    def.MinLabel,
                                    def.MaxLabel,
                                    def.ValueFormat,
                                    tooltip,
                                    disabled))
                            {
                                field.SetValue(settingsObject, object.Equals(field.FieldType, typeof(double))
                                    ? (object)(double)floatValue
                                    : floatValue);
                                HandleSettingChanged(def, settingsObject, onSettingsChanged);
                                NotifySettingPreview(def, settingsObject, field);
                            }
                        }
                        break;
                    case SettingType.Slider:
                        if (LegacyBcl.IsNotNull(field) && object.Equals(field.FieldType, typeof(float)))
                        {
                            float floatValue = (float)field.GetValue(settingsObject);
                            string readout = def.SliderValueFormatter != null
                                ? def.SliderValueFormatter(floatValue)
                                : null;
                            if (SettingWidgets.DrawSlider(
                                    contentRect,
                                    label,
                                    ref floatValue,
                                    def.SliderMin,
                                    def.SliderMax,
                                    readout,
                                    tooltip,
                                    disabled,
                                    def.SliderStep))
                            {
                                field.SetValue(settingsObject, floatValue);
                                HandleSettingChanged(def, settingsObject, onSettingsChanged);
                                NotifySettingPreview(def, settingsObject, field);
                            }
                        }
                        break;
                    case SettingType.Color:
                        if (LegacyBcl.IsNotNull(field) && object.Equals(field.FieldType, typeof(Color)))
                        {
                            Color colorValue = (Color)field.GetValue(settingsObject);
                            if (!disabled && isHovered)
                            {
                                ColorPreviewSink?.PreviewHover(def, colorValue);
                                BeginHoveredColorPreview(def, settingsObject, colorValue);
                            }

                            SettingWidgets.DrawColor(contentRect, label, ref colorValue, tooltip, disabled,
                                (current, onSelected) =>
                                {
                                    EndHoveredColorPreview();
                                    ColorPreviewSink?.BeginPicker(def, current);
                                    ColorPreviewTransactionSink?.Begin(def, settingsObject, current);
                                    bool previewEnded = false;
                                    bool previewRestored = false;
                                    bool closeCommitted = false;
                                    Color committedColor = current;
                                    Action endPreview = () =>
                                    {
                                        if (previewEnded)
                                        {
                                            return;
                                        }

                                        previewEnded = true;
                                        ColorPreviewSink?.EndPicker(def);
                                    };
                                    Action restorePreview = () =>
                                    {
                                        if (previewRestored)
                                        {
                                            return;
                                        }

                                        previewRestored = true;
                                        ColorPreviewTransactionSink?.Restore(
                                            def,
                                            settingsObject,
                                            committedColor);
                                    };
                                    var dialog = new Spine.UI.ColourPicker.Dialog_ColourPicker(current, (newColor, closing) =>
                                    {
                                        field.SetValue(settingsObject, newColor);
                                        HandleSettingChanged(def, settingsObject, onSettingsChanged);
                                        ColorPreviewTransactionSink?.Commit(def, settingsObject, newColor);
                                        committedColor = newColor;
                                        closeCommitted = closing;
                                        onSelected?.Invoke(newColor);
                                    }, previewCallback: newColor =>
                                    {
                                        ColorPreviewSink?.PreviewPicker(def, newColor);
                                        ColorPreviewTransactionSink?.Preview(def, settingsObject, newColor);
                                    });
                                    dialog.onCancel = () =>
                                    {
                                        restorePreview();
                                        endPreview();
                                    };
                                    dialog.onPostClose = () =>
                                    {
                                        if (!closeCommitted)
                                        {
                                            restorePreview();
                                        }

                                        endPreview();
                                    };

                                    Find.WindowStack.Add(dialog);
                                }, EditColorLabel);
                        }
                        break;
                    case SettingType.Enum:
                        if ((LegacyBcl.IsNotNull(field) || def.ValueGetter != null) && LegacyBcl.IsNotNull(def.EnumType))
                        {
                            object current = def.ValueGetter != null
                                ? def.ValueGetter(settingsObject)
                                : field.GetValue(settingsObject);
                            SettingWidgets.DrawEnum(contentRect, label, current, def.EnumType, tooltip, disabled, selected =>
                            {
                                if (def.ValueSetter != null)
                                {
                                    def.ValueSetter(settingsObject, selected);
                                }
                                else
                                {
                                    field.SetValue(settingsObject, selected);
                                }
                                HandleSettingChanged(def, settingsObject, onSettingsChanged);
                                NotifySettingPreview(def, settingsObject, field);
                            }, def.EnumLabelProvider, def.EnumDescriptionProvider);
                        }
                        break;
                    case SettingType.Button:
                        if (SettingWidgets.DrawButton(contentRect, label, tooltip, disabled))
                        {
                            HandleSettingChanged(def, settingsObject, onSettingsChanged);
                            NotifySettingPreview(def, settingsObject, field);
                        }
                        break;
                    case SettingType.Header:
                        Color previousColor = GUI.color;
                        if (disabled)
                        {
                            GUI.color = Color.gray;
                        }

                        if (subsection)
                        {
                            SettingWidgets.DrawSubsectionHeader(contentRect, label, sectionColor ?? def.HeaderColor);
                        }
                        else
                        {
                            SettingWidgets.DrawHeader(contentRect, label, sectionColor ?? def.HeaderColor,
                                _useLightSectionStyle, headingStyle == SettingsHeadingStyle.Tree);
                        }

                        GUI.color = previousColor;
                        break;
                    case SettingType.Spacer:
                        SettingWidgets.DrawSpacer(contentRect);
                        break;
                    case SettingType.DropdownListAdder:
                        SettingWidgets.DrawDropdownListAdder(
                            contentRect,
                            label,
                            def.DropdownOptionsProvider,
                            def.OnOptionAdded,
                            tooltip,
                            disabled);
                        break;
                    case SettingType.Custom:
                        if (def.CustomDrawer != null &&
                            def.CustomDrawer(contentRect, label, tooltip, settingsObject, disabled))
                        {
                            HandleSettingChanged(def, settingsObject, onSettingsChanged);
                            NotifySettingPreview(def, settingsObject, null);
                        }
                        break;
                    case SettingType.ReadOnly:
                        SettingWidgets.DrawReadOnly(
                            contentRect,
                            label,
                            def.ReadOnlyValueProvider?.Invoke(settingsObject),
                            tooltip,
                            disabled);
                        break;
                }
            }
            finally
            {
                if (_useLightSectionStyle)
                {
                    SettingWidgets.EndControlColumn();
                }
            }

            if (supersededSettings.Count > 0 && isHovered)
            {
                Rect affordanceRect = new Rect(
                    controlRow.xMax - SupersessionAffordanceSize - 2f,
                    controlRow.center.y - (SupersessionAffordanceSize / 2f),
                    SupersessionAffordanceSize,
                    SupersessionAffordanceSize);
                DrawSupersessionAffordance(
                    affordanceRect,
                    def,
                    supersessions,
                    supersededSettings,
                    settingsObject);
            }

            if (hasNotice)
            {
                DrawSuppressionNotice(
                    new Rect(
                        controlRow.x + indent,
                        controlRow.yMax,
                        Mathf.Max(0f, rect.width - indent),
                        rect.height - controlRow.height),
                    suppression,
                    suppressionReason,
                    settingsObject,
                    pointerInViewport);
            }

            if (pointerInViewport && !string.IsNullOrEmpty(tooltip) &&
                !DescribedFloatMenu.AnyOpen &&
                (!hasVisibleReset || !Mouse.IsOver(visibleResetRect)))
            {
                TooltipHandler.TipRegion(controlRow, tooltip);
                if (Mouse.IsOver(controlRow))
                {
                    OnSettingTooltipViewed?.Invoke(def, settingsObject);
                }
            }
        }

        private void NotifySettingPreview(
            SettingDefinition definition,
            object settingsObject,
            FieldInfo field)
        {
            if (OnSettingPreview == null || definition == null || definition.Type == SettingType.Color)
            {
                return;
            }

            object currentValue = definition.ValueGetter != null
                ? definition.ValueGetter(settingsObject)
                : LegacyBcl.IsNotNull(field)
                    ? field.GetValue(settingsObject)
                    : settingsObject;
            OnSettingPreview(definition, settingsObject, currentValue);
        }

        private IReadOnlyList<SettingDefinition> ResolveSupersededSettings(
            IReadOnlyList<SettingSupersession> supersessions)
        {
            if (supersessions == null || supersessions.Count == 0)
            {
                return LegacyReadOnlyCollections.EmptyList<SettingDefinition>();
            }

            var resolved = new List<SettingDefinition>(supersessions.Count);
            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < supersessions.Count; i++)
            {
                SettingSupersession supersession = supersessions[i];
                if (supersession == null || string.IsNullOrEmpty(supersession.SupersededSettingId) ||
                    !seenIds.Add(supersession.SupersededSettingId))
                {
                    continue;
                }

                SettingDefinition target = _hierarchy.GetById(supersession.SupersededSettingId);
                if (target != null)
                {
                    resolved.Add(target);
                }
            }

            return LegacyReadOnlyCollections.WrapList(resolved);
        }

        private void DrawSupersessionAffordance(
            Rect rect,
            SettingDefinition source,
            IReadOnlyList<SettingSupersession> supersessions,
            IReadOnlyList<SettingDefinition> supersededSettings,
            object settingsObject)
        {
            string tooltip = SupersessionAffordanceTooltip;
            var affectedLabels = new List<string>(supersededSettings.Count);
            for (int i = 0; i < supersededSettings.Count; i++)
            {
                affectedLabels.Add(GetSettingLabel(supersededSettings[i]));
            }

            if (affectedLabels.Count > 0)
            {
                tooltip = AppendTooltip(tooltip, string.Join(", ", affectedLabels.ToArray()));
            }

            TooltipHandler.TipRegion(rect, tooltip);
            if (Widgets.ButtonText(rect, SupersessionAffordanceLabel))
            {
                OpenSupersessionMenu(source, supersessions, supersededSettings, settingsObject);
                Event.current?.Use();
            }
        }

        private void OpenSupersessionMenu(
            SettingDefinition source,
            IReadOnlyList<SettingSupersession> supersessions,
            IReadOnlyList<SettingDefinition> supersededSettings,
            object settingsObject)
        {
            var options = new List<FloatMenuOption>(supersededSettings.Count);
            var descriptions = new Dictionary<FloatMenuOption, string>();
            for (int i = 0; i < supersededSettings.Count; i++)
            {
                SettingDefinition target = supersededSettings[i];
                SettingSupersession supersession = FindSupersession(supersessions, target.Id);
                string label = supersession?.LinkLabel ?? GetSettingLabel(target);
                SettingDefinition localTarget = target;
                var option = new FloatMenuOption(
                    label,
                    () => JumpToSetting(localTarget, settingsObject));
                options.Add(option);
                descriptions[option] = string.IsNullOrEmpty(supersession?.Description)
                    ? $"{GetSettingLabel(source)} currently takes precedence over {GetSettingLabel(target)}."
                    : supersession.Description;
            }

            if (options.Count == 0)
            {
                return;
            }

            Find.WindowStack.Add(new DescribedFloatMenu(
                options,
                null,
                GetSettingLabel(source),
                SupersessionMenuDescription,
                descriptions));
        }

        private static SettingSupersession FindSupersession(
            IReadOnlyList<SettingSupersession> supersessions,
            string targetId)
        {
            if (supersessions == null || string.IsNullOrEmpty(targetId))
            {
                return null;
            }

            for (int i = 0; i < supersessions.Count; i++)
            {
                SettingSupersession supersession = supersessions[i];
                if (supersession != null &&
                    string.Equals(supersession.SupersededSettingId, targetId, StringComparison.OrdinalIgnoreCase))
                {
                    return supersession;
                }
            }

            return null;
        }

        private string GetSettingLabel(SettingDefinition definition)
        {
            return GetLabel?.Invoke(definition) ?? definition?.Label ?? definition?.Id ?? string.Empty;
        }

        private void BeginHoveredColorPreview(
            SettingDefinition definition,
            object settingsObject,
            Color color)
        {
            if (ColorPreviewTransactionSink == null)
            {
                return;
            }

            _hoveredColorPreviewObservedThisDraw = true;
            if (!_hoveredColorPreviewActive ||
                !ReferenceEquals(_hoveredColorPreviewDefinition, definition) ||
                !ReferenceEquals(_hoveredColorPreviewSettingsObject, settingsObject))
            {
                EndHoveredColorPreview();
                _hoveredColorPreviewDefinition = definition;
                _hoveredColorPreviewSettingsObject = settingsObject;
                _hoveredColorPreviewOriginal = color;
                _hoveredColorPreviewActive = true;
                TrackHoveredPreviewWindow();
                ColorPreviewTransactionSink.Begin(definition, settingsObject, color);
            }

            ColorPreviewTransactionSink.Preview(definition, settingsObject, color);
        }

        private void TrackHoveredPreviewWindow()
        {
            var window = Find.WindowStack?.WindowOfType<Dialog_ModSettings>();
            if (window == null) return;
            if (!_previewCloseHookAttempted)
            {
                _previewCloseHookAttempted = true;
                try
                {
                    MethodInfo close = AccessTools.Method(typeof(Dialog_ModSettings), nameof(Window.PreClose));
                    if (LegacyBcl.IsNull(close))
                        throw new MissingMethodException(typeof(Dialog_ModSettings).FullName, nameof(Window.PreClose));
                    var harmony = new HarmonyLib.Harmony(SpinePatchOwner.For("CoolNether123.Spine.SettingsPreview"));
                    harmony.Patch(close, prefix: new HarmonyMethod(typeof(SettingsListDrawer), nameof(BeforeSettingsClose)));
                    _previewCloseHookInstalled = true;
                }
                catch (Exception error)
                {
                    MMLog.WarnOnce("SettingsPreview.CloseHook", "Could not install the color preview close hook: " + error.Message);
                }
            }
            if (_previewCloseHookInstalled) HoveredPreviewWindows[this] = window;
        }

        private static void BeforeSettingsClose(Window __instance)
        {
            foreach (var preview in HoveredPreviewWindows.ToArray())
            {
                if (!ReferenceEquals(preview.Value, __instance)) continue;
                try { preview.Key.EndHoveredColorPreview(); }
                catch (Exception error)
                {
                    MMLog.WarnOnce("SettingsPreview.Close", "Could not restore the color preview: " + error.Message);
                }
            }
        }

        private void EndHoveredColorPreview()
        {
            if (!_hoveredColorPreviewActive) return;

            var definition = _hoveredColorPreviewDefinition;
            var settingsObject = _hoveredColorPreviewSettingsObject;
            _hoveredColorPreviewDefinition = null;
            _hoveredColorPreviewSettingsObject = null;
            _hoveredColorPreviewActive = false;
            HoveredPreviewWindows.Remove(this);
            ColorPreviewTransactionSink?.Restore(definition, settingsObject, _hoveredColorPreviewOriginal);
        }

        private static string AppendTooltip(string tooltip, string addition)
        {
            if (string.IsNullOrEmpty(addition))
            {
                return tooltip;
            }

            return string.IsNullOrEmpty(tooltip)
                ? addition
                : tooltip + "\n\n" + addition;
        }

        // Opted-in pages reserve the reset gutter on every row so all depths share one label origin.
        private float LeftGutter()
        {
            return _useLightSectionStyle && ShowResetIcons ? ResetButtonSize + ResetGutterGap : 0f;
        }

        // Measured from the unindented row, so the column is identical at every depth.
        private float ControlColumnLeft(float rowX, float rowWidth)
        {
            float gutter = LeftGutter();
            return rowX + gutter + Mathf.Max(0f, rowWidth - gutter) * ControlColumnFraction;
        }

        private float MeasureRowHeight(SettingDefinition def, object settingsObject, int? visualDepth = null,
            string headingLabel = null, SettingsHeadingStyle? headingStyle = null, float? suppressionHeight = null)
        {
            int depth = visualDepth ?? _hierarchy.GetDepth(def);
            float labelWidth;
            if (_useLightSectionStyle)
            {
                float labelX = LeftGutter() + depth * IndentPerLevel;
                bool labelRunsToCheckbox = StartsSectionPanel(def) || def.Type == SettingType.Bool;
                labelWidth = labelRunsToCheckbox
                    ? _measuredListWidth - labelX - HeaderCheckboxSlotWidth - SupersessionAffordanceSlotWidth
                    : ControlColumnLeft(0f, _measuredListWidth) - labelX - 6f;
                labelWidth = Mathf.Max(1f, labelWidth);
            }
            else
            {
                float contentWidth = Mathf.Max(1f, _measuredListWidth -
                    (depth + 1) * IndentPerLevel - ResetIconSlotWidth - SupersessionAffordanceSlotWidth);
                labelWidth = Mathf.Max(1f, contentWidth * 0.48f - 8f);
            }

            var style = headingStyle ?? SettingsDocument.HeadingStyle(false, null, depth);
            GameFont labelFont = _useLightSectionStyle && StartsSectionPanel(def) && style != SettingsHeadingStyle.Inline
                ? GameFont.Medium
                : GameFont.Small;
            float controlHeight = Mathf.Max(RowHeight, MeasureText(headingLabel ?? GetSettingLabel(def), labelWidth, labelFont) + 8f);
            float sectionSpace = _useLightSectionStyle && StartsSectionPanel(def)
                ? LightSectionTopSpace + LightSectionBottomSpace
                : 0f;
            return controlHeight + sectionSpace +
                (suppressionHeight ?? MeasureSuppressionHeight(def, new RowText(this, def, settingsObject, headingLabel)));
        }

        private static float MeasureText(string text, float width, GameFont font)
        {
            GameFont oldFont = Text.Font;
            bool oldWrap = Text.WordWrap;
            try
            {
                Text.Font = font;
                Text.WordWrap = true;
                return Text.CalcHeight(text ?? string.Empty, Mathf.Max(1f, width));
            }
            finally
            {
                Text.Font = oldFont;
                Text.WordWrap = oldWrap;
            }
        }

        private float MeasureSuppressionHeight(SettingDefinition definition, RowText text)
        {
            if (string.IsNullOrEmpty(text.Reason)) return 0f;

            float width = Mathf.Max(1f, _measuredListWidth - (_hierarchy.GetDepth(definition) + 1) * IndentPerLevel);
            float height = MeasureText(text.Reason, width, GameFont.Small) + 4f;
            if (text.SuppressionLink != null) height += MeasureText(text.SuppressionLink, width, GameFont.Small) + 4f;
            if (text.ExternalLink != null) height += MeasureText(text.ExternalLink, width, GameFont.Small) + 4f;
            return height;
        }

        private float MeasureTotalHeight(List<SettingDefinition> settings, object settingsObject)
        {
            float total = 0f;
            for (int i = 0; i < settings.Count; i++)
            {
                total += MeasureRowHeight(settings[i], settingsObject);
            }

            return total;
        }

        private string BuildTooltip(SettingDefinition def)
        {
            string tooltip = GetTooltip?.Invoke(def) ?? def.Tooltip ?? string.Empty;

            // Append parent chain info for children
            if (!string.IsNullOrEmpty(def.ParentId))
            {
                var parent = _hierarchy.GetParent(def);
                var grandParent = _hierarchy.GetParent(parent);

                List<string> parentParts = new List<string>();
                if (parent != null)
                {
                    parentParts.Add(GetLabel?.Invoke(parent) ?? parent.Label ?? parent.Id);
                }
                if (grandParent != null)
                {
                    parentParts.Add(GetLabel?.Invoke(grandParent) ?? grandParent.Label ?? grandParent.Id);
                }

                if (parentParts.Count > 0)
                {
                    if (!string.IsNullOrEmpty(tooltip))
                    {
                        tooltip += "\n\n";
                    }

                    tooltip += parentParts.Count == 1
                        ? $"Parent: {parentParts[0]}"
                        : $"Parent chain: {string.Join(" \u203A ", parentParts.ToArray())}";
                }
            }

            return tooltip;
        }

        private SettingSuppression GetActiveAncestorSuppression(
            SettingDefinition setting,
            object settingsObject)
        {
            foreach (SettingDefinition ancestor in _hierarchy.GetAncestors(setting))
            {
                SettingSuppression suppression = ancestor.GetActiveSuppression(settingsObject);
                if (suppression != null)
                {
                    return suppression;
                }
            }

            return null;
        }

        private static bool HasExternalSuppressionAction(SettingSuppression suppression)
        {
            return suppression != null &&
                !string.IsNullOrEmpty(suppression.ExternalActionUrl);
        }

        private void DrawSuppressionNotice(
            Rect rect,
            SettingSuppression suppression,
            string reason,
            object settingsObject, bool pointerInViewport)
        {
            GameFont oldFont = Text.Font;
            TextAnchor oldAnchor = Text.Anchor;
            Color oldColor = GUI.color;
            bool oldWordWrap = Text.WordWrap;
            Text.Font = GameFont.Small;
            Text.WordWrap = true;

            try
            {
                float reasonWidth = rect.width;
                Rect reasonRect = new Rect(rect.x, rect.y, reasonWidth, MeasureText(reason, reasonWidth, GameFont.Small));
                float nextY = reasonRect.yMax + 4f;
                GUI.color = SuppressionNoticeColor;
                Widgets.Label(reasonRect, reason);

                if (HasExternalSuppressionAction(suppression))
                {
                    string actionLabel = string.IsNullOrEmpty(suppression.ExternalActionLabel)
                        ? "Open"
                        : suppression.ExternalActionLabel;
                    float actionWidth = rect.width;
                    float actionX = rect.x;
                    if (actionX + actionWidth <= rect.xMax)
                    {
                        Rect actionRect = new Rect(actionX, nextY, actionWidth, MeasureText(actionLabel, actionWidth, GameFont.Small));
                        nextY = actionRect.yMax + 4f;
                        bool hovered = PointerOverVisibleControl(pointerInViewport, actionRect);
                        GUI.color = hovered ? Color.white : SuppressionLinkColor;
                        bool clicked = Widgets.ButtonText(
                            actionRect,
                            actionLabel,
                            drawBackground: false,
                            doMouseoverSound: true,
                            textColor: GUI.color,
                            active: true
#if RWT_BUTTON_TEXT_OVERRIDE_TEXT_ANCHOR
                            ,
                            overrideTextAnchor: TextAnchor.MiddleLeft);
#else
                            );
#endif
                        Widgets.DrawLineHorizontal(
                            actionRect.x,
                            actionRect.yMax - 3f,
                            actionWidth);
                        if (pointerInViewport && !string.IsNullOrEmpty(suppression.ExternalActionTooltip))
                        {
                            TooltipHandler.TipRegion(actionRect, suppression.ExternalActionTooltip);
                        }

                        if (clicked)
                        {
                            SteamUtility.OpenUrl(suppression.ExternalActionUrl);
                        }
                    }
                }

                SettingDefinition suppressor = _hierarchy.GetById(suppression.SuppressorSettingId);
                if (suppressor == null)
                {
                    return;
                }

                string linkText = suppression.LinkLabel ??
                    GetLabel?.Invoke(suppressor) ?? suppressor.Label ?? suppressor.Id;
                float linkWidth = rect.width;
                Rect linkRect = new Rect(rect.x, nextY, linkWidth, MeasureText(linkText, linkWidth, GameFont.Small));
                bool linkHovered = PointerOverVisibleControl(pointerInViewport, linkRect);
                GUI.color = linkHovered ? Color.white : SuppressionLinkColor;
                Widgets.Label(linkRect, linkText);
                Widgets.DrawLineHorizontal(linkRect.x, linkRect.yMax - 3f, linkWidth);
                if (pointerInViewport) TooltipHandler.TipRegion(linkRect, SuppressionLinkTooltip);
                if (Widgets.ButtonInvisible(linkRect))
                {
                    JumpToSuppressor(suppressor, settingsObject);
                    Event.current?.Use();
                }
            }
            finally
            {
                Text.Font = oldFont;
                Text.Anchor = oldAnchor;
                Text.WordWrap = oldWordWrap;
                GUI.color = oldColor;
            }
        }

        private void JumpToSuppressor(
            SettingDefinition suppressor,
            object settingsObject)
        {
            JumpToSetting(suppressor, settingsObject);
        }

        private void JumpToSetting(
            SettingDefinition target,
            object settingsObject)
        {
            if (target == null)
            {
                return;
            }

            PrepareContextNavigation(ContextualSettingsTarget.Exact(target.Id), settingsObject);
        }

        private List<SettingDefinition> BuildVisibleSettings(
            object settingsObject,
            SettingsViewMode viewMode,
            bool useSearch)
        {
            return BuildVisibleSettings(settingsObject, viewMode, useSearch, _toolbarFilter);
        }

        private List<SettingDefinition> BuildVisibleSettings(
            object settingsObject,
            SettingsViewMode viewMode,
            bool useSearch,
            SettingsFilterDefinition toolbarFilter)
        {
            IEnumerable<SettingDefinition> source = useSearch
                ? _hierarchy.Search(_searchQuery, viewMode, settingsObject, GetLabel, GetTooltip)
                : _hierarchy.GetFlattenedForView(viewMode, settingsObject);

            var visibleSettings = new List<SettingDefinition>();
            foreach (var setting in source)
            {
                if (!MatchesFilter(setting, settingsObject, toolbarFilter))
                    continue;

                if (!useSearch && !_showNavigation &&
                    _hierarchy.IsDisabledByAncestor(setting, settingsObject) &&
                    !IsForcedVisibleThroughDisabledAncestor(setting))
                    continue;

                visibleSettings.Add(setting);
            }

            return visibleSettings;
        }

        private bool MatchesFilter(SettingDefinition setting, object settingsObject, SettingsFilterDefinition filter)
            => FilterMatchDistance(setting, settingsObject, filter) < int.MaxValue;

        private int FilterMatchDistance(SettingDefinition setting, object settingsObject, SettingsFilterDefinition filter)
        {
            if (filter == null) return 0;
            int distance = 0;
            for (var candidate = setting; candidate != null; candidate = _hierarchy.GetParent(candidate))
            {
                if (filter.Matches(candidate, settingsObject)) return distance;
                if (!filter.IncludeChildrenOfMatches) break;
                distance++;
            }
            return int.MaxValue;
        }

        private void DrawEmptyState(Rect rect, object settingsObject, ref SettingsViewMode viewMode)
        {
            EmptyStateAction action = GetEmptyStateAction(settingsObject, viewMode);
            if (action != null)
            {
                if (DrawClickableEmptyState(rect, action.Label))
                {
                    if (action.SwitchToViewMode.HasValue)
                    {
                        viewMode = action.SwitchToViewMode.Value;
                    }

                    action.Action?.Invoke();
                }
                return;
            }

            Widgets.Label(rect, NoResultsLabel);
        }

        private EmptyStateAction GetEmptyStateAction(object settingsObject, SettingsViewMode viewMode)
        {
            bool isSearching = !LegacyBcl.IsNullOrWhiteSpace(_searchQuery);
            bool hasFilter = _toolbarFilter != null;
            if (!isSearching)
            {
                if (hasFilter)
                {
                    return new EmptyStateAction("Remove filter for more settings", ClearActiveFilter);
                }

                return null;
            }

            SettingsFilterDefinition suggestedFilter = FindSuggestedFilter(settingsObject, viewMode);
            if (suggestedFilter != null)
            {
                return new EmptyStateAction(
                    $"Change to {suggestedFilter.Label ?? suggestedFilter.Id} filter for those settings",
                    () => ApplySuggestedFilter(suggestedFilter, settingsObject, viewMode));
            }

            if (hasFilter)
            {
                var unfilteredMatches = BuildVisibleSettings(
                    settingsObject,
                    viewMode,
                    useSearch: true,
                    toolbarFilter: null);
                if (unfilteredMatches.Count > 0)
                {
                    return new EmptyStateAction("Remove filter for more settings", ClearActiveFilter);
                }
            }

            if (viewMode == SettingsViewMode.Simple)
            {
                var advancedMatches = BuildVisibleSettings(
                    settingsObject,
                    SettingsViewMode.Advanced,
                    useSearch: true,
                    toolbarFilter: _toolbarFilter);
                if (advancedMatches.Count > 0)
                {
                    return EmptyStateAction.SwitchView(
                        "Switch to advanced mode for more settings",
                        SettingsViewMode.Advanced);
                }

                if (hasFilter)
                {
                    var advancedUnfilteredMatches = BuildVisibleSettings(
                        settingsObject,
                        SettingsViewMode.Advanced,
                        useSearch: true,
                        toolbarFilter: null);
                    if (advancedUnfilteredMatches.Count > 0)
                    {
                        return new EmptyStateAction("Remove filter for more settings", ClearActiveFilter);
                    }
                }
            }

            return null;
        }

        private SettingsFilterDefinition FindSuggestedFilter(object settingsObject, SettingsViewMode viewMode)
        {
            if (Filters == null || Filters.Count == 0 || LegacyBcl.IsNullOrWhiteSpace(_searchQuery))
            {
                return null;
            }

            foreach (var filter in Filters)
            {
                if (!IsToolbarChoice(filter) || IsActiveFilter(filter))
                {
                    continue;
                }

                if (FilterTextMatchesSearch(filter))
                {
                    return filter;
                }
            }

            foreach (var filter in Filters)
            {
                if (!IsToolbarChoice(filter) || IsActiveFilter(filter))
                {
                    continue;
                }

                var matches = BuildVisibleSettings(
                    settingsObject,
                    viewMode,
                    useSearch: true,
                    toolbarFilter: filter);
                if (matches.Count > 0)
                {
                    return filter;
                }
            }

            return null;
        }

        private bool FilterTextMatchesSearch(SettingsFilterDefinition filter)
        {
            string needle = (_searchQuery ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(needle) || filter == null)
            {
                return false;
            }

            string text = $"{filter.Id} {filter.Label} {filter.Tooltip} {filter.Category} {filter.CategoryLabel}".ToLowerInvariant();
            return text.Contains(needle);
        }

        private void ApplySuggestedFilter(
            SettingsFilterDefinition filter,
            object settingsObject,
            SettingsViewMode viewMode)
        {
            ApplyFilter(filter);
            var matchesWithSearch = BuildVisibleSettings(settingsObject, viewMode, useSearch: true);
            if (matchesWithSearch.Count == 0)
            {
                ClearSearch();
            }
        }

        private bool DrawClickableEmptyState(Rect rect, string label)
        {
            Rect labelRect = new Rect(rect.x, rect.y, rect.width, 28f);
            Color oldColor = GUI.color;
            Event evt = Event.current;
            bool hovered = evt != null && labelRect.Contains(evt.mousePosition);
            GUI.color = hovered ? Color.white : new Color(0.8f, 0.85f, 1f);
            Widgets.Label(labelRect, label);
            Vector2 size = Text.CalcSize(label);
            float underlineWidth = Mathf.Min(size.x, labelRect.width);
            Widgets.DrawLineHorizontal(labelRect.x, labelRect.y + size.y + 1f, underlineWidth);
            GUI.color = oldColor;

            if (Widgets.ButtonInvisible(labelRect))
            {
                Event.current?.Use();
                return true;
            }

            return false;
        }

        private void DrawClearFilterRow(Rect rect)
        {
            const string label = "Clear filter";
            GameFont oldFont = Text.Font;
            TextAnchor oldAnchor = Text.Anchor;
            Color oldColor = GUI.color;
            Text.Font = GameFont.Small;
            Vector2 labelSize = Text.CalcSize(label);
            float width = ClearFilterIconSize + ClearFilterIconGap + labelSize.x;
            Rect buttonRect = new Rect(
                rect.center.x - (width / 2f),
                rect.y + ((rect.height - Mathf.Max(ClearFilterIconSize, labelSize.y)) / 2f),
                width,
                Mathf.Max(ClearFilterIconSize, labelSize.y));
            Rect iconRect = new Rect(
                buttonRect.x,
                buttonRect.center.y - (ClearFilterIconSize / 2f),
                ClearFilterIconSize,
                ClearFilterIconSize);
            Rect labelRect = new Rect(
                iconRect.xMax + ClearFilterIconGap,
                buttonRect.y,
                labelSize.x,
                buttonRect.height);

            Rect hitRect = new Rect(
                buttonRect.x - 4f,
                buttonRect.y - 4f,
                buttonRect.width + 8f,
                buttonRect.height + 8f);
            Widgets.DrawHighlightIfMouseover(hitRect);
            EnsureUiTexturesLoaded();
            GUI.DrawTexture(iconRect, ClearIcon);
            Text.Anchor = TextAnchor.MiddleLeft;
            Widgets.Label(labelRect, label);
            Text.Font = oldFont;
            Text.Anchor = oldAnchor;
            GUI.color = oldColor;

            if (Widgets.ButtonInvisible(hitRect, true))
            {
                ClearToolbarFilter();
                Event.current?.Use();
            }
        }

        private void ApplyFilter(SettingsFilterDefinition filter)
        {
            _toolbarFilter = filter;
            _activeFilter = filter;
            _scrollPosition = Vector2.zero;
        }

        private void ClearToolbarFilter()
        {
            ClearActiveFilter();
        }

        private bool IsActiveFilter(SettingsFilterDefinition filter)
        {
            return ReferenceEquals(filter, _activeFilter);
        }

        private void ClearActiveFilter()
        {
            if (_activeFilter == null)
                return;

            _toolbarFilter = null;
            _activeFilter = null;
            _scrollPosition = Vector2.zero;
        }

        private bool TryHandleSearchResultDoubleClick(
            Rect rowRect,
            SettingDefinition target,
            object settingsObject,
            SettingsViewMode viewMode,
            float listHeight)
        {
            Event evt = Event.current;
            if (evt == null ||
                evt.type != EventType.MouseDown ||
                evt.button != 0 ||
                !rowRect.Contains(evt.mousePosition))
            {
                return false;
            }

            string targetId = target?.Id;
            float now = Time.realtimeSinceStartup;
            bool sameTarget = !string.IsNullOrEmpty(targetId) &&
                string.Equals(_lastSearchClickSettingId, targetId, StringComparison.OrdinalIgnoreCase);
            bool quickEnough = _lastSearchClickTime >= 0f &&
                now - _lastSearchClickTime <= SearchResultDoubleClickMaxSeconds;
            bool closeEnough =
                Vector2.Distance(_lastSearchClickPosition, evt.mousePosition) <= SearchResultDoubleClickMoveTolerance;

            if (!sameTarget || !quickEnough || !closeEnough || evt.clickCount != 2)
            {
                _lastSearchClickSettingId = targetId;
                _lastSearchClickTime = now;
                _lastSearchClickPosition = evt.mousePosition;
                return false;
            }

            _lastSearchClickSettingId = null;
            _lastSearchClickTime = -1f;
            JumpToSetting(target, settingsObject);
            evt.Use();
            return true;
        }

        private void ClearSearch()
        {
            _searchWidget.Reset();
            _searchWidget.Unfocus();
            _searchQuery = string.Empty;
            _lastSearchClickSettingId = null;
            _lastSearchClickTime = -1f;
        }

        private void FocusSetting(string settingId)
        {
            if (string.IsNullOrEmpty(settingId))
            {
                return;
            }

            _highlightedSettingId = settingId;
            _highlightStartedAt = Time.realtimeSinceStartup;
        }

        private void RevealDisabledAncestorChain(string settingId)
        {
            SettingDefinition setting = _hierarchy.GetById(settingId);
            if (setting == null)
            {
                return;
            }

            foreach (SettingDefinition ancestor in _hierarchy.GetAncestors(setting))
            {
                if (!ancestor.ControlsChildVisibility || ancestor.Type != SettingType.Bool)
                {
                    continue;
                }

                _forceVisibleDisabledAncestorIds.Add(ancestor.Id);
            }
        }

        private bool IsForcedVisibleThroughDisabledAncestor(SettingDefinition setting)
        {
            if (setting == null || _forceVisibleDisabledAncestorIds.Count == 0)
            {
                return false;
            }

            foreach (SettingDefinition ancestor in _hierarchy.GetAncestors(setting))
            {
                if (_forceVisibleDisabledAncestorIds.Contains(ancestor.Id))
                {
                    return true;
                }
            }

            return false;
        }

        private bool IsFocusedForcedVisibleSetting(SettingDefinition setting)
        {
            return setting != null &&
                !string.IsNullOrEmpty(_highlightedSettingId) &&
                string.Equals(setting.Id, _highlightedSettingId, StringComparison.OrdinalIgnoreCase) &&
                IsForcedVisibleThroughDisabledAncestor(setting);
        }

        private void HandleSettingChanged(
            SettingDefinition changedSetting,
            object settingsObject,
            Action onSettingsChanged)
        {
            _documentCache.Invalidate();
            ClearForcedVisibilityForControlledChildren(changedSetting);
            bool ancestorsChanged = EnableControllingAncestors(changedSetting, settingsObject);
            changedSetting?.OnChanged?.Invoke(settingsObject);
            onSettingsChanged?.Invoke();

            if (ancestorsChanged)
            {
                _forceVisibleDisabledAncestorIds.Clear();
            }
        }

        private float DrawImportExportFooter(Rect rect)
        {
            Widgets.DrawBoxSolid(new Rect(rect.x + 8f, rect.y, Mathf.Max(0f, rect.width - 16f),
                1f / Prefs.UIScale), new Color(0.72f, 0.72f, 0.69f, 0.22f));
            Rect contentRect = rect.ContractedBy(2f);
            contentRect.y += 4f;
            contentRect.height -= 4f;

            if (_transferMode == TransferMode.None)
            {
                const float buttonWidth = 110f;
                Rect exportRect = new Rect(contentRect.x, contentRect.y, buttonWidth, contentRect.height);
                Rect importRect = new Rect(exportRect.xMax + 6f, contentRect.y, buttonWidth, contentRect.height);
                if ((ImportExportActions.ExportToFile != null || ImportExportActions.ExportToClipboard != null) &&
                    Widgets.ButtonText(exportRect, ImportExportActions.ExportLabel))
                {
                    _transferMode = TransferMode.Export;
                }

                if ((ImportExportActions.ImportFromFile != null || ImportExportActions.ImportFromClipboard != null) &&
                    Widgets.ButtonText(importRect, ImportExportActions.ImportLabel))
                {
                    _transferMode = TransferMode.Import;
                }

                return importRect.xMax - rect.x + 14f;
            }

            bool exporting = _transferMode == TransferMode.Export;
            Rect labelRect = new Rect(contentRect.x, contentRect.y + 5f, 80f, contentRect.height);
            Widgets.Label(labelRect, (exporting ? ImportExportActions.ExportLabel : ImportExportActions.ImportLabel) + ":");
            const float optionWidth = 110f;
            Rect fileRect = new Rect(labelRect.xMax + 4f, contentRect.y, optionWidth, contentRect.height);
            Rect clipboardRect = new Rect(fileRect.xMax + 6f, contentRect.y, optionWidth, contentRect.height);
            Rect cancelRect = new Rect(clipboardRect.xMax + 6f, contentRect.y, optionWidth, contentRect.height);
            Action fileAction = exporting ? ImportExportActions.ExportToFile : ImportExportActions.ImportFromFile;
            Action clipboardAction = exporting ? ImportExportActions.ExportToClipboard : ImportExportActions.ImportFromClipboard;

            if (fileAction != null && Widgets.ButtonText(fileRect, ImportExportActions.FileLabel))
            {
                _transferMode = TransferMode.None;
                fileAction();
            }

            if (clipboardAction != null && Widgets.ButtonText(clipboardRect, ImportExportActions.ClipboardLabel))
            {
                _transferMode = TransferMode.None;
                clipboardAction();
            }

            if (Widgets.ButtonText(cancelRect, ImportExportActions.CancelLabel))
            {
                _transferMode = TransferMode.None;
            }
            return cancelRect.xMax - rect.x + 14f;
        }

        private bool EnableControllingAncestors(SettingDefinition setting, object settingsObject)
        {
            if (setting == null || settingsObject == null)
            {
                return false;
            }

            bool changed = false;
            foreach (SettingDefinition ancestor in _hierarchy.GetAncestors(setting))
            {
                if (!ancestor.ControlsChildVisibility ||
                    ancestor.Type != SettingType.Bool ||
                    string.IsNullOrEmpty(ancestor.FieldName))
                {
                    continue;
                }

                FieldInfo field = settingsObject.GetType().GetField(
                    ancestor.FieldName,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (LegacyBcl.IsNull(field) || !object.Equals(field.FieldType, typeof(bool)) || (bool)field.GetValue(settingsObject))
                {
                    continue;
                }

                field.SetValue(settingsObject, true);
                ancestor.OnChanged?.Invoke(settingsObject);
                changed = true;
            }

            return changed;
        }

        private void ClearForcedVisibilityForControlledChildren(SettingDefinition setting)
        {
            if (setting == null || !setting.ControlsChildVisibility || setting.Type != SettingType.Bool)
            {
                return;
            }

            _forceVisibleDisabledAncestorIds.Remove(setting.Id);
            ClearForcedVisibilityForDescendants(setting.Id);
        }

        private void ClearForcedVisibilityForDescendants(string parentId)
        {
            var children = _hierarchy.GetChildren(parentId);
            for (int i = 0; i < children.Count; i++)
            {
                SettingDefinition child = children[i];
                if (child == null)
                {
                    continue;
                }

                _forceVisibleDisabledAncestorIds.Remove(child.Id);
                ClearForcedVisibilityForDescendants(child.Id);
            }
        }

        private void DrawFocusedSettingHighlight(Rect rowRect, SettingDefinition def, int depth)
        {
            if (def == null ||
                string.IsNullOrEmpty(_highlightedSettingId) ||
                !string.Equals(def.Id, _highlightedSettingId, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            float age = Time.realtimeSinceStartup - _highlightStartedAt;
            if (!ContextualPresentationMath.IsHighlightActive(
                Time.realtimeSinceStartup,
                _highlightStartedAt,
                FocusHighlightSeconds))
            {
                _highlightedSettingId = null;
                return;
            }

            float fade = 1f - Mathf.Clamp01(age / FocusHighlightSeconds);
            float pulse = 0.5f + (0.5f * Mathf.Sin(age * 16f));
            Color focusColor = FocusHighlightColor;
            Color oldColor = GUI.color;
            GUI.color = new Color(focusColor.r, focusColor.g, focusColor.b, Mathf.Lerp(0.18f, 0.36f, pulse) * fade);
            Rect highlightRect = GetPanelRowRect(rowRect, def, depth);
            Widgets.DrawBoxSolid(highlightRect, GUI.color);
            GUI.color = new Color(focusColor.r, focusColor.g, focusColor.b, 0.85f * fade);
            Widgets.DrawBox(highlightRect, 2);
            GUI.color = oldColor;
        }

        private Rect GetPanelRowRect(Rect rowRect, SettingDefinition def, int depth)
        {
            int panelDepth = def.Type == SettingType.Header
                ? depth
                : Mathf.Max(0, depth - 1);
            float inset = panelDepth * IndentPerLevel;
            return new Rect(
                rowRect.x + inset + 1f,
                rowRect.y,
                Mathf.Max(0f, rowRect.width - inset - 2f),
                rowRect.height);
        }

        private bool IsResettable(SettingDefinition def, FieldInfo field)
        {
            if (def == null)
            {
                return false;
            }

            if (def.Type == SettingType.Custom)
            {
                return def.CustomReset != null && def.CustomHasNonDefaultValue != null;
            }

            if (def.ValueGetter != null && def.ValueSetter != null)
            {
                return def.DefaultValue != null && def.Type == SettingType.Enum;
            }

            if (LegacyBcl.IsNull(field) || def.DefaultValue == null)
            {
                return false;
            }

            switch (def.Type)
            {
                case SettingType.Bool:
                case SettingType.Int:
                case SettingType.NumericInt:
                case SettingType.Float:
                case SettingType.Color:
                case SettingType.Enum:
                case SettingType.Slider:
                    return true;
                default:
                    return false;
            }
        }

        private bool HasNonDefaultValue(FieldInfo field, object settingsObject, SettingDefinition def)
        {
            if (settingsObject == null || def == null)
            {
                return false;
            }

            if (def.Type == SettingType.Custom)
            {
                return def.CustomHasNonDefaultValue?.Invoke(settingsObject) ?? false;
            }

            if (def.ValueGetter != null)
            {
                return !ValuesEqual(def.ValueGetter(settingsObject), def.DefaultValue);
            }

            if (LegacyBcl.IsNull(field))
            {
                return false;
            }

            if (!TryGetDefaultValueForField(field, def.DefaultValue, out var defaultValue))
            {
                return false;
            }

            object currentValue = field.GetValue(settingsObject);
            return !ValuesEqual(currentValue, defaultValue);
        }

        private void DrawResetButton(Rect rect, bool disabled, bool pointerInViewport, Action resetAction)
        {
            EnsureUiTexturesLoaded();
            bool oldEnabled = GUI.enabled;
            Color oldColor = GUI.color;
            if (disabled)
            {
                GUI.enabled = false;
                GUI.color = Color.gray;
            }

            bool clicked = Widgets.ButtonImage(rect, ResetIcon);

            GUI.enabled = oldEnabled;
            GUI.color = oldColor;

            if (pointerInViewport) TooltipHandler.TipRegion(rect, ResetToDefaultLabel);
            if (!disabled && clicked)
            {
                resetAction?.Invoke();
                Event.current?.Use();
            }
        }

        private static void EnsureUiTexturesLoaded()
        {
            if (ResetIcon == null)
            {
                ResetIcon = ContentFinder<Texture2D>.Get("UI/Buttons/Copy");
            }

            if (ClearIcon == null)
            {
                ClearIcon = ContentFinder<Texture2D>.Get("UI/Widgets/CloseXSmall");
            }
        }

        private bool ResetSettingToDefault(FieldInfo field, object settingsObject, SettingDefinition def)
        {
            if (settingsObject == null || def == null)
            {
                return false;
            }

            if (def.Type == SettingType.Custom)
            {
                if (def.CustomReset == null)
                {
                    return false;
                }

                def.CustomReset(settingsObject);
                return true;
            }

            if (def.ValueSetter != null && def.DefaultValue != null)
            {
                def.ValueSetter(settingsObject, def.DefaultValue);
                return true;
            }

            if (LegacyBcl.IsNull(field))
            {
                return false;
            }

            if (!TryGetDefaultValueForField(field, def.DefaultValue, out var defaultValue))
            {
                return false;
            }

            field.SetValue(settingsObject, defaultValue);
            return true;
        }

        private static bool TryGetDefaultValueForField(FieldInfo field, object configuredDefault, out object value)
        {
            value = null;
            if (LegacyBcl.IsNull(field) || configuredDefault == null)
            {
                return false;
            }

            Type fieldType = Nullable.GetUnderlyingType(field.FieldType) ?? field.FieldType;
            Type defaultType = configuredDefault.GetType();

            try
            {
                if (fieldType.IsAssignableFrom(defaultType))
                {
                    value = configuredDefault;
                    return true;
                }

                if (fieldType.IsEnum)
                {
                    value = configuredDefault is string text
                        ? Enum.Parse(fieldType, text)
                        : Enum.ToObject(fieldType, configuredDefault);
                    return true;
                }

                value = Convert.ChangeType(configuredDefault, fieldType);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool ValuesEqual(object a, object b)
        {
            if (a is float af && b is float bf)
            {
                return Mathf.Approximately(af, bf);
            }

            if (a is double ad && b is double bd)
            {
                return Math.Abs(ad - bd) < 0.0001d;
            }

            if (a is Color ac && b is Color bc)
            {
                return Mathf.Approximately(ac.r, bc.r) &&
                       Mathf.Approximately(ac.g, bc.g) &&
                       Mathf.Approximately(ac.b, bc.b) &&
                       Mathf.Approximately(ac.a, bc.a);
            }

            return Equals(a, b);
        }


        private sealed class EmptyStateAction
        {
            internal readonly string Label;
            internal readonly Action Action;
            internal readonly SettingsViewMode? SwitchToViewMode;

            internal EmptyStateAction(string label, Action action)
            {
                Label = label;
                Action = action;
            }

            private EmptyStateAction(string label, SettingsViewMode switchToViewMode)
            {
                Label = label;
                SwitchToViewMode = switchToViewMode;
            }

            internal static EmptyStateAction SwitchView(string label, SettingsViewMode viewMode)
            {
                return new EmptyStateAction(label, viewMode);
            }
        }
    }

    internal static class SpineUiPreferenceStore
    {
        private const string FileName = "CoolNether123.Spine.Preferences.xml";
        private const string WriterName = "CoolNether123.Spine.PreferenceWriter";
        private static readonly object PreferenceSync = string.Intern(WriterName);
        private static Dictionary<string, int> cached;
        private static bool warned;

        private static void WarnOnce(Exception error)
        {
            if (warned) return;
            warned = true;
            Log.Warning("[Spine] Could not access " + FileName + ": " + error.Message);
        }

        private static Dictionary<string, int> Read(string path)
        {
            var values = new Dictionary<string, int>(StringComparer.Ordinal);
            try
            {
                using (var stream = File.OpenRead(path))
                using (var reader = XmlReader.Create(stream, new XmlReaderSettings { XmlResolver = null }))
                {
                    var document = new XmlDocument { XmlResolver = null };
                    document.Load(reader);
                    if (document.DocumentElement == null || document.DocumentElement.Name != "preferences")
                        throw new XmlException("Expected preferences root");
                    foreach (XmlNode node in document.DocumentElement.ChildNodes)
                    {
                        var item = node as XmlElement;
                        int value;
                        if (item != null && item.Name == "entry" && item.HasAttribute("key") &&
                            int.TryParse(item.GetAttribute("value"), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
                            values[item.GetAttribute("key")] = value;
                    }
                }
            }
            catch (FileNotFoundException) { }
            return values;
        }

        internal static int GetInt(string key, int fallback)
        {
            using (LegacyBcl.Enter(PreferenceSync))
            {
                try
                {
                    if (cached == null) cached = Read(Path.Combine(GenFilePaths.ConfigFolderPath, FileName));
                    return cached.TryGetValue(key, out int value) ? value : fallback;
                }
                catch (Exception error)
                {
                    cached = new Dictionary<string, int>(StringComparer.Ordinal);
                    WarnOnce(error);
                    return fallback;
                }
            }
        }

        internal static void SetInt(string key, int value) =>
            SetInt(key, value, () => new System.Threading.Mutex(false, WriterName));

        internal static void SetInt(string key, int value, Func<System.Threading.Mutex> openMutex)
        {
            using (LegacyBcl.Enter(PreferenceSync))
            {
                string path = null;
                try
                {
                    path = Path.Combine(GenFilePaths.ConfigFolderPath, FileName);
                    if (cached == null) cached = Read(path);
                }
                catch (Exception error) { WarnOnce(error); }

                if (cached == null) cached = new Dictionary<string, int>(StringComparer.Ordinal);
                cached[key] = value;
                if (path == null) return;

                try
                {
                    if (!TryAcquireWriter(openMutex, out var mutex)) return;
                    try { Write(path, key, value); }
                    finally
                    {
                        if (mutex != null)
                        {
                            using (mutex) mutex.ReleaseMutex();
                        }
                    }
                }
                catch (Exception error) { WarnOnce(error); }
            }
        }

        private static bool TryAcquireWriter(Func<System.Threading.Mutex> openMutex, out System.Threading.Mutex mutex)
        {
            mutex = null;
            try
            {
                mutex = openMutex();
                if (mutex.WaitOne(1000, false)) return true;

                // A busy writer still owns the cross-process lock.
                mutex.Close();
                WarnOnce(new IOException("Preference writer busy"));
                return false;
            }
            catch (System.Threading.AbandonedMutexException) { return true; }
            catch (Exception error)
            {
                if (mutex != null) mutex.Close();
                mutex = null;
                WarnOnce(error);
                // Older runtimes or restricted hosts can lack named mutex support.
                // The process-wide lock still serializes our disk merge.
                return true;
            }
        }

        private static void Write(string path, string key, int value)
        {
            var values = Read(path);
            values[key] = value;
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var writer = XmlWriter.Create(temporary))
                {
                    writer.WriteStartElement("preferences");
                    foreach (var pair in values)
                    {
                        writer.WriteStartElement("entry");
                        writer.WriteAttributeString("key", pair.Key);
                        writer.WriteAttributeString("value", pair.Value.ToString(CultureInfo.InvariantCulture));
                        writer.WriteEndElement();
                    }
                    writer.WriteEndElement();
                }
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        internal static ContextualGesture Gesture
        {
            get
            {
                object choice = AppDomain.CurrentDomain.GetData(SpineUiPreferenceKeys.Gesture);
                int value = choice is int current ? current : GetInt(SpineUiPreferenceKeys.Gesture, 0);
                return ContextualGesturePolicy.FromStored(value);
            }
            set
            {
                AppDomain.CurrentDomain.SetData(SpineUiPreferenceKeys.Gesture, (int)value);
                SetInt(SpineUiPreferenceKeys.Gesture, (int)value);
            }
        }
    }

    /// <summary>
    /// Small local search control so the settings framework does not depend on
    /// RimWorld's version-specific QuickSearchWidget API.
    /// </summary>
    internal sealed class SettingsSearchWidget
    {
        private static Texture2D _clearIcon;
        private readonly string _controlName = "Spine.Settings.Search." + Guid.NewGuid().ToString("N");
        internal readonly SettingsSearchFilter filter = new SettingsSearchFilter();

        internal void OnGUI(Rect rect, Action onChanged, Action onCleared)
        {
            bool hasText = !string.IsNullOrEmpty(filter.Text);
            // The clear slot is always reserved so typing never changes the field width.
            float clearWidth = Mathf.Min(24f, Mathf.Max(0f, rect.width / 3f));
            Rect inputRect = rect;
            Rect clearRect = new Rect(inputRect.xMax - clearWidth, rect.y, clearWidth, rect.height);
            // Keep the button's IMGUI control ID in the sequence even when the field is empty.
            bool wasEnabled = GUI.enabled;
            GUI.enabled = wasEnabled && hasText;
            bool clearClicked = clearWidth > 0f && Widgets.ButtonInvisible(clearRect, hasText);
            GUI.enabled = wasEnabled;
            if (clearClicked)
            {
                onCleared();
                GUI.FocusControl(_controlName);
                hasText = false;
            }
            GUI.SetNextControlName(_controlName);
            string value = Widgets.TextField(inputRect, filter.Text ?? string.Empty);
            if (!string.Equals(value, filter.Text, StringComparison.Ordinal))
            {
                filter.Text = value;
                onChanged?.Invoke();
            }
            Color oldColor = GUI.color;
            TextAnchor oldAnchor = Text.Anchor;
            try
            {
                if (string.IsNullOrEmpty(filter.Text) && GUI.GetNameOfFocusedControl() != _controlName)
                {
                    GUI.color = new Color(0.58f, 0.58f, 0.58f);
                    Text.Anchor = TextAnchor.MiddleLeft;
                    Widgets.Label(new Rect(inputRect.x + 6f, inputRect.y, Mathf.Max(0f, inputRect.width - 12f), inputRect.height), "Search settings");
                }
                if (hasText && clearWidth > 0f)
                {
                    if (_clearIcon == null) _clearIcon = ContentFinder<Texture2D>.Get("UI/Widgets/CloseXSmall");
                    GUI.color = Mouse.IsOver(clearRect) ? Color.white : new Color(0.7f, 0.7f, 0.7f);
                    float size = Mathf.Min(16f, Mathf.Min(clearRect.width, clearRect.height));
                    GUI.DrawTexture(new Rect(clearRect.center.x - size / 2f, clearRect.center.y - size / 2f, size, size), _clearIcon);
                    TooltipHandler.TipRegion(clearRect, "Clear search");
                }
            }
            finally
            {
                GUI.color = oldColor;
                Text.Anchor = oldAnchor;
            }
        }

        internal void Reset()
        {
            filter.Text = string.Empty;
        }

        internal void Unfocus()
        {
        }
    }

    internal enum TransferMode
    {
        None,
        Export,
        Import
    }

    internal sealed class SettingsSearchFilter
    {
        internal string Text { get; set; } = string.Empty;
    }
}
