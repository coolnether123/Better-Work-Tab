using Better_Work_Tab.Features.Tutorial;
using UnityEngine;

namespace BetterWorkTab.WorkloadsV2.Deterministic
{
    internal static class TutorialDockTests
    {
        internal static void Run()
        {
            var workTab = new Rect(24f, 480f, 1200f, 200f);
            var screen = new Vector2(1280f, 720f);
            Rect card = BWTTutorialDock.Above(workTab, screen, 420f, 180f);
            TestAssert.Equal(workTab.xMin, card.xMin, "The welcome card aligns to the Work tab.");
            TestAssert.Equal(workTab.yMin - 12f, card.yMax, "The card clears the Work tab.");
            TestAssert.Equal(180f, card.height, "A card that fits keeps its measured height.");

            Rect strip = BWTTutorialDock.Above(workTab, screen, workTab.width, 40f);
            TestAssert.Equal(40f, strip.height, "The strip fits in one row.");
            TestAssert.Equal(workTab.yMin - 12f, strip.yMax, "The strip leaves all Work grid rows intact.");

            workTab = new Rect(900f, 160f, 400f, 520f);
            card = BWTTutorialDock.Above(workTab, screen, 420f, 180f);
            TestAssert.Equal(12f, card.yMin, "The screen top limits tall cards.");
            TestAssert.Equal(1268f, card.xMax, "The screen right edge limits card placement.");
            TestAssert.Equal(workTab.yMin - 12f, card.yMax, "Clamping preserves the Work tab gap.");
        }
    }
}
