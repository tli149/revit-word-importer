using System;
using System.IO;
using Autodesk.Revit.DB;
using RevitWordImporter.Core;
using RevitWordImporter.Revit;

namespace RwpB01EvidenceTests
{
    internal static class PlacementOutcomeTests
    {
        private static readonly ImportLinkRecord Link = new ImportLinkRecord
        {
            LinkGuid = new Guid("F0F1F2F3-F4F5-46F7-88F9-FAFBFCFDFEFF"),
            SourcePath = LinkStateTextTests.SpecPath
        };

        internal static void TestCommittedRenderAndAssimilation()
        {
            PlacementOutcome outcome = CreateRenderedOutcome();
            outcome.RenderStatus = TransactionStatus.Committed.ToString();
            outcome.Rendered = true;
            outcome.OverflowParagraphCount = 2;
            string nextStep;
            string details;
            string headline = outcome.BuildReport(Link, out nextStep, out details);
            Program.Assert(headline == "Placed a text frame for \"Spec.docx\".",
                "A committed render and assimilation must use today's success headline.");
            Program.Assert(nextStep == LinkStateText.Overflow(2) &&
                details.IndexOf("1 of 3 paragraphs placed in 1 frame.", StringComparison.Ordinal) >= 0,
                "A committed render must report its overflow count and denominator.");
            Program.Assert(outcome.PlacementKeptConfirmed,
                "Committed render and Assimilate must confirm that placement was kept.");
            AssertEvidence(outcome, false);
        }

        internal static void TestRolledBackRenderAndAssimilation()
        {
            PlacementOutcome outcome = CreateRenderedOutcome();
            outcome.RenderStatus = TransactionStatus.RolledBack.ToString();
            outcome.RenderCommitSentence = TransactionCommit.Describe(TransactionStatus.RolledBack);
            outcome.RenderRollbackConfirmed = true;
            outcome.OverflowParagraphCount = 3;

            string nextStep;
            string details;
            string headline = outcome.BuildReport(Link, out nextStep, out details);
            Program.Assert(outcome.PlacementKeptConfirmed,
                "Confirmed render rollback and Assimilate must preserve the placement.");
            Program.Assert(headline == "Placed a text frame for \"Spec.docx\", but its text is not shown yet." &&
                nextStep.IndexOf("The text could not be drawn, so that part was undone.", StringComparison.Ordinal) >= 0 &&
                nextStep.IndexOf("paragraphs did not fit", StringComparison.Ordinal) < 0,
                "A confirmed render rollback must use today's undone text.");
            AssertEvidence(outcome, true);
        }

        internal static void TestSourceRecheck()
        {
            AssertSourceRecheck(new RevitWordImporter.Docx.DocxSourceChangedException("changed"), LinkStateTextTests.Changed);
            AssertSourceRecheck(new FileNotFoundException(), LinkStateTextTests.Missing);
            AssertSourceRecheck(new IOException(), LinkStateTextTests.Unreadable);
            AssertSourceRecheck(new UnauthorizedAccessException(), LinkStateTextTests.Unreadable);
        }

        private static void AssertSourceRecheck(Exception fault, string reason)
        {
            PlacementOutcome outcome = CreateRenderedOutcome();
            outcome.RenderFailure = fault;
            outcome.HandledFailure = fault.Message;
            outcome.RenderRollbackConfirmed = true;
            string body;
            string details;
            string heading = outcome.BuildReport(Link, out body, out details);
            Program.Assert(outcome.PlacementKeptConfirmed &&
                heading == "Placed a text frame for \"Spec.docx\", but its text is not shown yet." &&
                body == reason + " The frame stays on the sheet. Use Update Word Text to add the text. You don't need to place the frame again.",
                "Place must tell the user to keep the existing frame: " + body);
            outcome.RenderRollbackConfirmed = false;
            outcome.Closure = null;
            Program.Assert(!outcome.MayAssimilateGroup, "Unconfirmed render allowed assimilation.");
            AssertFailure(outcome, null, "Revit didn't confirm whether the text frame for \"Spec.docx\" was kept.",
                TransactionCommit.CheckTheModelBeforeContinuing, LinkStateText.ExceptionText(fault.Message));
        }

