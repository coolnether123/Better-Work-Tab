using System;
using System.Collections.Generic;

namespace Better_Work_Tab
{
    public enum PriorityMode { Vanilla, Auto, ExternalProvider, BetterWorkTab }

    internal sealed class BetterWorkTabSettings
    {
        internal int settingsSchemaVersion;
        internal bool enableSubWorkDrilldown;
        internal bool enableFluffyStyleFeatures;
        internal bool useRuleBuilder2;
        internal bool enableTimePrioritySchedules;
        internal bool useLegacyWorkloads;
        internal bool enableColumnGrouping;
        internal bool enableScrollWheelPriority;
        internal UnityEngine.Color Color_FloatMenuHighlight;
        internal UI.WorkGrid.Contracts.WorkGridRendererMode workGridRendererMode;
        internal bool showGeneralTutorial;
        internal bool tutorialWelcomeCompleted;
        internal string activeTutorialLessonId;
        internal int tutorialLessonPhase;
        internal int tutorialFlowVersion;
        internal bool v2UpgradePromptPending;
        internal Features.Tutorial.BWTTutorialCourse selectedTutorialCourse;
        internal PriorityMode priorityMode;
        internal string externalPriorityProvider;
        internal int SavedWrites { get; private set; }

        internal void SetPriorityMode(PriorityMode value)
        {
            priorityMode = value;
            externalPriorityProvider = null;
        }

        internal void Write() => SavedWrites++;
    }
}

namespace Better_Work_Tab.UI.WorkGrid.Contracts
{
    internal enum WorkGridRendererMode { Optimized }
}

namespace Better_Work_Tab.Features.Tutorial
{
    internal enum BWTTutorialCourse { None, WhatsNew20, Full }

    internal static class BWTGeneralTutorial
    {
        internal const int CurrentFlowVersion = 5;
    }
}

namespace Better_Work_Tab.Foundation.GameState
{
    internal interface IWorkTabWorldSchemaState
    {
        int Version { get; set; }
    }

    internal sealed class WorkTabGameRoots
    {
        internal WorkTabGameRoots State => this;
        internal static WorkTabGameRoots Root { get; } = new WorkTabGameRoots();
        internal IWorkTabWorldSchemaState WorldSchema { get; set; }
        internal static WorkTabGameRoots For(object game) => Root;
    }
}

namespace Better_Work_Tab.UI.Settings
{
    internal static class BWTWorkloadSettingsOwnershipPolicy
    {
        internal static int Publications { get; set; }
        internal static void NotifyGlobalSettingsChanged() => Publications++;
    }
}

namespace Verse
{
    internal class Window { }

    internal sealed class StubWindowStack
    {
        internal List<Window> Windows { get; } = new List<Window>();
        internal void Add(Window window) => Windows.Add(window);
    }

    internal static class Find
    {
        internal static StubWindowStack WindowStack { get; } = new StubWindowStack();
    }

    internal static class Current
    {
        internal static object Game { get; } = new object();
    }

    internal class Dialog_MessageBox : Window
    {
        internal Dialog_MessageBox(
            TaggedString text, TaggedString buttonA, Action actionA, TaggedString buttonB, Action actionB,
            TaggedString title, Action acceptAction = null, Action cancelAction = null)
        {
            Accept = actionA;
            Keep = actionB;
        }

        internal Action Accept { get; }
        internal Action Keep { get; }
    }

}
