using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Spine.Api;
using Spine.Harmony.Infrastructure;
using Spine.UI.SettingsFramework;
using UnityEngine;
using Verse;

namespace Spine.UI.ContextualSettings
{
    internal sealed class ContextualSettingsService : IContextualSettingsFacade
    {
        internal const string ApiId = "CoolNether123.Spine.ContextualSettings";
        // Embedded and standalone builds can patch the same Root in one process.
        internal static readonly string HarmonyId = SpinePatchOwner.For(ApiId);
        internal static readonly SemanticVersion ApiVersion =
            new SemanticVersion(1, 2, 0);
        private static readonly object Sync = new object();
        private static readonly FieldInfo DialogModField = AccessTools.Field(
            typeof(Dialog_ModSettings),
            "mod");

        private static readonly Func<Rect> CurrentClip = CreateClipGetter();

        private static Func<Rect> CreateClipGetter()
        {
            Type clip = typeof(GUI).Assembly.GetType("UnityEngine.GUIClip");
            MethodInfo getter = clip == null ? null : AccessTools.PropertyGetter(clip, "visibleRect");
            if (LegacyBcl.IsNull(getter)) return null;
            return (Func<Rect>)Delegate.CreateDelegate(typeof(Func<Rect>), null, getter, false);
        }

#if NET10_0_OR_GREATER
        private static bool waylithGroupsUnavailable;