        internal static void TestPendingRenderDoesNotCloseGroup()
        {
            PlacementOutcome outcome = CreateRenderedOutcome();
            outcome.RenderStatus = TransactionStatus.Pending.ToString();
            outcome.RenderCommitSentence = TransactionCommit.Describe(TransactionStatus.Pending);
            outcome.OverflowParagraphCount = 3;
            outcome.Closure = null;

            AssertFailure(outcome, null,
                "Revit didn't confirm whether the text frame for \"Spec.docx\" was kept.",
                TransactionCommit.CheckTheModelBeforeContinuing,
                outcome.RenderCommitSentence);
            Program.Assert(!outcome.PlacementKeptConfirmed,
                "Pending render and an unclosed group must not confirm placement.");
            AssertEvidence(outcome, false);
            string json = ReadEvidence();
            Program.Assert(json.IndexOf("\"groupDisposedOpen\": true", StringComparison.Ordinal) >= 0 &&
                json.IndexOf("\"groupClosure\": \"\"", StringComparison.Ordinal) >= 0 &&
                json.IndexOf("\"groupClosureStatus\": \"\"", StringComparison.Ordinal) >= 0,
                "Pending render evidence must record the open group and empty closure fields.");
        }

        internal static void TestOrdinaryRenderFailureWithUnconfirmedRollback()
        {
            PlacementOutcome outcome = CreateRenderedOutcome();
            outcome.RenderStatus = String.Empty;
            outcome.HandledFailure = "Render failed before Commit.";
            outcome.RenderRollbackConfirmed = false;
            outcome.Closure = null;
            outcome.SuppressedWarnings = new string[] { "Suppressed warning A.", "Suppressed warning B." };

            AssertFailure(outcome, null,
                "Revit didn't confirm whether the text frame for \"Spec.docx\" was kept.",
                TransactionCommit.CheckTheModelBeforeContinuing,
                outcome.HandledFailure);
            Program.Assert(!outcome.PlacementKeptConfirmed,
                "An unconfirmed ordinary render failure must not confirm placement.");
            AssertEvidence(outcome, false);
            Program.Assert(ReadEvidence().IndexOf("\"renderStatus\": \"\"", StringComparison.Ordinal) >= 0,
                "A render failure before Commit must leave renderStatus empty.");
        }

        internal static void TestFatalRenderWithConfirmedRollback()
        {
            PlacementOutcome outcome = CreateRenderedOutcome();
            outcome.RenderStatus = String.Empty;
            outcome.RenderFatalRegeneration = true;
            outcome.RenderRollbackConfirmed = true;
            outcome.HandledFailure = "Fatal render failure.";

            string nextStep;
            string details;
            string headline = outcome.BuildReport(Link, out nextStep, out details);
            Program.Assert(outcome.PlacementKeptConfirmed,
                "Confirmed fatal render rollback and Assimilate must confirm placement.");
            Program.Assert(headline == "Placed a text frame for \"Spec.docx\", but its text is not shown yet." &&
                nextStep.IndexOf("The text could not be drawn, so that part was undone.", StringComparison.Ordinal) >= 0,
                "A confirmed fatal render rollback must use today's undone text.");
            AssertEvidence(outcome, false);
            Program.Assert(ReadEvidence().IndexOf("\"renderFatalRegeneration\": true", StringComparison.Ordinal) >= 0,
                "Fatal render evidence must be true.");
        }

        internal static void TestFatalRenderWithUnconfirmedRollback()
        {
            PlacementOutcome outcome = CreateRenderedOutcome();
            outcome.RenderStatus = String.Empty;
            outcome.RenderFatalRegeneration = true;
            outcome.RenderRollbackConfirmed = false;
            outcome.HandledFailure = "Fatal render failure.";
            outcome.Closure = null;

            AssertFailure(outcome, null,
                "Revit didn't confirm whether the text frame for \"Spec.docx\" was kept.",
                TransactionCommit.CheckTheModelBeforeContinuing,
                outcome.HandledFailure);
            Program.Assert(!outcome.PlacementKeptConfirmed,
                "Unconfirmed fatal render rollback must not confirm placement.");
            AssertEvidence(outcome, false);
            Program.Assert(ReadEvidence().IndexOf("\"renderFatalRegeneration\": true", StringComparison.Ordinal) >= 0,
                "Fatal render evidence must be true when rollback is unconfirmed.");
        }

