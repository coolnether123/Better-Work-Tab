using System;
using System.IO;

namespace BetterWorkTab.WorkloadsV2.Deterministic
{
    internal static class CompactWorkTabCoexistenceTests
    {
        internal static void Run()
        {
            string root = TestSupport.FindRepositoryRoot(
                Path.Combine("About", "About.xml"), "Compact Work Tab coexistence");
            string metadata = File.ReadAllText(Path.Combine(root, "About", "About.xml"));
            TestAssert.False(
                metadata.IndexOf("CompactWorkTab", StringComparison.OrdinalIgnoreCase) >= 0,
                "BWT must allow players to activate Compact Work Tab alongside it");

            string window = File.ReadAllText(Path.Combine(root, "Source", "UI", "MainTabWindow_BetterWork.cs"));
            TestAssert.Contains(window, "CompactWorkTabCompatibility.EnterWorkWindow()",
                "BWT must restrict Compact's Harmony guards to its own window");
        }
    }
}
