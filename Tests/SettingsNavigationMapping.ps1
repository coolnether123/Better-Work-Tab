#requires -Version 7.0
param(
    [Parameter(Mandatory = $true)][string]$BwtRoot,
    [switch]$LegacyMetadata
)
$ErrorActionPreference = 'Stop'
$searchRuntime = Get-Content -Raw -LiteralPath (Join-Path $BwtRoot 'Source/UI/Settings/BWTSettingsSearchRuntime.cs')
foreach ($method in 'Observe', 'TryGetAdvancedOnlyNotice') {
    if ($searchRuntime -notmatch ("(?s)internal static (?:void|bool) " + $method +
        '\([^)]*\)\s*\{\s*(?:notice = null;\s*)?if \(drawer == null \|\| !\(settingsObject is BetterWorkTabSettings\)')) {
        throw "$method must return before reading a foreign settings page."
    }
}
$filters = Get-Content -Raw -LiteralPath (Join-Path $BwtRoot 'Source/UI/Settings/BWTSettingsFilters.cs')
$ids = Get-Content -Raw -LiteralPath (Join-Path $BwtRoot 'Source/UI/Settings/SettingIDs.cs')
$metadata = if ($LegacyMetadata) { '' } else { 'public string[] NavigationParentIds;' }
$support = @'
using System;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using Spine.UI.SettingsFramework;
using Verse;
using static Better_Work_Tab.UI.Settings.SettingIDs;
namespace Verse {
    public static class Translation {
        public static string Translate(this string value, params object[] args) { return value; }
    }
}
namespace Spine.UI.SettingsFramework {
    public enum SettingType { Bool, Header, Spacer, Custom }
    public class SettingDefinition {
        public string Id, Label, Tooltip, FieldName;
        public object DefaultValue;
        public SettingType Type;
        public Func<object, bool> CustomHasNonDefaultValue;
    }
    public class SettingsFilterDefinition {
        public string Id, Label, Tooltip, Category, CategoryLabel;
        public Func<SettingDefinition, object, bool> Predicate;
        public bool IncludeChildrenOfMatches = true;
        METADATA
    }
}
namespace Better_Work_Tab {
    public class BetterWorkTabSettings {
        public bool HasViewedSetting(string id) { return false; }
    }
}
public static class NavigationMappingContract {
    static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
    public static void Run(bool legacy) {
        var filters = Better_Work_Tab.UI.Settings.BWTSettingsFilters.Create();
        Require(filters.Count == 25, "The existing filter catalog must not acquire duplicate navigation filters.");
        Require(filters.Select(f => f.Id).Distinct().Count() == filters.Count, "Filter IDs must stay unique.");
        var work = filters.Single(f => f.Id == "BWT.Settings.Category.workTab");
        var priorities = filters.Single(f => f.Id == "BWT.Settings.Category.priorities");
        Require(work.Predicate(new SettingDefinition { Id = UiManualPriorities }, null), "Work tab retains manual priorities.");
        Require(!priorities.Predicate(new SettingDefinition { Id = UiManualPriorities }, null), "Priorities must not claim manual priorities.");
        Require(!work.Predicate(new SettingDefinition { Id = HeadersHeader }, null), "Work tab parent predicate must not broaden to its children.");
        var header = filters.Single(f => f.Id == "system.headers");
        Require(header.Predicate(new SettingDefinition { Id = HeadersHeader }, null) && header.IncludeChildrenOfMatches,
            "Headers retain their existing root predicate and descendants.");
        var field = typeof(SettingsFilterDefinition).GetField("NavigationParentIds");
        if (legacy) {
            Require(field == null, "Legacy fixture must lack navigation metadata.");
            return;
        }
        Func<SettingsFilterDefinition, string[]> parents = f => (string[])field.GetValue(f) ?? new string[0];
        Require(filters.Where(f => parents(f).Contains(work.Id)).Select(f => f.Id).SequenceEqual(new[] {
            "system.headers", "system.dividers", "system.dragdrop", "system.ui", "system.clicks" }), "Work tab subsection order and IDs.");
        Require(filters.Where(f => parents(f).Contains(priorities.Id)).Select(f => f.Id).SequenceEqual(new[] {
            "system.priorities", "system.timePriority" }), "Priorities subsection order and IDs.");
        Require(filters.Where(f => parents(f).Contains("")).Select(f => f.Id).SequenceEqual(new[] {
            "system.skills", "system.subwork", "system.fluffyStyle", "system.workloads", "system.rules", "system.highlights", "system.animations" }),
            "All settings lists only the systems no named parent owns.");
        Require(filters.Where(f => f.Category == "systems").All(f => parents(f).Length == 1), "Each system is listed under exactly one tree parent.");
        Require(filters.Where(f => f.Category != "systems").All(f => parents(f).Length == 0), "Versions, states, presets and parents remain toolbar-only or top-level.");
        Require(filters.All(f => parents(f).All(id => id == "" || id == work.Id || id == priorities.Id)), "Every named parent must resolve.");
    }
}
'@
$source = $support.Replace('METADATA', $metadata) +
    [regex]::Replace($ids, '(?m)^using .*;\r?\n', '') +
    [regex]::Replace($filters, '(?m)^using .*;\r?\n', '')
Add-Type -TypeDefinition $source
[NavigationMappingContract]::Run($LegacyMetadata.IsPresent)
Write-Output "PASS: real BWT filter catalog preserves IDs, scopes, ordering and optional navigation metadata (legacy=$LegacyMetadata)."
