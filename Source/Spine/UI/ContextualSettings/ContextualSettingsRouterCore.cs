using System;
using System.Collections.Generic;

namespace Spine.UI.ContextualSettings
{
    internal static class ContextualTooltipComposition
    {
        internal static string FeatureOnly(string featureTooltip)
        {
            return LegacyBcl.IsNullOrWhiteSpace(featureTooltip)
                ? null
                : LegacyBcl.TrimEndWhitespace(featureTooltip);
        }
    }

    internal enum ContextualPointerEventType
    {
        None,
        MouseDown,
        MouseMove,
        Repaint
    }

#if RWT_LEGACY_BCL
    internal struct ContextualHitRect : IEquatable<ContextualHitRect>
#else
    internal readonly struct ContextualHitRect : IEquatable<ContextualHitRect>
#endif
    {
        internal ContextualHitRect(float x, float y, float width, float height)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }

#if RWT_LEGACY_BCL
        internal float X;
        internal float Y;
        internal float Width;
        internal float Height;
#else
        internal float X { get; }
        internal float Y { get; }
        internal float Width { get; }
        internal float Height { get; }
#endif

        internal bool Contains(float x, float y) =>
            x >= X && y >= Y && x < X + Width && y < Y + Height;

        public bool Equals(ContextualHitRect other) =>
            X.Equals(other.X) && Y.Equals(other.Y) &&
            Width.Equals(other.Width) && Height.Equals(other.Height);

        public override bool Equals(object obj) =>
            obj is ContextualHitRect other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = X.GetHashCode();
                hash = (hash * 397) ^ Y.GetHashCode();
                hash = (hash * 397) ^ Width.GetHashCode();
                return (hash * 397) ^ Height.GetHashCode();
            }
        }
    }

#if RWT_LEGACY_BCL
    internal struct ContextualPointerEvent
#else
    internal readonly struct ContextualPointerEvent
