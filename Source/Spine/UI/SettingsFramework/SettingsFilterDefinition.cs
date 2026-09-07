using System;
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

        public bool Matches(SettingDefinition definition, object settingsObject)
        {
            return definition != null && Predicate != null && Predicate(definition, settingsObject);
        }
    }

    // An existing filter category opts a consumer into primary navigation.
    // Keep this protocol internal so older consumers retain their plain drawer.
    internal static class SettingsPrimaryNavigation
    {
        internal const string Marker = "Spine.Settings.PrimaryNavigation";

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
