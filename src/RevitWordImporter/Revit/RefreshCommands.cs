using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitWordImporter.Core;
using RevitWordImporter.Docx;

namespace RevitWordImporter.Revit
{
    internal sealed class LinkRefreshResult
    {
        public Guid LinkGuid { get; set; }
        public string SourcePath { get; set; }
        public string SheetNumber { get; set; }
        public RefreshPlanAction Action { get; set; }
        public string ResultCode { get; set; }
        public string Reason { get; set; }
        public bool Succeeded { get; set; }
        public bool RenderTransactionStarted { get; set; }
        public bool CommittedWork { get; set; }
        public int OverflowParagraphCount { get; set; }
        public SourceAccessState SourceAccess { get; set; }
        public bool SourceParseFailure { get; set; }
        public bool ContractChanged { get; set; }
        public AssignmentLayoutState? Assignment { get; set; }
        public bool RenderRollbackConfirmed { get; set; }
        public string FrameProblemSentence { get; set; }
        internal ChainedRenderFailurePreprocessor Failures { get; set; }

        // No later link can start while Revit may still be handling a failure.
        public bool StopsBatch { get; set; }
        public bool OutcomeNotConfirmed
        {
            get { return StopsBatch || (RenderTransactionStarted && !Succeeded && !RenderRollbackConfirmed); }
        }
        public bool RenderWasUndone
        {
            get { return RenderTransactionStarted && RenderRollbackConfirmed; }
        }
        public bool RefreshInvariantUnchanged { get; set; }
        public string BeforeFullSha256 { get; set; }
        public string AfterFullSha256 { get; set; }
        public string BeforeInvariantSha256 { get; set; }
        public string AfterInvariantSha256 { get; set; }
        public string Error { get; set; }
    }

    internal sealed class RefreshBatch
    {
        internal string BlockReason { get; set; }
        internal string BlockDetails { get; set; }
        public bool IsWorkshared { get; set; }
        public string Operation { get; set; }
        public string ExecutedUtc { get; set; }
        public string SheetNumber { get; set; }
        public IList<LinkRefreshResult> Links { get; set; }
    }

    internal sealed class RefreshCompletion
    {
        public bool AnyCommitted { get; set; }
        public bool StopsBatch { get; set; }
        public bool NotConfirmed { get; set; }
        public string Headline { get; set; }
        public string Body { get; set; }
        public string Details { get; set; }
        public string FailureMessage { get; set; }
        public bool ShowResult { get; set; }

        public void Show()
        {
            ProductDialog.Show("Word Importer - Update", Headline, Body, Details);
        }
    }

    internal static class LinkRefreshService
    {
        public static RefreshBatch Execute(Document document, ViewSheet sheet, IEnumerable<ImportLinkRecord> links, string operation,
            Mutation mutation = Mutation.Unknown)
        {
            string reason;
            bool shared;
            if (mutation != Mutation.Update && mutation != Mutation.UpdateSheet) mutation = Mutation.Unknown;
            if (WorksharingSafetyGate.IsMutationBlocked(document, mutation, out reason, out shared))
                return Blocked(document, operation, reason);

            if (shared && !WorksharingBuildInfo.PairQaMutationsEnabled)
            {
                // Validate the whole request before preparing even the first source.
                try
                {
                    links = CurrentTargets(document, sheet, links, mutation);
                }
                catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                catch (Exception exception)
                {
                    // No transaction has started and the target could not be verified.
                    return Blocked(document, operation, LinkStateText.NoUpdate, LinkStateText.ExceptionText(exception));
                }
            }
            IList<LinkRefreshResult> results = new List<LinkRefreshResult>();
            string sheetNumber = sheet.SheetNumber;
            foreach (ImportLinkRecord link in links.OrderBy(item => item.SourcePath, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.LinkGuid))
            {
                LinkRefreshResult one = ExecuteOne(document, sheetNumber, link, shared);
                results.Add(one);
                if (one.StopsBatch)
                {
                    break;
                }
            }
            return new RefreshBatch
            {
                Operation = operation,
                ExecutedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                SheetNumber = sheetNumber,
                IsWorkshared = shared,
                Links = results
            };
        }

        private static RefreshBatch Blocked(Document document, string operation, string reason, string details = "")
        {
            WorksharingSafetyGate.TryWriteEvidence(document, operation, reason + "\n" + details);
            return new RefreshBatch { Operation = operation, BlockReason = reason, BlockDetails = details, Links = new List<LinkRefreshResult>() };
        }

