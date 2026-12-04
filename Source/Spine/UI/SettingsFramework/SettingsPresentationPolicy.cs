using System;
using System.Text.RegularExpressions;

namespace Spine.UI.SettingsFramework
{
    internal static class SettingsOptionLabels
    {
        private static readonly Regex WordBoundaries = new Regex(
            @"(?<=[\p{Lu}])(?=\p{Lu}\p{Ll})|(?<=[\p{Ll}\p{Nd}])(?=\p{Lu})|(?<=\p{L})(?=\p{Nd})|_+");

        internal static string Readable(string identifier)
        {
            string[] words = WordBoundaries.Replace(identifier, " ").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < words.Length; i++)
            {
                string word = words[i];
                if (i == 0)
                    words[i] = char.ToUpperInvariant(word[0]) + word.Substring(1);
                else if (!string.Equals(word, word.ToUpperInvariant(), StringComparison.Ordinal))
                    words[i] = word.ToLowerInvariant();
            }
            return string.Join(" ", words);
        }
    }

    internal enum ContextualGesture { AltClick, CtrlShiftClick, MiddleClick }

    internal static class ContextualGesturePolicy
    {
        internal static ContextualGesture FromStored(int value)
        {
            return value >= 0 && value <= 2 ? (ContextualGesture)value : ContextualGesture.AltClick;
        }

        internal static bool Matches(ContextualGesture gesture, int button, bool alt, bool control, bool shift)
        {
            switch (gesture)
            {
                case ContextualGesture.AltClick: return button == 0 && alt;
                case ContextualGesture.CtrlShiftClick: return button == 0 && control && shift && !alt;
                case ContextualGesture.MiddleClick: return button == 2 && !alt && !control && !shift;
                default: return false;
            }
        }
    }

    internal static class SpineUiPreferenceKeys
    {
        internal const string Gesture = "CoolNether123.Spine.ContextualGesture";
        internal const string ViewModePrefix = "CoolNether123.Spine.ViewMode.";
        internal static string ViewMode(string consumerId) => ViewModePrefix + consumerId;
        internal static int EncodeViewMode(SettingsViewMode mode) => mode == SettingsViewMode.Advanced ? 1 : 0;
        internal static SettingsViewMode DecodeViewMode(int value) =>
            value == 1 ? SettingsViewMode.Advanced : SettingsViewMode.Simple;
    }

    internal static class ContextualHintPolicy
    {
        internal const float Height = 22f;
        internal const float Gap = 4f;
        internal const int MinimumListRows = 3;
        internal const string GestureToken = "{0}";

        internal static float ReservedHeight(string label, float listHeight, float rowHeight) =>
            !string.IsNullOrEmpty(label) && listHeight - (Height + Gap) >= MinimumListRows * rowHeight
                ? Height + Gap : 0f;
        internal static bool IsInteractive(string label) => label != null && label.Contains(GestureToken);
        internal static string Format(string label, string gestureName) =>
            (label ?? string.Empty).Replace(GestureToken, gestureName);
    }

    internal static class SettingsPresentationPolicy
    {
        internal static int FooterRows(bool transferActions, bool contextualHint) =>
            transferActions || contextualHint ? 1 : 0;

        internal const int MinimumSettingsForSearch = 5;

        internal static bool ShowSearch(int settingCount)
        {
            return settingCount >= MinimumSettingsForSearch;
        }

        internal static bool ShowFilters(int settingCount) => settingCount >= 11;

        internal static bool ShowViewModes(
            System.Collections.Generic.IEnumerable<SettingsFilterDefinition> filters,
            int settingCount = 0, int advancedOnlySettingCount = 0) =>
            HasPrimaryNavigation(filters) || ShowFilters(settingCount) && advancedOnlySettingCount >= 4;

        internal static bool HasPrimaryNavigation(System.Collections.Generic.IEnumerable<SettingsFilterDefinition> filters) =>
            filters != null && System.Linq.Enumerable.Any(filters, SettingsPrimaryNavigation.IsCategory);
    }
}
