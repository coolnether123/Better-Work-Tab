$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$registry = Get-Content "$root/Source/UI/Settings/BWTSettingsRegistry.cs" -Raw
[xml]$english = Get-Content "$root/Languages/English/Keyed/BWT_Settings.xml" -Raw

$settings = Get-Content "$root/Source/BetterWorkTabSettings.cs" -Raw
$contributors = Get-Content "$root/Source/Mod Support/Mods/Fluffy WorkTab/FluffyWorkTabGateway.cs" -Raw
$definitions = $settings + [Environment]::NewLine +
    (Get-Content "$root/Source/UI/WorkGrid/Contracts/WorkGridRenderContracts.cs" -Raw) + [Environment]::NewLine +
    (Get-Content "$root/Source/Mod Support/Mods/Fluffy WorkTab/FluffyWorkTabCoexistence.cs" -Raw) + [Environment]::NewLine +
    (Get-Content "$root/Source/Features/RaisedPriorityMaximum/PriorityAuthorityModels.cs" -Raw) + [Environment]::NewLine +
    (Get-Content "$root/Source/Spine/UI/SettingsFramework/SettingsListDrawer.cs" -Raw)
$definitions = [regex]::Replace($definitions, '(?m)//.*$', '')
$types = @('SubWorkDrilldownModifier', 'SubWorkDrilldownButton', 'SubWorkTransitionStyle',
    'SubWorkDisabledParentMode', 'PriorityMode', 'AutoDisabledPriorityMode', 'ShowUIMode',
    'SkillViewHoverMode', 'HoverEffectScope', 'WorkGridRendererMode', 'RulesetViewMode',
    'MpConflictMode', 'WorkTabOwnerPreference', 'SubWorkDrilldownStyle', 'PriorityDataAuthorityPreference', 'DebugFeature', 'SettingsViewMode')
$declared = [regex]::Matches($registry + $contributors, '\.Enum\(').Count
if ($declared -ne 16) { throw "Audit all $declared enum controls after changing the registry." }
$failures = @()
$count = 0
foreach ($type in $types) {
    $definition = [regex]::Match($definitions, 'enum\s+' + $type + '\s*\{([^}]+)\}')
    if (!$definition.Success) { throw "Could not find $type." }
    $labels = @()
    foreach ($item in ($definition.Groups[1].Value -split ',')) {
        $name = [regex]::Match($item.Trim(), '^\w+').Value
        if (!$name) { continue }
        $key = "BWT_Enum_${type}_$name"
        $label = $english.LanguageData.$key
        if (!$label -or $label -cmatch '[a-z][A-Z]|\w_\w' -or $label -cin $labels) { $failures += $key }
        $labels += $label
        $count++
    }
}
if ($failures.Count) { throw "Missing, raw or duplicate display labels: $($failures -join ', ')" }
if ($registry -notmatch 'EnumLabelProvider\s*=\s*value\s*=>\s*ResolveEnumLabel' -or
    $registry -notmatch 'ResolveEnumLabel\(typeof\(DebugFeature\), feature\)' -or
    $registry -notmatch 'ResolveEnumLabel\(typeof\(BetterWorkTabSettings\.SubWorkTransitionStyle\), style\)' -or
    $contributors -notmatch 'BWT_Enum_PriorityDataAuthorityPreference_') {
    throw 'The generic enum path, custom picker, authority and debug menu must all use translated labels.'
}
"PASS $count distinct-value labels across $($types.Count) enum types and $declared controls."
