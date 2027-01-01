using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Autodesk.Revit.DB;
using RevitWordImporter.Core;

namespace RevitWordImporter.Revit
{
    internal sealed class PlacementOutcome
    {
        public XYZ PickedPoint { get; set; }
        public ElementId ViewportId { get; set; }
        public string DraftingViewName { get; set; }
        public string PlacementStatus { get; set; }
        public bool PlacementCommitted { get; set; }
        internal bool PlacementTransactionOpened { get; set; }
        internal TransactionStatus? PlacementObservedStatus { get; set; }
        internal bool TransactionGroupStarted { get; set; }

        internal GroupClosureResult Closure { get; set; }

        public string GroupClosure
        {
            get { return Closure == null ? String.Empty : Closure.Operation.ToString(); }
        }

        public string GroupClosureStatus
        {
            get
            {
                return Closure == null || !Closure.Status.HasValue
                    ? String.Empty
                    : Closure.Status.Value.ToString();
            }
        }

        public bool GroupDisposedOpen
        {
            get { return TransactionGroupStarted && (Closure == null || !Closure.EndedGroup); }
        }

        public bool PlacementKeptConfirmed
        {
            get
            {
                return PlacementCommitted && Closure != null &&
                    Closure.Operation == GroupClosureOperation.Assimilate && Closure.Confirmed;
            }
        }

        public bool GroupRollbackConfirmed
        {
            get
            {
                return Closure != null && Closure.Operation == GroupClosureOperation.RollBack && Closure.Confirmed;
            }
        }

        public bool PlacementDiscardConfirmed
        {
            get
            {
                return !PlacementCommitted &&
                    (!PlacementTransactionOpened ||
                     (PlacementObservedStatus.HasValue && TransactionCommit.IsDiscarded(PlacementObservedStatus.Value)) ||
                     PlacementRollbackConfirmed);
            }
        }

        internal bool FatalAfterLastConfirmedAbandon { get; set; }

        internal bool MayAssimilateGroup
        {
            get
            {
                return PlacementCommitted &&
                    (!RenderTransactionOpened || Rendered || RenderRollbackConfirmed) &&
                    !FatalAfterLastConfirmedAbandon;
            }
        }

        internal bool MayRollbackGroup
        {
            get
            {
                return !PlacementCommitted && PlacementDiscardConfirmed &&
                    !FatalAfterLastConfirmedAbandon;
            }
        }

        public bool PlacementRollbackAttempted { get; set; }
        public bool PlacementRollbackConfirmed { get; set; }
        public bool PlacementFatalRegeneration { get; set; }
        public bool RenderTransactionOpened { get; set; }
        public string RenderStatus { get; set; }
        public string RenderCommitSentence { get; set; }
        public bool Rendered { get; set; }
        public bool RenderRollbackConfirmed { get; set; }
        internal Exception RenderFailure { get; set; }
        internal ChainedRenderFailurePreprocessor Failures { get; set; }
        internal bool HasErrors { get { return Failures != null && Failures.HasErrors; } }

        internal void FinishFailures(Document document, ElementId sheetId, bool safe)
        {
            if (!HasErrors) return;
            if (safe && !FatalAfterLastConfirmedAbandon && !RenderFatalRegeneration && !PlacementFatalRegeneration &&
                (GroupRollbackConfirmed && PlacementDiscardConfirmed || PlacementKeptConfirmed && RenderRollbackConfirmed))
            {
                Failures.AfterRollback(document, sheetId);
                if (Failures.FatalRegeneration) FatalAfterLastConfirmedAbandon = true;
            }
        }

        internal string FailureRecord
        {
            get { return HasErrors ? Failures.WithDiagnostics(HandledFailure ?? RenderCommitSentence ?? PlacementFailureSentence) : HandledFailure; }
        }

        // Add the IDs last: a localized message is replaced as a whole.
        private string FailureDetails(string text)
        {
            return HasErrors ? Failures.WithDiagnostics(LinkStateText.ExceptionText(text)) : LinkStateText.ExceptionText(text);
        }