        internal static void TestAssimilateExceptionUsesCapturedDetails()
        {
            PlacementOutcome outcome = CreateRenderedOutcome();
            outcome.RenderStatus = String.Empty;
            outcome.RenderFatalRegeneration = true;
            outcome.RenderRollbackConfirmed = true;
            outcome.HandledFailure = "Fatal render failure.";
            outcome.Closure = new GroupClosureResult(
                GroupClosureOperation.Assimilate,
                null,
                true,
                new InvalidOperationException("Group close fault."));

            AssertFailure(outcome, null,
                "Revit didn't confirm whether the text frame for \"Spec.docx\" was kept.",
                TransactionCommit.CheckTheModelBeforeContinuing,
                "Group close fault.");
            Program.Assert(!outcome.PlacementKeptConfirmed,
                "A throwing Assimilate must not confirm placement.");
            AssertEvidence(outcome, false);
        }

        internal static void TestAssimilateUnexpectedStatusUsesStatusDescription()
        {
            PlacementOutcome outcome = CreateRenderedOutcome();
            outcome.RenderStatus = TransactionStatus.Committed.ToString();
            outcome.Rendered = true;
            outcome.Closure = new GroupClosureResult(
                GroupClosureOperation.Assimilate,
                TransactionStatus.RolledBack,
                false,
                null);
            string expectedDetails = TransactionCommit.Describe(TransactionStatus.RolledBack);

            AssertFailure(outcome, null,
                "Revit didn't confirm whether the text frame for \"Spec.docx\" was kept.",
                TransactionCommit.CheckTheModelBeforeContinuing,
                expectedDetails);
            Program.Assert(!outcome.PlacementKeptConfirmed,
                "Assimilate returning a status other than Committed must not confirm placement.");
            AssertEvidence(outcome, true);
        }

        internal static void TestSourceProblemWithoutRenderTransaction()
        {
            PlacementOutcome outcome = new PlacementOutcome
            {
                PlacementCommitted = true,
                RenderTransactionOpened = false,
                TransactionGroupStarted = true,
                SourceAccessClassification = SourceAccessState.Missing,
                SourceDetail = "Source is missing."
            };
            outcome.Closure = new GroupClosureResult(
                GroupClosureOperation.Assimilate,
                TransactionStatus.Committed,
                false,
                null);

            string nextStep;
            string details;
            string headline = outcome.BuildReport(Link, out nextStep, out details);
            Program.Assert(outcome.PlacementKeptConfirmed,
                "Source problem after confirmed assimilation still confirms the frame.");
            Program.Assert(headline == "Placed a text frame for \"Spec.docx\", but its text is not shown yet." &&
                nextStep.IndexOf(LinkStateText.SourceProblem(SourceAccessState.Missing, false, Link.SourcePath), StringComparison.Ordinal) == 0,
                "A source problem without a render transaction must use today's source-problem text.");
            AssertEvidence(outcome, false);
        }

        internal static void TestPlacementFailureDialog()
        {
            PlacementOutcome outcome = new PlacementOutcome
            {
                PlacementCommitted = false,
                PlacementTransactionOpened = true,
                PlacementRollbackConfirmed = true,
                TransactionGroupStarted = true,
                PlacementFailureSentence = "Something went wrong while placing the frame."
            };
            outcome.Closure = new GroupClosureResult(
                GroupClosureOperation.RollBack,
                TransactionStatus.RolledBack,
                false,
                null);

            AssertFailure(outcome, "Placement failed.",
                "The text frame was not placed.",
                outcome.PlacementFailureSentence,
                "Placement failed.");
            Program.Assert(!outcome.PlacementKeptConfirmed,
                "A failed placement transaction cannot confirm that the frame was kept.");
            AssertEvidence(outcome, false);
        }

        internal static void TestUnconfirmedPlacementDiscardUsesCautionDialog()
        {
            PlacementOutcome outcome = new PlacementOutcome
            {
                PlacementCommitted = false,
                PlacementTransactionOpened = true,
                PlacementObservedStatus = TransactionStatus.Pending,
                PlacementStatus = TransactionStatus.Pending.ToString(),
                PlacementFailureSentence = "Something went wrong while placing the frame.",
                HandledFailure = "Placement cleanup was not confirmed.",
                PlacementRollbackConfirmed = false,
                TransactionGroupStarted = true
            };

            AssertFailure(outcome, outcome.HandledFailure,
                "Revit didn't confirm whether the text frame for \"Spec.docx\" was kept.",
                TransactionCommit.CheckTheModelBeforeContinuing,
                outcome.HandledFailure);
            Program.Assert(!outcome.PlacementDiscardConfirmed,
                "An opened placement transaction without a confirmed discard must use the caution dialog.");
            AssertEvidence(outcome, false);
        }