        private static bool TryGetWaylithGeometry(ref Rect rect, bool clip, out Vector2 offset)
        {
            offset = Vector2.zero;
            if (waylithGroupsUnavailable) return false;
            try
            {
                offset = GetWaylithGeometry(ref rect, clip);
                return true;
            }
            catch (Exception error) when (error is MissingMemberException || error is TypeLoadException)
            {
                waylithGroupsUnavailable = true;
                MMLog.WarnOnce("ContextualSettings.WaylithGroups",
                    "Waylith group geometry is unavailable: " + error.Message);
                return false;
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static Vector2 GetWaylithGeometry(ref Rect rect, bool clip)
        {
            var backend = UnityStubs.Gui.GuiBackend.Current;
            int count = backend?.GroupCount ?? 0;
            if (count == 0) return Vector2.zero;

            backend.GetGroup(count - 1, out _, out Vector2 offset);
            if (clip)
            {
                // Each viewport is in its parent's GUI space, before the UI scale.
                Vector2 parentOffset = Vector2.zero;
                for (int i = 0; i < count; i++)
                {
                    backend.GetGroup(i, out Rect viewport, out Vector2 nextOffset);
                    viewport.position += parentOffset - offset;
                    rect = Intersect(rect, viewport);
                    parentOffset = nextOffset;
                }
            }
            return offset;
        }
#endif

        // Keep the settings list's explicit viewport clip as well as the engine's clip.
        [ThreadStatic]
        internal static Rect? SettingsClip;

        internal static Rect ScreenRect(Rect rect)
        {
#if NET10_0_OR_GREATER
            if (TryGetWaylithGeometry(ref rect, false, out Vector2 offset))
            {
                // Waylith's renderer transforms the group offset with the UI matrix.
                Matrix4x4 matrix = GUI.matrix;
                Vector3 first = matrix.MultiplyPoint3x4(new Vector3(rect.xMin + offset.x, rect.yMin + offset.y));
                Vector3 second = matrix.MultiplyPoint3x4(new Vector3(rect.xMax + offset.x, rect.yMax + offset.y));
                return Rect.MinMaxRect(first.x, first.y, second.x, second.y);
            }
            Vector2 min = GUIUtility.GUIToScreenPoint(new Vector2(rect.xMin, rect.yMin));
            Vector2 max = GUIUtility.GUIToScreenPoint(new Vector2(rect.xMax, rect.yMax));
#else
            // RimWorld's wrapper accounts for the GUI matrix and returns UI units.
            float scale = Prefs.UIScale;
            Vector2 min = Verse.UI.GUIToScreenPoint(new Vector2(rect.xMin, rect.yMin)) * scale;
            Vector2 max = Verse.UI.GUIToScreenPoint(new Vector2(rect.xMax, rect.yMax)) * scale;
#endif
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        private static bool TryGetBindingRects(Rect rect, out Rect visibleRect, out Rect screenRect)
        {
            visibleRect = CurrentClip == null ? rect : Intersect(rect, CurrentClip());
#if NET10_0_OR_GREATER
            TryGetWaylithGeometry(ref visibleRect, true, out _);
#endif
            screenRect = default;
            if (visibleRect.width <= 0f || visibleRect.height <= 0f) return false;
            screenRect = ScreenRect(visibleRect);
            if (SettingsClip.HasValue)
                screenRect = Intersect(screenRect, SettingsClip.Value);
            return screenRect.width > 0f && screenRect.height > 0f;
        }

        internal static Rect Intersect(Rect first, Rect second)
        {
            return Rect.MinMaxRect(
                Mathf.Max(first.xMin, second.xMin), Mathf.Max(first.yMin, second.yMin),
                Mathf.Min(first.xMax, second.xMax), Mathf.Min(first.yMax, second.yMax));
        }

        private readonly ContextualSettingsRouterCore router =
            new ContextualSettingsRouterCore();
        private readonly DeferredContextualActionQueue deferred =
            new DeferredContextualActionQueue();
        private readonly Dictionary<string, ConsumerRegistration> consumers =
            new Dictionary<string, ConsumerRegistration>(StringComparer.Ordinal);
        private HarmonyLib.Harmony harmony;
        private MethodInfo patchedUpdate;
        private bool installed;

        internal static readonly ContextualSettingsService Instance =
            new ContextualSettingsService();

        private ContextualSettingsService()
        {
        }

        public SpineApiDescriptor Descriptor => new SpineApiDescriptor(
            ApiId,
            ApiVersion,
            SpineCapability.ContextualSettings | SpineCapability.Settings);

        public IContextualSettingsLease Acquire(
            string consumerId,
            Mod mod,
            SettingsListDrawer settingsDrawer,
            object settingsObject)
        {
            if (LegacyBcl.IsNullOrWhiteSpace(consumerId))
            {
                throw new ArgumentException(
                    "A contextual-settings consumer identifier is required.",
                    nameof(consumerId));
            }

            if (mod == null) throw new ArgumentNullException(nameof(mod));
            if (settingsDrawer == null) throw new ArgumentNullException(nameof(settingsDrawer));
            if (settingsObject == null) throw new ArgumentNullException(nameof(settingsObject));

            using (LegacyBcl.Enter(Sync))
            {
                if (consumers.ContainsKey(consumerId))
                {
                    throw new InvalidOperationException(
                        "Contextual settings consumer is already registered: " + consumerId);
                }

                EnsureInstalled();
                var registration = new ConsumerRegistration(
                    consumerId,
                    mod,
                    settingsDrawer,
                    settingsObject);
                bool routerAcquired = false;
                try
                {
                    router.Acquire(consumerId);
                    routerAcquired = true;
                    consumers.Add(consumerId, registration);
                    return new Lease(this, registration);
                }
                catch
                {
                    if (routerAcquired)
                    {
                        router.Release(consumerId);
                    }
                    if (consumers.Count == 0)
                    {
                        Uninstall();
                    }
                    throw;
                }
            }
        }

        private bool Bind(
            ConsumerRegistration consumer,
            Rect visibleRect,
            ContextualSettingsTarget target,
            ContextualSettingsBindingOptions options)
        {
            if (consumer == null || consumer.Released)
            {
                return false;
            }

            if (!TryGetBindingRects(visibleRect, out visibleRect, out Rect screenRect)) return false;

            Event evt = Event.current;
            Vector2 screenMouse = evt == null ? Vector2.zero :
                ScreenRect(new Rect(evt.mousePosition, Vector2.zero)).position;
            bool pointerInside = evt != null && screenRect.Contains(screenMouse);
            if (options.RegisterTooltip && pointerInside)
            {
                string tooltip = ContextualTooltipComposition.FeatureOnly(
                    options.FeatureTooltip);
                if (!string.IsNullOrEmpty(tooltip))
                {
                    TooltipHandler.TipRegion(visibleRect, tooltip);
                }
            }

            bool contextualClick = pointerInside && evt.type == EventType.MouseDown &&
                ContextualGesturePolicy.Matches(SpineUiPreferenceStore.Gesture, evt.button, evt.alt, evt.control, evt.shift);
            long frame = Time.frameCount;
            if (evt == null || (!contextualClick && evt.type != EventType.Repaint)) return false;

            var hitRect = new ContextualHitRect(screenRect.x, screenRect.y, screenRect.width, screenRect.height);
            if (!contextualClick)
            {
                using (LegacyBcl.Enter(Sync))
                {
                    consumer.SettingsDrawer.HasContextualBinding = true;
                    router.Register(consumer.ConsumerId, hitRect, target, options.Priority, frame);
                }
                return false;
            }

            var pointerEvent = new ContextualPointerEvent(
                ContextualPointerEventType.MouseDown,
                0,
                true,
                screenMouse.x,
                screenMouse.y);

            ContextualBindingRecord winner;
            using (LegacyBcl.Enter(Sync))
            {
                consumer.SettingsDrawer.HasContextualBinding = true;
                if (!router.TryRouteWithFallback(pointerEvent, frame, consumer.ConsumerId, hitRect, target,
                        options.Priority, out winner) ||
                    !string.Equals(winner.ConsumerId, consumer.ConsumerId, StringComparison.Ordinal) ||
                    winner.Target.Level != target.Level ||
                    !string.Equals(winner.Target.SettingId, target.SettingId, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(winner.Target.FallbackGroupId, target.FallbackGroupId, StringComparison.OrdinalIgnoreCase) ||
                    !consumers.TryGetValue(winner.ConsumerId, out ConsumerRegistration winnerConsumer) ||
                    winnerConsumer.Released)
                {
                    return false;
                }

                deferred.Enqueue(() => OpenSettings(winnerConsumer, winner.Target));
            }

            evt.Use();
            return true;
        }

        private void EnsureInstalled()
        {
            if (installed)
            {
                return;
            }

            MethodInfo update = AccessTools.Method(typeof(Root), "Update");
            if (LegacyBcl.IsNull(update))
            {
                throw new MissingMethodException(typeof(Root).FullName, "Update");
            }

            var instance = new HarmonyLib.Harmony(HarmonyId);
            try
            {
                instance.Patch(
                    update,
                    postfix: new HarmonyMethod(
                        typeof(ContextualSettingsService),
                        nameof(AfterRootUpdate)));
                harmony = instance;
                patchedUpdate = update;
                installed = true;
            }
            catch
            {
                instance.Unpatch(update, HarmonyPatchType.Postfix, HarmonyId);
                throw;
            }
        }

        private static void AfterRootUpdate()
        {
            Instance.DrainDeferred();
        }

        private void DrainDeferred()
        {
            if (!deferred.HasPending) return;

            Action action;
            using (LegacyBcl.Enter(Sync))
            {
                action = deferred.Take();
            }

            try
            {
                action?.Invoke();
            }
            catch (Exception exception)
            {
                Log.ErrorOnce("[Spine] Contextual settings navigation failed safely: " + exception, 172384921);
            }
        }

        private static void OpenSettings(
            ConsumerRegistration consumer,
            ContextualSettingsTarget target)
        {
            if (consumer == null || consumer.Released || Find.WindowStack == null)
            {
                return;
            }

            consumer.SettingsDrawer.PrepareContextNavigation(
                target,
                consumer.SettingsObject);

            Dialog_ModSettings current =
                Find.WindowStack.WindowOfType<Dialog_ModSettings>();
            if (current != null)
            {
                Mod currentMod = DialogModField?.GetValue(current) as Mod;
                if (ReferenceEquals(currentMod, consumer.Mod))
                {
                    return;
                }

                Find.WindowStack.TryRemove(current, false);
            }

#if RWT_HAS_DIALOG_MOD_SETTINGS_MOD_CTOR
            Find.WindowStack.Add(new Dialog_ModSettings(consumer.Mod));
#else
            Dialog_ModSettings dialog = new Dialog_ModSettings();
            if (LegacyBcl.IsNotNull(DialogModField))
            {
                DialogModField.SetValue(dialog, consumer.Mod);
            }
            Find.WindowStack.Add(dialog);
#endif
        }

        private void Release(ConsumerRegistration consumer)
        {
            using (LegacyBcl.Enter(Sync))
            {
                if (consumer == null || consumer.Released)
                {
                    return;
                }

                consumer.Released = true;
                consumers.Remove(consumer.ConsumerId);
                router.Release(consumer.ConsumerId);
                if (consumers.Count != 0 || !installed)
                {
                    return;
                }

                Uninstall();
            }
        }

        private void Uninstall()
        {
            deferred.Clear();
            harmony?.Unpatch(patchedUpdate, HarmonyPatchType.Postfix, HarmonyId);
            harmony = null;
            patchedUpdate = null;
            installed = false;
        }

        private sealed class ConsumerRegistration
        {
            internal ConsumerRegistration(
                string consumerId,
                Mod mod,
                SettingsListDrawer settingsDrawer,
                object settingsObject)
            {
                ConsumerId = consumerId;
                Mod = mod;
                SettingsDrawer = settingsDrawer;
                SettingsObject = settingsObject;
            }

            internal string ConsumerId { get; }
            internal Mod Mod { get; }
            internal SettingsListDrawer SettingsDrawer { get; }
            internal object SettingsObject { get; }
            internal bool Released { get; set; }
        }

        private sealed class Lease : IContextualSettingsLease
        {
            private readonly ContextualSettingsService owner;
            private readonly ConsumerRegistration consumer;

            internal Lease(
                ContextualSettingsService owner,
                ConsumerRegistration consumer)
            {
                this.owner = owner;
                this.consumer = consumer;
            }

            public bool Bind(
                Rect visibleRect,
                ContextualSettingsTarget target,
                ContextualSettingsBindingOptions options = default(ContextualSettingsBindingOptions)) =>
                owner.Bind(consumer, visibleRect, target, options);

            public void Dispose() => owner.Release(consumer);
        }
    }
}
