using System;
using System.IO;
using System.Windows.Forms;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitWordImporter.Core;
using RevitWordImporter.Docx;

namespace RevitWordImporter.Revit
{
    /// <summary>
    /// Creates or updates exactly one durable DOCX source link for the active
    /// sheet. Import parses and previews the source, but intentionally creates
    /// no permanent Revit annotation geometry.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class ImportDocxCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uiDocument = commandData.Application.ActiveUIDocument;
            if (uiDocument == null)
            {
                message = "Open a sheet in a project, then use Link Word File.";
                return Result.Failed;
            }

            Document document = uiDocument.Document;
            if (!WorksharingSafetyGate.TryAllowMutation(document, "Import DOCX", ref message, Mutation.Link))
            {
                return Result.Cancelled;
            }

            ViewSheet sheet = uiDocument.ActiveView as ViewSheet;
            if (sheet == null)
            {
                ProductDialog.Show("Word Importer - Link Word File", "Open a sheet first.", "A Word file is linked to one sheet. Open that sheet, then use Link Word File.", String.Empty);
                return Result.Failed;
            }

            string sourcePath;
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = "Word Importer - Choose a Word File";
                dialog.Filter = "Word documents (*.docx)|*.docx";
                dialog.Multiselect = false;
                dialog.CheckFileExists = true;
                dialog.CheckPathExists = true;
                if (dialog.ShowDialog() != DialogResult.OK)
                {
                    message = String.Empty;
                    return Result.Cancelled;
                }