        internal static void TestFatalGroupClosureUsesCapturedFailure()
        {
            PlacementOutcome outcome = CreateRenderedOutcome();
            outcome.Rendered = true;
            outcome.RenderStatus = TransactionStatus.Committed.ToString();
            outcome.Closure = new GroupClosureResult(
                GroupClosureOperation.Assimilate,
                null,
                true,
                new Autodesk.Revit.Exceptions.RegenerationFailedException("Fatal group close."));

            AssertFailure(outcome, null,
                "Revit didn't confirm whether the text frame for \"Spec.docx\" was kept.",
                TransactionCommit.CheckTheModelBeforeContinuing,
                "Fatal group close.");
            Program.Assert(outcome.Closure.FatalRegeneration && !outcome.PlacementKeptConfirmed,
                "Fatal group closure must be retained as a typed, unconfirmed group result.");
            AssertEvidence(outcome, true);
        }

        internal static void TestTerminalGroupStatusEndsGroup()
        {
            PlacementOutcome outcome = new PlacementOutcome
            {
                PlacementTransactionOpened = true,
                PlacementObservedStatus = TransactionStatus.Pending,
                PlacementStatus = TransactionStatus.Pending.ToString(),
                TransactionGroupStarted = true,
                HandledFailure = "Placement remains unconfirmed."
            };
            outcome.Closure = new GroupClosureResult(
                GroupClosureOperation.RollBack,
                TransactionStatus.RolledBack,
                false,
                null);

            AssertFailure(outcome, null,
                "Revit didn't confirm whether the text frame for \"Spec.docx\" was kept.",
                TransactionCommit.CheckTheModelBeforeContinuing,
                outcome.HandledFailure);
            Program.Assert(!outcome.GroupDisposedOpen,
                "A terminal closure status must mean the group operation ended it.");
            AssertEvidence(outcome, true);
        }

        internal static void TestConfirmedPlacementRollbackIgnoresGroupFailure()
        {
            PlacementOutcome outcome = new PlacementOutcome
            {
                PlacementCommitted = false,
                PlacementTransactionOpened = true,
                PlacementRollbackConfirmed = true,
                TransactionGroupStarted = true,
                PlacementFailureSentence = "Something went wrong while placing the frame."
            };
            outcome.Closure = new GroupClosureResult(
                GroupClosureOperation.RollBack,
                null,
                true,
                new InvalidOperationException("Group RollBack fault."));

            AssertFailure(outcome, "The placement was rolled back.",
                "The text frame was not placed.",
                outcome.PlacementFailureSentence,
                "The placement was rolled back.");
            Program.Assert(outcome.PlacementDiscardConfirmed && outcome.GroupDisposedOpen,
                "A confirmed tx1 rollback proves its discard even when group RollBack throws.");
            AssertEvidence(outcome, false);
        }

        internal static void TestPendingGroupClosureLeavesGroupOpen()
        {
            PlacementOutcome outcome = CreateRenderedOutcome();
            outcome.Rendered = true;
            outcome.RenderStatus = TransactionStatus.Committed.ToString();
            outcome.Closure = new GroupClosureResult(
                GroupClosureOperation.Assimilate,
                TransactionStatus.Pending,
                false,
                null);

            Program.Assert(outcome.GroupDisposedOpen,
                "Pending is not terminal, so disposing the group ends an open group.");
            AssertFailure(outcome, null,
                "Revit didn't confirm whether the text frame for \"Spec.docx\" was kept.",
                TransactionCommit.CheckTheModelBeforeContinuing,
                TransactionCommit.Describe(TransactionStatus.Pending));
            AssertEvidence(outcome, true);
        }

