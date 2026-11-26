using System.Reflection;
using HarmonyLib;
using Spine.UI.SettingsFramework;
using UnityEngine;
using Verse;

namespace Better_Work_Tab.UI.Settings
{
    /// <summary>
    /// One geometry rule for settings headings: hierarchy indentation is owned
    /// by SettingsListDrawer's content rect; a widget must not add another
    /// hidden left inset. Normal setting widgets already follow this rule.
    /// </summary>
    internal static class BWTSettingsLabelGeometry
    {
        internal static Rect GetAlignedLabelRect(Rect labelBounds, Rect rowRect)
        {
            return new Rect(
                labelBounds.x,
                rowRect.y,
                Mathf.Max(0f, labelBounds.width),
                rowRect.height);
        }

        /// <summary>
        /// Subsection heading with no hidden inset. Replaces Spine's subheader
        /// body and draws BWT's own nested heading toggles, so every BWT
        /// subsection shares one geometry.
        /// </summary>
        internal static void DrawAlignedSubheader(Rect rect, string label, Color? color)
        {
            GameFont oldFont = Text.Font;
            TextAnchor oldAnchor = Text.Anchor;
            Color oldColor = GUI.color;
            Color accent = new Color(0.72f, 0.72f, 0.72f);
            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.MiddleLeft;
            GUI.color = Color.Lerp(
                new Color(0.78f, 0.77f, 0.74f),
                accent,
                0.72f);
            Rect labelRect = GetAlignedLabelRect(rect, rect);
            Widgets.Label(labelRect, label ?? string.Empty);
            Widgets.DrawBoxSolid(
                new Rect(labelRect.x, rect.yMax - 3f, labelRect.width, 1f),
                new Color(accent.r, accent.g, accent.b, 0.58f));
            Text.Font = oldFont;
            Text.Anchor = oldAnchor;
            GUI.color = oldColor;
        }
    }

    [HarmonyPatch]
    internal static class Patch_SettingsSectionHeader_Aligned
    {
        private static MethodBase TargetMethod()
        {
            return AccessTools.Method(
                typeof(SettingWidgets),
                "DrawSectionHeader",
                new[] { typeof(Rect), typeof(Rect), typeof(string), typeof(Color?), typeof(bool), typeof(bool) })
                ?? AccessTools.Method(
                typeof(SettingWidgets),
                "DrawSectionHeader",
                new[] { typeof(Rect), typeof(Rect), typeof(string), typeof(Color?), typeof(bool) })
                ?? AccessTools.Method(
                typeof(SettingWidgets),
                "DrawSectionHeader",
                new[] { typeof(Rect), typeof(Rect), typeof(string), typeof(Color?) });
        }

        [HarmonyPrefix]
        private static void Prefix(ref Rect labelBounds)
        {
            // The Spine signatures inset the label by 10px. Cancel that inset
            // while leaving the original method in charge of heading style.
            labelBounds.x -= 10f;
            labelBounds.width += 10f;
        }
    }

    [HarmonyPatch]
    internal static class Patch_SettingsSubheader_Aligned
    {
        private static MethodBase TargetMethod()
        {
            return AccessTools.Method(
                typeof(SettingWidgets),
                "DrawSubheader",
                new[] { typeof(Rect), typeof(string), typeof(Color?) });
        }

        [HarmonyPrefix]
        private static bool Prefix(Rect rect, string label, Color? color)
        {
            BWTSettingsLabelGeometry.DrawAlignedSubheader(rect, label, color);
            return false;
        }
    }
}
