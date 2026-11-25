<#
Run with PowerShell 7 in a fresh hidden process. OutputRoot must be outside BwtRoot.
Compiles actual BWT migration, registry metadata, envelope validation, Spine Scribe,
and gateway/policy source against XML persistence and runtime stand-ins.
The test assembly is named Spine so the real gateway negotiates its external path.
No game is launched and no player settings are read or written.
#>
param(
    [Parameter(Mandatory = $true)][string]$BwtRoot,
    [Parameter(Mandatory = $true)][string]$OutputRoot,
    [string]$Public105StartupFixture,
    [string]$Public105ReleaseFixture
)
$ErrorActionPreference = 'Stop'
$output = [IO.Path]::GetFullPath($OutputRoot)
$sourceRoot = [IO.Path]::GetFullPath($BwtRoot).TrimEnd('\')
if ($output.TrimEnd('\').Equals($sourceRoot, [StringComparison]::OrdinalIgnoreCase) -or
    $output.StartsWith($sourceRoot + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw 'OutputRoot must be outside the BWT checkout.'
}
New-Item -ItemType Directory -Path $output -Force | Out-Null

function Read-Source([string]$path) { Get-Content -Raw -LiteralPath (Join-Path $BwtRoot $path) }
function Read-Method([string]$source, [string]$signature) {
    $start = $source.IndexOf($signature, [StringComparison]::Ordinal)
    if ($start -lt 0) { throw "Missing production method: $signature" }
    $body = $source.IndexOf('{', $start)
    $depth = 1
    for ($end = $body + 1; $end -lt $source.Length; $end++) {
        if ($source[$end] -eq '{') { $depth++ }
        if ($source[$end] -eq '}') { $depth-- }
        if ($depth -eq 0) { return $source.Substring($start, $end - $start + 1) }
    }
    throw "Unterminated production method: $signature"
}

# Immutable release source, verified against About/About.xml at this same commit.
$public105 = '979f50f504c8a68ec18179acf23ddfe37f098142'
$history = (& git -C $BwtRoot show "${public105}:Source/BetterWorkTabSettings.cs") -join "`n"
if ($LASTEXITCODE -ne 0) { throw 'Public 1.0.5 source is unavailable.' }
$metadata = (& git -C $BwtRoot show "${public105}:About/About.xml") -join "`n"
if ($LASTEXITCODE -ne 0 -or $metadata -notmatch '<modVersion>1\.0\.5</modVersion>') { throw 'Historical release identity mismatch.' }
$oldExpose = Read-Method $history 'public override void ExposeData()'
$historicalKeys = @([regex]::Matches($oldExpose, 'Scribe_\w+\.Look\(ref\s+\w+,\s*"([^"]+)"') |
    ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique)
if ($historicalKeys.Count -ne 75) { throw "Unexpected public 1.0.5 key count: $($historicalKeys.Count)" }
foreach ($field in 'enableColumnGrouping', 'enableScrollWheelPriority') {
    if ($oldExpose -notmatch "Scribe_Values.Look\(ref $field, `"$field`", false\)") { throw "Historical default changed: $field" }
}

$settings = Read-Source 'Source/BetterWorkTabSettings.cs'
$registry = Read-Source 'Source/UI/Settings/BWTSettingsRegistry.cs'
$support = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'SettingsPersistenceCompatibilitySupport.cs')
$selected = 'enableColumnGrouping','enableScrollWheelPriority','showExternalWorkTabColumns',
    'enableExtendedPriorities','delegateToExternalPriorityMods','selectedPriorityProviderId',
    'settingsSchemaVersion','enableSubWorkDrilldown','enableFluffyStyleFeatures','useRuleBuilder2',
    'enableTimePrioritySchedules','useLegacyWorkloads','workloadBackendChoiceMade','showGeneralTutorial','tutorialWelcomeCompleted',
    'activeTutorialLessonId','tutorialLessonPhase','tutorialFlowVersion','v2UpgradePromptPending',
    'priorityMode','Color_FloatMenuHighlight','workGridRendererMode'
$defaults = @()
$fields = @()
foreach ($field in $selected) {
    $default = [regex]::Match($settings, "public static [\w.]+ $field = [^;]+;")
    if ($default.Success) { $defaults += $default.Value }
    $member = [regex]::Match($settings, "public [\w.]+ $field(?: = [^;]+)?;")
    if (-not $member.Success) { throw "Missing settings field: $field" }
    $fields += $member.Value
}
# Preserve the reflected public field names used by the real envelope validator.
# Their unrelated types/initializers are not needed by this contract.
$allFields = [regex]::Matches($settings, 'public\s+(?!static)(?:[\w.<>,]+)\s+(\w+)\s*(?:=|;)') |
    ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique
foreach ($field in $allFields) { if ($field -notin $selected) { $fields += "public object $field = null;" } }
$attributes = [regex]::Match($settings, '(?s)private static readonly HashSet<string> AllowedSettingsEnvelopeAttributes.*?;').Value
if (-not $attributes) { throw 'Missing envelope attribute contract.' }
$envelope = Read-Method $settings 'private static bool HasUnknownSettingsEnvelopeShape(XmlNode settingsXml)'
$gate = [regex]::Match($settings, '(?s)bool unsafeSettingsEnvelope = .*?;').Value
if (-not $gate) { throw 'Missing settings schema admission gate.' }
$scribeMetadata = Read-Method $registry 'private static void ApplyScribeMetadata(SettingDefinition def)'
$support = $support.Replace('DEFAULT_FIELDS', ($defaults -join "`n"))
$support = $support.Replace('SETTINGS_FIELDS', ($fields -join "`n"))
$support = $support.Replace('ENVELOPE_ATTRIBUTES', $attributes).Replace('ENVELOPE_METHOD', $envelope)
$support = $support.Replace('ENVELOPE_GATE', $gate).Replace('SCRIBE_METADATA', $scribeMetadata)
$support = $support.Replace('HISTORICAL_KEYS', ('"' + ($historicalKeys -join '","') + '"'))
$world = Read-Source 'Source/Features/Workloads/GameComponent_BWTWorldSettings.cs'
$workloadMode = Read-Source 'Source/Features/Workloads/V2/Runtime/WorkloadModeService.cs'
$modeSelector = [regex]::Match($workloadMode, '(?s)internal static WorkloadBackendMode CurrentMode =>.*?;').Value
$modeSelector += [regex]::Match($workloadMode, '(?s)internal static WorkloadBackendMode Resolve\(.*?;').Value
if (-not $modeSelector) { throw 'Missing workload backend selector.' }
$support = $support.Replace('WORKLOAD_MODE_SELECTOR', $modeSelector)
$worldSupport = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'WorldPersistenceCompatibilitySupport.cs')
$worldSupport = $worldSupport.Replace('RECONCILE_POST_LOAD', (Read-Method $world 'public void ReconcilePostLoad(string currentWorklistName)'))
$worldSupport = $worldSupport.Replace('ENSURE_CURRENT_WORKLIST', (Read-Method $world 'private void EnsureCurrentWorklist()'))
$selectionField = [regex]::Match($world, '\[NonSerialized\] private string _loadedCurrentWorklistName;').Value
$selectionScribe = [regex]::Match($world, '(?s)string currentWorklistName = "";.*?(?=\s*Scribe_Collections.Look\(ref ColumnBaselineOrder)').Value
$completePostLoad = [regex]::Match($world, 'Root.Lifecycle.CompletePostLoad\([^;]+;').Value
if (-not $selectionField -or -not $selectionScribe -or -not $completePostLoad) { throw 'Missing world selection persistence boundary.' }
$worldSupport = $worldSupport.Replace('SELECTION_FIELD', $selectionField).Replace('SELECTION_SCRIBE', $selectionScribe).
    Replace('COMPLETE_POST_LOAD', $completePostLoad.Replace('Root.Lifecycle.CompletePostLoad', 'ReconcilePostLoad'))
$sources = @($support, $worldSupport)
foreach ($path in @(
    'Source/Features/Migration/BWT20SettingsMigration.cs',
    'Source/Features/Migration/BWT20UpgradePolicy.cs',
    'Source/Features/Migration/BWT20CohortPolicy.cs',
    'Source/Mod Support/OptionalModSettingsAvailability.cs',
    'Source/Mod Support/Mods/Spine/SpineCompatibilityGateway.cs',
    'Source/Mod Support/Mods/Spine/SpineCompatibilityPolicy.cs',
    'Source/Spine/Core/Diagnostics/ApiDescriptors.cs',
    'Source/Spine/UI/SettingsFramework/SettingsScribe.cs',
    'Source/Spine/UI/SettingsFramework/SettingSuppression.cs'
)) { $sources += Read-Source $path }
$imports = @($sources | ForEach-Object { [regex]::Matches($_, '(?m)^using [^;]+;') } | ForEach-Object { $_.Value } | Sort-Object -Unique)
$bodies = @($sources | ForEach-Object { [regex]::Replace($_, '(?m)^using [^;]+;', '') })
# Add-Type assigns a random assembly identity even with OutputAssembly. Compile
# with Roslyn directly so the unchanged gateway sees the real external identity.
Add-Type -TypeDefinition 'internal sealed class LoadRoslynForSettingsContract { }'
$syntax = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText(($imports + $bodies) -join "`n")
$references = [Microsoft.CodeAnalysis.MetadataReference[]]@(
    ([AppContext]::GetData('TRUSTED_PLATFORM_ASSEMBLIES') -split [IO.Path]::PathSeparator) |
        ForEach-Object { [Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($_) }
)
$options = [Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new([Microsoft.CodeAnalysis.OutputKind]::DynamicallyLinkedLibrary)
$compilation = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create('Spine').WithOptions($options).
    AddSyntaxTrees([Microsoft.CodeAnalysis.SyntaxTree[]]@($syntax)).AddReferences($references)
$stream = [IO.File]::Create((Join-Path $output 'Spine.dll'))
try { $result = $compilation.Emit($stream) } finally { $stream.Dispose() }
if (-not $result.Success) { throw ($result.Diagnostics -join "`n") }
[void][Reflection.Assembly]::LoadFrom((Join-Path $output 'Spine.dll'))
[SettingsPersistenceCompatibilityContract]::Run($Public105StartupFixture, $Public105ReleaseFixture)
