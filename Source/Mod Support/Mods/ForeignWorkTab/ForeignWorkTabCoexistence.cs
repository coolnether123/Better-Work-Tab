using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Better_Work_Tab.Features.RaisedPriorityMaximum;
using Better_Work_Tab.Features.WorkGiverReassignments;
using Better_Work_Tab.ModSupport.Mods.FluffyWorkTab;
using Better_Work_Tab.UI;
using Better_Work_Tab.UI.WorkGrid.Compatibility;
using Better_Work_Tab.UI.WorkGrid.Projection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace Better_Work_Tab.ModSupport.Mods.ForeignWorkTab
{
    internal static class ForeignWorkTabCoexistence
    {
        private static Type windowType;
        private static Assembly partnerAssembly;
        private static string identity;
        private static string label;
        private static string bwtChoice;
        private static string partnerChoice;
        private static bool choiceShown;
        private static bool hasVanillaWorkControls;
        private static Type temporaryWindowType;
        private static Type requestedWindowType;

        internal static bool OwnsWorkTab =>
            temporaryWindowType != null || (identity != null &&
            BetterWorkTabMod.Settings?.foreignWorkTabChoice == partnerChoice);

        internal static Type PreferredWindowType => temporaryWindowType ?? (OwnsWorkTab ? windowType : null);

        [HarmonyPatch(typeof(StaticConstructorOnStartupUtility), nameof(StaticConstructorOnStartupUtility.CallAll))]
        private static class CaptureAfterStaticConstructors
        {
            [HarmonyPriority(Priority.Last)]
            private static void Postfix()
            {
                WorkGridVanillaCompatibilityPolicy.DetectPartnerWorkBoxes();
                WorkGridVanillaCompatibilityPolicy.DetectPartnerHeaders();
                WorkGridVanillaCompatibilityPolicy.BindWorkTypeEditor();
                Patch_JobGiver_Work_PawnCanUseWorkGiver.DetectMiscRobots();
                DetectVanillaWorkControls();
                PartnerWorkDispatch.Bind();
                FluffyWorkTabCoexistence.ApplyDesiredOwner();
            }
        }

        internal static void Capture(MainButtonDef work)
        {
            Type candidate = work?.tabWindowClass;
            if (candidate == null || candidate == typeof(MainTabWindow_BetterWork) ||
                candidate == temporaryWindowType)
                return;

            if (candidate == typeof(MainTabWindow_Work))
            {
                if (windowType == null || windowType == candidate)
                    CaptureVanillaRenderer();
                return;
            }

            ModContentPack mod = FindOwner(candidate.Assembly);
            if (candidate.FullName == "WorkTab.MainTabWindow_WorkTab" &&
                !IsReworkedWorkTab(mod))
            {
                return;
            }

            if (candidate.Assembly != typeof(MainTabWindow_Work).Assembly &&
                IsSupportedWindow(candidate))
            {
                SetPartner(candidate, candidate, mod);
            }
        }

        private static void CaptureVanillaRenderer()
        {
            // These partners supply a replacement renderer as a prefix on the
            // vanilla Work window. Bind the exact patch type from its assembly.
            var workDraw = AccessTools.Method(typeof(MainTabWindow_Work), nameof(MainTabWindow_Work.DoWindowContents));
            var patches = Harmony.GetPatchInfo(workDraw);
            if (patches == null)
                return;

            foreach (Patch prefix in patches.Prefixes)
            {
                Type patch = prefix.PatchMethod.DeclaringType;
                string assembly = patch?.Assembly.GetName().Name;
                if ((assembly == "UIRethemedWork" && patch.Name == "Patch_MainTabWindow_Work_DoWindowContents") ||
                    (assembly == "EnhancedWorkTab" && patch.Name == "MainTabWindowWork_DoWindowContents_Patch"))
                {
                    SetPartner(typeof(MainTabWindow_Work), patch, FindOwner(patch.Assembly));
                    return;
                }
            }
        }

        private static void DetectVanillaWorkControls()
        {
            var workDraw = AccessTools.Method(typeof(MainTabWindow_Work), nameof(MainTabWindow_Work.DoWindowContents));
            var patches = Harmony.GetPatchInfo(workDraw);
            if (patches == null)
                return;

            hasVanillaWorkControls = patches.Transpilers.Any(patch =>
                patch.PatchMethod.DeclaringType?.Assembly.GetName().Name == "GW_WorkManager" &&
                patch.PatchMethod.DeclaringType.FullName ==
                    "GW_WorkManager.GW_WorkManager_MainTabWindow_Work_MovePriorityLegend") ||
                patches.Postfixes.Any(postfix =>
            {
                Type patch = postfix.PatchMethod.DeclaringType;
                string assembly = patch?.Assembly.GetName().Name;
                return (assembly == "AutoPriorities" &&
                        patch.FullName == "AutoPriorities.HarmonyPatches.WorkTabAddButtonToOpenAutoPrioritiesWindow") ||
                       (assembly == "Automated_Work_Assignment" &&
                        patch.FullName == "Automated_Work_Assignment.HarmonyPatches" &&
                        postfix.PatchMethod.Name == "WorkTabPostfix") ||
                       (assembly == "ColonyForeman" && patch.FullName == "ColonyForeman.WorkTabControlsPatch");
            });
        }

        private static bool IsSupportedWindow(Type type) =>
            typeof(MainTabWindow).IsAssignableFrom(type) &&
            !type.IsAbstract && type.GetConstructor(Type.EmptyTypes) != null;

        internal static bool IsReworkedWorkTab(Type type) =>
            type != null && IsReworkedWorkTab(FindOwner(type.Assembly));

        private static bool IsReworkedWorkTab(ModContentPack mod) =>
            string.Equals(FluffyWorkTabIdentity.NormalizePackageId(mod?.PackageId),
                "Zzyxzz.WorkTab", StringComparison.OrdinalIgnoreCase);

        private static ModContentPack FindOwner(Assembly assembly) =>
            LoadedModManager.RunningModsListForReading.FirstOrDefault(
                mod => mod.assemblies.loadedAssemblies.Contains(assembly));

        private static void SetPartner(Type window, Type source, ModContentPack mod)
        {
            string detectedIdentity = source.Assembly.GetName().Name + ":" + source.FullName;
            if (identity == detectedIdentity)
                return;

            windowType = window;
            partnerAssembly = source.Assembly;
            identity = detectedIdentity;
            label = mod?.Name ?? source.Assembly.GetName().Name;
            bwtChoice = "bwt|" + detectedIdentity;
            partnerChoice = "partner|" + detectedIdentity;
            choiceShown = false;
            BindPriorityPatches(source.Assembly, IsReworkedWorkTab(mod));
        }

        private static void BindPriorityPatches(Assembly assembly, bool reworked)
        {
            var harmony = new Harmony("Coolnether123.betterworktab.foreignworktab");
            if (reworked)
            {
                GuardPriorityPatch(harmony, assembly, nameof(Pawn_WorkSettings.SetPriority),
                    "Pawn_WorkSettings_SetPriority", true);
                GuardPriorityPatch(harmony, assembly, nameof(Pawn_WorkSettings.GetPriority),
                    "Pawn_WorkSettings_GetPriority", true);
                GuardPriorityPatch(harmony, assembly, "CacheWorkGiversInOrder",
                    "Pawn_WorkSettings_CacheWorkGiversInOrder", true);
            }
            else if (assembly.GetName().Name == "EnhancedWorkTab")
            {
                GuardPriorityPatch(harmony, assembly, nameof(Pawn_WorkSettings.SetPriority),
                    "PawnWorkSettings_SetPriority_Patch", false);
                GuardPriorityPatch(harmony, assembly, nameof(Pawn_WorkSettings.GetPriority),
                    "PawnWorkSettings_GetPriority_Patch", true);
            }
        }

        private static void GuardPriorityPatch(
            Harmony harmony, Assembly assembly, string targetName, string patchTypeName, bool prefix)
        {
            var target = AccessTools.Method(typeof(Pawn_WorkSettings), targetName);
            var patches = target != null ? Harmony.GetPatchInfo(target) : null;
            if (patches == null)
                return;

            foreach (Patch patch in prefix ? patches.Prefixes : patches.Postfixes)
            {
                MethodInfo method = patch.PatchMethod;
                Type type = method.DeclaringType;
                if (type?.Assembly != assembly || type.Name != patchTypeName)
                    continue;

                // Harmony's wrapper calls this method directly. A skipped bool
                // prefix must still tell the wrapper to run the vanilla method.
                string guard = method.ReturnType == typeof(bool)
                    ? nameof(RunPartnerPriorityPrefix)
                    : nameof(RunPartnerPriorityHook);
                harmony.Patch(method, prefix: new HarmonyMethod(typeof(ForeignWorkTabCoexistence), guard));
            }
        }

        private static bool RunPartnerPriorityHook(MethodBase __originalMethod) =>
            OwnsWorkTab && PreferredWindowType == windowType &&
            __originalMethod.DeclaringType?.Assembly == partnerAssembly;

        private static bool RunPartnerPriorityPrefix(MethodBase __originalMethod, ref bool __result)
        {
            if (RunPartnerPriorityHook(__originalMethod))
                return true;

            __result = true;
            return false;
        }

        internal static void OfferChoice()
        {
            BetterWorkTabSettings settings = BetterWorkTabMod.Settings;
            if (identity == null || choiceShown || settings == null || settings.IsPersistenceReadOnly)
                return;

            string savedChoice = settings.foreignWorkTabChoice;
            if (savedChoice == bwtChoice || savedChoice == partnerChoice ||
                (settings.workTabOwnerSelectionMade &&
                 settings.preferredWorkTabOwner == WorkTabOwnerPreference.BetterWorkTab))
            {
                return;
            }

            choiceShown = true;
            LongEventHandler.ExecuteWhenFinished(() =>
            {
                Find.WindowStack.Add(new Dialog_MessageBox(
                    "BWT_ForeignWorkTab_Prompt".Translate(label),
                    "BWT_WorkTabOwner_Better".Translate(),
                    () => Choose(false),
                    "BWT_ForeignWorkTab_UsePartner".Translate(label),
                    () => Choose(true),
                    "BWT_ForeignWorkTab_Title".Translate()));
            });
        }

        internal static void DrawSettingsChoice(ref Rect rect)
        {
            if (identity == null || BetterWorkTabMod.Settings.IsPersistenceReadOnly)
                return;

            Rect row = new Rect(rect.x, rect.y, rect.width, 34f);
            bool partnerSelected = BetterWorkTabMod.Settings.foreignWorkTabChoice == partnerChoice;
            string owner = partnerSelected ? label : "Better Work Tab";
            var description = new Rect(row.x, row.y, row.width / 2f - 6f, row.height);
            var button = new Rect(row.center.x, row.y, row.width / 2f, row.height);
            Widgets.Label(description, "BWT_ForeignWorkTab_Current".Translate(owner));
            if (Widgets.ButtonText(button, partnerSelected
                ? "BWT_WorkTabOwner_Better".Translate()
                : "BWT_ForeignWorkTab_UsePartner".Translate(label)))
            {
                Choose(!partnerSelected);
            }
            rect.yMin += row.height + 4f;
        }

        private static void Choose(bool partner)
        {
            BetterWorkTabSettings settings = BetterWorkTabMod.Settings;
            if (identity == null || settings == null || settings.IsPersistenceReadOnly)
                return;

            temporaryWindowType = null;
            settings.foreignWorkTabChoice = partner ? partnerChoice : bwtChoice;
            settings.Write();
            ApplyOwner(reopenIfOpen: true);
        }

        private static void ApplyOwner(bool reopenIfOpen)
        {
            FluffyWorkTabCoexistence.ApplyDesiredOwner(
                reopenIfOpen: reopenIfOpen, reconcileCompatibility: reopenIfOpen);
            PriorityAuthorityBroker.InvalidateCaches();
            if (Current.ProgramState == ProgramState.Playing)
                WorkPrioritySystem.NotifyManualPrioritiesChanged();
        }

        internal static float DrawOpenPartnerButton(float right, float bottom)
        {
            if ((identity == null && !hasVanillaWorkControls) || OwnsWorkTab ||
                WorkTabEffectiveStateRuntime.IsPreviewActive)
                return right;

            const float width = 130f;
            const float height = 24f;
            Rect rect = new Rect(right - width - 8f, bottom - height - 10f, width, height);
            if (Widgets.ButtonText(rect, (identity == null
                ? "BWT_ForeignWorkTab_OpenControls"
                : "BWT_ForeignWorkTab_Open").Translate()))
            {
                if (windowType == null || !hasVanillaWorkControls || windowType == typeof(MainTabWindow_Work))
                {
                    requestedWindowType = windowType ?? typeof(MainTabWindow_Work);
                }
                else
                {
                    Find.WindowStack.Add(new FloatMenu(new List<FloatMenuOption>
                    {
                        new FloatMenuOption(label, () => requestedWindowType = windowType),
                        new FloatMenuOption("BWT_ForeignWorkTab_OpenControls".Translate(),
                            () => requestedWindowType = typeof(MainTabWindow_Work))
                    }));
                }
            }
            if (label != null)
                TooltipHandler.TipRegion(rect, label);
            return rect.x;
        }

        [HarmonyPatch(typeof(Root_Play), "Update")]
        private static class OpenPartnerAfterWindowUpdate
        {
            private static void Postfix()
            {
                Type requested = requestedWindowType;
                if (requested == null)
                    return;

                requestedWindowType = null;
                if (!(Find.MainTabsRoot?.OpenTab?.TabWindow is MainTabWindow_BetterWork))
                    return;

                temporaryWindowType = requested;
                ApplyOwner(reopenIfOpen: true);
            }
        }

        [HarmonyPatch(typeof(WindowStack), nameof(WindowStack.TryRemove), new[] { typeof(Window), typeof(bool) })]
        private static class RestoreWorkTabAfterPartnerCloses
        {
            private static void Postfix(Window window, bool __result)
            {
                if (temporaryWindowType == null || !__result ||
                    !(window is MainTabWindow tab) || tab.GetType() != temporaryWindowType ||
                    tab.def?.defName != "Work")
                {
                    return;
                }

                temporaryWindowType = null;
                ApplyOwner(reopenIfOpen: false);
            }
        }
    }
}