#endif
    {
        internal ContextualPointerEvent(
            ContextualPointerEventType type,
            int button,
            bool alt,
            float x,
            float y)
        {
            Type = type;
            Button = button;
            Alt = alt;
            X = x;
            Y = y;
        }

#if RWT_LEGACY_BCL
        internal ContextualPointerEventType Type;
        internal int Button;
        internal bool Alt;
        internal float X;
        internal float Y;
#else
        internal ContextualPointerEventType Type { get; }
        internal int Button { get; }
        internal bool Alt { get; }
        internal float X { get; }
        internal float Y { get; }
#endif

        internal bool IsContextualClick =>
            Type == ContextualPointerEventType.MouseDown && Button == 0 && Alt;
    }

    internal sealed class ContextualBindingRecord
    {
        internal string ConsumerId;
        internal ContextualHitRect Rect;
        internal ContextualSettingsTarget Target;
        internal int Priority;
        internal long RegistrationOrder;
        internal long Frame;
    }

    internal sealed class ContextualSettingsRouterCore
    {
        private readonly List<ContextualBindingRecord> registrations =
            new List<ContextualBindingRecord>();
        private readonly HashSet<string> consumers =
            new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<RegistrationKey> registrationKeys = new HashSet<RegistrationKey>();
        private long nextRegistrationOrder;

        internal int ConsumerCount => consumers.Count;
        internal int RegistrationCount => registrations.Count;

        internal void Acquire(string consumerId)
        {
            if (!LegacyBcl.IsNullOrWhiteSpace(consumerId))
            {
                consumers.Add(consumerId);
            }
        }

        internal void Release(string consumerId)
        {
            consumers.Remove(consumerId);
            for (int i = registrations.Count - 1; i >= 0; i--)
                if (registrations[i].ConsumerId == consumerId) RemoveRegistrationAt(i);
        }

        internal bool Register(
            string consumerId,
            ContextualHitRect rect,
            ContextualSettingsTarget target,
            int priority,
            long frame)
        {
            if (!consumers.Contains(consumerId) || rect.Width <= 0f || rect.Height <= 0f)
            {
                return false;
            }

            Prune(frame);
            if (!registrationKeys.Add(new RegistrationKey(consumerId, rect, target, priority, frame)))
                return false;

            registrations.Add(new ContextualBindingRecord
            {
                ConsumerId = consumerId,
                Rect = rect,
                Target = target,
                Priority = priority,
                RegistrationOrder = ++nextRegistrationOrder,
                Frame = frame
            });
            return true;
        }

        internal bool TryRoute(
            ContextualPointerEvent pointerEvent,
            long frame,
            out ContextualBindingRecord winner)
        {
            winner = null;
            if (!pointerEvent.IsContextualClick)
            {
                return false;
            }

            Prune(frame);
            for (int i = 0; i < registrations.Count; i++)
            {
                ContextualBindingRecord candidate = registrations[i];
                if (!consumers.Contains(candidate.ConsumerId) ||
                    !candidate.Rect.Contains(pointerEvent.X, pointerEvent.Y) ||
                    candidate.Frame > frame)
                {
                    continue;
                }

                if (winner == null || Compare(candidate, winner) > 0)
                {
                    winner = candidate;
                }
            }

            return winner != null;
        }

        internal bool TryRouteWithFallback(
            ContextualPointerEvent pointerEvent,
            long frame,
            string consumerId,
            ContextualHitRect rect,
            ContextualSettingsTarget target,
            int priority,
            out ContextualBindingRecord winner)
        {
            if (TryRoute(pointerEvent, frame, out winner)) return true;

            return pointerEvent.IsContextualClick &&
                Register(consumerId, rect, target, priority, frame) &&
                TryRoute(pointerEvent, frame, out winner);
        }

        private long lastPrunedFrame = long.MinValue;

        private void Prune(long frame)
        {
            if (frame == lastPrunedFrame) return;
            lastPrunedFrame = frame;
            for (int i = registrations.Count - 1; i >= 0; i--)
                if (registrations[i].Frame < frame - 1) RemoveRegistrationAt(i);
        }

        private void RemoveRegistrationAt(int index)
        {
            ContextualBindingRecord record = registrations[index];
            registrationKeys.Remove(new RegistrationKey(
                record.ConsumerId, record.Rect, record.Target, record.Priority, record.Frame));
            registrations.RemoveAt(index);
        }

        private struct RegistrationKey : IEquatable<RegistrationKey>
        {
            private readonly string consumerId;
            private readonly ContextualHitRect rect;
            private readonly ContextualSettingsTarget target;
            private readonly int priority;
            private readonly long frame;

            internal RegistrationKey(string consumerId, ContextualHitRect rect,
                ContextualSettingsTarget target, int priority, long frame)
            {
                this.consumerId = consumerId;
                this.rect = rect;
                this.target = target;
                this.priority = priority;
                this.frame = frame;
            }

            public bool Equals(RegistrationKey other) => consumerId == other.consumerId &&
                rect.Equals(other.rect) && TargetsEqual(target, other.target) &&
                priority == other.priority && frame == other.frame;

            public override bool Equals(object obj) => obj is RegistrationKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = consumerId.GetHashCode();
                    hash = (hash * 397) ^ rect.GetHashCode();
                    hash = (hash * 397) ^ (int)target.Level;
                    hash = (hash * 397) ^ (target.SettingId == null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode(target.SettingId));
                    hash = (hash * 397) ^ (target.FallbackGroupId == null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode(target.FallbackGroupId));
                    hash = (hash * 397) ^ priority;
                    return (hash * 397) ^ frame.GetHashCode();
                }
            }
        }

        private static int Compare(
            ContextualBindingRecord left,
            ContextualBindingRecord right)
        {
            int result = left.Target.Level.CompareTo(right.Target.Level);
            if (result != 0)
            {
                return result;
            }

            result = left.Priority.CompareTo(right.Priority);
            return result != 0
                ? result
                : left.RegistrationOrder.CompareTo(right.RegistrationOrder);
        }

        private static bool TargetsEqual(
            ContextualSettingsTarget left,
            ContextualSettingsTarget right) =>
            left.Level == right.Level &&
            string.Equals(left.SettingId, right.SettingId, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(left.FallbackGroupId, right.FallbackGroupId, StringComparison.OrdinalIgnoreCase);
    }

    internal sealed class DeferredContextualActionQueue
    {
        private volatile Action pending;

        internal bool HasPending => pending != null;

        internal bool Enqueue(Action action)
        {
            if (action == null || pending != null)
            {
                return false;
            }

            pending = action;
            return true;
        }

        internal Action Take()
        {
            Action action = pending;
            pending = null;
            return action;
        }

        internal bool Drain(Action<Exception> onFailure = null)
        {
            Action action = Take();
            if (action == null)
            {
                return false;
            }

            try
            {
                action();
            }
            catch (Exception exception)
            {
                onFailure?.Invoke(exception);
            }

            return true;
        }

        internal void Clear() => pending = null;
    }

