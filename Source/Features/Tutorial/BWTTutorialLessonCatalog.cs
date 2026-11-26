using System;
using System.Collections.Generic;
using System.Linq;
using Better_Work_Tab.Features.TimePriority;
using Better_Work_Tab.ModSupport.Mods.SleekWorkPriorities;
using Better_Work_Tab.ModSupport.Mods.FluffyWorkTab;
using Better_Work_Tab.UI.Settings;
using Spine.UI.Tutorial;

namespace Better_Work_Tab.Features.Tutorial
{
    internal enum BWTTutorialCourse
    {
        None,
        WhatsNew20,
        Full
    }

    [Flags]
    internal enum BWTTutorialCourseMembership
    {
        None = 0,
        WhatsNew20 = 1,
        Full = 2
    }

    internal enum BWTTutorialLessonRoute
    {
        WorkTab,
        PrioritySettings,
        RuleBuilder2,
        FluffyCoexistence
    }

    internal sealed class BWTTutorialLessonDefinition
    {
        internal BWTTutorialLessonDefinition(
            string id,
            string versionIntroduced,
            string[] categories,
            BWTTutorialCourseMembership courses,
            Func<bool> isAvailable,
            TutorialHubAnchor anchor,
            string localizationStem,
            BWTTutorialLessonRoute route = BWTTutorialLessonRoute.WorkTab,
            string[] settingIds = null)
        {
            Id = id;
            VersionIntroduced = versionIntroduced;
            Categories = categories;
            Courses = courses;
            IsAvailable = isAvailable;
            Anchor = anchor;
            LocalizationStem = localizationStem;
            Route = route;
            SettingIds = settingIds ?? new string[0];
        }

        internal string Id { get; }
        internal string VersionIntroduced { get; }
        internal IReadOnlyList<string> Categories { get; }
        internal BWTTutorialCourseMembership Courses { get; }
        internal Func<bool> IsAvailable { get; }
        internal TutorialHubAnchor Anchor { get; }
        internal string LocalizationStem { get; }
        internal BWTTutorialLessonRoute Route { get; }

        /// <summary>
        /// The settings that switch this lesson's feature on. Empty when the
        /// lesson is always available, or when what withholds it is not a
        /// setting -- an absent mod, say -- and so is not something the player
        /// can be offered.
        /// </summary>
        internal IReadOnlyList<string> SettingIds { get; }

        /// <summary>
        /// Course membership alone, ignoring whether the feature is switched
        /// on. Kept apart from <see cref="BelongsTo"/> so the tour can tell
        /// "not part of this course" from "part of it but turned off", which is
        /// the difference between a lesson that does not apply and one worth
        /// offering to enable.
        /// </summary>
        internal bool InCourse(BWTTutorialCourse course)
        {
            BWTTutorialCourseMembership membership = course == BWTTutorialCourse.WhatsNew20
                ? BWTTutorialCourseMembership.WhatsNew20
                : BWTTutorialCourseMembership.Full;
            return (Courses & membership) != 0;
        }

        internal bool BelongsTo(BWTTutorialCourse course)
        {
            return InCourse(course) && (IsAvailable?.Invoke() ?? true);
        }
    }

    /// <summary>
    /// Canonical lesson metadata. Course screens project this catalog; lesson
    /// execution never owns a second copy of labels, IDs, or availability.
    /// </summary>
    internal static class BWTTutorialLessonCatalog
    {
        // Retained so an in-progress lesson from an older build can be retired
        // without changing the persisted tutorial ID contract.
        internal const string RetiredPriorityChange = "priority.change";
        internal const string PrioritySkill = "priority.skill";
        internal const string PrioritySchedule = "priority.schedule";
        internal const string PriorityRange = "priority.range";
        internal const string PawnMenu = "pawn.menu";
        internal const string PawnDivider = "pawn.divider";
        internal const string PawnAppearance = "pawn.appearance";
        internal const string HeaderReorder = "header.reorder";
        internal const string HeaderGroup = "header.group";
        internal const string HeaderSubWork = "header.subwork";
        internal const string RuleBuilder2 = "rules.builder2";
        internal const string FluffyCoexistence = "compat.fluffy-coexistence";

