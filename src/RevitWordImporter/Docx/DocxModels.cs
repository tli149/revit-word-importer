using System;
using System.Collections.Generic;

namespace RevitWordImporter.Docx
{
    public enum ParagraphKind
    {
        Body,
        Bullet,
        Numbered,
        Lettered,
        UnsupportedList
    }

    public sealed class DocxParagraphNode
    {
        public DocxParagraphNode()
        {
            BodyEmphasis = new List<DocxEmphasisRange>();
        }

        public int SourceIndex { get; set; }
        public string PlainText { get; set; }
        public ParagraphKind Kind { get; set; }
        public int HierarchyLevel { get; set; }
        public int SourceLeftIndentTwips { get; set; }
        public int SourceFirstLineTwips { get; set; }
        public int EffectiveLeftIndentTwips { get; set; }
        public int EffectiveFirstLineTwips { get; set; }
        public int RawNumberingLevel { get; set; }
        public string SourceStyleId { get; set; }
        public string NumberingId { get; set; }
        public string NumberingFormat { get; set; }
        public string LabelTemplate { get; set; }
        public string DisplayLabel { get; set; }
        internal IList<DocxEmphasisRange> BodyEmphasis { get; private set; }
        internal DocxEmphasisRange LabelEmphasis { get; set; }
    }

    internal sealed class DocxEmphasisRange
    {
        internal DocxEmphasisRange(int start, int length, bool bold, bool italic, bool underline)
        {
            Start = start;
            Length = length;
            Bold = bold;
            Italic = italic;
            Underline = underline;
        }

        internal int Start { get; private set; }
        internal int Length { get; private set; }
        internal bool Bold { get; private set; }
        internal bool Italic { get; private set; }
        internal bool Underline { get; private set; }

        internal bool HasSameEmphasis(DocxEmphasisRange other)
        {
            return other != null &&
                Bold == other.Bold &&
                Italic == other.Italic &&
                Underline == other.Underline;
        }

        internal DocxEmphasisRange WithBounds(int start, int length)
        {
            return new DocxEmphasisRange(start, length, Bold, Italic, Underline);
        }

        internal static bool TryMapToNote(
            string source,
            string actual,
            IList<DocxEmphasisRange> ranges,
            out IList<DocxEmphasisRange> mapped)
        {
            mapped = null;
            if (source == null || actual == null || ranges == null)
            {
                return false;
            }

            int crlfCount = 0;
            for (int index = 0; index < source.Length; index++)
            {
                if (source[index] == '\r' && index + 1 < source.Length && source[index + 1] == '\n')
                {
                    crlfCount++;
                    index++;
                }
            }

            if ((long)source.Length - crlfCount + 1 != actual.Length)
            {
                return false;
            }

            int[] boundaries = new int[source.Length + 1];
            int sourceIndex = 0;
            int actualIndex = 0;
            while (sourceIndex < source.Length)
            {
                boundaries[sourceIndex] = actualIndex;
                char current = source[sourceIndex];
                if (Char.IsHighSurrogate(current))
                {
                    if (sourceIndex + 1 >= source.Length ||
                        !Char.IsLowSurrogate(source[sourceIndex + 1]) ||
                        actualIndex + 1 >= actual.Length ||
                        actual[actualIndex] != current ||
                        actual[actualIndex + 1] != source[sourceIndex + 1])
                    {
                        return false;
                    }

                    boundaries[sourceIndex + 1] = -1;
                    sourceIndex += 2;
                    actualIndex += 2;
                    boundaries[sourceIndex] = actualIndex;
                    continue;
                }

                if (Char.IsLowSurrogate(current))
                {
                    return false;
                }

                if (current == '\r' && sourceIndex + 1 < source.Length && source[sourceIndex + 1] == '\n')
                {
                    if (actualIndex >= actual.Length || actual[actualIndex] != '\r')
                    {
                        return false;
                    }

                    boundaries[sourceIndex + 1] = -1;
                    sourceIndex += 2;
                    actualIndex++;
                    boundaries[sourceIndex] = actualIndex;
                    continue;
                }

                if (current == '\n' || actualIndex >= actual.Length || actual[actualIndex] != current)
                {
                    return false;
                }

                sourceIndex++;
                actualIndex++;
                boundaries[sourceIndex] = actualIndex;
            }

            if (actualIndex != actual.Length - 1 || actual[actualIndex] != '\r')
            {
                return false;
            }

            List<DocxEmphasisRange> mappedRanges = new List<DocxEmphasisRange>();
            int previousEnd = 0;
            foreach (DocxEmphasisRange range in ranges)
            {
                if (range == null ||
                    range.Start < previousEnd ||
                    range.Start < 0 ||
                    range.Length <= 0 ||
                    range.Start > source.Length ||
                    range.Length > source.Length - range.Start ||
                    (!range.Bold && !range.Italic && !range.Underline))
                {
                    return false;
                }

                int end = range.Start + range.Length;
                int mappedStart = boundaries[range.Start];
                int mappedEnd = boundaries[end];
                if (mappedStart < 0 || mappedEnd <= mappedStart || mappedEnd > actualIndex)
                {
                    return false;
                }

                mappedRanges.Add(range.WithBounds(mappedStart, mappedEnd - mappedStart));
                previousEnd = end;
            }

            mapped = mappedRanges;
            return true;
        }
    }

