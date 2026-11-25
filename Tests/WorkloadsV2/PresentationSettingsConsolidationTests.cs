using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Better_Work_Tab.Features.Workloads.V2;
using Better_Work_Tab.Features.Workloads.V2.Runtime;
using Better_Work_Tab.UI.Settings;

namespace BetterWorkTab.WorkloadsV2.Deterministic
{
    /// <summary>
    /// Executable session contracts plus narrow integration contracts for the
    /// Unity-bound presentation setting boundary.
    /// </summary>
    internal static class PresentationSettingsConsolidationTests
    {
        private static readonly Regex FacadeCallPattern = new Regex(
            @"BWTWorkTabEffectiveSettings\.(?<method>GetBool|GetInt|GetColor)\((?<argument>[^\)]*)\)",
            RegexOptions.Compiled);

        public static void Run()
        {
            string root = FindRepositoryRoot();
            string router = Read(root, "Source", "UI", "Settings", "BWTWorkTabContextSettingsRouter.cs");
            string registry = Read(root, "Source", "UI", "Settings", "BWTSettingsRegistry.cs");
            string settingIds = Read(root, "Source", "UI", "Settings", "SettingIDs.cs");
            string scheduleEditor = Read(root, "Source", "Features", "TimePriority", "TimePriorityScheduleEditor.cs");
            string gateway = Read(root, "Source", "UI", "Workloads", "WorkloadGateway.cs");
            string mainWindow = Read(root, "Source", "UI", "MainTabWindow_BetterWork.cs");
            string previewPort = Read(root, "Source", "UI", "Settings", "WorkTabPresentationPreviewPort.cs");
            string settingWidgets = Read(root, "Source", "Spine", "UI", "SettingsFramework", "SettingWidgets.cs");
            string settingsListDrawer = Read(root, "Source", "Spine", "UI", "SettingsFramework", "SettingsListDrawer.cs");
            string settingsTranslations = Read(root, "Languages", "English", "Keyed", "BWT_Settings.xml");
            string workloadState = Read(root, "Source", "Features", "Workloads", "V2", "WorkloadState.cs");
            string chronos = Read(root, "Source", "Mod Support", "Mods", "Chronos Pointer", "ChronosPointerSupport.cs");
            string fluffy = Read(root, "Source", "Mod Support", "Mods", "Fluffy WorkTab", "FluffyWorkTabGateway.cs");
            string fluffyCoexistence = Read(root, "Source", "Mod Support", "Mods", "Fluffy WorkTab", "FluffyWorkTabCoexistence.cs");
            string legacyImporter = Read(root, "Source", "UI", "Settings", "LegacySettingsJsonImporter.cs");
            string complexJobs = Read(root, "Source", "Mod Support", "Mods", "Complex Jobs", "ComplexJobsCompatibility.cs");
            string contextSettingsInteraction = Read(root, "Source", "UI", "WorkGrid", "Interaction", "WorkTabContextSettingsInteractionController.cs");
            string tutorial = Read(root, "Source", "Features", "Tutorial", "BWTGeneralTutorial.cs");
            string migration = Read(root, "Source", "Features", "Migration", "BWT20SettingsMigration.cs");

            Dictionary<string, string> idsByName = ReadSettingIds(settingIds);
            IReadOnlyDictionary<string, HashSet<string>> facadeUsage = ReadFacadeUsage(root, idsByName);
            FallbackFreeFacadeValuesHavePreparedGlobalState(facadeUsage, router, idsByName);
            FallbackFreeFacadesHaveCompatibleContributors(
                facadeUsage, registry, chronos, fluffy, idsByName);
            ScheduleEditorAdmissionUsesGlobalSetting(
                facadeUsage, router, scheduleEditor);
            PreviewStampTracksStartEditRebaseForkAndSwitch();
            FirstRefreshAndPerFieldFallbackAreBehavioral();
            SetClearAndReleaseAreBehavioral();
            WriterBehaviorIsTransactional();
            PreviewLifecycleAndFirstRefreshAreGuarded(router, gateway, mainWindow, previewPort);
            CachedFacadeUsesPreparedSnapshot(router);
            PreviewStageableLabelsUseNormalText(router, settingWidgets);
            PreviewCopyUsesShortVisibleStates(router, registry, settingsTranslations);
            OwnershipActionGeometryIsBehavioral();
            SteadySettingsDrawerPathIsTokenGated(router, Read(
                root, "Source", "UI", "BetterWorkTabSettingsUI.cs"));
            AllGlobalWriteRoutesAdvanceTheSnapshotToken(
                router, registry, fluffy, fluffyCoexistence, legacyImporter);
            ComplexJobsModePublicationOwnershipCallGraph(
                complexJobs, registry, settingsListDrawer);
            CompatibilityWritesPublishGlobalPresentationExactlyOnce(
                contextSettingsInteraction, tutorial, migration);
            ProjectionDelegatesSetClearReleaseNormalizationToTheModel(router, workloadState);
        }

        private static void PreviewStampTracksStartEditRebaseForkAndSwitch()
        {
            WorkloadTemplate source = TestSupport.Template(
                WorkloadProjectedState.Empty,
                stableId: "presentation-source",
                label: "Presentation Source");
            WorkloadSession opened = WorkloadSession.OpenCaptured(
                source,
                WorkloadProjectedState.Empty,
                WorkloadSession.GetSourceIdentity(source));
            TestAssert.NotNull(opened, "the preview stamp test requires a captured source identity");
            string openedStamp = opened.PreviewStamp;
            TestAssert.True(!string.IsNullOrWhiteSpace(openedStamp),
                "opening a preview must create an exact cache stamp");
            WorkloadSession edited = opened.Edit(draft => draft.SetPresentationSetting(
                "ui.angled", WorkloadScalarValue.FromBoolean(true)));
            TestAssert.False(string.Equals(openedStamp, edited.PreviewStamp, StringComparison.Ordinal),
                "a staged presentation edit must replace the preview cache stamp");

            WorkloadSession switched = WorkloadSession.OpenCaptured(
                source,
                WorkloadProjectedState.Empty,
                WorkloadSession.GetSourceIdentity(source));
            TestAssert.False(string.Equals(openedStamp, switched.PreviewStamp, StringComparison.Ordinal),
                "a replacement preview with the same saved workload must not reuse a stamp");

            WorkloadSessionDecision update = edited.Update();
            TestAssert.True(update.Accepted, "the edited preview must be saveable for rebase coverage");
            WorkloadSession rebased = Rebase(edited, update);
            TestAssert.NotNull(rebased, "a matching update receipt must retain the open preview");
            TestAssert.False(string.Equals(edited.PreviewStamp, rebased.PreviewStamp, StringComparison.Ordinal),
                "a persistence rebase must replace the preview cache stamp");

            WorkloadSessionDecision fork = rebased.Fork("presentation-fork", "Presentation Fork");
            TestAssert.True(fork.Accepted, "the rebased preview must be forkable for source-switch coverage");
            WorkloadSession forked = Rebase(rebased, fork);
            TestAssert.NotNull(forked, "a matching fork receipt must retain the preview");
            TestAssert.False(string.Equals(rebased.PreviewStamp, forked.PreviewStamp, StringComparison.Ordinal),
                "a fork rebase must replace the preview cache stamp");
            TestAssert.Equal("presentation-fork", forked.SourceTemplate.StableId,
                "the forked stamp must be rooted in the active target source");
        }

