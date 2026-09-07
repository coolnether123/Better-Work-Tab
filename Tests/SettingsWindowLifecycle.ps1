<#
Run with PowerShell 7 in a fresh hidden process and an explicit BwtRoot.
Compiles the actual BWT window service and cached-page lifecycle against a
recording settings provider. No RimWorld process or player settings are used.
#>
param([Parameter(Mandatory = $true)][string]$BwtRoot)
$ErrorActionPreference = 'Stop'
$ui = Get-Content -Raw -LiteralPath (Join-Path $BwtRoot 'Source\UI\BetterWorkTabSettingsUI.cs')
$start = $ui.IndexOf('internal static IContextualSettingsLease ContextualSettings =>', [StringComparison]::Ordinal)
$end = $ui.IndexOf('private static void MarkSettingViewed(', [StringComparison]::Ordinal)
if ($start -lt 0 -or $end -le $start) { throw 'Cached settings page lifecycle boundary is missing.' }
$support = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'SettingsWindowLifecycleSupport.cs')
$support = $support.Replace('PRODUCTION_PAGE_LIFECYCLE', $ui.Substring($start, $end - $start))
$service = Get-Content -Raw -LiteralPath (Join-Path $BwtRoot 'Source\UI\Settings\BetterWorkTabSettingsWindowService.cs')
$sources = @($support, $service)
$imports = @($sources | ForEach-Object { [regex]::Matches($_, '(?m)^using [^;]+;') } | ForEach-Object Value | Sort-Object -Unique)
$bodies = @($sources | ForEach-Object { [regex]::Replace($_, '(?m)^using [^;]+;', '') })
Add-Type -TypeDefinition (($imports + $bodies) -join "`n") -Language CSharp
[SettingsWindowLifecycleContract]::Run()
