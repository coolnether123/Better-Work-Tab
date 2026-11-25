// Expanded by SettingsPersistenceCompatibility.ps1 with unmodified production members.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Xml;
using Better_Work_Tab;
using Better_Work_Tab.Features.Migration;
using Better_Work_Tab.Features.Workloads.V2.Runtime;
using Better_Work_Tab.ModSupport;
using Better_Work_Tab.ModSupport.Mods.Spine;
using Better_Work_Tab.UI.Settings;
using Better_Work_Tab.UI.WorkGrid.Contracts;
using Spine.Api;
using Spine.UI.SettingsFramework;
using UnityEngine;
using Verse;

public static class LegacyBcl
{
    public static bool IsNull(object value) => value == null;
    public static bool IsNullOrWhiteSpace(string value) => string.IsNullOrWhiteSpace(value);
}
public static class LegacyReadOnlyCollections
{
    public static IReadOnlyList<T> WrapList<T>(IEnumerable<T> source) => new List<T>(source);
    public static IReadOnlyCollection<T> WrapCollection<T>(IEnumerable<T> source) => new List<T>(source);
}
namespace UnityEngine
{
    public enum EventType { MouseDown, MouseUp, MouseDrag }
    public sealed class Event
    {
        public int button;
        public bool alt;
        public EventType type;
        public Event(Event source)
        {
            button = source.button;
            alt = source.alt;
            type = source.type;
        }
    }