        internal static void TestRenderDisposeFatalBlocksAssimilation()
        {
            PlacementOutcome outcome = CreateRenderedOutcome();
            outcome.Rendered = false;
            outcome.RenderTransactionOpened = true;
            outcome.RenderRollbackConfirmed = true;
            outcome.RenderFatalRegeneration = true;
            outcome.FatalAfterLastConfirmedAbandon = true;
            outcome.HandledFailure = "Fatal during render transaction Dispose.";
            outcome.Closure = null;

            Program.Assert(!outcome.MayAssimilateGroup && outcome.RenderRollbackConfirmed,
                "A fatal after a confirmed render rollback must block assimilation without erasing the rollback fact.");
            AssertFailure(outcome, null,
                "Revit didn't confirm whether the text frame for \"Spec.docx\" was kept.",
                TransactionCommit.CheckTheModelBeforeContinuing,
                outcome.HandledFailure);
            AssertEvidence(outcome, false);
            Program.Assert(ReadEvidence().IndexOf("\"renderRollbackConfirmed\": true", StringComparison.Ordinal) >= 0,
                "The earlier confirmed render rollback must remain in evidence.");
        }

        internal static void TestFatalRenderBodyWithConfirmedAbandonAllowsAssimilation()
        {
            PlacementOutcome outcome = CreateRenderedOutcome();
            outcome.Rendered = false;
            outcome.RenderTransactionOpened = true;
            outcome.RenderFatalRegeneration = true;
            outcome.RenderRollbackConfirmed = true;
            outcome.FatalAfterLastConfirmedAbandon = false;

            Program.Assert(outcome.MayAssimilateGroup,
                "A confirmed abandon after a body fatal permits assimilation of the placement.");
            Program.Assert(outcome.PlacementKeptConfirmed,
                "Assimilating after the confirmed abandon keeps the placement confirmed.");
            AssertEvidence(outcome, false);
        }

        internal static void TestPlacementDisposeFatalKeepsConfirmedDiscard()
        {
            PlacementOutcome outcome = new PlacementOutcome
            {
                PlacementTransactionOpened = true,
                PlacementRollbackConfirmed = true,
                PlacementFatalRegeneration = true,
                TransactionGroupStarted = true,
                FatalAfterLastConfirmedAbandon = true,
                PlacementFailureSentence = "Something went wrong while placing the frame."
            };

            Program.Assert(outcome.PlacementDiscardConfirmed && !outcome.MayRollbackGroup,
                "A confirmed tx1 rollback remains a confirmed discard while a later fatal blocks group rollback.");
            AssertFailure(outcome, "Drafting View frame creation failed. Fatal during tx1 Dispose.",
                "The text frame was not placed.",
                outcome.PlacementFailureSentence,
                "Drafting View frame creation failed. Fatal during tx1 Dispose.");
            AssertEvidence(outcome, false);
        }

        internal static void TestTx1FatalWithoutConfirmedAbandonBlocksGroupRollback()
        {
            PlacementOutcome outcome = new PlacementOutcome
            {
                PlacementTransactionOpened = true,
                PlacementFatalRegeneration = true,
                PlacementRollbackConfirmed = false,
                TransactionGroupStarted = true,
                FatalAfterLastConfirmedAbandon = true,
                HandledFailure = "Fatal placement regeneration."
            };

            Program.Assert(!outcome.PlacementDiscardConfirmed && !outcome.MayRollbackGroup,
                "A tx1 fatal without confirmed abandon must leave both discard and group rollback unconfirmed.");
            AssertFailure(outcome, null,
                "Revit didn't confirm whether the text frame for \"Spec.docx\" was kept.",
                TransactionCommit.CheckTheModelBeforeContinuing,
                outcome.HandledFailure);
            AssertEvidence(outcome, false);
        }

        internal static void TestFrameAdviceAfterConfirmedRollback()
        {
            PlacementOutcome outcome = CreateRenderedOutcome();
            outcome.RenderTransactionOpened = true;
            outcome.RenderRollbackConfirmed = true;
            outcome.FrameProblemSentence = FrameTooSmallException.ExpectedTooSmall;
            outcome.HandledFailure = "synthetic too-small render";
            string nextStep;
            string details;
            string headline = outcome.BuildReport(Link, out nextStep, out details);
            Program.Assert(headline == "Placed a text frame for \"Spec.docx\", but its text is not shown yet." &&
                nextStep == "The text could not be drawn, so that part was undone. The frame stays on the sheet. Use Update Word Text to try again. " +
                    FrameTooSmallException.ExpectedTooSmall && details == "synthetic too-small render",
                "PO20 confirmed rollback did not include the frame advice after the unchanged placement guidance.");

            outcome.RenderRollbackConfirmed = false;
            outcome.Closure = null;
            AssertFailure(outcome, null,
                "Revit didn't confirm whether the text frame for \"Spec.docx\" was kept.",
                TransactionCommit.CheckTheModelBeforeContinuing,
                "synthetic too-small render");
        }

