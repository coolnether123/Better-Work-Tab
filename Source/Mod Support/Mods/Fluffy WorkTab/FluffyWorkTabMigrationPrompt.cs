using System;
using Better_Work_Tab.Foundation.GameState;
using Better_Work_Tab.UI;
using Better_Work_Tab.UI.Settings;
using UnityEngine;
using Verse;

namespace Better_Work_Tab.ModSupport.Mods.FluffyWorkTab
{
    /// <summary>
    /// Presents a one-time, non-destructive compatibility choice after a Fluffy-aware
    /// colony finishes loading.
    /// </summary>
    internal static class FluffyWorkTabMigrationPrompt
    {
        private static readonly OneTimePromptPresence Presence = new OneTimePromptPresence();

        internal static bool BlocksTutorialPresentation => Presence.IsPending;

        internal static void QueueIfNeeded(
            WorkTabGameRoot root,
            FluffyWorkTabMigrationResult result)
        {
            BetterWorkTabSettings settings = BetterWorkTabMod.Settings;
            // Guarding on the whole pending state, not just the queued flag, also
            // stops a second dialog stacking behind one already on screen: the
            // prompt version is only bumped once the player answers.
            if (Presence.IsPending ||
                settings == null ||
                root?.State?.CompatibilityMigrations == null ||
                !FluffyWorkTabPromptPolicy.ShouldPrompt(
                    result.IsCurrentlyActive,
                    result.HasSaveEvidence,
                    settings.fluffyWorkTabActivePromptVersion,
                    root.State.CompatibilityMigrations.CompatibilityPromptVersion))
            {
                return;
            }

            Presence.Queued = true;
            LongEventHandler.ExecuteWhenFinished(() =>
            {
                Presence.Queued = false;
                if (Find.WindowStack == null ||
                    !ReferenceEquals(WorkTabGameRoots.For(Current.Game), root) ||
                    !FluffyWorkTabPromptPolicy.ShouldPrompt(
                        result.IsCurrentlyActive,
                        result.HasSaveEvidence,
                        settings.fluffyWorkTabActivePromptVersion,
                        root.State.CompatibilityMigrations.CompatibilityPromptVersion))
                {
                    return;
                }

                string promptBodyKey = result.IsCurrentlyActive && result.HasSaveEvidence
                    ? "BWT_FluffyMigration_ActiveAndHistoricalBody"
                    : result.IsCurrentlyActive
                        ? "BWT_FluffyMigration_ActiveBody"
                        : "BWT_FluffyMigration_HistoricalBody";
                Action reviewSettings = () => Resolve(root, result, openSettings: true);
                Action keepCurrentSetup = () => Resolve(root, result, openSettings: false);
                var dialog = new FluffyMigrationDialog(
                    promptBodyKey.Translate(),
                    "BWT_FluffyMigration_ReviewSettings".Translate(),
                    reviewSettings,
                    "BWT_FluffyMigration_KeepSetup".Translate(),
                    keepCurrentSetup,
                    "BWT_FluffyMigration_Title".Translate());
                Find.WindowStack.Add(dialog);
                Presence.Track(dialog);
            });
        }

        private sealed class FluffyMigrationDialog : Dialog_MessageBox
        {
            private readonly string body;
            private readonly string reviewLabel;
            private readonly string keepLabel;

            internal FluffyMigrationDialog(string body, string reviewLabel, Action review,
                string keepLabel, Action keep, string heading)
                : base(body, reviewLabel, review, keepLabel, keep, title: heading
#if !v0_18 && !v0_17 && !v0_16 && !v0_15 && !v0_14 && !v0_13 && !vAlpha4
                    , acceptAction: review, cancelAction: keep
#endif
                )
            {
                this.body = body;
                this.reviewLabel = reviewLabel;
                this.keepLabel = keepLabel;
            }

            public override Vector2 InitialSize
            {
                get
                {
                    const float standardWidth = 520f;
                    const float bodyScrollbarWidth = 16f;
                    const float titleAndButtonsHeight = 82f;
                    GameFont previousFont = Text.Font;
                    Text.Font = GameFont.Small;
                    try
                    {
                        float buttonWidth = Mathf.Max(Text.CalcSize(reviewLabel).x, Text.CalcSize(keepLabel).x) + 26f;
                        float width = Mathf.Min(Mathf.Max(standardWidth, buttonWidth * 2f + Margin * 2f), Verse.UI.screenWidth - 24f);
                        float bodyWidth = Mathf.Max(1f, width - Margin * 2f - bodyScrollbarWidth);
                        float height = Text.CalcHeight(body, bodyWidth) + titleAndButtonsHeight + Margin * 2f + 8f;
                        return new Vector2(width, Mathf.Min(height, Verse.UI.screenHeight - 24f));
                    }
                    finally
                    {
                        Text.Font = previousFont;
                    }
                }
            }
        }

        private static void Resolve(
            WorkTabGameRoot root,
            FluffyWorkTabMigrationResult result,
            bool openSettings)
        {
            Presence.Clear();
            BetterWorkTabSettings settings = BetterWorkTabMod.Settings;
            if (settings == null)
            {
                return;
            }

            if (result.IsCurrentlyActive)
            {
                settings.fluffyWorkTabActivePromptVersion =
                    FluffyWorkTabPromptPolicy.CurrentPromptVersion;
                settings.Write();
                BWTWorkloadSettingsOwnershipPolicy.NotifyGlobalSettingsChanged();
            }

            if (result.HasSaveEvidence)
            {
                root.State.CompatibilityMigrations.CompatibilityPromptVersion =
                    FluffyWorkTabPromptPolicy.CurrentPromptVersion;
            }

            if (!openSettings)
            {
                return;
            }

            settings.settingsViewMode = BetterWorkTabSettings.SettingsViewMode.Advanced;
            BWTSettingsContextFocus.Request(new BWTSettingsFocusRequest(
                "BWT_FluffyMigration_SettingsContext".Translate(),
                "BWT_FluffyMigration_SettingsContextTooltip".Translate(),
                SettingIDs.CompatFluffyWorkTabHeader,
                preferAdvancedView: true,
                settingIds: new[]
                {
                    SettingIDs.CompatFluffyWorkTabHeader,
                    SettingIDs.FluffyStyleFeatures,
                    SettingIDs.FluffyStyleTopButtons,
                    SettingIDs.FluffyStyleStandaloneTopButtons,
                    SettingIDs.FluffyStyleScheduleAssigner,
                    SettingIDs.CompatFluffyWorkTabOwnership,
                    SettingIDs.CompatFluffyWorkTabOwner,
                    SettingIDs.CompatFluffyWorkTabPriorityAuthority,
                    SettingIDs.CompatExternalWorkTabColumns,
                    SettingIDs.SubWorkDrilldownStyle,
                    SettingIDs.UiTimePrioritySchedules,
                    SettingIDs.UiFluffyTimePriorityMirroring
                }));
            BetterWorkTabSettingsWindowService.Open(toggleExisting: false);
        }
    }
}
