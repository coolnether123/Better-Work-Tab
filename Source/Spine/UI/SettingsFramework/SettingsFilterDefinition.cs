using System;
using System.Collections.Generic;
using System.Linq;
using Spine.UI.ContextualSettings;

namespace Spine.UI.SettingsFramework
{
    /// <summary>
    /// Describes one optional filter the settings drawer can apply to its visible rows.
    /// </summary>
    public class SettingsFilterDefinition
    {
        public string Id;
        public string Label;
        public string Tooltip;
        public string Category;
        public string CategoryLabel;
        public Func<SettingDefinition, object, bool> Predicate;
        public bool IncludeChildrenOfMatches = true;

        /// <summary>
        /// Optional parent IDs for this section's position in primary navigation.
        /// An empty string identifies All settings. Null leaves the filter toolbar-only.
        /// </summary>
        public string[] NavigationParentIds;
        public string NavigationLabel;

        public bool Matches(SettingDefinition definition, object settingsObject)
        {
            return definition != null && Predicate != null && Predicate(definition, settingsObject);
        }
    }

    internal enum SettingsHeadingStyle
    {
        Standard,
        Tree,
        Inline
    }

    internal sealed class SettingsDocument
    {
        internal sealed class Section
        {
            internal readonly SettingsFilterDefinition Category;
            internal readonly SettingsFilterDefinition Child;
            internal readonly List<SettingDefinition> Rows = new List<SettingDefinition>();
            internal readonly string Label;
            internal bool HasGeneratedHeading;
            internal bool HasHeading;
            internal string HeadingLabel;
            internal SettingsHeadingStyle Style;
            internal int Start;

            internal Section(SettingsFilterDefinition category, SettingsFilterDefinition child, string allSettingsLabel)
            {
                Category = category;
                Child = child;
                Label = child?.Label ?? category?.Label ?? allSettingsLabel;
            }
        }

        internal readonly List<SettingDefinition> Rows = new List<SettingDefinition>();
        internal readonly List<Section> Sections = new List<Section>();

        internal SettingsDocument(IEnumerable<SettingDefinition> rows,
            IEnumerable<SettingsFilterDefinition> categories, IEnumerable<SettingsFilterDefinition> filters,
            Func<SettingDefinition, SettingsFilterDefinition, int> matchDistance,
            string allSettingsLabel = "All settings", bool searching = false)
        {
            var parents = categories.ToList();
            var sections = new List<Section> { new Section(null, null, allSettingsLabel) };
            var owners = new HashSet<SettingsFilterDefinition>();
            foreach (var category in new SettingsFilterDefinition[] { null }.Concat(parents))
            {
                if (category != null) sections.Add(new Section(category, null, allSettingsLabel));
                foreach (var child in SettingsPrimaryNavigation.Children(filters, category))
                {
                    // When listed twice, give a section to its named parent.
                    if (category == null && parents.Any(parent => child.NavigationParentIds.Contains(parent.Id)))
                        continue;
                    if (owners.Add(child)) sections.Add(new Section(category, child, allSettingsLabel));
                }
            }

            var childSections = sections.Where(section => section.Child != null).ToList();
            var parentSections = sections.Where(section => section.Category != null && section.Child == null).ToList();
            foreach (var row in rows)
            {
                Section section = null;
                int closest = int.MaxValue;
                foreach (var child in childSections)
                {
                    int distance = matchDistance(row, child.Child);
                    if (distance >= closest) continue;
                    section = child;
                    closest = distance;
                }
                if (section == null)
                    section = parentSections.Find(parent => matchDistance(row, parent.Category) < int.MaxValue) ?? sections[0];
                section.Rows.Add(row);
            }

            if (!sections.Any(section => section.Rows.Count > 0)) return;

            var categoriesWithRows = new HashSet<SettingsFilterDefinition>(sections
                .Where(section => section.Rows.Count > 0).Select(section => section.Category));
            // Place ungrouped rows after standalone sections so a real section opens the document.
            foreach (var section in sections.OrderBy(section =>
                section.Category != null ? 2 : section.Child == null ? 1 : 0))
            {
                if (section.Rows.Count == 0 && (section.Child != null ||
                    !categoriesWithRows.Contains(section.Category) && (section.Category != null || searching)))
                    continue;

                section.Start = Rows.Count;
                var filter = section.Child ?? section.Category;
                var first = section.Rows.FirstOrDefault();
                section.HasHeading = filter != null &&
                    (!searching || section.Child != null || section.Rows.Count > 0);
                section.HasGeneratedHeading = section.HasHeading &&
                    (!StartsSection(first) || matchDistance(first, filter) != 0);
                bool breadcrumb = searching && section.Category != null && section.Child != null &&
                    parentSections.Exists(parent => parent.Category == section.Category && parent.Rows.Count == 0);
                section.Style = breadcrumb ? SettingsHeadingStyle.Inline : SettingsHeadingStyle.Tree;
                section.HeadingLabel = breadcrumb ? section.Category.Label + " › " + section.Label : section.Label;
                if (section.HasGeneratedHeading)
                    Rows.Add(new SettingDefinition { Type = SettingType.Header, Label = section.HeadingLabel });
                Rows.AddRange(section.Rows);
                Sections.Add(section);
            }
        }