                sourcePath = dialog.FileName;
            }

            return Link(document, sheet, sourcePath, ref message);
        }

        private const string PreviewFile = "RWP_Phase2_ImportPreview.last.txt";

        internal static Result Link(Document document, ViewSheet sheet, string sourcePath, ref string message)
        {
            DocxSourceSnapshot snapshot;
            try
            {
                snapshot = new DocxImportService().ReadSnapshot(sourcePath);
            }
            catch (Exception exception)
            {
                if (document.IsWorkshared) Phase1ArtifactWriter.TryWrite(PreviewFile, exception.ToString());
                string fileName = Path.GetFileName(sourcePath);
                message = String.Empty;
                SourceAccessState sourceAccess = LinkRenderCore.ClassifyAccess(exception);
                bool invalidWordDocument = exception is System.IO.InvalidDataException;
                ProductDialog.Show("Word Importer - Link Word File", "Word Importer couldn't read \"" + fileName + "\".",
                    LinkStateText.SourceProblem(sourceAccess, invalidWordDocument, sourcePath) + " Nothing was linked.", LinkStateText.ExceptionText(exception));
                return Result.Failed;
            }

            bool shared = document.IsWorkshared;
            bool discarded = false;
            ElementId sheetTarget = null;
            ChainedRenderFailurePreprocessor failures = null;
            bool updated;
            ImportLinkRecord link = null;
            bool prepared = false;
            try
            {
                ImportLinkRecord existing = ManagedFrameRepository.FindImportLink(document, snapshot.SourcePath, sheet.Id);
                updated = existing != null;
                link = existing ?? new ImportLinkRecord();
                link.RequireResolved();
                var frames = updated && ManagedFrameRepository.UsesLinkIndex(document, link)
                    ? ManagedFrameRepository.GetManagedFramesForLink(document, sheet.Id, link.LinkGuid)
                    : new ManagedFrameRecord[0];
                ElementId typeId = link.EffectiveTextTypeId ?? ElementId.InvalidElementId;
                ManagedFrameRepository.ValidateIndexWrite(document, link, !updated);
                link.SourcePath = snapshot.SourcePath;
                link.SourceHash = snapshot.SourceHash;
                link.SheetId = sheet.Id;
                link.ParserVersion = DocxImportService.ParserVersion;
                link.LastRefreshUtcTicks = DateTime.UtcNow.Ticks;
                prepared = !shared;
                if (shared && !updated) sheetTarget = link.SheetId;
                using (Transaction transaction = new Transaction(document, updated ? "Word Importer: Update link" : "Word Importer: Link Word file"))
                {
                    TransactionCommit.Start(transaction);
                    prepared = true;
                    try
                    {
                        if (shared) failures = TransactionCommit.Configure(transaction, false);
                        ManagedFrameRepository.MergeProjectIndex(document);
                        ManagedFrameRepository.UpsertImportLink(document, link);
                        if (!updated && document.IsWorkshared)
                        {
                            ManagedFrameRepository.StampSheetLink(document, sheet, link.LinkGuid);
                        }
                        ManagedFrameRepository.SaveLinkIndexIfChanged(document, link, frames, typeId);
                        LinkRenderStateRepository.EnsureForImport(document, link.LinkGuid, !updated);
                        try
                        {
                            LinkRenderCore.RequireUnchanged(link, snapshot);
                        }
                        catch (Exception exception)
                        {
                            bool rolledBack = TransactionCommit.RollBackIfStillStarted(transaction);
                            exception = TransactionCommit.WithFailures(exception, failures, document, rolledBack, sheetTarget);
                            string nextStep;
                            string heading = LinkStateText.LinkFailureText(snapshot.SourcePath, rolledBack, exception, out nextStep);
                            if (shared) Phase1ArtifactWriter.TryWrite(PreviewFile, heading + Environment.NewLine + exception);
                            message = String.Empty;
                            ProductDialog.Show("Word Importer - Link Word File", heading, nextStep, LinkStateText.ExceptionText(exception));
                            return Result.Failed;
                        }
                        TransactionCommit.Require(transaction);
                    }
                    catch (Autodesk.Revit.Exceptions.RegenerationFailedException)
                    {
                        if (shared) TransactionCommit.AbandonAfterFatalRegeneration(transaction, true);
                        throw;
                    }
                    catch (TransactionNotCommittedException)
                    {
                        throw;
                    }
                    catch (Exception)
                    {
                        if (shared) discarded = TransactionCommit.RollBackIfStillStarted(transaction);
                        throw;
                    }
                }
            }
            catch (TransactionNotCommittedException exception)
            {
                exception = (TransactionNotCommittedException)TransactionCommit.WithFailures(
                    exception, failures, document, exception.ChangesDiscarded, sheetTarget);
                message = String.Empty;
                string nextStep;
                string heading = LinkStateText.LinkFailureText(sourcePath, exception.ChangesDiscarded, exception, out nextStep);
                if (shared) Phase1ArtifactWriter.TryWrite(PreviewFile, heading + Environment.NewLine + exception);
                ProductDialog.Show("Word Importer - Link Word File", heading, nextStep, LinkStateText.ExceptionText(exception));
                return Result.Failed;
            }
            catch (Exception exception)
            {
                message = String.Empty;
                FrameProblemException problem = exception as FrameProblemException;
                string nextStep;
                bool undone = !prepared || discarded;
                exception = TransactionCommit.WithFailures(exception, failures, document, discarded, sheetTarget);
                string heading = LinkStateText.LinkFailureText(sourcePath, undone, prepared ? exception : null, out nextStep);
                if (shared) Phase1ArtifactWriter.TryWrite(PreviewFile, heading + Environment.NewLine + exception);
                ProductDialog.Show("Word Importer - Link Word File", heading,
                    prepared ? nextStep :
                        problem != null ? problem.UserSentence :
                        link != null && link.StyleResolutionError != null ? LinkStateText.StyleReadFailure(Path.GetFileName(sourcePath)) : String.Empty,
                    LinkStateText.ExceptionText(exception));
                return Result.Failed;
            }

            string report = snapshot.BuildReport() +
                "Link: " + (updated ? "updated" : "created") + "\n" +
                "Link ID: " + link.LinkGuid.ToString("D") + "\n" +
                "Target sheet: " + sheet.SheetNumber + " - " + sheet.Name + "\n" +
                "Rendering is scheduled for Phase 3; no TextNotes were created by this command.\n";
            // The link is committed.  A failed evidence write is shown with the
            // report and does not turn the committed change into a failed command.
            ArtifactWriteResult artifact = Phase1ArtifactWriter.TryWrite(PreviewFile, report);
            string file = Path.GetFileName(snapshot.SourcePath);
            string result = updated
                ? "Updated the link to \"" + file + "\" on sheet " + sheet.SheetNumber + " - " + sheet.Name + "."
                : "Linked \"" + file + "\" to sheet " + sheet.SheetNumber + " - " + sheet.Name + ".";
            string warnings = snapshot.Preview.UserWarnings;
            string evidenceWarning = artifact.AfterCommitUserSentence;
            if (!String.IsNullOrEmpty(evidenceWarning))
            {
                warnings = String.IsNullOrEmpty(warnings) ? evidenceWarning : warnings + Environment.NewLine + evidenceWarning;
            }

            ProductDialog.Show("Word Importer - Link Word File", result,
                (updated ? "Frames that already show this file are updated by Update Changed on Sheet." : "Next, use Place Text Frame to put its text on the sheet.") +
                (String.IsNullOrEmpty(warnings) ? String.Empty : Environment.NewLine + warnings),
                snapshot.Preview.UserDetails + Environment.NewLine + "Folder: " + Path.GetDirectoryName(snapshot.SourcePath) +
                (artifact.Written ? String.Empty : Environment.NewLine + artifact.UserDetails));
            return Result.Succeeded;
        }
    }
}
