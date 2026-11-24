using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;

namespace Better_Work_Tab.ModSupport.Mods.DragSelect
{
    internal static class DragSelectPriorityInput
    {
        private const string HarmonyOwner = "Telardo.DragSelect";
        private static readonly MethodInfo ReadGesture = FindGestureReader();
        private static readonly FieldInfo RightDragging =
            ReadGesture?.DeclaringType?.GetField("_rightDragging", BindingFlags.Static | BindingFlags.NonPublic) ??
            ReadGesture?.DeclaringType?.GetField("rightDragging", BindingFlags.Static | BindingFlags.NonPublic);

        internal static bool IsAvailable => RightDragging?.FieldType == typeof(bool);

        private static MethodInfo FindGestureReader()
        {
            var drawWorkBox = AccessTools.Method(typeof(WidgetsWork), nameof(WidgetsWork.DrawWorkBoxFor));
            var patch = Harmony.GetPatchInfo(drawWorkBox)?.Transpilers.FirstOrDefault(candidate =>
                candidate.owner == HarmonyOwner &&
                candidate.PatchMethod.DeclaringType?.FullName == "DragSelect.HarmonyPatch_WidgetsWork" &&
                candidate.PatchMethod.Name == "AddDraggableButtonForNumber");
            var utility = patch?.PatchMethod.DeclaringType.Assembly.GetType("DragSelect.DraggingUtility");
            var reader = utility?.GetMethod(
                "ButtonInvisibleDraggable",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(Rect), typeof(bool), typeof(int?) },
                null);
            var result = reader?.ReturnType;
            return result?.IsEnum == true &&
                Enum.GetName(result, Enum.ToObject(result, 1)) == "LeftPressed" &&
                Enum.GetName(result, Enum.ToObject(result, 4)) == "RightPressed"
                ? reader
                : null;
        }

        internal static int ReadButton(Rect rect, out bool erase)
        {
            // The numbered-cell transpiler drops the button and vanilla then reads
            // Event.current.button, which need not describe the hardware gesture.
            int gesture = Convert.ToInt32(ReadGesture.Invoke(null, new object[] { rect, true, null }));
            erase = gesture == 4 && (bool)RightDragging.GetValue(null);
            return gesture == 1 ? 0 : gesture == 4 ? 1 : -1;
        }
    }
}
