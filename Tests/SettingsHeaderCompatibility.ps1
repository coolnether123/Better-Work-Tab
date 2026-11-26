<#
Run in a fresh, hidden Windows PowerShell process for each Signature.
Compiles the BWT patch and real Spine header method bodies against drawing
recorders, then installs the patch with the supplied production Harmony DLL.
No RimWorld process or Unity runtime is loaded.
#>
param(
    [Parameter(Mandatory = $true)][string]$BwtRoot,
    [Parameter(Mandatory = $true)][string]$LegacySpineRoot,
    [string]$PriorSpineRoot,
    [Parameter(Mandatory = $true)][string]$HarmonyAssemblyPath,
    [Parameter(Mandatory = $true)][ValidateSet('Embedded', 'Prior', 'Legacy', 'Both')][string]$Signature
)
$ErrorActionPreference = 'Stop'

function Read-HeaderMethod([string]$root, [int]$parameterCount) {
    $source = Get-Content -Raw -LiteralPath (Join-Path $root 'Source\Spine\UI\SettingsFramework\SettingWidgets.cs')
    $match = [regex]::Match($source, '(?s)private static void DrawSectionHeader\(.*?(?=\s*public static void DrawHeader)')
    if (-not $match.Success) { throw "Section header method not found under $root" }
    $parameters = 4 + [int]$match.Value.Contains('bool lightStyle') + [int]$match.Value.Contains('bool treeHeading')
    if ($parameters -ne $parameterCount) { throw "Unexpected header ABI under $root" }
    return $match.Value
}

$headerMethods = @()
if ($Signature -in 'Embedded', 'Both') { $headerMethods += Read-HeaderMethod $BwtRoot 6 }
if ($Signature -in 'Prior', 'Both' -and $PriorSpineRoot) { $headerMethods += Read-HeaderMethod $PriorSpineRoot 5 }
if ($Signature -in 'Legacy', 'Both') { $headerMethods += Read-HeaderMethod $LegacySpineRoot 4 }
$expectedParameters = switch ($Signature) {
    'Prior' {
        if (!$PriorSpineRoot) { throw 'PriorSpineRoot is required for the five-parameter header.' }
        5
    }
    'Legacy' { 4 }
    default { 6 }
}
$patch = Get-Content -Raw -LiteralPath (Join-Path $BwtRoot 'Source\UI\Settings\BWTSettingsLabelAlignment.cs')
$patch = $patch.Substring($patch.IndexOf('namespace Better_Work_Tab.UI.Settings'))
[void][Reflection.Assembly]::LoadFrom($HarmonyAssemblyPath)

$support = @'
using System;
using System.Reflection;
using HarmonyLib;
using Spine.UI.SettingsFramework;
using UnityEngine;
using Verse;

