using Better_Work_Tab;
using Better_Work_Tab.Features.Migration;
using Better_Work_Tab.Features.Workloads;
using Better_Work_Tab.Features.Workloads.V2.Runtime;

namespace BetterWorkTab.WorkloadsV2.Deterministic
{
    internal static class SaveOnlyWorkloadModeTests
    {
        internal static void Run()
        {
            BetterWorkTabMod.Settings = new BetterWorkTabSettings();
            var loadedWorld = new IWorkloadWorldState
            {
                // Public 1.0.5 writes worklists without a schema marker.
                HasLegacyWorkloadEvidence = BWT20UpgradePolicy.IsLegacyWorldSchema(0),
            };
            try
            {
                TestAssert.Equal(WorkloadBackendMode.Modern, WorkloadModeService.CurrentMode,
                    "A fresh game defaults to modern workloads");
                WorkloadWorldStates.Current = loadedWorld;
                TestAssert.Equal(WorkloadBackendMode.Legacy, WorkloadModeService.CurrentMode,
                    "A 1.0.5 save with legacy workloads selects the legacy backend without its config");
                WorkloadModeService.TryTransition(WorkloadBackendMode.Modern);
                TestAssert.Equal(WorkloadBackendMode.Modern, WorkloadModeService.CurrentMode,
                    "An explicit modern choice takes precedence over legacy save evidence");
                TestAssert.Equal(1, BetterWorkTabMod.Settings.SavedWrites,
                    "The explicit choice survives a settings reload");
            }
            finally
            {
                WorkloadWorldStates.Current = null;
                BetterWorkTabMod.Settings = null;
            }
        }
    }
}

namespace Better_Work_Tab
{
    internal static class BetterWorkTabMod
    {
        internal static BetterWorkTabSettings Settings { get; set; }
    }
}

namespace Better_Work_Tab.Features.Workloads
{
    internal sealed class IWorkloadWorldState
    {
        internal bool HasLegacyWorkloadEvidence { get; set; }
    }

    internal static class WorkloadWorldStates
    {
        internal static IWorkloadWorldState Current { get; set; }
        internal static IWorkloadWorldState For(object game) => Current;
    }
}

namespace Better_Work_Tab.Features.Workloads.V2.Runtime
{
    internal sealed class Workload2Backend
    {
        internal static Workload2Backend MultiplayerBackend { get; set; }
        internal IWorkloadWorldState WorldState { get; set; }
        internal bool IsPreviewSessionActive { get; set; }
    }
}
