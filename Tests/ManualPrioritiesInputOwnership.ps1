<#
Run in a fresh, hidden Windows PowerShell process with an explicit BwtRoot.
Compiles the actual Manual priorities input method against a widget recorder
whose mouse state is independent of Event.current, as in Verse's draggable
widget. No RimWorld process or Unity runtime is loaded.
#>
param(
    [Parameter(Mandatory = $true)][string]$BwtRoot
)
$ErrorActionPreference = 'Stop'

$chrome = Get-Content -Raw -LiteralPath (Join-Path $BwtRoot 'Source\UI\Chrome\WorkTabChrome.cs')
$method = [regex]::Match($chrome, '(?s)private static void HandleManualPrioritiesCheckboxInput\(.*?(?=\s*private void DrawManualPrioritiesCheckboxDirect)')
if (-not $method.Success) { throw 'Manual priorities input method not found' }

$support = @'
using System;
using UnityEngine;
using Verse;

namespace UnityEngine
{
    public struct Rect
    {
        public float x, y, width, height;
        public Rect(float x, float y, float width, float height)
        { this.x = x; this.y = y; this.width = width; this.height = height; }
    }
    public enum EventType { MouseDown, MouseUp, Repaint, Layout, Used }
    public enum TextAnchor { UpperLeft, MiddleLeft }
    public sealed class Event
    {
        public static Event current;
        public bool alt;
        public EventType type;
        public void Use() { type = EventType.Used; }
    }
}
namespace Verse
{
    public static class Text { public static TextAnchor Anchor; }
    public static class Widgets
    {
        public static bool MouseDown, MouseUp, Armed;
        public static int Calls, Toggles;
        public static Rect LastRect;
        public static bool LastSound, LastDraggable;
        public static TextAnchor LastAnchor;

        public static void ToggleInvisibleDraggable(
            Rect rect, ref bool enabled, bool sound, bool draggable)
        {
            Calls++;
            LastRect = rect;
            LastSound = sound;
            LastDraggable = draggable;
            LastAnchor = Text.Anchor;
            // Deliberately ignores Event.current, including Event.Use().
            if (MouseDown) Armed = true;
            if (MouseUp && Armed)
            {
                enabled = !enabled;
                Armed = false;
                Toggles++;
            }
        }
    }
}
namespace Better_Work_Tab.UI.Chrome
{
    internal sealed class WorkTabChrome
    {
        PRODUCTION_METHOD

        public static void Exercise(Rect rect, ref bool enabled)
        { HandleManualPrioritiesCheckboxInput(rect, ref enabled); }
    }
}
public static class ManualPrioritiesInputOwnershipContract
{
    public static void Run()
    {
        Rect rect = new Rect(12f, 34f, 180f, 24f);
        EventType[] phases = { EventType.MouseDown, EventType.MouseUp,
            EventType.Repaint, EventType.Layout };
        int blockedCases = 0;
        foreach (bool initial in new[] { false, true })
        foreach (EventType phase in phases)
        foreach (bool consumed in new[] { false, true })
        {
            // Used without Alt also belongs to the earlier input owner.
            Event.current = new Event { type = phase, alt = !consumed };
            if (consumed) Event.current.Use();
            foreach (bool down in new[] { false, true })
            {
                bool enabled = initial;
                Widgets.MouseDown = down;
                Widgets.MouseUp = !down;
                Widgets.Armed = !down;
                Widgets.Calls = Widgets.Toggles = 0;
                Text.Anchor = TextAnchor.UpperLeft;
                Better_Work_Tab.UI.Chrome.WorkTabChrome.Exercise(rect, ref enabled);
                Require(Widgets.Calls == 0, "Reserved input must not reach the global-input widget");
                Require(enabled == initial && Widgets.Toggles == 0, "Reserved input must preserve manual mode");
                Require(Widgets.Armed == !down, "Reserved input must not arm or advance the widget");
                Require(Text.Anchor == TextAnchor.UpperLeft, "Reserved input must preserve text state");
                Require(Event.current.type == (consumed ? EventType.Used : phase), "Do not rewrite the routed event");
                blockedCases++;
            }
        }

        foreach (bool initial in new[] { false, true })
        {
            bool enabled = initial;
            Widgets.Armed = false;
            Widgets.Calls = Widgets.Toggles = 0;
            foreach (EventType phase in new[] { EventType.MouseDown, EventType.MouseUp })
            {
                Event.current = new Event { type = phase };
                Widgets.MouseDown = phase == EventType.MouseDown;
                Widgets.MouseUp = phase == EventType.MouseUp;
                Text.Anchor = TextAnchor.UpperLeft;
                Better_Work_Tab.UI.Chrome.WorkTabChrome.Exercise(rect, ref enabled);
                Require(Widgets.LastRect.Equals(rect), "Normal input must keep the same hit rectangle");
                Require(Widgets.LastSound && !Widgets.LastDraggable, "Normal input must keep widget options");
                Require(Widgets.LastAnchor == TextAnchor.MiddleLeft && Text.Anchor == TextAnchor.UpperLeft,
                    "Normal input must keep and restore text alignment");
                Require(Event.current.type == phase, "Normal input must preserve event handling");
                Require(enabled == (phase == EventType.MouseDown ? initial : !initial),
                    "Normal mouse sequence must retain toggle timing");
            }
            Require(Widgets.Calls == 2 && Widgets.Toggles == 1, "Normal click must toggle exactly once");
        }
        Console.WriteLine("PASS manual-priorities-input-ownership blocked=" + blockedCases + " normal-clicks=2");
    }
    private static void Require(bool passed, string message)
    { if (!passed) throw new Exception(message); }
}
'@
Add-Type -TypeDefinition $support.Replace('PRODUCTION_METHOD', $method.Value) -Language CSharp
[ManualPrioritiesInputOwnershipContract]::Run()
