$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$registry = Get-Content "$root/Source/UI/Settings/BWTSettingsRegistry.cs" -Raw
[xml]$english = Get-Content "$root/Languages/English/Keyed/BWT_Settings.xml" -Raw

$filters = Get-Content "$root/Source/UI/Settings/BWTSettingsFilters.cs" -Raw
if ($filters -notmatch 'Label = \("BWT_Settings_" \+ rootId\)\.Translate\(') {
    throw 'System tree nodes with an existing heading must read its translation key.'
}
$ids = Get-Content "$root/Source/UI/Settings/SettingIDs.cs" -Raw
$systems = [regex]::Matches($filters, 'BuildSystemFilter\("(system\.[^"]+)", (\w+)\)')
if ($systems.Count -ne 12) { throw "Expected 12 mapped system nodes, got $($systems.Count)." }
foreach ($system in $systems) {
    $constant = $system.Groups[2].Value
    $id = [regex]::Match($ids, 'const string ' + $constant + ' = "([^"]+)"').Groups[1].Value
    $key = "BWT_Settings_$id"
    if (!$id -or !$english.LanguageData.$key) { throw "Missing heading translation for $constant." }
}
if ($english.LanguageData.'BWT_Settings_features.dragdrop' -cne 'Reorder rows and columns' -or
    $english.LanguageData.'BWT_Settings_features.uiElements' -cne 'Work tab display') {
    throw 'Reordering and display headings must keep their descriptive names.'
}
'PASS 12 system navigation labels share their heading translations.'
