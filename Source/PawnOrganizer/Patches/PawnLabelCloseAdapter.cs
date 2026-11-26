using RimWorld;
using System;
using Better_Work_Tab.Features.Patches.Profiles;

namespace Better_Work_Tab.PawnOrganizer.Patches
{
    internal static class PawnLabelCloseAdapter
    {
        private static readonly Lazy<Action<MainTabsRoot, bool>> CloseNumbersTab =
            new Lazy<Action<MainTabsRoot, bool>>(NumbersPresentation.BindClose);

        internal static void MaybeCloseWorkTab(MainTabsRoot root, bool playSound)
        {
            if (ShouldCloseWorkTab()) root?.EscapeCurrentTab(playSound);
        }

        internal static bool ShouldCloseWorkTab()
        {
            return !(BetterWorkTabMod.Settings?.disableLeftClickClose ?? false);
        }

        internal static void MaybeCloseNumbersTab(MainTabsRoot root, bool playSound)
        {
            if (ShouldCloseWorkTab()) CloseNumbersTab.Value?.Invoke(root, playSound);
        }
    }
}