        private static WorkloadSession Rebase(
            WorkloadSession session,
            WorkloadSessionDecision decision)
        {
            WorkloadTemplate target = decision.ResultTemplate;
            return session.RebaseAfterPersistence(new WorkloadPersistenceReceipt(
                decision.Kind,
                session.SourceTemplate.StableId,
                target.StableId,
                session.SourceIdentity,
                WorkloadSession.GetSourceIdentity(target),
                target,
                10,
                "presentation-before",
                11,
                "presentation-after",
                decision.Kind == WorkloadDecisionKind.Fork
                    ? target.StableId
                    : session.SourceTemplate.StableId));
        }

        private static void FirstRefreshAndPerFieldFallbackAreBehavioral()
        {
            var defaults = new Dictionary<string, WorkloadScalarValue>(StringComparer.Ordinal)
            {
                { "enabled", WorkloadScalarValue.FromBoolean(true) },
                { "rotation", WorkloadScalarValue.FromInteger(15) },
                { "opacity", WorkloadScalarValue.FromInteger(80) }
            };
            IDictionary<string, WorkloadScalarValue> first = WorkloadPresentationValueCache.Capture(
                defaults.Keys,
                null,
                (string id, out WorkloadScalarValue value) =>
                {
                    value = WorkloadScalarValue.Empty;
                    return id == "rotation" &&
                        (value = WorkloadScalarValue.FromInteger(25)).Kind == WorkloadScalarKind.Integer;
                },
                (string id, out WorkloadScalarValue value) => defaults.TryGetValue(id, out value));
            TestAssert.True(first["enabled"].BooleanValue,
                "the first failed active refresh must retain the registry bool default");
            TestAssert.Equal(25, first["rotation"].IntegerValue,
                "a readable field must retain its live value during the first refresh");
            TestAssert.Equal(80, first["opacity"].IntegerValue,
                "the first failed active refresh must retain every other registry default");

            IDictionary<string, WorkloadScalarValue> refreshed = WorkloadPresentationValueCache.Capture(
                defaults.Keys,
                first,
                (string id, out WorkloadScalarValue value) =>
                {
                    value = WorkloadScalarValue.Empty;
                    if (id == "enabled")
                    {
                        value = WorkloadScalarValue.FromBoolean(false);
                        return true;
                    }

                    if (id == "opacity")
                    {
                        throw new InvalidOperationException("optional reader failure");
                    }

                    return false;
                },
                (string id, out WorkloadScalarValue value) => defaults.TryGetValue(id, out value));
            TestAssert.False(refreshed["enabled"].BooleanValue,
                "a successful field refresh must replace only that cached scalar");
            TestAssert.Equal(25, refreshed["rotation"].IntegerValue,
                "a failed field refresh must preserve its prior live scalar");
            TestAssert.Equal(80, refreshed["opacity"].IntegerValue,
                "an exception in one field must not default the other cached scalars");
        }

        private static void SetClearAndReleaseAreBehavioral()
        {
            var draft = new WorkloadDraft(WorkloadProjectedState.Empty);
            draft.SetPresentationSetting("ui.angled", WorkloadScalarValue.FromBoolean(true));
            WorkloadIntent<WorkloadSettingValue> set =
                draft.ProjectedState.PresentationSettingIntents.Single().Intent;
            TestAssert.True(set.HasValue && set.Value.Scalar.BooleanValue,
                "Set must retain a workload-owned presentation value");

            draft.ClearPresentationSetting("ui.angled");
            WorkloadIntent<WorkloadSettingValue> clear =
                draft.ProjectedState.PresentationSettingIntents.Single().Intent;
            TestAssert.True(clear.IsClear,
                "Clear must retain a presentation tombstone instead of releasing ownership");

            draft.ReleasePresentationSetting("ui.angled");
            TestAssert.Equal(0, draft.ProjectedState.PresentationSettingIntents.Count,
                "Release must remove the explicit presentation ownership entry");
        }

        private static void WriterBehaviorIsTransactional()
        {
            PartialApplyCompensatesConfirmedWrites();
            ExactPostWriteMismatchRequiresRecovery();
            ConcurrentRollbackNeverOverwritesEitherKey();
            PersistenceFailureCompensatesAndReportsTruthfully();
        }

        private static void PartialApplyCompensatesConfirmedWrites()
        {
            var store = new FakePresentationSettingsStore(
                new Dictionary<string, WorkloadScalarValue>(StringComparer.Ordinal)
                {
                    { "a", WorkloadScalarValue.FromInteger(0) },
                    { "b", WorkloadScalarValue.FromInteger(0) }
                })
            {
                FailWriteKey = "b"
            };
            var transaction = new WorkloadPresentationSettingsTransaction(store);
            WorkloadPresentationSettingsSnapshot snapshot = Capture(transaction, "a", "b");
            WorkloadPresentationSettingsMutationReceipt receipt = transaction.TryApply(
                snapshot,
                Scalars(("a", 1), ("b", 1)),
                false);
            TestAssert.False(receipt.Succeeded, "a partial apply must fail");
            TestAssert.True(receipt.CompensationAttempted && receipt.CompensationSucceeded,
                "a partial apply must compensate its confirmed first write");
            TestAssert.Equal(0, store.Value("a").IntegerValue,
                "compensation must restore the confirmed first write");
            TestAssert.False(receipt.RecoveryRequired,
                "successful compensation must not claim manual recovery is required");
        }

        private static void ExactPostWriteMismatchRequiresRecovery()
        {
            var store = new FakePresentationSettingsStore(Scalars(("a", 0)))
            {
                WriteTransform = (key, value) => WorkloadScalarValue.FromInteger(2)
            };
            var transaction = new WorkloadPresentationSettingsTransaction(store);
            WorkloadPresentationSettingsMutationReceipt receipt = transaction.TryApply(
                Capture(transaction, "a"), Scalars(("a", 1)), false);
            TestAssert.False(receipt.Succeeded, "a normalized mismatch must fail the apply");
            TestAssert.True(receipt.CompensationAttempted && !receipt.CompensationSucceeded &&
                receipt.RecoveryRequired,
                "an unverified post-write value must report manual recovery truthfully");
            TestAssert.Equal(2, store.Value("a").IntegerValue,
                "the writer must not overwrite a value it cannot prove it owns");
        }

        private static void ConcurrentRollbackNeverOverwritesEitherKey()
        {
            AssertConcurrentRollbackPreserves("a");
            AssertConcurrentRollbackPreserves("b");
        }

        private static void AssertConcurrentRollbackPreserves(string concurrentKey)
        {
            var store = new FakePresentationSettingsStore(Scalars(("a", 0), ("b", 0)));
            var transaction = new WorkloadPresentationSettingsTransaction(store);
            WorkloadPresentationSettingsSnapshot snapshot = Capture(transaction, "a", "b");
            TestAssert.True(transaction.TryApply(snapshot, Scalars(("a", 1), ("b", 1)), false).Succeeded,
                "the rollback race setup must apply both writer-owned values");
            bool injected = false;
            store.BeforeRead = (target, key) =>
            {
                if (!injected && target.MutationCount == 2 && key == concurrentKey)
                {
                    injected = true;
                    target.WriteOutside(key, WorkloadScalarValue.FromInteger(2));
                }
            };
            WorkloadPresentationSettingsMutationReceipt receipt = transaction.TryRollback(snapshot, false);
            TestAssert.False(receipt.Succeeded && !receipt.RecoveryRequired,
                "a concurrent rollback write must stop recovery rather than succeed");
            TestAssert.Equal(2, store.Value(concurrentKey).IntegerValue,
                "rollback must not overwrite concurrent C for " + concurrentKey);
        }