    public struct Color
    {
        public float r, g, b, a;
        public Color(float r, float g, float b, float a) { this.r = r; this.g = g; this.b = b; this.a = a; }
    }
}
namespace Verse
{
    public enum LoadSaveMode { Inactive, LoadingVars, PostLoadInit, Saving }
    public static class Scribe
    {
        public static LoadSaveMode mode;
        public static Loader loader = new Loader();
        public sealed class Loader { public XmlNode curXmlParent; }
    }
    public static class Scribe_Values
    {
        public static void Look<T>(ref T value, string key, T defaultValue = default(T), bool forceSave = false)
        {
            XmlNode parent = Scribe.loader.curXmlParent;
            XmlNode node = parent?[key];
            if (Scribe.mode == LoadSaveMode.LoadingVars)
                value = node == null ? defaultValue : (T)Convert.ChangeType(node.InnerText, typeof(T));
            else if (Scribe.mode == LoadSaveMode.Saving && (forceSave || !Equals(value, defaultValue)))
            {
                XmlElement element = parent.OwnerDocument.CreateElement(key);
                element.InnerText = Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);
                parent.AppendChild(element);
            }
        }
    }
    public static class ModsConfig { public static bool IsActive(string id) => true; }
    public static class Log
    {
        public static void Error(string message) { }
        public static void Warning(string message) { throw new Exception(message); }
    }
    public static class LanguageDatabase { public static string activeLanguage; }
    public static class Translator
    {
        public static int Calls;
        public static string Translate(this string key, params object[] args)
        {
            Calls++;
            if (LanguageDatabase.activeLanguage == null)
                throw new InvalidOperationException("Translation requires an active language");
            return LanguageDatabase.activeLanguage + ":" + key + ":" + string.Join(",", args);
        }
    }
}
namespace Spine.UI.SettingsFramework
{
    public enum SettingClassification { Preference, State }
    public sealed class SettingDefinition
    {
        public string FieldName, ScribeKey;
        public object DefaultValue, ScribeDefaultOverride;
        public bool DisableAutoScribe;
        public SettingClassification Classification;
        public Action<object> OnChanged;
    }
    public static class SettingsPreparation
    {
        public static void Prepare(object settings, IEnumerable<SettingDefinition> definitions) { }
    }
    public interface IModSettingsFacade { }
}
namespace Spine.Api
{
    public static class SpineApi
    {
        public sealed class RuntimeStub { public SpineApiDescriptor Descriptor; }
        private sealed class SettingsStub : IModSettingsFacade { }
        public static RuntimeStub Runtime = new RuntimeStub();
        public static IModSettingsFacade Settings = new SettingsStub();
    }
}
namespace Better_Work_Tab.UI.WorkGrid.Contracts { public enum WorkGridRendererMode { Auto, Optimized } }
namespace Better_Work_Tab.Features.Tutorial { public static class BWTGeneralTutorial { public const int CurrentFlowVersion = 1; } }
namespace Better_Work_Tab
{
    public static class PriorityConstants { public const string AutoProviderId = "auto"; }
    public enum PriorityMode { Auto, BetterWorkTab }
    public enum DebugFeature { General, Workloads }
    public static class BetterWorkTabMod
    {
        public static BetterWorkTabSettings Settings;
        public static void DebugLog(string message, DebugFeature feature) { }
    }
    internal static class DefaultSettings { DEFAULT_FIELDS }
    public sealed class BetterWorkTabSettings
    {
        SETTINGS_FIELDS
        ENVELOPE_ATTRIBUTES
        ENVELOPE_METHOD
        private const int CurrentSettingsSchemaVersion = BWT20UpgradePolicy.CurrentSettingsSchemaVersion;
        public void SetPriorityMode(PriorityMode mode) { priorityMode = mode; }
        public bool ReadOnly(XmlNode settingsXml)
        {
            ENVELOPE_GATE
            return unsafeSettingsEnvelope;
        }
    }
}
namespace Better_Work_Tab.Features.Workloads.V2.Runtime
{
    internal enum WorkloadBackendMode { Legacy, Modern }
    internal sealed class WorkloadWorldStates
    {
        internal static WorkloadWorldStates Current => null;
        internal bool HasLegacyWorkloadEvidence => false;
    }
    internal static class WorkloadModeService { WORKLOAD_MODE_SELECTOR }
}
namespace Better_Work_Tab.UI.Settings
{
    public static class BWTSettingsRegistry
    {
        public sealed class SchemaStub
        {
            public List<SettingDefinition> Definitions = new List<SettingDefinition>();
            public string EffectiveScribeKey(SettingDefinition definition) => SettingsScribe.EffectiveScribeKey(definition);
        }
        public static SchemaStub Schema = new SchemaStub();
        SCRIBE_METADATA
        public static void Initialize()
        {
            Schema.Definitions.Clear();
            foreach (string field in new[] { "enableColumnGrouping", "enableScrollWheelPriority" })
            {
                var definition = new SettingDefinition { FieldName = field,
                    DefaultValue = typeof(DefaultSettings).GetField(field).GetValue(null) };
                ApplyScribeMetadata(definition);
                Schema.Definitions.Add(definition);
            }
        }
    }
}
public static class SettingsPersistenceCompatibilityContract
{
    private static int failed, passed;
    private static readonly string[] HistoricalKeys = { HISTORICAL_KEYS };
    // All removed persisted keys in release 1.0.5, commit 979f50f5, absent from
    // current settings fields and the legacy migration allowlist before this fix.
    private static readonly string[] RetiredKeys = {
        "enableColumnOrderSaving", "enablePerformanceOptimizations", "hideAutoAssignButton",
        "hideWorkloadButton", "persistColumnOrder", "showGhostDragIndicator",
        "showInsertionLineIndicator", "showOnlyLineDragIndicatorColumns",
        "showOnlyLineDragIndicatorRows", "useColumnHoverOverride", "useRowHoverOverride"
    };
    public static void Run(string startupFixture, string releaseFixture)
    {
        WorldPersistenceFixture.RunPhaseContracts();
        Case("world without SavedWorklists restores one default", () => {
            var world = new WorldPersistenceFixture { SavedWorklists = null, ActiveDividers = null };
            world.ReconcilePostLoad("");
            Require(world.SavedWorklists.Count == 1 && ReferenceEquals(world.SavedWorklists[0], world.CurrentWorklist),
                "The default must belong to the restored collection");
            Require(world.CurrentWorklist.RenamableLabel == "Workload 1", "Existing default name must be retained");
            var selected = world.CurrentWorklist;
            world.ReconcilePostLoad("");
            Require(world.SavedWorklists.Count == 1 && ReferenceEquals(world.CurrentWorklist, selected),
                "Repeated reconciliation must not create another workload");
        });
        Case("world preserves saved workload entries order and selection", () => {
            var first = new Worklist { RenamableLabel = "First" };
            var selected = new Worklist { RenamableLabel = "Selected" };
            var saved = new List<Worklist> { first, selected };
            var world = new WorldPersistenceFixture { SavedWorklists = saved, CurrentWorklist = selected };
            world.ReconcilePostLoad("Selected");
            Require(ReferenceEquals(world.SavedWorklists, saved) && saved.Count == 2 && ReferenceEquals(saved[0], first)
                && ReferenceEquals(saved[1], selected) && ReferenceEquals(world.CurrentWorklist, selected),
                "Present entries, order, list ownership and selected workload must remain unchanged");
        });
        Case("world without SavedWorklists preserves a separately saved current workload", () => {
            var selected = new Worklist { RenamableLabel = "Existing" };
            var world = new WorldPersistenceFixture { SavedWorklists = null, CurrentWorklist = selected };
            world.ReconcilePostLoad("");
            Require(world.SavedWorklists.Count == 1 && ReferenceEquals(world.SavedWorklists[0], selected)
                && ReferenceEquals(world.CurrentWorklist, selected), "Existing current workload must be attached without replacement");
        });
        Case("optional mod registration before language initialization", () => {
            LanguageDatabase.activeLanguage = null;
            Translator.Calls = 0;
            bool available = false;
            const string url = "https://steamcommunity.com/sharedfiles/filedetails/?id=3453549086";
            var suppression = OptionalModSettingsAvailability.Require(() => available, "Fluffy Work Tab", url);
            Require(suppression.IsActive(null), "Missing mod must suppress its controls");
            available = true;
            Require(!suppression.IsActive(null), "Available mod must retain its controls");
            Require(Translator.Calls == 0, "Registration and availability must not translate");
            Require(suppression.ExternalActionUrl == url, "Workshop destination must be preserved");
            LanguageDatabase.activeLanguage = "English";
            Require(suppression.ResolveReason(null) == "English:BWT_Settings_OptionalMod_Required:Fluffy Work Tab", "Reason must translate on presentation");
            Require(suppression.ExternalActionLabel == "English:BWT_Settings_OptionalMod_OpenWorkshop:", "Workshop label must translate on presentation");
            Require(suppression.ExternalActionTooltip == "English:BWT_Settings_OptionalMod_WorkshopTooltip:Fluffy Work Tab", "Workshop tooltip must retain its mod argument");
            LanguageDatabase.activeLanguage = "French";
            suppression.ResolveReason(null);
            Require(suppression.ExternalActionLabel.StartsWith("French:"), "Workshop label must follow the active language");
            Require(suppression.ExternalActionTooltip.StartsWith("French:"), "Workshop tooltip must follow the active language");
        });
        Case("optional mod without workshop action", () => {
            LanguageDatabase.activeLanguage = null;
            Translator.Calls = 0;
            var suppression = OptionalModSettingsAvailability.Require(null, "Chronos Pointer");
            Require(suppression.IsActive(null) && Translator.Calls == 0, "Missing availability must suppress without translation");
            LanguageDatabase.activeLanguage = "English";
            suppression.ResolveReason(null);
            Require(suppression.ExternalActionUrl == null && suppression.ExternalActionLabel == null && suppression.ExternalActionTooltip == null,
                "No workshop action may be invented");
            Require(Translator.Calls == 1, "Only the explanation should translate without a workshop action");
        });
        BWTSettingsRegistry.Initialize();
        Case("fresh absent document", () => CheckValues(Load(null), true, true));
        Case("fresh empty XML", () => {
            var settings = Load("");
            CheckValues(settings, true, true);
            Require(settings.settingsSchemaVersion == 20000 && !settings.v2UpgradePromptPending,
                "Fresh settings must carry the current schema without an upgrade prompt");
        });
        foreach (string fixture in new[] { startupFixture, releaseFixture })
        {
            if (string.IsNullOrEmpty(fixture)) continue;
            Case("sparse public 1.0.5 " + System.IO.Path.GetFileName(fixture), () => {
                var document = new XmlDocument { XmlResolver = null };
                document.Load(fixture);
                XmlNode xml = document.DocumentElement.SelectSingleNode("ModSettings");
                Require(xml != null, "Expected the public mod settings envelope");
                var keys = new HashSet<string>(StringComparer.Ordinal);
                foreach (XmlNode child in xml.ChildNodes)
                    if (child.NodeType == XmlNodeType.Element) keys.Add(child.Name);
                Require(BWT20UpgradePolicy.IsPublic105SettingsDocument(keys), "Expected public 1.0.5 classification");
                var settings = Load(xml.InnerXml);
                CheckValues(settings, true, false);
                Require(settings.settingsSchemaVersion == 20000 && settings.v2UpgradePromptPending,
                    "Public settings must be stamped and offered the upgrade prompt");
                Require(!settings.useRuleBuilder2 && !settings.enableSubWorkDrilldown &&
                    !settings.enableFluffyStyleFeatures && !settings.enableTimePrioritySchedules,
                    "Public settings must keep the 2.0 feature gates off");
                BetterWorkTabMod.Settings = settings;
                try
                {
                    Require(WorkloadModeService.CurrentMode == WorkloadBackendMode.Legacy,
                        "Public settings must select the legacy workload backend");
                }
                finally { BetterWorkTabMod.Settings = null; }
            });
        }
        Case("public 1.0.5 absent preferences", () => {
            var settings = Load("<firstTimeSetupDone>True</firstTimeSetupDone>");
            CheckValues(settings, false, false);
            Require(settings.settingsSchemaVersion == 20000 && settings.v2UpgradePromptPending, "Migration must complete");
        });
        foreach (bool grouping in new[] { false, true })
        foreach (bool scrolling in new[] { false, true })
        {
            bool g = grouping, s = scrolling;
            Case("explicit legacy values " + g + "/" + s, () => {
                var settings = Load("<firstTimeSetupDone>True</firstTimeSetupDone><enableColumnGrouping>" + g
                    + "</enableColumnGrouping><enableScrollWheelPriority>" + s + "</enableScrollWheelPriority>");
                CheckValues(settings, g, s);
                string saved = Save(settings);
                var reloaded = Load(saved);
                CheckValues(reloaded, g, s);
                Require(Save(reloaded) == saved, "Second load/save must be idempotent");
            });
        }
        Case("absent legacy values survive second load", () => {
            var settings = Load("<firstTimeSetupDone>True</firstTimeSetupDone>");
            string saved = Save(settings);
            CheckValues(Load(saved), false, false);
            Require(Save(Load(saved)) == saved, "Migrated absence must persist with the new defaults");
        });
        Case("known 2.0 missing preferences", () => CheckValues(Load("<settingsSchemaVersion>20000</settingsSchemaVersion>"), true, true));
        Case("a modern key rules out a public document", () => {
            var keys = new HashSet<string> { "enableColumnGrouping", "SavedRuleBuilder2Rulesets" };
            Require(!BWT20UpgradePolicy.IsPublic105SettingsDocument(keys), "Modern settings were treated as public");
        });
        foreach (string key in HistoricalKeys)
            Case("historical key " + key, () => {
                Require(!Envelope("<" + key + "/>", 0), "Valid 1.0.5 key rejected by the envelope");
                Require(BWT20UpgradePolicy.IsPublic105SettingsDocument(new HashSet<string> { key }),
                    "Valid sparse 1.0.5 settings were not recognized");
            });
        foreach (string key in RetiredKeys)
            Case("migrate retired key " + key, () => {
                var settings = Load("<firstTimeSetupDone>True</firstTimeSetupDone><" + key + ">False</" + key + ">");
                Require(settings.settingsSchemaVersion == 20000, "Retired key blocked migration");
            });
        Case("unknown key remains read-only", () => Require(Envelope("<futurePreference/>", 0), "Unknown key admitted"));
        Case("future schema remains read-only", () => Require(Envelope("", 20001), "Future schema admitted"));
        Case("negative schema remains read-only", () => Require(Envelope("", -1), "Negative schema admitted"));
        Case("unknown root attribute remains read-only", () => {
            XmlNode xml = Xml(""); var attribute = xml.OwnerDocument.CreateAttribute("futureEnvelope");
            xml.Attributes.Append(attribute); Scribe.mode = LoadSaveMode.LoadingVars;
            Require(new BetterWorkTabSettings().ReadOnly(xml), "Unknown attribute admitted");
        });
        Case("Spine accepts complete capability set", () => Gateway(SpineCompatibilityPolicy.RequiredCapabilities, true));
        Case("Spine rejects older version even if capabilities are advertised", () =>
            Gateway(SpineCompatibilityPolicy.RequiredCapabilities, false, new SemanticVersion(1, 0, 1)));
        foreach (SpineCapability capability in Enum.GetValues(typeof(SpineCapability)))
        {
            if (capability == SpineCapability.None || (SpineCompatibilityPolicy.RequiredCapabilities & capability) == 0) continue;
            Case("Spine rejects missing " + capability, () => Gateway(SpineCompatibilityPolicy.RequiredCapabilities & ~capability, false));
        }
        Console.WriteLine("Settings persistence compatibility: " + passed + " passed, " + failed + " failed; public 1.0.5 keys=" + HistoricalKeys.Length);
        if (failed != 0) throw new Exception("Settings persistence compatibility regressions: " + failed);
    }
    private static void Gateway(SpineCapability capabilities, bool compatible, SemanticVersion? version = null)
    {
        typeof(SpineCompatibilityGateway).GetField("initialized", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, false);
        SpineApi.Runtime.Descriptor = new SpineApiDescriptor("Spine", version ?? new SemanticVersion(1, 1, 0), capabilities);
        bool admitted = SpineCompatibilityGateway.TryValidateForStartup(out string detail);
        Require(admitted == compatible, "External gateway admission mismatch for " + capabilities);
        if (admitted)
            Require(SpineCompatibilityGateway.Settings != null, "Compatible Spine did not expose settings");
        if (version.HasValue && !admitted)
            Require(detail.Contains("requires SpineLib 1.1.0") && detail.Contains(version.Value.ToString()),
                "Spine warning omitted the required or loaded version");
    }
    private static BetterWorkTabSettings Load(string content)
    {
        var settings = new BetterWorkTabSettings();
        Scribe.loader.curXmlParent = content == null ? null : Xml(content);
        Scribe.mode = LoadSaveMode.LoadingVars;
        BWT20SettingsMigration.BeginStartupSettingsLoad();
        try
        {
            HashSet<string> keys = BWT20SettingsMigration.CapturePersistedKeys();
            Scribe_Values.Look(ref settings.settingsSchemaVersion, "settingsSchemaVersion", 0);
            Scribe_Values.Look(ref settings.v2UpgradePromptPending, "v2UpgradePromptPending", false);
            bool readOnly = settings.ReadOnly(Scribe.loader.curXmlParent);
            SettingsScribe.ScribeAll(settings, BWTSettingsRegistry.Schema.Definitions);
            if (!readOnly) BWT20SettingsMigration.ApplyIfNeeded(settings, keys);
            return settings;
        }
        finally { BWT20SettingsMigration.EndStartupSettingsLoad(); Scribe.mode = LoadSaveMode.Inactive; }
    }
    private static string Save(BetterWorkTabSettings settings)
    {
        Scribe.loader.curXmlParent = Xml(""); Scribe.mode = LoadSaveMode.Saving;
        Scribe_Values.Look(ref settings.settingsSchemaVersion, "settingsSchemaVersion", 0);
        Scribe_Values.Look(ref settings.v2UpgradePromptPending, "v2UpgradePromptPending", false);
        SettingsScribe.ScribeAll(settings, BWTSettingsRegistry.Schema.Definitions);
        Scribe.mode = LoadSaveMode.Inactive;
        return Scribe.loader.curXmlParent.InnerXml;
    }
    private static bool Envelope(string content, int version)
    {
        Scribe.mode = LoadSaveMode.LoadingVars;
        return new BetterWorkTabSettings { settingsSchemaVersion = version }.ReadOnly(Xml(content));
    }
    private static XmlNode Xml(string content)
    { var document = new XmlDocument(); document.LoadXml("<Settings>" + content + "</Settings>"); return document.DocumentElement; }
    private static void CheckValues(BetterWorkTabSettings settings, bool grouping, bool scrolling)
    { Require(settings.enableColumnGrouping == grouping && settings.enableScrollWheelPriority == scrolling,
        "Expected " + grouping + "/" + scrolling + ", got " + settings.enableColumnGrouping + "/" + settings.enableScrollWheelPriority); }
    private static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
    private static void Case(string name, Action test)
    {
        try { test(); passed++; Console.WriteLine("PASS " + name); }
        catch (Exception ex) { failed++; Console.WriteLine("FAIL " + name + ": " + ex.Message); }
    }
}