        private const BWTTutorialCourseMembership Both =
            BWTTutorialCourseMembership.WhatsNew20 | BWTTutorialCourseMembership.Full;

        private static readonly IReadOnlyList<BWTTutorialLessonDefinition> Lessons =
            new[]
            {
                // Every lesson teaches a feature the player is free to switch
                // off, including while the tour is open. Courses project this
                // catalog on every read, so an availability test here withdraws a
                // lesson the moment its feature is disabled instead of leaving
                // one whose instruction can never be satisfied.
                Lesson(PrioritySkill, "1.0.5", "Priorities", BWTTutorialCourseMembership.Full,
                    "PrioritySkill", TutorialHubAnchor.PriorityCell,
                    isAvailable: () => Enabled(s => s.enableSkillOverlayFeature, DefaultSettings.enableSkillOverlayFeature) &&
                                       !SleekWorkTabGateway.BetterWorkTabHostsSleek,
                    settingIds: new[] { SettingIDs.FeaturesOverlay }),
                Lesson(PrioritySchedule, "2.0", "Priorities|Schedules", Both,
                    "PrioritySchedule", TutorialHubAnchor.PriorityCell,
                    isAvailable: () => TimePriorityScheduleEditor.CanUseBetterWorkTabScheduleUi,
                    settingIds: new[] { SettingIDs.UiTimePrioritySchedules }),
                Lesson(PriorityRange, "2.0", "Priorities|Configuration", Both,
                    "PriorityRange", TutorialHubAnchor.PriorityCell,
                    route: BWTTutorialLessonRoute.PrioritySettings,
                    isAvailable: () => BWTSettingsRegistry.IsPriorityRangeSliderVisible(BetterWorkTabMod.Settings)),
                Lesson(PawnMenu, "1.0.5", "Pawn rows", BWTTutorialCourseMembership.Full,
                    "PawnMenu", TutorialHubAnchor.PawnName,
                    isAvailable: () => Enabled(s => s.enableContextMenuOnRightClick, DefaultSettings.enableContextMenuOnRightClick),
                    settingIds: new[] { SettingIDs.LayoutContextMenu }),
                // Dividers are added from the pawn context menu, so this lesson
                // needs both the menu and the dividers themselves.
                Lesson(PawnDivider, "1.0.5", "Pawn rows|Organization", BWTTutorialCourseMembership.Full,
                    "PawnDivider", TutorialHubAnchor.PawnName,
                    isAvailable: () => Enabled(s => s.enableContextMenuOnRightClick, DefaultSettings.enableContextMenuOnRightClick) &&
                                       Enabled(s => s.enableDividers, DefaultSettings.enableDividers),
                    settingIds: new[] { SettingIDs.LayoutContextMenu, SettingIDs.FeaturesDividers }),
                Lesson(PawnAppearance, "1.0.5", "Pawn rows|Appearance", BWTTutorialCourseMembership.Full,
                    "PawnAppearance", TutorialHubAnchor.PawnName,
                    isAvailable: () => Enabled(s => s.enableContextMenuOnRightClick, DefaultSettings.enableContextMenuOnRightClick),
                    settingIds: new[] { SettingIDs.LayoutContextMenu }),
                Lesson(HeaderReorder, "2.0", "Work order|Layout", Both,
                    "HeaderReorder", TutorialHubAnchor.WorkHeader,
                    isAvailable: () => Enabled(s => s.enableDragDropReordering && s.columnDraggingEnabled,
                                               DefaultSettings.enableDragDropReordering && DefaultSettings.columnDraggingEnabled),
                    settingIds: new[] { SettingIDs.FeaturesDragdrop }),
                Lesson(HeaderGroup, "1.0.5", "Work order|Layout", BWTTutorialCourseMembership.Full,
                    "HeaderGroup", TutorialHubAnchor.WorkHeader,
                    isAvailable: () => Enabled(s => s.enableColumnGrouping, DefaultSettings.enableColumnGrouping),
                    settingIds: new[] { SettingIDs.DragdropEnableGrouping }),
                Lesson(HeaderSubWork, "2.0", "Specific jobs|Priorities", Both,
                    "HeaderSubWork", TutorialHubAnchor.WorkHeader,
                    isAvailable: () => Enabled(s => s.enableSubWorkDrilldown, DefaultSettings.enableSubWorkDrilldown),
                    settingIds: new[] { SettingIDs.FeaturesSubWorkJobs }),
                Lesson(RuleBuilder2, "2.0", "Automation|Rules", Both,
                    "RuleBuilder2", TutorialHubAnchor.PriorityCell,
                    route: BWTTutorialLessonRoute.RuleBuilder2,
                    isAvailable: () => Enabled(s => s.useRuleBuilder2, DefaultSettings.useRuleBuilder2),
                    settingIds: new[] { SettingIDs.RuleBuilder2Use }),
                new BWTTutorialLessonDefinition(
                    FluffyCoexistence,
                    "2.0",
                    Split("Compatibility|Specific jobs"),
                    Both,
                    () => FluffyWorkTabCoexistence.TryGetFluffyWorkTabWindowType(out _),
                    TutorialHubAnchor.WorkHeader,
                    "FluffyCoexistence",
                    BWTTutorialLessonRoute.FluffyCoexistence)
            };

