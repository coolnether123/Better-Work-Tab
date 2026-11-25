using System;
using Spine.UI.SettingsFramework;
using Verse;

namespace Better_Work_Tab.ModSupport
{
    /// <summary>
    /// Builds consistent disabled-state explanations for settings supplied by optional mods.
    /// </summary>
    internal static class OptionalModSettingsAvailability
    {
        internal static SettingSuppression Require(
            Func<bool> isAvailable,
            string modName,
            string workshopUrl = null)
        {
            var suppression = new SettingSuppression
            {
                When = _ => isAvailable == null || !isAvailable(),
                ExternalActionUrl = workshopUrl
            };
            // The drawer resolves the reason before measuring or drawing its action.
            // Keep translation in that presentation step, after settings deserialization.
            // Keep the closure loadable while an incompatible Spine assembly is present.
            object actionSettings = suppression;
            suppression.Reason = _ =>
            {
                if (!string.IsNullOrEmpty(workshopUrl))
                {
                    var action = (SettingSuppression)actionSettings;
                    action.ExternalActionLabel = "BWT_Settings_OptionalMod_OpenWorkshop".Translate();
                    action.ExternalActionTooltip = "BWT_Settings_OptionalMod_WorkshopTooltip".Translate(modName);
                }

                return "BWT_Settings_OptionalMod_Required".Translate(modName);
            };
            return suppression;
        }
    }
}
