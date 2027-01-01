using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace RevitWordImporter.Docx
{
    /// <summary>
    /// Phase 2 source boundary. A snapshot is deliberately created before a
    /// Revit transaction begins, so an unreadable or changing DOCX can never
    /// leave a partial import link in a project.
    /// </summary>
    public sealed class DocxImportService
    {
        public const string ParserVersion = "rwp-2.2.0";

        public DocxSourceSnapshot ReadSnapshot(string sourcePath)
        {
            if (String.IsNullOrWhiteSpace(sourcePath))
            {
                throw new ArgumentException("A DOCX source path is required.", "sourcePath");
            }

            string fullPath = Path.GetFullPath(sourcePath);
            if (!String.Equals(Path.GetExtension(fullPath), ".docx", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("RWP accepts .docx files only.", "sourcePath");
            }

            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException("The selected DOCX file no longer exists.", fullPath);
            }

            StableDocxSnapshot stable = new StableDocxSnapshotService().Capture(fullPath);
            DocxReadResult readResult;
            using (Stream stream = stable.OpenRead())
            {
                readResult = new DocxStructureReader().Read(stream);
            }

            return new DocxSourceSnapshot
            {
                SourcePath = stable.SourcePath,
                SourceHash = stable.Sha256,
                SourceLength = stable.Length,
                SourceLastWriteTimeUtc = stable.LastWriteTimeUtc,
                ReadResult = readResult,
                Preview = DocxImportPreview.Create(readResult)
            };
        }

        public static string ComputeSha256(string sourcePath)
        {
            StableDocxSnapshot stable = new StableDocxSnapshotService().Capture(sourcePath);
            return stable.Sha256;
        }

        public void RequireUnchanged(DocxSourceSnapshot source)
        {
            if (source == null) throw new ArgumentNullException("source");
            if (!String.Equals(source.SourceHash, ComputeSha256(source.SourcePath), StringComparison.OrdinalIgnoreCase))
                throw new DocxSourceChangedException("The DOCX source changed during the update: " + source.SourcePath);
        }
    }

    public sealed class DocxSourceSnapshot
    {
        public string SourcePath { get; set; }
        public string SourceHash { get; set; }
        public long SourceLength { get; set; }
        public DateTime SourceLastWriteTimeUtc { get; set; }
        public DocxReadResult ReadResult { get; set; }
        public DocxImportPreview Preview { get; set; }

        public string BuildReport()
        {
            StringBuilder report = new StringBuilder();
            report.AppendLine("RWP Phase 2 DOCX structure preview");
            report.AppendLine("Source: " + SourcePath);
            report.AppendLine("Parser: " + DocxImportService.ParserVersion);
            report.AppendLine("SHA-256: " + SourceHash);
            report.AppendLine("Source bytes: " + SourceLength.ToString(CultureInfo.InvariantCulture));
            report.AppendLine("Source last-write UTC: " + SourceLastWriteTimeUtc.ToString("o", CultureInfo.InvariantCulture));
            Preview.AppendTo(report);
            return report.ToString();
        }
    }

    public sealed class DocxImportPreview
    {
        private const int SampleLimit = 12;

        public int ParagraphCount { get; private set; }
        public int BodyCount { get; private set; }
        public int BulletCount { get; private set; }
        public int NumberedCount { get; private set; }
        public int LetteredCount { get; private set; }
        public int UnsupportedListCount { get; private set; }
        public int MaximumHierarchyLevel { get; private set; }
        public int IgnoredTableCount { get; private set; }
        public IList<DocxImportDiagnostic> Diagnostics { get; private set; }
        public IList<DocxParagraphNode> SampleParagraphs { get; private set; }

        public string UserKindsSummary
        {
            get
            {
                return ParagraphCount.ToString(CultureInfo.InvariantCulture) + " paragraphs: " +
                    BodyCount.ToString(CultureInfo.InvariantCulture) + " body text, " +
                    BulletCount.ToString(CultureInfo.InvariantCulture) + " bulleted, " +
                    NumberedCount.ToString(CultureInfo.InvariantCulture) + " numbered, " +
                    LetteredCount.ToString(CultureInfo.InvariantCulture) + " lettered" +
                    (UnsupportedListCount > 0 ? ", " + UnsupportedListCount.ToString(CultureInfo.InvariantCulture) + " other list item" + (UnsupportedListCount == 1 ? String.Empty : "s") : String.Empty) + ".";
            }
        }

        public string UserWarnings
        {
            get
            {
                List<string> warnings = new List<string>();
                if (IgnoredTableCount > 0)
                {
                    warnings.Add(IgnoredTableCount.ToString(CultureInfo.InvariantCulture) + " Word table(s) were skipped. Tables are not imported.");
                }

                if (Diagnostics.Any(item => item.Code == DocxImportDiagnostic.UnresolvedNumberingCode))
                {
                    warnings.Add("Some list numbers couldn't be read and may look different from Word.");
                }

                int otherUnsupportedListCount = UnsupportedListCount - Diagnostics.Count(item => item.Code == DocxImportDiagnostic.UnresolvedNumberingCode);
                if (otherUnsupportedListCount > 0)
                {
                    warnings.Add(otherUnsupportedListCount.ToString(CultureInfo.InvariantCulture) + " list paragraph(s) use a list format that Word Importer doesn't support.");
                }

                return String.Join(Environment.NewLine, warnings.ToArray());
            }
        }

        public string UserDetails
        {
            get
            {
                List<string> details = new List<string>();
                details.Add(UserKindsSummary);
                foreach (DocxImportDiagnostic diagnostic in Diagnostics)
                {
                    details.Add(diagnostic.Code + ": " + diagnostic.Message);
                }

                return String.Join(Environment.NewLine, details.ToArray());
            }
        }

        public static DocxImportPreview Create(DocxReadResult readResult)
        {
            if (readResult == null)
            {
                throw new ArgumentNullException("readResult");
            }

            DocxImportPreview preview = new DocxImportPreview
            {
                ParagraphCount = readResult.Paragraphs.Count,
                IgnoredTableCount = readResult.IgnoredTableCount,
                Diagnostics = new List<DocxImportDiagnostic>(readResult.Diagnostics),
                SampleParagraphs = readResult.Paragraphs.Take(SampleLimit).ToList()
            };

            foreach (DocxParagraphNode paragraph in readResult.Paragraphs)
            {
                preview.MaximumHierarchyLevel = Math.Max(preview.MaximumHierarchyLevel, paragraph.HierarchyLevel);
                switch (paragraph.Kind)
                {
                    case ParagraphKind.Body:
                        preview.BodyCount++;
                        break;
                    case ParagraphKind.Bullet:
                        preview.BulletCount++;
                        break;
                    case ParagraphKind.Numbered:
                        preview.NumberedCount++;
                        break;
                    case ParagraphKind.Lettered:
                        preview.LetteredCount++;
                        break;
                    case ParagraphKind.UnsupportedList:
                        preview.UnsupportedListCount++;
                        break;
                }
            }

            return preview;
        }

        public void AppendTo(StringBuilder report)
        {
            report.AppendLine("Paragraphs: " + ParagraphCount.ToString(CultureInfo.InvariantCulture));
            report.AppendLine("Kinds: Body=" + BodyCount.ToString(CultureInfo.InvariantCulture) +
                "; Bullet=" + BulletCount.ToString(CultureInfo.InvariantCulture) +
                "; Numbered=" + NumberedCount.ToString(CultureInfo.InvariantCulture) +
                "; Lettered=" + LetteredCount.ToString(CultureInfo.InvariantCulture) +
                "; Unsupported=" + UnsupportedListCount.ToString(CultureInfo.InvariantCulture));
            report.AppendLine("Maximum hierarchy level: " + MaximumHierarchyLevel.ToString(CultureInfo.InvariantCulture));
            report.AppendLine("Ignored Word tables: " + IgnoredTableCount.ToString(CultureInfo.InvariantCulture));
            report.AppendLine("Diagnostics: " + Diagnostics.Count.ToString(CultureInfo.InvariantCulture));
            foreach (DocxImportDiagnostic diagnostic in Diagnostics)
            {
                report.AppendLine("- " + diagnostic.Code + ": " + diagnostic.Message);
            }

            report.AppendLine("Paragraph preview (first " + SampleParagraphs.Count.ToString(CultureInfo.InvariantCulture) + "):");
            foreach (DocxParagraphNode paragraph in SampleParagraphs)
            {
                string label = String.IsNullOrWhiteSpace(paragraph.DisplayLabel) ? String.Empty : paragraph.DisplayLabel + " ";
                report.AppendFormat(
                    CultureInfo.InvariantCulture,
                    "[{0}] {1} L{2}: {3}{4}\n",
                    paragraph.SourceIndex,
                    paragraph.Kind,
                    paragraph.HierarchyLevel,
                    label,
                    Summarize(paragraph.PlainText));
            }

            if (ParagraphCount > SampleParagraphs.Count)
            {
                report.AppendLine("... remaining paragraphs are available to the Phase 3 renderer.");
            }
        }

        private static string Summarize(string text)
        {
            string compact = Regex.Replace(text ?? String.Empty, "\\s+", " ").Trim();
            return compact.Length <= 120 ? compact : compact.Substring(0, 117) + "...";
        }
    }
}
