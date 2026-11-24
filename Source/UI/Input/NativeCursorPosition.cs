using System;
using System.Runtime.InteropServices;
using UnityEngine;
using Verse;

namespace Better_Work_Tab.UI.Input
{
    /// <summary>
#if RWT_17
    /// Restores the cursor only in the focused game window. Coordinates are client pixels.
#else
    /// Converts RimWorld UI coordinates to the native window client area and moves the OS cursor.
#endif
    /// </summary>
    internal static class NativeCursorPosition
    {
        private const int MoveDelayFrames = 2;
        private const float MoveDurationSeconds = 0.22f;

#if RWT_17
        private static Vector2? _pendingClientPosition;
        private static int _pendingFrame;
        private static Vector2 _moveStartClientPosition;
        private static Vector2 _moveTargetClientPosition;
#else
        private static Vector2? _pendingUiPosition;
        private static int _pendingFrame;
        private static Vector2 _moveStartUiPosition;
        private static Vector2 _moveTargetUiPosition;
#endif
        private static float _moveStartedAt;
        private static bool _isAnimatingMove;

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr hWnd, out NativeRect lpRect);

        [DllImport("user32.dll")]
        private static extern bool ClientToScreen(IntPtr hWnd, ref NativePoint lpPoint);

        [DllImport("user32.dll")]
#if RWT_17
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        [DllImport("user32.dll")]
        private static extern bool SetCursorPos(int x, int y);

        internal static void ScheduleMoveToClientPosition(Vector2 clientPosition)
        {
            if (!Application.isFocused)
            {
                CancelPendingMove();
                return;
            }

            _pendingClientPosition = clientPosition;
            _pendingFrame = Time.frameCount + MoveDelayFrames;
            _moveTargetClientPosition = clientPosition;
            _moveStartClientPosition = GuiMousePosition.TryGetClientPosition(out var currentPosition)
                ? currentPosition
                : clientPosition;
#else
        private static extern bool ScreenToClient(IntPtr hWnd, ref NativePoint lpPoint);

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out NativePoint lpPoint);

        [DllImport("user32.dll")]
        private static extern bool SetCursorPos(int x, int y);

        internal static void ScheduleMoveToUiPosition(Vector2 uiPosition)
        {
            _pendingUiPosition = uiPosition;
            _pendingFrame = Time.frameCount + MoveDelayFrames;
            _moveTargetUiPosition = uiPosition;
            _moveStartUiPosition = TryGetClientPosition(out var currentPosition)
                ? currentPosition
                : uiPosition;
#endif
            _moveStartedAt = 0f;
            _isAnimatingMove = true;
        }

        internal static void CancelPendingMove()
        {
#if RWT_17
            _pendingClientPosition = null;
#else
            _pendingUiPosition = null;
#endif
            _pendingFrame = 0;
            _moveStartedAt = 0f;
            _isAnimatingMove = false;
        }