    public sealed class DocxImportDiagnostic
    {
        internal const string UnresolvedNumberingCode = "UnresolvedNumbering";

        public string Code { get; set; }
        public string Message { get; set; }
    }

    public sealed class DocxReadResult
    {
        public DocxReadResult()
        {
            Paragraphs = new List<DocxParagraphNode>();
            Diagnostics = new List<DocxImportDiagnostic>();
        }

        public IList<DocxParagraphNode> Paragraphs { get; private set; }
        public IList<DocxImportDiagnostic> Diagnostics { get; private set; }
        public int IgnoredTableCount { get; set; }
    }

    internal sealed class ParagraphPlacementCounts
    {
        private ParagraphPlacementCounts()
        {
            FirstOverflowParagraphIndex = -1;
        }

        public int SourceParagraphCount { get; private set; }
        public int PlacedParagraphCount { get; private set; }
        public int OverflowParagraphCount { get; private set; }
        public int FirstOverflowParagraphIndex { get; private set; }

        internal static bool IsBlankBodyParagraph(DocxParagraphNode paragraph)
        {
            return String.IsNullOrWhiteSpace(paragraph.DisplayLabel) &&
                String.IsNullOrWhiteSpace(paragraph.PlainText);
        }

        internal static ParagraphPlacementCounts Count(
            IList<DocxParagraphNode> paragraphs,
            int acceptedPrefixLength)
        {
            if (paragraphs == null)
            {
                throw new ArgumentNullException("paragraphs");
            }

            if (acceptedPrefixLength < 0 || acceptedPrefixLength > paragraphs.Count)
            {
                throw new ArgumentOutOfRangeException("acceptedPrefixLength");
            }

            ParagraphPlacementCounts counts = new ParagraphPlacementCounts();
            for (int index = 0; index < paragraphs.Count; index++)
            {
                DocxParagraphNode paragraph = paragraphs[index];
                if (IsBlankBodyParagraph(paragraph))
                {
                    continue;
                }

                if (index < acceptedPrefixLength)
                {
                    counts.PlacedParagraphCount++;
                }
                else
                {
                    if (counts.FirstOverflowParagraphIndex < 0)
                    {
                        counts.FirstOverflowParagraphIndex = paragraph.SourceIndex;
                    }

                    counts.OverflowParagraphCount++;
                }
            }

            counts.SourceParagraphCount = counts.PlacedParagraphCount + counts.OverflowParagraphCount;
            return counts;
        }
    }

    internal sealed class NumberingReference
    {
        public string NumberingId { get; set; }
        public int Level { get; set; }
        public bool IsExplicitlyDisabled { get; set; }
    }

    internal sealed class NumberingLevelDefinition
    {
        public int Level { get; set; }
        public int StartAt { get; set; }
        public string NumberingFormat { get; set; }
        public string LabelTemplate { get; set; }
        public int LeftIndentTwips { get; set; }
        public int FirstLineTwips { get; set; }
        public bool HasLeftIndent { get; set; }
        public bool HasFirstLineIndent { get; set; }
        public bool? Bold { get; set; }
        public bool? Italic { get; set; }
        public bool? Underline { get; set; }
        public string CharacterStyleId { get; set; }
    }
}
