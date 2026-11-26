using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Better_Work_Tab.UI.WorkGrid.Rendering
{
    /// <summary>
    /// Keeps the prepared contrast-label path independent from RimWorld's
    /// mutable rich-text caches while preserving its markup visibility rules.
    /// </summary>
    internal static class PreparedPawnLabelText
    {
        // These patterns intentionally mirror RimWorld's native rich-text tag
        // stripper. The immutable Regex instances do not enter its resolver or
        // grow the process-wide color cache.
        private static readonly Regex XmlTagRegex = new Regex("<[^>]*>");
        private static readonly Regex ControlTagRegex = new Regex("\\([\\*\\/][^\\)]*\\)");
        private static readonly Regex FormattingTag = new Regex("</?(?:b|i|color|size)(?:=[^>]+)?>", RegexOptions.IgnoreCase);

        internal static string Fit(string label, float width, Func<string, float> measure)
        {
            if (width <= 0f || label.Length == 0) return string.Empty;
            if (measure(label) <= width) return label;

            const string ellipsis = "…";
            if (measure(ellipsis) > width) return string.Empty;

            MatchCollection tags = FormattingTag.Matches(label);
            var textEnds = new List<int>(label.Length);
            var elements = StringInfo.GetTextElementEnumerator(label);
            int tagIndex = 0;
            while (elements.MoveNext())
            {
                int start = elements.ElementIndex;
                if (tagIndex < tags.Count && start >= tags[tagIndex].Index + tags[tagIndex].Length)
                    tagIndex++;
                if (tagIndex == tags.Count || start < tags[tagIndex].Index)
                    textEnds.Add(start + elements.GetTextElement().Length);
            }

            int low = 0;
            int high = Math.Max(0, textEnds.Count - 1);
            string fitted = ellipsis;
            while (low < high)
            {
                int middle = (low + high + 1) / 2;
                int end = textEnds[middle - 1];
                var candidate = new StringBuilder(label.Length).Append(label, 0, end).Append(ellipsis);
                // Keep the original tag sequence balanced, including spans in the omitted text.
                foreach (Match tag in tags)
                {
                    if (tag.Index >= end) candidate.Append(tag.Value);
                }

                string value = candidate.ToString();
                if (measure(value) <= width)
                {
                    fitted = value;
                    low = middle;
                }
                else high = middle - 1;
            }

            return fitted;
        }

        internal static string StripMarkup(string richText)
        {
            if (richText == null)
            {
                throw new ArgumentNullException(nameof(richText));
            }

            // The native tag stripper has this fast path: a control close
            // token is only special when the source contains a control opener
            // or an XML opener somewhere else in the same value.
            if (richText.Length == 0 ||
                (richText.IndexOf("(*", StringComparison.Ordinal) < 0 &&
                 richText.IndexOf('<') < 0))
            {
                return richText;
            }

            string withoutXml = XmlTagRegex.Replace(richText, string.Empty);
            return ControlTagRegex.Replace(withoutXml, string.Empty);
        }
    }
}
