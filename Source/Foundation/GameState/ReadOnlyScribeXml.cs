using System;
using System.Reflection;
using System.Xml;
using Verse;

namespace Better_Work_Tab.Foundation.GameState
{
    internal static class ReadOnlyScribeXml
    {
        private static readonly FieldInfo WriterField = typeof(ScribeSaver).GetField(
            "writer", BindingFlags.Instance | BindingFlags.NonPublic);

        internal static XmlElement Capture(XmlNode node)
        {
            // Import into a detached document so an opaque component does not retain the entire save.
            return node is XmlElement element
                ? (XmlElement)new XmlDocument().ImportNode(element, deep: true)
                : null;
        }

        internal static void WriteContents(XmlElement element)
        {
            // Verse already opened the deep node and wrote its Class attribute.
            var writer = WriterField?.GetValue(Scribe.saver) as XmlWriter;
            if (writer == null)
            {
                throw new InvalidOperationException("Could not access the active Scribe XML writer.");
            }

            foreach (XmlAttribute attribute in element.Attributes)
            {
                if (attribute.Name != "Class")
                {
                    attribute.WriteTo(writer);
                }
            }

            element.WriteContentTo(writer);
        }
    }
}
