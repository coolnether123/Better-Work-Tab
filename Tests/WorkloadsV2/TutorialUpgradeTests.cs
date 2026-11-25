using System;
using System.Collections.Generic;
using Better_Work_Tab;
using Better_Work_Tab.Features.Migration;
using Better_Work_Tab.Features.Tutorial;
using Better_Work_Tab.Foundation.GameState;
using Better_Work_Tab.UI.Settings;
using UnityEngine;
using Verse;

namespace BetterWorkTab.WorkloadsV2.Deterministic
{
    internal static class TutorialUpgradeTests
    {
        internal static void Run()
        {
            foreach (PriorityMode mode in Enum.GetValues(typeof(PriorityMode)))
            {
                CheckAcceptance(mode, BWTTutorialCourse.WhatsNew20);
                CheckAcceptance(mode, BWTTutorialCourse.Full);
            }

            CheckKeep();
        }

        private static void CheckAcceptance(PriorityMode mode, BWTTutorialCourse course)
        {
            BetterWorkTabSettings settings = LoadPublic105(mode);
            Window dialog = OpenPrompt(settings);
            if (course == BWTTutorialCourse.Full)
            {
                Widgets.RadioButtonClick = nameof(BWTTutorialCourse.Full);
                try
                {
                    dialog.DoWindowContents(new Rect(0f, 0f, 524f, 214f));
                }
                finally
                {
                    Widgets.RadioButtonClick = null;
                }
            }

            CheckGates(settings, false, "before accepting");
            TestAssert.Equal(BWTTutorialCourse.None, settings.selectedTutorialCourse, "selecting a choice does not start it");
            dialog.OnAcceptKeyPressed();

            CheckGates(settings, true, "after accepting");
            TestAssert.Equal(true, settings.tutorialWelcomeCompleted, "acceptance opens the tour without a second welcome");
            TestAssert.Equal(course, settings.selectedTutorialCourse, "the upgrade starts the chosen course, defaulting to What's New");
            TestAssert.Equal(mode, settings.priorityMode, "accepting keeps the priority mode");
            TestAssert.Equal("fixture.provider", settings.externalPriorityProvider, "accepting keeps the provider selection");
            TestAssert.Equal(true, settings.useLegacyWorkloads, "accepting keeps the legacy workload format");
            TestAssert.Equal(1, settings.SavedWrites, "accepting writes the full choice once");
            TestAssert.Equal(1, BWTWorkloadSettingsOwnershipPolicy.Publications, "accepting publishes the effective features once");
        }

        private static void CheckKeep()
        {
            BetterWorkTabSettings settings = LoadPublic105(PriorityMode.Vanilla);
            settings.enableFluffyStyleFeatures = true;
            settings.tutorialWelcomeCompleted = false;
            settings.selectedTutorialCourse = BWTTutorialCourse.Full;
            settings.activeTutorialLessonId = "priority.skill";
            settings.tutorialLessonPhase = 2;
            Window dialog = OpenPrompt(settings);
            dialog.OnCancelKeyPressed();

            CheckGates(settings, false, "after Keep");
            TestAssert.Equal(PriorityMode.Vanilla, settings.priorityMode, "Keep leaves the priority mode alone");
            TestAssert.Equal(false, settings.showGeneralTutorial, "Keep does not start the tour");
            TestAssert.Equal(false, settings.tutorialWelcomeCompleted, "Keep leaves the welcome preference alone");
            TestAssert.Equal(BWTTutorialCourse.Full, settings.selectedTutorialCourse, "Keep leaves the course alone");
            TestAssert.Equal("priority.skill", settings.activeTutorialLessonId, "Keep leaves the lesson alone");
            TestAssert.Equal(2, settings.tutorialLessonPhase, "Keep leaves the lesson phase alone");
            TestAssert.Equal(true, settings.useLegacyWorkloads, "Keep leaves workloads alone");
            TestAssert.Equal(true, settings.enableFluffyStyleFeatures, "Keep leaves independent feature preferences alone");
            TestAssert.Equal(false, settings.v2UpgradePromptPending, "Keep acknowledges the prompt");
            TestAssert.Equal(1, settings.SavedWrites, "Keep saves the acknowledgement once");
            TestAssert.Equal(0, BWTWorkloadSettingsOwnershipPolicy.Publications, "Keep publishes no feature change");
        }

        private static BetterWorkTabSettings LoadPublic105(PriorityMode mode)
        {
            var settings = new BetterWorkTabSettings
            {
                priorityMode = mode,
                externalPriorityProvider = "fixture.provider",
                enableSubWorkDrilldown = true,
                useRuleBuilder2 = true,
                enableTimePrioritySchedules = true
            };
            BWT20SettingsMigration.BeginStartupSettingsLoad();
            Scribe.mode = LoadSaveMode.LoadingVars;
            try
            {
                TestAssert.Equal(true, BWT20SettingsMigration.ApplyIfNeeded(settings, new HashSet<string> { "enableDividers" }),
                    "the recognized 1.0.5 settings get the conservative migration");
            }
            finally
            {
                Scribe.mode = LoadSaveMode.Inactive;
                BWT20SettingsMigration.EndStartupSettingsLoad();
            }

            return settings;
        }

        private static Window OpenPrompt(BetterWorkTabSettings settings)
        {
            BWTWorkloadSettingsOwnershipPolicy.Publications = 0;
            WorkTabGameRoots.Root.WorldSchema = new WorldSchema();
            Find.WindowStack.Windows.Clear();
            BWT20UpgradePrompt.ShowIfNeeded(settings);
            return Find.WindowStack.Windows[0];
        }

        private static void CheckGates(BetterWorkTabSettings settings, bool expected, string context)
        {
            TestAssert.Equal(expected, settings.enableSubWorkDrilldown, "specific jobs " + context);
            TestAssert.Equal(expected, settings.useRuleBuilder2, "Rule Builder 2.0 " + context);
            TestAssert.Equal(expected, settings.enableTimePrioritySchedules, "hourly schedules " + context);
        }

        private sealed class WorldSchema : IWorkTabWorldSchemaState
        {
            public int Version { get; set; }
        }
    }
}