#if RWT_LEGACY_BCL
    internal struct ContextualNavigationCandidate
#else
    internal readonly struct ContextualNavigationCandidate
#endif
    {
        internal ContextualNavigationCandidate(
            string id,
            bool available,
            bool visibleInSimple)
        {
            Id = id;
            Available = available;
            VisibleInSimple = visibleInSimple;
        }

#if RWT_LEGACY_BCL
        internal string Id;
        internal bool Available;
        internal bool VisibleInSimple;
#else
        internal string Id { get; }
        internal bool Available { get; }
        internal bool VisibleInSimple { get; }
#endif
    }

#if RWT_LEGACY_BCL
    internal struct ContextualNavigationPlan
#else
    internal readonly struct ContextualNavigationPlan
#endif
    {
        internal ContextualNavigationPlan(
            string targetId,
            bool useSimpleView,
            bool includeChildren)
        {
            TargetId = targetId;
            UseSimpleView = useSimpleView;
            IncludeChildren = includeChildren;
        }

#if RWT_LEGACY_BCL
        internal string TargetId;
        internal bool UseSimpleView;
        internal bool IncludeChildren;
#else
        internal string TargetId { get; }
        internal bool UseSimpleView { get; }
        internal bool IncludeChildren { get; }
#endif
        internal bool IsRoot => string.IsNullOrEmpty(TargetId);
    }

    internal static class ContextualNavigationResolver
    {
        internal static ContextualNavigationPlan Resolve(
            ContextualSettingsTarget requested,
            Func<string, ContextualNavigationCandidate> lookup)
        {
            if (requested.Level == ContextualSettingsTargetLevel.Root || lookup == null)
            {
                return default(ContextualNavigationPlan);
            }

            ContextualNavigationCandidate candidate = lookup(requested.SettingId);
            bool fellBack = false;
            if (!candidate.Available &&
                requested.Level == ContextualSettingsTargetLevel.Exact &&
                !string.IsNullOrEmpty(requested.FallbackGroupId))
            {
                candidate = lookup(requested.FallbackGroupId);
                fellBack = true;
            }

            return candidate.Available
                ? new ContextualNavigationPlan(
                    candidate.Id,
                    candidate.VisibleInSimple,
                    requested.Level == ContextualSettingsTargetLevel.Group || fellBack)
                : default(ContextualNavigationPlan);
        }
    }

    internal static class ContextualPresentationMath
    {
        internal static float CenteredScroll(
            float targetY,
            float viewportHeight,
            float focusedRowHeight,
            float contentHeight)
        {
            float maximum = Math.Max(0f, contentHeight - viewportHeight);
            float centered = targetY - ((viewportHeight - focusedRowHeight) * 0.5f);
            return Math.Max(0f, Math.Min(centered, maximum));
        }

        internal static bool IsHighlightActive(
            float now,
            float startedAt,
            float lifetime) =>
            lifetime > 0f && now - startedAt <= lifetime;
    }
}
