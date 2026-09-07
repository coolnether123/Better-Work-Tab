using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace BetterWorkTab.WorkloadsV2.Deterministic
{
    internal static class ManualPrioritiesContextCategoryContractTests
    {
        public static void Run()
        {
            string root = TestSupport.FindRepositoryRoot(
                Path.Combine("Source", "UI", "Settings", "BWTSettingsFilters.cs"),
                "manual priorities contextual category");
            string settingsDirectory = Path.Combine(root, "Source", "UI", "Settings");
            string filters = File.ReadAllText(Path.Combine(settingsDirectory, "BWTSettingsFilters.cs"));
            string router = File.ReadAllText(Path.Combine(settingsDirectory, "BWTWorkTabContextSettingsRouter.cs"));
            string settingIds = File.ReadAllText(Path.Combine(settingsDirectory, "SettingIDs.cs"));
            Dictionary<string, string> ids = Regex.Matches(settingIds,
                    @"public\s+const\s+string\s+(?<name>\w+)\s*=\s*""(?<id>[^""]+)""")
                .Cast<Match>()
                .ToDictionary(match => match.Groups["name"].Value, match => match.Groups["id"].Value);
            string manualPrioritiesId = ids["UiManualPriorities"];

            TestAssert.True(CategoryIds(filters, "workTab", ids).Contains(manualPrioritiesId),
                "Work tab must match the canonical manual-priorities setting");
            TestAssert.False(CategoryIds(filters, "priorities", ids).Contains(manualPrioritiesId),
                "Priorities must not claim the manual-priorities checkbox setting");

            Match context = Regex.Match(router,
                @"if\s*\(TryGetManualPrioritiesContext\(mousePosition\)\)\s*\{\s*return\s+CreateContextRequest\(\s*""[^""]*""\s*,\s*""[^""]*""\s*,\s*(?<target>\w+)\s*,",
                RegexOptions.Singleline);
            TestAssert.True(context.Success, "the manual-priorities context request must exist");
            TestAssert.Equal("UiManualPriorities", context.Groups["target"].Value,
                "the contextual router must retain the exact UiManualPriorities target");
        }

        private static HashSet<string> CategoryIds(
            string filters,
            string category,
            IReadOnlyDictionary<string, string> ids)
        {
            Match registration = Regex.Match(filters,
                @"BuildPrimaryCategory\(""" + Regex.Escape(category) +
                @"""\s*,\s*""[^""]*""\.Translate\(\)\s*,(?<ids>[^;]*?)\)",
                RegexOptions.Singleline);
            TestAssert.True(registration.Success, "primary category must exist: " + category);
            return new HashSet<string>(registration.Groups["ids"].Value.Split(',').Select(token =>
            {
                string value = token.Trim();
                return value.StartsWith("\"", StringComparison.Ordinal)
                    ? value.Trim('"')
                    : ids[value];
            }), StringComparer.Ordinal);
        }
    }
}