        internal int Anchor(SettingsFilterDefinition category, SettingsFilterDefinition child) =>
            category == null && child == null && Rows.Count > 0 ? 0 :
            Sections.Find(entry => ReferenceEquals(entry.Category, category) && ReferenceEquals(entry.Child, child))?.Start ?? -1;

        internal static SettingsHeadingStyle HeadingStyle(bool tree, Section heading, int depth) =>
            tree ? heading?.Style ?? SettingsHeadingStyle.Inline
                 : depth == 0 ? SettingsHeadingStyle.Standard : SettingsHeadingStyle.Inline;

        internal static bool StartsSection(SettingDefinition definition) =>
            definition != null &&
            (definition.Type == SettingType.Header ||
             definition.Type == SettingType.Bool && (definition.EmphasizeAsHeader || definition.ControlsChildVisibility));

        internal Section SectionAt(int rowIndex) => Sections.FindLast(section => section.Start <= rowIndex);
    }

    internal sealed class SettingsDocumentCache
    {
        private readonly List<SettingDefinition> _rows = new List<SettingDefinition>();
        private object _settings;
        private IReadOnlyList<SettingsFilterDefinition> _filters;
        private SettingsFilterDefinition _activeFilter;
        private string _query;
        private SettingsViewMode _view;
        private float _width;
        private float _scale;

        internal SettingsDocument Document { get; private set; }

        internal bool Matches(List<SettingDefinition> rows, object settings,
            IReadOnlyList<SettingsFilterDefinition> filters, SettingsFilterDefinition activeFilter,
            string query, SettingsViewMode view, float width, float scale)
        {
            if (Document == null || _rows.Count != rows.Count || !ReferenceEquals(_settings, settings) ||
                !ReferenceEquals(_filters, filters) || !ReferenceEquals(_activeFilter, activeFilter) ||
                _query != query || _view != view || _width != width || _scale != scale)
                return false;

            for (int i = 0; i < rows.Count; i++)
                if (!ReferenceEquals(_rows[i], rows[i])) return false;
            return true;
        }

        internal void Store(SettingsDocument document, List<SettingDefinition> rows, object settings,
            IReadOnlyList<SettingsFilterDefinition> filters, SettingsFilterDefinition activeFilter,
            string query, SettingsViewMode view, float width, float scale)
        {
            Document = document;
            _rows.Clear();
            _rows.AddRange(rows);
            _settings = settings;
            _filters = filters;
            _activeFilter = activeFilter;
            _query = query;
            _view = view;
            _width = width;
            _scale = scale;
        }

        internal void Invalidate() => Document = null;
    }

    internal static class SettingsPinLayout
    {
        internal static void Partition(List<SettingDefinition> visible, List<SettingDefinition> top,
            List<SettingDefinition> bottom, List<SettingDefinition> scrolling)
        {
            top.Clear();
            bottom.Clear();
            scrolling.Clear();
            foreach (var setting in visible)
            {
                switch (setting.Pin)
                {
                    case SettingPin.Top: top.Add(setting); break;
                    case SettingPin.Bottom: bottom.Add(setting); break;
                    default: scrolling.Add(setting); break;
                }
            }
        }

        internal static bool Fits(float top, float bottom, float gap, float total) =>
            top + bottom + (top > 0f ? gap : 0f) + (bottom > 0f ? gap : 0f) <= total * 0.5f;
    }

    internal struct SettingsSearchPosition
    {
        private bool _searching;
        private float _documentOffset;

        internal float Update(bool searching, float scroll)
        {
            if (searching == _searching) return scroll;
            _searching = searching;
            if (!searching) return _documentOffset;
            _documentOffset = scroll;
            return 0f;
        }
    }

    internal sealed class SettingsScrollGeometry
    {
        private const float WheelPixels = 36f;
        private readonly float _scale;
        internal readonly float[] Edges;

