using System;
using System.Reflection;
using Spine.Api;
using Spine.UI.SettingsFramework;
using Verse;

namespace Better_Work_Tab.ModSupport.Mods.Spine
{
    /// <summary>
    /// Owns BWT's optional standalone-Spine negotiation and diagnostics.
    /// Physical assembly selection remains the responsibility of LoadFolders.xml.
    /// </summary>
    internal static class SpineCompatibilityGateway
    {
        internal const string PackageId = "CoolNether123.Spine";
        internal const string ConsumerId = "CoolNether123.BetterWorkTab";

        private const string StandaloneAssemblyName = "Spine";
        private static readonly SemanticVersion MinimumVersion =
            new SemanticVersion(1, 1, 0);

        private static bool initialized;
        private static SpineCompatibilityDecision decision;

        internal static SpineProviderKind Provider
        {
            get
            {
                EnsureInitialized();
                return decision.Provider;
            }
        }

        /// <summary>
        /// The single BWT settings integration point. LoadFolders selects the
        /// external-linked or embedded BWT assembly, and this property validates
        /// that selection before exposing the selected Spine settings host.
        /// </summary>
        internal static IModSettingsFacade Settings
        {
            get
            {
                EnsureInitialized();
                if (!decision.IsCompatible)
                {
                    throw new NotSupportedException(decision.Detail);
                }

                return SpineApi.Settings;
            }
        }

        // Spine 1.1 has the contextual lease but predates configurable gestures.
        private static readonly Func<UnityEngine.Event, bool> MatchSettingsClick =
            ResolveSettingsClick();

        private static Func<UnityEngine.Event, bool> ResolveSettingsClick()
        {
            var method = typeof(SpineApi).Assembly
                .GetType("Spine.UI.ContextualSettings.ContextualSettingsInput")
                ?.GetMethod("IsOpenSettingsClick", new[] { typeof(UnityEngine.Event) });
            return method == null
                ? e => e.button == 0 && e.alt
                : (Func<UnityEngine.Event, bool>)Delegate.CreateDelegate(
                    typeof(Func<UnityEngine.Event, bool>), method);
        }

        internal static bool IsOpenSettingsClick(UnityEngine.Event evt)
        {
            return evt != null && evt.type == UnityEngine.EventType.MouseDown &&
                   MatchSettingsClick(evt);
        }

        // Unity can report Ignore for a synthetic MouseDown inside a GUI window.
        // Read the active preference for labels and target choice, and keep the
        // public matcher as the authority for real input. Spine 1.1 has no preference.
        private static readonly PropertyInfo SettingsGesture = typeof(SpineApi).Assembly
            .GetType("Spine.UI.SettingsFramework.SpineUiPreferenceStore")
            ?.GetProperty("Gesture", BindingFlags.Static | BindingFlags.NonPublic);

        private static string ActiveSettingsGesture =>
            SettingsGesture?.GetValue(null)?.ToString();

        internal static bool SettingsGestureUsesControlAndShift =>
            ActiveSettingsGesture == "CtrlShiftClick";

        internal static string SettingsGestureLabelKey
        {
            get
            {
                switch (ActiveSettingsGesture)
                {
                    case "MiddleClick": return "BWT_Gesture_MiddleClick";
                    case "CtrlShiftClick": return "BWT_Gesture_CtrlShiftClick";
                    default: return "BWT_Gesture_AltClick";
                }
            }
        }

        internal static bool IsSettingsPointerEvent(UnityEngine.Event evt)
        {
            if (evt.type == UnityEngine.EventType.MouseDown)
                return IsOpenSettingsClick(evt);
            if (evt.type != UnityEngine.EventType.MouseUp && evt.type != UnityEngine.EventType.MouseDrag)
                return false;
            return MatchSettingsClick(new UnityEngine.Event(evt) { type = UnityEngine.EventType.MouseDown });
        }

        internal static void ValidateForStartup()
        {
            EnsureInitialized();
            // An incompatible external payload can fail inside Verse's settings reader.
            // Check before Verse can substitute a fresh, writable settings object.
            if (decision.Provider == SpineProviderKind.Standalone && !decision.IsCompatible)
            {
                throw new NotSupportedException(decision.Detail);
            }
        }

        private static void Initialize()
        {
            if (initialized)
            {
                return;
            }

            initialized = true;
            var apiAssembly = typeof(SpineApi).Assembly;
            bool standaloneAssemblyBound = string.Equals(
                apiAssembly.GetName().Name,
                StandaloneAssemblyName,
                StringComparison.Ordinal);
            bool standalonePackageActive = ModsConfig.IsActive(PackageId);
            SpineApiDescriptor descriptor = SpineApi.Runtime.Descriptor;
            var requirement = new SpineRequirement(
                ConsumerId,
                MinimumVersion,
                SpineCompatibilityPolicy.RequiredCapabilities);

            decision = SpineCompatibilityPolicy.Evaluate(
                standalonePackageActive,
                standaloneAssemblyBound,
                descriptor,
                requirement);
        }

        internal static void ReportStartup()
        {
            EnsureInitialized();
            var apiAssembly = typeof(SpineApi).Assembly;
            SpineApiDescriptor descriptor = SpineApi.Runtime.Descriptor;
            string message = "[Better Work Tab][Spine] " + decision.Detail +
                " Provider=" + decision.Provider +
                ", API assembly=" + apiAssembly.GetName().Name +
                ", version=" + descriptor.Version +
                ", capabilities=" + descriptor.Capabilities + ".";
            if (decision.IsCompatible)
            {
                BetterWorkTabMod.DebugLog(message, DebugFeature.General);
            }
            else
            {
                Log.Error(message);
            }
        }

        private static void EnsureInitialized()
        {
            if (!initialized)
            {
                Initialize();
            }
        }
    }
}
