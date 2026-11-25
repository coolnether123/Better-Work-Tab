using System;
using Better_Work_Tab.Features.Tutorial;
using Better_Work_Tab.Foundation.GameState;
using Better_Work_Tab.UI;
using Better_Work_Tab.UI.Settings;
using UnityEngine;
using Verse;

namespace Better_Work_Tab.Features.Migration
{
    /// <summary>
    /// Owns the one-time 2.0 upgrade choice shown from a legacy colony's Work tab.
    /// </summary>
    internal static class BWT20UpgradePrompt
    {
        private static readonly OneTimePromptPresence Presence = new OneTimePromptPresence();

        internal static bool BlocksTutorialPresentation => Presence.IsPending;

        internal static void ShowIfNeeded(BetterWorkTabSettings settings)
        {
            IWorkTabWorldSchemaState worldSchema =
                WorkTabGameRoots.For(Current.Game)?.State.WorldSchema;
            if (settings == null ||
                worldSchema == null ||
                Presence.IsPending ||
                !BWT20UpgradePolicy.ShouldOfferUpgrade(
                    settings.v2UpgradePromptPending,
                    worldSchema.Version))
            {
                return;
            }

            var dialog = new UpgradeChoiceDialog(course => Resolve(settings, worldSchema, course));
            Find.WindowStack.Add(dialog);
            Presence.Track(dialog);
        }

        private static void Resolve(
            BetterWorkTabSettings settings,
            IWorkTabWorldSchemaState worldSchema,
            BWTTutorialCourse course)
        {
            Presence.Clear();
            settings.v2UpgradePromptPending = false;
            worldSchema.Version = BWT20UpgradePolicy.CurrentWorldSchemaVersion;
            bool startTutorial = course != BWTTutorialCourse.None;
            if (startTutorial)
            {
                BWT20SettingsMigration.EnablePublic20TutorialFeatures(settings);
                settings.showGeneralTutorial = true;
                settings.tutorialWelcomeCompleted = true;
                settings.selectedTutorialCourse = course;
                settings.tutorialFlowVersion = BWTGeneralTutorial.CurrentFlowVersion;
                settings.activeTutorialLessonId = string.Empty;
                settings.tutorialLessonPhase = 0;
            }

            settings.Write();
            if (startTutorial)
            {
                BWTWorkloadSettingsOwnershipPolicy.NotifyGlobalSettingsChanged();
            }
        }

        internal sealed class UpgradeChoiceDialog : Window
        {
            private const float HeadingHeight = 30f;
            private const float CourseHeight = 26f;
            private const float ButtonHeight = 35f;
            private const float Spacing = 12f;

            private readonly Action<BWTTutorialCourse> resolve;
            private BWTTutorialCourse course = BWTTutorialCourse.WhatsNew20;

            internal UpgradeChoiceDialog(Action<BWTTutorialCourse> resolve)
            {
                this.resolve = resolve;
                forcePause = true;
                absorbInputAroundWindow = true;
            }

            public override Vector2 InitialSize
            {
                get
                {
                    float width = Mathf.Min(560f, Verse.UI.screenWidth - 24f);
                    GameFont previous = Text.Font;
                    Text.Font = GameFont.Small;
                    float bodyHeight = Text.CalcHeight(Body, width - Margin * 2f);
                    Text.Font = previous;
                    float height = Margin * 2f + HeadingHeight + bodyHeight +
                                   CourseHeight * 2f + ButtonHeight + Spacing * 2f;
                    return new Vector2(width, height);
                }
            }

            private static string Body => "BWT_Upgrade20_PromptBody".Translate().ToString();

            public override void DoWindowContents(Rect inRect)
            {
                Text.Font = GameFont.Medium;
                Widgets.Label(new Rect(0f, 0f, inRect.width, HeadingHeight),
                    "BWT_Upgrade20_PromptTitle".Translate().ToString());
                Text.Font = GameFont.Small;
                float bodyHeight = Text.CalcHeight(Body, inRect.width);
                Widgets.Label(new Rect(0f, HeadingHeight, inRect.width, bodyHeight), Body);

                float courseY = HeadingHeight + bodyHeight + Spacing;
                DrawCourse(new Rect(0f, courseY, inRect.width, CourseHeight), BWTTutorialCourse.WhatsNew20);
                DrawCourse(new Rect(0f, courseY + CourseHeight, inRect.width, CourseHeight), BWTTutorialCourse.Full);

                float buttonWidth = (inRect.width - Spacing) / 2f;
                float buttonY = inRect.height - ButtonHeight;
                if (Widgets.ButtonText(new Rect(0f, buttonY, buttonWidth, ButtonHeight),
                        "BWT_Upgrade20_KeepSettings".Translate().ToString()))
                {
                    Finish(BWTTutorialCourse.None);
                }
                else if (Widgets.ButtonText(new Rect(buttonWidth + Spacing, buttonY, buttonWidth, ButtonHeight),
                             "BWT_Upgrade20_StartTutorial".Translate().ToString()))
                {
                    Finish(course);
                }
            }

            public override void OnAcceptKeyPressed()
            {
                Event.current?.Use();
                Finish(course);
            }

            public override void OnCancelKeyPressed()
            {
                Event.current?.Use();
                Finish(BWTTutorialCourse.None);
            }

            private void DrawCourse(Rect rect, BWTTutorialCourse choice)
            {
                string label = BWTGeneralTutorial.WelcomeCourseLabel(choice, BWTTutorialCourse.WhatsNew20);
                if (Widgets.RadioButtonLabeled(rect, label, course == choice))
                {
                    course = choice;
                }
            }

            private void Finish(BWTTutorialCourse choice)
            {
                resolve(choice);
                Close();
            }
        }
    }
}
