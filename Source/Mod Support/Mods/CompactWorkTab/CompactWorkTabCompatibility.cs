using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace Better_Work_Tab.ModSupport.Mods.CompactWorkTab
{
    internal static class CompactWorkTabCompatibility
    {
        internal const string PackageId = "mlie.compactworktab";

        [ThreadStatic]
        private static bool inWorkWindow;

        internal static bool Installed { get; private set; }
        internal static bool InWorkWindow => inWorkWindow;

        // Both Compact versions patch in their Mod constructor. Install after the
        // constructors in either load order, and leave their registered hooks in place.
        internal static void Install(Harmony harmony)
        {
            if (Installed || ModLister.GetActiveModWithIdentifier(PackageId, ignorePostfix: true) == null)
                return;

            Type priorityWorker = typeof(PawnColumnWorker_WorkPriority);
            int matched = Guard(harmony, priorityWorker, nameof(PawnColumnWorker_WorkPriority.DoHeader), isPrefix: true);
            matched += Guard(harmony, priorityWorker, nameof(PawnColumnWorker_WorkPriority.GetMinHeaderHeight), isPrefix: false);
            matched += Guard(harmony, priorityWorker, "DoCell", isPrefix: false);
            matched += Guard(harmony, typeof(PawnColumnWorker_RemainingSpace), nameof(PawnColumnWorker_RemainingSpace.GetMinWidth), isPrefix: true);
            matched += Guard(harmony, typeof(PawnTable), "RecacheIfDirty", isPrefix: false);
            Installed = true;

            const int expected = 5;
            string message = $"[BWT][Compact Work Tab] Matched {matched} of {expected} compatibility guards.";
            if (matched < expected)
                Log.Warning(message);
            else
                Log.Message(message);
        }

        private static int Guard(Harmony harmony, Type targetType, string methodName, bool isPrefix)
        {
            MethodInfo target = AccessTools.DeclaredMethod(targetType, methodName);
            HarmonyLib.Patches patches = target == null ? null : Harmony.GetPatchInfo(target);
            if (patches == null)
                return 0;

            int matched = 0;
            IReadOnlyCollection<Patch> candidates = isPrefix ? patches.Prefixes : patches.Postfixes;
            string compactPatchType = "CompactWorkTab.Patches." + targetType.Name + "_" + methodName;
            foreach (Patch patch in candidates)
            {
                MethodInfo method = patch.PatchMethod;
                Type declaringType = method.DeclaringType;
                if (string.Equals(patch.owner, PackageId, StringComparison.OrdinalIgnoreCase) &&
                    declaringType?.FullName == compactPatchType &&
                    declaringType.Assembly.GetName().Name == "CompactWorkTab")
                {
                    harmony.Patch(method, prefix: new HarmonyMethod(
                        typeof(CompactWorkTabCompatibility),
                        isPrefix ? nameof(RunVanillaInsideWorkWindow) : nameof(SkipInsideWorkWindow)));
                    matched++;
                }
            }
            return matched;
        }

        // Compact's boolean prefixes skip vanilla by returning false. When
        // suppressed, return true to keep the rest of the vanilla patch chain.
        private static bool RunVanillaInsideWorkWindow(ref bool __result)
        {
            if (!inWorkWindow)
                return true;

            __result = true;
            return false;
        }

        private static bool SkipInsideWorkWindow() => !inWorkWindow;

        internal static WorkWindowScope EnterWorkWindow() => new WorkWindowScope(inWorkWindow);

        internal readonly struct WorkWindowScope : IDisposable
        {
            private readonly bool previous;

            internal WorkWindowScope(bool previous)
            {
                this.previous = previous;
                inWorkWindow = true;
            }

            public void Dispose() => inWorkWindow = previous;
        }
    }
}