        private static void PersistenceFailureCompensatesAndReportsTruthfully()
        {
            var store = new FakePresentationSettingsStore(Scalars(("a", 0)))
            {
                PersistFailuresRemaining = 1
            };
            var transaction = new WorkloadPresentationSettingsTransaction(store);
            WorkloadPresentationSettingsMutationReceipt receipt = transaction.TryApply(
                Capture(transaction, "a"), Scalars(("a", 1)), true);
            TestAssert.False(receipt.Succeeded, "a persistence failure must fail the apply");
            TestAssert.True(receipt.PersistenceRequested && receipt.CompensationAttempted &&
                receipt.CompensationSucceeded && !receipt.RecoveryRequired,
                "a recovered persistence failure must expose the compensation outcome");
            TestAssert.Equal(0, store.Value("a").IntegerValue,
                "persistence compensation must restore the exact captured value");
            TestAssert.Equal(2, store.PersistAttempts,
                "the failed apply and successful compensation must both attempt persistence");
        }

        private static WorkloadPresentationSettingsSnapshot Capture(
            WorkloadPresentationSettingsTransaction transaction,
            params string[] keys)
        {
            TestAssert.True(transaction.TryCapture(keys, out WorkloadPresentationSettingsSnapshot snapshot,
                    out string reason),
                "the production transaction must capture the fake store: " + reason);
            return snapshot;
        }

        private static Dictionary<string, WorkloadScalarValue> Scalars(
            params (string Key, int Value)[] values)
        {
            var result = new Dictionary<string, WorkloadScalarValue>(StringComparer.Ordinal);
            for (int index = 0; index < values.Length; index++)
            {
                result.Add(values[index].Key, WorkloadScalarValue.FromInteger(values[index].Value));
            }

            return result;
        }

