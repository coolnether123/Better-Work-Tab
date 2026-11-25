using HarmonyLib;
using RimWorld;
using Better_Work_Tab.Features.RaisedPriorityMaximum;
using Better_Work_Tab.Transpilers.BwtExactProfile;

namespace Better_Work_Tab.Features.Patches.Profiles
{
    internal static class BwtPriorityProfiles
    {
        private static readonly BwtBuildIdentity Fluffy161 = new BwtBuildIdentity(
            "WorkTab", "1.6.1.0", new System.Guid("3b9b2cd1-96ff-4c8c-8a73-99849d05cef7"));
        private static readonly BwtExternalProviderBinding[] ExternalWrapLimits =
        {
            new BwtExternalProviderBinding(
                "WorkTab.Settings", "get_MaxPriority", typeof(int).FullName, new string[0], Fluffy161),
            new BwtExternalProviderBinding(
                "PriorityMod.Tools.PatchHook", "GetMaximumPriority", typeof(int).FullName, new string[0],
                new BwtBuildIdentity("PriorityMod", "1.0.0.0",
                    new System.Guid("c6d8f242-62eb-4b3e-bde5-a84b3e7c158b")))
        };

        internal static readonly BwtPriorityConstantProfile DrawWorkBoxPriorityConstants =
            Create(
                "BWT.DrawWorkBoxPriorityConstants",
                AccessTools.Method(typeof(WidgetsWork), nameof(WidgetsWork.DrawWorkBoxFor)),
                BwtPriorityProfileShape.Standard,
                new BwtPriorityConstantEdit(
                    "underflow-limit", BwtPriorityConstantContext.WrapUnderflow,
                    PriorityIl.GetPriority, PriorityConstants.VanillaMax, PriorityIl.GetMaxPriority,
                    PatchRequirement.Required, requiresLocalRelationship: true,
                    externalProviders: ExternalWrapLimits),
                new BwtPriorityConstantEdit(
                    "overflow-limit", BwtPriorityConstantContext.WrapOverflow,
                    PriorityIl.GetPriority, PriorityConstants.VanillaMax, PriorityIl.GetMaxPriority,
                    PatchRequirement.Required, requiresLocalRelationship: true,
                    externalProviders: ExternalWrapLimits),
                new BwtPriorityConstantEdit(
                    "default-enabled", BwtPriorityConstantContext.BeforeSetPriority,
                    PriorityIl.SetPriority, PriorityConstants.VanillaDefaultEnabled,
                    PriorityIl.GetDefaultEnabledPriority, PatchRequirement.Optional,
                    externalProviders: FluffySetting("get_DefaultPriority")));

        internal static readonly BwtPriorityConstantProfile HeaderClickedPriorityConstants =
            Create(
                "BWT.HeaderClickedPriorityConstants",
                AccessTools.Method(
                    typeof(PawnColumnWorker_WorkPriority), nameof(PawnColumnWorker_WorkPriority.HeaderClicked),
                    new[] { typeof(UnityEngine.Rect), typeof(PawnTable) }),
                BwtPriorityProfileShape.HeaderClicked,
                new BwtPriorityConstantEdit(
                    "underflow-limit", BwtPriorityConstantContext.WrapUnderflow,
                    PriorityIl.GetPriority, PriorityConstants.VanillaMax, PriorityIl.GetMaxPriority,
                    PatchRequirement.Required, requiresLocalRelationship: true,
                    externalProviders: ExternalWrapLimits),
                new BwtPriorityConstantEdit(
                    "overflow-limit", BwtPriorityConstantContext.CachedWrapOverflow,
                    null, PriorityConstants.VanillaMax, PriorityIl.GetMaxPriority,
                    PatchRequirement.Required, requiresLocalRelationship: true,
                    externalProviders: ExternalWrapLimits));

        private static BwtExternalProviderBinding[] FluffySetting(string getter)
        {
            return new[]
            {
                new BwtExternalProviderBinding(
                    "WorkTab.Settings", getter, typeof(int).FullName, new string[0], Fluffy161)
            };
        }

        internal static readonly BwtPriorityConstantProfile SetPriorityUpperBound = Create(
            "BWT.SetPriorityUpperBound",
            AccessTools.Method(typeof(Pawn_WorkSettings), nameof(Pawn_WorkSettings.SetPriority)),
            BwtPriorityProfileShape.Standard,
            new BwtPriorityConstantEdit(
                "upper-bound", BwtPriorityConstantContext.SetPriorityUpperBound,
                null, PriorityConstants.VanillaMax, PriorityIl.GetMaxPriority,
                PatchRequirement.Required, externalProviders: KnownExternalProviders()));

        private static BwtPriorityConstantProfile Create(
            string id, System.Reflection.MethodBase target, BwtPriorityProfileShape shape,
            params BwtPriorityConstantEdit[] edits)
        {
            return new BwtPriorityConstantProfile(
                id, BwtTargetIdentity.ForMethod(target, BwtBuildIdentity.ForGameTarget(target)),
                shape,
                edits);
        }

        private static BwtExternalProviderBinding[] KnownExternalProviders()
        {
            return new[]
            {
                new BwtExternalProviderBinding(
                    "PriorityMod.Tools.PatchHook", "GetMaximumPriority",
                    typeof(int).FullName, new string[0]),
                new BwtExternalProviderBinding(
                    "PriorityMod.Tools.PatchHook", "GetMaxPriority",
                    typeof(int).FullName, new string[0])
            };
        }
    }
}