        public bool RenderFatalRegeneration { get; set; }
        public string PlanAction { get; set; }
        public string PlanResultCode { get; set; }
        public string SourceAccess { get; set; }
        public SourceAccessState SourceAccessClassification { get; set; }
        public bool SourceParseFailure { get; set; }
        public string SourceDetail { get; set; }
        public string RenderReport { get; set; }
        public int PlacedParagraphCount { get; set; }
        public int OverflowParagraphCount { get; set; }
        public int RenderedFrameCount { get; set; }
        public string StylePresetName { get; set; }
        public string HandledFailure { get; set; }
        public string PlacementFailureSentence { get; set; }
        public string FrameProblemSentence { get; set; }
        internal bool RenderPreparationFailed { get; set; }
        public bool ReCorrectionApplied { get; set; }
        public IList<string> SuppressedWarnings { get; set; }
        public XYZ OutlineTopLeftBeforeCorrection { get; set; }
        public XYZ OutlineTopLeftAfterCorrection { get; set; }
        public XYZ OutlineTopLeftAfterRender { get; set; }
        public XYZ OutlineTopLeftAfterReCorrection { get; set; }
        public XYZ OutlineTopLeftAfterCommit { get; set; }

        internal string BuildReport(ImportLinkRecord targetLink, out string nextStep, out string details)
        {
            string sourceName = System.IO.Path.GetFileName(targetLink.SourcePath);
            if (Rendered)
            {
                nextStep = LinkStateText.Overflow(OverflowParagraphCount);
                details = LinkStateText.PlacedSummary(PlacedParagraphCount, PlacedParagraphCount + OverflowParagraphCount, RenderedFrameCount) +
                    Environment.NewLine + "Frame: " + DraftingViewName + Environment.NewLine + "Style: " + StylePresetName;
                return "Placed a text frame for \"" + sourceName + "\".";
            }

            string headline = "Placed a text frame for \"" + sourceName + "\", but its text is not shown yet.";
            if (SourceAccessClassification != SourceAccessState.Available || SourceParseFailure)
            {
                nextStep = LinkStateText.SourceProblem(SourceAccessClassification, SourceParseFailure, targetLink.SourcePath) + Environment.NewLine +
                    "The frame stays on the sheet. When the file is fixed, use Update Word Text. You don't need to place the frame again.";
                details = LinkStateText.ExceptionText(SourceDetail) + Environment.NewLine + "No render state was recorded.";
                return headline;
            }

            bool preparationFailureKeepsFrame = PlacementKeptConfirmed && !Rendered && !RenderTransactionOpened &&
                RenderPreparationFailed && !PlacementFatalRegeneration && !RenderFatalRegeneration &&
                !FatalAfterLastConfirmedAbandon && SourceAccessClassification == SourceAccessState.Available &&
                !SourceParseFailure;
            if (preparationFailureKeepsFrame)
            {
                nextStep = String.IsNullOrEmpty(FrameProblemSentence)
                    ? "Word Importer couldn't add the text to the frame. The frame stays on the sheet. Use Update Word Text to try again. You don't need to place the frame again."
                    : FrameProblemSentence + " The frame stays on the sheet. After the fix, use Update Word Text to add the text. You don't need to place the frame again.";
                details = LinkStateText.ExceptionText(HandledFailure);
                return headline;
            }

            bool renderDidNotCommit = RenderTransactionOpened && !Rendered;
            string renderFailure = !String.IsNullOrEmpty(HandledFailure)
                ? HandledFailure
                : RenderCommitSentence;

            if ((renderDidNotCommit || !String.IsNullOrEmpty(HandledFailure)) && RenderRollbackConfirmed)
            {
                string sourceProblem = LinkStateText.SourceRecheckProblem(RenderFailure, targetLink.SourcePath) ??
                    LinkStateText.RefusalText(Failures);
                if (sourceProblem != null)
                {
                    nextStep = sourceProblem + " The frame stays on the sheet. Use Update Word Text to add the text. You don't need to place the frame again.";
                    details = FailureDetails(renderFailure);
                    return headline;
                }
                nextStep = "The text could not be drawn, so that part was undone. The frame stays on the sheet. Use Update Word Text to try again.";
                if (!String.IsNullOrEmpty(FrameProblemSentence))
                {
                    nextStep += " " + FrameProblemSentence;
                }

                details = FailureDetails(renderFailure);
                return headline;
            }

            if (renderDidNotCommit)
            {
                nextStep = TransactionCommit.CheckTheModelBeforeContinuing;
                details = FailureDetails(renderFailure);
                return "Placed a text frame for \"" + sourceName + "\", but Revit didn't confirm whether its text was saved.";
            }

            if (PlacementKeptConfirmed && !Rendered && !RenderTransactionOpened && HandledFailure != null)
            {
                nextStep = TransactionCommit.CheckTheModelBeforeContinuing;
                details = LinkStateText.ExceptionText(HandledFailure);
                return headline;
            }

            nextStep = "Use Update Word Text.";
            details = PlanResultCode;
            return headline;
        }

