using System;
using System.IO;

namespace BetterWorkTab.WorkloadsV2.Deterministic
{
    internal static class ForeignWorkTabCoexistenceTests
    {
        internal static void Run()
        {
            string root = TestSupport.FindRepositoryRoot(
                Path.Combine("About", "About.xml"), "foreign Work tab coexistence");
            string foreign = Read(root, "Mod Support/Mods/ForeignWorkTab/ForeignWorkTabCoexistence.cs");
            string fluffy = Read(root, "Mod Support/Mods/Fluffy WorkTab/FluffyWorkTabCoexistence.cs");
            TestAssert.Contains(foreign, "source.Assembly.GetName().Name + \":\" + source.FullName",
                "choice must follow the installed window or renderer identity");
            TestAssert.Contains(foreign, "savedChoice == bwtChoice || savedChoice == partnerChoice",
                "a saved choice must suppress the startup prompt");
            TestAssert.Contains(foreign, "tab.def?.defName != \"Work\"",
                "closing a partner's separate tab must not change the Work button");
            TestAssert.Contains(foreign, "patches.Postfixes.Any(postfix =>",
                "native controls must be detected from the installed Work window postfixes");
            TestAssert.Contains(foreign, "AutoPriorities.HarmonyPatches.WorkTabAddButtonToOpenAutoPrioritiesWindow",
                "keep access to the AutoPriorities controls");
            TestAssert.Contains(foreign, "postfix.PatchMethod.Name == \"WorkTabPostfix\"",
                "automated assignment must bind the UI hook without matching its setter observer");
            TestAssert.Contains(foreign, "ColonyForeman.WorkTabControlsPatch",
                "keep access to Steward's native controls and lock gestures");
            TestAssert.Contains(foreign, "requestedWindowType = windowType ?? typeof(MainTabWindow_Work)",
                "native controls must remain reachable without a foreign Work button owner");
            TestAssert.Contains(foreign, "tab.GetType() != temporaryWindowType",
                "the native controls window must restore ownership when it closes");
            string dispatch = Read(root, "Mod Support/Mods/ForeignWorkTab/PartnerWorkDispatch.cs");
            TestAssert.Contains(dispatch, "RunGrimOrdering() => !PriorityAuthorityBroker.ShouldRunBetterWorkTabOrdering",
                "GrimWorks may sort the native cache but must leave BWT's rebuilt cache intact");
            TestAssert.Contains(dispatch, "if (reads.Count != 3)",
                "ONI Priority must use a single priority scale for all candidates or leave its hook intact");
            TestAssert.Contains(dispatch, "WorkExecutionOrder.GetEffectiveWorkGiverPriority(settings, giver)",
                "ONI Priority must use the effective giver priority when BWT orders the work cache");
            TestAssert.Contains(dispatch, "settings.GetPriority(giver.workType)",
                "ONI Priority must use its original priority read when BWT ordering is inactive");
            TestAssert.True(fluffy.IndexOf("ForeignWorkTabCoexistence.Capture(work);", StringComparison.Ordinal) <
                            fluffy.IndexOf("work.tabWindowClass = desired;", StringComparison.Ordinal),
                "capture the foreign class before replacing the Work button");
            TestAssert.Contains(Read(root, "BetterWorkTabSettings.cs"), "\"foreignWorkTabChoice\", null",
                "legacy settings must load without a recorded foreign owner choice");

            TestAssert.Contains(Read(root, "Features/RaisedPriorityMaximum/PriorityAuthorityFeaturePolicy.cs"),
                "!ModSupport.Mods.ForeignWorkTab.ForeignWorkTabCoexistence.OwnsWorkTab",
                "foreign ownership must leave BWT execution ordering inert");
            TestAssert.Contains(Read(root, "Features/RaisedPriorityMaximum/WorkPrioritySystem.cs"),
                "if (ModSupport.Mods.ForeignWorkTab.ForeignWorkTabCoexistence.OwnsWorkTab)",
                "foreign ownership must stop writes from detached BWT commands");
            TestAssert.Contains(Read(root, "Features/TimePriority/TimePriorityService.cs"),
                "!ModSupport.Mods.ForeignWorkTab.ForeignWorkTabCoexistence.OwnsWorkTab",
                "foreign ownership must leave BWT hourly data inert");
            TestAssert.Contains(Read(root, "UI/Headers/WorkPriorityHeaderPatches.cs"),
                "ForeignWorkTabCoexistence.OwnsWorkTab",
                "BWT headers must yield to the active foreign renderer");

            string setter = Read(root, "Features/Patches/Patch_Pawn_WorkSettings_SetPriority.cs");
            TestAssert.Contains(setter, "__runOriginal || !FluffyWorkTabGateway.IsPresent",
                "the recovery path must skip successful writes and non-Fluffy vetoes");
            TestAssert.Contains(setter, "prefix.PatchMethod.ReturnType == typeof(bool)",
                "additional vetoing prefixes must prevent Fluffy recovery");
            TestAssert.Contains(foreign, "\"Pawn_WorkSettings_SetPriority\", true",
                "Reworked's extra store must yield to the current Work owner");
            TestAssert.Contains(foreign, "\"PawnWorkSettings_SetPriority_Patch\", false",
                "Enhanced's setter observer must not update its priority store under BWT");
            TestAssert.Contains(foreign, "__result = true;",
                "suppressing the provider prefix must let RimWorld continue the setter");

            string boxes = Read(root, "UI/WorkGrid/Compatibility/WorkGridVanillaCompatibilityPolicy.cs");
            TestAssert.Contains(boxes, "prisonLaborWorkBoxes && pawn?.IsPrisoner == true",
                "Prison Labor's native eligibility must apply only to its prisoners");
            TestAssert.Contains(boxes, "priorityGuardWorkBoxes || recolorWorkBoxes",
                "partner appearance must reach the native renderer");
            TestAssert.Contains(boxes, "shiftClickDisablesWork && evt.type == EventType.MouseDown && evt.button == 0",
                "Shift Click Disable Work must receive the vanilla left-click event");
            TestAssert.Contains(boxes, "WorkTabEffectiveStateRuntime.IsPreviewActive",
                "partner work boxes must never receive detached preview input");
            TestAssert.Contains(boxes, "universalWorkTabWorkBoxes && pawn != null && pawn.skills == null",
                "Universal Work Tab must supply its own skill fallback for pawns without a tracker");
            TestAssert.Contains(Read(root, "UI/Headers/WorkTabHeaderRenderer.cs"),
                "!WorkGridVanillaCompatibilityPolicy.PartnerHasWorkPriorityHeaderPatches",
                "partner headers must go through the patched worker");
            TestAssert.Contains(boxes, "WorkGiverReassignmentManager.NotifyWorkDefinitionsChanged();",
                "applying Work Type Editor changes must refresh BWT's definitions and grid");
            TestAssert.Contains(Read(root, "UI/WorkGrid/Interaction/WorkTabPriorityInputHandler.cs"),
                "ShouldUsePartnerWorkBox(row.Pawn, evt)",
                "the root input router must leave partner gestures for the cell");
            TestAssert.Contains(Read(root, "Features/Patches/Patch_WorkPriority_DoCell_Unified.cs"),
                "ShouldUsePartnerWorkBox(pawn, priorityInput)",
                "BWT's cell prefix must leave partner gestures for the native widget");
            TestAssert.Contains(Read(root, "Features/WorkGiverReassignments/WorkGiverReassignmentPatches.cs"),
                "partnerRobotType?.IsInstanceOfType(pawn) == true",
                "MiscRobots must keep its robot eligibility path during BWT reassignment");
            TestAssert.Contains(Read(root, "Features/WorkGiverReassignments/WorkGiverReassignmentPatches.cs"),
                "[HarmonyAfter(\"xxiaoxie.restfuldowntime\")]",
                "Restful Downtime's eligibility veto must run before reassignment can bypass vanilla");
        }

        private static string Read(string root, string path) =>
            File.ReadAllText(Path.Combine(root, "Source", path));
    }
}