        private static IList<ImportLinkRecord> CurrentTargets(Document document, ViewSheet sheet,
            IEnumerable<ImportLinkRecord> requested, Mutation mutation)
        {
            ViewSheet current = sheet == null || !document.Equals(sheet.Document) ? null : document.GetElement(sheet.Id) as ViewSheet;
            if (current == null || current.UniqueId != sheet.UniqueId)
                throw new InvalidOperationException("The sheet no longer exists in this model.");
            var targets = new List<ImportLinkRecord>();
            var byGuid = ManagedFrameRepository.GetImportLinks(document).ToLookup(item => item.LinkGuid);
            var seen = new HashSet<Guid>();
            foreach (ImportLinkRecord item in requested)
            {
                ImportLinkRecord live = byGuid[item.LinkGuid].Count() == 1 ? byGuid[item.LinkGuid].Single() : null;
                if (live == null || !seen.Add(item.LinkGuid) || item.SheetId != current.Id || live.SheetId != current.Id ||
                    !String.Equals(live.SourcePath, item.SourcePath, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Link " + item.LinkGuid.ToString("D") + " is missing, duplicated, or changed.");
                targets.Add(live);
            }
            if (mutation == Mutation.Update && targets.Count > 1)
                throw new InvalidOperationException("One link was expected.");
            return targets;
        }

        private static LinkRefreshResult ExecuteOne(Document document, string sheetNumber, ImportLinkRecord link, bool shared)
        {
            LinkRefreshResult result = new LinkRefreshResult
            {
                LinkGuid = link.LinkGuid,
                SourcePath = link.SourcePath,
                SheetNumber = sheetNumber,
                Action = RefreshPlanAction.Blocked,
                ResultCode = "Failed",
                Reason = String.Empty,
                Error = String.Empty,
                BeforeFullSha256 = String.Empty,
                AfterFullSha256 = String.Empty,
                BeforeInvariantSha256 = String.Empty,
                AfterInvariantSha256 = String.Empty
            };
            try
            {
                LinkStateSnapshot beforeFull = TryCapture(document, link, false);
                LinkStateSnapshot beforeInvariant = shared ? beforeFull : TryCapture(document, link, true);
                result.BeforeFullSha256 = beforeFull == null ? String.Empty : beforeFull.Sha256;
                result.BeforeInvariantSha256 = beforeInvariant == null ? String.Empty : beforeInvariant.Sha256;

                try
                {
                    link.RequireResolved();
                    LinkRenderPreparation preparation = new LinkRenderCore().Prepare(document, link);
                    result.Action = preparation.Decision.Action;
                    result.ResultCode = preparation.Decision.ResultCode;
                    result.Reason = preparation.Decision.Reason;
                    result.SourceAccess = preparation.SourceAccess;
                    result.SourceParseFailure = preparation.SourceParseFailure;
                    result.ContractChanged = preparation.Compatibility != null && preparation.Compatibility.State == RenderCompatibilityState.ContractChanged;
                    result.Assignment = preparation.Assignment == null ? AssignmentLayoutState.NotBaselined : preparation.Assignment.State;
                    if (preparation.Decision.Action == RefreshPlanAction.Render)
                    {
                        NativeLayoutResult layout = null;
                        Transaction transaction = new Transaction(document, "Word Importer: Update \"" + System.IO.Path.GetFileName(link.SourcePath) + "\"");
                        bool started = false;
                        bool fatal = false;
                        try
                        {
                            // Standalone evidence historically counts even a failed Start attempt.
                            result.RenderTransactionStarted = !shared;
                            TransactionCommit.Start(transaction);
                            started = result.RenderTransactionStarted = true;
                            if (shared) result.Failures = TransactionCommit.Configure(transaction, false);
                            ManagedFrameRepository.MergeProjectIndex(document);
                            // Observe preserves the accepted observation lines after the render record.
                            LinkRenderCore core = new LinkRenderCore();
                            layout = core.RenderAndRecordInOpenTransaction(document, preparation, null);
                            LinkRenderCore.RequireUnchanged(preparation.Link, preparation.Source);
                            TransactionStatus renderCommitStatus = TransactionCommit.Observe(transaction);
                            if (renderCommitStatus == TransactionStatus.Committed)
                            {
                                result.CommittedWork = true;
                                result.ResultCode = "Rendered";
                                result.Succeeded = true;
                                result.OverflowParagraphCount = layout == null ? 0 : layout.OverflowParagraphCount;
                            }
                            else
                            {
                                // Observe preserves the accepted observation lines;
                                // Require would throw. The wording and the
                                // rolled-back / not-confirmed split still belong to
                                // TransactionCommit.
                                result.ResultCode = "Failed";
                                result.Reason = TransactionCommit.Describe(renderCommitStatus);
                                result.StopsBatch = !TransactionCommit.IsDiscarded(renderCommitStatus);
                                result.RenderRollbackConfirmed = TransactionCommit.IsDiscarded(renderCommitStatus);
                            }
                        }
                        catch (Autodesk.Revit.Exceptions.RegenerationFailedException)
                        {
                            fatal = true;
                            TransactionCommit.AbandonAfterFatalRegeneration(transaction, started);
                            throw;
                        }
                        catch (Exception)
                        {
                            result.RenderRollbackConfirmed = TransactionCommit.RollBackIfStillStarted(transaction);
                            if (shared && started && !result.RenderRollbackConfirmed) result.StopsBatch = true;
                            throw;
                        }
                        finally
                        {
                            TransactionCommit.DisposeOwned(transaction, fatal);
                            if (!fatal && result.RenderRollbackConfirmed && result.Failures != null)
                            {
                                result.Failures.AfterRollback(document, null);
                                if (result.Failures.FatalRegeneration) result.StopsBatch = true;
                            }
                        }
                        if (!shared && !result.Succeeded && !result.StopsBatch)
                        {
                            // Revit reported a rollback, so this is an ordinary failed
                            // refresh: record it and let the next link run.  When the
                            // commit is not confirmed no new transaction is opened,
                            // because Revit may still be waiting for the user.
                            TryRecordFailure(document, link.LinkGuid, "Failed: " + result.Reason, result);
                        }
                    }
                    else
                    {
                        if (!shared) RecordRefreshCheck(document, link.LinkGuid, preparation.Decision.ResultCode, result);
                        result.Succeeded = preparation.Decision.Action == RefreshPlanAction.Skip && (shared || result.CommittedWork);
                        if (result.Succeeded)
                        {
                            result.OverflowParagraphCount = preparation.OverflowParagraphCount;
                        }
                    }
                }
                catch (Autodesk.Revit.Exceptions.RegenerationFailedException)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    result.Error = exception.Message;
                    FrameProblemException problem = exception as FrameProblemException;
                    result.FrameProblemSentence = link.StyleResolutionError != null
                        ? LinkStateText.StyleReadFailure(System.IO.Path.GetFileName(link.SourcePath))
                        : problem == null ? null : problem.UserSentence;
                    if (exception is System.IO.FileNotFoundException || exception is System.IO.DirectoryNotFoundException)
                    {
                        result.SourceAccess = SourceAccessState.Missing;
                    }
                    else if (exception is DocxSourceChangedException)
                    {
                        result.SourceAccess = SourceAccessState.Changing;
                    }
                    else if (exception is UnauthorizedAccessException)
                    {
                        result.SourceAccess = SourceAccessState.Unreadable;
                    }
                    else if (exception is System.IO.IOException)
                    {
                        result.SourceAccess = SourceAccessState.Unreadable;
                    }
                    result.SourceParseFailure = exception is System.IO.InvalidDataException;
                    if (result.CommittedWork && result.Succeeded) return result;
                    result.ResultCode = "Failed";
                    result.Reason = result.StopsBatch ? TransactionCommit.DescribeNotConfirmedAfterFailure(exception)
                        : "Refresh failed; prior rendered layout was retained.";
                    if (!shared && !result.StopsBatch && !(exception is LinkFramesUnresolvedException) && link.StyleResolutionError == null)
                        TryRecordFailure(document, link.LinkGuid, "Failed: " + exception.Message, result);
                }

                if (!result.StopsBatch)
                {
                    ImportLinkRecord afterLink = TryReload(document, link.LinkGuid);
                    if (afterLink == null) return result;
                    LinkStateSnapshot afterFull = TryCapture(document, afterLink, false);
                    LinkStateSnapshot afterInvariant = shared ? afterFull : TryCapture(document, afterLink, true);
                    result.AfterFullSha256 = afterFull == null ? String.Empty : afterFull.Sha256;
                    result.AfterInvariantSha256 = afterInvariant == null ? String.Empty : afterInvariant.Sha256;
                    result.RefreshInvariantUnchanged = !String.IsNullOrWhiteSpace(result.BeforeInvariantSha256) &&
                        String.Equals(result.BeforeInvariantSha256, result.AfterInvariantSha256, StringComparison.OrdinalIgnoreCase);
                }
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException exception)
            {
                result.Reason = TransactionCommit.DescribeNotConfirmedAfterFailure(exception);
                result.StopsBatch = true;
                if (!result.CommittedWork)
                {
                    result.ResultCode = "Failed";
                    result.Succeeded = false;
                }
                // Preserve committed work so Complete does not describe it as retained after a later failure.
            }
            return result;
        }

        private static void RecordRefreshCheck(Document document, Guid linkGuid, string code, LinkRefreshResult result)
        {
            Transaction transaction = new Transaction(document, "Word Importer: Record update check");
            bool started = false;
            bool fatal = false;
            try
            {
                transaction.Start();
                started = true;
                ManagedFrameRepository.MergeProjectIndex(document);
                LinkRenderStateRepository.RecordRefreshCheck(document, linkGuid, code);
                TransactionStatus auditCommitStatus = TransactionCommit.Observe(transaction);
                if (auditCommitStatus == TransactionStatus.Committed)
                {
                    result.CommittedWork = true;
                }
                else if (!TransactionCommit.IsDiscarded(auditCommitStatus))
                {
                    // Same rule as the render commit: a status that is neither
                    // Committed nor RolledBack may still be pending, so no later
                    // link may open a transaction.  This covers every caller,
                    // the skip path and the failure record after a failed render.
                    // A RolledBack audit stays as it was: nothing committed and
                    // the batch continues.
                    result.StopsBatch = true;
                    result.Reason = TransactionCommit.Describe(auditCommitStatus);
                    result.ResultCode = "Failed";
                }
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException)
            {
                fatal = true;
                TransactionCommit.AbandonAfterFatalRegeneration(transaction, started);
                throw;
            }
            finally
            {
                TransactionCommit.DisposeOwned(transaction, fatal);
            }
        }

        private static void TryRecordFailure(Document document, Guid linkGuid, string code, LinkRefreshResult result)
        {
            try { RecordRefreshCheck(document, linkGuid, code, result); }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException)
            {
                // A fatal regeneration failure is not an ordinary failure; it must reach the link boundary and stop further document access.
                throw;
            }
            catch
            {
                // A best-effort audit failure must not change the refresh result.
            }
        }