        internal static void ProcessPendingMove()
        {
#if RWT_17
            if (!Application.isFocused)
            {
                CancelPendingMove();
                return;
            }

            if (!_pendingClientPosition.HasValue || !_isAnimatingMove || Time.frameCount < _pendingFrame)
#else
            if (!_pendingUiPosition.HasValue || !_isAnimatingMove || Time.frameCount < _pendingFrame)
#endif
            {
                return;
            }

            Event evt = Event.current;
            if ((evt != null && evt.type != EventType.Repaint) || AnyMouseButtonDown())
            {
                return;
            }

            if (_moveStartedAt <= 0f)
            {
                _moveStartedAt = Time.realtimeSinceStartup;
            }

            float rawProgress = Mathf.Clamp01((Time.realtimeSinceStartup - _moveStartedAt) / MoveDurationSeconds);
            float eased = Mathf.SmoothStep(0f, 1f, rawProgress);
#if RWT_17
            Vector2 current = Vector2.Lerp(_moveStartClientPosition, _moveTargetClientPosition, eased);
            TryMoveToClientPosition(current);

            if (rawProgress >= 1f)
            {
                _pendingClientPosition = null;
#else
            Vector2 current = Vector2.Lerp(_moveStartUiPosition, _moveTargetUiPosition, eased);
            TryMoveToUiPosition(current);

            if (rawProgress >= 1f)
            {
                _pendingUiPosition = null;
#endif
                _isAnimatingMove = false;
            }
        }

        internal static void DrawPendingMoveCue()
        {
#if RWT_17
            if (!_isAnimatingMove || !_pendingClientPosition.HasValue || Event.current.type != EventType.Repaint)
            {
                return;
            }

            Vector2 current = GuiMousePosition.TryGetClientPosition(out var clientPosition)
                ? clientPosition
                : _moveStartClientPosition;
            current = GuiMousePosition.ToGuiPosition(current);
            Vector2 target = GuiMousePosition.ToGuiPosition(_moveTargetClientPosition);
            Color color = new Color(1f, 0.78f, 0.18f, 0.68f);
            Widgets.DrawLine(current, target, color, 2f);
            Widgets.DrawBoxSolid(new Rect(target.x - 3f, target.y - 3f, 6f, 6f), color);
#else
            if (!_isAnimatingMove || !_pendingUiPosition.HasValue || Event.current.type != EventType.Repaint)
            {
                return;
            }

            Vector2 current = TryGetClientPosition(out var clientPosition)
                ? clientPosition
                : _moveStartUiPosition;
            Color color = new Color(1f, 0.78f, 0.18f, 0.68f);
            Widgets.DrawLine(current, _moveTargetUiPosition, color, 2f);
            Widgets.DrawBoxSolid(new Rect(_moveTargetUiPosition.x - 3f, _moveTargetUiPosition.y - 3f, 6f, 6f), color);
#endif
        }

        private static bool AnyMouseButtonDown()
        {
            return UnityEngine.Input.GetMouseButton(0) ||
                   UnityEngine.Input.GetMouseButton(1) ||
                   UnityEngine.Input.GetMouseButton(2);
        }

#if RWT_17
        internal static bool TryMoveToClientPosition(Vector2 clientPosition)
        {
            if (!Application.isFocused ||
                (Application.platform != RuntimePlatform.WindowsPlayer &&
                 Application.platform != RuntimePlatform.WindowsEditor))
#else
        internal static bool TryGetClientPosition(out Vector2 position)
        {
            position = Vector2.zero;
            if (Application.platform != RuntimePlatform.WindowsPlayer &&
                Application.platform != RuntimePlatform.WindowsEditor)
#endif
            {
                return false;
            }

            try
            {
                IntPtr window = GetForegroundWindow();
#if RWT_17
                if (window == IntPtr.Zero ||
                    GetWindowThreadProcessId(window, out uint processId) == 0 ||
                    processId != (uint)Environment.ProcessId ||
                    !GetClientRect(window, out var clientRect))
#else
                if (window == IntPtr.Zero || !GetCursorPos(out var point))
                {
                    return false;
                }

                if (!ScreenToClient(window, ref point))
                {
                    return false;
                }

                position = new Vector2(point.X, point.Y);
                return true;
            }
            catch
            {
                return false;
            }
        }

        internal static bool TryMoveToUiPosition(Vector2 uiPosition)
        {
            if (Application.platform != RuntimePlatform.WindowsPlayer &&
                Application.platform != RuntimePlatform.WindowsEditor)
            {
                return false;
            }

            try
            {
                IntPtr window = GetForegroundWindow();
                if (window == IntPtr.Zero || !GetClientRect(window, out var clientRect))
#endif
                {
                    return false;
                }

                var point = new NativePoint
                {
#if RWT_17
                    X = Mathf.RoundToInt(Mathf.Clamp(clientPosition.x, clientRect.Left, clientRect.Right)),
                    Y = Mathf.RoundToInt(Mathf.Clamp(clientPosition.y, clientRect.Top, clientRect.Bottom))
#else
                    X = Mathf.RoundToInt(Mathf.Clamp(uiPosition.x, clientRect.Left, clientRect.Right)),
                    Y = Mathf.RoundToInt(Mathf.Clamp(uiPosition.y, clientRect.Top, clientRect.Bottom))
#endif
                };

                if (!ClientToScreen(window, ref point))
                {
                    return false;
                }

                return SetCursorPos(point.X, point.Y);
            }
            catch
            {
                return false;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }
    }
}
