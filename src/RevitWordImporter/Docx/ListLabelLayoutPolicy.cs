using System;
using System.Linq;

namespace RevitWordImporter.Docx
{
    internal static class ListLabelLayoutPolicy
    {
        public static bool UsesFixedBodyColumn(DocxParagraphNode paragraph)
        {
            if (paragraph == null || String.IsNullOrWhiteSpace(paragraph.DisplayLabel))
            {
                return false;
            }

            if (paragraph.Kind == ParagraphKind.Bullet || paragraph.Kind == ParagraphKind.Lettered)
            {
                return true;
            }

            if (paragraph.Kind != ParagraphKind.Numbered)
            {
                return false;
            }

            // Compact ordinal tokens such as 1., 10., 1.1, or iv. use the
            // list hanging-indent/tab column. Descriptive numbering labels
            // such as "PART 1 -" retain their natural measured width.
            string label = paragraph.DisplayLabel.Trim();
            return label.Length > 0 && label.Length <= 12 && !label.Any(Char.IsWhiteSpace);
        }

        public static double GetFixedBodyOffsetFeet(double indentStepFeet, double labelGapFeet)
        {
            if (indentStepFeet < 0.0 || labelGapFeet < 0.0)
            {
                throw new ArgumentOutOfRangeException("List label layout values cannot be negative.");
            }

            return indentStepFeet + labelGapFeet;
        }
    }
}
