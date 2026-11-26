using Better_Work_Tab.UI;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace Better_Work_Tab.Features.Tutorial
{
    internal enum BWTTutorialStripMode
    {
        Hidden,
        Browse,
        Lesson,
        Complete,
        Paused
    }

    internal readonly struct BWTTutorialStripContent
    {
        internal BWTTutorialStripContent(
            BWTTutorialStripMode mode,
            string instruction,
            int completedCount,
            int totalCount,
            int disabledFeatureCount = 0,
            string keycap = null)
        {
            Mode = mode;
            Instruction = instruction ?? string.Empty;
            CompletedCount = completedCount;
            TotalCount = totalCount;
            DisabledFeatureCount = disabledFeatureCount;
            Keycap = keycap;
        }

        internal BWTTutorialStripMode Mode { get; }
        internal string Instruction { get; }
        internal string Keycap { get; }
        internal int CompletedCount { get; }
        internal int TotalCount { get; }

        /// <summary>
        /// Features the player has switched off that the tour could otherwise
        /// have taught. Non-zero puts the discovery button on the band.
        /// </summary>
        internal int DisabledFeatureCount { get; }
        internal bool HasProgress => TotalCount > 0;
        internal bool OffersDiscovery => DisabledFeatureCount > 0;
    }

    internal readonly struct BWTTutorialStripLayout
    {
        internal BWTTutorialStripLayout(
            Rect stripRect,
            Rect progressRect,
            Rect instructionRect,
            Rect skipRect,
            Rect exitRect,
            Rect discoverRect = default(Rect),
            Rect keycapRect = default(Rect))
        {
            StripRect = stripRect;
            ProgressRect = progressRect;
            InstructionRect = instructionRect;
            SkipRect = skipRect;
            ExitRect = exitRect;
            DiscoverRect = discoverRect;
            KeycapRect = keycapRect;
        }

        internal Rect StripRect { get; }
        internal Rect ProgressRect { get; }
        internal Rect InstructionRect { get; }
        internal Rect SkipRect { get; }
        internal Rect ExitRect { get; }
        internal Rect DiscoverRect { get; }
        internal Rect KeycapRect { get; }
        internal bool IsValid => StripRect.width > 1f && StripRect.height > 1f;
    }

    internal static class BWTTutorialStrip
    {
        internal const float RowHeight = 40f;
        private const float Padding = 12f;
        private const float ButtonGap = 6f;
        private const float ButtonHeight = 22f;
        private const float ProgressWidth = 44f;
        private const float MinimumInstructionWidth = 120f;

        // Matched to SubWorkDrilldownBarRenderer's global row so the Work tab's
        // two pinned bands are visibly the same material.
        private static readonly Color SubWorkBandFill = new Color(0.08f, 0.1f, 0.11f, 0.72f);

        // Enough tutor colour to identify the band as the tutorial's, far too
        // little to make it a tan slab again.
        private static readonly Color TutorTint = new Color(
            BWTUiPalette.TutorFill.r,
            BWTUiPalette.TutorFill.g,
            BWTUiPalette.TutorFill.b,
            0.28f);

        internal static BWTTutorialStripLayout BuildLayout(
            Rect strip,
            BWTTutorialStripContent content)
        {
            if (strip.width <= 1f || strip.height < RowHeight ||
                content.Mode == BWTTutorialStripMode.Hidden)
            {
                return default(BWTTutorialStripLayout);
            }

            Rect inner = new Rect(strip.x + Padding, strip.y + 4f, strip.width - Padding * 2f, strip.height - 8f);
            if (inner.width <= 1f)
            {
                return new BWTTutorialStripLayout(strip, Rect.zero, inner, Rect.zero, Rect.zero);
            }

            float buttonTop = inner.y + (inner.height - ButtonHeight) * 0.5f;
            Rect exit = Rect.zero;
            Rect skip = Rect.zero;
            float rightEdge = inner.xMax;

            if (content.Mode != BWTTutorialStripMode.Complete)
            {
                float exitWidth = MeasureButtonWidth(ExitLabel(content.Mode));
                exit = new Rect(rightEdge - exitWidth, buttonTop, exitWidth, ButtonHeight);
                rightEdge = exit.xMin - ButtonGap;
            }

            if (content.Mode == BWTTutorialStripMode.Lesson || content.Mode == BWTTutorialStripMode.Complete)
            {
                float skipWidth = MeasureButtonWidth(SkipLabel(content.Mode));
                skip = new Rect(rightEdge - skipWidth, buttonTop, skipWidth, ButtonHeight);
                rightEdge = skip.xMin - ButtonGap;
            }

            // Only while browsing. During a lesson the player is being asked to
            // do one thing, and a second call to action next to it competes
            // with the instruction the band exists to carry.
            Rect discover = Rect.zero;
            if (content.Mode == BWTTutorialStripMode.Lesson ||
                (content.OffersDiscovery && content.Mode == BWTTutorialStripMode.Browse))
            {
                float discoverWidth = MeasureButtonWidth(DiscoverLabel(content));
                discover = new Rect(rightEdge - discoverWidth, buttonTop, discoverWidth, ButtonHeight);
                rightEdge = discover.xMin - ButtonGap;
            }

            Rect progress = Rect.zero;
            float instructionLeft = inner.x;
            if (content.HasProgress && inner.width > ProgressWidth + MinimumInstructionWidth)
            {
                progress = new Rect(inner.x, inner.y, ProgressWidth, inner.height);
                instructionLeft = progress.xMax + Padding;
            }

            Rect keycap = Rect.zero;
            if (!string.IsNullOrEmpty(content.Keycap))
            {
                float keycapWidth = MeasureButtonWidth(content.Keycap);
                keycap = new Rect(instructionLeft, buttonTop, keycapWidth, ButtonHeight);
                instructionLeft = keycap.xMax + 8f;
            }

            Rect instruction = new Rect(
                instructionLeft,
                inner.y,
                Mathf.Max(1f, rightEdge - instructionLeft),
                inner.height);

            // A cramped tab loses the buttons before it loses the instruction; the
            // strip is worthless without its text, and Escape still leaves.
            if (instruction.width < MinimumInstructionWidth)
            {
                skip = Rect.zero;
                exit = Rect.zero;
                discover = Rect.zero;
                instruction = new Rect(
                    instructionLeft,
                    inner.y,
                    Mathf.Max(1f, inner.xMax - instructionLeft),
                    inner.height);
            }

            return new BWTTutorialStripLayout(strip, progress, instruction, skip, exit, discover, keycap);
        }

        internal static void Draw(BWTTutorialStripLayout layout, BWTTutorialStripContent content)
        {
            if (!layout.IsValid)
            {
                return;
            }

            Color oldColor = GUI.color;
            TextAnchor oldAnchor = Text.Anchor;
            GameFont oldFont = Text.Font;
            bool oldWordWrap = Text.WordWrap;
            Text.WordWrap = false;
            Text.Font = GameFont.Small;

            bool complete = content.Mode == BWTTutorialStripMode.Complete;
            bool paused = content.Mode == BWTTutorialStripMode.Paused;
            DrawBandSurface(layout.StripRect, paused);
            if (layout.KeycapRect.width > 1f)
            {
                Widgets.DrawBoxSolid(layout.KeycapRect, new Color(0.07f, 0.08f, 0.09f));
                GUI.color = BWTUiPalette.TutorAccent;
                Widgets.DrawBox(layout.KeycapRect, 1);
                Text.Anchor = TextAnchor.MiddleCenter;
                Widgets.Label(layout.KeycapRect, content.Keycap);
            }

            if (layout.ProgressRect.width > 1f)
            {
                DrawProgress(layout.ProgressRect, content);
            }

            Text.Anchor = TextAnchor.MiddleLeft;
            GUI.color = paused ? new Color(0.74f, 0.74f, 0.74f) : Color.white;
            string instruction = complete
                ? "✓  " + content.Instruction
                : content.Instruction;
            Text.WordWrap = true;
            float instructionHeight = Text.CalcHeight(instruction, layout.InstructionRect.width);
            if (instructionHeight > layout.InstructionRect.height)
            {
                GUI.BeginGroup(layout.InstructionRect);
                Text.Anchor = TextAnchor.UpperLeft;
                Widgets.Label(new Rect(0f, 0f, layout.InstructionRect.width, instructionHeight), instruction);
                GUI.EndGroup();
            }
            else
            {
                Widgets.Label(layout.InstructionRect, instruction);
            }
            Text.WordWrap = false;
            if (instructionHeight > layout.InstructionRect.height)
            {
                TooltipHandler.TipRegion(layout.InstructionRect, instruction);
            }
            GUI.color = oldColor;

            // Flat buttons bordered in the tutor accent. RimWorld's ButtonText
            // atlas is a dark grey slab that fights the tan band behind it.
            if (layout.SkipRect.width > 1f)
            {
                DrawStripButton(layout.SkipRect, SkipLabel(content.Mode));
            }

            if (layout.ExitRect.width > 1f)
            {
                DrawStripButton(layout.ExitRect, ExitLabel(content.Mode));
            }

            if (layout.DiscoverRect.width > 1f)
            {
                DrawStripButton(layout.DiscoverRect, DiscoverLabel(content));

                // Naming every switched-off feature means walking the catalog
                // and translating each label, so it is built only for the frames
                // where somebody is actually pointing at the button.
                if (content.Mode == BWTTutorialStripMode.Browse &&
                    layout.DiscoverRect.Contains(Event.current?.mousePosition ?? new Vector2(-1f, -1f)))
                {
                    TooltipHandler.TipRegion(
                        layout.DiscoverRect,
                        BWTTutorialFeatureDiscovery.DescribeDisabled(
                            BetterWorkTabMod.Settings?.selectedTutorialCourse ?? BWTTutorialCourse.Full));
                }
            }

            GUI.color = oldColor;
            Text.Anchor = oldAnchor;
            Text.Font = oldFont;
            Text.WordWrap = oldWordWrap;
        }

        private static void DrawBandSurface(Rect rect, bool paused)
        {
            Color oldColor = GUI.color;
            Widgets.DrawBoxSolid(rect, SubWorkBandFill);
            if (!paused)
            {
                Widgets.DrawBoxSolid(rect, TutorTint);
            }

            GUI.color = paused ? new Color(1f, 1f, 1f, 0.20f) : BWTUiPalette.TutorAccent;
            Widgets.DrawLineHorizontal(rect.xMin, rect.yMax - 1f, rect.width);
            GUI.color = oldColor;
        }

        private static void DrawProgress(Rect rect, BWTTutorialStripContent content)
        {
            Color oldColor = GUI.color;
            TextAnchor oldAnchor = Text.Anchor;

            Text.Anchor = TextAnchor.MiddleLeft;
            GUI.color = new Color(1f, 1f, 1f, 0.6f);
            Widgets.Label(rect, content.CompletedCount + " / " + content.TotalCount);

            GUI.color = oldColor;
            Text.Anchor = oldAnchor;
        }

        private static void DrawStripButton(Rect rect, string label)
        {
            bool hovered = rect.Contains(Event.current?.mousePosition ?? new Vector2(-1f, -1f));
            Color oldColor = GUI.color;
            TextAnchor oldAnchor = Text.Anchor;
            GameFont oldFont = Text.Font;

            Widgets.DrawBoxSolid(rect, hovered
                ? new Color(1f, 1f, 1f, 0.18f)
                : new Color(0f, 0f, 0f, 0.12f));
            GUI.color = hovered ? Color.white : BWTUiPalette.TutorAccent;
            Widgets.DrawBox(rect, 1);
            Text.Anchor = TextAnchor.MiddleCenter;
            Text.Font = GameFont.Small;
            GUI.color = hovered ? Color.white : new Color(1f, 1f, 1f, 0.9f);
            Widgets.Label(rect, label);
            MouseoverSounds.DoRegion(rect);

            GUI.color = oldColor;
            Text.Anchor = oldAnchor;
            Text.Font = oldFont;
        }

        private static string ExitLabel(BWTTutorialStripMode mode)
        {
            if (mode == BWTTutorialStripMode.Paused)
            {
                return T("BWT_Tutorial_Resume");
            }

            return mode == BWTTutorialStripMode.Lesson
                ? T("BWT_Tutorial_BackToMap")
                : T("BWT_Tutorial_SkipForNow");
        }

        /// <summary>
        /// The strip is the tutorial's only chrome now, so it carries whichever
        /// left-hand action the current mode needs.
        /// </summary>
        private static string SkipLabel(BWTTutorialStripMode mode)
        {
            switch (mode)
            {
                case BWTTutorialStripMode.Complete:
                    return T("BWT_Tutorial_Outcome_Continue");
                default:
                    return T("BWT_Tutorial_SkipLesson");
            }
        }

        /// <summary>
        /// Names the count, because the number is the reason to press it. "More
        /// features" reads as marketing; "3 features are off" reads as a fact
        /// about this install.
        /// </summary>
        private static string DiscoverLabel(BWTTutorialStripContent content)
        {
            return content.Mode == BWTTutorialStripMode.Lesson
                ? T("BWT_Tutorial_Pause")
                : "BWT_Tutorial_Discover_Button".Translate(content.DisabledFeatureCount);
        }

        private static float MeasureButtonWidth(string label)
        {
            GameFont oldFont = Text.Font;
            Text.Font = GameFont.Small;
            float width = Text.CalcSize(label ?? string.Empty).x;
            Text.Font = oldFont;
            return Mathf.Clamp(width + 18f, 60f, 170f);
        }

        private static string T(string key)
        {
            return key.CanTranslate() ? key.Translate().ToString() : key;
        }
    }
}