        internal static void TestKeptFrameAfterPreparationProblem()
        {
            PlacementOutcome outcome = CreateRenderedOutcome();
            outcome.RenderTransactionOpened = false;
            outcome.RenderPreparationFailed = true;
            FrameShapeUnreadableException problem = new FrameShapeUnreadableException(123L, "日本語ビュー");
            outcome.FrameProblemSentence = problem.UserSentence;
            outcome.HandledFailure = problem.Message;
            string expectedUser = String.Format(System.Globalization.CultureInfo.InvariantCulture,
                FrameShapeUnreadableException.UserFormatTemplate, 123L, "日本語ビュー");

            string nextStep;
            string details;
            string headline = outcome.BuildReport(Link, out nextStep, out details);
            Program.Assert(outcome.PlacementKeptConfirmed &&
                headline == "Placed a text frame for \"Spec.docx\", but its text is not shown yet." &&
                nextStep == expectedUser + " The frame stays on the sheet. After the fix, use Update Word Text to add the text. You don't need to place the frame again." &&
                details == LinkStateTextTests.UndisplayableError,
                "PO21 must keep the exact frame advice in T3a while filtering a non-English diagnostic through T6.");
        }

        internal static void TestKeptFrameAfterOtherPreparationFailure()
        {
            PlacementOutcome outcome = CreateRenderedOutcome();
            outcome.RenderTransactionOpened = false;
            outcome.RenderPreparationFailed = true;
            outcome.HandledFailure = "Preparation failed before the render transaction started.";

            string nextStep;
            string details;
            string headline = outcome.BuildReport(Link, out nextStep, out details);
            Program.Assert(headline == "Placed a text frame for \"Spec.docx\", but its text is not shown yet." &&
                nextStep == "Word Importer couldn't add the text to the frame. The frame stays on the sheet. Use Update Word Text to try again. You don't need to place the frame again." &&
                details == outcome.HandledFailure,
                "PO22 must show T3b and the ordinary preparation exception when a kept frame has no frame-specific advice.");
        }

        internal static void TestUnconfirmedGroupAfterPreparationFailure()
        {
            PlacementOutcome outcome = CreateRenderedOutcome();
            outcome.RenderTransactionOpened = false;
            outcome.RenderPreparationFailed = true;
            outcome.HandledFailure = "Preparation failed before group closure was confirmed.";
            outcome.Closure = null;

            AssertFailure(outcome, null,
                "Revit didn't confirm whether the text frame for \"Spec.docx\" was kept.",
                TransactionCommit.CheckTheModelBeforeContinuing,
                outcome.HandledFailure);
            Program.Assert(!outcome.PlacementKeptConfirmed,
                "PO23 must leave an unconfirmed group on PL-13 instead of showing T3.");
        }

        internal static void TestFatalPreparationBlocksAssimilation()
        {
            PlacementOutcome outcome = CreateRenderedOutcome();
            outcome.RenderTransactionOpened = false;
            outcome.RenderPreparationFailed = true;
            outcome.RenderFatalRegeneration = true;
            outcome.FatalAfterLastConfirmedAbandon = true;
            outcome.HandledFailure = "Fatal preparation regeneration.";

            Program.Assert(!outcome.MayAssimilateGroup,
                "PO24 fatal preparation must block group assimilation.");
            AssertFailure(outcome, null,
                "Revit didn't confirm whether the text frame for \"Spec.docx\" was kept.",
                TransactionCommit.CheckTheModelBeforeContinuing,
                outcome.HandledFailure);
        }

