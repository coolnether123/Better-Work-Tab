using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Better_Work_Tab.Transpilers.BwtExactProfile;
using Better_Work_Tab.Features.RaisedPriorityMaximum;
using Better_Work_Tab.PawnOrganizer.Patches;
using RimWorld;

namespace Better_Work_Tab.Features.Patches.Profiles
{
    internal static class BwtCallRedirectCompiler
    {
        internal static BwtPatchResult Compile(
            IEnumerable<CodeInstruction> instructions,
            MethodBase original,
            BwtCallRedirectProfile profile)
        {
            return Compile(instructions, original, profile, BwtBuildIdentity.From(original));
        }

        internal static BwtPatchResult Compile(
            IEnumerable<CodeInstruction> instructions,
            MethodBase original,
            BwtCallRedirectProfile profile,
            BwtBuildIdentity selectedBuild)
        {
            if (profile == null)
                return BwtExactProfileExecutor.Reject(
                    instructions, original, "BWT.ProfileCompiler", PatchDiagnosticCode.InvalidPlan,
                    "No call-redirect profile was selected.");
            if (!profile.Target.Matches(original, selectedBuild))
                return BwtExactProfileExecutor.Reject(
                    instructions, original, profile.Id, PatchDiagnosticCode.UnsupportedMethodContext,
                    "The target does not match the exact profile identity " + profile.Target.Describe() + ".");

            string bindingError = profile.ValidateBindings();
            if (bindingError != null)
                return BwtExactProfileExecutor.Reject(
                    instructions, original, profile.Id, PatchDiagnosticCode.UnsupportedSignature,
                    "The profile binding contract was rejected: " + bindingError + ".");

            if (profile == BwtCallRedirectProfiles.PawnLabelCloseWorkTab)
            {
                var code = instructions.ToList();
                MethodInfo partnerClose = code.Select(instruction => instruction?.operand as MethodInfo)
                    .FirstOrDefault(NumbersPresentation.IsCloseCall);
                if (partnerClose != null && !code.Any(instruction =>
                    Equals(instruction?.operand, profile.Source.Method)))
                {
                    for (int index = 0; index < code.Count; index++)
                    {
                        if (code[index]?.opcode == OpCodes.Callvirt && Equals(code[index].operand, partnerClose))
                            code[index] = IlInstructionSnapshot.CloneInstruction(code[index], OpCodes.Call);
                    }

                    return BwtExactProfileRecipes.RedirectCall(code, original, partnerClose,
                        AccessTools.Method(typeof(PawnLabelCloseAdapter), nameof(PawnLabelCloseAdapter.MaybeCloseNumbersTab)),
                        profile.Id, profile.Cardinality, PatchRequirement.Required);
                }
                instructions = code;
            }

            return BwtExactProfileRecipes.RedirectCall(
                instructions,
                original,
                profile.Source.Method,
                profile.Replacement.Method,
                profile.Id,
                profile.Cardinality,
                PatchRequirement.Required);
        }
    }

    internal static class NumbersPresentation
    {
        internal const string HarmonyOwner = "mehni.rimworld.numbers";

        private static readonly BwtBuildIdentity SupportedBuild = new BwtBuildIdentity(
            "Numbers", "1.0.0.0", new Guid("161a1c70-54ae-4a96-95df-5b3b708a95d7"));

        internal static bool IsWordWrapCall(MethodInfo method)
        {
            return method?.DeclaringType?.FullName == "Numbers.Numbers_Utility" &&
                method.Name == "WordWrapAt" && method.IsStatic && SupportedBuild.Equals(BwtBuildIdentity.From(method));
        }

        internal static bool IsCloseCall(MethodInfo method)
        {
            return method?.DeclaringType?.FullName == "Numbers.Numbers" &&
                method.Name == "SodThisImOut" && method.IsStatic && method.ReturnType == typeof(void) &&
                SupportedBuild.Equals(BwtBuildIdentity.From(method));
        }

        internal static Action<MainTabsRoot, bool> BindClose()
        {
            MethodInfo method = AccessTools.Method(AccessTools.TypeByName("Numbers.Numbers"),
                "SodThisImOut", new[] { typeof(MainTabsRoot), typeof(bool) });
            return IsCloseCall(method)
                ? (Action<MainTabsRoot, bool>)Delegate.CreateDelegate(typeof(Action<MainTabsRoot, bool>), method)
                : null;
        }
    }

    internal static class BwtCallRedirectConsumers
    {
        internal static IEnumerable<CodeInstruction> ApplyTipPriorityLookup(
            IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            BwtPatchResult result = BwtCallRedirectCompiler.Compile(
                instructions, original, BwtCallRedirectProfiles.TipPriorityLookup);
            return result;
        }

        internal static IEnumerable<CodeInstruction> ApplyPawnLabelCloseWorkTab(
            IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            BwtPatchResult result = BwtCallRedirectCompiler.Compile(
                instructions, original, BwtCallRedirectProfiles.PawnLabelCloseWorkTab);
            return result;
        }
    }

}
