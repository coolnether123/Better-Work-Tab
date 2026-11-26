param([ValidateSet('All','Encoding','WorkRework','Legacy','DisabledClear','Vse','SettingsGuard','Highlight')][string]$Case = 'All')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$failures = [Collections.Generic.List[string]]::new()

function Assert-Source([string]$RelativePath, [string]$Pattern, [string]$Failure) {
    if ([IO.File]::ReadAllText((Join-Path $root $RelativePath)) -notmatch $Pattern) {
        $failures.Add($Failure)
    }
}

if ($Case -in 'All','Encoding') {
    $utf8 = [Text.UTF8Encoding]::new($false, $true)
    $tracked = git -c core.quotepath=false -C $root ls-files
    if ($LASTEXITCODE -ne 0) { throw 'Could not list tracked release sources.' }
    foreach ($relativePath in $tracked) {
        $path = Join-Path $root $relativePath
        if (!(Test-Path -LiteralPath $path -PathType Leaf)) { continue }
        $bytes = [IO.File]::ReadAllBytes($path)
        if ([Array]::IndexOf($bytes, [byte]0) -ge 0) { continue }
        try { $text = $utf8.GetString($bytes) } catch { continue }
        if ($text -cmatch '[\u00c3\u00c2][\u0080-\u00bf\u0152\u0153\u0160\u0161\u0178\u017d\u017e\u0192\u02c6\u02dc\u2013-\u203a\u20ac\u2122]|\u00e2[\u20ac\u02dc]') {
            $failures.Add("Double-encoded UTF-8: $relativePath")
        }
    }
}

if ($Case -in 'All','WorkRework') {
    Assert-Source 'Source/Features/RaisedPriorityMaximum/PriorityRangePolicy.cs' 'GetEditableMaximum\(int currentPriority\)[\s\S]*?WorkReworkPrioritySupport\.Maximum' 'Work Rework max is ignored during BWT click and wheel cycles.'
    Assert-Source 'Source/Features/RaisedPriorityMaximum/WorkPrioritySystem.cs' 'GetMaxPriority\(\)[\s\S]*?return WorkReworkPrioritySupport\.Maximum;[\s\S]*?ClampPriority\(int priority\)[\s\S]*?WorkReworkPrioritySupport\.Maximum' 'Work Rework max is ignored by color and writes.'
    Assert-Source 'Source/Features/Application/WorkTabApplication.cs' 'SetDisplayedParentPriority\([\s\S]*?using \(WorkReworkPrioritySupport\.EnterParentCommand\(\)\)\s*\{\s*return ApplyParent' 'BWT cell input bypasses the Work Rework parent command scope.'
    Assert-Source 'Source/Features/Application/WorkTabApplication.cs' 'SubmitDisplayedParentPriorityBatch\([\s\S]*?using \(WorkReworkPrioritySupport\.EnterParentCommand\(\)\)\s*\{\s*return ApplyAtomicMutationPlan' 'BWT Shift-header input bypasses the Work Rework parent command scope.'
}

if ($Case -in 'All','Legacy') {
    Assert-Source 'Source/UI/Settings/BWTSettingsRegistry.cs' 'DrawLegacyWorkloadsToggle[\s\S]*?bool useLegacy = BWTWorkloadSettingsOwnershipPolicy\.ResolveLegacyMode\(settings\)' 'The legacy checkbox displays the stored flag rather than the active backend.'
    Assert-Source 'Source/UI/Settings/BWTWorkTabContextSettingsRouter.cs' 'previousLegacy = ResolveLegacyMode\(settings\)' 'The legacy toggle captures the stored flag rather than the active backend.'
    Assert-Source 'Source/UI/Settings/BWTSettingsJsonService.cs' 'importedLegacyMode = data\.Settings\.workloadBackendChoiceMade\s*\? data\.Settings\.useLegacyWorkloads\s*:\s*effectiveLegacyMode' 'An unmarked JSON import does not explicitly keep the current backend.'
}

if ($Case -in 'All','DisabledClear') {
    Assert-Source 'Source/Features/Patches/Patch_Pawn_WorkSettings_SetPriority.cs' '__state != 0 && pawn\?\.WorkTypeIsDisabled\(w\) == true' 'Disabled work skips cache invalidation even on a zero clear.'
}

if ($Case -in 'All','Vse') {
    Assert-Source 'Source/Mod Support/Mods/Vanilla Skills Expanded/VanillaSkillsExpandedSupport.cs' 'GetActiveModWithIdentifier\(VanillaSkillsExpandedPackageId, ignorePostfix: true\)' 'VSE detection does not ignore package ID postfixes.'
}

if ($Case -in 'All','SettingsGuard') {
    Assert-Source 'Source/BetterWorkTab.cs' 'override void DoSettingsWindowContents\(Rect inRect\)\s*\{\s*if \(Settings == null\)\s*\{\s*return;' 'Settings draws even when the settings object is unavailable.'
}

if ($Case -in 'All','Highlight') {
    Assert-Source 'Source/UI/MainTabWindow_BetterWork.cs' 'MethodImplOptions\.NoInlining\)\]\s*internal void DrawAllRowContent\(PawnTable table,[^)]*\)\s*\{\s*WorkTabBodyRenderer\.DrawRowContent\(table,' 'Work Box Highlight has no patchable window target with a table argument.'
    Assert-Source 'Source/UI/WorkGrid/Rendering/WorkTabBodyRenderer.cs' '(?s)void DrawOrderedPhases\(.*?_window\.DrawAllRowContent\(pass\.Table,.*?void DrawTimedPhases\(.*?_window\.DrawAllRowContent\(pass\.Table,' 'A row render path bypasses the Work Box Highlight target.'
}

if ($failures.Count) {
    $failures | ForEach-Object { "FAIL $_" }
    exit 1
}
"PASS Release polish compatibility: $Case"