        internal SettingsScrollGeometry(IEnumerable<float> heights, float scale)
        {
            _scale = scale;
            var edges = new List<float> { 0f };
            float topPixels = 0f;
            foreach (float height in heights)
            {
                // Round upwards so a wrapped label always has room for its last line.
                topPixels += (float)Math.Ceiling(height * scale);
                edges.Add(topPixels / scale);
            }
            Edges = edges.ToArray();
        }

        internal float Height => Edges[Edges.Length - 1];
        internal float RowHeight(int index) => Edges[index + 1] - Edges[index];

        internal float HeadingTop(int index, float leadingSpace) => Snap(Edges[index] + leadingSpace, _scale);

        internal float ContentHeight(float viewportHeight, float lastHeadingTop, float trailingHeight) =>
            Ceiling(Math.Max(Height + trailingHeight, lastHeadingTop + viewportHeight), _scale);

        internal int IndexAt(float offset)
        {
            if (Edges.Length == 1) return -1;
            int index = Array.BinarySearch(Edges, offset);
            return Math.Max(0, Math.Min(index >= 0 ? index : ~index - 1, Edges.Length - 2));
        }

        internal static float Snap(float value, float scale) =>
            (float)Math.Round(value * scale, MidpointRounding.AwayFromZero) / scale;

        internal static float Ceiling(float value, float scale) =>
            (float)Math.Ceiling(value * scale) / scale;

        internal static float WheelEvent(float position, float delta, float scale, ref float remainder)
        {
            // IMGUI reports three wheel units per Windows detent. Preserve
            // fractional physical pixels so smooth scrolling can accumulate.
            float pixels = delta * (WheelPixels / 3f) + remainder;
            float whole = (float)Math.Truncate(pixels);
            remainder = pixels - whole;
            return position + whole / scale;
        }


        internal static float Clamp(float offset, float contentHeight, float viewportHeight, float scale) =>
            Math.Max(0f, Math.Min(Snap(offset, scale), Snap(contentHeight - viewportHeight, scale)));
    }

    // An existing filter category opts a consumer into primary navigation.
    // Keep this protocol internal so older consumers retain their plain drawer.
    internal static class SettingsPrimaryNavigation
    {
        internal const string Marker = "Spine.Settings.PrimaryNavigation";

        internal static IEnumerable<SettingsFilterDefinition> Children(
            IEnumerable<SettingsFilterDefinition> filters, SettingsFilterDefinition category)
        {
            string id = category?.Id ?? "";
            return (filters ?? Enumerable.Empty<SettingsFilterDefinition>()).Where(filter =>
                IsNavigationChild(filter) && filter.NavigationParentIds.Contains(id, StringComparer.Ordinal));
        }

        internal static bool IsNavigationChild(SettingsFilterDefinition filter) =>
            filter != null && !IsCategory(filter) && filter.NavigationParentIds != null;

        internal static float RevealScroll(float scrollTop, float rowTop, float rowHeight, float viewportHeight, float contentHeight)
        {
            if (viewportHeight <= 0f) return scrollTop;
            float next = rowTop < scrollTop ? rowTop : rowTop + rowHeight > scrollTop + viewportHeight
                ? rowTop + rowHeight - viewportHeight : scrollTop;
            return Math.Max(0f, Math.Min(next, Math.Max(0f, contentHeight - viewportHeight)));
        }

        internal static bool IsCategory(SettingsFilterDefinition filter)
        {
            return filter != null && string.Equals(filter.Category, Marker, StringComparison.Ordinal);
        }

        internal static ContextualNavigationPlan Resolve(
            ContextualSettingsTarget target, SettingsHierarchy hierarchy, object settingsObject)
        {
            return ContextualNavigationResolver.Resolve(target, id =>
            {
                SettingDefinition definition = hierarchy.GetById(id);
                bool available = definition != null &&
                    (definition.VisibleWhen == null || definition.VisibleWhen(settingsObject)) &&
                    hierarchy.GetAncestors(definition).All(ancestor =>
                        ancestor.VisibleWhen == null || ancestor.VisibleWhen(settingsObject)) &&
                    (definition.ShowInSimpleView || definition.ShowInAdvancedView);
                return new ContextualNavigationCandidate(definition?.Id, available,
                    definition?.ShowInSimpleView == true);
            });
        }

        internal static float RailDividerWidth(float scale) => 1f / scale;

        internal static float SidebarWidth(float availableWidth)
        {
            float width = Math.Max(178f, Math.Min(268f, availableWidth * 0.25f + 28f));
            return availableWidth - width - 8f >= 440f ? width : 0f;
        }
    }
}