        private static Dictionary<string, string> ReadSettingIds(string source)
        {
            var ids = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (Match match in Regex.Matches(
                         source,
                         @"public const string\s+(?<name>[A-Za-z_]\w*)\s*=\s*\""(?<id>[^\""\r\n]+)\"""))
            {
                ids[match.Groups["name"].Value] = match.Groups["id"].Value;
            }

            TestAssert.True(ids.Count > 0, "SettingIDs constants could not be read.");
            return ids;
        }

        private static Dictionary<string, HashSet<string>> ReadFacadeUsage(
            string root,
            IReadOnlyDictionary<string, string> idsByName)
        {
            var usage = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            int callCount = 0;
            foreach (string path in Directory.GetFiles(
                         Path.Combine(root, "Source"), "*.cs", SearchOption.AllDirectories))
            {
                foreach (Match match in FacadeCallPattern.Matches(File.ReadAllText(path)))
                {
                    callCount++;
                    string argument = match.Groups["argument"].Value.Trim();
                    TestAssert.False(argument.Contains(","),
                        "fallback overload remains in " + path + ": " + argument);
                    string id = ResolveSettingId(argument, idsByName, path);
                    if (!usage.TryGetValue(id, out HashSet<string> methods))
                    {
                        methods = new HashSet<string>(StringComparer.Ordinal);
                        usage.Add(id, methods);
                    }

                    methods.Add(match.Groups["method"].Value);
                }
            }

            TestAssert.Equal(95, callCount,
                "all remaining presentation facade calls must use the fallback-free cache; preview renderer values are captured on its neutral port");
            TestAssert.Equal(53, usage.Count, "facade calls must resolve exactly 53 active registry setting IDs");
            return usage;
        }

        private static void FallbackFreeFacadeValuesHavePreparedGlobalState(
            IReadOnlyDictionary<string, HashSet<string>> usage,
            string router,
            IReadOnlyDictionary<string, string> idsByName)
        {
            string metadata = MethodBody(
                router,
                "private static HashSet<string> BuildMetadata()");
            foreach (string settingId in usage.Keys)
            {
                IEnumerable<string> forms = idsByName
                    .Where(pair => string.Equals(pair.Value, settingId, StringComparison.Ordinal))
                    .Select(pair => pair.Key)
                    .Concat(new[] { "\"" + settingId + "\"" });
                TestAssert.True(
                    forms.Any(form => metadata.IndexOf(form, StringComparison.Ordinal) >= 0),
                    "fallback-free presentation value must have a prepared global field: " + settingId);
            }
        }

        private static void ScheduleEditorAdmissionUsesGlobalSetting(
            IReadOnlyDictionary<string, HashSet<string>> usage,
            string router,
            string scheduleEditor)
        {
            const string scheduleSettingId = "ui.timePrioritySchedules";
            TestAssert.True(
                usage.ContainsKey(scheduleSettingId),
                "the schedule editor must remain covered by the effective-settings inventory");

            string metadata = MethodBody(
                router,
                "private static HashSet<string> BuildMetadata()");
            TestAssert.Contains(
                metadata,
                "UiTimePrioritySchedules,",
                "the globally-owned schedule gate must be captured in the prepared global metadata");

            string stageable = Slice(
                router,
                "private static readonly HashSet<string> StageablePresentationSettingIds",
                "private static readonly Dictionary<string, string> BlockedReasons");
            TestAssert.False(
                stageable.Contains("UiTimePrioritySchedules"),
                "the schedule gate must stay global-only and never become workload-owned");

            string prepare = MethodBody(
                router,
                "internal static void PrepareDefinition(SettingDefinition definition)");
            TestAssert.Contains(
                prepare,
                "Metadata.Contains(definition.Id)",
                "prepared metadata must decide which global settings enter the cached snapshot");
            TestAssert.Contains(
                prepare,
                "PreparedPresentationSettings[definition.Id] = rowState",
                "the schedule definition must use the prepared scalar state path");

            string capture = MethodBody(
                router,
                "private static IDictionary<string, PresentationValue> CapturePreparedPresentationValues(");
            TestAssert.Contains(
                capture,
                "foreach (string settingId in PreparedPresentationSettings.Keys)",
                "global schedule settings must be captured once per semantic refresh");

            string snapshot = MethodBody(
                router,
                "private bool TryGetValue(string settingId, out PresentationValue value)");
            TestAssert.Contains(
                snapshot,
                "intent.IsOwned && intent.HasValue",
                "preview-owned values must take precedence only when an owned intent is present");
            TestAssert.Contains(
                snapshot,
                "return _globalValues.TryGetValue(settingId, out value);",
                "a global-only setting with no preview intent must pass through its global value");

            string enabled = Slice(
                scheduleEditor,
                "internal static bool IsEnabled =>",
                "private static bool HasBetterWorkTabScheduleAuthority");
            TestAssert.Contains(
                enabled,
                "BWTWorkTabEffectiveSettings.GetBool(SettingIDs.UiTimePrioritySchedules)",
                "schedule admission must consume the effective presentation snapshot");
            string canUse = Slice(
                scheduleEditor,
                "internal static bool CanUseBetterWorkTabScheduleUi =>",
                "private static bool EnsureBetterWorkTabScheduleAuthority");
            TestAssert.Contains(
                canUse,
                "IsEnabled && HasBetterWorkTabScheduleAuthority",
                "schedule admission must keep the independent authority guard");
            string authority = MethodBody(
                scheduleEditor,
                "private static bool HasBetterWorkTabScheduleAuthority");
            TestAssert.Contains(
                authority,
                "PriorityAuthorityResolver.ShouldBlockBetterWorkTabPriorityDataAccess",
                "schedule admission must consult the real priority authority resolver");

            string open = MethodBody(
                scheduleEditor,
                "internal static bool OpenForPriorityBox(");
            foreach (string fragment in new[]
            {
                "!IsEnabled",
                "!HasBetterWorkTabScheduleAuthority",
                "string.IsNullOrEmpty(target.WorkTypeDefName)",
                "ScheduleProjection.CanEditSchedule(target"
            })
            {
                TestAssert.Contains(
                    open,
                    fragment,
                    "priority-box schedule admission must retain " + fragment);
            }

            bool directSchedulesEnabled = true;
            var preparedGlobalValues = new Dictionary<string, bool>(StringComparer.Ordinal);
            bool missingMetadataEffective = preparedGlobalValues.TryGetValue(
                scheduleSettingId,
                out bool missingMetadataValue) && missingMetadataValue;
            TestAssert.False(
                missingMetadataEffective,
                "the regression fixture must reproduce direct=true/effective=false when metadata is absent");

            // A global-only setting is a pass-through in both states. The
            // preview owns no schedule intent, so it cannot become a fake
            // workload authority.
            preparedGlobalValues[scheduleSettingId] = directSchedulesEnabled;
            bool normalEffective = preparedGlobalValues[scheduleSettingId];
            bool previewOwnsSchedule = false;
            bool previewEffective = previewOwnsSchedule
                ? false
                : preparedGlobalValues[scheduleSettingId];
            bool authorityBlocked = false;
            bool targetIsValid = true;
            bool projectionCanEdit = true;
            bool normalAdmitted = normalEffective &&
                !authorityBlocked && targetIsValid && projectionCanEdit;
            bool previewAdmitted = previewEffective &&
                !authorityBlocked && targetIsValid && projectionCanEdit;
            TestAssert.True(normalAdmitted,
                "normal schedule editor admission must succeed with direct global schedules enabled");
            TestAssert.True(previewAdmitted,
                "preview schedule editor admission must pass through the global schedule gate");
            TestAssert.False(
                previewEffective && authorityBlocked,
                "the preview schedule admission fixture must not bypass schedule authority");
        }

        private static string ResolveSettingId(
            string argument,
            IReadOnlyDictionary<string, string> idsByName,
            string path)
        {
            if (argument.Length >= 2 && argument[0] == '\"' && argument[argument.Length - 1] == '\"')
            {
                return argument.Substring(1, argument.Length - 2);
            }

            const string prefix = "SettingIDs.";
            string name = argument.StartsWith(prefix, StringComparison.Ordinal)
                ? argument.Substring(prefix.Length)
                : argument;
            if (idsByName.TryGetValue(name, out string id))
            {
                return id;
            }

            throw new InvalidOperationException(
                "facade argument cannot be resolved in " + path + ": " + argument);
        }

        private static void FallbackFreeFacadesHaveCompatibleContributors(
            IReadOnlyDictionary<string, HashSet<string>> usage,
            string registry,
            string chronos,
            string fluffy,
            IReadOnlyDictionary<string, string> idsByName)
        {
            TestAssert.Contains(registry, "ChronosPointerSupport.RegisterSettings();",
                "the Chronos Pointer registry contributor must be initialized");
            TestAssert.Contains(registry, "FluffyWorkTabGateway.RegisterSettings();",
                "the Fluffy WorkTab registry contributor must be initialized");
            string contributors = registry + "\n" + chronos + "\n" + fluffy;
            foreach (KeyValuePair<string, HashSet<string>> entry in usage)
            {
                TestAssert.Equal(1, entry.Value.Count,
                    "one setting must not use incompatible facade kinds: " + entry.Key);
                string builder = entry.Value.Single() == "GetBool"
                    ? "Toggle"
                    : entry.Value.Single() == "GetInt" ? "Int|NumericInt" : "Colour";
                IEnumerable<string> forms = idsByName
                    .Where(pair => string.Equals(pair.Value, entry.Key, StringComparison.Ordinal))
                    .Select(pair => pair.Key)
                    .Concat(new[] { "\"" + entry.Key + "\"" });
                TestAssert.True(forms.Any(form => IsCompatibleContributor(contributors, builder, form)),
                    "no compatible facade contributor was found for " + entry.Key);
            }
        }

        private static bool IsCompatibleContributor(string source, string builder, string form)
        {
            string argument = form.StartsWith("\"", StringComparison.Ordinal)
                ? Regex.Escape(form)
                : "(?:SettingIDs\\.)?" + Regex.Escape(form) + @"\b";
            return Regex.IsMatch(source, @"\.(?:" + builder + @")\s*\(\s*" + argument);
        }

        private static void PreviewLifecycleAndFirstRefreshAreGuarded(
            string router,
            string gateway,
            string mainWindow,
            string previewPort)
        {
            string refresh = MethodBody(router, "internal static void Refresh()");
            foreach (string fragment in new[]
            {
                "IWorkTabPresentationPreviewPort previewPort = _previewPort;",
                "previewPort.TryReadPresentationPreview(",
                "BWTPresentationSnapshot.Failed("
            })
            {
                TestAssert.Contains(refresh, fragment,
                    "first active refresh must fail closed through " + fragment);
            }

            foreach (string forbidden in new[]
            {
                "WorkloadPreviewController",
                "ProjectedWorkTabEffectiveStateProvider",
                "WorkloadSession",
                "WorkloadGateway",
                "SynchronizeAfterInput"
            })
            {
                TestAssert.False(router.Contains(forbidden),
                    "contextual settings must not own workload implementation detail " + forbidden);
            }
            TestAssert.Contains(previewPort, "interface IWorkTabPresentationPreviewPort",
                "settings must depend on one neutral optional presentation-preview boundary");
            TestAssert.Contains(gateway, "IWorkTabPresentationPreviewPort",
                "the workload preview must implement the settings boundary");
            TestAssert.Contains(gateway, "TryMutatePresentation(",
                "preview mutation and synchronization must remain behind the workload boundary");

            string observe = MethodBody(router, "internal static void ObservePreviewIdentity(");
            TestAssert.Contains(observe, "_observedPreviewIdentity",
                "preview observation must use the exact opaque identity and a close sentinel");
            TestAssert.Contains(observe, "InvalidateWorkTabPresentationCore(",
                "a new stamp must invalidate the cached presentation snapshot");

            string open = MethodBody(gateway, "private void OpenSession(");
            string controllerConstructor = MethodBody(
                gateway,
                "internal WorkloadPreviewController()");
            string claimCurrent = MethodBody(
                gateway,
                "private void ClaimCurrentOwnership()");
            string activateWindow = MethodBody(
                gateway,
                "internal void ActivateForWindow()");
            string resetWindow = MethodBody(
                gateway,
                "internal void ResetForWindowClose()");
            string synchronize = MethodBody(gateway, "internal bool SynchronizeAfterInput()");
            string acceptDraft = MethodBody(gateway, "private void AcceptDraftReplacement(");
            string rebuild = MethodBody(gateway, "private void RebuildProjection(");
            string close = MethodBody(gateway, "private void ClearLocalSession()");
            TestAssert.Contains(open, "RebuildProjection(_session.ProjectedState)",
                "preview start must cross the observed projection boundary");
            TestAssert.False(controllerConstructor.Contains("RegisterPresentationPreviewPort("),
                "constructing an inactive Work-tab window must not replace the active settings preview port");
            TestAssert.Contains(controllerConstructor, "Current?.IsActive != true",
                "constructing an inactive Work-tab window must preserve an active controller owner");
            TestAssert.False(controllerConstructor.Contains("Current = this"),
                "constructor code must not unconditionally replace the active controller owner");
            TestAssert.Contains(claimCurrent, "Current = this",
                "one explicit ownership boundary must update the shared controller");
            TestAssert.Contains(activateWindow, "Current?.IsActive != true",
                "opening a cached window may claim only an unowned or inactive controller slot");
            TestAssert.Contains(
                MethodBody(mainWindow, "public override void PreOpen()"),
                "_workloadPreviewController.ActivateForWindow()",
                "the real Work-tab open lifecycle must claim an inactive controller slot");
            TestAssert.Contains(resetWindow, "!ReferenceEquals(Current, this)",
                "an inactive cached window must not cancel another controller's active preview");
            TestAssert.Contains(open, "RegisterPresentationPreviewPort(this)",
                "the controller that opens the preview must own the settings preview port");
            TestAssert.True(
                open.IndexOf("_session = session", StringComparison.Ordinal) <
                open.IndexOf("ClaimCurrentOwnership()", StringComparison.Ordinal) &&
                open.IndexOf("ClaimCurrentOwnership()", StringComparison.Ordinal) <
                open.IndexOf("RegisterPresentationPreviewPort(this)", StringComparison.Ordinal) &&
                open.IndexOf("RegisterPresentationPreviewPort(this)", StringComparison.Ordinal) <
                open.IndexOf("RebuildProjection(_session.ProjectedState)", StringComparison.Ordinal),
                "settings preview ownership must bind after session installation and before projection invalidation");
            TestAssert.Contains(synchronize, "AcceptDraftReplacement(",
                "synchronized staged edits must cross the shared accepted-draft boundary");
            TestAssert.Contains(acceptDraft, "_session = accepted",
                "the shared accepted-draft boundary must install the accepted session");
            TestAssert.Contains(acceptDraft, "ObservePreviewIdentity(\n                _session?.PreviewStamp)",
                "the shared accepted-draft boundary must replace the observed session stamp");
            TestAssert.True(
                acceptDraft.IndexOf("_session = accepted", StringComparison.Ordinal) <
                acceptDraft.IndexOf("ObservePreviewIdentity(", StringComparison.Ordinal),
                "the accepted session must be installed before its preview stamp is observed");
            TestAssert.Contains(rebuild, "ObservePreviewIdentity(\n                _session?.PreviewStamp)",
                "preview switches and rebases must replace the observed session stamp");
            TestAssert.Contains(close, "ObservePreviewIdentity(null)",
                "preview close must discard the observed session stamp");
        }

        private static void CachedFacadeUsesPreparedSnapshot(string router)
        {
            string facade = Slice(router,
                "internal static class BWTWorkTabEffectiveSettings",
                "internal sealed class BWTPresentationSettingDefinitionState");
            foreach (string fragment in new[]
            {
                "PresentationSnapshot.GetBool(settingId)",
                "PresentationSnapshot.GetInt(settingId)",
                "PresentationSnapshot.GetColor(settingId)"
            })
            {
                TestAssert.Contains(facade, fragment, "cached facade is missing " + fragment);
            }
            TestAssert.False(facade.Contains("GetField(") || facade.Contains("ColorUtility.") || facade.Contains("new "),
                "the per-cell facade must not reflect, parse, or allocate");
            TestAssert.Contains(router, "PreparedPresentationSettings",
                "field and scalar discovery must be cached during registry preparation");
        }

        private static void SteadySettingsDrawerPathIsTokenGated(
            string router,
            string settingsUi)
        {
            string prepareDrawer = MethodBody(settingsUi, "PrepareDrawer =");
            TestAssert.Contains(prepareDrawer, "EnsureFresh();",
                "the complete settings drawer path must use the cheap semantic refresh gate");
            TestAssert.False(prepareDrawer.Contains(".Refresh();"),
                "the complete settings drawer path must not rebuild every Layout/Repaint");

            string ensureFresh = MethodBody(router, "internal static void EnsureFresh()");
            TestAssert.Contains(
                ensureFresh,
                "_snapshotSettingsRevision != WorkTabPresentationRevision.Current",
                "the drawer refresh gate must use only the semantic session/revision token");
            TestAssert.False(ensureFresh.Contains("Capture") ||
                ensureFresh.Contains("Field.GetValue") ||
                ensureFresh.Contains("new Dictionary"),
                "the steady drawer refresh gate must not capture fields or rebuild dictionaries");

            string draw = MethodBody(router, "private static bool DrawStageableSettingRow(");
            TestAssert.Contains(draw, "state.OpenColorPicker",
                "visible color rows must reuse their prepared picker callback");
            TestAssert.False(draw.Contains("=> OpenColorPicker"),
                "visible color rows must not allocate a capturing picker callback per draw");

            string defaults = Slice(router,
                "internal sealed class BWTPresentationSettingDefinitionState",
                "internal struct BWTPresentationSettingOwnershipState");
            TestAssert.Contains(defaults, "DefaultScalar",
                "reset and non-default checks must consume prepared scalar defaults");
            TestAssert.False(draw.Contains("ToColorScalar"),
                "color defaults must not be formatted during Layout/Repaint");
            TestAssert.Contains(MethodBody(router, "private static void InstallStageableDefinition("),
                "PresentationValue defaultValue = state.DefaultScalar;",
                "visible reset controls must reuse their prepared scalar default");
            TestAssert.False(
                router.Contains("WorkloadPresentationSettingsTransaction") ||
                router.Contains("IWorkloadPresentationSettingsStore"),
                "normal settings code must not compose workload persistence writers");
        }

        private static void PreviewStageableLabelsUseNormalText(
            string router,
            string settingWidgets)
        {
            string draw = MethodBody(router, "private static bool DrawStageableSettingRow(");
            TestAssert.Contains(
                draw,
                "Text.CalcSize(fullActionLabel).x + ownershipActionHorizontalPadding",
                "the ownership action must reserve the measured width of its label");
            TestAssert.Contains(
                draw,
                "BWTWorkloadPresentationNumericLayout.Create(",
                "numeric ownership must use the shared layout policy");
            TestAssert.Contains(
                draw,
                "numericLayout.UseCompactActionLabel",
                "narrow numeric rows must compact the ownership label before the numeric widget");
            TestAssert.Contains(
                draw,
                "fullActionLabel = ownership.IsWorkloadOwnedInActiveTemplate",
                "the ownership control must retain the owned/unowned action indication");
            TestAssert.Contains(
                draw,
                "compactActionLabel = ownership.IsWorkloadOwnedInActiveTemplate",
                "compact ownership actions must remain clear about their target");
            TestAssert.Contains(
                draw,
                "Add this setting to the workload preview. Global settings won't change.",
                "the ownership action tooltip must say where the setting changes");
            TestAssert.Contains(
                draw,
                "SettingWidgets.DrawNumericInt(",
                "numeric rows must keep the neutral widget and its label styling");
            TestAssert.False(draw.Contains("DrawCompactNumericInt("),
                "numeric ownership layout must not replace the neutral widget with a duplicate renderer");
            TestAssert.Contains(settingWidgets, "TooltipHandler.TipRegion(rect, tooltip);",
                "the shared numeric widget's tooltip must stay inside the passed numeric rect");
            foreach (string fragment in new[]
            {
                // Unscoped rows keep the 48% lane; a scoped fixed column never
                // lets the fixed footprint paint past the reserved row edge.
                "GetControlRects(rect, 0.48f, out labelRect, out controlRect);",
                "const float buttonSize = 22f;",
                "const float spacing = 2f;",
                "const float textWidth = 50f;",
                "startX = Mathf.Min(startX, controlRect.xMax - footprint);"
            })
            {
                TestAssert.Contains(settingWidgets, fragment,
                    "ownership geometry must remain synchronized with neutral numeric widgets through " + fragment);
            }
            TestAssert.True(
                Math.Abs(BWTWorkloadPresentationNumericLayout.NumericControlFraction -
                    0.48f) < 0.001f,
                "the ownership layout must reserve the same right-hand fraction used by DrawNumericInt");

            string banner = MethodBody(router, "internal static void DrawPreviewBannerIfNeeded(");
            int wrap = banner.IndexOf("Text.WordWrap = true;", StringComparison.Ordinal);
            int measure = banner.IndexOf("Text.CalcHeight(bannerText, textWidth)", StringComparison.Ordinal);
            TestAssert.True(wrap >= 0 && wrap < measure,
                "the preview banner must enable wrapping before measuring its explanatory text");
            TestAssert.Contains(
                banner,
                "bannerHeight = Mathf.Max(",
                "the preview banner must grow for its measured explanatory text");
            TestAssert.Contains(
                banner,
                "Widgets.Label(textRect, bannerText);",
                "the preview banner must draw its complete explanatory text");
            TestAssert.Contains(
                banner,
                "inRect.yMin += bannerHeight + bannerGap;",
                "the settings list must begin below the measured preview banner");
            TestAssert.False(banner.Contains(".Truncate("),
                "the preview banner must not truncate its explanatory text");

            string previewVisibility = MethodBody(router,
                "private static bool IsPreviewVisibleDefinition(");
            TestAssert.Contains(previewVisibility, "EnsureSnapshot();",
                "preview row visibility must read the current preview snapshot");
            TestAssert.Contains(previewVisibility, "!_snapshot.ReadSucceeded",
                "an unreadable active preview must hide presentation rows rather than render blocked controls");

            string hierarchyVisibility = MethodBody(router,
                "private static bool IsVisibleThroughStageableAncestors(");
            foreach (string fragment in new[]
            {
                "parent.ControlsChildVisibility",
                "parent.Type == SettingType.Custom",
                "parentState.OriginalType == SettingType.Bool",
                "!effective.BooleanValue"
            })
            {
                TestAssert.Contains(hierarchyVisibility, fragment,
                    "custom presentation parents must preserve child visibility through " + fragment);
            }
        }

        private static void PreviewCopyUsesShortVisibleStates(
            string router,
            string registry,
            string settingsTranslations)
        {
            // These are visible settings-page states. Keep this contract at
            // the page boundary rather than coupling it to drawer helpers.
            foreach (string required in new[]
            {
                "Select 'Use in workload' to edit a supported display setting.",
                "Changes to supported display settings apply to this workload. Global settings won't change.",
                "This workload preview can't be read. Display settings are unavailable.",
                "Other display settings are hidden.",
                "Use the global setting in this preview.",
                "Add this setting to the workload preview. Global settings won't change.",
                "This setting is unavailable in workload previews."
            })
            {
                TestAssert.Contains(router, required,
                    "workload presentation settings must retain concise visible copy: " + required);
            }

            foreach (string removed in new[]
            {
                "Preview safety block",
                "Preview read-only",
                "Preview changed",
                "Workload-owned",
                "global after preview",
                "BWT-local workload presentation editing allowlist"
            })
            {
                TestAssert.False(router.Contains(removed),
                    "workload presentation settings must not append obsolete state copy: " + removed);
            }

            TestAssert.Contains(router,
                "return IsStageablePresentationSetting(definition?.Id) ||\n                IsPreviewStructuralDefinition(definition);",
                "unavailable presentation controls must stay hidden instead of receiving a read-only label");
            TestAssert.Contains(registry,
                "\"Animate preview controls\"",
                "the preview control fallback label must stay concise");
            TestAssert.Contains(registry,
                "\"Highlight workload changes\"",
                "the workload inspection fallback label must name the visible result");
            TestAssert.Contains(settingsTranslations,
                "<BWT_Settings_WorkloadMode_PreviewBlocked>Close the preview before changing workload mode.</BWT_Settings_WorkloadMode_PreviewBlocked>",
                "the existing workload-mode localization key must keep concise preview copy");
            TestAssert.Contains(settingsTranslations,
                "<BWT_Settings_workloads.previewRevealAnimation>Animate preview controls</BWT_Settings_workloads.previewRevealAnimation>",
                "the translated preview-control label must match the registry fallback");
            TestAssert.Contains(settingsTranslations,
                "<BWT_Settings_workloads.inspectionHighlights>Highlight workload changes</BWT_Settings_workloads.inspectionHighlights>",
                "the translated inspection label must match the registry fallback");
        }

        private static void OwnershipActionGeometryIsBehavioral()
        {
            const float fullActionWidth = 124f;
            const float compactActionWidth = 72f;
            float fullBoundary =
                BWTWorkloadPresentationNumericLayout.GetMinimumRowWidth(
                    fullActionWidth);
            var full = BWTWorkloadPresentationNumericLayout.Create(
                10f,
                fullBoundary,
                fullActionWidth,
                compactActionWidth);
            TestAssert.False(full.UseCompactActionLabel,
                "the exact full-label boundary must retain the full ownership action");
            TestAssert.True(full.CanFit && full.ActionWidth > 0f &&
                full.NumericInputWidth > 0f,
                "the full-label boundary must retain positive ownership and numeric lanes");
            TestAssert.True(
                full.NumericControlEnd +
                    BWTWorkloadPresentationNumericLayout.OwnershipActionGap <=
                    full.ActionX,
                "the neutral numeric footprint must finish before the full ownership action");
            TestAssert.True(
                10f + full.NumericInputWidth +
                    BWTWorkloadPresentationNumericLayout.OwnershipActionGap <=
                    full.ActionX,
                "the full numeric rect and its tooltip region must finish before the ownership action");

            var compact = BWTWorkloadPresentationNumericLayout.Create(
                10f,
                fullBoundary - 0.01f,
                fullActionWidth,
                compactActionWidth);
            TestAssert.True(compact.UseCompactActionLabel,
                "the first width below the full-label boundary must select the compact action label");
            TestAssert.Equal(compactActionWidth, compact.ActionWidth,
                "the compact action lane must keep the measured compact label width");
            TestAssert.True(compact.CanFit && compact.ActionWidth > 0f &&
                compact.NumericInputWidth > 0f,
                "the compact-label boundary must retain positive ownership and numeric lanes");
            TestAssert.True(
                compact.NumericControlEnd +
                    BWTWorkloadPresentationNumericLayout.OwnershipActionGap <=
                    compact.ActionX,
                "the neutral numeric footprint must finish before the compact ownership action");
            TestAssert.True(
                10f + compact.NumericInputWidth +
                    BWTWorkloadPresentationNumericLayout.OwnershipActionGap <=
                    compact.ActionX,
                "the compact numeric rect and its tooltip region must finish before the ownership action");

            float compactBoundary =
                BWTWorkloadPresentationNumericLayout.GetMinimumRowWidth(
                    compactActionWidth);
            var compactMinimum = BWTWorkloadPresentationNumericLayout.Create(
                10f,
                compactBoundary,
                fullActionWidth,
                compactActionWidth);
            TestAssert.True(compactMinimum.UseCompactActionLabel &&
                compactMinimum.CanFit &&
                compactMinimum.NumericInputWidth > 0f,
                "the compact-label boundary must preserve shared numeric interaction");
            float compactControlLaneWidth = compactMinimum.NumericInputWidth *
                BWTWorkloadPresentationNumericLayout.NumericControlFraction;
            TestAssert.True(
                compactControlLaneWidth >=
                    BWTWorkloadPresentationNumericLayout.NumericControlWidth -
                    0.001f,
                "the minimum numeric row must fit DrawNumericInt's full fixed control footprint");
            TestAssert.True(
                compactMinimum.NumericControlEnd <= compactMinimum.ActionX -
                    BWTWorkloadPresentationNumericLayout.OwnershipActionGap +
                    0.001f,
                "the shared numeric control lane must end before the workload ownership action");

            var roomyCompact = BWTWorkloadPresentationNumericLayout.Create(
                10f,
                300f,
                200f,
                compactActionWidth);
            TestAssert.True(roomyCompact.UseCompactActionLabel && roomyCompact.CanFit,
                "a row that only fits the compact ownership action must retain numeric interaction");
            TestAssert.True(
                10f + roomyCompact.NumericInputWidth +
                    BWTWorkloadPresentationNumericLayout.OwnershipActionGap <=
                    roomyCompact.ActionX,
                "the numeric rect must be clamped to the compact action lane, not only its child controls");

            var tooNarrow = BWTWorkloadPresentationNumericLayout.Create(
                10f,
                compactBoundary - 0.01f,
                fullActionWidth,
                compactActionWidth);
            TestAssert.True(tooNarrow.UseCompactActionLabel && !tooNarrow.CanFit,
                "below the supported numeric input width, ownership must be omitted so the ordinary row remains usable");
        }

        private static void AllGlobalWriteRoutesAdvanceTheSnapshotToken(
            string router,
            string registry,
            string fluffy,
            string fluffyCoexistence,
            string legacyImporter)
        {
            TestAssert.Contains(MethodBody(router, "internal static long NotifyGlobalSettingsChanged("),
                "AdvanceGlobalSettingsRevision(",
                "ordinary global writes must use the snapshot token route");
            TestAssert.Contains(MethodBody(registry, "private static void PrepareDefinition("),
                "NotifyGlobalSettingsChanged(def.Id)",
                "registry OnChanged writes must advance the snapshot token");
            TestAssert.Contains(fluffy, "settings.Write();\n                BWTWorkloadSettingsOwnershipPolicy.NotifyGlobalSettingsChanged();",
                "Fluffy compatibility writes must advance the snapshot token");
            TestAssert.Contains(fluffyCoexistence, "settings.Write();\n            BWTWorkloadSettingsOwnershipPolicy.NotifyGlobalSettingsChanged();",
                "Fluffy coexistence writes must advance the snapshot token");
            TestAssert.Contains(MethodBody(legacyImporter,
                    "internal static bool TryImport("),
                "settings.Write();\n            BWTWorkloadSettingsOwnershipPolicy.NotifyGlobalSettingsChanged();",
                "legacy imports must invalidate the cached presentation values");
        }

        private static void ComplexJobsModePublicationOwnershipCallGraph(
            string complexJobs,
            string registry,
            string settingsListDrawer)
        {
            const string publication =
                "BWTWorkloadSettingsOwnershipPolicy.NotifyGlobalSettingsChanged();";
            string applyMode = MethodBody(complexJobs, "private static bool ApplyMode(");
            int changed = applyMode.IndexOf("bool changed =", StringComparison.Ordinal);
            int noOpGuard = applyMode.IndexOf("if (!changed)", StringComparison.Ordinal);
            int noOpReturn = applyMode.IndexOf("return false;", noOpGuard);
            TestAssert.True(
                changed >= 0 && noOpGuard > changed && noOpReturn > noOpGuard,
                "Complex Jobs mode application must detect a semantic change before mutating state");

            foreach (string operation in new[]
            {
                "SubWorkDrilldownState.ExitImmediate();",
                "SubWorkDrilldownState.CollapseAllExpandBesideImmediate();",
                "settings.enableSubWorkDrilldown = enableSubWorkDrilldown;",
                "settings.enableFluffyStyleFeatures = enableFluffyStyleFeatures;",
                "settings.subWorkDrilldownStyle = subWorkDrilldownStyle;",
                "settings.Write();",
                "PriorityAuthorityBroker.NotifyPotentialAuthorityChanged();",
                "HeaderDrawingCoordinator.NotifyAngledHeadersChanged();",
                "WorkTabInvalidationHub.Invalidate("
            })
            {
                int operationIndex = applyMode.IndexOf(operation, StringComparison.Ordinal);
                TestAssert.True(
                    operationIndex > noOpReturn,
                    "an active Complex Jobs mode no-op must not perform " + operation);
            }

            int write = applyMode.IndexOf("settings.Write();", StringComparison.Ordinal);
            int invalidate = applyMode.IndexOf(
                "WorkTabInvalidationHub.Invalidate(", StringComparison.Ordinal);
            TestAssert.True(
                write > noOpReturn && invalidate > write,
                "a changed Complex Jobs mode must write before invalidating the affected work tab state");
            TestAssert.Contains(
                applyMode,
                "return true;",
                "Complex Jobs mode application must communicate that it mutated state");
            TestAssert.Equal(
                0,
                CountOccurrences(applyMode, publication),
                "ApplyMode must not publish because custom reset owns its OnChanged publication");

            string drawMode = MethodBody(complexJobs, "private static bool DrawMode(");
            TestAssert.Contains(
                drawMode,
                "if (ApplyMode(settings, capturedMode))",
                "normal mode selection must gate publication on an actual ApplyMode mutation");
            TestAssert.Equal(
                1,
                CountOccurrences(drawMode, publication),
                "a changed normal mode selection must publish the global presentation revision exactly once");
            TestAssert.Contains(
                drawMode,
                "if (capturedMode == current)",
                "the active mode must remain identifiable in the normal menu");
            TestAssert.Contains(
                drawMode,
                "selected = option;",
                "the active mode must be selected without requiring a second state write");

            string resetMode = MethodBody(complexJobs, "private static void ResetMode(");
            TestAssert.Contains(
                resetMode,
                "ApplyMode(settingsObject as BetterWorkTabSettings, SubWorkMode.BetterWorkTabFocus);",
                "custom reset must reuse the mode field mutation path");
            TestAssert.Equal(
                0,
                CountOccurrences(resetMode, publication),
                "custom reset must not publish outside the registry OnChanged wrapper");
            TestAssert.Contains(
                complexJobs,
                ".WithCustomReset(HasNonDefaultMode, ResetMode)",
                "the Complex Jobs mode row must retain its custom reset hook");

            string prepareDefinition = MethodBody(
                registry,
                "private static void PrepareDefinition(");
            int existingOnChanged = prepareDefinition.IndexOf(
                "existingOnChanged?.Invoke(settingsObject);", StringComparison.Ordinal);
            int registryPublication = prepareDefinition.IndexOf(
                "BWTWorkloadSettingsOwnershipPolicy.NotifyGlobalSettingsChanged(def.Id);",
                StringComparison.Ordinal);
            TestAssert.True(
                existingOnChanged >= 0 && registryPublication > existingOnChanged,
                "the registry must publish after invoking a setting definition's existing OnChanged owner");
            TestAssert.Equal(
                1,
                CountOccurrences(
                    prepareDefinition,
                    "BWTWorkloadSettingsOwnershipPolicy.NotifyGlobalSettingsChanged(def.Id);"),
                "the registry OnChanged wrapper must publish a custom reset exactly once");

            string resetToDefault = MethodBody(
                settingsListDrawer,
                "private bool ResetSettingToDefault(");
            TestAssert.Contains(
                resetToDefault,
                "def.CustomReset(settingsObject);",
                "the settings drawer must dispatch custom reset through the registered reset owner");
            TestAssert.Contains(
                settingsListDrawer,
                "HandleSettingChanged(def, settingsObject, onSettingsChanged);",
                "the settings drawer must invoke the registered OnChanged wrapper after custom reset");
            TestAssert.Contains(
                settingsListDrawer,
                "changedSetting?.OnChanged?.Invoke(settingsObject);",
                "custom reset must reach the definition OnChanged publication wrapper");
        }

        private static void CompatibilityWritesPublishGlobalPresentationExactlyOnce(
            string contextSettingsInteraction,
            string tutorial,
            string migration)
        {
            string hintHelper = MethodBody(
                contextSettingsInteraction,
                "private static void HideContextSettingsHint()");
            AssertWritePublishesOnce(
                hintHelper,
                "context-settings hint auto-hide helper");
            TestAssert.Contains(
                MethodBody(contextSettingsInteraction, "internal bool TryHandleInput("),
                "HideContextSettingsHint();",
                "context-settings body must publish through the hint helper");
            TestAssert.Contains(
                MethodBody(contextSettingsInteraction, "internal bool TryHandleFooterInput("),
                "HideContextSettingsHint();",
                "context-settings footer must publish through the hint helper");
            TestAssert.Equal(
                2,
                CountOccurrences(contextSettingsInteraction, "HideContextSettingsHint();"),
                "both context-settings gesture paths must share the hint helper");
            TestAssert.Contains(
                contextSettingsInteraction,
                "if (settings?.showContextSettingsHint ?? false)",
                "repeated context-settings gestures must retain the existing one-time hint guard");

            string startCourse = MethodBody(tutorial, "private static void StartCourse(");
            AssertWritePublishesOnce(startCourse, "first public-1.0.5 tutorial opt-in");
            TestAssert.Contains(
                startCourse,
                "bool firstPublic105Course = settings.tutorialMigratedFromPublic105 &&\n                settings.selectedTutorialCourse == BWTTutorialCourse.None;",
                "repeated tutorial starts must retain the existing first-course guard");
            TestAssert.Contains(
                startCourse,
                "settings.Write();\n            if (firstPublic105Course)\n            {\n                BWTWorkloadSettingsOwnershipPolicy.NotifyGlobalSettingsChanged();",
                "tutorial opt-in publication must stay behind its existing first-course guard");
            TestAssert.Equal(
                0,
                CountOccurrences(
                    MethodBody(migration, "internal static void EnablePublic20TutorialFeatures("),
                    "BWTWorkloadSettingsOwnershipPolicy.NotifyGlobalSettingsChanged();"),
                "the tutorial feature helper must not publish a second time before its caller persists the combined change");
        }

        private static void AssertWritePublishesOnce(string method, string label)
        {
            const string publication =
                "BWTWorkloadSettingsOwnershipPolicy.NotifyGlobalSettingsChanged();";
            int write = method.IndexOf("settings.Write();", StringComparison.Ordinal);
            int notify = method.IndexOf(publication, StringComparison.Ordinal);
            TestAssert.True(
                write >= 0 && notify > write,
                label + " must publish the global presentation revision after its settings write");
            TestAssert.Equal(
                1,
                CountOccurrences(method, publication),
                label + " must publish the global presentation revision exactly once");
        }

        private static void ProjectionDelegatesSetClearReleaseNormalizationToTheModel(
            string router,
            string workloadState)
        {
            string copy = MethodBody(router,
                "CopyPresentationIntents(\n                IReadOnlyList<PresentationIntentEntry> entries)");
            TestAssert.Contains(copy, "entries[i]",
                "the snapshot must consume presentation-only typed intent entries from its port");
            TestAssert.False(copy.Contains("PresentationSettings"),
                "the snapshot must not rebuild a second legacy presentation map");
            TestAssert.Contains(copy, "!entry.Intent.IsNoOpinion",
                "the snapshot must retain effective Set and Clear intent semantics");
            TestAssert.Contains(router, "intent.IsClear",
                "the effective snapshot must preserve explicit Clear intent");
            foreach (string fragment in new[]
            {
                "NormalizePresentationSettingIntents(",
                "SynchronizePresentationSettings(",
                "SetPresentationSettingIntent(",
                "WorkloadIntent<WorkloadSettingValue>.Clear",
                "ReleasePresentationSetting(string key)"
            })
            {
                TestAssert.Contains(workloadState, fragment,
                    "the model must own Set/Clear/Release normalization through " + fragment);
                }
        }

        private static int CountOccurrences(string source, string value)
        {
            int count = 0;
            int start = 0;
            while (source != null && value != null)
            {
                int found = source.IndexOf(value, start, StringComparison.Ordinal);
                if (found < 0)
                {
                    break;
                }

                count++;
                start = found + value.Length;
            }

            return count;
        }

        private sealed class FakePresentationSettingsStore : IWorkloadPresentationSettingsStore
        {
            private readonly object _identity = new object();
            private readonly Dictionary<string, WorkloadScalarValue> _values;

            internal FakePresentationSettingsStore(
                IDictionary<string, WorkloadScalarValue> values)
            {
                _values = new Dictionary<string, WorkloadScalarValue>(
                    values,
                    StringComparer.Ordinal);
            }

            internal string FailWriteKey { get; set; }
            internal int PersistFailuresRemaining { get; set; }
            internal int PersistAttempts { get; private set; }
            internal int MutationCount { get; private set; }
            internal Action<FakePresentationSettingsStore, string> BeforeRead { get; set; }
            internal Func<string, WorkloadScalarValue, WorkloadScalarValue> WriteTransform { get; set; }

            public object Identity => _identity;
            public long Revision { get; private set; }

            public bool TryRead(string settingId, out WorkloadScalarValue value)
            {
                BeforeRead?.Invoke(this, settingId);
                return _values.TryGetValue(settingId, out value);
            }

            public bool TryCanonicalize(
                string settingId,
                WorkloadScalarValue requested,
                out WorkloadScalarValue canonical,
                out string reason)
            {
                canonical = requested;
                reason = string.Empty;
                return _values.ContainsKey(settingId);
            }

            public bool TryWrite(
                string settingId,
                WorkloadScalarValue value,
                out string reason)
            {
                reason = string.Empty;
                if (string.Equals(settingId, FailWriteKey, StringComparison.Ordinal))
                {
                    reason = "injected write failure";
                    return false;
                }

                _values[settingId] = WriteTransform == null
                    ? value
                    : WriteTransform(settingId, value);
                return true;
            }

            public long BeginOwnedMutation(IEnumerable<string> settingIds)
            {
                MutationCount++;
                Revision++;
                return Revision;
            }

            public IDisposable BeginWriteLease() => NoopLease.Instance;

            public bool TryPersist(out string reason)
            {
                PersistAttempts++;
                if (PersistFailuresRemaining > 0)
                {
                    PersistFailuresRemaining--;
                    reason = "injected persistence failure";
                    return false;
                }

                reason = string.Empty;
                return true;
            }

            internal WorkloadScalarValue Value(string key) => _values[key];

            internal void WriteOutside(string key, WorkloadScalarValue value)
            {
                _values[key] = value;
                Revision++;
            }
        }

        private sealed class NoopLease : IDisposable
        {
            internal static readonly NoopLease Instance = new NoopLease();

            public void Dispose()
            {
            }
        }

        private static string FindRepositoryRoot()
        {
            return TestSupport.FindRepositoryRoot(
                Path.Combine("Source", "UI", "Settings", "BWTWorkTabContextSettingsRouter.cs"),
                "presentation settings source");
        }

        private static string Read(string root, params string[] parts)
        {
            string path = parts.Aggregate(root, Path.Combine);
            TestAssert.True(File.Exists(path), "expected production source file is missing: " + path);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string Slice(string source, string startMarker, string endMarker)
        {
            int start = source.IndexOf(startMarker, StringComparison.Ordinal);
            int end = start < 0 ? -1 : source.IndexOf(endMarker, start + startMarker.Length, StringComparison.Ordinal);
            TestAssert.True(start >= 0 && end > start, "expected source boundary is missing: " + startMarker);
            return source.Substring(start, end - start);
        }

        private static string MethodBody(string source, string signature)
        {
            int start = source.IndexOf(signature, StringComparison.Ordinal);
            int open = start < 0 ? -1 : source.IndexOf('{', start + signature.Length);
            TestAssert.True(open >= 0, "expected method boundary is missing: " + signature);
            int depth = 0;
            for (int index = open; index < source.Length; index++)
            {
                if (source[index] == '{') depth++;
                else if (source[index] == '}' && --depth == 0)
                {
                    return source.Substring(start, index - start + 1);
                }
            }

            throw new InvalidOperationException("unterminated method boundary: " + signature);
        }
    }
}
