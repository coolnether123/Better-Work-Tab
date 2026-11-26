using System;
using UnityEngine;

namespace Better_Work_Tab.Features.Tutorial
{
    internal static class BWTTutorialDock
    {
        internal const float Gap = 12f;

        internal static Rect Above(Rect workTab, Vector2 screen, float width, float height)
        {
            width = Math.Min(width, Math.Max(0f, screen.x - Gap * 2f));
            float bottom = Math.Min(workTab.yMin - Gap, screen.y - Gap);
            height = Math.Min(height, Math.Max(0f, bottom - Gap));
            float x = Math.Max(Gap, Math.Min(workTab.xMin, screen.x - Gap - width));
            return new Rect(x, Math.Max(Gap, bottom - height), width, height);
        }
    }
}