        internal static void TestSourceAndNonRenderAreNotPreparationFaults()
        {
            string nextStep;
            string details;
            PlacementOutcome unavailable = CreateRenderedOutcome();
            unavailable.RenderTransactionOpened = false;
            unavailable.SourceAccessClassification = SourceAccessState.Missing;
            unavailable.SourceDetail = "Source file is missing.";
            unavailable.RenderPreparationFailed = false;
            string headline = unavailable.BuildReport(Link, out nextStep, out details);
            Program.Assert(headline == "Placed a text frame for \"Spec.docx\", but its text is not shown yet." &&
                nextStep.IndexOf("The frame stays on the sheet.", StringComparison.Ordinal) >= 0 &&
                details.IndexOf("No render state was recorded.", StringComparison.Ordinal) >= 0,
                "PO25 source access problems must stay on the source-problem report path.");

            PlacementOutcome parseFailure = CreateRenderedOutcome();
            parseFailure.RenderTransactionOpened = false;
            parseFailure.SourceAccessClassification = SourceAccessState.Available;
            parseFailure.SourceParseFailure = true;
            parseFailure.SourceDetail = "The source document could not be parsed.";
            parseFailure.RenderPreparationFailed = false;
            headline = parseFailure.BuildReport(Link, out nextStep, out details);
            Program.Assert(headline == "Placed a text frame for \"Spec.docx\", but its text is not shown yet." &&
                nextStep.IndexOf("The frame stays on the sheet.", StringComparison.Ordinal) >= 0 &&
                details.IndexOf("No render state was recorded.", StringComparison.Ordinal) >= 0,
                "PO25 parse failure must stay on the source-problem report path.");

            PlacementOutcome notRendered = CreateRenderedOutcome();
            notRendered.RenderTransactionOpened = false;
            notRendered.RenderPreparationFailed = false;
            notRendered.PlanAction = RefreshPlanAction.Skip.ToString();
            notRendered.PlanResultCode = "The source is already current.";
            headline = notRendered.BuildReport(Link, out nextStep, out details);
            Program.Assert(headline == "Placed a text frame for \"Spec.docx\", but its text is not shown yet." &&
                nextStep == "Use Update Word Text." && details == notRendered.PlanResultCode,
                "PO25 a normal non-Render preparation result must keep the current report.");

            PlacementOutcome handledAfterPreparation = CreateRenderedOutcome();
            handledAfterPreparation.RenderTransactionOpened = false;
            handledAfterPreparation.RenderPreparationFailed = false;
            handledAfterPreparation.HandledFailure = String.Empty;
            headline = handledAfterPreparation.BuildReport(Link, out nextStep, out details);
            Program.Assert(headline == "Placed a text frame for \"Spec.docx\", but its text is not shown yet." &&
                nextStep == TransactionCommit.CheckTheModelBeforeContinuing && details == String.Empty,
                "PO25 Q4 must recognize the presence of an exception even when its message is empty.");

            handledAfterPreparation.HandledFailure = "Start failed";
            headline = handledAfterPreparation.BuildReport(Link, out nextStep, out details);
            Program.Assert(headline == "Placed a text frame for \"Spec.docx\", but its text is not shown yet." &&
                nextStep == TransactionCommit.CheckTheModelBeforeContinuing && details == "Start failed" &&
                headline.IndexOf("didn't confirm whether its text was saved", StringComparison.Ordinal) < 0,
                "PO25 Q4 must report a non-empty pre-start failure with H and the model-check sentence.");
        }

        private static PlacementOutcome CreateRenderedOutcome()
        {
            PlacementOutcome outcome = new PlacementOutcome
            {
                PlacementCommitted = true,
                TransactionGroupStarted = true,
                RenderTransactionOpened = true,
                SourceAccessClassification = SourceAccessState.Available,
                PlacedParagraphCount = 1,
                RenderedFrameCount = 1,
                SuppressedWarnings = new string[0]
            };
            outcome.Closure = new GroupClosureResult(
                GroupClosureOperation.Assimilate,
                TransactionStatus.Committed,
                false,
                null);
            return outcome;
        }

        private static void AssertFailure(
            PlacementOutcome outcome,
            string failure,
            string expectedHeadline,
            string expectedNextStep,
            string expectedDetails)
        {
            string nextStep;
            string details;
            string headline = outcome.BuildFailureDialog(Link, failure, out nextStep, out details);
            Program.Assert(headline == expectedHeadline, "Failure headline differs. Actual: " + headline);
            Program.Assert(nextStep == expectedNextStep, "Failure next step differs. Actual: " + nextStep);
            Program.Assert(details == LinkStateText.ExceptionText(expectedDetails),
                "Failure details differ. Actual: " + details);
        }

