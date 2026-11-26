using System;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace Better_Work_Tab.Features.RaisedPriorityMaximum
{
    internal static class WorkReworkPrioritySupport
    {
        private static Func<int> readMaximum;
        private static FieldInfo parentCommandDepth;

        internal static bool IsAvailable => readMaximum != null;
        internal static int Maximum => readMaximum?.Invoke() ?? PriorityConstants.VanillaMax;

        internal static string InitializeConflict()
        {
            if (ModLister.GetActiveModWithIdentifier("diablood.workrework", ignorePostfix: true) == null)
            {
                return null;
            }

            const string ownership = "Work Rework owns the work-box and header wrap, a separate 1–9 cap, and the grouped child priority resets. ";
            try
            {
                Type mod = AccessTools.TypeByName("WorkRework.WorkReworkMod");
                Type scope = mod?.Assembly.GetType("WorkRework.ParentGroupCommandScope");
                MethodInfo maximum = mod == null ? null : AccessTools.PropertyGetter(mod, "MaximumPriority");
                FieldInfo depth = scope == null ? null : AccessTools.Field(scope, "Depth");
                if (maximum != null && maximum.IsStatic && maximum.ReturnType == typeof(int) &&
                    depth != null && depth.IsStatic && !depth.IsInitOnly && depth.FieldType == typeof(int) &&
                    depth.IsDefined(typeof(ThreadStaticAttribute), inherit: false))
                {
                    readMaximum = (Func<int>)Delegate.CreateDelegate(typeof(Func<int>), maximum);
                    parentCommandDepth = depth;
                    return ownership + "Better Work Tab uses that range and reset scope instead of installing its own raised range.";
                }
            }
            catch (ArgumentException)
            {
            }
            catch (MemberAccessException)
            {
            }

            return ownership + "This Work Rework build does not expose the expected range and reset scope. Better Work Tab does not install its own raised range.";
        }

        internal static ParentCommand EnterParentCommand() => new ParentCommand(parentCommandDepth);

        internal readonly struct ParentCommand : IDisposable
        {
            private readonly FieldInfo depth;
            private readonly int previousDepth;

            internal ParentCommand(FieldInfo depth)
            {
                this.depth = depth;
                previousDepth = depth == null ? 0 : (int)depth.GetValue(null);
                depth?.SetValue(null, previousDepth + 1);
            }

            public void Dispose() => depth?.SetValue(null, previousDepth);
        }
    }
}
