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
        /// Optional primary-navigation parent filter IDs, in addition to the toolbar filter.
        /// An empty string identifies All settings. Null leaves the filter toolbar-only.
        /// </summary>
        public string[] NavigationParentIds;

        public bool Matches(SettingDefinition definition, object settingsObject)
        {
            return definition != null && Predicate != null && Predicate(definition, settingsObject);
        }
    }

    // Per-drawer UI state. Settings persistence never owns navigation expansion.
    internal sealed class SettingsNavigationState
    {
        private readonly HashSet<string> _expanded = new HashSet<string>(StringComparer.Ordinal);
        private bool _navigationVisible;
        private bool _selectionFromNavigation;
        private bool _passiveRevealPending;
        internal SettingsFilterDefinition PassiveFilter { get; private set; }
        // The tree parent that lists PassiveFilter; null is All settings.
        internal SettingsFilterDefinition PassiveCategory { get; private set; }
        internal SettingsFilterDefinition Category;
        internal SettingsFilterDefinition Filter;

        internal bool IsExpanded(SettingsFilterDefinition category) => _expanded.Contains(category?.Id ?? "");

        internal bool IsSelected(SettingsFilterDefinition category, SettingsFilterDefinition child) =>
            ReferenceEquals(category, Category) && (child == null || ReferenceEquals(child, Filter)) ||
            Category == null && Filter == null && child != null &&
                ReferenceEquals(child, PassiveFilter) && ReferenceEquals(category, PassiveCategory);

        internal void Expand(SettingsFilterDefinition category) => _expanded.Add(category?.Id ?? "");

        internal void Toggle(SettingsFilterDefinition category)
        {
            string id = category?.Id ?? "";
            if (!_expanded.Remove(id)) _expanded.Add(id);
        }

        internal void Select(SettingsFilterDefinition category, SettingsFilterDefinition child = null)
        {
            ClearScrollSpy();
            _selectionFromNavigation = true;
            Category = category;
            Filter = child;
            Expand(category);
        }

        internal bool ApplyPresentation(SettingsViewMode viewMode, bool hasCategories,
            IEnumerable<SettingsFilterDefinition> filters)
        {
            bool showNavigation = viewMode == SettingsViewMode.Advanced && hasCategories;
            if (!showNavigation && (_navigationVisible || _selectionFromNavigation))
            {
                if (Children(filters, Category).Contains(Filter)) Filter = null;
                Category = null;
                _selectionFromNavigation = false;
            }
            _navigationVisible = showNavigation;
            if (!showNavigation || Category != null || Filter != null) ClearScrollSpy();
            return showNavigation;
        }

        internal void ClearScrollSpy()
        {
            PassiveFilter = null;
            PassiveCategory = null;
            _passiveRevealPending = false;
        }

        internal void ObserveScroll(SettingDefinition topSetting, SettingsHierarchy hierarchy,
            IEnumerable<SettingsFilterDefinition> filters, object settingsObject, bool isSearching)
        {
            if (!_navigationVisible || Category != null || Filter != null || isSearching)
            {
                ClearScrollSpy();
                return;
            }
            SettingsFilterDefinition next = SettingsPrimaryNavigation.FilterAtTop(
                topSetting, hierarchy, filters, settingsObject, out SettingsFilterDefinition owner);
            if (ReferenceEquals(next, PassiveFilter)) return;
            PassiveFilter = next;
            PassiveCategory = owner;
            _passiveRevealPending = next != null;
            if (next != null) Expand(owner);
        }

        internal SettingsFilterDefinition TakePassiveReveal()
        {
            if (!_passiveRevealPending) return null;
            _passiveRevealPending = false;
            return PassiveFilter;
        }

        internal SettingsFilterDefinition CategoryConstraint(IEnumerable<SettingsFilterDefinition> filters,
            SettingsFilterDefinition filter)
        {
            return Children(filters, Category).Contains(filter) ? null : Category;
        }

        internal void Reveal(IList<SettingsFilterDefinition> categories,
            IEnumerable<SettingsFilterDefinition> filters, Func<SettingsFilterDefinition, bool> matches)
        {
            SettingsFilterDefinition direct = categories.FirstOrDefault(category =>
                SettingsPrimaryNavigation.IsCategory(category) && matches(category));
            if (direct != null)
            {
                Select(direct);
                return;
            }
            foreach (SettingsFilterDefinition category in categories)
            {
                SettingsFilterDefinition child = Children(filters, category).FirstOrDefault(matches);
                if (child == null) continue;
                Select(category, child);
                return;
            }
            // All settings owns marked systems with no named primary category.
            SettingsFilterDefinition allChild = categories.Count > 0 ? Children(filters, null).FirstOrDefault(matches) : null;
            if (allChild != null) Select(null, allChild);
            else Select(categories.FirstOrDefault(category => !SettingsPrimaryNavigation.IsCategory(category) && matches(category)));
        }

        internal static IEnumerable<SettingsFilterDefinition> Children(
            IEnumerable<SettingsFilterDefinition> filters, SettingsFilterDefinition category)
        {
            string id = category?.Id ?? "";
            return (filters ?? Enumerable.Empty<SettingsFilterDefinition>()).Where(filter => filter != null && !SettingsPrimaryNavigation.IsCategory(filter) &&
                filter.NavigationParentIds != null && filter.NavigationParentIds.Contains(id, StringComparer.Ordinal));
        }

        // A selected tree parent shows its own settings plus everything its listed children show.
        internal static bool MatchesParentScope(SettingsFilterDefinition category,
            IEnumerable<SettingsFilterDefinition> filters, Func<SettingsFilterDefinition, bool> matches)
        {
            return category == null || matches(category) || Children(filters, category).Any(matches);
        }

        // Tree-owned systems belong to the tree while it is visible; the toolbar keeps the rest.
        internal static bool IsNavigationChild(SettingsFilterDefinition filter) =>
            filter != null && !SettingsPrimaryNavigation.IsCategory(filter) && filter.NavigationParentIds != null;
    }

    // An existing filter category opts a consumer into primary navigation.
    // Keep this protocol internal so older consumers retain their plain drawer.
    internal static class SettingsPrimaryNavigation
    {
        internal const string Marker = "Spine.Settings.PrimaryNavigation";

        internal static SettingsFilterDefinition FilterAtTop(SettingDefinition topSetting, SettingsHierarchy hierarchy,
            IEnumerable<SettingsFilterDefinition> filters, object settingsObject)
        {
            return FilterAtTop(topSetting, hierarchy, filters, settingsObject, out _);
        }

        // Every tree child can own the top section, whichever parent lists it.
        // An owner listed under several parents prefers a named parent over All settings.
        internal static SettingsFilterDefinition FilterAtTop(SettingDefinition topSetting, SettingsHierarchy hierarchy,
            IEnumerable<SettingsFilterDefinition> filters, object settingsObject, out SettingsFilterDefinition owner)
        {
            owner = null;
            var catalog = (filters ?? Enumerable.Empty<SettingsFilterDefinition>()).Where(filter => filter != null).ToList();
            var children = catalog.Where(SettingsNavigationState.IsNavigationChild).ToList();
            for (SettingDefinition section = topSetting; section != null; section = hierarchy.GetParent(section))
            {
                SettingsFilterDefinition match = children.FirstOrDefault(filter =>
                    (ReferenceEquals(section, topSetting) || filter.IncludeChildrenOfMatches) && filter.Matches(section, settingsObject));
                if (match == null) continue;
                owner = match.NavigationParentIds
                    .Where(id => !string.IsNullOrEmpty(id))
                    .Select(id => catalog.FirstOrDefault(filter => IsCategory(filter) && string.Equals(filter.Id, id, StringComparison.Ordinal)))
                    .FirstOrDefault(category => category != null);
                if (owner == null && !match.NavigationParentIds.Contains("", StringComparer.Ordinal)) continue;
                return match;
            }
            owner = null;
            return null;
        }

        internal static bool CrossesViewportTop(float rowTop, float rowHeight, float scrollTop) =>
            rowTop <= Math.Max(0f, scrollTop) && rowTop + rowHeight > Math.Max(0f, scrollTop);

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