        private static void AssertEvidence(PlacementOutcome outcome, bool renderStatusCameFromCommit)
        {
            string path = Phase1ArtifactWriter.GetPath("RWP_V11_CR001_PlaceRender.last.json");
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            PlaceRenderEvidence.TryWrite(Link, outcome);
            Program.Assert(File.Exists(path), "PlaceRenderEvidence did not write its existing artifact file.");
            string json = File.ReadAllText(path);
            string[] fields = new string[]
            {
                "contract", "executedUtc", "result", "linkGuid", "placementStatus", "placementCommitted",
                "groupClosure", "renderTransactionOpened", "renderStatus", "rendered", "planAction",
                "planResultCode", "sourceAccess", "sourceParseFailure", "reCorrectionApplied", "pickedPoint",
                "outlineTopLeftBeforeCorrection", "outlineTopLeftAfterCorrection",
                "outlineTopLeftAfterRenderInTransaction", "outlineTopLeftAfterReCorrection",
                "outlineTopLeftAfterCommit", "placedParagraphCount", "overflowParagraphCount", "handledFailure",
                "suppressedWarningScope", "suppressedWarnings", "renderRollbackConfirmed",
                "renderFatalRegeneration", "groupClosureStatus", "groupDisposedOpen"
            };
            foreach (string field in fields)
            {
                Program.Assert(json.IndexOf("\"" + field + "\":", StringComparison.Ordinal) >= 0,
                    "Evidence is missing the field " + field + ".");
            }

            Program.Assert(json.IndexOf("\"contract\": \"RWP v1.1 CR-001 Place with chained render\"", StringComparison.Ordinal) >= 0,
                "Evidence contract string changed.");
            Program.Assert(Path.GetFileName(path) == "RWP_V11_CR001_PlaceRender.last.json",
                "Evidence file name changed.");
            Program.Assert(json.IndexOf("\"linkGuid\": \"" + Link.LinkGuid.ToString("D") + "\"", StringComparison.Ordinal) >= 0,
                "Evidence link identity changed.");
            Program.Assert(json.IndexOf("\"renderStatus\": \"" + (outcome.RenderStatus ?? String.Empty) + "\"", StringComparison.Ordinal) >= 0,
                "Evidence renderStatus does not match the supplied commit observation.");
            AssertJsonValue(json, "renderStatus", "\"" + (outcome.RenderStatus ?? String.Empty) + "\"");
            AssertJsonValue(json, "renderRollbackConfirmed", outcome.RenderRollbackConfirmed.ToString().ToLowerInvariant());
            AssertJsonValue(json, "renderFatalRegeneration", outcome.RenderFatalRegeneration.ToString().ToLowerInvariant());
            AssertJsonValue(json, "groupClosure", "\"" + outcome.GroupClosure + "\"");
            AssertJsonValue(json, "groupClosureStatus", "\"" + outcome.GroupClosureStatus + "\"");
            AssertJsonValue(json, "groupDisposedOpen", outcome.GroupDisposedOpen.ToString().ToLowerInvariant());
            AssertJsonValue(json, "placementCommitted", outcome.PlacementCommitted.ToString().ToLowerInvariant());
            AssertJsonValue(json, "rendered", outcome.Rendered.ToString().ToLowerInvariant());
            Program.Assert(outcome.RenderStatus != TransactionStatus.RolledBack.ToString() || renderStatusCameFromCommit,
                "RolledBack renderStatus must be supplied from a Commit status.");
            if (outcome.SuppressedWarnings != null && outcome.SuppressedWarnings.Count > 0)
            {
                Program.Assert(json.IndexOf("\"suppressedWarnings\": [" + Environment.NewLine +
                    "    \"Suppressed warning A.\"," + Environment.NewLine +
                    "    \"Suppressed warning B.\"" + Environment.NewLine + "  ]", StringComparison.Ordinal) >= 0,
                    "Failed evidence must list exactly the warnings captured before failure.");
            }
        }

        private static void AssertJsonValue(string json, string field, string expectedValue)
        {
            Program.Assert(json.IndexOf("\"" + field + "\": " + expectedValue, StringComparison.Ordinal) >= 0,
                "Evidence value differs for " + field + ". Expected: " + expectedValue);
        }

        private static string ReadEvidence()
        {
            return File.ReadAllText(Phase1ArtifactWriter.GetPath("RWP_V11_CR001_PlaceRender.last.json"));
        }
    }
}