        private static ImportLinkRecord TryReload(Document document, Guid linkGuid)
        {
            try
            {
                return ManagedFrameRepository.GetImportLinks(document).FirstOrDefault(item => item.LinkGuid == linkGuid);
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException)
            {
                // The link boundary must stop further document access.
                throw;
            }
            catch
            {
                // Leaving the command here would make Revit undo the updates it already saved.
                return null;
            }
        }

        private static LinkStateSnapshot TryCapture(Document document, ImportLinkRecord link, bool invariant)
        {
            try
            {
                return invariant
                    ? LinkStateSnapshotService.CaptureRefreshInvariant(document, link)
                    : LinkStateSnapshotService.Capture(document, link);
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException)
            {
                // A fatal regeneration failure is not an ordinary failure; it must reach the link boundary and stop further document access.
                throw;
            }
            catch
            {
                // A best-effort snapshot failure must not change the refresh result.
                return null;
            }
        }
    }

    internal static class RefreshEvidence
    {
        public const string BatchFileName = "RWP_V11_Phase4_RefreshBatch.last.json";

        public static ArtifactWriteResult TryWrite(RefreshBatch batch)
        {
            string path;
            try
            {
                path = Phase1ArtifactWriter.GetPath(BatchFileName);
            }
            catch (Exception exception)
            {
                // An unresolved workspace has no intended path to report.
                return new ArtifactWriteResult(false, String.Empty, exception.Message);
            }

            string json;
            try
            {
                json = BuildJson(batch);
            }
            catch (Exception exception)
            {
                // Keep the resolved intended path when JSON construction fails.
                return new ArtifactWriteResult(false, path, exception.Message);
            }

            return Phase1ArtifactWriter.TryWrite(BatchFileName, json);
        }