        internal static IReadOnlyList<BWTTutorialLessonDefinition> All => Lessons;

        internal static BWTTutorialLessonDefinition Find(string id)
        {
            return Lessons.FirstOrDefault(lesson => string.Equals(lesson.Id, id, StringComparison.Ordinal));
        }

        internal static IEnumerable<BWTTutorialLessonDefinition> ForCourse(BWTTutorialCourse course)
        {
            BWTTutorialCourse effective = course == BWTTutorialCourse.None
                ? BWTTutorialCourse.Full
                : course;
            return Lessons.Where(lesson => lesson.BelongsTo(effective));
        }

        internal static int GetAvailableAnchorKinds()
        {
            BWTTutorialCourse course = BetterWorkTabMod.Settings?.selectedTutorialCourse ?? BWTTutorialCourse.Full;
            int availableKinds = 0;
            foreach (BWTTutorialLessonDefinition lesson in Lessons)
            {
                if (lesson.Anchor != TutorialHubAnchor.None &&
                    !HasAvailableAnchor(availableKinds, lesson.Anchor) && lesson.BelongsTo(course))
                {
                    availableKinds |= 1 << (int)lesson.Anchor;
                }
            }

            return availableKinds;
        }

        internal static bool HasAvailableAnchor(int availableKinds, TutorialHubAnchor anchor) =>
            anchor != TutorialHubAnchor.None && (availableKinds & (1 << (int)anchor)) != 0;

        private static BWTTutorialLessonDefinition Lesson(
            string id,
            string version,
            string categories,
            BWTTutorialCourseMembership courses,
            string stem,
            TutorialHubAnchor anchor,
            BWTTutorialLessonRoute route = BWTTutorialLessonRoute.WorkTab,
            Func<bool> isAvailable = null,
            string[] settingIds = null)
        {
            return new BWTTutorialLessonDefinition(
                id,
                version,
                Split(categories),
                courses,
                isAvailable ?? (() => true),
                anchor,
                stem,
                route,
                settingIds);
        }

        /// <summary>
        /// Reads a feature toggle, falling back to its default when settings are
        /// not loaded yet, so availability never throws during startup.
        /// </summary>
        private static bool Enabled(Func<BetterWorkTabSettings, bool> read, bool fallback)
        {
            BetterWorkTabSettings settings = BetterWorkTabMod.Settings;
            return settings == null ? fallback : read(settings);
        }

        private static string[] Split(string value)
        {
            return value.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries);
        }
    }
}
