using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitWordImporter.Docx;

namespace RevitWordImporter.Revit
{
    internal sealed class FrameReflowUpdater : IUpdater
    {
        private static readonly Guid UpdaterGuid = new Guid("EF1C560B-F2E1-4DC3-BA3D-ADFA0B75B42D");
        // Revit requires fixed ids so failure definitions keep stable identities across sessions.
        private static readonly FailureDefinitionId RestoredFailureId = new FailureDefinitionId(
            new Guid("50b64935-18bc-4207-8f0b-0645a4310348"));
        private static readonly FailureDefinitionId IncompleteRestoreFailureId = new FailureDefinitionId(
            new Guid("ac36aa78-fe9a-4944-99a6-9caf3b9d7a90"));
        private static readonly FailureDefinitionId UpdateReminderId = new FailureDefinitionId(
            new Guid("7f1e9cd0-6751-44e3-b7c8-901d5c9f7ab3"));
        private const string UpdateReminderText = "In a workshared model, text doesn't follow the frame. When you finish changing the frame, use Update Word Text.";
        private const string RestoredFailureText = "Word Importer couldn't update the text to match the frame. The frame is back to its previous size.";
        private const string IncompleteRestoreFailureText = "Word Importer couldn't update the text to match the frame. Some frames may not be back to their previous size. Check the frames and their text on the sheet before you continue.";
        private static readonly ISet<string> ActiveLinkedReflows = new HashSet<string>(StringComparer.Ordinal);
        private readonly UpdaterId _updaterId;
        private readonly OperationEvidenceSession _operationEvidenceSession;

        public FrameReflowUpdater(AddInId addInId)
            : this(addInId, null)
        {
        }

        internal FrameReflowUpdater(
            AddInId addInId,
            OperationEvidenceSession operationEvidenceSession)
        {
            _updaterId = new UpdaterId(addInId, UpdaterGuid);
            _operationEvidenceSession = operationEvidenceSession;
            Autodesk.Revit.DB.FailureDefinitionRegistry registry =
                Autodesk.Revit.ApplicationServices.Application.GetFailureDefinitionRegistry();
            FailureDefinitionId[] failureIds = { RestoredFailureId, IncompleteRestoreFailureId, UpdateReminderId };
            string[] failureTexts = { RestoredFailureText, IncompleteRestoreFailureText, UpdateReminderText };
            for (int index = 0; index < failureIds.Length; index++)
            {
                if (registry.FindFailureDefinition(failureIds[index]) != null)
                {
                    continue;
                }

                try
                {
                    FailureDefinition.CreateFailureDefinition(
                        failureIds[index],
                        FailureSeverity.Warning,
                        failureTexts[index]);
                }
                catch (Autodesk.Revit.Exceptions.InvalidOperationException)
                {
                    // Revit has finished startup, so this definition cannot be registered now.
                }
            }
        }

        public void Execute(UpdaterData data)
        {
            Document document = data.GetDocument();
            string reason;
            bool shared;
            if (WorksharingSafetyGate.IsMutationBlocked(document, Mutation.Automatic, out reason, out shared))
            {
                if (shared) RemindToUpdate(document, data);
                return;
            }

            ISet<Guid> linkedImportIds = new HashSet<Guid>();
            foreach (ElementId changedId in data.GetModifiedElementIds())
            {
                FamilyInstance frame = document.GetElement(changedId) as FamilyInstance;
                if (frame == null)
                {
                    continue;
                }

                Guid linkedImport;
                if (HasLink(document, frame, out linkedImport))
                {
                    if (ManagedFrameRepository.IsRegistered(document, frame.Id)) linkedImportIds.Add(linkedImport);
                    continue;
                }

                if (!IsManagedFrame(frame))
                {
                    continue;
                }

                ReflowAssociatedTextNote(document, frame);
            }

            // A link-level set collapses multiple changed frames of one link
            // into one reflow within this Execute call.  Revit may invoke the
            // updater again in the same transaction, for example after a
            // failed reflow restores frame geometry.  ActiveLinkedReflows only
            // blocks re-entry while a call for that link is running.
            foreach (Guid linkedImport in linkedImportIds)
            {
                // An ordinary failure whose cleanup was confirmed lets the
                // next link run.  A RegenerationFailedException is
                // deliberately not caught here: it must end the loop and reach
                // Revit, because a later link would read the corrupted
                // document.
                string ignoredFailure;
                bool restoreComplete;
                bool restoreAttempted;
                IList<ElementId> failingFrameIds;
                IList<ElementId> additionalFrameIds;
                LinkReflowOutcome outcome = TryReflowLinkedImportCore(
                    document,
                    linkedImport,
                    _operationEvidenceSession,
                    out ignoredFailure,
                    out restoreComplete,
                    out restoreAttempted,
                    out failingFrameIds,
                    out additionalFrameIds);
                // Only a recovery attempt has a frame-size outcome to report.
                if (outcome == LinkReflowOutcome.Failed && restoreAttempted)
                {
                    TryPostWarning(document, restoreComplete ? RestoredFailureId : IncompleteRestoreFailureId,
                        failingFrameIds, additionalFrameIds);
                }
                if (outcome == LinkReflowOutcome.FailedStopRemaining)
                {
                    // An owned SubTransaction may still be open, or its
                    // changes may still be in the model.  A later link would
                    // nest its own edits into that unresolved scope, so the
                    // rest is left to the enclosing transaction.
                    break;
                }
            }
        }

