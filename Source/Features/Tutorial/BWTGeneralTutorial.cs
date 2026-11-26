using System;
using System.Globalization;
using System.Text;
using System.Collections.Generic;
using System.Linq;
using Better_Work_Tab.Features.Migration;
using Better_Work_Tab.Features.RaisedPriorityMaximum;
using Better_Work_Tab.Features.TimePriority;
using Better_Work_Tab.Features.WorkGiverReassignments;
using Better_Work_Tab.DragDrop;
using Better_Work_Tab.PawnOrganizer.API;
using Better_Work_Tab.PawnOrganizer;
using Better_Work_Tab.Patches;
using Better_Work_Tab.ModSupport.Mods.FluffyWorkTab;
using Better_Work_Tab.UI;
using Better_Work_Tab.UI.Settings;
using Better_Work_Tab.UI.Headers.Angled;
using Better_Work_Tab.UI.RuleBuilder;
using Better_Work_Tab.UI.WorkGrid.Projection;
using RimWorld;
using Spine.UI.Tutorial;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace Better_Work_Tab.Features.Tutorial
{
    /// <summary>
    /// The tutorial's own surfaces, declared bottom to top.
    ///
    /// IMGUI has no z-order: what is "on top" is whatever painted last, and
    /// nothing checks that input is resolved in the opposite order. Declaring the
    /// stack once and deriving both walks from it is what keeps the two from
    /// drifting. They did drift: the band paints first and the list paints over
    /// it, but input asked the band first, so every list row crossing the band's
    /// lane was swallowed and its lesson silently never opened.
    ///
    /// Band is painted with the Work tab's other pinned bands, after the
    /// header pass. Anchors and Popup are painted afterwards by
    /// <see cref="BWTGeneralTutorial.TickAndDraw"/>, in that order.
    /// </summary>
    internal enum BWTTutorialSurface
    {
        Band,
        Anchors,
        Popup
    }

    /// <summary>
    /// The single Work-tab tutorial owner. Selection, progress, and action
    /// verification live here; work, schedule, and settings systems remain the
    /// authoritative owners of the actions being taught.
    /// </summary>
    internal static class BWTGeneralTutorial
    {
        /// <summary>
        /// Bottom-to-top paint order, taken straight from the enum declaration so
        /// there is no second ordering to keep in step. Hit testing walks it
        /// backwards, which is the only place the inverse relationship is stated.
        /// </summary>
        private static readonly BWTTutorialSurface[] PaintOrder =
            (BWTTutorialSurface[])Enum.GetValues(typeof(BWTTutorialSurface));

        internal const int CurrentFlowVersion = 5;
        internal const string PrioritySkillLesson = BWTTutorialLessonCatalog.PrioritySkill;
        internal const string PriorityScheduleLesson = BWTTutorialLessonCatalog.PrioritySchedule;
        internal const string PriorityRangeLesson = BWTTutorialLessonCatalog.PriorityRange;
        internal const string PawnMenuLesson = BWTTutorialLessonCatalog.PawnMenu;
        internal const string PawnDividerLesson = BWTTutorialLessonCatalog.PawnDivider;
        internal const string PawnAppearanceLesson = BWTTutorialLessonCatalog.PawnAppearance;
        internal const string HeaderReorderLesson = BWTTutorialLessonCatalog.HeaderReorder;
        internal const string HeaderGroupLesson = BWTTutorialLessonCatalog.HeaderGroup;
        internal const string HeaderSubWorkLesson = BWTTutorialLessonCatalog.HeaderSubWork;
        internal const string RuleBuilder2Lesson = BWTTutorialLessonCatalog.RuleBuilder2;
        internal const string FluffyCoexistenceLesson = BWTTutorialLessonCatalog.FluffyCoexistence;

        private static readonly BWTTutorialSelector Selector = new BWTTutorialSelector();
        private static readonly TutorialTextViewport WelcomeBody = new TutorialTextViewport();
        private static BWTTutorialAnchor lessonAnchor;
        private static int initialScheduleEditRevision;
        private static int initialDividerCount;
        private static int initialHeaderSignature;
        private static int initialHeaderSelectionCount;
        private static bool initialHeaderSelected;
        private static string initialPawnTitle;
        private static bool initialPawnHadColor;
        private static Color initialPawnColor;
        private static float skillVisibleStartedAt = -1f;
        private static bool scheduleOpened;
        private static bool scheduleEdited;
        private static bool initialSubWorkActive;
        private static int? priorityRangeBeforeSettingsInput;
        private static string observedLessonId = string.Empty;
        private static bool lessonAnchorIsLive;
        private static bool ownsCurrentPointer;
        private const float WorkTabVerticalChrome = 6f;
        private const int CompletionOutcomePhase = 1000;
        private const int FluffyChangedOutcomePhase = 1001;

        // The appearance lesson's colour branch. Phases 2 and 3 belong to the
        // title dialog, so the colour picker gets its own step rather than
        // borrowing steps that describe a text field.
        private const int PawnAppearanceColorPhase = 4;

        // How long the band refuses clicks after it reappears.
        //
        // The settings window switches the tutorial off while it is open, so
        // closing it hands the band back instantly -- underneath a cursor that
        // is still finishing the click it aimed at the dialog's own Close
        // button. Whatever the band happens to put at that spot then catches a
        // click nobody meant for it. Long enough to outlast a click, short
        // enough that a deliberate second one still lands.
        private const float BandInputSettleSeconds = 0.3f;

        private static float bandActiveSince = -1f;
        private static bool bandWasActive;
        private static bool tourWasDisplayed;
        private static BetterWorkTabSettings pausedSettings;
        private static Rect dockedStrip;
        private static Vector2 workTabContentOrigin;

        internal static bool OwnsCurrentPointer => ownsCurrentPointer;

        /// <summary>
        /// Puts the tutorial back to what a player sees the first time they open
        /// the Work tab.
        ///
        /// Restoring defaults turns the tutorial back on, and turning it on
        /// without clearing where it had got to resumed it mid-course — landing
        /// on whichever lesson was open, still counting the lessons already
        /// finished. "Restore defaults" has to mean the tutorial starts at the
        /// beginning, not that it is switched on wherever it was left.
        ///
        /// Progress is state, so it is cleared. Presentation and feature settings
        /// are not part of the tutorial's progress state.
        /// </summary>
        internal static void ResetToFirstRun(BetterWorkTabSettings settings)
        {
            if (settings == null)
            {
                return;
            }

            pausedSettings = null;
            settings.tutorialWelcomeCompleted = false;
            settings.activeTutorialLessonId = string.Empty;
            settings.tutorialLessonPhase = 0;
            settings.selectedTutorialCourse = BWTTutorialCourse.None;
            settings.completedTutorialLessonIds?.Clear();
            settings.skippedTutorialLessonIds?.Clear();
            settings.tutorialDiscoveryOfferAcknowledged = false;

            // Prior use is cleared too, but it is evidence rather than progress:
            // the next scan finds it again within seconds if the colony still
            // shows it. Resetting it matters for the player who asked to start
            // over having since undone what they had done.
            BWTTutorialPriorUse.Clear(settings);

            // Stamped current rather than zeroed: a fresh start is not an
            // upgrade, and leaving it behind would send this player down the
            // migration path built for someone arriving from an older flow.
            settings.tutorialFlowVersion = CurrentFlowVersion;

            lessonAnchor = default(BWTTutorialAnchor);
            lessonAnchorIsLive = false;
            WelcomeBody.Reset();
        }

        internal static bool IsActive
        {
            get
            {
                BetterWorkTabSettings settings = BetterWorkTabMod.Settings;
                return settings != null && MayShowTutorial &&
                       TutorialOwnershipPolicy.MainOwnsWorkTab(settings.showGeneralTutorial, legacyBetaFlag: false);
            }
        }

        private static bool MayShowTutorial =>
            !WorkTabEffectiveStateRuntime.IsPreviewActive &&
            TutorialVisibilityPolicy.AllowsWorkTabTutorial(Find.WindowStack?.IsOpen<Dialog_ModSettings>() == true) &&
            Find.WindowStack?.IsOpen<Window_BWTFluffyTutorial>() != true &&
            FluffyWorkTabPromptPolicy.AllowsTutorial(
                FluffyWorkTabMigrationPrompt.BlocksTutorialPresentation ||
                BWT20UpgradePrompt.BlocksTutorialPresentation);

        private static TutorialPresentation Presentation
        {
            get
            {
                BetterWorkTabSettings settings = BetterWorkTabMod.Settings;
                return TutorialPresentationPolicy.Resolve(
                    settings?.showGeneralTutorial ?? false,
                    settings?.tutorialWelcomeCompleted ?? false,
                    settings?.activeTutorialLessonId);
            }
        }

        internal static bool TryHandleInput(Rect inRect, IWorkTabLayoutController layout, Event evt)
        {
            if (!IsActive || evt == null)
            {
                return false;
            }

            BetterWorkTabSettings settings = BetterWorkTabMod.Settings;
            EnsureState(settings);
            TutorialPresentation presentation = Presentation;
            if (presentation == TutorialPresentation.Welcome)
            {
                return false;
            }

            // Clicks go through the one ordered walk shared with the harness, so
            // there is a single statement of which surface outranks which.
            if (evt.type == EventType.MouseDown && evt.button == 0)
            {
                if (!TryHandlePrimaryClick(inRect, layout, evt.mousePosition))
                {
                    return false;
                }

                evt.Use();
                return true;
            }

            if (presentation == TutorialPresentation.Selector &&
                Selector.TryHandlePinnedAnchorMouseUp(evt))
            {
                return true;
            }

            // Everything else the tutorial claims is the list holding the pointer
            // during its hover grace, so the grid underneath stops drawing
            // highlights and tooltips through it.
            if (presentation == TutorialPresentation.Selector &&
                BWTTutorialSelector.IsPointerEvent(evt.type) &&
                Selector.ContainsPointer(
                    GetWorkTabAttachmentBounds(inRect, Vector2.zero),
                    BWTTutorialGeometry.BuildInitialAnchors(inRect, layout),
                    BuildHubDefinitions(),
                    evt.mousePosition))
            {
                evt.Use();
                return true;
            }

            return false;
        }


        /// <summary>
        /// Reports what the tutorial is showing and where, in Work-tab local
        /// coordinates, so a harness can drive it by name and assert geometry
        /// without reading pixels.
        /// </summary>
        internal static void DescribeState(
            Rect inRect,
            IWorkTabLayoutController layout,
            StringBuilder report)
        {
            if (report == null)
            {
                return;
            }

            BetterWorkTabSettings settings = BetterWorkTabMod.Settings;
            report.AppendLine("active=" + IsActive);
            if (settings == null || (!IsActive && !ReferenceEquals(pausedSettings, settings)))
            {
                return;
            }

            EnsureState(settings);
            TutorialPresentation presentation = Presentation;
            report.AppendLine("presentation=" + presentation);
            report.AppendLine("lesson=" + (settings.activeTutorialLessonId ?? string.Empty));
            report.AppendLine("lessonPhase=" + settings.tutorialLessonPhase);
            report.AppendLine("course=" + settings.selectedTutorialCourse);
            report.AppendLine("completed=" + string.Join(",", settings.completedTutorialLessonIds.ToArray()));
            report.AppendLine("alreadyUsed=" + string.Join(
                ",",
                (settings.tutorialLessonIdsAlreadyUsed ?? new List<string>()).ToArray()));
            report.AppendLine("detectedNow=" + string.Join(
                ",",
                BWTTutorialPriorUse.Detect().ToArray()));
            report.AppendLine("disabledFeatures=" + string.Join(
                ",",
                BWTTutorialFeatureDiscovery.FindDisabled(settings.selectedTutorialCourse)
                    .Select(lesson => lesson.Id).ToArray()));
            report.AppendLine("discoveryOffer=" + BWTTutorialFeatureDiscovery.CountOffer(settings));

            BWTTutorialStripContent content = BuildStripContent(settings, presentation);
            report.AppendLine("bandMode=" + content.Mode);
            report.AppendLine("bandProgress=" + content.CompletedCount + "/" + content.TotalCount);
            report.AppendLine("bandInstruction=" + content.Instruction);
            BWTTutorialStripLayout stripLayout = BWTTutorialStrip.BuildLayout(OffsetRect(dockedStrip, -workTabContentOrigin), content);
            report.AppendLine("bandValid=" + stripLayout.IsValid);
            report.AppendLine("bandRect=" + Describe(stripLayout.StripRect));
            report.AppendLine("bandSkipRect=" + Describe(stripLayout.SkipRect));
            report.AppendLine("bandExitRect=" + Describe(stripLayout.ExitRect));
            report.AppendLine("bandDiscoverRect=" + Describe(stripLayout.DiscoverRect));

            List<BWTTutorialAnchor> anchors = BWTTutorialGeometry.BuildInitialAnchors(inRect, layout);
            report.AppendLine("anchorCount=" + anchors.Count);
            for (int i = 0; i < anchors.Count; i++)
            {
                // Rect is only a bounding box. An angled header's outline is a
                // rotated quad whose box also spans the stem, so the box centre
                // can sit outside the shape Contains() actually tests. Report an
                // interior point too, or a harness aiming at the centre misses.
                Vector2 hit = ResolveAnchorHitPoint(anchors[i]);
                report.AppendLine("anchor." + i + "=" + anchors[i].Kind + " " + Describe(anchors[i].Rect) +
                    " hitx=" + hit.x.ToString("0.#", CultureInfo.InvariantCulture) +
                    " hity=" + hit.y.ToString("0.#", CultureInfo.InvariantCulture) +
                    " hitInside=" + anchors[i].Contains(hit));
            }

            if (Selector.TryDescribePopup(
                    GetWorkTabAttachmentBounds(inRect, Vector2.zero),
                    anchors,
                    BuildHubDefinitions(),
                    out BWTTutorialHubDefinition hub,
                    out Rect popupRect,
                    out IList<Rect> optionRects))
            {
                report.AppendLine("popupOpen=true");
                report.AppendLine("popupAnchor=" + Selector.PinnedAnchor);
                report.AppendLine("popupRect=" + Describe(popupRect));
                for (int i = 0; i < hub.Options.Count && i < optionRects.Count; i++)
                {
                    report.AppendLine(
                        "popupOption." + i + "=" + hub.Options[i].LessonId + " " + Describe(optionRects[i]));
                }
            }
            else
            {
                report.AppendLine("popupOpen=false");
            }
        }

        /// <summary>
        /// A point inside the anchor's clickable shape: the outline's centroid
        /// when it has one, otherwise the rect centre.
        /// </summary>
        private static Vector2 ResolveAnchorHitPoint(BWTTutorialAnchor anchor)
        {
            if (!anchor.HasCustomOutline)
            {
                return anchor.Rect.center;
            }

            Vector2 total = Vector2.zero;
            for (int i = 0; i < anchor.OutlinePoints.Count; i++)
            {
                total += anchor.OutlinePoints[i];
            }

            return total / anchor.OutlinePoints.Count;
        }

        private static string Describe(Rect rect)
        {
            return "x=" + rect.x.ToString("0.#", CultureInfo.InvariantCulture) +
                " y=" + rect.y.ToString("0.#", CultureInfo.InvariantCulture) +
                " w=" + rect.width.ToString("0.#", CultureInfo.InvariantCulture) +
                " h=" + rect.height.ToString("0.#", CultureInfo.InvariantCulture) +
                " cx=" + rect.center.x.ToString("0.#", CultureInfo.InvariantCulture) +
                " cy=" + rect.center.y.ToString("0.#", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Resolves a left click at a Work-tab local point through the same band,
        /// popup and anchor hit testing a real click takes, without going through
        /// an <see cref="Event"/>.
        ///
        /// Unity reports a synthesised mouse event's <c>type</c> as Ignore during
        /// a Repaint pass, so a harness cannot deliver anything the event-keyed
        /// path will accept. Driving the same resolution from a point keeps the
        /// geometry and the handlers under test and skips only Unity's dispatch.
        /// </summary>
        internal static bool TryHandlePrimaryClick(
            Rect inRect,
            IWorkTabLayoutController layout,
            Vector2 point)
        {
            if (!IsActive)
            {
                return dockedStrip.height > 0f && MayShowTutorial &&
                       ReferenceEquals(pausedSettings, BetterWorkTabMod.Settings) &&
                       TryHandleStripClick(OffsetRect(dockedStrip, -workTabContentOrigin), point);
            }

            BetterWorkTabSettings settings = BetterWorkTabMod.Settings;
            EnsureState(settings);
            TutorialPresentation presentation = Presentation;
            if (presentation == TutorialPresentation.Welcome)
            {
                return false;
            }

            int availableAnchorKinds = BWTTutorialLessonCatalog.GetAvailableAnchorKinds();
            List<BWTTutorialAnchor> anchors = BWTTutorialGeometry.BuildInitialAnchors(inRect, layout, availableAnchorKinds);

            // Backwards through the paint order: the surface drawn last gets
            // first refusal, so whatever the player can see on top is what their
            // click reaches.
            for (int i = PaintOrder.Length - 1; i >= 0; i--)
            {
                if (TryHandleSurfaceClick(PaintOrder[i], inRect, layout, anchors, availableAnchorKinds, presentation, point))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool TryHandleSurfaceClick(
            BWTTutorialSurface surface,
            Rect inRect,
            IWorkTabLayoutController layout,
            IList<BWTTutorialAnchor> anchors,
            int availableAnchorKinds,
            TutorialPresentation presentation,
            Vector2 point)
        {
            switch (surface)
            {
                case BWTTutorialSurface.Popup:
                    if (presentation != TutorialPresentation.Selector ||
                        !Selector.TryHandlePopupClick(
                            GetWorkTabAttachmentBounds(inRect, Vector2.zero),
                            anchors,
                            BuildHubDefinitions(),
                            point,
                            out BWTTutorialSelectorAction action))
                    {
                        return false;
                    }

                    if (action.HasLesson)
                    {
                        SelectLesson(action.LessonId, anchors, layout);
                    }

                    return true;

                case BWTTutorialSurface.Anchors:
                    // Anchors are only live while browsing; a lesson pins its own.
                    // A miss here also dismisses the open list, and reports it as
                    // unhandled so the click still reaches the grid beneath.
                    return presentation == TutorialPresentation.Selector &&
                           (BWTTutorialGeometry.TryResolveAnchorAt(inRect, layout, point, out BWTTutorialAnchor selected) &&
                            BWTTutorialLessonCatalog.HasAvailableAnchor(availableAnchorKinds, selected.Kind)
                               ? Selector.TrySelectAnchorAt(new[] { selected }, point)
                               : Selector.TrySelectAnchorAt(anchors, point));

                case BWTTutorialSurface.Band:
                    return TryHandleStripClick(OffsetRect(dockedStrip, -workTabContentOrigin), point);

                default:
                    return false;
            }
        }

        internal static void UpdatePointerOwnership(
            Rect inRect,
            IWorkTabLayoutController layout,
            Vector2 pointer)
        {
            ownsCurrentPointer = IsActive && OwnsPointer(inRect, layout, pointer);
        }

        private static bool OwnsPointer(Rect inRect, IWorkTabLayoutController layout, Vector2 pointer)
        {
            BetterWorkTabSettings settings = BetterWorkTabMod.Settings;
            if (settings == null)
            {
                return false;
            }

            EnsureState(settings);
            TutorialPresentation presentation = Presentation;
            bool overSurface;
            if (presentation == TutorialPresentation.Welcome)
            {
                overSurface = false;
            }
            else if (presentation == TutorialPresentation.Lesson)
            {
                overSurface = OffsetRect(dockedStrip, -workTabContentOrigin).Contains(pointer);
            }
            else
            {
                List<BWTTutorialAnchor> anchors = BWTTutorialGeometry.BuildInitialAnchors(inRect, layout);
                overSurface = OffsetRect(dockedStrip, -workTabContentOrigin).Contains(pointer) ||
                    Selector.ContainsPointer(
                        GetWorkTabAttachmentBounds(inRect, Vector2.zero),
                        anchors,
                        BuildHubDefinitions(),
                        pointer);
            }

            return TutorialPointerOwnershipPolicy.BlocksUnderlyingPointer(presentation, overSurface);
        }

        internal static bool TryHandleAcceptKey()
        {
            // Every current lesson requires a real Work-tab action and the map
            // has no implicit primary action. Consume Enter so RimWorld does not
            // close the tab, but never advance tutorial state from it.
            if (!IsActive)
            {
                return false;
            }

            BetterWorkTabSettings settings = BetterWorkTabMod.Settings;
            EnsureState(settings);
            if (Presentation == TutorialPresentation.Welcome)
            {
                StartCourse(settings, BWTTutorialCourse.Full);
            }

            Event.current?.Use();
            return true;
        }

        internal static void TickAndDraw(Rect inRect, IWorkTabLayoutController layout)
        {
            if (!IsActive)
            {
                return;
            }

            tourWasDisplayed = true;
            BetterWorkTabSettings settings = BetterWorkTabMod.Settings;
            EnsureState(settings);
            TutorialPresentation presentation = Presentation;
            if (presentation == TutorialPresentation.Welcome)
            {
                return;
            }

            List<BWTTutorialAnchor> anchors = BWTTutorialGeometry.BuildInitialAnchors(inRect, layout);
            if (presentation == TutorialPresentation.Selector)
            {
                DrawSelectorSurface(inRect, anchors, settings);
                return;
            }

            if (!string.Equals(observedLessonId, settings.activeTutorialLessonId, StringComparison.Ordinal))
            {
                InitializeLessonObservation(settings.activeTutorialLessonId, anchors, layout);
            }
            RefreshLessonAnchor(inRect, layout, anchors);
            if (!IsShowingCompletionOutcome(settings.activeTutorialLessonId))
            {
                ObserveActionState(layout);
            }
            if (!IsActive || string.IsNullOrEmpty(settings.activeTutorialLessonId))
            {
                return;
            }

            DrawLessonSurface(
                anchors,
                layout,
                settings.activeTutorialLessonId,
                settings.tutorialLessonPhase);
        }

        internal static void DrawDockedStrip(Rect workTabRect, float margin)
        {
            BetterWorkTabSettings settings = BetterWorkTabMod.Settings;
            bool active = IsActive;
            bool paused = settings != null && !settings.showGeneralTutorial &&
                          ReferenceEquals(pausedSettings, settings) && MayShowTutorial;
            dockedStrip = Rect.zero;
            if (!active && !paused)
            {
                ObserveBandActivation(false);
                return;
            }

            if (active)
            {
                EnsureState(settings);
            }

            BWTTutorialStripContent content = BuildStripContent(settings, Presentation);
            bool visible = content.Mode != BWTTutorialStripMode.Hidden;
            ObserveBandActivation(visible);
            if (!visible)
            {
                return;
            }

            dockedStrip = BWTTutorialDock.Above(workTabRect,
                new Vector2(Verse.UI.screenWidth, Verse.UI.screenHeight),
                workTabRect.width, BWTTutorialStrip.RowHeight);
            workTabContentOrigin = workTabRect.position + new Vector2(margin, margin);
            if (dockedStrip.height < BWTTutorialStrip.RowHeight)
            {
                dockedStrip = Rect.zero;
                return;
            }

            Rect local = new Rect(0f, 0f, dockedStrip.width, dockedStrip.height);
            Find.WindowStack.ImmediateWindow(17092132, dockedStrip, WindowLayer.Super, () =>
            {
                Event evt = Event.current;
                if (evt.type == EventType.MouseDown && evt.button == 0 &&
                    TryHandleStripClick(local, evt.mousePosition))
                {
                    evt.Use();
                }

                BWTTutorialStrip.Draw(BWTTutorialStrip.BuildLayout(local, content), content);
            }, doBackground: false, absorbInputAroundWindow: false, shadowAlpha: 0.25f);
        }

        private static BWTTutorialStripContent BuildStripContent(
            BetterWorkTabSettings settings,
            TutorialPresentation presentation)
        {
            if (settings == null)
            {
                return default(BWTTutorialStripContent);
            }

            if (!settings.showGeneralTutorial && ReferenceEquals(pausedSettings, settings))
            {
                return new BWTTutorialStripContent(BWTTutorialStripMode.Paused,
                    T("BWT_Tutorial_Paused"), 0, 0);
            }

            if (!settings.showGeneralTutorial ||
                (presentation != TutorialPresentation.Lesson && presentation != TutorialPresentation.Selector))
            {
                return default(BWTTutorialStripContent);
            }

            CountCourseProgress(settings, out int completed, out int total);
            if (presentation == TutorialPresentation.Lesson)
            {
                string lessonId = settings.activeTutorialLessonId;
                bool complete = IsShowingCompletionOutcome(lessonId);
                return new BWTTutorialStripContent(
                    complete ? BWTTutorialStripMode.Complete : BWTTutorialStripMode.Lesson,
                    GetLessonBody(lessonId, settings.tutorialLessonPhase),
                    completed,
                    total,
                    keycap: lessonId == PrioritySkillLesson && settings.tutorialLessonPhase == 0
                        ? T("BWT_Tutorial_Gesture_HoldShift")
                        : null);
            }

            if (presentation == TutorialPresentation.Selector)
            {
                // The offer only appears once the tour has nothing left it can
                // teach here. Earlier, it would pull people away from lessons
                // they can actually follow into a settings window.
                int disabled = BWTTutorialFeatureDiscovery.CountOffer(settings);
                return new BWTTutorialStripContent(
                    BWTTutorialStripMode.Browse,
                    T(disabled > 0
                        ? "BWT_Tutorial_Selector_AllDoneBody"
                        : "BWT_Tutorial_Selector_DefaultBody"),
                    completed,
                    total,
                    disabled);
            }

            return default(BWTTutorialStripContent);
        }

        private static void CountCourseProgress(
            BetterWorkTabSettings settings,
            out int completed,
            out int total)
        {
            completed = 0;
            total = 0;
            BWTTutorialProgressSnapshot progress = BWTTutorialProgressSnapshot.For(settings);
            foreach (BWTTutorialLessonDefinition lesson in
                BWTTutorialLessonCatalog.ForCourse(settings.selectedTutorialCourse))
            {
                total++;
                if (progress.IsSettled(lesson.Id))
                {
                    completed++;
                }
            }
        }

        private static void ObserveBandActivation(bool active)
        {
            if (active && !bandWasActive)
            {
                bandActiveSince = Time.realtimeSinceStartup;
            }

            bandWasActive = active;
        }

        private static bool BandInputSettled =>
            bandActiveSince >= 0f &&
            Time.realtimeSinceStartup - bandActiveSince >= BandInputSettleSeconds;

        private static bool TryHandleStripClick(Rect strip, Vector2 point)
        {
            BetterWorkTabSettings settings = BetterWorkTabMod.Settings;
            BWTTutorialStripContent content = BuildStripContent(settings, Presentation);
            BWTTutorialStripLayout stripLayout = BWTTutorialStrip.BuildLayout(strip, content);
            if (!stripLayout.IsValid || !stripLayout.StripRect.Contains(point))
            {
                return false;
            }

            // Claimed but not acted on: the band already swallows clicks that
            // land on it so nothing falls through to the grid, and that is
            // exactly what a click arriving this soon after the band reappeared
            // should get.
            if (!BandInputSettled)
            {
                return true;
            }

            if (stripLayout.DiscoverRect.width > 1f && stripLayout.DiscoverRect.Contains(point))
            {
                if (content.Mode == BWTTutorialStripMode.Lesson)
                {
                    Pause();
                }
                else
                {
                    OpenDisabledFeatureSettings(settings);
                }
            }
            else if (stripLayout.SkipRect.width > 1f && stripLayout.SkipRect.Contains(point))
            {
                if (content.Mode == BWTTutorialStripMode.Complete)
                {
                    AcknowledgeLessonOutcome();
                }
                else
                {
                    SkipLesson(settings.activeTutorialLessonId);
                }
            }
            else if (stripLayout.ExitRect.width > 1f && stripLayout.ExitRect.Contains(point))
            {
                if (content.Mode == BWTTutorialStripMode.Lesson)
                {
                    ReturnToSelection();
                }
                else if (content.Mode == BWTTutorialStripMode.Paused)
                {
                    pausedSettings = null;
                    settings.showGeneralTutorial = true;
                    settings.Write();
                    PlayTutorialSound("Tick_High");
                }
                else
                {
                    Pause();
                }
            }

            return true;
        }

        /// <summary>
        /// Opens the settings filtered to exactly the features the player has
        /// switched off, each row highlighted where it sits.
        ///
        /// The tour is left running rather than closed. Whatever they turn on
        /// becomes available immediately -- the catalog tests the toggles live
        /// -- so coming back to the Work tab finds new lessons waiting instead
        /// of a tour they have to go and restart.
        /// </summary>
        private static void OpenDisabledFeatureSettings(BetterWorkTabSettings settings)
        {
            BWTSettingsFocusRequest request =
                BWTTutorialFeatureDiscovery.BuildFocusRequest(settings.selectedTutorialCourse);
            if (request == null)
            {
                return;
            }

            settings.tutorialDiscoveryOfferAcknowledged = true;
            settings.Write();
            BWTSettingsContextFocus.Request(request);
            BetterWorkTabSettingsWindowService.Open(toggleExisting: false);
            PlayTutorialSound("Tick_High");
        }

        internal static void ObserveInteraction(BWTTutorialInteraction interaction)
        {
            if (!IsActive)
            {
                return;
            }

            BetterWorkTabSettings settings = BetterWorkTabMod.Settings;
            string lesson = settings.activeTutorialLessonId;
            bool pawnMenuOpened = interaction.Kind == BWTTutorialInteractionKind.PawnName &&
                interaction.MouseButton == 1;
            if (pawnMenuOpened)
            {
                bool wasComplete = settings.completedTutorialLessonIds.Contains(PawnMenuLesson);
                TutorialProgressTransitions.Complete(settings.completedTutorialLessonIds, PawnMenuLesson);
                settings.skippedTutorialLessonIds.Remove(PawnMenuLesson);
                if (lesson == PawnMenuLesson)
                {
                    CompleteLesson(lesson);
                }
                else if (lesson == PawnDividerLesson &&
                         settings.tutorialLessonPhase == 0)
                {
                    AdvanceLessonPhase(1);
                }
                else if (!wasComplete)
                {
                    settings.Write();
                    PlayTutorialSound("Tick_High");
                }
            }
        }

        internal static void NotifyWorkTabClosed()
        {
            BetterWorkTabSettings settings = BetterWorkTabMod.Settings;
            bool showPause = tourWasDisplayed && settings?.showGeneralTutorial == true &&
                             !string.IsNullOrEmpty(settings.activeTutorialLessonId) &&
                             !IsCompletionPhase(settings.tutorialLessonPhase);
            if (settings?.activeTutorialLessonId == PrioritySkillLesson &&
                settings.tutorialLessonPhase == 1)
            {
                // A held-key lesson is meaningful only while its effect is visible.
                // Do not carry a transient modifier phase across a closed Work tab.
                settings.tutorialLessonPhase = 0;
                skillVisibleStartedAt = -1f;
            }

            NotifyWorkloadPresentationOpened();
            tourWasDisplayed = false;
            if (showPause)
            {
                ShowTourExit("BWT_Tutorial_ResumeOnWorkTab");
            }
        }

        /// <summary>
        /// Releases tutorial interaction state when a workload presentation
        /// takes ownership of the Work tab. Durable tutorial preferences and
        /// progress remain untouched so an explicitly enabled lesson can resume
        /// against the live presentation after the preview closes.
        /// </summary>
        internal static void NotifyWorkloadPresentationOpened()
        {
            ClearTransientInteractionState();
            lessonAnchor = default(BWTTutorialAnchor);
            lessonAnchorIsLive = false;
            observedLessonId = string.Empty;
        }

        private static void ClearTransientInteractionState()
        {
            ownsCurrentPointer = false;
            Selector.ClearPinnedSelection();
            BWTTutorialGestureDemo.Reset();
        }

        internal static void EnsureState(BetterWorkTabSettings settings)
        {
            if (settings == null)
            {
                return;
            }

            if (settings.completedTutorialLessonIds == null)
            {
                settings.completedTutorialLessonIds = new List<string>();
            }

            settings.skippedTutorialLessonIds ??= new List<string>();
            settings.tutorialLessonIdsAlreadyUsed ??= new List<string>();

            // Look at the colony before offering to teach it anything. Throttled
            // inside, so this is safe on the per-frame path.
            BWTTutorialPriorUse.Scan(settings);
            if (settings.tutorialWelcomeCompleted &&
                settings.selectedTutorialCourse == BWTTutorialCourse.None &&
                settings.showGeneralTutorial)
            {
                // A manually resumed pre-course tutorial should show the entry
                // choices instead of silently assuming the full course.
                settings.tutorialWelcomeCompleted = false;
            }

            settings.activeTutorialLessonId = settings.activeTutorialLessonId ?? string.Empty;
            settings.tutorialLessonPhase = Mathf.Max(0, settings.tutorialLessonPhase);

            // Settings are reachable while a lesson is on screen, so the feature
            // being taught can be switched off mid-lesson. Withdrawing it from the
            // catalog is not enough once it is already open: the instruction would
            // sit there asking for a gesture that no longer does anything. Hand the
            // player back to the list instead.
            if (settings.activeTutorialLessonId.Length > 0)
            {
                BWTTutorialLessonDefinition active =
                    BWTTutorialLessonCatalog.Find(settings.activeTutorialLessonId);
                if (active != null && !active.BelongsTo(settings.selectedTutorialCourse))
                {
                    TutorialProgressTransitions.ReturnToSelection(
                        ref settings.activeTutorialLessonId,
                        ref settings.tutorialLessonPhase);
                    lessonAnchor = default(BWTTutorialAnchor);
                    observedLessonId = string.Empty;
                }
            }
        }

        private static IDictionary<TutorialHubAnchor, BWTTutorialHubDefinition> BuildHubDefinitions()
        {
            BWTTutorialCourse course = BetterWorkTabMod.Settings?.selectedTutorialCourse ?? BWTTutorialCourse.Full;
            BWTTutorialOptionDefinition[] pawnLessons = BuildOptions(course, TutorialHubAnchor.PawnName);
            BWTTutorialOptionDefinition[] headerLessons = BuildOptions(course, TutorialHubAnchor.WorkHeader);
            BWTTutorialOptionDefinition[] priorityLessons = BuildOptions(course, TutorialHubAnchor.PriorityCell);
            return new Dictionary<TutorialHubAnchor, BWTTutorialHubDefinition>
            {
                [TutorialHubAnchor.None] = new BWTTutorialHubDefinition(
                    T("BWT_Tutorial_Selector_Title"),
                    new BWTTutorialOptionDefinition[0]),
                [TutorialHubAnchor.PawnName] = new BWTTutorialHubDefinition(
                    T("BWT_Tutorial_PawnHub_Title"),
                    pawnLessons),
                [TutorialHubAnchor.WorkHeader] = new BWTTutorialHubDefinition(
                    T("BWT_Tutorial_HeaderHub_Title"),
                    headerLessons),
                [TutorialHubAnchor.PriorityCell] = new BWTTutorialHubDefinition(
                    T("BWT_Tutorial_PriorityHub_Title"),
                    priorityLessons)
            };
        }

        private static BWTTutorialOptionDefinition[] BuildOptions(
            BWTTutorialCourse course,
            TutorialHubAnchor anchor)
        {
            return BWTTutorialLessonCatalog.ForCourse(course)
                .Where(lesson => lesson.Anchor == anchor)
                .Select(lesson => new BWTTutorialOptionDefinition(
                    lesson.Id,
                    T("BWT_Tutorial_" + lesson.LocalizationStem + "_Label"),
                    lesson.Id == HeaderReorderLesson && PriorityAuthorityBroker.FluffyWorkTabHasPriorityAuthority
                        ? T("BWT_Tutorial_HeaderReorder_PreviewFluffy")
                        : T("BWT_Tutorial_" + lesson.LocalizationStem + "_Preview")))
                .ToArray();
        }

        private static void DrawLessonSurface(
            IList<BWTTutorialAnchor> localAnchors,
            IWorkTabLayoutController layout,
            string lessonId,
            int phase)
        {
            BWTTutorialAnchor localAnchor = ResolveLessonDisplayAnchor(localAnchors, lessonId, phase);
            bool showingCompletion = IsCompletionPhase(phase);
            bool skillNumbersAreBeingExplained =
                lessonId == PrioritySkillLesson && phase != 0;

            // Completion is reported by the strip a few pixels below the anchor.
            // Nothing has to fly across the tab to connect them any more.
            if (showingCompletion)
            {
                return;
            }

            // Never point at a target that is not currently on screen. The strip
            // keeps stating the action, so the lesson stays resumable once the
            // player returns to a view where the target exists.
            if (!lessonAnchorIsLive)
            {
                return;
            }

            if (!skillNumbersAreBeingExplained)
            {
                DrawLessonAnchor(localAnchor);
            }

            BWTTutorialGestureDemo.Draw(lessonId, phase, localAnchor, layout);
        }

        /// <summary>
        /// Draws the anchor outlines and the attached lesson list inside the Work
        /// tab's own pass.
        ///
        /// This used to be a full-screen ImmediateWindow on WindowLayer.Super.
        /// RimWorld resolves a click through WindowStack.GetWindowAt, and a
        /// screen-sized window answers that for every point on screen, so the Work
        /// tab stopped receiving mouse-downs entirely while browsing — which left
        /// every control in the tutorial band dead. Drawing here keeps the popup
        /// inside the window that owns the input.
        /// </summary>
        private static void DrawSelectorSurface(
            Rect inRect,
            IList<BWTTutorialAnchor> localAnchors,
            BetterWorkTabSettings settings)
        {
            Selector.Draw(
                GetWorkTabAttachmentBounds(inRect, Vector2.zero),
                localAnchors,
                BuildHubDefinitions(),
                BWTTutorialProgressSnapshot.For(settings));
        }

        private static void SelectLesson(
            string lessonId,
            IList<BWTTutorialAnchor> anchors,
            IWorkTabLayoutController layout)
        {
            BetterWorkTabSettings settings = BetterWorkTabMod.Settings;
            if (settings == null)
            {
                return;
            }

            BWTTutorialLessonDefinition definition = BWTTutorialLessonCatalog.Find(lessonId);
            if (definition == null || !definition.BelongsTo(settings.selectedTutorialCourse))
            {
                return;
            }

            if (definition.Route == BWTTutorialLessonRoute.PrioritySettings)
            {
                BeginRoutedLesson(settings, lessonId);
                BWTSettingsFocusRequest request = BWTWorkTabContextSettingsRouter.BuildPriorityRangeFocusRequest(
                    settings.priorityMode);
                BWTSettingsContextFocus.Request(request);
                if (!BetterWorkTabSettingsWindowService.Open(toggleExisting: false))
                {
                    ReturnToSelection();
                }
                return;
            }

            if (definition?.Route == BWTTutorialLessonRoute.RuleBuilder2)
            {
                BeginRoutedLesson(settings, lessonId);
                RuleBuilderGateway.OpenRuleBuilder2Tutorial(
                    NotifyRuleBuilderTutorialCompleted,
                    () =>
                    {
                        if (IsActiveLesson(RuleBuilder2Lesson, out _) && !IsShowingCompletionOutcome(RuleBuilder2Lesson))
                        {
                            ReturnToSelection();
                        }
                    });
                return;
            }

            if (definition?.Route == BWTTutorialLessonRoute.FluffyCoexistence)
            {
                BeginRoutedLesson(settings, lessonId);
                Find.WindowStack.Add(new Window_BWTFluffyTutorial(
                    preserved => CompleteLesson(lessonId, preserved ? CompletionOutcomePhase : FluffyChangedOutcomePhase),
                    ReturnToSelection));
                return;
            }

            settings.activeTutorialLessonId = lessonId;
            settings.tutorialLessonPhase = 0;
            InitializeLessonObservation(lessonId, anchors, layout);
            settings.Write();
            PlayTutorialSound("Tick_High");
        }

        private static void BeginRoutedLesson(BetterWorkTabSettings settings, string lessonId)
        {
            settings.activeTutorialLessonId = lessonId;
            settings.tutorialLessonPhase = 0;
            observedLessonId = lessonId ?? string.Empty;
            BWTTutorialGestureDemo.Reset();
            settings.Write();
            PlayTutorialSound("Tick_High");
        }

        internal static bool IsActiveLesson(string lessonId, out int phase)
        {
            BetterWorkTabSettings settings = BetterWorkTabMod.Settings;
            phase = settings?.tutorialLessonPhase ?? 0;
            return settings != null &&
                   string.Equals(settings.activeTutorialLessonId, lessonId, StringComparison.Ordinal);
        }

        internal static void CapturePriorityRangeBeforeSettingsInput()
        {
            priorityRangeBeforeSettingsInput =
                BetterWorkTabMod.Settings?.showGeneralTutorial == true &&
                IsActiveLesson(PriorityRangeLesson, out int phase) && !IsCompletionPhase(phase)
                    ? PriorityAuthorityBroker.GetEffectiveMaxPriority()
                    : (int?)null;
        }

        internal static void NotifyPriorityRangeSettingChanged()
        {
            if (priorityRangeBeforeSettingsInput.HasValue &&
                BetterWorkTabMod.Settings?.showGeneralTutorial == true &&
                IsActiveLesson(PriorityRangeLesson, out int phase) && !IsCompletionPhase(phase) &&
                !BWTWorkloadSettingsOwnershipPolicy.IsPreviewActive &&
                priorityRangeBeforeSettingsInput.Value != PriorityAuthorityBroker.GetEffectiveMaxPriority())
            {
                priorityRangeBeforeSettingsInput = null;
                CompleteLesson(PriorityRangeLesson);
            }
        }

        /// <summary>
        /// The appearance lesson teaches two menu entries that lead to two
        /// different windows, so the instruction has to follow whichever the
        /// player picked. Sending the colour picker down the title dialog's
        /// steps told them to type a name into a swatch grid.
        /// </summary>
        internal static void NotifyPawnAppearanceMenuOpened(Pawn pawn)
        {
            if (IsActiveLesson(PawnAppearanceLesson, out int phase) && phase <= 1)
            {
                lessonAnchor = new BWTTutorialAnchor(TutorialHubAnchor.PawnName, lessonAnchor.Rect, pawn);
                initialPawnTitle = PawnTitleUtility.GetCurrentTitle(pawn);
                initialPawnHadColor = PawnColorDatabase.TryGetColor(pawn, out initialPawnColor);
                if (phase == 0)
                {
                    AdvanceLessonPhase(1);
                }
            }
        }

        internal static void NotifyPawnAppearanceMenuOptionChosen(bool editingTitle)
        {
            if (IsActiveLesson(PawnAppearanceLesson, out int phase) && phase == 1)
            {
                AdvanceLessonPhase(editingTitle ? 2 : PawnAppearanceColorPhase);
            }
        }

        internal static void NotifyPawnTitleEdited()
        {
            if (IsActiveLesson(PawnAppearanceLesson, out int phase) && phase == 2)
            {
                AdvanceLessonPhase(3);
            }
        }

        private static void NotifyRuleBuilderTutorialCompleted()
        {
            if (IsActiveLesson(RuleBuilder2Lesson, out _))
            {
                CompleteLesson(RuleBuilder2Lesson);
            }
        }

        private static void AdvanceLessonPhase(int phase)
        {
            BetterWorkTabSettings settings = BetterWorkTabMod.Settings;
            if (settings == null || settings.tutorialLessonPhase == phase)
            {
                return;
            }

            settings.tutorialLessonPhase = phase;
            settings.Write();
            BWTTutorialGestureDemo.Reset();
            PlayTutorialSound("Tick_High");
        }

        private static void InitializeLessonObservation(
            string lessonId,
            IList<BWTTutorialAnchor> anchors,
            IWorkTabLayoutController layout)
        {
            BetterWorkTabSettings settings = BetterWorkTabMod.Settings;
            observedLessonId = lessonId ?? string.Empty;
            lessonAnchor = FindLessonAnchor(anchors, GetAnchorForLesson(lessonId));
            lessonAnchorIsLive = lessonAnchor.IsValid;
            initialScheduleEditRevision = TimePriorityScheduleEditor.TutorialEditRevision;
            initialDividerCount = CountDividers(layout);
            initialHeaderSignature = ComputeHeaderSignature(layout);
            initialHeaderSelectionCount = ColumnSelectionManager.SelectionCount;
            initialHeaderSelected = IsLessonHeaderSelected(layout);
            initialPawnTitle = PawnTitleUtility.GetCurrentTitle(lessonAnchor.Pawn);
            initialPawnHadColor = PawnColorDatabase.TryGetColor(lessonAnchor.Pawn, out initialPawnColor);
            initialSubWorkActive = SubWorkDrilldownState.HasAnyDrilldown;
            scheduleOpened = false;
            scheduleEdited = false;
            skillVisibleStartedAt = -1f;
            BWTTutorialGestureDemo.Reset();
            if (lessonId == PriorityScheduleLesson)
            {
                if (TimePriorityScheduleEditor.IsVisible)
                {
                    TimePriorityScheduleEditor.CloseForTutorial();
                }

                if (settings != null &&
                    settings.tutorialLessonPhase > 0 &&
                    settings.tutorialLessonPhase != CompletionOutcomePhase)
                {
                    // Schedule UI is transient across reloads. Resume from the
                    // real opening action if controller observations were lost.
                    settings.tutorialLessonPhase = 0;
                }
            }
        }

        private static void ObserveActionState(IWorkTabLayoutController layout)
        {
            BetterWorkTabSettings settings = BetterWorkTabMod.Settings;
            string lesson = settings.activeTutorialLessonId;
            if (lesson == PrioritySkillLesson)
            {
                bool visible = Patch_WorkPriority_DoCell_Unified.WasSkillNumberDrawnRecently(
                    lessonAnchor.Pawn,
                    lessonAnchor.WorkType);
                if (visible)
                {
                    if (skillVisibleStartedAt < 0f)
                    {
                        skillVisibleStartedAt = Time.realtimeSinceStartup;
                    }

                    if (settings.tutorialLessonPhase == 0)
                    {
                        AdvanceLessonPhase(1);
                    }
                }

                bool shiftHeld = ShiftHelper.IsHeld;
                if (settings.tutorialLessonPhase == 1 && !shiftHeld)
                {
                    double visibleSeconds = skillVisibleStartedAt < 0f
                        ? 0d
                        : Time.realtimeSinceStartup - skillVisibleStartedAt;
                    if (TutorialProgressTransitions.ShouldCompleteAction(
                            TutorialActionRequirement.SkillVisibleForInterval,
                            priorityChanged: false,
                            skillVisibleSeconds: visibleSeconds,
                            scheduleOpened: false,
                            scheduleEdited: false,
                            scheduleClosed: false,
                            routedSettings: false,
                            observedAction: false))
                    {
                        CompleteLesson(lesson);
                    }
                    else
                    {
                        AdvanceLessonPhase(0);
                    }
                    skillVisibleStartedAt = -1f;
                }
                return;
            }

            if (lesson == PriorityScheduleLesson)
            {
                ObserveScheduleLesson(settings);
                return;
            }

            if (lesson == PawnDividerLesson && CountDividers(layout) > initialDividerCount)
            {
                CompleteLesson(lesson);
                return;
            }

            if (lesson == PawnAppearanceLesson && settings.tutorialLessonPhase >= 2 &&
                lessonAnchor.Pawn != null && PawnAppearanceChanged())
            {
                CompleteLesson(lesson);
                return;
            }

            if (lesson == HeaderReorderLesson && ComputeHeaderSignature(layout) != initialHeaderSignature)
            {
                CompleteLesson(lesson);
                return;
            }

            if (lesson == HeaderGroupLesson &&
                (ColumnSelectionManager.SelectionCount != initialHeaderSelectionCount ||
                 IsLessonHeaderSelected(layout) != initialHeaderSelected))
            {
                CompleteLesson(lesson);
                return;
            }

            if (lesson == HeaderSubWorkLesson &&
                !initialSubWorkActive &&
                SubWorkDrilldownState.HasAnyDrilldown)
            {
                CompleteLesson(lesson);
            }
        }

        private static void ObserveScheduleLesson(BetterWorkTabSettings settings)
        {
            switch (settings.tutorialLessonPhase)
            {
                case 0:
                    if (TimePriorityScheduleEditor.IsVisible)
                    {
                        scheduleOpened = true;
                        initialScheduleEditRevision = TimePriorityScheduleEditor.TutorialEditRevision;
                        AdvanceLessonPhase(1);
                    }
                    break;
                case 1:
                    if (TimePriorityScheduleEditor.TutorialEditRevision != initialScheduleEditRevision)
                    {
                        scheduleEdited = true;
                        AdvanceLessonPhase(2);
                    }
                    break;
                case 2:
                    if (TutorialProgressTransitions.ShouldCompleteAction(
                            TutorialActionRequirement.ScheduleOpenedEditedAndClosed,
                            priorityChanged: false,
                            skillVisibleSeconds: 0d,
                            scheduleOpened: scheduleOpened,
                            scheduleEdited: scheduleEdited,
                            scheduleClosed: !TimePriorityScheduleEditor.IsVisible,
                            routedSettings: false,
                            observedAction: false))
                    {
                        CompleteLesson(PriorityScheduleLesson);
                    }
                    break;
            }
        }

        private static BWTTutorialAnchor ResolveLessonDisplayAnchor(
            IList<BWTTutorialAnchor> anchors,
            string lessonId,
            int phase)
        {
            BWTTutorialAnchor anchor = lessonAnchor.IsValid
                ? lessonAnchor
                : FindLessonAnchor(anchors, GetAnchorForLesson(lessonId));
            if (lessonId == PriorityScheduleLesson &&
                phase > 0 &&
                phase != CompletionOutcomePhase &&
                (TimePriorityScheduleEditor.TryGetTutorialCellRect(out Rect scheduleRect) ||
                 TimePriorityScheduleEditor.TryGetLastPanelRect(out scheduleRect)))
            {
                anchor = new BWTTutorialAnchor(
                    TutorialHubAnchor.PriorityCell,
                    scheduleRect.ExpandedBy(4f),
                    lessonAnchor.Pawn,
                    lessonAnchor.WorkType,
                    lessonAnchor.WorkGiver);
            }

            return anchor;
        }

        private static void DrawLessonAnchor(BWTTutorialAnchor anchor)
        {
            if (!anchor.IsValid)
            {
                return;
            }

            float pulse = 0.5f + 0.5f * Mathf.Sin(Time.realtimeSinceStartup * 4.2f);
            BWTTutorialAnchorRenderer.DrawOutline(
                anchor,
                BWTTutorialAnchorRenderer.TutorialGold(Mathf.Lerp(0.72f, 1f, pulse)),
                3f);
        }

        /// <summary>
        /// The instruction to show while the lesson's gesture is already underway.
        ///
        /// "Drag the highlighted Work header to a new position" is the right
        /// thing to say until the header is in the player's hand — after which
        /// it is describing something they have already started, at the exact
        /// moment they most need to be told what finishes it. A gesture with a
        /// middle deserves an instruction for its middle.
        ///
        /// Returns false for lessons whose gesture is instantaneous; a click has
        /// no in-progress state to report.
        /// </summary>
        private static bool TryGetInProgressBody(string lessonId, out string body)
        {
            body = null;
            if (!BetterWorkTabLocalState.IsHeaderDragging)
            {
                return false;
            }

            if (lessonId == HeaderReorderLesson)
            {
                body = T("BWT_Tutorial_HeaderReorder_ActionDragging");
                return true;
            }

            if (lessonId == HeaderGroupLesson)
            {
                body = T("BWT_Tutorial_HeaderGroup_ActionDragging");
                return true;
            }

            return false;
        }

        private static string GetLessonBody(string lessonId, int phase)
        {
            if (phase == FluffyChangedOutcomePhase)
            {
                return T("BWT_Tutorial_FluffyCoexistence_OutcomeChanged");
            }

            if (phase == CompletionOutcomePhase)
            {
                if (lessonId == HeaderSubWorkLesson)
                {
                    return string.Format(
                        T("BWT_Tutorial_HeaderSubWork_Outcome"),
                        SubWorkDrilldownInput.GestureLabel());
                }

                if (lessonId == HeaderReorderLesson && PriorityAuthorityBroker.FluffyWorkTabHasPriorityAuthority)
                {
                    return T("BWT_Tutorial_HeaderReorder_OutcomeFluffy");
                }

                BWTTutorialLessonDefinition completed = BWTTutorialLessonCatalog.Find(lessonId);
                return completed == null
                    ? T("BWT_Tutorial_Outcome_Default")
                    : T("BWT_Tutorial_" + completed.LocalizationStem + "_Outcome");
            }

            if (TryGetInProgressBody(lessonId, out string inProgress))
            {
                return inProgress;
            }

            if (lessonId == HeaderSubWorkLesson)
            {
                return BuildSubWorkActionBody();
            }

            if (lessonId == PrioritySkillLesson)
            {
                return BWTTutorialUserContext.BuildSkillNumberTutorialBody(
                    lessonAnchor.WorkType,
                    skillNumbersVisible: phase == 1);
            }

            if (lessonId == PriorityScheduleLesson)
            {
                return phase == 0
                    ? T("BWT_Tutorial_PrioritySchedule_ActionOpen")
                    : phase == 1
                        ? T(BWTWorkTabEffectiveSettings.GetBool(SettingIDs.AdvancedScrollWheelPriority)
                            ? "BWT_Tutorial_PrioritySchedule_ActionEdit"
                            : "BWT_Tutorial_PrioritySchedule_ActionEditNoScroll")
                        : T("BWT_Tutorial_PrioritySchedule_ActionClose");
            }

            if (lessonId == HeaderReorderLesson && (BetterWorkTabMod.Settings?.requireCtrlForDrag ?? true))
            {
                return T("BWT_Tutorial_HeaderReorder_ActionCtrl");
            }

            if (lessonId == PawnDividerLesson && phase > 0)
            {
                return T("BWT_Tutorial_PawnDivider_ActionChoose");
            }

            if (lessonId == PawnAppearanceLesson)
            {
                if (phase == 1)
                {
                    return BuildPawnAppearanceChoiceBody();
                }
                if (phase == PawnAppearanceColorPhase)
                {
                    return T("BWT_Tutorial_PawnAppearance_ActionColor");
                }
                if (phase == 2)
                {
                    return T("BWT_Tutorial_PawnAppearance_ActionType");
                }
                if (phase >= 3)
                {
                    return T("BWT_Tutorial_PawnAppearance_ActionConfirm");
                }
            }

            BWTTutorialLessonDefinition definition = BWTTutorialLessonCatalog.Find(lessonId);
            return definition == null
                ? T("BWT_Tutorial_Unknown_Action")
                : T("BWT_Tutorial_" + definition.LocalizationStem + "_Action");
        }

        private static TutorialHubAnchor GetAnchorForLesson(string lessonId)
        {
            return BWTTutorialLessonCatalog.Find(lessonId)?.Anchor ?? TutorialHubAnchor.PriorityCell;
        }

        private static BWTTutorialAnchor FindLessonAnchor(
            IList<BWTTutorialAnchor> anchors,
            TutorialHubAnchor kind)
        {
            if (anchors != null)
            {
                for (int i = 0; i < anchors.Count; i++)
                {
                    if (anchors[i].Kind == kind)
                    {
                        return anchors[i];
                    }
                }
            }

            return default(BWTTutorialAnchor);
        }

        private static void RefreshLessonAnchor(Rect inRect, IWorkTabLayoutController layout, IList<BWTTutorialAnchor> anchors)
        {
            string lessonId = BetterWorkTabMod.Settings.activeTutorialLessonId;
            TutorialHubAnchor kind = GetAnchorForLesson(lessonId);
            BWTTutorialAnchor fresh = lessonId == PawnAppearanceLesson && lessonAnchor.Pawn != null
                ? BWTTutorialGeometry.FindPawnNameAnchor(inRect, layout, lessonAnchor.Pawn)
                : FindLessonAnchor(anchors, kind);

            // A lesson's target can leave the screen entirely — entering a
            // sub-work drilldown removes every root Work header. Record that so
            // nothing is drawn pointing at a place the target no longer occupies.
            lessonAnchorIsLive = fresh.IsValid;
            if (!fresh.IsValid)
            {
                return;
            }

            // Keep the action target stable while refreshing only its live rect.
            lessonAnchor = new BWTTutorialAnchor(
                kind,
                fresh.Rect,
                lessonAnchor.Pawn ?? fresh.Pawn,
                lessonAnchor.WorkType ?? fresh.WorkType,
                lessonAnchor.WorkGiver ?? fresh.WorkGiver,
                fresh.OutlinePoints);
        }

        private static int CountDividers(IWorkTabLayoutController layout)
        {
            int count = 0;
            if (layout?.Rows == null)
            {
                return count;
            }

            for (int i = 0; i < layout.Rows.Count; i++)
            {
                if (layout.Rows[i].Divider != null)
                {
                    count++;
                }
            }

            return count;
        }

        private static int ComputeHeaderSignature(IWorkTabLayoutController layout)
        {
            unchecked
            {
                int hash = 17;
                if (layout?.Columns == null)
                {
                    return hash;
                }

                for (int i = 0; i < layout.Columns.Count; i++)
                {
                    WorkTypeDef workType = layout.Columns[i].Column?.workType;
                    if (workType != null)
                    {
                        hash = hash * 31 + StringComparer.Ordinal.GetHashCode(workType.defName ?? string.Empty);
                    }
                }

                return hash;
            }
        }

        private static bool IsLessonHeaderSelected(IWorkTabLayoutController layout)
        {
            if (layout?.Columns == null || lessonAnchor.WorkType == null)
            {
                return false;
            }

            for (int i = 0; i < layout.Columns.Count; i++)
            {
                PawnColumnDef column = layout.Columns[i].Column;
                if (column?.workType == lessonAnchor.WorkType)
                {
                    return ColumnSelectionManager.IsSelected(column);
                }
            }

            return false;
        }

        private static bool PawnAppearanceChanged()
        {
            if (!string.Equals(initialPawnTitle, PawnTitleUtility.GetCurrentTitle(lessonAnchor.Pawn), StringComparison.Ordinal))
            {
                return true;
            }

            bool hasColor = PawnColorDatabase.TryGetColor(lessonAnchor.Pawn, out Color color);
            return hasColor != initialPawnHadColor || (hasColor && color != initialPawnColor);
        }

        private static Rect OffsetRect(Rect rect, Vector2 offset)
        {
            return new Rect(rect.x + offset.x, rect.y + offset.y, rect.width, rect.height);
        }

        private static Rect GetWorkTabAttachmentBounds(Rect inRect, Vector2 rootOffset)
        {
            Rect root = OffsetRect(inRect, rootOffset);
            return new Rect(
                root.x,
                root.y - WorkTabVerticalChrome,
                root.width,
                root.height + WorkTabVerticalChrome * 2f);
        }

        private static void CompleteLesson(string lessonId, int outcomePhase = CompletionOutcomePhase)
        {
            BetterWorkTabSettings settings = BetterWorkTabMod.Settings;
            if (settings == null ||
                string.IsNullOrEmpty(lessonId) ||
                IsShowingCompletionOutcome(lessonId))
            {
                return;
            }

            TutorialProgressTransitions.Complete(settings.completedTutorialLessonIds, lessonId);
            settings.skippedTutorialLessonIds.Remove(lessonId);
            settings.activeTutorialLessonId = lessonId;
            settings.tutorialLessonPhase = outcomePhase;
            settings.Write();
            BWTTutorialGestureDemo.Reset();
            PlayTutorialSound("Tick_High");
        }

        private static bool IsCompletionPhase(int phase) =>
            phase == CompletionOutcomePhase || phase == FluffyChangedOutcomePhase;

        private static bool IsShowingCompletionOutcome(string lessonId)
        {
            BetterWorkTabSettings settings = BetterWorkTabMod.Settings;
            return settings != null &&
                   IsCompletionPhase(settings.tutorialLessonPhase) &&
                   string.Equals(settings.activeTutorialLessonId, lessonId, StringComparison.Ordinal);
        }

        private static void AcknowledgeLessonOutcome()
        {
            BetterWorkTabSettings settings = BetterWorkTabMod.Settings;
            if (settings == null || !IsCompletionPhase(settings.tutorialLessonPhase))
            {
                return;
            }

            TutorialProgressTransitions.ReturnToSelection(
                ref settings.activeTutorialLessonId,
                ref settings.tutorialLessonPhase);
            settings.Write();
            lessonAnchor = default(BWTTutorialAnchor);
            observedLessonId = string.Empty;
            BWTTutorialGestureDemo.Reset();
            Selector.Reset();
            ReviewIfCourseResolved(settings);
        }

        private static void SkipLesson(string lessonId)
        {
            BetterWorkTabSettings settings = BetterWorkTabMod.Settings;
            if (!settings.completedTutorialLessonIds.Contains(lessonId) &&
                !settings.skippedTutorialLessonIds.Contains(lessonId))
            {
                settings.skippedTutorialLessonIds.Add(lessonId);
            }
            TutorialProgressTransitions.ReturnToSelection(
                ref settings.activeTutorialLessonId,
                ref settings.tutorialLessonPhase);
            settings.Write();
            lessonAnchor = default(BWTTutorialAnchor);
            observedLessonId = string.Empty;
            BWTTutorialGestureDemo.Reset();
            Selector.Reset();
            PlayTutorialSound("Tick_Low");
            ReviewIfCourseResolved(settings);
        }

        private static void ReturnToSelection()
        {
            BetterWorkTabSettings settings = BetterWorkTabMod.Settings;
            if (settings.activeTutorialLessonId == PriorityScheduleLesson)
            {
                TimePriorityScheduleEditor.CloseForTutorial();
            }

            TutorialProgressTransitions.ReturnToSelection(
                ref settings.activeTutorialLessonId,
                ref settings.tutorialLessonPhase);
            settings.Write();
            lessonAnchor = default(BWTTutorialAnchor);
            observedLessonId = string.Empty;
            BWTTutorialGestureDemo.Reset();
            Selector.Reset();
            PlayTutorialSound("Tick_Low");
        }

        private static void Pause()
        {
            BetterWorkTabSettings settings = BetterWorkTabMod.Settings;
            settings.showGeneralTutorial = false;
            pausedSettings = settings;
            settings.Write();
            WelcomeBody.Reset();
            BWTTutorialGestureDemo.Reset();
            Selector.Reset();
            tourWasDisplayed = false;
            PlayTutorialSound("Tick_Low");
        }

        private static void ShowTourExit(string key)
        {
            tourWasDisplayed = false;
            Messages.Message(T(key), MessageTypeDefOf.NeutralEvent, false);
        }

        internal static void NotifyTutorialSettingChanged(BetterWorkTabSettings settings)
        {
            pausedSettings = null;
            if (!settings.showGeneralTutorial && tourWasDisplayed)
            {
                ShowTourExit("BWT_Tutorial_ResumeInSettings");
            }
        }

        internal static void RestartTour(BetterWorkTabSettings settings)
        {
            BWTTutorialCourse course = settings.selectedTutorialCourse;
            ResetToFirstRun(settings);
            if (course == BWTTutorialCourse.None)
            {
                ChooseCourse(settings);
                return;
            }

            StartCourse(settings, course);
        }

        internal static void ChooseCourse(BetterWorkTabSettings settings)
        {
            pausedSettings = null;
            settings.showGeneralTutorial = true;
            settings.tutorialWelcomeCompleted = false;
            WelcomeBody.Reset();
            NotifyWorkloadPresentationOpened();
            settings.Write();
        }

        internal static void DrawWelcomeCard(Rect workTabRect)
        {
            // ImmediateWindow owns the clip and input outside the Work tab's GUI group.
            if (!IsActive)
            {
                return;
            }

            BetterWorkTabSettings settings = BetterWorkTabMod.Settings;
            EnsureState(settings);
            if (Presentation != TutorialPresentation.Welcome)
            {
                return;
            }

            const float padding = 12f;
            const float titleHeight = 30f;
            const float buttonHeight = 32f;
            const float buttonGap = 6f;
            const float bodyGap = 12f;
            string body = T("BWT_Tutorial_Welcome_Body");
            float screenWidth = Verse.UI.screenWidth;
            float screenHeight = Verse.UI.screenHeight;
            float width = Mathf.Min(420f, screenWidth - padding * 2f);
            float innerWidth = width - padding * 2f;
            GameFont previousFont = Text.Font;
            bool previousWrap = Text.WordWrap;
            Text.Font = GameFont.Small;
            Text.WordWrap = true;
            float bodyHeight = Mathf.Ceil(Text.CalcHeight(body, innerWidth));
            Text.Font = previousFont;
            Text.WordWrap = previousWrap;

            float chromeHeight = padding * 2f + titleHeight + bodyGap + buttonHeight * 2f + buttonGap;
            Rect card = BWTTutorialDock.Above(workTabRect, new Vector2(screenWidth, screenHeight),
                width, chromeHeight + bodyHeight);
            if (card.height < chromeHeight || innerWidth <= 0f)
            {
                return;
            }

            Find.WindowStack.ImmediateWindow(17092131, card, WindowLayer.Super, () =>
            {
                Widgets.DrawWindowBackgroundTutor(new Rect(0f, 0f, card.width, card.height));
                GameFont oldFont = Text.Font;
                TextAnchor oldAnchor = Text.Anchor;
                Text.Anchor = TextAnchor.UpperLeft;
                Text.Font = GameFont.Medium;
                Widgets.Label(new Rect(padding, padding, innerWidth, titleHeight), T("BWT_Tutorial_Welcome_Title"));
                WelcomeBody.Draw(new Rect(padding, padding + titleHeight, innerWidth, card.height - chromeHeight), body);
                Text.Font = GameFont.Small;

                float actionsY = card.height - padding - buttonHeight * 2f - buttonGap;
                if (Widgets.ButtonText(new Rect(padding, actionsY, innerWidth, buttonHeight),
                        WelcomeCourseLabel(BWTTutorialCourse.Full, BWTTutorialCourse.Full)))
                {
                    StartCourse(settings, BWTTutorialCourse.Full);
                }

                float secondaryWidth = (innerWidth - buttonGap) / 2f;
                float secondaryY = actionsY + buttonHeight + buttonGap;
                if (Widgets.ButtonText(new Rect(padding, secondaryY, secondaryWidth, buttonHeight),
                        WelcomeCourseLabel(BWTTutorialCourse.WhatsNew20, BWTTutorialCourse.Full)))
                {
                    StartCourse(settings, BWTTutorialCourse.WhatsNew20);
                }
                else if (Widgets.ButtonText(new Rect(padding + secondaryWidth + buttonGap, secondaryY, secondaryWidth, buttonHeight),
                             T("BWT_Tutorial_NotNow")))
                {
                    DismissWelcome();
                }

                Text.Anchor = oldAnchor;
                Text.Font = oldFont;
            }, doBackground: false, absorbInputAroundWindow: false, shadowAlpha: 0.35f);
        }

        internal static string WelcomeCourseLabel(BWTTutorialCourse course, BWTTutorialCourse recommended)
        {
            string label = T(course == BWTTutorialCourse.WhatsNew20
                ? "BWT_Tutorial_Welcome_WhatsNew"
                : "BWT_Tutorial_Welcome_Full");
            return course == recommended
                ? "BWT_Tutorial_Course_Recommended".Translate(label).ToString()
                : label;
        }

        private static void StartCourse(BetterWorkTabSettings settings, BWTTutorialCourse course)
        {
            if (settings == null)
            {
                return;
            }

            settings.selectedTutorialCourse = course;
            settings.activeTutorialLessonId = string.Empty;
            settings.tutorialLessonPhase = 0;
            NotifyWorkloadPresentationOpened();
            settings.tutorialWelcomeCompleted = true;
            settings.showGeneralTutorial = true;
            settings.tutorialFlowVersion = CurrentFlowVersion;
            WelcomeBody.Reset();
            Selector.Reset();
            settings.Write();
            PlayTutorialSound("Tick_High");
        }

        private static void ReviewIfCourseResolved(BetterWorkTabSettings settings)
        {
            BWTTutorialProgressSnapshot progress = BWTTutorialProgressSnapshot.For(settings);
            bool resolved = BWTTutorialLessonCatalog.ForCourse(settings.selectedTutorialCourse).All(
                lesson => progress.IsSettled(lesson.Id) ||
                          settings.skippedTutorialLessonIds.Contains(lesson.Id));
            if (!resolved)
            {
                return;
            }

            // Everything the current configuration can teach is done, but the
            // mod is bigger than the current configuration. Closing here would
            // take the band away, and the offer with it, from the one player who
            // most needs to see it. So the tour stays open until the offer has
            // been made once -- after that it finishes normally, and "Skip for
            // now" still leaves at any point.
            if (!settings.tutorialDiscoveryOfferAcknowledged &&
                BWTTutorialFeatureDiscovery.FindDisabled(settings.selectedTutorialCourse).Count > 0)
            {
                return;
            }

            settings.showGeneralTutorial = false;
            settings.Write();
            ShowTourExit("BWT_Tutorial_TourComplete");
        }

        private static void DismissWelcome()
        {
            BetterWorkTabSettings settings = BetterWorkTabMod.Settings;
            if (settings == null)
            {
                return;
            }

            TutorialProgressTransitions.ResolveWelcomeChoice(
                ref settings.tutorialWelcomeCompleted,
                ref settings.showGeneralTutorial,
                continueWalkthrough: false);
            settings.tutorialFlowVersion = CurrentFlowVersion;
            WelcomeBody.Reset();
            Selector.Reset();
            settings.Write();
            ShowTourExit("BWT_Tutorial_ResumeInSettings");
            PlayTutorialSound("Tick_Low");
        }

        private static void PlayTutorialSound(string defName)
        {
            SoundDef sound = DefDatabase<SoundDef>.GetNamedSilentFail(defName);
            sound?.PlayOneShotOnCamera();
        }

        /// <summary>
        /// Names whichever routes into specific jobs are actually available.
        ///
        /// Both are configurable and either can change while the lesson is on
        /// screen, so the instruction is composed from the live settings instead
        /// of naming one gesture in the copy. The visible button leads, because a
        /// player who can see it does not need a shortcut explained first.
        /// </summary>
        /// <summary>
        /// Names the menu entries that are actually on the menu.
        ///
        /// The lesson used to name "Change title..." alone while its own title
        /// and preview promised colour as well, so it read as the wrong
        /// instruction for the thing it had just described. Worse, that entry
        /// is conditional -- a pawn whose title cannot be edited does not get
        /// it -- so the one instruction the lesson gave could point at nothing.
        /// Colour is always there, so it leads, and the title is named only
        /// when this particular colonist has it.
        /// </summary>
        private static string BuildPawnAppearanceChoiceBody()
        {
            return T(PawnTitleUtility.CanEditTitle(lessonAnchor.Pawn)
                ? "BWT_Tutorial_PawnAppearance_ActionChoose"
                : "BWT_Tutorial_PawnAppearance_ActionChooseColorOnly");
        }

        private static string BuildSubWorkActionBody()
        {
            string gesture = SubWorkDrilldownInput.GestureLabel();
            return string.Format(
                T("BWT_Tutorial_HeaderSubWork_ActionShortcut"),
                gesture);
        }

        private static string T(string key)
        {
            return key.Translate();
        }

    }
}
