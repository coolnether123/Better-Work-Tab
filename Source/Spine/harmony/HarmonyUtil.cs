using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Spine.Harmony.Infrastructure;

namespace Spine.Harmony
{
    /// <summary>
    /// Guarded Harmony patch helpers used by ModAPI and mods.
    /// Use these wrappers when patch application should respect debug, dangerous, and struct-return safety settings.
    /// </summary>
    internal static class HarmonyUtil
    {
        /// <summary>
        /// Marks a Harmony patch class as debug-only.
        /// The patch is skipped unless debug patches are explicitly enabled.
        /// </summary>
        [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
        internal sealed class DebugPatchAttribute : Attribute
        {
            public string Key;
            public DebugPatchAttribute() { }
            public DebugPatchAttribute(string key) { Key = key; }
        }

        /// <summary>
        /// Marks a patch as intentionally high risk.
        /// Dangerous patches require explicit opt-in before <see cref="PatchAll(HarmonyLib.Harmony, Assembly, PatchOptions)"/> applies them.
        /// </summary>
        [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
        internal sealed class DangerousAttribute : Attribute
        {
            public string Reason;
            public DangerousAttribute() { }
            public DangerousAttribute(string reason) { Reason = reason; }
        }

        /// <summary>
        /// Safety and ordering options used while applying Harmony patches.
        /// </summary>
        internal sealed class PatchOptions
        {
            public bool AllowDebugPatches;
            public bool AllowDangerousPatches;
            public bool AllowStructReturns;
            public string[] Before;
            public string[] After;
            public int? Priority;
            public Action<object, string> OnResult;
        }

        private static readonly HashSet<string> SensitiveDeny = new HashSet<string>(StringComparer.Ordinal);

        public static void PatchAll(HarmonyLib.Harmony h, Assembly asm, PatchOptions options)
        {
            if (h == null || LegacyBcl.IsNull(asm)) return;
            if (options == null) options = new PatchOptions();

            foreach (var type in SafeTypes(asm))
            {
                PatchType(h, type, options);
            }
        }

        public static IList<MethodBase> PatchType(HarmonyLib.Harmony h, Type type, PatchOptions options)
        {
            if (h == null || LegacyBcl.IsNull(type)) return new MethodBase[0];
            if (options == null) options = new PatchOptions();

            try
            {
                if (!HasHarmonyPatchAttributes(type)) return new MethodBase[0];

                if (!options.AllowDebugPatches && HasDebugAttribute(type))
                {
                    options.OnResult?.Invoke((object)type, "skipped: DebugPatch not enabled");
                    return new MethodBase[0];
                }

                if (!options.AllowDangerousPatches && HasDangerousAttribute(type))
                {
                    options.OnResult?.Invoke((object)type, "skipped: Dangerous not enabled");
                    return new MethodBase[0];
                }

                var proc = new PatchClassProcessor(h, type);
                var patched = PatchWithOptions(proc, type, options, out bool rejected);
                if (rejected) return new MethodBase[0];

                if (patched != null && patched.Count > 0)
                {
                    foreach (var m in patched)
                        options.OnResult?.Invoke((object)m, "patched");
                    return patched.Cast<MethodBase>().ToList();
                }

                options.OnResult?.Invoke((object)type, "no methods patched");
                return new MethodBase[0];
            }
            catch (Exception ex)
            {
                options.OnResult?.Invoke((object)type, "error: " + ex.Message);
                return new MethodBase[0];
            }
        }

        private const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly Type ProcessorType = typeof(PatchClassProcessor);
        private static readonly FieldInfo PatchMethods = ProcessorType.GetField("patchMethods", InstanceMembers);
        private static readonly FieldInfo AuxiliaryMethods = ProcessorType.GetField("auxilaryMethods", InstanceMembers);
        private static readonly MethodInfo GetBulkMethods = ProcessorType.GetMethod(
            "GetBulkMethods", InstanceMembers, null, Type.EmptyTypes, null);
        private static readonly FieldInfo PatchInfo = ProcessorType.Assembly.GetType("HarmonyLib.AttributePatch")
            ?.GetField("info", BindingFlags.Public | InstanceMembers);
        private static readonly MethodInfo GetOriginalMethod = ProcessorType.Assembly.GetType("HarmonyLib.PatchTools")
            ?.GetMethod("GetOriginalMethod", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                null, new[] { typeof(HarmonyMethod) }, null);
        private static readonly MethodInfo RunPrepare = FindRunPrepare();
        private static readonly MethodInfo GuardedPrepare = typeof(HarmonyUtil).GetMethod(
            nameof(PrepareGuardedPatch), BindingFlags.Static | BindingFlags.NonPublic);
        private static readonly MethodInfo CachedTargets = typeof(HarmonyUtil).GetMethod(
            nameof(ResolveCachedTargets), BindingFlags.Static | BindingFlags.NonPublic);

        private static MethodInfo FindRunPrepare()
        {
            var method = ProcessorType.GetMethods(InstanceMembers)
                .FirstOrDefault(candidate => candidate.Name == "RunMethod" && candidate.IsGenericMethodDefinition &&
                    candidate.GetGenericArguments().Length == 2 && candidate.GetParameters().Length == 4);
            try
            {
                return method?.MakeGenericMethod(typeof(HarmonyPrepare), typeof(bool));
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        [ThreadStatic]
        private static Func<bool> prepare;
        [ThreadStatic]
        private static Func<IEnumerable<MethodBase>> resolveTargets;

        private static List<MethodInfo> PatchWithOptions(
            PatchClassProcessor processor, Type patchType, PatchOptions options, out bool rejected)
        {
            rejected = false;
            var patches = PatchMethods?.GetValue(processor) as System.Collections.IEnumerable;
            var auxiliary = AuxiliaryMethods?.GetValue(processor) as Dictionary<Type, MethodInfo>;
            if (patches == null || auxiliary == null || LegacyBcl.IsNull(GetBulkMethods) ||
                LegacyBcl.IsNull(PatchInfo) || LegacyBcl.IsNull(GetOriginalMethod) || LegacyBcl.IsNull(RunPrepare))
                return PatchWithoutOptions(processor);

            var attributes = new List<HarmonyMethod>();
            foreach (object patch in patches)
            {
                var info = PatchInfo.GetValue(patch) as HarmonyMethod;
                if (info == null) return PatchWithoutOptions(processor);
                attributes.Add(info);
            }
            foreach (HarmonyMethod info in attributes)
            {
                if (options.Before != null) info.before = options.Before;
                if (options.After != null) info.after = options.After;
                if (options.Priority.HasValue) info.priority = options.Priority.Value;
            }

            var bulkHook = typeof(HarmonyTargetMethods);
            var singleHook = typeof(HarmonyTargetMethod);
            bool patchAll = patchType.IsDefined(typeof(HarmonyPatchAll), true);
            auxiliary.TryGetValue(bulkHook, out MethodInfo bulk);
            auxiliary.TryGetValue(singleHook, out MethodInfo single);
            MethodInfo targetHook = bulk ?? single;

            // Only the conventional parameterless selectors received the 1.0.1 struct guard.
            bool guardStructs = !patchAll && !options.AllowStructReturns && LegacyBcl.IsNotNull(targetHook) &&
                (targetHook.Name == "TargetMethods" || targetHook.Name == "TargetMethod") &&
                targetHook.GetParameters().Length == 0;
            bool guardSensitive = !options.AllowDangerousPatches && SensitiveDeny.Count != 0;
            if (HasDangerousAttribute(patchType) || (!guardStructs && !guardSensitive))
                return processor.Patch();

            var prepareHook = typeof(HarmonyPrepare);
            auxiliary.TryGetValue(prepareHook, out MethodInfo originalPrepare);
            var previousPrepare = prepare;
            var previousResolver = resolveTargets;
            MethodBase rejectedTarget = null;
            string rejection = null;
            MethodInfo failedHook = null;
            prepare = () =>
            {
                // Restore Prepare immediately so Harmony also uses it on each individual target.
                if (LegacyBcl.IsNull(originalPrepare)) auxiliary.Remove(prepareHook);
                else auxiliary[prepareHook] = originalPrepare;
                try
                {
                    if (!(bool)RunPrepare.Invoke(processor, new object[] { true, false, null, new object[0] }))
                        return false;
                }
                catch (TargetInvocationException)
                {
                    failedHook = originalPrepare;
                    throw;
                }

                List<MethodBase> targets;
                try
                {
                    targets = (List<MethodBase>)GetBulkMethods.Invoke(processor, null);
                }
                catch (TargetInvocationException exception)
                {
                    // Let genuine selector errors reach Harmony's normal cleanup path.
                    if (!patchAll)
                    {
                        failedHook = targetHook;
                        resolveTargets = () => throw exception.InnerException ?? exception;
                        auxiliary.Remove(singleHook);
                        auxiliary[bulkHook] = CachedTargets;
                    }
                    return true;
                }

                IEnumerable<MethodBase> validationTargets = targets;
                if (targets.Count == 0 && guardSensitive)
                    validationTargets = attributes.Select(info =>
                        (MethodBase)GetOriginalMethod.Invoke(null, new object[] { info }));
                foreach (MethodBase target in validationTargets)
                {
                    if (LegacyBcl.IsNull(target)) continue;
                    if (guardSensitive && SensitiveDeny.Contains(TargetKey(target)))
                        rejection = "skipped: sensitive target requires [Dangerous]";
                    else if (guardStructs && IsStructReturn(target))
                        rejection = "skipped: struct-return target not allowed";
                    if (rejection == null) continue;
                    rejectedTarget = target;
                    return false;
                }

                if (!patchAll && LegacyBcl.IsNotNull(targetHook))
                {
                    resolveTargets = () => targets;
                    auxiliary.Remove(singleHook);
                    auxiliary[bulkHook] = CachedTargets;
                }
                return true;
            };
            auxiliary[prepareHook] = GuardedPrepare;
            try
            {
                var patched = processor.Patch();
                rejected = rejection != null;
                if (rejected) options.OnResult?.Invoke(rejectedTarget, rejection);
                return patched;
            }
            catch (Exception exception) when (LegacyBcl.IsNotNull(failedHook))
            {
                throw new InvalidOperationException(
                    $"{failedHook.DeclaringType.FullName}.{failedHook.Name}: {exception.GetBaseException().Message}",
                    exception);
            }
            finally
            {
                prepare = previousPrepare;
                resolveTargets = previousResolver;
            }
        }

        private static List<MethodInfo> PatchWithoutOptions(PatchClassProcessor processor)
        {
            MMLog.WarnOnce("HarmonyUtil.PatchWithoutOptions",
                "Harmony's guarded installer is unavailable. Applying patches with Harmony defaults.");
            return processor.Patch();
        }

        private static bool PrepareGuardedPatch() => prepare();
        private static IEnumerable<MethodBase> ResolveCachedTargets() => resolveTargets();

        public static bool IsStructReturn(MethodBase m)
        {
            var mi = m as MethodInfo;
            if (LegacyBcl.IsNull(mi)) return false;
            try { return mi.ReturnType.IsValueType && !mi.ReturnType.IsPrimitive && !mi.ReturnType.IsEnum &&
                    mi.ReturnType != typeof(void); }
            catch (Exception ex) { MMLog.WarnOnce("HarmonyUtil.IsStructReturn", "Error checking for struct return: " + ex.Message); return false; }
        }

        private static string TargetKey(MethodBase mb)
        {
            try { return mb.DeclaringType.FullName + "." + mb.Name; }
            catch (Exception ex) { MMLog.WarnOnce("HarmonyUtil.TargetKey", "Error getting target key: " + ex.Message); return "<unknown>"; }
        }

        public static IEnumerable<Type> SafeTypes(Assembly asm)
        {
            try { return asm.GetTypes(); }
            catch (ReflectionTypeLoadException rtle) { return rtle.Types.Where(t => LegacyBcl.IsNotNull(t)); }
            catch (Exception ex) { MMLog.WarnOnce("HarmonyUtil.SafeTypes", "Error getting types from assembly: " + ex.Message); return Enumerable.Empty<Type>(); }
        }

        public static bool HasHarmonyPatchAttributes(Type t)
        {
            try
            {
                if (LegacyBcl.IsNull(t))
                    return false;

                if (CustomAttributeData.GetCustomAttributes(t).Any(a => HasHarmonyAttributeName(GetAttributeTypeName(a))))
                    return true;

                var methods = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                return methods.Any(m => CustomAttributeData.GetCustomAttributes(m).Any(a => HasHarmonyAttributeName(GetAttributeTypeName(a))));
            }
            catch (Exception ex)
            {
                if (!(ex is ReflectionTypeLoadException) && !(ex is TypeLoadException) && !(ex is FileNotFoundException))
                    MMLog.WarnOnce("HarmonyUtil.HasHarmonyPatchAttributes", "Error checking for Harmony attributes: " + ex.Message);
                return false;
            }
        }

        private static bool HasHarmonyAttributeName(string fullName)
        {
            return !string.IsNullOrEmpty(fullName) && fullName.StartsWith("HarmonyLib.Harmony", StringComparison.Ordinal);
        }

        private static string GetAttributeTypeName(CustomAttributeData attribute)
        {
            try
            {
                if (attribute == null)
                    return null;

                // .NET 3.5 does not expose CustomAttributeData.AttributeType.
                // Constructor.DeclaringType is the compatible path for this target.
                if (LegacyBcl.IsNotNull(attribute.Constructor) && LegacyBcl.IsNotNull(attribute.Constructor.DeclaringType))
                    return attribute.Constructor.DeclaringType.FullName;
            }
            catch
            {
            }

            return null;
        }

        public static bool HasDebugAttribute(Type t)
        {
            return HasAttribute<DebugPatchAttribute>(t);
        }

        public static bool HasDangerousAttribute(Type t)
        {
            return HasAttribute<DangerousAttribute>(t);
        }

        private static bool HasAttribute<T>(Type t) where T : Attribute
        {
            try { return t.GetCustomAttributes(typeof(T), false).FirstOrDefault() != null; }
            catch (Exception ex) { MMLog.WarnOnce("HarmonyUtil.HasAttribute", "Error checking for attribute: " + ex.Message); return false; }
        }

    }
}
