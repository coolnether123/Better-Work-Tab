// Expanded with the actual world-component reconciliation and default ownership methods.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml;
using Better_Work_Tab;
using Verse;

public static class MultiplayerBridge { public static bool Active; }
public sealed class PawnDivider { public PawnDivider Copy() => new PawnDivider(); }
public sealed class Worklist
{
    public string RenamableLabel;
    public List<PawnDivider> Dividers = new List<PawnDivider>();
    public void EnsureCollections() { }
}
public sealed class WorldPersistenceFixture
{
    public List<Worklist> SavedWorklists = new List<Worklist>();
    public Worklist CurrentWorklist;
    public List<PawnDivider> ActiveDividers = new List<PawnDivider>();
    public Worklist LocalSelection;
    SELECTION_FIELD

    public void ExposeSelection()
    {
        if (Scribe.mode == LoadSaveMode.Saving) EnsureCurrentWorklist();
        SELECTION_SCRIBE
        if (Scribe.mode == LoadSaveMode.PostLoadInit) { COMPLETE_POST_LOAD }
    }

    private static WorldPersistenceFixture Load(XmlNode xml)
    {
        Scribe.loader.curXmlParent = xml;
        Scribe.mode = LoadSaveMode.LoadingVars;
        var world = new WorldPersistenceFixture();
        world.ExposeSelection();
        // Deep loads produce distinct objects for the list and current selection.
        world.SavedWorklists = xml["SavedWorklists"] == null ? null : xml["SavedWorklists"].ChildNodes
            .Cast<XmlNode>().Select(node => new Worklist { RenamableLabel = node.InnerText }).ToList();
        world.CurrentWorklist = xml["CurrentWorklist"] == null ? null :
            new Worklist { RenamableLabel = xml["CurrentWorklist"].InnerText };
        Scribe.mode = LoadSaveMode.PostLoadInit;
        world.ExposeSelection();
        Scribe.mode = LoadSaveMode.Inactive;
        return world;
    }

    private XmlNode Save()
    {
        var document = new XmlDocument();
        document.LoadXml("<world/>");
        Scribe.loader.curXmlParent = document.DocumentElement;
        Scribe.mode = LoadSaveMode.Saving;
        ExposeSelection();
        XmlElement list = document.CreateElement("SavedWorklists");
        document.DocumentElement.AppendChild(list);
        foreach (Worklist worklist in SavedWorklists)
        {
            XmlElement item = document.CreateElement("li");
            item.InnerText = worklist.RenamableLabel;
            list.AppendChild(item);
        }
        XmlElement current = document.CreateElement("CurrentWorklist");
        current.InnerText = CurrentWorklist.RenamableLabel;
        document.DocumentElement.AppendChild(current);
        Scribe.mode = LoadSaveMode.Inactive;
        return document.DocumentElement;
    }

    public static void RunPhaseContracts()
    {
        foreach (string payload in new[] {
            "<currentWorklistName>Workload 1</currentWorklistName><SavedWorklists><li>Workload 1</li></SavedWorklists><CurrentWorklist>Workload 1</CurrentWorklist>",
            "",
            "<currentWorklistName>Existing</currentWorklistName><CurrentWorklist>Existing</CurrentWorklist>",
            "<SavedWorklists><li>Workload 1</li></SavedWorklists>",
            "<currentWorklistName>Selected</currentWorklistName><SavedWorklists><li>First</li><li>Selected</li></SavedWorklists><CurrentWorklist>Selected</CurrentWorklist>" })
        {
            var document = new XmlDocument();
            document.LoadXml("<world>" + payload + "</world>");
            XmlNode xml = document.DocumentElement;
            int expectedCount = payload.Contains("First") ? 2 : 1;
            string expectedName = payload.Contains("Selected") ? "Selected" : payload.Contains("Existing") ? "Existing" : "Workload 1";
            for (int cycle = 0; cycle < 4; cycle++)
            {
                var world = Load(xml);
                Require(world.SavedWorklists.Count == expectedCount && world.CurrentWorklist.RenamableLabel == expectedName,
                    "Two-phase load must preserve cardinality and selection");
                Require(world.SavedWorklists.Contains(world.CurrentWorklist), "Current must reference a list member");
                var list = world.SavedWorklists;
                var selected = world.CurrentWorklist;
                Scribe.mode = LoadSaveMode.PostLoadInit;
                world.ExposeSelection();
                Require(ReferenceEquals(list, world.SavedWorklists) && ReferenceEquals(selected, world.CurrentWorklist),
                    "Repeated post-load must preserve list and selection identity");
                xml = world.Save();
                Require(xml.SelectNodes("SavedWorklists/li").Count == expectedCount, "Save must not append a deep-loaded copy");
            }
        }
        var first = new Worklist { RenamableLabel = "Same" };
        var second = new Worklist { RenamableLabel = "Same" };
        var saved = new List<Worklist> { first, second };
        var linked = new WorldPersistenceFixture { SavedWorklists = saved, CurrentWorklist = second };
        var selectionDocument = new XmlDocument();
        selectionDocument.LoadXml("<world><currentWorklistName>Same</currentWorklistName></world>");
        Scribe.loader.curXmlParent = selectionDocument.DocumentElement;
        Scribe.mode = LoadSaveMode.LoadingVars;
        linked.ExposeSelection();
        Scribe.mode = LoadSaveMode.PostLoadInit;
        linked.ExposeSelection();
        Require(ReferenceEquals(linked.CurrentWorklist, second) && ReferenceEquals(linked.SavedWorklists, saved)
            && ReferenceEquals(saved[0], first) && saved.Count == 2, "Already-linked duplicate-name selection must remain unchanged");
        XmlNode duplicates = linked.Save();
        Require(duplicates.SelectNodes("SavedWorklists/li").Count == 2 && Load(duplicates).SavedWorklists.Count == 2,
            "Duplicate-named user workloads must not be removed");
        var local = new Worklist { RenamableLabel = "Local" };
        var multiplayer = new WorldPersistenceFixture { LocalSelection = local };
        try
        {
            MultiplayerBridge.Active = true;
            multiplayer.ReconcilePostLoad("World selection");
            Require(ReferenceEquals(multiplayer.CurrentWorklist, local) && multiplayer.SavedWorklists.Count == 1,
                "Multiplayer selection must still come from the local profile");
        }
        finally { MultiplayerBridge.Active = false; }
        Console.WriteLine("PASS world selection Scribe phase and repeated-save contracts");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public void ReconcilePostLoad(string name) => new Lifecycle(this).ReconcilePostLoad(name);
    private void LoadLocalUiStateIntoRuntime()
    {
        if (!MultiplayerBridge.Active) throw new InvalidOperationException("Single-player contract");
        SavedWorklists = new List<Worklist> { LocalSelection };
        CurrentWorklist = LocalSelection;
    }
    private void PersistLocalUiState() { }

    ENSURE_CURRENT_WORKLIST

    private sealed class Lifecycle
    {
        private readonly WorldPersistenceFixture _owner;
        public Lifecycle(WorldPersistenceFixture owner) { _owner = owner; }
        RECONCILE_POST_LOAD
    }
}
