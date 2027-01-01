using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitWordImporter.Core;
using RevitWordImporter.Docx;

namespace RevitWordImporter.Revit
{
    [Transaction(TransactionMode.Manual)]
    public sealed class RenderLinkedDocxCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uiDocument = commandData.Application.ActiveUIDocument;
            Document document = uiDocument == null ? null : uiDocument.Document;
            if (document == null)
            {
                message = "Open a sheet in a project, then use Rebuild Word Text.";
                return Result.Failed;
            }

            if (document != null && !WorksharingSafetyGate.TryAllowMutation(document, "Render Linked DOCX", ref message, Mutation.Rebuild))
            {
                return Result.Cancelled;
            }

            ViewSheet sheet = document == null ? null : document.ActiveView as ViewSheet;
            if (sheet == null)
            {
                message = String.Empty;
                ProductDialog.Show("Word Importer - Rebuild Word Text", "Open a sheet first.", "Open the sheet that has the linked Word file, then use Rebuild Word Text.", String.Empty);
                return Result.Failed;
            }

            ImportLinkRecord link;
            string selectionFailure;
            LinkSelectionOutcome selectionOutcome = LinkSelectionService.SelectForSheet(
                document,
                sheet.Id,
                "Rebuild",
                "rendering a linked DOCX",
                out link,
                out selectionFailure);
            if (selectionOutcome != LinkSelectionOutcome.Selected)
            {
                message = String.Empty;
                if (selectionOutcome != LinkSelectionOutcome.Cancelled)
                {
                    ProductDialog.Show("Word Importer - Rebuild Word Text", "This sheet has no linked Word files.", "Use Link Word File first.", selectionFailure);
                }
                return selectionOutcome == LinkSelectionOutcome.Cancelled
                    ? Result.Cancelled
                    : Result.Failed;
            }

