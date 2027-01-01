using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace RevitWordImporter.Revit
{
    /// <summary>
    /// Profiles the actual Revit Create -> Regenerate/measure -> Delete loop
    /// used by the planned paragraph layout engine. All temporary elements are
    /// rolled back before the command returns.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class LayoutBenchmarkCommand : IExternalCommand
    {
        private const string SampleParagraph =
            "Phase 1 layout benchmark paragraph. It exercises native TextNote wrapping and height measurement without using Microsoft Word.";
        private static readonly int[] ParagraphCounts = { 50, 250, 500 };

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            Document document = commandData.Application.ActiveUIDocument.Document;
            if (!WorksharingSafetyGate.TryAllowMutation(document, "Run Layout Benchmark", ref message))
            {
                return Result.Cancelled;
            }

            IList<LayoutBenchmarkResult> results = new List<LayoutBenchmarkResult>();
            TransactionGroup group = new TransactionGroup(document, "RWP Phase 1: Layout benchmark");
            bool groupStarted = false;

            try
            {
                group.Start();
                groupStarted = true;
                foreach (int paragraphCount in ParagraphCounts)
                {
                    results.Add(Profile(document, paragraphCount));
                }

                group.RollBack();
                groupStarted = false;
            }
            catch (Exception exception)
            {
                if (groupStarted)
                {
                    group.RollBack();
                }

                message = "The RWP layout benchmark failed. " + exception.Message;
                return Result.Failed;
            }

            string csv = BuildCsv(commandData.Application.Application.VersionBuild, results);
            string artifactPath = Phase1ArtifactWriter.Write("RWP_Phase1_LayoutBenchmark.last.csv", csv);
            TaskDialog.Show("RWP Phase 1", BuildSummary(results) + Environment.NewLine + "Evidence: " + artifactPath);
            return Result.Succeeded;
        }

        private static LayoutBenchmarkResult Profile(Document document, int paragraphCount)
        {
            using (Transaction transaction = new Transaction(document, "RWP benchmark " + paragraphCount + " paragraphs"))
            {
                transaction.Start();
                ViewDrafting view = ViewDrafting.Create(document, FindDraftingViewType(document).Id);
                view.Name = "RWP Benchmark " + paragraphCount + " " + DateTime.Now.ToString("yyyyMMdd-HHmmssfff");
                view.Scale = 1;
                if (view.Scale != 1)
                {
                    throw new InvalidOperationException("The temporary benchmark Drafting View did not retain scale 1:1.");
                }

                ElementId textTypeId = document.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType);
                double width = Math.Max(
                    TextNote.GetMinimumAllowedWidth(document, textTypeId),
                    Math.Min(TextNote.GetMaximumAllowedWidth(document, textTypeId), 1.0));

                for (int warmup = 0; warmup < 10; warmup++)
                {
                    CreateMeasureDelete(document, view.Id, textTypeId, width, warmup);
                }

                Stopwatch stopwatch = Stopwatch.StartNew();
                double measuredHeightTotal = 0.0;
                for (int index = 0; index < paragraphCount; index++)
                {
                    measuredHeightTotal += CreateMeasureDelete(document, view.Id, textTypeId, width, index);
                }

                stopwatch.Stop();
                transaction.Commit();
                return new LayoutBenchmarkResult
                {
                    ParagraphCount = paragraphCount,
                    ElapsedMilliseconds = stopwatch.ElapsedMilliseconds,
                    MillisecondsPerParagraph = stopwatch.Elapsed.TotalMilliseconds / paragraphCount,
                    TargetMilliseconds = GetTargetMilliseconds(paragraphCount),
                    MeasuredHeightTotal = measuredHeightTotal
                };
            }
        }

        private static double CreateMeasureDelete(
            Document document,
            ElementId viewId,
            ElementId textTypeId,
            double width,
            int ordinal)
        {
            TextNote note;
            using (TextNoteOptions options = new TextNoteOptions(textTypeId))
            {
                options.HorizontalAlignment = HorizontalTextAlignment.Left;
                options.VerticalAlignment = VerticalTextAlignment.Top;
                note = TextNote.Create(
                    document,
                    viewId,
                    new XYZ(0.0, -ordinal * 0.00001, 0.0),
                    width,
                    SampleParagraph,
                    options);
            }

            document.Regenerate();
            double height = note.Height;
            document.Delete(note.Id);
            return height;
        }

        private static ViewFamilyType FindDraftingViewType(Document document)
        {
            foreach (Element element in new FilteredElementCollector(document).OfClass(typeof(ViewFamilyType)))
            {
                ViewFamilyType type = element as ViewFamilyType;
                if (type != null && type.ViewFamily == ViewFamily.Drafting)
                {
                    return type;
                }
            }

            throw new InvalidOperationException("This project has no Drafting View type for the layout benchmark.");
        }

        private static long GetTargetMilliseconds(int paragraphCount)
        {
            switch (paragraphCount)
            {
                case 50:
                    return 750;
                case 250:
                    return 3000;
                case 500:
                    return 6000;
                default:
                    return 0;
            }
        }

        private static string BuildCsv(string revitBuild, IEnumerable<LayoutBenchmarkResult> results)
        {
            StringBuilder csv = new StringBuilder();
            csv.AppendLine("revit_build,paragraph_count,total_milliseconds,milliseconds_per_paragraph,target_milliseconds,within_target,measured_height_total_feet");
            foreach (LayoutBenchmarkResult result in results)
            {
                csv.AppendFormat(
                    CultureInfo.InvariantCulture,
                    "{0},{1},{2},{3:F3},{4},{5},{6:F6}{7}",
                    revitBuild,
                    result.ParagraphCount,
                    result.ElapsedMilliseconds,
                    result.MillisecondsPerParagraph,
                    result.TargetMilliseconds,
                    result.ElapsedMilliseconds <= result.TargetMilliseconds ? "true" : "false",
                    result.MeasuredHeightTotal,
                    Environment.NewLine);
            }

            return csv.ToString();
        }

        private static string BuildSummary(IEnumerable<LayoutBenchmarkResult> results)
        {
            StringBuilder summary = new StringBuilder("RWP Phase 1 layout profile\n");
            foreach (LayoutBenchmarkResult result in results)
            {
                summary.AppendFormat(
                    CultureInfo.InvariantCulture,
                    "{0} paragraphs: {1} ms total; {2:F3} ms/paragraph; target {3} ms; {4}\n",
                    result.ParagraphCount,
                    result.ElapsedMilliseconds,
                    result.MillisecondsPerParagraph,
                    result.TargetMilliseconds,
                    result.ElapsedMilliseconds <= result.TargetMilliseconds ? "PASS" : "REVIEW");
            }

            return summary.ToString();
        }

        private sealed class LayoutBenchmarkResult
        {
            public int ParagraphCount { get; set; }
            public long ElapsedMilliseconds { get; set; }
            public double MillisecondsPerParagraph { get; set; }
            public long TargetMilliseconds { get; set; }
            public double MeasuredHeightTotal { get; set; }
        }
    }
}
