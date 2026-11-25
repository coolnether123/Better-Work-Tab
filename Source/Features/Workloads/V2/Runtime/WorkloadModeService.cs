using Verse;

namespace Better_Work_Tab.Features.Workloads.V2.Runtime
{
    internal static class WorkloadModeService
    {
        internal static WorkloadBackendMode CurrentMode => Resolve(BetterWorkTabMod.Settings);

        internal static WorkloadBackendMode Resolve(BetterWorkTabSettings settings) =>
            settings?.useLegacyWorkloads == true ||
            (settings?.workloadBackendChoiceMade != true &&
             WorkloadWorldStates.Current?.HasLegacyWorkloadEvidence == true)
                ? WorkloadBackendMode.Legacy
                : WorkloadBackendMode.Modern;

        internal static WorkloadOperationResult TryTransition(
            WorkloadBackendMode targetMode,
            bool persistSettings = true)
        {
            if (targetMode != WorkloadBackendMode.Legacy && targetMode != WorkloadBackendMode.Modern)
            {
                return WorkloadOperationResult.Fail(
                    WorkloadDiagnosticCode.ModeUnavailable);
            }

            BetterWorkTabSettings settings = BetterWorkTabMod.Settings;
            if (settings == null)
                return WorkloadOperationResult.Fail(
                    WorkloadDiagnosticCode.NoSettings);

            bool modeChanged = CurrentMode != targetMode;
            if (!modeChanged && settings.workloadBackendChoiceMade)
                return WorkloadOperationResult.Ok();

            IWorkloadWorldState component = WorkloadWorldStates.For(Current.Game);
            Workload2Backend backend = Workload2Backend.MultiplayerBackend;
            if (modeChanged && backend != null && backend.WorldState == component &&
                backend.IsPreviewSessionActive)
            {
                return WorkloadOperationResult.Fail(
                    WorkloadDiagnosticCode.BlockedModeTransition);
            }

            settings.useLegacyWorkloads = targetMode == WorkloadBackendMode.Legacy;
            settings.workloadBackendChoiceMade = true;
            if (persistSettings)
            {
                settings.Write();
            }
            WorkloadPresentationServices.NotifyGlobalSettingsChanged();
            return WorkloadOperationResult.Ok();
        }
    }
}