            return Rebuild(document, sheet, link, ref message);
        }

        internal static Result Rebuild(Document document, ViewSheet sheet, ImportLinkRecord link, ref string message)
        {
            DocxSourceSnapshot snapshot;
            IList<ManagedFrameRecord> frames;
            RwpStylePreset style;
            NativeLayoutRenderer renderer = new NativeLayoutRenderer();
            bool loadingStyle = false;
            try
            {
                loadingStyle = link.StyleResolutionError != null;
                link.RequireResolved();
                try
                {
                    snapshot = new DocxImportService().ReadSnapshot(link.SourcePath);
                }
                catch (Exception exception)
                {
                    message = String.Empty;
                    SourceAccessState access = LinkRenderCore.ClassifyAccess(exception);
                    ProductDialog.Show("Word Importer - Rebuild Word Text", "The text of \"" + System.IO.Path.GetFileName(link.SourcePath) + "\" was not rebuilt.",
                        LinkStateText.SourceProblem(access, exception is InvalidDataException, link.SourcePath) + LinkStateText.TextUnchanged, LinkStateText.ExceptionText(exception));
                    return Result.Failed;
                }

                frames = ManagedFrameRepository.GetManagedFramesForLink(document, sheet.Id, link.LinkGuid);
                ManagedFrameRepository.RequireIdentifiableFrameText(document, link.SheetId, frames);
                loadingStyle = true;
                style = RwpStyleRepository.GetOrDefault(document, link);
                loadingStyle = false;
                renderer.Validate(document, link, frames, snapshot.ReadResult, style);
            }
            catch (Exception exception)
            {
                message = String.Empty;
                FrameProblemException problem = exception as FrameProblemException;
                if (loadingStyle && problem == null)
                {
                    ProductDialog.Show("Word Importer - Rebuild Word Text", "The text of \"" + System.IO.Path.GetFileName(link.SourcePath) + "\" was not rebuilt.", "Word Importer couldn't load the text style of this file. The text on the sheet was not changed. Open Text Style to check the style, then try again.", LinkStateText.ExceptionText(exception));
                    return Result.Failed;
                }
                string nextStep;
                string heading = LinkStateText.RebuildFailureText(System.IO.Path.GetFileName(link.SourcePath), true, false, problem, out nextStep);
                ProductDialog.Show("Word Importer - Rebuild Word Text", heading, nextStep,
                    LinkStateText.ExceptionText(exception));
                return Result.Failed;
            }

            NativeLayoutResult layout;
            string targetSheet = sheet.SheetNumber + " - " + sheet.Name;
            bool rollbackConfirmedAfterFailure = false;
            ChainedRenderFailurePreprocessor failures = null;
            try
            {
                Transaction transaction = new Transaction(document, "Word Importer: Rebuild text");
                bool started = false;
                bool fatal = false;
                try
                {
                    TransactionCommit.Start(transaction);
                    started = true;
                    if (document.IsWorkshared) failures = TransactionCommit.Configure(transaction, false);
                    ManagedFrameRepository.MergeProjectIndex(document);
                    layout = LinkRenderCore.RenderAndRecordInOpenTransaction(
                        document, link, frames, snapshot, style, renderer, null);
                    LinkRenderCore.RequireUnchanged(link, snapshot);
                    TransactionCommit.Require(transaction);
                }
                catch (Autodesk.Revit.Exceptions.RegenerationFailedException)
                {
                    fatal = true;
                    TransactionCommit.AbandonAfterFatalRegeneration(transaction, started);
                    throw;
                }
                catch (TransactionNotCommittedException)
                {
                    throw;
                }
                catch (Exception)
                {
                    rollbackConfirmedAfterFailure = TransactionCommit.RollBackIfStillStarted(transaction);
                    throw;
                }
                finally
                {
                    TransactionCommit.DisposeOwned(transaction, fatal);
                }
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException exception)
            {
                Exception diagnostic = TransactionCommit.WithFailures(exception, failures, document, false);
                return ReportRenderFailure(
                    diagnostic,
                    TransactionCommit.DescribeNotConfirmedAfterFailure(exception),
                    link,
                    targetSheet,
                    renderer,
                    false,
                    ref message);
            }
            catch (TransactionNotCommittedException exception)
            {
                exception = (TransactionNotCommittedException)TransactionCommit.WithFailures(
                    exception, failures, document, exception.ChangesDiscarded);
                // Only a rollback Revit itself reported lets the message say the
                // existing text is intact.  Otherwise the outcome is not
                // confirmed, and the sentence from TransactionCommit stands alone.
                return ReportRenderFailure(
                    exception,
                    exception.ChangesDiscarded ? RolledBackPrefix + exception.Message : TransactionCommit.DescribeNotConfirmedAfterFailure(exception),
                    link,
                    targetSheet,
                    renderer,
                    false,
                    ref message);
            }
            catch (Exception exception)
            {
                exception = TransactionCommit.WithFailures(exception, failures, document, rollbackConfirmedAfterFailure);
                return ReportRenderFailure(exception,
                    rollbackConfirmedAfterFailure ? exception.Message : TransactionCommit.DescribeNotConfirmedAfterFailure(exception),
                    link, targetSheet, renderer, rollbackConfirmedAfterFailure, ref message);
            }

            string report = String.Empty;
            string anchorCsv = String.Empty;
            string reportFailure = String.Empty;
            try
            {
                report = layout.BuildReport() +
                    "Link ID: " + link.LinkGuid.ToString("D") + "\n" +
                    "Target sheet: " + sheet.SheetNumber + " - " + sheet.Name + "\n" +
                    "Source SHA-256: " + snapshot.SourceHash + "\n" +
                    (document.IsWorkshared ? String.Empty :
                        "Automatic drag-triggered reflow is enabled in Phase 4; a manual render remains available on demand.\n");
                anchorCsv = layout.BuildAnchorCsv();
            }
            catch (Exception exception)
            {
                reportFailure = exception.ToString();
            }
            // The render is committed.  A failed evidence write is shown with the
            // report and does not turn the committed change into a failed command.
            ArtifactWriteResult artifact = String.IsNullOrEmpty(reportFailure)
                ? Phase1ArtifactWriter.TryWrite("RWP_Phase3_Render.last.txt", report)
                : new ArtifactWriteResult(false, "RWP_Phase3_Render.last.txt", reportFailure);
            ArtifactWriteResult anchors = String.IsNullOrEmpty(reportFailure)
                ? Phase1ArtifactWriter.TryWrite("RWP_Phase3_LayoutAnchors.last.csv", anchorCsv)
                : new ArtifactWriteResult(false, "RWP_Phase3_LayoutAnchors.last.csv", reportFailure);
            string warning = artifact.AfterCommitUserSentence;
            if (!String.IsNullOrEmpty(anchors.AfterCommitUserSentence))
            {
                warning = String.IsNullOrEmpty(warning) ? anchors.AfterCommitUserSentence : warning + Environment.NewLine + anchors.AfterCommitUserSentence;
            }
            ProductDialog.Show("Word Importer - Rebuild Word Text", "Rebuilt the text of \"" + System.IO.Path.GetFileName(link.SourcePath) + "\".",
                LinkStateText.Overflow(layout.OverflowParagraphCount) + (String.IsNullOrEmpty(warning) ? String.Empty : Environment.NewLine + warning),
                LinkStateText.PlacedSummary(layout.PlacedParagraphCount, layout.SourceParagraphCount, layout.FrameCount) + Environment.NewLine +
                "Style: " + style.PresetName + (artifact.Written ? String.Empty : Environment.NewLine + artifact.UserDetails) +
                (anchors.Written ? String.Empty : Environment.NewLine + anchors.UserDetails));
            return Result.Succeeded;
        }

        private const string RolledBackPrefix =
            "RWP rendering failed and was rolled back. The existing rendered text was left unchanged. ";

        // Writes a diagnostic file only; nothing here touches the document, so
        // it is safe even when Revit has not confirmed the commit.
        private static Result ReportRenderFailure(
            Exception exception,
            string messageText,
            ImportLinkRecord link,
            string targetSheet,
            NativeLayoutRenderer renderer,
            bool rollbackConfirmedAfterFailure,
            ref string message)
        {
            string diagnosticPath = TryWriteFailureDiagnostic(exception, link, targetSheet, renderer.DiagnosticTrace);
            message = String.Empty;
            bool rolledBack = exception is TransactionNotCommittedException
                ? ((TransactionNotCommittedException)exception).ChangesDiscarded
                : rollbackConfirmedAfterFailure;
            string nextStep;
            string result = LinkStateText.RebuildFailureText(link.SourcePath, false, rolledBack, exception, out nextStep);
            string shownMessage = LinkStateText.ExceptionText(messageText, exception);
            string details = shownMessage + (String.IsNullOrEmpty(diagnosticPath) ? String.Empty : Environment.NewLine + "Diagnostic: " + diagnosticPath);
            ProductDialog.Show("Word Importer - Rebuild Word Text", result, nextStep, details);
            return Result.Failed;
        }

        private static string TryWriteFailureDiagnostic(Exception exception, ImportLinkRecord link, string targetSheet, string trace)
        {
            try
            {
                return Phase1ArtifactWriter.Write(
                    "RWP_Phase3_Render.last-error.txt",
                    "RWP Phase 3 render failure\n" +
                    "Link ID: " + link.LinkGuid.ToString("D") + "\n" +
                    "Target sheet: " + targetSheet + "\n\n" +
                    "Renderer trace:\n" + trace + "\n" +
                    exception);
            }
            catch
            {
                return String.Empty;
            }
        }
    }
}