        internal string BuildFailureDialog(ImportLinkRecord targetLink, string failure, out string nextStep, out string details)
        {
            string sourceName = System.IO.Path.GetFileName(targetLink.SourcePath);
            if (!PlacementDiscardConfirmed || (Failures != null && TransactionGroupStarted && !GroupRollbackConfirmed))
            {
                nextStep = TransactionCommit.CheckTheModelBeforeContinuing;
                string groupFailure = null;
                bool groupFailureCaptured = false;
                if (Closure != null && Closure.Threw && Closure.Failure != null)
                {
                    groupFailure = Closure.Failure.Message;
                    groupFailureCaptured = true;
                }
                else if (Closure != null && !Closure.Confirmed && Closure.Status.HasValue)
                {
                    groupFailure = TransactionCommit.Describe(Closure.Status.Value);
                    groupFailureCaptured = true;
                }

                if (!groupFailureCaptured)
                {
                    groupFailure = !String.IsNullOrEmpty(failure)
                        ? failure
                        : !String.IsNullOrEmpty(HandledFailure) ? HandledFailure : RenderCommitSentence;
                }

                details = FailureDetails(groupFailure);
                return "Revit didn't confirm whether the text frame for \"" + sourceName + "\" was kept.";
            }

            details = FailureDetails(failure);
            nextStep = LinkStateText.RefusalText(Failures) ?? PlacementFailureSentence;
            return "The text frame was not placed.";
        }
    }

