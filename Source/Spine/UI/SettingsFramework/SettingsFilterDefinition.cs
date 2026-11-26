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

        public bool Matches(SettingDefinition definition, object settingsObject)
        {
            return definition != null && Predicate != null && Predicate(definition, settingsObject);
        }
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
            string allSettingsLabel = "All settings", bool showRootHeading = true)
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
            foreach (var section in sections)
            {
                if (section.Rows.Count == 0 && (section.Child != null ||
                    !categoriesWithRows.Contains(section.Category) && (section.Category != null || !showRootHeading)))
                    continue;

                section.Start = Rows.Count;
                var filter = section.Child ?? section.Category;
                var first = section.Rows.FirstOrDefault();
                section.HasGeneratedHeading = !StartsSection(first) || filter == null || matchDistance(first, filter) != 0;
                if (section.HasGeneratedHeading)
                    Rows.Add(new SettingDefinition { Type = SettingType.Header, Label = section.Label });
                Rows.AddRange(section.Rows);
                Sections.Add(section);
            }
        }

        internal int Anchor(SettingsFilterDefinition category, SettingsFilterDefinition child) =>
            Sections.Find(entry => ReferenceEquals(entry.Category, category) && ReferenceEquals(entry.Child, child))?.Start ?? -1;

        internal static bool StartsSection(SettingDefinition definition) =>
            definition != null &&
            (definition.Type == SettingType.Header ||
             definition.Type == SettingType.Bool && (definition.EmphasizeAsHeader || definition.ControlsChildVisibility));

        internal Section SectionAt(int rowIndex) => Sections.FindLast(section => section.Start <= rowIndex);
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

        internal static float Wheel(float offset, float delta, float scale) =>
            (float)Math.Round(offset * scale + delta * WheelPixels, MidpointRounding.AwayFromZero) / scale;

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

        internal static float SidebarWidth(float availableWidth)
        {
            float width = Math.Max(150f, Math.Min(240f, availableWidth * 0.25f));
            return availableWidth - width - 8f >= 440f ? width : 0f;
        }
    }
}
