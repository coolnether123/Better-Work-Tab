using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Better_Work_Tab.Features;
using Better_Work_Tab.Features.RaisedPriorityMaximum;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace Better_Work_Tab.ModSupport.Mods.ForeignWorkTab
{
    internal static class PartnerWorkDispatch
    {
        internal static void Bind()
        {
            var harmony = new Harmony("Coolnether123.betterworktab.partnerdispatch");
            var workCache = AccessTools.Method(typeof(Pawn_WorkSettings), "CacheWorkGiversInOrder");
            MethodInfo grim = FindPostfix(workCache, "GW_WorkManager",
                "GW_WorkManager.GW_WorkManager_CacheWorkGiversInOrder_ApplyPriorities");
            if (grim != null)
                harmony.Patch(grim, prefix: new HarmonyMethod(typeof(PartnerWorkDispatch), nameof(RunGrimOrdering)));

            var jobSearch = AccessTools.Method(typeof(JobGiver_Work), "TryIssueJobPackage",
                new[] { typeof(Pawn), typeof(JobIssueParams) });
            MethodInfo oni = FindPostfix(jobSearch, "ONIPriority", "ONIPriority.Patch_TargetPriority");
            if (oni != null)
                harmony.Patch(oni, transpiler: new HarmonyMethod(typeof(PartnerWorkDispatch), nameof(UseEffectiveGiverPriority)));
        }

        private static MethodInfo FindPostfix(MethodBase target, string assembly, string type)
        {
            var patches = target == null ? null : Harmony.GetPatchInfo(target);
            return patches?.Postfixes.Select(patch => patch.PatchMethod).FirstOrDefault(method =>
                method.DeclaringType?.FullName == type && method.DeclaringType.Assembly.GetName().Name == assembly);
        }

        // GrimWorks otherwise filters the rebuilt list against the giver's original work type.
        private static bool RunGrimOrdering() => !PriorityAuthorityBroker.ShouldRunBetterWorkTabOrdering;

        private static IEnumerable<CodeInstruction> UseEffectiveGiverPriority(IEnumerable<CodeInstruction> instructions)
        {
            var codes = instructions.ToList();
            var workType = AccessTools.Field(typeof(WorkGiverDef), nameof(WorkGiverDef.workType));
            var getPriority = AccessTools.Method(typeof(Pawn_WorkSettings), nameof(Pawn_WorkSettings.GetPriority));
            var getGiverPriority = AccessTools.Method(typeof(PartnerWorkDispatch), nameof(ReadGiverPriority));
            var reads = new List<int>();
            for (int i = 0; i + 1 < codes.Count; i++)
            {
                if (codes[i].opcode == OpCodes.Ldfld && Equals(codes[i].operand, workType) &&
                    (codes[i + 1].opcode == OpCodes.Call || codes[i + 1].opcode == OpCodes.Callvirt) &&
                    Equals(codes[i + 1].operand, getPriority))
                {
                    reads.Add(i);
                }
            }

            // All three reads share a priority scale in the target comparison.
            if (reads.Count != 3)
            {
                Log.Warning("[Better Work Tab] The ONI Priority target hook has changed. Its priority reads were left intact.");
                return codes;
            }

            foreach (int i in reads)
            {
                codes[i].opcode = OpCodes.Nop;
                codes[i].operand = null;
                codes[i + 1].opcode = OpCodes.Call;
                codes[i + 1].operand = getGiverPriority;
            }
            return codes;
        }

        private static int ReadGiverPriority(Pawn_WorkSettings settings, WorkGiverDef giver) =>
            PriorityAuthorityBroker.ShouldRunBetterWorkTabOrdering
                ? WorkExecutionOrder.GetEffectiveWorkGiverPriority(settings, giver)
                : settings.GetPriority(giver.workType);
    }
}
