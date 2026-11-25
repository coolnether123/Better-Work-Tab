$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$registry = Get-Content "$root/Source/UI/Settings/BWTSettingsRegistry.cs" -Raw
[xml]$english = Get-Content "$root/Languages/English/Keyed/BWT_Settings.xml" -Raw

$provider = Get-Content "$root/Source/Features/RaisedPriorityMaximum/PriorityProviderSelector.cs" -Raw
if ($provider -notmatch '(?s)ResolveAutomaticProvider\(.*?GetAutoConfiguredMaxPriority\(\).*?requiredPriority <= PriorityConstants\.VanillaMax\).*?CreateVanillaSnapshot\(false\).*?CreateBetterWorkTabSnapshot\(true, autoMaxPriority\)') {
    throw 'Recheck the UI copy against the current Auto priority policy.'
}
if ($registry -notmatch '(?s)ReadOnly\(\s*AutoPriorityActiveRange,.*?GetEffectiveMaxPriority\(\).*?\.ShownWhen\(s => \(\(BetterWorkTabSettings\)s\)\.priorityMode == PriorityMode\.Auto\)' -or
    $english.LanguageData.'BWT_Settings_priority.autoActiveRange' -cne 'Active priorities' -or
    $english.LanguageData.'BWT_Settings_ui.maxPriority' -cne 'Priority expansion limit') {
    throw 'Auto must distinguish the current range from the limit that applies if the range expands.'
}
'PASS Auto shows the live priority range separately from its configured expansion limit.'