        public static string BuildJson(RefreshBatch batch)
        {
            int rendered = batch.Links.Count(item => item.ResultCode == "Rendered");
            int skipped = batch.Links.Count(item => item.ResultCode == "UnchangedSkipped");
            int blocked = batch.Links.Count(item => item.Action == RefreshPlanAction.Blocked && (!batch.IsWorkshared || item.ResultCode != "Failed"));
            int failed = batch.Links.Count(item => item.ResultCode == "Failed");
            StringBuilder json = new StringBuilder();
            json.AppendLine("{");
            Property(json, 1, "contract", "RWP v1.1 Phase 4 Refresh Batch", true);
            Property(json, 1, "executedUtc", batch.ExecutedUtc, true);
            Property(json, 1, "operation", batch.Operation, true);
            Property(json, 1, "sheetNumber", batch.SheetNumber, true);
            Property(json, 1, "result", failed > 0 || blocked > 0 ? (rendered + skipped > 0 ? "MIXED" : "FAILED") : "SUCCEEDED", true);
            Property(json, 1, "renderedCount", rendered, true);
            Property(json, 1, "skippedCount", skipped, true);
            Property(json, 1, "blockedCount", blocked, true);
            Property(json, 1, "failedCount", failed, true);
            json.AppendLine("  \"links\": [");
            for (int index = 0; index < batch.Links.Count; index++)
            {
                LinkRefreshResult item = batch.Links[index];
                json.AppendLine("    {");
                Property(json, 3, "linkGuid", item.LinkGuid.ToString("D"), true);
                Property(json, 3, "sourcePath", item.SourcePath, true);
                Property(json, 3, "sheetNumber", item.SheetNumber, true);
                Property(json, 3, "action", item.Action.ToString(), true);
                Property(json, 3, "resultCode", item.ResultCode, true);
                Property(json, 3, "reason", item.Failures == null ? item.Reason : item.Failures.WithDiagnostics(item.Reason), true);
                Property(json, 3, "succeeded", item.Succeeded, true);
                if (batch.IsWorkshared)
                {
                    Property(json, 3, "committedWork", item.CommittedWork, true);
                    Property(json, 3, "outcomeNotConfirmed", item.OutcomeNotConfirmed, true);
                }
                Property(json, 3, "renderTransactionStarted", item.RenderTransactionStarted, true);
                Property(json, 3, "refreshInvariantUnchanged", item.RefreshInvariantUnchanged, true);
                Property(json, 3, "beforeFullSha256", item.BeforeFullSha256, true);
                Property(json, 3, "afterFullSha256", item.AfterFullSha256, true);
                Property(json, 3, "beforeInvariantSha256", item.BeforeInvariantSha256, true);
                Property(json, 3, "afterInvariantSha256", item.AfterInvariantSha256, true);
                Property(json, 3, "error", item.Error, false);
                json.AppendLine("    }" + (index + 1 < batch.Links.Count ? "," : String.Empty));
            }
            json.AppendLine("  ]");
            json.AppendLine("}");
            return json.ToString();
        }