namespace UnityEngine
{
    public struct Rect
    {
        public float x, y, width, height;
        public float yMax { get { return y + height; } }
        public Rect(float x, float y, float width, float height)
        { this.x = x; this.y = y; this.width = width; this.height = height; }
    }
    public struct Color
    {
        public float r, g, b, a;
        public Color(float r, float g, float b, float a = 1f)
        { this.r = r; this.g = g; this.b = b; this.a = a; }
        public static Color white { get { return new Color(1f, 1f, 1f); } }
        public static Color Lerp(Color from, Color to, float t)
        { return new Color(from.r + (to.r-from.r)*t, from.g + (to.g-from.g)*t,
            from.b + (to.b-from.b)*t, from.a + (to.a-from.a)*t); }
    }
    public enum TextAnchor { UpperLeft, MiddleLeft }
    public static class Mathf { public static float Max(float a, float b) { return Math.Max(a, b); } }
    public static class GUI { public static Color color; }
}
namespace Verse
{
    public enum GameFont { Tiny, Small, Medium }
    public static class Text { public static GameFont Font; public static TextAnchor Anchor; }
    public static class Widgets
    {
        public static Rect LabelRect, SeparatorRect;
        public static Color LabelColor, SeparatorColor;
        public static GameFont LabelFont;
        public static string LabelText;
        public static void Label(Rect rect, string text)
        { LabelRect = rect; LabelColor = GUI.color; LabelFont = Text.Font; LabelText = text; }
        public static void DrawBoxSolid(Rect rect, Color color)
        { SeparatorRect = rect; SeparatorColor = color; }
    }
}
namespace Spine.UI.SettingsFramework
{
    public static class SettingWidgets
    {
        private static readonly Color SettingLabelColor = new Color(0.78f, 0.77f, 0.74f);
        private static Color ResolveSectionAccent(Color? color)
        { return color ?? new Color(0.9f, 0.85f, 0.7f); }
        HEADER_METHODS
    }
}
public static class HeaderCompatibilityContract
{
    public static void Run(int expectedParameters)
    {
        Type patch = typeof(Better_Work_Tab.UI.Settings.Patch_SettingsSectionHeader_Aligned);
        MethodInfo target = (MethodInfo)AccessTools.Method(patch, "TargetMethod").Invoke(null, null);
        Require(target != null, "Header target must resolve before Harmony installation");
        Require(target.GetParameters().Length == expectedParameters, "Prefer the current ABI; fall back for legacy Spine");
        var harmony = new Harmony("bwt.tests.settings-header-compatibility");
        var cases = new object[expectedParameters == 6 ? 16 : 8][];
        var before = new object[cases.Length][];
        for (int i = 0; i < cases.Length; i++)
        {
            var rect = new Rect(5f, 20f, 200f, 28f);
            var bounds = new Rect(45f, 999f, (i & 4) == 0 ? 120f : 0f, 999f);
            Color? accent = (i & 2) == 0 ? (Color?)null : new Color(0.2f, 0.4f, 0.6f, 0.8f);
            switch (expectedParameters)
            {
                case 6: cases[i] = new object[] { rect, bounds, "Heading", accent, (i & 1) != 0, (i & 8) != 0 }; break;
                case 5: cases[i] = new object[] { rect, bounds, "Heading", accent, (i & 1) != 0 }; break;
                default: cases[i] = new object[] { rect, bounds, "Heading", accent }; break;
            }
            before[i] = Draw(target, cases[i]);
        }
        try
        {
            harmony.CreateClassProcessor(patch).Patch();
            Require(Harmony.GetPatchInfo(target).Owners.Contains(harmony.Id), "Harmony must own the resolved header");
            for (int i = 0; i < cases.Length; i++)
            {
                object[] after = Draw(target, cases[i]);
                for (int field = 0; field < after.Length; field++)
                    Require(Equals(before[i][field], after[field]), "Original style/state changed, case " + i + ", field " + field);
                Rect bounds = (Rect)cases[i][1];
                Require(Widgets.LabelRect.x == bounds.x && Widgets.LabelRect.width == Math.Max(0f, bounds.width),
                    "Aligned label must use the full hierarchy bounds");
                Require(Widgets.SeparatorRect.x == bounds.x && Widgets.SeparatorRect.width == Math.Max(0f, bounds.width),
                    "Separator must align with the label");
            }
        }
        finally { harmony.UnpatchAll(harmony.Id); }
        Console.WriteLine("PASS settings-header signature=" + expectedParameters + " cases=" + cases.Length
            + " Harmony=" + typeof(Harmony).Assembly.GetName().Version);
    }
    private static object[] Draw(MethodInfo target, object[] args)
    {
        Text.Font = GameFont.Tiny;
        Text.Anchor = TextAnchor.UpperLeft;
        GUI.color = new Color(0.1f, 0.2f, 0.3f, 0.4f);
        target.Invoke(null, args);
        Require(Text.Font == GameFont.Tiny && Text.Anchor == TextAnchor.UpperLeft
            && GUI.color.Equals(new Color(0.1f, 0.2f, 0.3f, 0.4f)), "Drawing must restore GUI state");
        return new object[] { Widgets.LabelFont, Widgets.LabelColor, Widgets.LabelText,
            Widgets.LabelRect.y, Widgets.LabelRect.height, Widgets.SeparatorRect.y,
            Widgets.SeparatorRect.height, Widgets.SeparatorColor };
    }
    private static void Require(bool passed, string message)
    { if (!passed) throw new Exception(message); }
}
'@
$source = $support.Replace('HEADER_METHODS', ($headerMethods -join [Environment]::NewLine)) + $patch
Add-Type -TypeDefinition $source -ReferencedAssemblies $HarmonyAssemblyPath -Language CSharp
[HeaderCompatibilityContract]::Run($expectedParameters)