    internal static class PlaceRenderEvidence
    {
        public static void TryWrite(ImportLinkRecord link, PlacementOutcome outcome)
        {
            try
            {
                StringBuilder json = new StringBuilder();
                json.AppendLine("{");
                json.AppendLine("  \"contract\": \"RWP v1.1 CR-001 Place with chained render\",");
                json.AppendLine("  \"executedUtc\": \"" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + "\",");
                json.AppendLine("  \"result\": \"RECORDED\",");
                json.AppendLine("  \"linkGuid\": \"" + link.LinkGuid.ToString("D") + "\",");
                json.AppendLine("  \"placementStatus\": \"" + EvidenceJson.Escape(outcome.PlacementStatus) + "\",");
                json.AppendLine("  \"placementCommitted\": " + outcome.PlacementCommitted.ToString().ToLowerInvariant() + ",");
                json.AppendLine("  \"groupClosure\": \"" + EvidenceJson.Escape(outcome.GroupClosure) + "\",");
                json.AppendLine("  \"groupClosureStatus\": \"" + EvidenceJson.Escape(outcome.GroupClosureStatus) + "\",");
                json.AppendLine("  \"groupDisposedOpen\": " + outcome.GroupDisposedOpen.ToString().ToLowerInvariant() + ",");
                json.AppendLine("  \"renderTransactionOpened\": " + outcome.RenderTransactionOpened.ToString().ToLowerInvariant() + ",");
                json.AppendLine("  \"renderStatus\": \"" + EvidenceJson.Escape(outcome.RenderStatus) + "\",");
                json.AppendLine("  \"rendered\": " + outcome.Rendered.ToString().ToLowerInvariant() + ",");
                json.AppendLine("  \"renderRollbackConfirmed\": " + outcome.RenderRollbackConfirmed.ToString().ToLowerInvariant() + ",");
                json.AppendLine("  \"renderFatalRegeneration\": " + outcome.RenderFatalRegeneration.ToString().ToLowerInvariant() + ",");
                json.AppendLine("  \"planAction\": \"" + EvidenceJson.Escape(outcome.PlanAction) + "\",");
                json.AppendLine("  \"planResultCode\": \"" + EvidenceJson.Escape(outcome.PlanResultCode) + "\",");
                json.AppendLine("  \"sourceAccess\": \"" + EvidenceJson.Escape(outcome.SourceAccess) + "\",");
                json.AppendLine("  \"sourceParseFailure\": " + outcome.SourceParseFailure.ToString().ToLowerInvariant() + ",");
                json.AppendLine("  \"reCorrectionApplied\": " + outcome.ReCorrectionApplied.ToString().ToLowerInvariant() + ",");
                json.AppendLine("  \"pickedPoint\": \"" + Format(outcome.PickedPoint) + "\",");
                json.AppendLine("  \"outlineTopLeftBeforeCorrection\": \"" + Format(outcome.OutlineTopLeftBeforeCorrection) + "\",");
                json.AppendLine("  \"outlineTopLeftAfterCorrection\": \"" + Format(outcome.OutlineTopLeftAfterCorrection) + "\",");
                json.AppendLine("  \"outlineTopLeftAfterRenderInTransaction\": \"" + Format(outcome.OutlineTopLeftAfterRender) + "\",");
                json.AppendLine("  \"outlineTopLeftAfterReCorrection\": \"" + Format(outcome.OutlineTopLeftAfterReCorrection) + "\",");
                json.AppendLine("  \"outlineTopLeftAfterCommit\": \"" + Format(outcome.OutlineTopLeftAfterCommit) + "\",");
                json.AppendLine("  \"placedParagraphCount\": " + outcome.PlacedParagraphCount + ",");
                json.AppendLine("  \"overflowParagraphCount\": " + outcome.OverflowParagraphCount + ",");
                json.AppendLine("  \"handledFailure\": \"" + EvidenceJson.Escape(outcome.FailureRecord) + "\",");
                // Warning suppression applies to the auto-render transaction only.
                // Listing what was deleted keeps the choice auditable.
                json.AppendLine("  \"suppressedWarningScope\": \"chained auto-render transaction only\",");
                json.AppendLine("  \"suppressedWarnings\": [");
                IList<string> warnings = outcome.SuppressedWarnings == null ? new List<string>() : outcome.SuppressedWarnings;
                for (int index = 0; index < warnings.Count; index++)
                {
                    json.AppendLine("    \"" + EvidenceJson.Escape(warnings[index]) + "\"" + (index == warnings.Count - 1 ? String.Empty : ","));
                }

                json.AppendLine("  ]");
                json.AppendLine("}");
                Phase1ArtifactWriter.Write("RWP_V11_CR001_PlaceRender.last.json", json.ToString());
            }
            catch
            {
                // Evidence is optional. A committed placement is never reversed
                // because its evidence file could not be written.
            }
        }

        private static string Format(XYZ point)
        {
            if (point == null)
            {
                return String.Empty;
            }

            return point.X.ToString("F9", CultureInfo.InvariantCulture) + "," +
                point.Y.ToString("F9", CultureInfo.InvariantCulture);
        }

    }
}