        private static bool HasLink(Document document, FamilyInstance frame, out Guid linkGuid)
        {
            ManagedFrameRecord managedRecord;
            return FrameLinkMetadata.TryGetLinkGuid(frame, out linkGuid) &&
                ManagedFrameRepository.TryGetManagedFrame(document, frame.Id, out managedRecord);
        }

        private static bool TryPostWarning(
            Document document,
            FailureDefinitionId failureId,
            IList<ElementId> failingFrameIds,
            IList<ElementId> additionalFrameIds)
        {
            Autodesk.Revit.DB.FailureDefinitionRegistry registry =
                Autodesk.Revit.ApplicationServices.Application.GetFailureDefinitionRegistry();
            if (registry.FindFailureDefinition(failureId) == null) return false;
            FailureMessage failureMessage = new FailureMessage(failureId);
            failureMessage.SetFailingElements(failingFrameIds);
            if (additionalFrameIds.Count > 0)
            {
                failureMessage.SetAdditionalElements(additionalFrameIds);
            }
            document.PostFailure(failureMessage);
            return true;
        }

        // In a workshared model only the user redraws text, so the first frame change says so.
        // This writes nothing to the model.
        private void RemindToUpdate(Document document, UpdaterData data)
        {
            if (_operationEvidenceSession == null || TransactionCommit.InProgress) return;
            try
            {
                if (!_operationEvidenceSession.IsUpdateReminderDue(document) ||
                    WorksharingSafetyGate.IsMutationBlocked(document, Mutation.Update)) return;
                foreach (ElementId changedId in data.GetModifiedElementIds())
                {
                    FamilyInstance frame = document.GetElement(changedId) as FamilyInstance;
                    Guid linkGuid;
                    if (frame == null || !HasLink(document, frame, out linkGuid) ||
                        !ManagedFrameRepository.IsRegistered(document, frame.Id)) continue;
                    if (!TryPostWarning(document, UpdateReminderId, new[] { frame.Id }, new ElementId[0]))
                        throw new InvalidOperationException("The update reminder is not registered.");
                    _operationEvidenceSession.UpdateReminderPosted(document, frame.Id);
                    return;
                }
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
            catch (Exception exception)
            {
                // The user's frame change must go through without the reminder.
                TryWriteAutoReflowEvidence(document, "Word Importer could not show the update reminder.\n" + exception, true);
            }
        }

        public string GetAdditionalInformation()
        {
            return "Updates the text in a Word Importer frame after the frame is resized.";
        }

        public ChangePriority GetChangePriority()
        {
            return ChangePriority.Annotations;
        }

        public UpdaterId GetUpdaterId()
        {
            return _updaterId;
        }

        public string GetUpdaterName()
        {
            return "Word Importer frame text updater";
        }

        // What one link's reflow leaves behind for the loop in Execute.  It is
        // a typed result, not a message or an exception, because only that loop
        // may decide to skip the remaining links.
        private enum LinkReflowOutcome
        {
            Succeeded,

            // Every SubTransaction the link owned ended in a confirmed state,
            // so the next link may run.
            Failed,

            // A SubTransaction the link owned could not be confirmed as ended,
            // so no further link may touch the document.
            FailedStopRemaining
        }

        /// <summary>
        /// Group reflow for one linked import.  Dynamic Model Update owns the
        /// enclosing Revit transaction, so this method never opens a
        /// Transaction.  A SubTransaction keeps a failed layout from rolling
        /// back the user's completed frame resize.
        /// </summary>
        /// <remarks>
        /// A RegenerationFailedException is not a layout failure: the Revit
        /// API treats the document as corrupted afterwards and forbids reading
        /// it.  The exception therefore leaves this method only through the
        /// typed catches below, after the owned SubTransaction was abandoned,
        /// and is never turned into a return value, a geometry restore, or
        /// evidence.
        /// </remarks>
        private static LinkReflowOutcome TryReflowLinkedImportCore(
            Document document,
            Guid linkGuid,
            OperationEvidenceSession operationEvidenceSession,
            out string failure,
            out bool restoreComplete,
            out bool restoreAttempted,
            out IList<ElementId> failingFrameIds,
            out IList<ElementId> additionalFrameIds)
        {
            failure = String.Empty;
            restoreComplete = false;
            restoreAttempted = false;
            failingFrameIds = new List<ElementId>();
            additionalFrameIds = new List<ElementId>();
            if (document == null || linkGuid == Guid.Empty || WorksharingSafetyGate.IsMutationBlocked(document, Mutation.Automatic))
            {
                return LinkReflowOutcome.Failed;
            }

            string reflowKey = document.GetHashCode().ToString() + ":" + linkGuid.ToString("D");
            lock (ActiveLinkedReflows)
            {
                if (!ActiveLinkedReflows.Add(reflowKey))
                {
                    return LinkReflowOutcome.Succeeded;
                }
            }

            IList<ManagedFrameRecord> frames = new List<ManagedFrameRecord>();
            OperationEvidenceAttempt evidenceAttempt = TryBeginEvidenceAttempt(
                operationEvidenceSession,
                document,
                linkGuid);
            // Stays true for a failure before the render SubTransaction exists,
            // where there is nothing to discard.  It turns false only when the
            // cleanup below cannot confirm that the generated layout is gone.
            bool layoutDiscardConfirmed = true;
            bool missingLinkRecord = false;
            bool unresolved = false;
            try
            {
                ImportLinkRecord link = ManagedFrameRepository.GetImportLinks(document)
                    .FirstOrDefault(item => item.LinkGuid == linkGuid);
                if (link == null)
                {
                    missingLinkRecord = true;
                    throw new InvalidOperationException("The linked RWP DOCX record no longer exists.");
                }

                unresolved = link.LinkResolutionError != null || link.StyleResolutionError != null;
                link.RequireResolved();
                frames = ManagedFrameRepository.GetManagedFramesForLink(document, link.SheetId, link.LinkGuid);
                DocxSourceSnapshot snapshot = new DocxImportService().ReadSnapshot(link.SourcePath);
                RwpStylePreset style = RwpStyleRepository.GetOrDefault(document, link);
                NativeLayoutRenderer renderer = new NativeLayoutRenderer();
                renderer.Validate(document, link, frames, snapshot.ReadResult, style);

                NativeLayoutResult layout;
                SubTransaction subTransaction = new SubTransaction(document);
                bool started = false;
                try
                {
                    subTransaction.Start();
                    started = true;
                    ManagedFrameRepository.MergeProjectIndex(document);
                    layout = LinkRenderCore.RenderAndRecordInOpenTransaction(
                        document, link, frames, snapshot, style, renderer, null);
                    string receiptFailure;
                    TryWriteEvidenceReceipt(
                        operationEvidenceSession,
                        document,
                        evidenceAttempt,
                        out receiptFailure);
                    TransactionCommit.Require(subTransaction);

                    if (operationEvidenceSession != null && evidenceAttempt != null)
                    {
                        TryMarkEvidenceSucceeded(
                            operationEvidenceSession,
                            evidenceAttempt,
                            BuildSuccessReport(document, link, layout, receiptFailure));
                    }
                }
                catch (Autodesk.Revit.Exceptions.RegenerationFailedException)
                {
                    // Placed before the generic catch so this fatal never
                    // reaches the ordinary rollback below.
                    TransactionCommit.AbandonAfterFatalRegeneration(subTransaction, started);
                    throw;
                }
                catch
                {
                    // An ordinary failure's RollBack may itself raise a fatal
                    // regeneration failure; the helper lets that one through
                    // and it reaches the typed catch of the outer try.  A
                    // Commit that did not return Committed has already ended
                    // the SubTransaction, so only a Started one is rolled back.
                    // The outcome is kept because the layout may still be in
                    // the model, and then geometry recovery must not run.
                    layoutDiscardConfirmed = TransactionCommit.RollBackIfStillStarted(subTransaction);
                    throw;
                }

                if (operationEvidenceSession == null)
                {
                    TryWriteAutoReflowEvidence(
                        document,
                        BuildSuccessReport(document, link, layout, String.Empty));
                }
                else if (evidenceAttempt == null)
                {
                    TryRecordEvidenceUnavailable(
                        operationEvidenceSession,
                        document,
                        linkGuid,
                        "Evidence setup failed; the successful renderer result remains UNCONFIRMED.",
                        BuildSuccessReport(document, link, layout, String.Empty),
                        true);
                }
                return LinkReflowOutcome.Succeeded;
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException)
            {
                // C# 5 has no exception filters, so a sibling catch is the
                // only way to keep a fatal out of ordinary recovery.  Nothing
                // here may touch the document, the failure report, or the
                // evidence session; the finally below uses managed state only.
                throw;
            }
            catch (Exception exception)
            {
                // Recovery opens another SubTransaction, so it must not start
                // while the render one may still be open or its changes may
                // still be in the model.  The result then reports an incomplete
                // restore, which keeps the deployment gate closed.
                bool recoveryCleanupConfirmed = true;
                FrameGeometryRestoreResult restore = null;
                string restoreDecision;
                if (unresolved || exception is LinkFramesUnresolvedException)
                {
                    restoreDecision = "Link references could not be resolved. Frame geometry restore was not attempted.";
                    failure = exception.Message + " " + restoreDecision;
                }
                else if (missingLinkRecord)
                {
                    restoreDecision = "No matching link record was found. Frame geometry restore was not attempted.";
                    failure = exception.Message + " " + restoreDecision;
                }
                else
                {
                    restore = layoutDiscardConfirmed
                        ? TryRestoreFailedFrameGeometry(document, linkGuid, frames, out recoveryCleanupConfirmed)
                        : BuildFailedRestore(
                            frames,
                            "The generated layout rollback was not confirmed, so frame geometry was not restored.");
                    restoreAttempted = layoutDiscardConfirmed;
                    failure = exception.Message + " Frame geometry restore: " + restore.BuildSummary();
                    restoreDecision = restore.IsComplete
                        ? "RESTORED: no layout from the failed reflow was kept, and the frame width and height read back as the last successful values."
                        : "RESTORE INCOMPLETE: keep the worksharing deployment gate closed.";
                    restoreComplete = restore.IsComplete;
                }
                string failureReport = BuildFailureReport(
                    document,
                    linkGuid,
                    restoreDecision,
                    restore,
                    exception);
                List<ElementId> allFrameIds = frames.Select(item => item.FrameId).ToList();
                FrameShapeUnreadableException frameProblem = exception as FrameShapeUnreadableException;
                ElementId matchingFrameId = null;
                if (frameProblem != null)
                {
                    matchingFrameId = allFrameIds.FirstOrDefault(
                        id => id.Value == frameProblem.FrameElementId);
                }

                if (matchingFrameId != null)
                {
                    failingFrameIds = new List<ElementId> { matchingFrameId };
                    HashSet<long> additionalValues = new HashSet<long>();
                    foreach (ElementId frameId in allFrameIds)
                    {
                        if (frameId.Value != matchingFrameId.Value && additionalValues.Add(frameId.Value))
                        {
                            additionalFrameIds.Add(frameId);
                        }
                    }
                }
                else
                {
                    failingFrameIds = allFrameIds;
                }
                if (operationEvidenceSession != null && evidenceAttempt != null)
                {
                    TryMarkEvidenceFailed(
                        operationEvidenceSession,
                        evidenceAttempt,
                        failureReport);
                }
                else if (operationEvidenceSession == null)
                {
                    TryWriteAutoReflowEvidence(document, failureReport, true);
                }
                else
                {
                    TryRecordEvidenceUnavailable(
                        operationEvidenceSession,
                        document,
                        linkGuid,
                        "Evidence setup failed; the updater result remains UNCONFIRMED.",
                        failureReport,
                        false);
                }

                // Decided only after the report and evidence above, which stay
                // exactly as for any other failed link.
                return layoutDiscardConfirmed && recoveryCleanupConfirmed
                    ? LinkReflowOutcome.Failed
                    : LinkReflowOutcome.FailedStopRemaining;
            }
            finally
            {
                lock (ActiveLinkedReflows)
                {
                    ActiveLinkedReflows.Remove(reflowKey);
                }
            }
        }

        public static void ReflowAssociatedTextNote(Document document, FamilyInstance frame)
        {
            if (WorksharingSafetyGate.IsMutationBlocked(document, Mutation.Automatic))
            {
                return;
            }

            ElementId textNoteId;
            ManagedFrameRecord managedRecord;
            Guid linkedImport;
            // Phase 3 owns a group of generated notes, not the old single probe
            // note. Its manual renderer must remain untouched until Phase 4
            // introduces an updater-safe group reflow transaction.
            if (FrameLinkMetadata.TryGetLinkGuid(frame, out linkedImport))
            {
                return;
            }

            if (!FrameMetadata.TryGetAssociatedTextNoteId(frame, out textNoteId))
            {
                return;
            }

            if (ManagedFrameRepository.TryGetManagedFrame(document, frame.Id, out managedRecord))
            {
                View draftingView = document.GetElement(managedRecord.DraftingViewId) as View;
                if (draftingView == null || draftingView.Scale != managedRecord.RequiredViewScale)
                {
                    return;
                }
            }

            TextNote note = document.GetElement(textNoteId) as TextNote;
            if (note == null)
            {
                return;
            }

            Parameter widthParameter = frame.LookupParameter(FrameContract.WidthParameter);
            Parameter heightParameter = frame.LookupParameter(FrameContract.HeightParameter);
            if (widthParameter == null || heightParameter == null ||
                widthParameter.StorageType != StorageType.Double || heightParameter.StorageType != StorageType.Double)
            {
                return;
            }

            double frameWidth = widthParameter.AsDouble();
            double frameHeight = heightParameter.AsDouble();
            double requestedWidth = frameWidth - (FrameContract.FramePaddingFeet * 2.0);
            double minimum = TextNote.GetMinimumAllowedWidth(document, note.GetTypeId());
            double maximum = TextNote.GetMaximumAllowedWidth(document, note.GetTypeId());
            note.Width = Math.Max(minimum, Math.Min(maximum, requestedWidth));

            LocationPoint frameLocation = frame.Location as LocationPoint;
            if (frameLocation != null)
            {
                note.Coord = frameLocation.Point;
            }

            // This Phase 0 status text makes both horizontal and vertical handle updates observable.
            note.Text = String.Format(
                "Phase 0 managed paragraph. Frame width: {0:F3} ft; frame height: {1:F3} ft. " +
                "Drag either RWP frame shape handle and confirm this note updates automatically.",
                frameWidth,
                frameHeight);
        }

        private static string DescribeSheet(Document document, ElementId sheetId)
        {
            ViewSheet sheet = document.GetElement(sheetId) as ViewSheet;
            return sheet == null ? "missing" : sheet.SheetNumber + " - " + sheet.Name;
        }

        // The Revit API documents that an updater's changes can trigger
        // updaters again in the same transaction. Writing the saved width and
        // height can change frame geometry; if Revit invokes this updater
        // again, the same link reflows at the restored size. On 2026-10-27
        // with 1.2.4, each of 11 observed restored failures was followed by a
        // successful attempt for the same link; this is possible, not
        // guaranteed.
        //
        // cleanupConfirmed is false only when this recovery's own failure left
        // its SubTransaction in a state that could not be confirmed as ended.
        // The restore result is a failure in that case too, so it cannot carry
        // this answer; the caller needs it to stop touching the document.
        private static FrameGeometryRestoreResult TryRestoreFailedFrameGeometry(
            Document document,
            Guid linkGuid,
            IList<ManagedFrameRecord> frames,
            out bool cleanupConfirmed)
        {
            cleanupConfirmed = true;
            if (document == null || !document.IsModifiable)
            {
                return BuildFailedRestore(frames, "The document was not modifiable during geometry recovery.");
            }

            SubTransaction recovery = new SubTransaction(document);
            bool started = false;
            try
            {
                recovery.Start();
                started = true;
                FrameGeometryRestoreResult result = FrameSuccessfulGeometryRepository.Restore(
                    document,
                    linkGuid,
                    frames);
                document.Regenerate();
                FrameSuccessfulGeometryRepository.VerifyRestoredGeometry(
                    document,
                    linkGuid,
                    frames,
                    result);
                TransactionCommit.Require(recovery);
                return result;
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException)
            {
                // A fatal here must not become a FrameGeometryRestoreResult:
                // that result feeds the failure report and evidence, which
                // read the document.
                TransactionCommit.AbandonAfterFatalRegeneration(recovery, started);
                throw;
            }
            catch (Exception exception)
            {
                // A fatal from this RollBack still propagates; any other
                // failure of it must not replace the exception reported below.
                // This restore is already reported as failed whether or not
                // its own changes were discarded, so the cleanup answer only
                // tells the caller whether it may go on to another link.
                cleanupConfirmed = TransactionCommit.RollBackIfStillStarted(recovery);
                return BuildFailedRestore(frames, "Geometry recovery transaction failed: " + exception.Message);
            }
        }

        // The one place that builds a restore result for a restore that did not
        // complete.  Its single failure keeps IsComplete false, so the failure
        // report says RESTORE INCOMPLETE and the deployment gate stays closed.
        private static FrameGeometryRestoreResult BuildFailedRestore(
            IList<ManagedFrameRecord> frames,
            string detail)
        {
            return new FrameGeometryRestoreResult
            {
                FrameCount = frames == null ? 0 : frames.Count,
                FailureCount = 1,
                Detail = detail
            };
        }

        private static OperationEvidenceAttempt TryBeginEvidenceAttempt(
            OperationEvidenceSession session,
            Document document,
            Guid linkGuid)
        {
            if (session == null)
            {
                return null;
            }

            try
            {
                return session.BeginAttempt(document, linkGuid, linkGuid.ToString("D"));
            }
            catch
            {
                // Evidence setup is fail-closed and best effort.  It must not
                // turn a valid updater invocation into a model failure.
                return null;
            }
        }

        private static void TryWriteEvidenceReceipt(
            OperationEvidenceSession session,
            Document document,
            OperationEvidenceAttempt attempt,
            out string failureReason)
        {
            failureReason = String.Empty;
            if (session == null || attempt == null)
            {
                return;
            }

            try
            {
                session.TryWriteReceipt(document, attempt, out failureReason);
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException)
            {
                throw;
            }
            catch (Exception exception)
            {
                failureReason = "RECEIPT_EXCEPTION: " + exception.Message;
            }
        }

        private static void TryMarkEvidenceSucceeded(
            OperationEvidenceSession session,
            OperationEvidenceAttempt attempt,
            string report)
        {
            if (session == null || attempt == null)
            {
                return;
            }

            try
            {
                session.MarkSucceeded(attempt, report);
            }
            catch
            {
                // The model subtransaction has already committed.  Evidence
                // failures remain external IO_FAILED/UNCONFIRMED diagnostics.
            }
        }

        private static void TryMarkEvidenceFailed(
            OperationEvidenceSession session,
            OperationEvidenceAttempt attempt,
            string report)
        {
            try
            {
                if (session != null && attempt != null)
                {
                    session.MarkFailed(attempt, report);
                }
            }
            catch
            {
                // Failure evidence is best effort and must not escape the
                // updater's recovery path.
            }
        }

        private static void TryRecordEvidenceUnavailable(
            OperationEvidenceSession session,
            Document document,
            Guid linkGuid,
            string reason,
            string report,
            bool businessSucceeded)
        {
            try
            {
                if (session != null)
                {
                    session.RecordUnconfirmedWithoutAttempt(
                        document,
                        linkGuid,
                        reason,
                        report,
                        businessSucceeded);
                }
            }
            catch
            {
                // There is no safe model action to take when the evidence
                // recorder itself is unavailable.
            }
        }

        private static string BuildSuccessReport(
            Document document,
            ImportLinkRecord link,
            NativeLayoutResult layout,
            string receiptFailure)
        {
            string report;
            try
            {
                report = "RWP Phase 4 automatic reflow\n" +
                    "UTC: " + DateTime.UtcNow.ToString("o") + "\n" +
                    "Revit user: " + GetUsername(document) + "\n" +
                    "Link ID: " + (link == null ? String.Empty : link.LinkGuid.ToString("D")) + "\n" +
                    "Target sheet: " + DescribeSheetSafe(document, link == null ? null : link.SheetId) + "\n" +
                    "Trigger: managed frame shape-handle geometry change\n\n" +
                    BuildLayoutReportSafe(layout);
            }
            catch (Exception exception)
            {
                report = "RWP Phase 4 automatic reflow report unavailable: " + exception.Message;
            }

            if (!String.IsNullOrWhiteSpace(receiptFailure))
            {
                report += "\nEvidence receipt: " + receiptFailure;
            }

            return report;
        }

        private static string BuildFailureReport(
            Document document,
            Guid linkGuid,
            string restoreDecision,
            FrameGeometryRestoreResult restore,
            Exception exception)
        {
            try
            {
                return "RWP Phase 4 automatic reflow failure\n" +
                    "UTC: " + DateTime.UtcNow.ToString("o") + "\n" +
                    "Revit user: " + GetUsername(document) + "\n" +
                    "Link ID: " + linkGuid.ToString("D") + "\n" +
                    "Result: " + restoreDecision + "\n" +
                    "Frame geometry restore: " + (restore == null ? String.Empty : restore.BuildSummary()) + "\n\n" +
                    exception;
            }
            catch (Exception reportException)
            {
                return "RWP Phase 4 automatic reflow failure report unavailable: " + reportException.Message;
            }
        }

        private static string BuildLayoutReportSafe(NativeLayoutResult layout)
        {
            try
            {
                return layout == null ? String.Empty : layout.BuildReport();
            }
            catch (Exception exception)
            {
                return "Layout report unavailable: " + exception.Message;
            }
        }

        private static string DescribeSheetSafe(Document document, ElementId sheetId)
        {
            try
            {
                return document == null || sheetId == null ? "missing" : DescribeSheet(document, sheetId);
            }
            catch
            {
                return "unavailable";
            }
        }

        private static string GetUsername(Document document)
        {
            try
            {
                return document == null || document.Application == null
                    ? "unknown-user"
                    : document.Application.Username;
            }
            catch
            {
                return "unknown-user";
            }
        }

        private static void TryWriteAutoReflowEvidence(
            Document document,
            string contents,
            bool isFailure = false)
        {
            try
            {
                string archivePath;
#if RWP_WORKSHARING_PAIR_QA
                // Pair QA runs inside the user's transaction. Archive as PENDING
                // and let the QA application's DocumentChanged promoter confirm
                // only a committed transaction.
                Phase1ArtifactWriter.WriteWithArchive(
                    isFailure ? "RWP_Phase4_AutoReflow.last-error.txt" : "RWP_Phase4_AutoReflow.last.txt",
                    document == null ? "unknown-user" : document.Application.Username,
                    contents,
                    WorksharingBuildInfo.TransactionOutcomeEvidenceEnabled,
                    out archivePath);
#else
                Phase1ArtifactWriter.WriteWithArchive(
                    isFailure ? "RWP_Phase4_AutoReflow.last-error.txt" : "RWP_Phase4_AutoReflow.last.txt",
                    document == null ? "unknown-user" : document.Application.Username,
                    contents,
                    out archivePath);
#endif
                Phase1ArtifactWriter.Write(
                    isFailure ? "RWP_V11_Phase2_AutoReflow.last-error.txt" : "RWP_V11_Phase2_AutoReflow.last.txt",
                    contents);
            }
            catch
            {
                // Evidence must not interfere with the user transaction.
            }
        }

        private static bool IsManagedFrame(FamilyInstance frame)
        {
            ElementId associatedTextNoteId;
            if (frame == null || frame.Symbol == null || frame.Symbol.Family == null ||
                frame.LookupParameter(FrameContract.WidthParameter) == null ||
                frame.LookupParameter(FrameContract.HeightParameter) == null)
            {
                return false;
            }

            // The approved seed is saved under a distinct file name in Family Editor,
            // so a family-name or factory-version match is not a durable ownership
            // signal. Only frames explicitly linked to a TextNote by this add-in are
            // allowed to invoke a reflow.
            return FrameMetadata.TryGetAssociatedTextNoteId(frame, out associatedTextNoteId);
        }
    }
}
