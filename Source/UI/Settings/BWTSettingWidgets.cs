using UnityEngine;
using Verse;

namespace Better_Work_Tab.UI.Settings
{
    /// <summary>
    /// BWT-owned settings widgets that are not part of the shared Spine API.
    /// </summary>
    internal static class BWTSettingWidgets
    {
        private static readonly Color SettingLabelColor = new Color(0.78f, 0.77f, 0.74f);
        private static readonly Color DefaultSectionAccent = new Color(0.9f, 0.85f, 0.7f);

        /// <summary>
        /// Heading toggle for rows BWT draws itself, matching the settings
        /// page hierarchy. Uses only local drawing and public RimWorld widgets,
        /// so it works with embedded and external Spine alike.
        /// </summary>
        internal static bool DrawHeadingToggle(
            Rect rect,
            string label,
            ref bool value,
            Color? headerColor,
            string tooltip,
            bool disabled,
            bool nested)
        {
            bool original = value;
            const float checkboxSize = 24f;
            Rect checkboxRect = new Rect(
                rect.xMax - checkboxSize,
                rect.y + ((rect.height - checkboxSize) / 2f),
                checkboxSize,
                checkboxSize);
            Rect labelRect = new Rect(
                rect.x,
                rect.y,
                Mathf.Max(0f, checkboxRect.x - rect.x - 8f),
                rect.height);

            Color oldColor = GUI.color;
            if (disabled)
            {
                GUI.color = Color.gray;
            }

            if (nested)
            {
                BWTSettingsLabelGeometry.DrawAlignedSubheader(labelRect, label, headerColor);
            }
            else
            {
                DrawLightSectionHeading(labelRect, rect, label, headerColor);
            }

            GUI.color = oldColor;
            Widgets.Checkbox(checkboxRect.x, checkboxRect.y, ref value, checkboxSize, disabled);
            if (!disabled && Widgets.ButtonInvisible(labelRect))
            {
                value = !value;
            }

            if (!string.IsNullOrEmpty(tooltip))
            {
                TooltipHandler.TipRegion(rect, tooltip);
            }

            return original != value;
        }

        // Matches the opted-in top-level heading: medium text, half-blended
        // accent, and a one-pixel rule.
        private static void DrawLightSectionHeading(Rect labelBounds, Rect row, string label, Color? color)
        {
            GameFont oldFont = Text.Font;
            TextAnchor oldAnchor = Text.Anchor;
            Color oldColor = GUI.color;
            Color accent = color ?? DefaultSectionAccent;
            Text.Font = GameFont.Medium;
            Text.Anchor = TextAnchor.MiddleLeft;
            GUI.color = Color.Lerp(SettingLabelColor, accent, 0.5f);
            Rect labelRect = BWTSettingsLabelGeometry.GetAlignedLabelRect(labelBounds, row);
            Widgets.Label(labelRect, label ?? string.Empty);
            Widgets.DrawBoxSolid(
                new Rect(labelRect.x, row.yMax - 4f, labelRect.width, 1f),
                new Color(accent.r, accent.g, accent.b, 0.35f));
            Text.Font = oldFont;
            Text.Anchor = oldAnchor;
            GUI.color = oldColor;
        }

        internal static bool DrawReadOnlyValue(
            Rect rect,
            string label,
            string value,
            string tooltip,
            bool disabled)
        {
            Color previousColor = GUI.color;
            TextAnchor previousAnchor = Text.Anchor;
            if (disabled)
            {
                GUI.color = Color.gray;
            }

            Rect labelRect = rect.LeftPart(0.48f);
            Rect valueRect = rect.RightPart(0.5f);
            Widgets.Label(labelRect, label);
            Text.Anchor = TextAnchor.MiddleRight;
            Widgets.Label(valueRect, value ?? string.Empty);
            Text.Anchor = previousAnchor;
            GUI.color = previousColor;
            if (!string.IsNullOrEmpty(tooltip))
            {
                TooltipHandler.TipRegion(rect, tooltip);
            }

            return false;
        }
    }
}