        private static void Property(StringBuilder json, int indent, string name, string value, bool comma)
        {
            json.Append(new String(' ', indent * 2)).Append('"').Append(EvidenceJson.Escape(name)).Append("\": \"").Append(EvidenceJson.Escape(value)).Append('"');
            if (comma) { json.Append(','); }
            json.AppendLine();
        }

        private static void Property(StringBuilder json, int indent, string name, int value, bool comma)
        {
            json.Append(new String(' ', indent * 2)).Append('"').Append(EvidenceJson.Escape(name)).Append("\": ").Append(value.ToString(CultureInfo.InvariantCulture));
            if (comma) { json.Append(','); }
            json.AppendLine();
        }

        private static void Property(StringBuilder json, int indent, string name, bool value, bool comma)
        {
            json.Append(new String(' ', indent * 2)).Append('"').Append(EvidenceJson.Escape(name)).Append("\": ").Append(value.ToString().ToLowerInvariant());
            if (comma) { json.Append(','); }
            json.AppendLine();
        }

    }

    [Transaction(TransactionMode.Manual)]
    public sealed class RefreshSelectedCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uiDocument = commandData == null || commandData.Application == null ? null : commandData.Application.ActiveUIDocument;
            Document document = uiDocument == null ? null : uiDocument.Document;
            if (document == null)
            {
                message = "Open a sheet in a project, then use Update Word Text.";
                return Result.Failed;
            }
            if (!WorksharingSafetyGate.TryAllowMutation(document, "Refresh Selected", ref message, Mutation.Update)) { return Result.Cancelled; }
            ViewSheet sheet = document.ActiveView as ViewSheet;
            if (sheet == null)
            {
                message = String.Empty;
                ProductDialog.Show("Word Importer - Update", "Open a sheet first.", "Open the sheet that has the linked Word files, then update again.", String.Empty);
                return Result.Failed;
            }
            if (ManagedFrameRepository.GetImportLinksForSheet(document, sheet.Id).Count == 0)
            {
                message = String.Empty;
                ProductDialog.Show("Word Importer - Update", "This sheet has no linked Word files.", "Use Link Word File first.", String.Empty);
                return Result.Failed;
            }
            ImportLinkRecord link;
            string failure;
            LinkSelectionOutcome selectionOutcome = LinkSelectionService.SelectForSheet(document, sheet.Id, "Update", "refreshing a linked DOCX", out link, out failure);
            if (selectionOutcome != LinkSelectionOutcome.Selected)
            {
                message = String.Empty;
                return selectionOutcome == LinkSelectionOutcome.Cancelled ? Result.Cancelled : Result.Failed;
            }
            RefreshBatch batch = LinkRefreshService.Execute(document, sheet, new[] { link }, "RefreshSelected", Mutation.Update);
            return Complete(batch, ref message, false);
        }

        internal static Result Complete(RefreshBatch batch, ref string message, bool batchCommand)
        {
            if (batch.BlockReason != null)
            {
                WorksharingSafetyGate.ShowBlock(batch.BlockReason, ref message, batch.BlockDetails);
                return Result.Cancelled;
            }
            RefreshCompletion completion = RecordEvidenceAndDescribe(batch, batchCommand);
            if (!completion.ShowResult)
            {
                message = completion.FailureMessage;
                return Result.Failed;
            }
            message = String.Empty;
            completion.Show();
            return Result.Succeeded;
        }

        internal static RefreshCompletion RecordEvidenceAndDescribe(RefreshBatch batch, bool batchCommand)
        {
            ArtifactWriteResult evidence = RefreshEvidence.TryWrite(batch);
            LinkRefreshResult first = batch.Links.FirstOrDefault();
            string stopped = BuildStoppedBatchNote(batch);
            bool anyCommitted = batch.Links.Any(item => item.CommittedWork);
            bool notConfirmed = batch.Links.Any(item => item.OutcomeNotConfirmed);
            bool showResult = anyCommitted || (batch.IsWorkshared && batch.Links.Count > 0 && !notConfirmed);
            string body = showResult ? BuildCompletionBody(batch, batchCommand) : String.Empty;
            // Manage Links also shows the details of an update Revit did not confirm.
            bool showDetails = showResult || batch.IsWorkshared;
            string details = showDetails ? BuildDetails(batch, batchCommand) : String.Empty;
            if (!evidence.Written)
            {
                if (showResult) body = Append(body, evidence.UserSentence);
                if (showDetails) details = Append(details, evidence.UserDetails);
            }
            return new RefreshCompletion
            {
                AnyCommitted = anyCommitted,
                StopsBatch = batch.Links.Any(item => item.StopsBatch),
                ShowResult = showResult,
                NotConfirmed = notConfirmed,
                Headline = first == null ? String.Empty : BuildHeadline(batch, batchCommand),
                Body = body,
                Details = details,
                FailureMessage = BuildFailureMessage(batch, first, stopped, evidence)
            };
        }

        // The one failure message of a refresh that committed nothing.  The
        // missing-evidence sentence is added only here: with committed work the
        // evidence failure is reported next to that work instead.
        private static string BuildFailureMessage(
            RefreshBatch batch,
            LinkRefreshResult first,
            string stopped,
            ArtifactWriteResult evidence)
        {
            LinkRefreshResult unconfirmed = batch.Links.FirstOrDefault(item => item.OutcomeNotConfirmed);
            string text;
            if (first == null)
            {
                text = LinkStateText.NoUpdate;
            }
            else
            {
                if (stopped.Length > 0)
                {
                    text = stopped;
                }
                else if (unconfirmed != null)
                {
                    text = "Revit didn't confirm whether \"" + System.IO.Path.GetFileName(unconfirmed.SourcePath) + "\" was updated. " + TransactionCommit.CheckTheModelBeforeContinuing;
                }
                else
                {
                    LinkRefreshResult representative = first;
                    foreach (LinkRefreshResult item in batch.Links)
                    {
                        if (!item.Succeeded && !String.IsNullOrEmpty(item.FrameProblemSentence))
                        {
                            representative = item;
                            break;
                        }
                    }
                    text = "\"" + System.IO.Path.GetFileName(representative.SourcePath) + "\" was not updated: " + FailureSentence(representative) + " Nothing was changed.";
                }
            }

            if (!evidence.Written)
            {
                text += " Word Importer also couldn't write its record file.";
            }

            return text;
        }

        // Says why later links were skipped.  The stopping link's Reason is the
        // sentence TransactionCommit owns for a commit Revit did not confirm.
        private static string BuildStoppedBatchNote(RefreshBatch batch)
        {
            LinkRefreshResult stoppedAt = batch.Links.FirstOrDefault(item => item.StopsBatch);
            return stoppedAt == null
                ? String.Empty
                : StoppedLinkSentence(stoppedAt);
        }

        private static string StoppedLinkSentence(LinkRefreshResult result)
        {
            return "Revit didn't confirm whether \"" + System.IO.Path.GetFileName(result.SourcePath) + "\" was updated, so the remaining files were not updated. " + TransactionCommit.CheckTheModelBeforeContinuing;
        }

        internal static string BuildHeadline(RefreshBatch batch, bool batchCommand)
        {
            const string overflowHeadingSuffix = "but some text still does not fit.";
            int updated = batch.Links.Count(item => item.Succeeded && item.Action == RefreshPlanAction.Render);
            if (batchCommand && updated == 0 && batch.Links.All(item => item.Action == RefreshPlanAction.Skip && item.Succeeded))
            {
                if (batch.Links.Any(item => item.OverflowParagraphCount > 0))
                {
                    return "No changes on " + batch.SheetNumber + ", " + overflowHeadingSuffix;
                }
                return "No changes. All " + WordFileCount(batch.Links.Count) + " on " + batch.SheetNumber + " are up to date.";
            }
            if (batchCommand)
            {
                int unchanged = batch.Links.Count(item => item.Action == RefreshPlanAction.Skip && item.Succeeded);
                int notUpdated = batch.Links.Count - updated - unchanged;
                bool hasUnconfirmedOutcome = batch.Links.Any(item => item.OutcomeNotConfirmed);
                if (updated == 0 && notUpdated > 0 && !hasUnconfirmedOutcome)
                {
                    return notUpdated.ToString(CultureInfo.InvariantCulture) + " of " + WordFileCount(batch.Links.Count) + " on " + batch.SheetNumber +
                        (notUpdated == 1 ? " was not updated." : " were not updated.");
                }
                string count = updated == batch.Links.Count
                    ? WordFileCount(updated)
                    : updated.ToString(CultureInfo.InvariantCulture) + " of " + WordFileCount(batch.Links.Count);
                return "Updated " + count + " on " + batch.SheetNumber + ".";
            }
            string file = LinkStateText.QuotedFileName(System.IO.Path.GetFileName(batch.Links[0].SourcePath));
            if (!batch.Links[0].Succeeded)
            {
                return file + " was not updated.";
            }
            if (batch.Links[0].Succeeded && batch.Links[0].Action == RefreshPlanAction.Skip)
            {
                return batch.Links[0].OverflowParagraphCount > 0
                    ? "No changes to " + file + ", " + overflowHeadingSuffix
                    : "No changes to " + file + ". It is up to date.";
            }
            return "Updated " + file + ".";
        }

        private static string WordFileCount(int count)
        {
            return count.ToString(CultureInfo.InvariantCulture) + (count == 1 ? " Word file" : " Word files");
        }

        private static string BuildCompletionBody(RefreshBatch batch, bool batchCommand)
        {
            List<string> lines = new List<string>();
            if (batch.IsWorkshared)
            {
                string stopped = BuildStoppedBatchNote(batch);
                if (stopped.Length > 0) lines.Add(stopped);
            }
            foreach (LinkRefreshResult item in batch.Links)
            {
                string file = LinkStateText.QuotedFileName(System.IO.Path.GetFileName(item.SourcePath));
                if (!item.Succeeded && (item.CommittedWork || !item.StopsBatch))
                {
                    string reason = item.CommittedWork ? PersistedSentence(item) : FailureSentence(item);
                    lines.Add((batchCommand ? file + " was not updated: " : String.Empty) + reason);
                }
                string overflow = LinkStateText.Overflow(item.OverflowParagraphCount);
                if (overflow.Length > 0)
                {
                    lines.Add(file + ": " + overflow);
                }
                if (!batch.IsWorkshared && item.StopsBatch)
                {
                    lines.Add(StoppedLinkSentence(item));
                }
            }
            return String.Join("\n", lines.ToArray());
        }

        private static string BuildDetails(RefreshBatch batch, bool batchCommand)
        {
            List<string> lines = new List<string>();
            foreach (LinkRefreshResult item in batch.Links)
            {
                string file = LinkStateText.QuotedFileName(System.IO.Path.GetFileName(item.SourcePath));
                string reason = LinkStateText.ExceptionText(item.Reason);
                string error = LinkStateText.ExceptionText(item.Error);
                string line = file + ": " + LinkStateText.RefreshResult(item) + " (Result code: " + item.ResultCode;
                if (reason.Length > 0)
                {
                    line += " - " + reason;
                }
                if (error.Length > 0 && !String.Equals(reason, error, StringComparison.Ordinal))
                {
                    line += " - " + error;
                }
                // Add the IDs last: a localized message is replaced as a whole.
                lines.Add((item.Failures == null ? line : item.Failures.WithDiagnostics(line)) + ")");
                string contract = LinkStateText.ContractChangedDetails(item);
                if (contract.Length > 0)
                {
                    lines.Add(contract);
                }
                if (!batchCommand && item.Succeeded && item.Action == RefreshPlanAction.Skip)
                {
                    lines.Add("If the text on the sheet still looks wrong, use Rebuild Word Text (open the lower part of the Word Importer panel).");
                }
            }
            return String.Join("\n", lines.ToArray());
        }

        private static string PersistedSentence(LinkRefreshResult result)
        {
            if (result.OutcomeNotConfirmed)
            {
                return "The update failed. Revit didn't confirm whether the text on the sheet was changed. This check was recorded. " + TransactionCommit.CheckTheModelBeforeContinuing;
            }
            if (result.RenderWasUndone)
            {
                return LinkStateText.UndoneRefreshReason(result, true) + " This check was recorded.";
            }
            string reason = LinkStateText.OrdinaryRefreshFailureReason(result);
            if (String.IsNullOrEmpty(reason))
            {
                reason = "Its frames or text style need attention.";
            }
            return reason + " The text on the sheet was not changed. This check was recorded.";
        }

        private static string FailureSentence(LinkRefreshResult result)
        {
            if (result == null)
            {
                return LinkStateText.UpdateFailed;
            }
            if (result.OutcomeNotConfirmed)
            {
                return TransactionCommit.CheckTheModelBeforeContinuing;
            }
            if (result.RenderWasUndone)
            {
                return LinkStateText.UndoneRefreshReason(result);
            }
            string reason = LinkStateText.OrdinaryRefreshFailureReason(result);
            return String.IsNullOrEmpty(reason) ? LinkStateText.UpdateFailed : reason;
        }

        private static string Append(string value, string addition)
        {
            return String.IsNullOrEmpty(value) ? addition : value + "\n" + addition;
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class RefreshAllChangedCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uiDocument = commandData == null || commandData.Application == null ? null : commandData.Application.ActiveUIDocument;
            Document document = uiDocument == null ? null : uiDocument.Document;
            if (document == null)
            {
                message = "Open a sheet in a project, then use Update Changed on Sheet.";
                return Result.Failed;
            }
            if (!WorksharingSafetyGate.TryAllowMutation(document, "Refresh All Changed", ref message, Mutation.UpdateSheet)) { return Result.Cancelled; }
            ViewSheet sheet = document.ActiveView as ViewSheet;
            if (sheet == null)
            {
                message = String.Empty;
                ProductDialog.Show("Word Importer - Update", "Open a sheet first.", "Open the sheet that has the linked Word files, then update again.", String.Empty);
                return Result.Failed;
            }
            IList<ImportLinkRecord> links = ManagedFrameRepository.GetImportLinksForSheet(document, sheet.Id);
            if (links.Count == 0)
            {
                message = String.Empty;
                ProductDialog.Show("Word Importer - Update", "This sheet has no linked Word files.", "Use Link Word File first.", String.Empty);
                return Result.Failed;
            }
            RefreshBatch batch = LinkRefreshService.Execute(document, sheet, links, "RefreshAllChanged", Mutation.UpdateSheet);
            return RefreshSelectedCommand.Complete(batch, ref message, true);
        }
    }
}
