using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using DocumentFormat.OpenXml.Packaging;

namespace RevitWordImporter.Docx
{
    /// <summary>
    /// Reads only direct body paragraphs. Tables and all of their child paragraphs are intentionally ignored.
    /// </summary>
    public sealed class DocxStructureReader
    {
        private static readonly XNamespace Word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        private const int HierarchyBandToleranceTwips = 180;

        public DocxReadResult Read(string docxPath)
        {
            if (String.IsNullOrWhiteSpace(docxPath))
            {
                throw new ArgumentException("A DOCX path is required.", "docxPath");
            }

            using (FileStream stream = File.Open(docxPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                return Read(stream);
            }
        }

        public DocxReadResult Read(Stream docxStream)
        {
            if (docxStream == null || !docxStream.CanRead)
            {
                throw new ArgumentException("A readable DOCX stream is required.", "docxStream");
            }

            DocxReadResult result = new DocxReadResult();
            using (WordprocessingDocument document = WordprocessingDocument.Open(docxStream, false))
            {
                MainDocumentPart mainPart = document.MainDocumentPart;
                if (mainPart == null)
                {
                    throw new InvalidDataException("The DOCX has no main document part.");
                }

                XDocument documentXml = LoadPart(mainPart);
                XElement body = documentXml.Root == null ? null : documentXml.Root.Element(Word + "body");
                if (body == null)
                {
                    throw new InvalidDataException("The DOCX main document has no body.");
                }

                XDocument stylesXml = mainPart.StyleDefinitionsPart == null ? null : LoadPart(mainPart.StyleDefinitionsPart);
                XDocument numberingXml = mainPart.NumberingDefinitionsPart == null ? null : LoadPart(mainPart.NumberingDefinitionsPart);
                StyleResolver styles = new StyleResolver(stylesXml, Word);
                NumberingResolver numbering = new NumberingResolver(numberingXml, Word);
                ListCounterState counters = new ListCounterState(numbering);

                result.IgnoredTableCount = body.Descendants(Word + "tbl").Count();
                if (result.IgnoredTableCount > 0)
                {
                    result.Diagnostics.Add(new DocxImportDiagnostic
                    {
                        Code = "IgnoredTables",
                        Message = String.Format("Ignored {0} Word table(s) and all table child content.", result.IgnoredTableCount)
                    });
                }

                int index = 0;
                int normalizedLeadingWhitespaceCount = 0;
                foreach (XElement paragraph in body.Elements(Word + "p"))
                {
                    XElement paragraphProperties = paragraph.Element(Word + "pPr");
                    string styleId = AttributeValue(paragraphProperties == null ? null : paragraphProperties.Element(Word + "pStyle"), "val");
                    string paragraphStyleId = styles.ResolveParagraphStyleId(styleId);
                    NumberingReference reference = styles.ResolveNumbering(paragraphProperties, styleId);
                    Indentation indentation = styles.ResolveIndentation(paragraphProperties, styleId);
                    DocxParagraphNode node = new DocxParagraphNode
                    {
                        SourceIndex = index++,
                        SourceStyleId = styleId,
                        SourceLeftIndentTwips = indentation.LeftTwips,
                        SourceFirstLineTwips = indentation.FirstLineTwips,
                        EffectiveLeftIndentTwips = indentation.LeftTwips,
                        EffectiveFirstLineTwips = indentation.FirstLineTwips,
                        RawNumberingLevel = reference == null ? -1 : reference.Level,
                        HierarchyLevel = 0,
                        Kind = ParagraphKind.Body
                    };

                    int removedLeadingWhitespace;
                    node.PlainText = ReadPlainText(
                        paragraph,
                        styles,
                        paragraphStyleId,
                        node.BodyEmphasis,
                        out removedLeadingWhitespace);
                    if (removedLeadingWhitespace > 0)
                    {
                        normalizedLeadingWhitespaceCount++;
                    }

                    NumberingLevelDefinition definition = ApplyNumbering(node, reference, numbering, counters, result.Diagnostics);
                    if (definition != null)
                    {
                        if (!String.IsNullOrWhiteSpace(node.DisplayLabel))
                        {
                            XElement mark = paragraphProperties == null ? null : paragraphProperties.Element(Word + "rPr");
                            node.LabelEmphasis = styles.ResolveLabelEmphasis(
                                paragraphStyleId,
                                mark,
                                definition,
                                node.DisplayLabel.Length);
                        }

                        // Word composes paragraph, numbering-level, and style
                        // indentation per attribute.  A paragraph-level
                        // <w:ind w:right="..."/> does not reset the inherited
                        // list left/hanging values.  Likewise, the generic
                        // List Paragraph style must not flatten distinct ilvl
                        // definitions.  Only an explicitly present paragraph
                        // left/first-line attribute overrides numbering.
                        if (!indentation.HasParagraphLeft && definition.HasLeftIndent)
                        {
                            node.EffectiveLeftIndentTwips = definition.LeftIndentTwips;
                        }
                        if (!indentation.HasParagraphFirstLine && definition.HasFirstLineIndent)
                        {
                            node.EffectiveFirstLineTwips = definition.FirstLineTwips;
                        }
                    }

                    result.Paragraphs.Add(node);
                }

                ResolveEffectiveHierarchy(result.Paragraphs);
                if (normalizedLeadingWhitespaceCount > 0)
                {
                    result.Diagnostics.Add(new DocxImportDiagnostic
                    {
                        Code = "LeadingLayoutWhitespaceNormalized",
                        Message = String.Format(
                            "Normalized leading tab/space layout characters in {0} paragraph(s); hierarchy is rendered from resolved paragraph structure.",
                            normalizedLeadingWhitespaceCount)
                    });
                }
            }

            return result;
        }

        private static NumberingLevelDefinition ApplyNumbering(
            DocxParagraphNode node,
            NumberingReference reference,
            NumberingResolver numbering,
            ListCounterState counters,
            IList<DocxImportDiagnostic> diagnostics)
        {
            if (reference == null || reference.IsExplicitlyDisabled)
            {
                return null;
            }

            NumberingLevelDefinition definition = numbering.GetDefinition(reference.NumberingId, reference.Level);
            if (definition == null)
            {
                node.Kind = ParagraphKind.UnsupportedList;
                node.NumberingId = reference.NumberingId;
                diagnostics.Add(new DocxImportDiagnostic
                {
                    Code = DocxImportDiagnostic.UnresolvedNumberingCode,
                    Message = String.Format("Paragraph {0} references unresolved numbering id {1}.", node.SourceIndex, reference.NumberingId)
                });
                return null;
            }

            node.NumberingId = reference.NumberingId;
            node.NumberingFormat = definition.NumberingFormat;
            node.LabelTemplate = definition.LabelTemplate;
            node.DisplayLabel = counters.NextLabel(reference, definition);
            node.Kind = Classify(definition.NumberingFormat);
            return definition;
        }

        private static ParagraphKind Classify(string numberingFormat)
        {
            if (String.Equals(numberingFormat, "bullet", StringComparison.OrdinalIgnoreCase))
            {
                return ParagraphKind.Bullet;
            }

            if (String.Equals(numberingFormat, "lowerLetter", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(numberingFormat, "upperLetter", StringComparison.OrdinalIgnoreCase))
            {
                return ParagraphKind.Lettered;
            }

            return ParagraphKind.Numbered;
        }

        private static XDocument LoadPart(OpenXmlPart part)
        {
            using (Stream stream = part.GetStream())
            {
                return XDocument.Load(stream, LoadOptions.PreserveWhitespace);
            }
        }

        private static string ReadPlainText(
            XElement paragraph,
            StyleResolver styles,
            string paragraphStyleId,
            IList<DocxEmphasisRange> ranges,
            out int removedLeadingWhitespace)
        {
            StringBuilder text = new StringBuilder();
            XElement lastRun = null;
            XElement lastParagraph = null;
            string lastParagraphStyleId = null;
            DocxEmphasisRange lastEmphasis = null;
            bool hasCachedEmphasis = false;
            foreach (XElement element in paragraph.Descendants())
            {
                int start = text.Length;
                if (element.Name == Word + "t")
                {
                    text.Append(element.Value);
                }
                else if (element.Name == Word + "tab")
                {
                    text.Append('\t');
                }
                else if (element.Name == Word + "br" || element.Name == Word + "cr")
                {
                    text.Append(Environment.NewLine);
                }

                int length = text.Length - start;
                if (length == 0)
                {
                    continue;
                }

                XElement containingParagraph = element.Ancestors(Word + "p").FirstOrDefault();
                XElement run = element.Ancestors(Word + "r").FirstOrDefault();
                if (run != null && !Object.ReferenceEquals(
                    run.Ancestors(Word + "p").FirstOrDefault(),
                    containingParagraph))
                {
                    run = null;
                }

                string currentParagraphStyleId = paragraphStyleId;
                if (containingParagraph != null && !Object.ReferenceEquals(containingParagraph, paragraph))
                {
                    XElement nestedProperties = containingParagraph.Element(Word + "pPr");
                    string nestedStyleId = AttributeValue(
                        nestedProperties == null ? null : nestedProperties.Element(Word + "pStyle"),
                        "val");
                    currentParagraphStyleId = styles.ResolveParagraphStyleId(nestedStyleId);
                }

                DocxEmphasisRange emphasis;
                if (hasCachedEmphasis &&
                    Object.ReferenceEquals(lastRun, run) &&
                    Object.ReferenceEquals(lastParagraph, containingParagraph) &&
                    String.Equals(lastParagraphStyleId, currentParagraphStyleId, StringComparison.Ordinal))
                {
                    emphasis = lastEmphasis == null ? null : lastEmphasis.WithBounds(start, length);
                }
                else
                {
                    XElement runProperties = run == null ? null : run.Element(Word + "rPr");
                    emphasis = styles.ResolveRunEmphasis(currentParagraphStyleId, runProperties, start, length);
                }

                AppendEmphasis(ranges, emphasis);
                lastRun = run;
                lastParagraph = containingParagraph;
                lastParagraphStyleId = currentParagraphStyleId;
                lastEmphasis = emphasis;
                hasCachedEmphasis = true;
            }

            string normalized = NormalizeLeadingLayoutWhitespace(text.ToString(), out removedLeadingWhitespace);
            if (removedLeadingWhitespace > 0)
            {
                TrimLeadingEmphasis(ranges, removedLeadingWhitespace);
            }

            return normalized;
        }

        private static void AppendEmphasis(IList<DocxEmphasisRange> ranges, DocxEmphasisRange next)
        {
            if (next == null)
            {
                return;
            }

            if (ranges.Count > 0)
            {
                DocxEmphasisRange last = ranges[ranges.Count - 1];
                if (last.Start + last.Length == next.Start && last.HasSameEmphasis(next))
                {
                    ranges[ranges.Count - 1] = last.WithBounds(last.Start, last.Length + next.Length);
                    return;
                }
            }

            ranges.Add(next);
        }

        private static void TrimLeadingEmphasis(IList<DocxEmphasisRange> ranges, int removed)
        {
            int index = 0;
            while (index < ranges.Count)
            {
                DocxEmphasisRange range = ranges[index];
                int end = range.Start + range.Length;
                if (end <= removed)
                {
                    ranges.RemoveAt(index);
                    continue;
                }

                if (range.Start < removed)
                {
                    ranges[index] = range.WithBounds(0, end - removed);
                }
                else
                {
                    ranges[index] = range.WithBounds(range.Start - removed, range.Length);
                }

                index++;
            }
        }

        private static string NormalizeLeadingLayoutWhitespace(string text, out int removed)
        {
            removed = 0;
            if (String.IsNullOrEmpty(text))
            {
                return text;
            }

            int index = 0;
            while (index < text.Length && Char.IsWhiteSpace(text[index]))
            {
                index++;
            }

            removed = index;
            return index == 0 ? text : text.Substring(index);
        }

        private static void ResolveEffectiveHierarchy(IList<DocxParagraphNode> paragraphs)
        {
            // Resolve bands in document order.  A global sort lets an indent
            // used only much later in a different Word list create a phantom
            // intermediate level for earlier paragraphs.  For example, the
            // Epoxy fixture's Part 1 -> 1.1 -> A. sequence became 0 -> 2 ->
            // 3 even though it is the intended 0 -> 1 -> 2 progression.
            IList<HierarchyIndentBand> bands = new List<HierarchyIndentBand>();
            foreach (DocxParagraphNode paragraph in paragraphs)
            {
                int indent = Math.Max(0, paragraph.EffectiveLeftIndentTwips);
                HierarchyIndentBand nearest = bands
                    .OrderBy(item => Math.Abs(item.IndentTwips - indent))
                    .FirstOrDefault();
                if (nearest != null && Math.Abs(nearest.IndentTwips - indent) <= HierarchyBandToleranceTwips)
                {
                    paragraph.HierarchyLevel = nearest.Level;
                    continue;
                }

                HierarchyIndentBand preceding = bands
                    .Where(item => item.IndentTwips < indent)
                    .OrderByDescending(item => item.IndentTwips)
                    .FirstOrDefault();
                int level = preceding == null ? 0 : preceding.Level + 1;
                bands.Add(new HierarchyIndentBand
                {
                    IndentTwips = indent,
                    Level = level
                });
                paragraph.HierarchyLevel = level;
            }
        }

        private static string AttributeValue(XElement element, string name)
        {
            return element == null ? null : (string)element.Attribute(Word + name);
        }

        private static bool? ReadOnOff(string value)
        {
            if (String.Equals(value, "1", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(value, "true", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(value, "on", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (String.Equals(value, "0", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(value, "false", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(value, "off", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return null;
        }

        private static bool? ReadProperty(XElement runProperties, string name)
        {
            XElement property = runProperties == null ? null : runProperties.Element(Word + name);
            if (property == null)
            {
                return null;
            }

            string value = AttributeValue(property, "val");
            if (String.Equals(name, "u", StringComparison.Ordinal))
            {
                return String.IsNullOrEmpty(value) || String.Equals(value, "none", StringComparison.OrdinalIgnoreCase)
                    ? false
                    : true;
            }

            return value == null ? true : ReadOnOff(value);
        }

        private sealed class Indentation
        {
            public int LeftTwips { get; set; }
            public int FirstLineTwips { get; set; }
            public bool HasLeft { get; set; }
            public bool HasFirstLine { get; set; }
            public bool HasParagraphLeft { get; set; }
            public bool HasParagraphFirstLine { get; set; }
        }

        private sealed class HierarchyIndentBand
        {
            public int IndentTwips { get; set; }
            public int Level { get; set; }
        }

        private sealed class StyleResolver
        {
            private readonly Dictionary<string, XElement> _styles;
            private readonly Dictionary<string, XElement> _characterStyles;
            private readonly string _defaultParagraphStyleId;
            private readonly XElement _defaultRunProperties;
            private readonly XNamespace _word;

            public StyleResolver(XDocument styles, XNamespace word)
            {
                _word = word;
                _styles = styles == null || styles.Root == null
                    ? new Dictionary<string, XElement>()
                    : styles.Root.Elements(word + "style")
                        .Where(style => String.Equals(AttributeValue(style, "type"), "paragraph", StringComparison.OrdinalIgnoreCase))
                        .Where(style => !String.IsNullOrWhiteSpace(AttributeValue(style, "styleId")))
                        .ToDictionary(style => AttributeValue(style, "styleId"), style => style);

                _characterStyles = new Dictionary<string, XElement>(StringComparer.Ordinal);
                if (styles != null && styles.Root != null)
                {
                    foreach (XElement style in styles.Root.Elements(word + "style"))
                    {
                        string styleId = AttributeValue(style, "styleId");
                        if (String.Equals(AttributeValue(style, "type"), "character", StringComparison.OrdinalIgnoreCase) &&
                            !String.IsNullOrWhiteSpace(styleId) &&
                            !_characterStyles.ContainsKey(styleId))
                        {
                            _characterStyles.Add(styleId, style);
                        }
                    }

                    _defaultParagraphStyleId = styles.Root.Elements(word + "style")
                        .Where(style => String.Equals(AttributeValue(style, "type"), "paragraph", StringComparison.OrdinalIgnoreCase))
                        .Where(style => ReadOnOff(AttributeValue(style, "default")) == true)
                        .Select(style => AttributeValue(style, "styleId"))
                        .LastOrDefault(styleId => !String.IsNullOrWhiteSpace(styleId) && _styles.ContainsKey(styleId));

                    XElement documentDefaults = styles.Root.Element(word + "docDefaults");
                    XElement runDefaults = documentDefaults == null ? null : documentDefaults.Element(word + "rPrDefault");
                    _defaultRunProperties = runDefaults == null ? null : runDefaults.Element(word + "rPr");
                }
            }

            public string ResolveParagraphStyleId(string styleId)
            {
                return !String.IsNullOrWhiteSpace(styleId) && _styles.ContainsKey(styleId)
                    ? styleId
                    : _defaultParagraphStyleId;
            }

            public DocxEmphasisRange ResolveRunEmphasis(
                string paragraphStyleId,
                XElement runProperties,
                int start,
                int length)
            {
                return MakeRange(
                    start,
                    length,
                    ResolveProperty(paragraphStyleId, runProperties, "b"),
                    ResolveProperty(paragraphStyleId, runProperties, "i"),
                    ResolveProperty(paragraphStyleId, runProperties, "u"));
            }

            public DocxEmphasisRange ResolveLabelEmphasis(
                string paragraphStyleId,
                XElement mark,
                NumberingLevelDefinition level,
                int length)
            {
                bool boldBeforeLevel = ResolveProperty(paragraphStyleId, mark, "b");
                bool italicBeforeLevel = ResolveProperty(paragraphStyleId, mark, "i");
                bool? levelBold = level.Bold ?? ReadStyleValue(_characterStyles, level.CharacterStyleId, "b");
                bool? levelItalic = level.Italic ?? ReadStyleValue(_characterStyles, level.CharacterStyleId, "i");
                bool? levelUnderline = level.Underline ?? ReadStyleValue(_characterStyles, level.CharacterStyleId, "u");
                return MakeRange(
                    0,
                    length,
                    levelBold ?? boldBeforeLevel,
                    levelItalic ?? italicBeforeLevel,
                    levelUnderline ?? false);
            }

            private bool ResolveProperty(string paragraphStyleId, XElement runProperties, string name)
            {
                bool? direct = ReadProperty(runProperties, name);
                bool? paragraph = ReadStyleValue(_styles, paragraphStyleId, name);
                string characterStyleId = AttributeValue(
                    runProperties == null ? null : runProperties.Element(_word + "rStyle"),
                    "val");
                bool? character = ReadStyleValue(_characterStyles, characterStyleId, name);
                bool? defaults = ReadProperty(_defaultRunProperties, name);

                if (String.Equals(name, "b", StringComparison.Ordinal) ||
                    String.Equals(name, "i", StringComparison.Ordinal))
                {
                    if (direct.HasValue)
                    {
                        return direct.Value;
                    }

                    if (character == true)
                    {
                        return paragraph != true;
                    }

                    return paragraph ?? defaults ?? false;
                }

                return direct ?? character ?? paragraph ?? defaults ?? false;
            }

            private bool? ReadStyleValue(Dictionary<string, XElement> styleSet, string styleId, string name)
            {
                HashSet<string> visited = new HashSet<string>(StringComparer.Ordinal);
                string current = styleId;
                while (!String.IsNullOrWhiteSpace(current) && visited.Add(current))
                {
                    XElement style;
                    if (!styleSet.TryGetValue(current, out style))
                    {
                        return null;
                    }

                    XElement runProperties = style.Element(_word + "rPr");
                    bool? value = ReadProperty(runProperties, name);
                    if (value.HasValue)
                    {
                        return value;
                    }

                    current = AttributeValue(style.Element(_word + "basedOn"), "val");
                }

                return null;
            }

            private static DocxEmphasisRange MakeRange(
                int start,
                int length,
                bool bold,
                bool italic,
                bool underline)
            {
                return length <= 0 || (!bold && !italic && !underline)
                    ? null
                    : new DocxEmphasisRange(start, length, bold, italic, underline);
            }

            public NumberingReference ResolveNumbering(XElement paragraphProperties, string styleId)
            {
                NumberingReference direct = ReadNumbering(paragraphProperties == null ? null : paragraphProperties.Element(_word + "numPr"));
                if (direct != null)
                {
                    return direct;
                }

                return ResolveFromStyle(styleId, new HashSet<string>());
            }

            public Indentation ResolveIndentation(XElement paragraphProperties, string styleId)
            {
                Indentation resolved = ResolveIndentationFromStyle(styleId, new HashSet<string>());
                XElement paragraphIndentation = paragraphProperties == null
                    ? null
                    : paragraphProperties.Element(_word + "ind");
                ApplyIndentationAttributes(paragraphIndentation, resolved, true);
                return resolved;
            }

            private NumberingReference ResolveFromStyle(string styleId, ISet<string> visited)
            {
                XElement style;
                if (String.IsNullOrWhiteSpace(styleId) || !visited.Add(styleId) || !_styles.TryGetValue(styleId, out style))
                {
                    return null;
                }

                XElement ppr = style.Element(_word + "pPr");
                NumberingReference direct = ReadNumbering(ppr == null ? null : ppr.Element(_word + "numPr"));
                if (direct != null)
                {
                    return direct;
                }

                return ResolveFromStyle(AttributeValue(style.Element(_word + "basedOn"), "val"), visited);
            }

            private Indentation ResolveIndentationFromStyle(string styleId, ISet<string> visited)
            {
                XElement style;
                if (String.IsNullOrWhiteSpace(styleId) || !visited.Add(styleId) || !_styles.TryGetValue(styleId, out style))
                {
                    return new Indentation();
                }

                XElement ppr = style.Element(_word + "pPr");
                Indentation resolved = ResolveIndentationFromStyle(
                    AttributeValue(style.Element(_word + "basedOn"), "val"),
                    visited);
                ApplyIndentationAttributes(ppr == null ? null : ppr.Element(_word + "ind"), resolved, false);
                return resolved;
            }

            private static void ApplyIndentationAttributes(
                XElement indentation,
                Indentation target,
                bool paragraphLevel)
            {
                if (indentation == null || target == null)
                {
                    return;
                }

                string leftText = AttributeValue(indentation, "start") ?? AttributeValue(indentation, "left");
                if (leftText != null)
                {
                    target.LeftTwips = ParseTwips(leftText);
                    target.HasLeft = true;
                    if (paragraphLevel)
                    {
                        target.HasParagraphLeft = true;
                    }
                }

                string hangingText = AttributeValue(indentation, "hanging");
                string firstLineText = AttributeValue(indentation, "firstLine");
                if (hangingText != null)
                {
                    target.FirstLineTwips = -ParseTwips(hangingText);
                    target.HasFirstLine = true;
                    if (paragraphLevel)
                    {
                        target.HasParagraphFirstLine = true;
                    }
                }
                else if (firstLineText != null)
                {
                    target.FirstLineTwips = ParseTwips(firstLineText);
                    target.HasFirstLine = true;
                    if (paragraphLevel)
                    {
                        target.HasParagraphFirstLine = true;
                    }
                }
            }

            private NumberingReference ReadNumbering(XElement numberingProperties)
            {
                if (numberingProperties == null)
                {
                    return null;
                }

                string numberId = AttributeValue(numberingProperties.Element(_word + "numId"), "val");
                string levelText = AttributeValue(numberingProperties.Element(_word + "ilvl"), "val");
                int level;
                if (!Int32.TryParse(levelText, out level))
                {
                    level = 0;
                }

                return new NumberingReference
                {
                    NumberingId = numberId,
                    Level = level,
                    IsExplicitlyDisabled = String.Equals(numberId, "0", StringComparison.Ordinal)
                };
            }

            private static int ParseTwips(string value)
            {
                int parsed;
                return Int32.TryParse(value, out parsed) ? parsed : 0;
            }
        }

        private sealed class NumberingResolver
        {
            private readonly Dictionary<string, Dictionary<int, NumberingLevelDefinition>> _levelsByNumberingId;

            public NumberingResolver(XDocument numbering, XNamespace word)
            {
                _levelsByNumberingId = new Dictionary<string, Dictionary<int, NumberingLevelDefinition>>();
                if (numbering == null || numbering.Root == null)
                {
                    return;
                }

                Dictionary<string, XElement> abstracts = numbering.Root.Elements(word + "abstractNum")
                    .Where(item => !String.IsNullOrWhiteSpace(AttributeValue(item, "abstractNumId")))
                    .ToDictionary(item => AttributeValue(item, "abstractNumId"), item => item);

                foreach (XElement instance in numbering.Root.Elements(word + "num"))
                {
                    string numberId = AttributeValue(instance, "numId");
                    string abstractId = AttributeValue(instance.Element(word + "abstractNumId"), "val");
                    XElement abstractDefinition;
                    if (String.IsNullOrWhiteSpace(numberId) || String.IsNullOrWhiteSpace(abstractId) || !abstracts.TryGetValue(abstractId, out abstractDefinition))
                    {
                        continue;
                    }

                    Dictionary<int, NumberingLevelDefinition> levels = abstractDefinition.Elements(word + "lvl")
                        .Select(level => BuildLevel(level, word))
                        .Where(level => level != null)
                        .ToDictionary(level => level.Level, level => level);

                    ApplyOverrides(levels, instance, word);
                    _levelsByNumberingId[numberId] = levels;
                }
            }

            public NumberingLevelDefinition GetDefinition(string numberingId, int level)
            {
                Dictionary<int, NumberingLevelDefinition> levels;
                NumberingLevelDefinition definition;
                return !String.IsNullOrWhiteSpace(numberingId) && _levelsByNumberingId.TryGetValue(numberingId, out levels) && levels.TryGetValue(level, out definition)
                    ? definition
                    : null;
            }

            private static NumberingLevelDefinition BuildLevel(XElement level, XNamespace word)
            {
                int levelNumber;
                if (!Int32.TryParse(AttributeValue(level, "ilvl"), out levelNumber))
                {
                    return null;
                }

                int startAt;
                if (!Int32.TryParse(AttributeValue(level.Element(word + "start"), "val"), out startAt))
                {
                    startAt = 1;
                }

                XElement indentation = level.Element(word + "pPr") == null
                    ? null
                    : level.Element(word + "pPr").Element(word + "ind");
                string leftText = AttributeValue(indentation, "start") ?? AttributeValue(indentation, "left");
                string hangingText = AttributeValue(indentation, "hanging");
                string firstLineText = AttributeValue(indentation, "firstLine");
                XElement runProperties = level.Element(word + "rPr");
                return new NumberingLevelDefinition
                {
                    Level = levelNumber,
                    StartAt = startAt,
                    NumberingFormat = AttributeValue(level.Element(word + "numFmt"), "val") ?? "decimal",
                    LabelTemplate = AttributeValue(level.Element(word + "lvlText"), "val"),
                    LeftIndentTwips = ParseTwips(leftText),
                    FirstLineTwips = hangingText != null
                        ? -ParseTwips(hangingText)
                        : ParseTwips(firstLineText),
                    HasLeftIndent = leftText != null,
                    HasFirstLineIndent = hangingText != null || firstLineText != null,
                    Bold = ReadProperty(runProperties, "b"),
                    Italic = ReadProperty(runProperties, "i"),
                    Underline = ReadProperty(runProperties, "u"),
                    CharacterStyleId = AttributeValue(
                        runProperties == null ? null : runProperties.Element(word + "rStyle"),
                        "val")
                };
            }

            private static int ParseTwips(string value)
            {
                int parsed;
                return Int32.TryParse(value, out parsed) ? parsed : 0;
            }

            private static void ApplyOverrides(Dictionary<int, NumberingLevelDefinition> levels, XElement instance, XNamespace word)
            {
                foreach (XElement overrideItem in instance.Elements(word + "lvlOverride"))
                {
                    int level;
                    if (!Int32.TryParse(AttributeValue(overrideItem, "ilvl"), out level) || !levels.ContainsKey(level))
                    {
                        continue;
                    }

                    int startOverride;
                    if (Int32.TryParse(AttributeValue(overrideItem.Element(word + "startOverride"), "val"), out startOverride))
                    {
                        levels[level].StartAt = startOverride;
                    }

                    XElement replacement = overrideItem.Element(word + "lvl");
                    if (replacement != null)
                    {
                        NumberingLevelDefinition replacementDefinition = BuildLevel(replacement, word);
                        if (replacementDefinition != null)
                        {
                            levels[level] = replacementDefinition;
                        }
                    }
                }
            }
        }

        private sealed class ListCounterState
        {
            private readonly NumberingResolver _resolver;
            private readonly Dictionary<string, Dictionary<int, int>> _values = new Dictionary<string, Dictionary<int, int>>();

            public ListCounterState(NumberingResolver resolver)
            {
                _resolver = resolver;
            }

            public string NextLabel(NumberingReference reference, NumberingLevelDefinition definition)
            {
                Dictionary<int, int> counters;
                if (!_values.TryGetValue(reference.NumberingId, out counters))
                {
                    counters = new Dictionary<int, int>();
                    _values.Add(reference.NumberingId, counters);
                }

                foreach (int deeperLevel in counters.Keys.Where(level => level > reference.Level).ToList())
                {
                    counters.Remove(deeperLevel);
                }

                int current;
                if (!counters.TryGetValue(reference.Level, out current))
                {
                    current = definition.StartAt;
                }
                else
                {
                    current++;
                }

                counters[reference.Level] = current;
                string template = String.IsNullOrEmpty(definition.LabelTemplate) ? "%1." : definition.LabelTemplate;
                return Regex.Replace(template, "%([1-9])", match =>
                {
                    int referencedLevel = Int32.Parse(match.Groups[1].Value) - 1;
                    NumberingLevelDefinition referencedDefinition = _resolver.GetDefinition(reference.NumberingId, referencedLevel);
                    int referencedValue;
                    if (!counters.TryGetValue(referencedLevel, out referencedValue))
                    {
                        referencedValue = referencedDefinition == null ? 1 : referencedDefinition.StartAt;
                    }

                    return ListMarkerFormatter.Format(referencedValue, referencedDefinition == null ? "decimal" : referencedDefinition.NumberingFormat);
                });
            }
        }
    }
}
