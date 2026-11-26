using System;
using System.Collections.Generic;
using System.Xml;

namespace Better_Work_Tab.ModSupport.Mods.FluffyWorkTab
{
    internal readonly struct FluffyWorkTabSaveEvidence
    {
        internal FluffyWorkTabSaveEvidence(
            bool hasPriorityManager,
            bool hasFavouriteManager,
            bool listedInModMetadata)
        {
            HasPriorityManager = hasPriorityManager;
            HasFavouriteManager = hasFavouriteManager;
            ListedInModMetadata = listedInModMetadata;
        }

        internal bool HasPriorityManager { get; }
        internal bool HasFavouriteManager { get; }
        internal bool ListedInModMetadata { get; }
        internal bool Detected => HasPriorityManager || HasFavouriteManager || ListedInModMetadata;
    }

    /// <summary>
    /// Finds save-local evidence left by Fluffy Work Tab without requiring its assembly
    /// to be active. This intentionally ignores Fluffy's global favourites directory:
    /// global files cannot prove that a particular colony used the mod.
    /// </summary>
    internal static class FluffyWorkTabSaveDetector
    {
        internal const string PriorityManagerClass = "WorkTab.PriorityManager";
        internal const string FavouriteManagerClass = "WorkTab.FavouriteManager";

        internal static FluffyWorkTabSaveEvidence Detect(
            XmlNode root,
            string bwtComponentClass,
            out XmlNode priorityManager,
            out bool hasBwtState)
        {
            priorityManager = null;
            hasBwtState = false;
            bool hasFavouriteManager = false;
            bool listedInModMetadata = false;
            foreach (XmlNode node in root.SelectNodes("game/components/li"))
            {
                string component = node.Attributes?["Class"]?.Value;
                if (component == PriorityManagerClass && priorityManager == null)
                {
                    // Detach the import payload so it cannot keep the full save DOM alive.
                    priorityManager = new XmlDocument().ImportNode(node, deep: true);
                }
                else if (component == FavouriteManagerClass)
                    hasFavouriteManager = true;
                else if (component == bwtComponentClass)
                    hasBwtState = true;
            }

            foreach (XmlNode node in root.SelectNodes("meta/modIds/li"))
            {
                string packageId = node.InnerText;
                listedInModMetadata |= FluffyWorkTabIdentity.IsKnownPackageId(packageId);
                hasBwtState |= string.Equals(FluffyWorkTabIdentity.NormalizePackageId(packageId),
                    "coolnether123.betterworktab", StringComparison.OrdinalIgnoreCase);
            }

            return new FluffyWorkTabSaveEvidence(
                priorityManager != null, hasFavouriteManager, listedInModMetadata);
        }

        internal static FluffyWorkTabSaveEvidence Detect(
            string path,
            string bwtComponentClass,
            out XmlNode priorityManager,
            out bool hasBwtState)
        {
            priorityManager = null;
            hasBwtState = false;
            bool hasFavouriteManager = false;
            bool listedInModMetadata = false;
            var ancestors = new List<string>();
            using (XmlReader reader = XmlReader.Create(path, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                IgnoreWhitespace = true
            }))
            {
                while (reader.Read())
                {
                    if (reader.NodeType != XmlNodeType.Element) continue;

                    int depth = reader.Depth;
                    string name = reader.NamespaceURI.Length == 0 ? reader.Name : null;
                    if (depth == ancestors.Count) ancestors.Add(name);
                    else ancestors[depth] = name;

                    if (name != "li" || depth == 0) continue;

                    if (ancestors[depth - 1] == "components")
                    {
                        string component = reader.GetAttribute("Class");
                        if (component == PriorityManagerClass && priorityManager == null)
                            priorityManager = ReadCurrentElement(reader);
                        else if (component == FavouriteManagerClass)
                            hasFavouriteManager = true;
                        else if (component == bwtComponentClass)
                            hasBwtState = true;
                    }
                    else if (depth >= 2 && ancestors[depth - 1] == "modIds" && ancestors[depth - 2] == "meta")
                    {
                        string packageId = ReadCurrentElement(reader)?.InnerText;
                        listedInModMetadata |= FluffyWorkTabIdentity.IsKnownPackageId(packageId);
                        hasBwtState |= string.Equals(FluffyWorkTabIdentity.NormalizePackageId(packageId),
                            "coolnether123.betterworktab", StringComparison.OrdinalIgnoreCase);
                    }
                }
            }

            return new FluffyWorkTabSaveEvidence(
                priorityManager != null,
                hasFavouriteManager,
                listedInModMetadata);
        }

        private static XmlNode ReadCurrentElement(XmlReader reader)
        {
            // Materialize only the matching entry and leave the outer reader at its end.
            using (XmlReader entry = reader.ReadSubtree())
            {
                entry.MoveToContent();
                return new XmlDocument().ReadNode(entry);
            }
        }
    }
}
