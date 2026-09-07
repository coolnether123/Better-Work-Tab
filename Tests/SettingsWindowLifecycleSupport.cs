using System;
using Better_Work_Tab;
using Better_Work_Tab.UI;
using Better_Work_Tab.UI.Settings;
using Better_Work_Tab.ModSupport.Mods.Spine;
using Spine.UI.ContextualSettings;
using Spine.UI.SettingsFramework;
using UnityEngine;
using Verse;

namespace UnityEngine { public struct Rect { } }
namespace RimWorld
{
    public sealed class Dialog_ModSettings
    {
        public Dialog_ModSettings(BetterWorkTabMod mod) { }
    }
}
namespace Verse
{
    public static class Find { public static WindowStack WindowStack = new WindowStack(); }
    public sealed class WindowStack
    {
        public bool IsOpen;
        public int Adds;
        public bool TryRemove(Type type)
        {
            bool removed = IsOpen;
            IsOpen = false;
            return removed;
        }
        public void Add(object dialog)
        {
            IsOpen = true;
            Adds++;
            BetterWorkTabSettingsUI.DoSettingsWindowContents(new Rect());
        }
    }
    public static class LoadedModManager
    {
        public static BetterWorkTabMod Host = new BetterWorkTabMod();
        public static T GetMod<T>() where T : class { return Host as T; }
    }
}
namespace Better_Work_Tab
{
    public sealed class BetterWorkTabSettings { public int Priority = 7; }
    public sealed class BetterWorkTabMod
    {
        public static BetterWorkTabSettings Settings = new BetterWorkTabSettings();
    }
}
namespace Spine.UI.ContextualSettings
{
    public interface IContextualSettingsLease { bool BindSetting(Rect rect, string settingId); }
}
namespace Spine.UI.SettingsFramework
{
    public sealed class ModSettingsPageOptions { }
    public interface IModSettingsPage : IDisposable
    {
        IContextualSettingsLease ContextualSettings { get; }
        void Draw(Rect rect);
    }
}
namespace Better_Work_Tab.UI.Settings
{
    public static class BWTSettingsRegistry
    {
        public static readonly object Definitions = new object();
        public static void EnsureInitialized() { }
    }
    public static class BWTWorkloadSettingsOwnershipPolicy
    {
        public static int Writes;
        public static void WriteSettings(object settings) { Writes++; }
    }
    public static class BWTSettingsContextFocus
    {
        public static object Pending;
        public static bool TryConsume(out object request)
        {
            request = Pending;
            Pending = null;
            return request != null;
        }
    }
}
namespace Better_Work_Tab.ModSupport.Mods.Spine
{
    public static class SpineCompatibilityGateway
    {
        public const string ConsumerId = "CoolNether123.BetterWorkTab";
        public static readonly RecordingSettingsProvider Settings = new RecordingSettingsProvider();
    }
    public sealed class RecordingSettingsProvider
    {
        public RecordingPage LastPage;
        public int Acquisitions;
        public IModSettingsPage Acquire(string consumerId, BetterWorkTabMod host,
            object settings, object definitions, Action write, ModSettingsPageOptions options)
        {
            Acquisitions++;
            LastPage = new RecordingPage { Settings = settings, Definitions = definitions };
            return LastPage;
        }
    }
    public sealed class RecordingPage : IModSettingsPage, IContextualSettingsLease
    {
        public string Category = "All settings";
        public string ContextTarget;
        public int Disposals;
        public object Settings;
        public object Definitions;
        public IContextualSettingsLease ContextualSettings { get { return this; } }
        public void Draw(Rect rect)
        {
            if (Disposals != 0) throw new Exception("A disposed page was drawn.");
        }
        public bool BindSetting(Rect rect, string settingId)
        {
            if (Disposals != 0) throw new Exception("A disposed contextual lease was reused.");
            ContextTarget = settingId;
            Category = "Work tab";
            return true;
        }
        public void Dispose() { Disposals++; }
    }
}
namespace Better_Work_Tab.UI
{
    public static class BetterWorkTabSettingsUI
    {
        private static IModSettingsPage _page;
        private static readonly ModSettingsPageOptions PageOptions = new ModSettingsPageOptions();
        PRODUCTION_PAGE_LIFECYCLE
    }
}
public static class SettingsWindowLifecycleContract
{
    private static int assertions;
    public static void Run()
    {
        var provider = SpineCompatibilityGateway.Settings;
        var settings = BetterWorkTabMod.Settings;
        Require(BetterWorkTabSettingsUI.ContextualSettings.BindSetting(new Rect(), "ui.manualPriorities"),
            "Contextual binding must acquire a usable page.");
        var contextual = provider.LastPage;
        Require(BetterWorkTabSettingsWindowService.Open(), "Ordinary open must succeed.");
        var ordinary = provider.LastPage;
        Require(!ReferenceEquals(contextual, ordinary), "Ordinary open must replace the cached contextual page.");
        Require(contextual.Disposals == 1, "Ordinary open must release the old contextual lease once.");
        Require(ordinary.Category == "All settings", "Ordinary open must start with fresh page navigation.");
        Require(ReferenceEquals(ordinary.Settings, settings), "Opening must preserve the settings object.");
        Require(ReferenceEquals(ordinary.Definitions, BWTSettingsRegistry.Definitions), "Opening must preserve setting definitions.");

        ordinary.Category = "Priorities";
        for (int frame = 0; frame < 3; frame++) BetterWorkTabSettingsUI.DoSettingsWindowContents(new Rect());
        Require(ReferenceEquals(provider.LastPage, ordinary) && ordinary.Category == "Priorities",
            "Redraws in one dialog must preserve manual category selection.");
        Require(ordinary.Disposals == 0, "Redraws must not release the active page.");

        int acquisitions = provider.Acquisitions;
        int adds = Find.WindowStack.Adds;
        Require(!BetterWorkTabSettingsWindowService.Open(), "Toggle must close an existing dialog.");
        Require(ordinary.Disposals == 1, "Toggle-close must release the cached page.");
        Require(provider.Acquisitions == acquisitions && Find.WindowStack.Adds == adds,
            "Toggle-close must not acquire or open a replacement.");
        Require(BetterWorkTabSettingsWindowService.Open(), "Open after toggle-close must succeed.");
        Require(provider.LastPage.Category == "All settings" && !ReferenceEquals(provider.LastPage, ordinary),
            "Open after toggle-close must use a fresh page.");

        var pending = new object();
        BWTSettingsContextFocus.Pending = pending;
        Require(BetterWorkTabSettingsWindowService.Open(false), "Explicit new-window open must succeed.");
        Require(ReferenceEquals(BWTSettingsContextFocus.Pending, pending),
            "Successful opening must preserve an intentionally queued tutorial focus request.");
        BWTSettingsContextFocus.Pending = null;
        var page = provider.LastPage;
        Require(BetterWorkTabSettingsUI.ContextualSettings.BindSetting(new Rect(), "ui.manualPriorities"),
            "Spine contextual routing must remain available after ordinary open.");
        Require(ReferenceEquals(provider.LastPage, page) && page.ContextTarget == "ui.manualPriorities",
            "Contextual access must retain the page and exact target without ordinary-open reset.");
        BetterWorkTabSettingsUI.DoSettingsWindowContents(new Rect());
        Require(page.Category == "Work tab", "Drawing contextual content must retain its navigation.");

        BetterWorkTabSettingsUI.NotifySettingsChanged();
        Require(page.Disposals == 1, "Existing settings-change invalidation must still release the page.");
        BetterWorkTabSettingsUI.DoSettingsWindowContents(new Rect());
        Require(!ReferenceEquals(provider.LastPage, page), "Invalidated pages must be recreated lazily.");
        page = provider.LastPage;
        LoadedModManager.Host = null;
        BWTSettingsContextFocus.Pending = pending;
        Require(!BetterWorkTabSettingsWindowService.Open(false), "Opening without a host must still fail.");
        Require(page.Disposals == 1 && BWTSettingsContextFocus.Pending == null,
            "Failed opening must release its page and consume pending BWT focus.");
        Require(settings.Priority == 7 && BWTWorkloadSettingsOwnershipPolicy.Writes == 0,
            "Window lifecycle must not change or persist setting values.");
        Console.WriteLine("PASS settings-window-lifecycle assertions=" + assertions);
    }
    private static void Require(bool condition, string message)
    {
        assertions++;
        if (!condition) throw new Exception(message);
    }
}
