using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.DB.ExtensibleStorage;
using RevitWordImporter.Core;
using RevitWordImporter.Revit;

namespace RwpB01EvidenceTests
{
    internal static class Program
    {
        private static readonly Guid LinkGuid =
            new Guid("F0F1F2F3-F4F5-46F7-88F9-FAFBFCFDFEFF");
        private static readonly string[] CaseNames =
        {
            "B01-S01", "B01-S02", "B01-S03", "B01-S04", "B01-S05",
            "B01-S06", "B01-S07", "B01-S08", "B01-S09", "B01-S10",
            "B01-S11",
            "B01-RF01", "B01-RF02", "B01-RF03", "B01-RF04", "B01-RF05",
            "B01-RF06", "B01-RF07", "B01-RF08", "B01-RF09", "B01-RF10",
            "B01-RF11", "B01-RF12",
            "B01-RF13", "B01-RF14", "B01-RF15", "B01-RF16", "B01-RF17",
            "B01-RF18", "B01-RF19", "B01-RF20", "B01-RF21",
            "B01-TC01", "B01-TC02", "B01-TC03", "B01-TC04", "B01-TC05",
            "B01-TC06", "B01-TC07", "B01-TC08", "B01-TC09", "B01-TC10",
            "B01-TC11", "B01-TC12", "B01-TC13", "B01-TC14", "B01-TC15",
            "B01-TC21", "B01-TC22", "B01-TC23", "B01-TC24", "B01-TC25",
            "B01-TC26", "B01-TC27", "B01-TC28", "B01-TC29",
            "B01-PO01", "B01-PO02", "B01-PO03", "B01-PO04", "B01-PO05",
            "B01-PO06", "B01-PO07", "B01-PO08", "B01-PO09", "B01-PO10",
            "B01-PO11", "B01-PO12", "B01-PO13", "B01-PO14", "B01-PO15",
            "B01-PO16", "B01-PO17", "B01-PO18", "B01-PO19", "B01-PO20",
            "B01-PO21", "B01-PO22", "B01-PO23", "B01-PO24", "B01-PO25",
            "B01-PP01", "B01-PP02", "B01-PP03", "B01-PP04", "B01-PP05", "B01-PP06",
            "B01-TC16", "B01-TC17", "B01-TC18", "B01-TC19",
            "B01-LC01", "B01-LC02", "B01-LC03", "B01-LC04", "B01-LC05",
            "B01-LC06",
            "B01-RS01", "B01-RS02", "B01-RS03", "B01-RS04",
            "B01-RS05", "B01-AW01", "B01-RO01", "B01-RO02", "B01-RO03",
            "B01-RS11", "B01-RS12", "B01-RS13", "B01-RS14", "B01-RS15",
            "B01-RS16", "B01-RS17", "B01-RS18", "B01-RS19", "B01-RS20", "B01-RS21",
            "B01-RS22", "B01-RS23", "B01-RS24", "B01-RS25", "B01-RS26",
            "B01-RS27", "B01-RS28", "B01-RS29", "B01-RS30", "B01-RS31",
            "B01-B29-01", "B01-B29-02", "B01-B29-03", "B01-B29-04",
            "B01-B29-05", "B01-B29-06", "B01-B29-07",
            "B01-EJ01", "B01-EJ02", "B01-EJ03", "B01-EJ04", "B01-EJ05",
            "B01-EJ06", "B01-EJ07", "B01-EJ08", "B01-EJ09", "B01-UI15", "B01-UI16"
        };

        private static string _repoRoot;
        private static readonly IList<string> _passed = new List<string>();
        private static readonly IList<string> _failed = new List<string>();

        internal sealed class TestContext
        {
            public Document Document { get; set; }
            public DataStorage Storage { get; set; }
            public Guid Link { get; set; }
        }

        private static int Main(string[] args)
        {
            _repoRoot = args.Length == 0 ? Directory.GetCurrentDirectory() : args[0];
            Console.WriteLine("RWP B-01 development evidence tests");
            Console.WriteLine("Production sources: EvidenceOutcomePolicy, OperationEvidenceReceiptRepository, OperationEvidenceSession, OperationEvidenceJournal, Phase1ArtifactWriter, TransactionCommit, PlacementOutcome, ChainedRenderFailurePreprocessor, FrameReflowUpdater, RefreshCommands, LinkLifecycleService, WorksharingSafetyGate");
            Console.WriteLine("Test adapters: Revit API stubs and same-name collaborator stand-ins only; no Product fault hook or Revit runtime");

            Run("B01-S01", TestS01DocumentAndTokenCorrelation);
            Run("B01-S02", TestS02CommitObservation);
            Run("B01-S03", TestS03DuplicateGapAndUndo);
            Run("B01-S04", TestS04SequentialRingAndJournal);
            Run("B01-S05", TestS05SyntheticOverflow);
            Run("B01-S06", TestS06CommitThenGroupRollback);
            Run("B01-S07", TestS07FailureAndReceiptIOIsolation);
            Run("B01-S08", TestS08DocumentLifecycleIsolation);
            Run("B01-S09", TestS09JournalAtomicityAndIdentity);
            Run("B01-S10", TestS10LegacyAndCorruptReceiptFailClosed);
            Run("B01-S11", TestS11UnknownBusinessOutcomeIsNotSuccess);
            Run("B01-RF01", FrameReflowFailureTests.TestRenderFatalReachesRevitWithoutDocumentAccess);
            Run("B01-RF02", FrameReflowFailureTests.TestRecoveryFatalIsNotConvertedToRestoreResult);
            Run("B01-RF03", FrameReflowFailureTests.TestRollbackFailureKeepsOriginalFatal);
            Run("B01-RF04", FrameReflowFailureTests.TestFatalFromOrdinaryRollbackPropagates);
            Run("B01-RF05", FrameReflowFailureTests.TestFatalStopsRemainingLinks);
            Run("B01-RF06", FrameReflowFailureTests.TestFatalAttemptIsNotPromotedByLaterTransactionEvents);
            Run("B01-RF07", FrameReflowFailureTests.TestFatalAttemptIsClosedOnlyByDocumentCloseOrShutdown);
            Run("B01-RF08", FrameReflowFailureTests.TestFatalLeavesOtherEvidenceStateUntouched);
            Run("B01-RF09", FrameReflowFailureTests.TestOrdinaryFailureKeepsRecoveryEvidenceAndNextLink);
            Run("B01-RF10", FrameReflowFailureTests.TestSuccessfulReflowKeepsReceiptCommitOrderAndOutcomeAxes);
            Run("B01-RF11", FrameReflowFailureTests.TestFatalReleasesReentryKey);
            Run("B01-RF12", FrameReflowFailureTests.TestEntryRegenerateFatalAbandonsRender);
            Run("B01-RF13", FrameReflowFailureTests.TestReceiptFatalFailuresReachRevitWithoutFurtherAccess);
            Run("B01-RF14", FrameReflowFailureTests.TestNamedFrameRestoredWarning);
            Run("B01-RF15", FrameReflowFailureTests.TestNamedFrameIncompleteWarning);
            Run("B01-RF16", FrameReflowFailureTests.TestUnnamedOrForeignFrameWarning);
            Run("B01-RF17", FrameReflowFailureTests.TestRegisteredReflowWording);
            Run("B01-RF18", FrameReflowFailureTests.TestMissingLinkWithSession);
            Run("B01-RF19", FrameReflowFailureTests.TestMissingLinkWithoutSession);
            Run("B01-RF20", FrameReflowFailureTests.TestMissingLinkAllowsNextLink);
            Run("B01-RF21", FrameReflowFailureTests.TestLinkListFaultIsNotMissing);
            Run("B01-TC23", TransactionCommitCleanupTests.TestFatalAbandonmentReturnsOnlyObservedRollback);
            Run("B01-TC24", TransactionCommitCleanupTests.TestFatalAbandonmentSwallowsRollbackFault);
            Run("B01-TC25", TransactionCommitCleanupTests.TestGroupDisposeSuppressesAfterFatalOrObservedClosure);
            Run("B01-TC29", TransactionCommitCleanupTests.TestFatalTransactionDisposeIsReportedAfterFatalCleanup);
            Run("B01-TC26", TransactionCommitCleanupTests.TestGroupClosureCapturesStatusAndOrdinaryFaultOnce);
            Run("B01-TC27", TransactionCommitCleanupTests.TestGroupClosureCapturesFatalFault);
            Run("B01-TC28", TransactionCommitCleanupTests.TestGroupClosureConfirmedClassification);
            Run("B01-PO01", PlacementOutcomeTests.TestCommittedRenderAndAssimilation);
            Run("B01-PO02", PlacementOutcomeTests.TestRolledBackRenderAndAssimilation);
            Run("B01-PO03", PlacementOutcomeTests.TestPendingRenderDoesNotCloseGroup);
            Run("B01-PO04", PlacementOutcomeTests.TestOrdinaryRenderFailureWithUnconfirmedRollback);
            Run("B01-PO05", PlacementOutcomeTests.TestFatalRenderWithConfirmedRollback);
            Run("B01-PO06", PlacementOutcomeTests.TestFatalRenderWithUnconfirmedRollback);
            Run("B01-PO07", PlacementOutcomeTests.TestAssimilateExceptionUsesCapturedDetails);
            Run("B01-PO08", PlacementOutcomeTests.TestAssimilateUnexpectedStatusUsesStatusDescription);
            Run("B01-PO09", PlacementOutcomeTests.TestSourceProblemWithoutRenderTransaction);
            Run("B01-PO10", PlacementOutcomeTests.TestPlacementFailureDialog);
            Run("B01-PO11", PlacementOutcomeTests.TestUnconfirmedPlacementDiscardUsesCautionDialog);
            Run("B01-PO12", PlacementOutcomeTests.TestFatalGroupClosureUsesCapturedFailure);
            Run("B01-PO13", PlacementOutcomeTests.TestTerminalGroupStatusEndsGroup);
            Run("B01-PO14", PlacementOutcomeTests.TestConfirmedPlacementRollbackIgnoresGroupFailure);
            Run("B01-PO15", PlacementOutcomeTests.TestPendingGroupClosureLeavesGroupOpen);
            Run("B01-PO16", PlacementOutcomeTests.TestRenderDisposeFatalBlocksAssimilation);
            Run("B01-PO17", PlacementOutcomeTests.TestFatalRenderBodyWithConfirmedAbandonAllowsAssimilation);
            Run("B01-PO18", PlacementOutcomeTests.TestPlacementDisposeFatalKeepsConfirmedDiscard);
            Run("B01-PO19", PlacementOutcomeTests.TestTx1FatalWithoutConfirmedAbandonBlocksGroupRollback);
            Run("B01-PO20", PlacementOutcomeTests.TestFrameAdviceAfterConfirmedRollback);
            Run("B01-PO21", PlacementOutcomeTests.TestKeptFrameAfterPreparationProblem);
            Run("B01-PO22", PlacementOutcomeTests.TestKeptFrameAfterOtherPreparationFailure);
            Run("B01-PO23", PlacementOutcomeTests.TestUnconfirmedGroupAfterPreparationFailure);
            Run("B01-PO24", PlacementOutcomeTests.TestFatalPreparationBlocksAssimilation);
            Run("B01-PO25", PlacementOutcomeTests.TestSourceAndNonRenderAreNotPreparationFaults);
            Run("B01-PP01", ChainedRenderFailurePreprocessorTests.TestPlaceDeletesWarning);
            Run("B01-PP02", ChainedRenderFailurePreprocessorTests.TestTextStyleKeepsWarning);
            Run("B01-PP03", ChainedRenderFailurePreprocessorTests.TestPlaceRollsBackForError);
            Run("B01-PP04", ChainedRenderFailurePreprocessorTests.TestTextStyleRollsBackForError);
            Run("B01-PP05", ChainedRenderFailurePreprocessorTests.TestPlaceDefersDocumentCorruption);
            Run("B01-PP06", ChainedRenderFailurePreprocessorTests.TestTextStyleDefersDocumentCorruption);
            Run("B01-PP07", ChainedRenderFailurePreprocessorTests.TestKnownRefusals);
            Run("B01-PP08", ChainedRenderFailurePreprocessorTests.TestAdvisory);
            Run("B01-PP09", ChainedRenderFailurePreprocessorTests.TestVeto);
            Run("B01-PP10", ChainedRenderFailurePreprocessorTests.TestRepeatedFailures);
            Run("B01-PP11", RefreshOutcomeTests.TestLinkConflict);
            Run("B01-PP12", RefreshOutcomeTests.TestRebuildConflict);
            Run("B01-PP13", RefreshOutcomeTests.TestContention);
            Run("B01-PP14", RefreshOutcomeTests.TestStyleConflict);
            Run("B01-PP15", RefreshOutcomeTests.TestPlaceConflict);
            Run("B01-PP16", RefreshOutcomeTests.TestPlaceUnconfirmed);
            Run("B01-PP17", RefreshOutcomeTests.TestUpdateConflict);
            Run("B01-PP18", RefreshOutcomeTests.TestFailedCommitCleanup);
            Run("B01-PP19", RefreshOutcomeTests.TestFatalConflict);
            Run("B01-PP20", RefreshOutcomeTests.TestStandaloneHandlers);
            Run("B01-PP21", RefreshOutcomeTests.TestUnsafeUpdate);
            Run("B01-PP22", RefreshOutcomeTests.TestCauseSurvivesRollback);
            Run("B01-PP23", RefreshOutcomeTests.TestLocalizedFailures);
            Run("B01-B29-01", FrameReflowFailureTests.TestWarningsAreNotPostedOnSuccess);
            Run("B01-B29-02", FrameReflowFailureTests.TestRestoredWarningUsesTheLinkFrameIds);
            Run("B01-B29-03", FrameReflowFailureTests.TestIncompleteRestoreWarningIsPosted);
            Run("B01-B29-04", FrameReflowFailureTests.TestNoWarningWhenCleanupStopsRemainingLinks);
            Run("B01-B29-05", FrameReflowFailureTests.TestNoWarningOrDocumentAccessAfterFatalRegeneration);
            Run("B01-B29-06", FrameReflowFailureTests.TestConstructorDoesNotRegisterExistingFailureIds);
            Run("B01-B29-07", FrameReflowFailureTests.TestNoWarningWhenFailureDefinitionIsNotRegistered);
            Run("B01-TC01", TestTC01TransactionCommitStatusesBecomeTypedOutcomes);
            Run("B01-TC02", TestTC02SubTransactionNeverClaimsDiscard);
            Run("B01-TC03", TestTC03ClassificationTableAndOrdinaryRollBackGuard);
            Run("B01-TC04", FrameReflowFailureTests.TestUnconfirmedRenderCommitTakesOrdinaryFailurePath);
            Run("B01-TC05", FrameReflowFailureTests.TestFailingOrdinaryCleanupKeepsOriginalFailure);
            Run("B01-TC06", TestTC06ReceiptRepositoryCommitOutcomesAndCleanup);
            Run("B01-TC07", FrameReflowFailureTests.TestRenderRollbackThatChangedNothingBlocksRecovery);
            Run("B01-TC08", FrameReflowFailureTests.TestUnconfirmedRenderCommitIsAnIncompleteRestore);
            Run("B01-TC09", FrameReflowFailureTests.TestRolledBackRenderCommitStillRestoresGeometry);
            Run("B01-TC10", FrameReflowFailureTests.TestFailureBeforeRenderStartStillRestoresGeometry);
            Run("B01-TC11", TestTC11TransactionRollBackConfirmedDiscards);
            Run("B01-TC12", TestTC12TransactionRollBackNotConfirmed);
            Run("B01-TC13", TestTC13TransactionCleanupLetsFatalRegenerationThrough);
            Run("B01-TC14", TestTC14NotConfirmedAfterFailureKeepsTheFailure);
            Run("B01-TC15", TestTC15SubTransactionRollBackStatusDecidesTheDiscard);
            Run("B01-TC16", FrameReflowFailureTests.TestUnconfirmedRollBackStatusKeepsRecoveryClosed);
            Run("B01-TC17", FrameReflowFailureTests.TestUnconfirmedRenderCleanupStopsRemainingLinks);
            Run("B01-TC18", FrameReflowFailureTests.TestUnconfirmedRecoveryCleanupStopsRemainingLinks);
            Run("B01-TC19", FrameReflowFailureTests.TestConfirmedDiscardLetsTheNextLinkRun);
            Run("B01-TC20", FrameReflowFailureTests.TestRestoredLinkCanRenderOnLaterExecuteControlFlowOnly);
            Run("B01-TC21", FrameReflowFailureTests.TestReadBackFailureIsReportedAsIncomplete);
            Run("B01-TC22", FrameReflowFailureTests.TestReadBackRunsBetweenRecoveryRegenerateAndCommit);
            Run("B01-LC01", LifecycleOutcomeTests.TestCommitRolledBackReportsADiscardedOutcome);
            Run("B01-LC02", LifecycleOutcomeTests.TestUnconfirmedCommitIsNotReportedAsDiscarded);
            Run("B01-LC03", LifecycleOutcomeTests.TestUnconfirmedRollBackAfterFailureIsNotReportedAsNothingCommitted);
            Run("B01-LC04", LifecycleOutcomeTests.TestFailingCleanupAfterFailureKeepsTheOriginalFailureInside);
            Run("B01-LC05", LifecycleOutcomeTests.TestConfirmedRollBackRethrowsTheOriginalFailureUnchanged);
            Run("B01-LC06", LifecycleOutcomeTests.TestFatalRegenerationFromRollBackReachesTheCaller);
            Run("B01-LC07", LifecycleOutcomeTests.TestFatalMutationRegenerationUsesFatalCleanup);
            Run("B01-Gate-ModelGate", RefreshOutcomeTests.TestModelGate);
            Run("B01-Gate-LocalPaths", RefreshOutcomeTests.TestLocalPaths);
            Run("B01-Gate-GateExceptions", RefreshOutcomeTests.TestGateExceptions);
            Run("B01-Gate-CommandsWithoutSheet", RefreshOutcomeTests.TestCommandsWithoutSheet);
            Run("B01-Gate-BlockedCommands", RefreshOutcomeTests.TestBlockedCommands);
            Run("B01-Gate-BlockedRefresh", RefreshOutcomeTests.TestBlockedRefresh);
            Run("B01-Gate-LifecycleAndAutomatic", RefreshOutcomeTests.TestLifecycleAndAutomatic);
            Run("B01-Gate-RibbonRefusals", RefreshOutcomeTests.TestRibbonRefusals);
            Run("B01-Gate-RibbonUpdates", RefreshOutcomeTests.TestRibbonUpdates);
            Run("B01-Reminder-Once", FrameReflowFailureTests.TestReminderIsShownOnce);
            Run("B01-Reminder-Cancelled", FrameReflowFailureTests.TestCancelledReminderIsShownAgain);
            Run("B01-Reminder-NotShown", FrameReflowFailureTests.TestReminderIsNotShown);
            Run("B01-Reminder-CentralChanges", FrameReflowFailureTests.TestReminderIsNotShownForCentralChanges);
            Run("B01-Reminder-Failed", FrameReflowFailureTests.TestFailedReminderIsShownLater);
            Run("B01-RS-Shared-Render", RefreshOutcomeTests.TestSharedRender);
            Run("B01-RS-Shared-Skip", RefreshOutcomeTests.TestSharedSkip);
            Run("B01-RS-Shared-Refusals", RefreshOutcomeTests.TestSharedRefusals);
            Run("B01-RS-Shared-Pending", () => RefreshOutcomeTests.TestSharedStop(false, false));
            Run("B01-RS-Shared-SkipStop", () => RefreshOutcomeTests.TestSharedStop(false, true));
            Run("B01-RS-Shared-RenderStop", () => RefreshOutcomeTests.TestSharedStop(true, false));
            Run("B01-RS-Shared-ReadFailure", RefreshOutcomeTests.TestSharedReadFailure);
            Run("B01-RS-Shared-Recheck", RefreshOutcomeTests.TestSharedRecheck);
            Run("B01-RS-AfterCommit", RefreshOutcomeTests.TestFailureAfterCommit);
            Run("B01-RS-Shared-WriterFailure", RefreshOutcomeTests.TestSharedWriterFailure);
            Run("B01-RS-Shared-StartAndCleanup", RefreshOutcomeTests.TestSharedStartAndCleanup);
            Run("B01-RS01", RefreshOutcomeTests.TestUnconfirmedRenderCommitStopsTheBatch);
            Run("B01-RS06", RefreshOutcomeTests.TestFatalRenderCommitStopsWithoutFurtherDocumentAccess);
            Run("B01-RS07", RefreshOutcomeTests.TestFatalRefreshOrigins);
            Run("B01-RS08", RefreshOutcomeTests.TestFatalSecondLinkKeepsCommittedBatchResult);
            Run("B01-RS09", RefreshOutcomeTests.TestPendingRenderCommitDoesNotReadAfterLink);
            Run("B01-RS-T6", () => RefreshOutcomeTests.TestChangedSourceDialog(false, true));
            Run("B01-RS-T6-Batch", () => RefreshOutcomeTests.TestChangedSourceDialog(true, true));
            Run("B01-RS-T6-NoRecord", () => RefreshOutcomeTests.TestChangedSourceDialog(true, false));
            Run("B01-RS-Source", RefreshOutcomeTests.TestSourceFailureDialogs);
            Run("B01-RS-Source-Unconfirmed", RefreshOutcomeTests.TestUnconfirmedSourceRollback);
            Run("B01-PO-Source", PlacementOutcomeTests.TestSourceRecheck);
            Run("B01-UI-Source", LinkStateTextTests.SourceRecheckDialogs);
            Run("B01-RS-T6-Skip", RefreshOutcomeTests.TestSkippedRefreshDoesNotRecheckSource);
            Run("B01-RS-T9", RefreshOutcomeTests.TestUnidentifiedTextRecordsFailure);
            Run("B01-RS10", RefreshOutcomeTests.TestOrdinaryStartFailureKeepsStartedEvidenceFlag);
            Run("B01-RS02", RefreshOutcomeTests.TestUnconfirmedAuditCommitStopsTheBatch);
            Run("B01-RS03", RefreshOutcomeTests.TestRolledBackRenderIsRecordedAndTheBatchContinues);
            Run("B01-RS04", RefreshOutcomeTests.TestEvidenceWriteFailureDoesNotClaimACommit);
            Run("B01-RS05", RefreshOutcomeTests.TestJsonFailureKeepsResolvedIntendedPath);
            Run("B01-RS11", RefreshOutcomeTests.TestOverflowIsReportedForEachFileInBatch);
            Run("B01-RS12", RefreshOutcomeTests.TestP7SourceProblemSaysTextWasNotChanged);
            Run("B01-RS13", RefreshOutcomeTests.TestP7NoFramesSaysTextWasNotChanged);
            Run("B01-RS14", RefreshOutcomeTests.TestP7StaticCheckFailureSaysTextWasNotChanged);
            Run("B01-RS15", RefreshOutcomeTests.TestP7ConfirmedRenderRollbackSaysThatPartWasUndone);
            Run("B01-RS16", RefreshOutcomeTests.TestP7UnconfirmedRenderRollbackDoesNotClaimUnchangedText);
            Run("B01-RS17", RefreshOutcomeTests.TestP8aAndP8bUseDifferentCertaintyWording);
            Run("B01-RS18", RefreshOutcomeTests.TestP7EvidenceWriteFailureKeepsAuditFacts);
            Run("B01-RS19", RefreshOutcomeTests.TestRefreshEvidenceJsonMatchesExistingFormat);
            Run("B01-RS20", RefreshOutcomeTests.TestP7RenderExceptionRecordsRollbackConfirmation);
            Run("B01-RS21", RefreshOutcomeTests.TestBatchHeadlinesForUnupdatedFiles);
            Run("B01-RS22", RefreshOutcomeTests.TestUnknownAssignmentAfterPrepareFault);
            Run("B01-RS23", RefreshOutcomeTests.TestKnownAssignmentsStayDistinct);
            Run("B01-RS24", RefreshOutcomeTests.TestDetailsShowDistinctReasonAndError);
            Run("B01-RS25", RefreshOutcomeTests.TestDetailsFilterBeforeDeduplication);
            Run("B01-RS26", RefreshOutcomeTests.TestRecordedRollbackFrameWording);
            Run("B01-RS27", RefreshOutcomeTests.TestOrdinaryFailurePrecedence);
            Run("B01-RS28", RefreshOutcomeTests.TestPreparationFrameAuditMatrix);
            Run("B01-RS29", RefreshOutcomeTests.TestUnconfirmedPreemptsRecovery);
            Run("B01-RS30", RefreshOutcomeTests.TestUnrecordedBatchFrameRepresentative);
            Run("B01-RS31", RefreshOutcomeTests.TestConfirmedRollbackWithoutAudit);
            Run("B01-RO01", RefreshOutcomeTests.TestRenderAndRecordEntryOrder);
            Run("B01-RO02", RefreshOutcomeTests.TestRenderAndRecordEntrySkipsCallbackOnRenderFailure);
            Run("B01-RO03", RefreshOutcomeTests.TestRenderAndRecordEntryPreservesCallbackFailure);
            Run("B01-BL01", FrameReflowFailureTests.TestSuccessfulReflowRecordsBaselineThroughRealEntry);
            Run("B01-BL02", LifecycleOutcomeTests.TestLifecycleRenderRecordsBaselineThroughRealEntry);
            Run("B01-ResolutionRefresh", RefreshOutcomeTests.TestUnresolvedLinkHasNoAuditAndBatchContinues);
            Run("B01-BL03", LifecycleOutcomeTests.TestUnresolvedLinkStopsBeforeTransaction);
            Run("B01-AW01", TestAW01NonThrowingArtifactWrite);
            Run("B01-UI01", LinkStateTextTests.StatusUsesPlannerPrecedence);
            Run("B01-UI02", LinkStateTextTests.SourceProblemsUseTypedStates);
            Run("B01-UI03", LinkStateTextTests.OverflowAndPlacementTextUseCounts);
            Run("B01-UI11", LinkStateTextTests.DeleteConfirmationUsesCounts);
            Run("B01-UI12", LinkStateTextTests.StyleFrameFailureWording);
            Run("B01-UI13", LinkStateTextTests.RebuildFrameFailureWording);
            Run("B01-UI14", TestFrameSentenceSourceContract);
            Run("B01-UI15", LinkStateTextTests.FrameIdentityAndAdvice);
            Run("B01-UI10", LinkStateTextTests.ExceptionTextIsEnglishOnly);
            Run("B01-UI16", LinkStateTextTests.ArtifactErrorUsesDisplayFallback);
            Run("B01-UI04", LinkStateTextTests.FileDisplayUsesApprovedForms);
            Run("B01-UI08", LinkStateTextTests.ManageLinksDisplayUsesApprovedFormats);
            Run("B01-UI05", LinkStateTextTests.ProductDialogOverloadSeparatesContent);
            Run("B01-UI06", LinkStateTextTests.ArtifactWriteUserTextTracksWriteOutcome);
            Run("B01-UI07", LinkStateTextTests.FrameViewNamesFollowProjectRules);
            Run("B01-EJ01", TestEvidenceJsonTab);
            Run("B01-EJ02", TestEvidenceJsonBackspace);
            Run("B01-EJ03", TestEvidenceJsonFormFeed);
            Run("B01-EJ04", TestEvidenceJsonOtherControl);
            Run("B01-EJ05", TestEvidenceJsonQuoteAndBackslash);
            Run("B01-EJ06", TestEvidenceJsonCrLf);
            Run("B01-EJ07", TestEvidenceJsonNull);
            Run("B01-EJ08", TestEvidenceJsonNonAscii);
            Run("B01-EJ09", TestRefreshEvidenceControlCharacters);
            Run("B01-UI09", DialogWordingTests.AllRecordedDialogsFollowR3);

            Console.WriteLine("RESULT passed={0} failed={1}", _passed.Count, _failed.Count);
            foreach (string failure in _failed)
            {
                Console.WriteLine("FAILURE " + failure);
            }

            return _failed.Count == 0 ? 0 : 1;
        }

        private static void Run(string name, Action test)
        {
            try
            {
                ManagedFrameRepository.ResetForTests();
                test();
                _passed.Add(name);
                Console.WriteLine("PASS " + name);
            }
            catch (Exception exception)
            {
                _failed.Add(name + ": " + exception.Message);
                Console.WriteLine("FAIL " + name + ": " + exception);
            }
        }

        private static void TestEvidenceJsonTab()
        {
            Assert(EvidenceJson.Escape("a\tb") == "a\\tb", "tab was not escaped");
        }

        private static void TestEvidenceJsonBackspace()
        {
            Assert(EvidenceJson.Escape("a\bb") == "a\\bb", "backspace was not escaped");
        }

        private static void TestEvidenceJsonFormFeed()
        {
            Assert(EvidenceJson.Escape("a\fb") == "a\\fb", "form feed was not escaped");
        }

        private static void TestEvidenceJsonOtherControl()
        {
            Assert(EvidenceJson.Escape("a" + (char)0x01 + "b") == "a\\u0001b", "control character was not escaped as lowercase unicode");
        }

        private static void TestEvidenceJsonQuoteAndBackslash()
        {
            Assert(EvidenceJson.Escape("a\"\\b") == "a\\\"\\\\b", "quote or backslash was not escaped");
        }

        private static void TestEvidenceJsonCrLf()
        {
            Assert(EvidenceJson.Escape("a\r\nb") == "a\\r\\nb", "CRLF was not escaped");
        }

        private static void TestEvidenceJsonNull()
        {
            Assert(EvidenceJson.Escape(null) == String.Empty, "null did not become an empty string");
        }

        private static void TestEvidenceJsonNonAscii()
        {
            Assert(EvidenceJson.Escape("caf\u00e9") == "caf\u00e9", "non-ASCII character was changed");
        }

        private static void TestRefreshEvidenceControlCharacters()
        {
            RefreshBatch batch = new RefreshBatch
            {
                Operation = "test",
                ExecutedUtc = "2026-01-01T00:00:00Z",
                SheetNumber = "1",
                Links = new List<LinkRefreshResult>
                {
                    new LinkRefreshResult
                    {
                        LinkGuid = Guid.NewGuid(),
                        Action = RefreshPlanAction.Blocked,
                        ResultCode = "Failed",
                        Reason = "reason\tvalue",
                        Error = "error\tvalue"
                    }
                }
            };
            string json = RefreshEvidence.BuildJson(batch);
            bool inString = false;
            bool escaped = false;
            foreach (char character in json)
            {
                if (inString && character < 0x20)
                {
                    Assert(false, "RefreshEvidence emitted a raw control character inside a JSON string");
                }

                if (inString && escaped)
                {
                    escaped = false;
                }
                else if (inString && character == '\\')
                {
                    escaped = true;
                }
                else if (character == '"')
                {
                    inString = !inString;
                }
            }
            Assert(json.Contains("reason\\tvalue") && json.Contains("error\\tvalue"),
                "RefreshEvidence did not escape tabbed reason and error values");
        }

        private static TestContext CreateContext(string suffix, int elementId)
        {
            return CreateContext(
                new Document("b01-test-user", "B01 " + suffix),
                suffix,
                elementId,
                LinkGuid);
        }

        private static TestContext CreateContext(
            Document document,
            string suffix,
            int elementId,
            Guid linkGuid)
        {
            DataStorage storage = new DataStorage(elementId, "storage-" + suffix);
            ManagedFrameRepository.AddImportLinkStorage(document, linkGuid, storage);
            return new TestContext { Document = document, Storage = storage, Link = linkGuid };
        }

        internal static OperationEvidenceAttempt BeginAndMark(
            OperationEvidenceSession session,
            TestContext context,
            string recordId)
        {
            OperationEvidenceAttempt attempt = session.BeginAttempt(
                context.Document,
                context.Link,
                recordId);
            string failure;
            Assert(session.TryWriteReceipt(context.Document, attempt, out failure),
                "receipt write failed: " + failure);
            session.MarkSucceeded(attempt, "synthetic successful render");
            Assert(attempt.BusinessMarked, "production session did not mark business success");
            Assert(attempt.ReceiptWritten, "production session did not retain receipt-written state");
            return attempt;
        }

        internal static OperationEvidenceObservationResult Observe(
            OperationEvidenceSession session,
            TestContext context,
            UndoOperation operation)
        {
            return Observe(
                session,
                context.Document,
                operation,
                new List<ElementId> { context.Storage.Id });
        }

        internal static OperationEvidenceObservationResult Observe(
            OperationEvidenceSession session,
            Document document,
            UndoOperation operation,
            ICollection<ElementId> modifiedElementIds)
        {
            return session.ObserveDocumentChanged(
                document,
                operation,
                modifiedElementIds);
        }

        private static void TestS01DocumentAndTokenCorrelation()
        {
            Document documentA = new Document("b01-test-user", "same/path/model.rvt");
            Document documentB = new Document("b01-test-user", "same/path/model.rvt");
            // An unsaved document has no path.  Simulate SaveAs on the same
            // native document before observation while keeping the separate
            // document on the same resulting path.  Path/title/hash remain
            // deliberately non-identifying; only native Document.Equals may
            // select the existing session.
            documentA.SetPathNameForTests(String.Empty);
            documentB.SetPathNameForTests(String.Empty);
            Document sameNativeWrapper = Document.CreateManagedWrapper(documentA);
            TestContext contextA = CreateContext(documentA, "s01-a", 101, LinkGuid);
            TestContext contextB = CreateContext(documentB, "s01-b", 102, LinkGuid);
            documentA.SetPathNameForTests("saved/path/model.rvt");
            documentB.SetPathNameForTests("saved/path/model.rvt");
            Assert(contextA.Document.Title == contextB.Document.Title &&
                contextA.Document.PathName == contextB.Document.PathName &&
                contextA.Document.GetHashCode() == contextB.Document.GetHashCode(),
                "S01 fixture did not force the title/path/hash identity collision");
            Assert(String.IsNullOrEmpty(sameNativeWrapper.PathName) &&
                documentA.PathName == documentB.PathName,
                "S01 fixture did not exercise an unsaved-to-SaveAs path change");
            Assert(documentA.NativeDocumentIdForTests != documentB.NativeDocumentIdForTests &&
                documentA.Equals(sameNativeWrapper),
                "S01 fixture did not establish a same-native-document wrapper");
            OperationEvidenceSession session = new OperationEvidenceSession();
            OperationEvidenceAttempt attempt = BeginAndMark(session, contextA, "s01");
            Guid originalDocumentSessionId;
            Assert(session.TryGetDocumentSessionId(
                contextA.Document,
                out originalDocumentSessionId),
                "S01 document session was not created");

            OperationEvidenceObservationResult wrongDocument = session.ObserveDocumentChanged(
                contextB.Document,
                UndoOperation.TransactionCommitted,
                new List<ElementId> { contextB.Storage.Id });
            Assert(wrongDocument.PromotedCount == 0, "another document promoted a pending attempt");
            Assert(session.PendingCount == 1, "wrong-document event removed the pending attempt");

            Document.ResetIdentityCountersForTests();
            OperationEvidenceObservationResult wrappedCommit = session.ObserveDocumentChanged(
                sameNativeWrapper,
                UndoOperation.TransactionCommitted,
                new List<ElementId> { contextA.Storage.Id });
            Assert(wrappedCommit.PromotedCount == 1,
                "a same-native-document wrapper did not promote the exact pending token");
            Assert(attempt.State.TransactionOutcome == EvidenceTransactionOutcome.COMMIT_OBSERVED,
                "same-native-document wrapper did not retain COMMIT_OBSERVED state");
            Assert(Document.EqualsInvocationCountForTests > 0,
                "production session did not exercise the native Document.Equals identity contract");
            Guid wrappedDocumentSessionId;
            Assert(session.TryGetDocumentSessionId(
                sameNativeWrapper,
                out wrappedDocumentSessionId) &&
                wrappedDocumentSessionId == originalDocumentSessionId,
                "same-native-document wrapper changed the document session identity");
            Assert(AnyJournalForToken(attempt.Token, "\"eventKind\":\"COMMIT_OBSERVED\""),
                "same-native-document wrapper did not emit a commit journal record");

            // A later callback may begin through the managed alias while
            // receipt persistence uses the original valid wrapper.  Both
            // wrappers must resolve to the same stable document session.
            OperationEvidenceAttempt aliasAttempt = session.BeginAttempt(
                sameNativeWrapper,
                contextA.Link,
                "s01-same-native-alias");
            Guid aliasSessionId;
            Assert(session.TryGetDocumentSessionId(
                sameNativeWrapper,
                out aliasSessionId) && aliasSessionId == originalDocumentSessionId,
                "same-native alias BeginAttempt changed the document session identity");
            string aliasReceiptFailure;
            Assert(session.TryWriteReceipt(
                contextA.Document,
                aliasAttempt,
                out aliasReceiptFailure),
                "same-native alias receipt write failed: " + aliasReceiptFailure);
            session.MarkSucceeded(aliasAttempt, "same-native alias render");
            OperationEvidenceObservationResult aliasCommit = session.ObserveDocumentChanged(
                contextA.Document,
                UndoOperation.TransactionCommitted,
                new List<ElementId> { contextA.Storage.Id });
            Assert(aliasCommit.PromotedCount == 1 &&
                aliasAttempt.State.TransactionOutcome == EvidenceTransactionOutcome.COMMIT_OBSERVED,
                "original wrapper did not observe the alias-started exact token");
            Guid aliasObservedSessionId;
            Assert(session.TryGetDocumentSessionId(
                contextA.Document,
                out aliasObservedSessionId) && aliasObservedSessionId == originalDocumentSessionId,
                "SaveAs path change or alias-started attempt changed document session identity");

            OperationEvidenceAttempt unrelatedAttempt = BeginAndMark(
                session,
                contextA,
                "s01-unrelated");
            OperationEvidenceObservationResult unrelated = session.ObserveDocumentChanged(
                contextA.Document,
                UndoOperation.TransactionCommitted,
                new List<ElementId> { new ElementId(9901) });
            Assert(unrelated.PromotedCount == 0, "unrelated model change promoted a pending attempt");
            Assert(unrelated.UnconfirmedCount == 1, "unrelated model change did not finalize as unconfirmed");
            Assert(unrelatedAttempt.State.TransactionOutcome == EvidenceTransactionOutcome.UNCONFIRMED,
                "unrelated event changed the attempt to a success outcome");
            Assert(!AnyJournalForToken(unrelatedAttempt.Token, "\"eventKind\":\"COMMIT_OBSERVED\""),
                "blanket commit promotion produced a commit journal record");
        }

        private static void TestS02CommitObservation()
        {
            TestContext context = CreateContext("s02", 201);
            OperationEvidenceSession session = new OperationEvidenceSession();
            string latestPath = Phase1ArtifactWriter.GetPath("RWP_Phase4_AutoReflow.last.txt");
            OperationEvidenceAttempt attempt = BeginAndMark(session, context, "s02");
            string latestAfterAttempt = File.ReadAllText(latestPath);
            Assert(latestAfterAttempt.Contains("Attempt: " + attempt.AttemptId.ToString("D")) &&
                !latestAfterAttempt.Contains(EvidenceOutcomePolicy.CommitObservationNotice),
                "commit notice was emitted before a DocumentChanged commit observation");

            // A single synthetic DocumentChanged event can contain the two
            // independent link storage ids.  The product session must match
            // each token to its own link, while retaining only eight entries
            // in the first link's model ring.
            OperationEvidenceObservationResult result = Observe(
                session,
                context,
                UndoOperation.TransactionCommitted);
            Assert(result.PromotedCount == 1, "exact commit was not promoted");
            Assert(attempt.State.TransactionOutcome == EvidenceTransactionOutcome.COMMIT_OBSERVED,
                "attempt did not retain COMMIT_OBSERVED state");
            Assert(attempt.State.EvidenceDelivery == EvidenceDeliveryOutcome.WRITTEN,
                "commit journal delivery was not WRITTEN: " + attempt.State.EvidenceDelivery + " / " + attempt.State.Reason);
            Assert(attempt.State.CanPublishSuccess, "success publication predicate was not satisfied after exact commit");

            string latest = File.ReadAllText(latestPath);
            Assert(latest.Contains(EvidenceOutcomePolicy.CommitObservationNotice),
                "latest product note omitted the fixed English commit notice");
            Assert(!latest.Contains("B01"), "product latest output contains the development backlog id");
            Assert(!latest.Contains("トゥットゥルー"), "product latest output contains non-contract prose");
            Assert(AnyJournalForToken(attempt.Token, "\"transactionOutcome\":\"COMMIT_OBSERVED\""),
                "commit JSON record was not written");
        }

        private static void TestS03DuplicateGapAndUndo()
        {
            TestContext context = CreateContext("s03", 301);
            OperationEvidenceSession session = new OperationEvidenceSession();
            OperationEvidenceAttempt attempt = BeginAndMark(session, context, "s03");
            int writesBeforeDuplicate = context.Storage.WriteCount;
            OperationEvidenceReceiptRepository.ReceiptWriteResult duplicate;
            bool duplicateAccepted = OperationEvidenceReceiptRepository.TryAppend(
                context.Document,
                context.Link,
                attempt.Token,
                out duplicate);
            Assert(!duplicateAccepted, "duplicate token was accepted");
            Assert(duplicate.FailureReason == "TOKEN_ALREADY_PRESENT",
                "duplicate token did not report TOKEN_ALREADY_PRESENT");
            Assert(context.Storage.WriteCount == writesBeforeDuplicate,
                "duplicate token changed model storage");

            // Exercise the same-token/different-body path through the
            // production session.  The second attempt must remain
            // unconfirmed even though the first attempt owns the token.
            OperationEvidenceAttempt duplicateAttempt = session.BeginAttempt(
                context.Document,
                context.Link,
                "s03-duplicate-body");
            duplicateAttempt.Token = attempt.Token;
            string duplicateFailure;
            Assert(!session.TryWriteReceipt(
                context.Document,
                duplicateAttempt,
                out duplicateFailure),
                "same-token duplicate body was accepted by the session");
            session.MarkSucceeded(duplicateAttempt, "different body for the same token");
            OperationEvidenceObservationResult duplicateEvent = Observe(
                session,
                context,
                UndoOperation.TransactionCommitted);
            Assert(duplicateEvent.PromotedCount == 0,
                "ambiguous duplicate token identity was promoted");
            Assert(duplicateEvent.UnconfirmedCount == 2,
                "duplicate token identity did not invalidate both pending windows");
            Assert(attempt.State.TransactionOutcome == EvidenceTransactionOutcome.UNCONFIRMED,
                "the original token was promoted despite a duplicate pending identity");
            Assert(duplicateAttempt.State.TransactionOutcome == EvidenceTransactionOutcome.UNCONFIRMED,
                "same-token different-body attempt was promoted");
            Assert(!AnyJournalForAttempt(duplicateAttempt.AttemptId, "\"transactionOutcome\":\"COMMIT_OBSERVED\""),
                "same-token different-body attempt received a commit record");
            int duplicateTokenCommitCount = CountJournalForToken(
                attempt.Token,
                "\"transactionOutcome\":\"COMMIT_OBSERVED\"");
            Assert(duplicateTokenCommitCount == 0,
                "a duplicate token generated a commit record: " + duplicateTokenCommitCount);

            OperationEvidenceAttempt gapAttempt = BeginAndMark(session, context, "s03-gap");
            OperationEvidenceObservationResult missingArgs = session.OnDocumentChanged(null);
            Assert(missingArgs.PromotedCount == 0 && session.PendingCount == 0,
                "missing DocumentChanged callback did not invalidate the pending window");
            OperationEvidenceObservationResult afterGap = Observe(
                session,
                context,
                UndoOperation.TransactionCommitted);
            Assert(afterGap.PromotedCount == 0, "a post-gap event promoted an old token");
            Assert(!AnyJournalForAttempt(gapAttempt.AttemptId, "\"transactionOutcome\":\"COMMIT_OBSERVED\""),
                "callback-gap invalidation still emitted commit evidence");

            OperationEvidenceAttempt undoAttempt = BeginAndMark(session, context, "s03-undo");
            Assert(Observe(session, context, UndoOperation.TransactionCommitted).PromotedCount == 1,
                "undo fixture commit was not observed");
            OperationEvidenceObservationResult undone = Observe(
                session,
                context,
                UndoOperation.TransactionUndone);
            Assert(undone.RolledBackCount == 0,
                "Undo was inferred as a matching rollback");
            Assert(undoAttempt.State.TransactionOutcome == EvidenceTransactionOutcome.UNCONFIRMED,
                "Undo left the old token falsely committed");
            OperationEvidenceObservationResult redone = Observe(
                session,
                context,
                UndoOperation.TransactionRedone);
            Assert(redone.PromotedCount == 0 && redone.RolledBackCount == 0,
                "Redo promoted or rolled back an old token");

            // A native wrapper can become unusable while the managed session
            // still has a pending window.  Equality failures must be caught
            // as an identity failure; they must never choose an arbitrary
            // document state or promote the token.
            TestContext identityContext = CreateContext("s03-identity-failure", 304);
            TestContext identityOtherContext = CreateContext("s03-identity-other", 305);
            OperationEvidenceSession identitySession = new OperationEvidenceSession();
            OperationEvidenceAttempt identityAttempt = BeginAndMark(
                identitySession,
                identityContext,
                "s03-identity-failure");
            OperationEvidenceAttempt identityOtherAttempt = BeginAndMark(
                identitySession,
                identityOtherContext,
                "s03-identity-other");
            Document throwingWrapper = Document.CreateEqualsThrowingWrapper(identityContext.Document);
            Document.ResetIdentityCountersForTests();
            OperationEvidenceObservationResult identityFailure = Observe(
                identitySession,
                throwingWrapper,
                UndoOperation.TransactionCommitted,
                new List<ElementId> { identityContext.Storage.Id });
            Assert(identityFailure.PromotedCount == 0 && identityFailure.RolledBackCount == 0,
                "Document.Equals failure selected or changed a transaction outcome");
            Assert(Document.EqualsInvocationCountForTests > 0,
                "identity-failure fixture did not exercise the native Document.Equals call");
            Assert(identityAttempt.State != null &&
                identityAttempt.State.TransactionOutcome == EvidenceTransactionOutcome.UNCONFIRMED,
                "Document.Equals failure did not automatically close the pending window");
            Assert(identityOtherAttempt.State != null &&
                identityOtherAttempt.State.TransactionOutcome == EvidenceTransactionOutcome.UNCONFIRMED,
                "process-wide identity failure left another document's pending window live");
            Assert(!AnyJournalForAttempt(
                identityAttempt.AttemptId,
                "\"eventKind\":\"COMMIT_OBSERVED\""),
                "Document.Equals failure emitted a commit journal record");
            Assert(identitySession.PendingCount == 0,
                "Document.Equals failure left a pending window requiring caller cleanup");
            OperationEvidenceObservationResult afterIdentityFailure = Observe(
                identitySession,
                identityContext.Document,
                UndoOperation.TransactionCommitted,
                new List<ElementId> { identityContext.Storage.Id });
            Assert(afterIdentityFailure.PromotedCount == 0 &&
                identityAttempt.State.TransactionOutcome != EvidenceTransactionOutcome.COMMIT_OBSERVED,
                "a later valid wrapper event promoted a token after automatic identity invalidation");
            OperationEvidenceObservationResult otherAfterIdentityFailure = Observe(
                identitySession,
                identityOtherContext,
                UndoOperation.TransactionCommitted);
            Assert(otherAfterIdentityFailure.PromotedCount == 0 &&
                identityOtherAttempt.State.TransactionOutcome != EvidenceTransactionOutcome.COMMIT_OBSERVED,
                "a later genuine event promoted another document's token after identity invalidation");
        }

        private static void TestS04SequentialRingAndJournal()
        {
            TestContext context = CreateContext("s04", 401);
            OperationEvidenceSession session = new OperationEvidenceSession();
            IList<Guid> tokens = new List<Guid>();
            IList<OperationEvidenceAttempt> attempts = new List<OperationEvidenceAttempt>();
            IDictionary<Guid, string> commitArchivePaths = new Dictionary<Guid, string>();
            IDictionary<Guid, byte[]> commitArchiveBytes = new Dictionary<Guid, byte[]>();
            IDictionary<Guid, string> commitArchiveHashes = new Dictionary<Guid, string>();
            string phase4LatestPath = Phase1ArtifactWriter.GetPath("RWP_Phase4_AutoReflow.last.txt");
            string phase2LatestPath = Phase1ArtifactWriter.GetPath("RWP_V11_Phase2_AutoReflow.last.txt");
            for (int index = 0; index < 12; index++)
            {
                OperationEvidenceAttempt attempt = BeginAndMark(session, context, "s04-" + index);
                attempts.Add(attempt);
                tokens.Add(attempt.Token);
                OperationEvidenceObservationResult result = Observe(
                    session,
                    context,
                    UndoOperation.TransactionCommitted);
                Assert(result.PromotedCount == 1, "sequential attempt " + index + " was not promoted");
                Assert(attempt.State.TransactionOutcome == EvidenceTransactionOutcome.COMMIT_OBSERVED,
                    "sequential attempt " + index + " lost COMMIT_OBSERVED");
                Assert(attempt.State.EvidenceDelivery == EvidenceDeliveryOutcome.WRITTEN,
                    "sequential attempt " + index + " did not write external journal evidence");
                AssertLatestCommitPair(
                    attempt,
                    phase4LatestPath,
                    phase2LatestPath,
                    "sequential attempt " + index);
                string commitArchivePath = JournalPathsForToken(attempt.Token)
                    .Single(path => File.ReadAllText(path).Contains("\"eventKind\":\"COMMIT_OBSERVED\""));
                commitArchivePaths.Add(attempt.Token, commitArchivePath);
                commitArchiveBytes.Add(attempt.Token, File.ReadAllBytes(commitArchivePath));
                commitArchiveHashes.Add(attempt.Token, Sha256(commitArchivePath));
                foreach (OperationEvidenceAttempt priorAttempt in attempts.Take(attempts.Count - 1))
                {
                    Assert(priorAttempt.State.TransactionOutcome == EvidenceTransactionOutcome.COMMIT_OBSERVED,
                        "a later normal commit changed prior sequential attempt " + priorAttempt.RecordId +
                        " away from COMMIT_OBSERVED");
                    Assert(CountJournalForToken(
                        priorAttempt.Token,
                        "\"eventKind\":\"UNCONFIRMED\"") == 0,
                        "a later normal commit appended an UNCONFIRMED correction for prior attempt " +
                        priorAttempt.RecordId);
                }
            }

            OperationEvidenceReceiptRepository.OperationEvidenceReceipt receipt;
            string failure;
            Assert(OperationEvidenceReceiptRepository.TryRead(
                context.Document,
                context.Link,
                out receipt,
                out failure), "ring could not be read after sequential commits: " + failure);
            Assert(receipt.Tokens.Count == OperationEvidenceReceiptRepository.RingCapacity,
                "receipt ring capacity changed from eight");
            Assert(receipt.Tokens.Contains(tokens[11]) && receipt.Tokens.Contains(tokens[4]),
                "receipt ring did not retain the expected most recent token window");
            foreach (Guid token in tokens)
            {
                Assert(AnyJournalForToken(token, "\"eventKind\":\"COMMIT_OBSERVED\""),
                    "external journal did not retain the token-scoped sequential commit");
            }

            byte[] phase4BeforeUnrelated = File.ReadAllBytes(phase4LatestPath);
            byte[] phase2BeforeUnrelated = File.ReadAllBytes(phase2LatestPath);
            string phase4HashBeforeUnrelated = Sha256(phase4LatestPath);
            string phase2HashBeforeUnrelated = Sha256(phase2LatestPath);
            OperationEvidenceObservationResult unrelatedCommit = session.ObserveDocumentChanged(
                context.Document,
                UndoOperation.TransactionCommitted,
                new List<ElementId> { new ElementId(9904) });
            Assert(unrelatedCommit.PromotedCount == 0 && unrelatedCommit.RolledBackCount == 0,
                "an unrelated subsequent commit produced a correction or promotion result");
            OperationEvidenceAttempt lastAttempt = attempts[attempts.Count - 1];
            Assert(lastAttempt.State.TransactionOutcome == EvidenceTransactionOutcome.COMMIT_OBSERVED,
                "an unrelated subsequent commit changed the latest attempt away from COMMIT_OBSERVED");
            AssertLatestCommitPair(
                lastAttempt,
                phase4LatestPath,
                phase2LatestPath,
                "unrelated subsequent commit");
            Assert(phase4BeforeUnrelated.SequenceEqual(File.ReadAllBytes(phase4LatestPath)) &&
                phase2BeforeUnrelated.SequenceEqual(File.ReadAllBytes(phase2LatestPath)),
                "an unrelated subsequent commit changed latest/alias bytes");
            Assert(String.Equals(phase4HashBeforeUnrelated, Sha256(phase4LatestPath), StringComparison.Ordinal) &&
                String.Equals(phase2HashBeforeUnrelated, Sha256(phase2LatestPath), StringComparison.Ordinal),
                "an unrelated subsequent commit changed latest/alias hashes");
            foreach (OperationEvidenceAttempt priorAttempt in attempts)
            {
                Assert(priorAttempt.State.TransactionOutcome == EvidenceTransactionOutcome.COMMIT_OBSERVED,
                    "unrelated subsequent commit changed prior attempt " + priorAttempt.RecordId +
                    " away from COMMIT_OBSERVED");
                Assert(CountJournalForToken(
                    priorAttempt.Token,
                    "\"eventKind\":\"UNCONFIRMED\"") == 0,
                    "unrelated subsequent commit appended an UNCONFIRMED correction for " +
                    priorAttempt.RecordId);
                Assert(commitArchiveBytes[priorAttempt.Token].SequenceEqual(
                        File.ReadAllBytes(commitArchivePaths[priorAttempt.Token])) &&
                    String.Equals(
                        commitArchiveHashes[priorAttempt.Token],
                        Sha256(commitArchivePaths[priorAttempt.Token]),
                        StringComparison.Ordinal),
                    "unrelated subsequent commit changed archived COMMIT_OBSERVED bytes for " +
                    priorAttempt.RecordId);
            }
        }

        private static void TestS05SyntheticOverflow()
        {
            TestContext context = CreateContext("s05", 501);
            OperationEvidenceSession session = new OperationEvidenceSession();
            IList<OperationEvidenceAttempt> attempts = new List<OperationEvidenceAttempt>();
            for (int index = 0; index < OperationEvidenceReceiptRepository.RingCapacity + 1; index++)
            {
                attempts.Add(BeginAndMark(session, context, "s05-" + index));
            }

            Guid secondLink = new Guid("0A0B0C0D-0E0F-4011-8213-141516171819");
            TestContext secondContext = CreateContext(
                context.Document,
                "s05-second-link",
                502,
                secondLink);
            OperationEvidenceAttempt secondLinkAttempt = BeginAndMark(
                session,
                secondContext,
                "s05-second-link");

            OperationEvidenceObservationResult result = Observe(
                session,
                context.Document,
                UndoOperation.TransactionCommitted,
                new List<ElementId> { context.Storage.Id, secondContext.Storage.Id });
            Assert(result.PromotedCount == OperationEvidenceReceiptRepository.RingCapacity + 1,
                "synthetic multi-link event did not promote eight plus one exact tokens");
            Assert(result.UnconfirmedCount == 1,
                "synthetic evicted attempt was not separated as unconfirmed");
            Assert(attempts[0].State.TransactionOutcome == EvidenceTransactionOutcome.UNCONFIRMED,
                "evicted attempt was promoted");
            Assert(attempts[0].State.Reason.Contains("TOKEN_EVICTED_BEFORE_OBSERVATION"),
                "evicted attempt did not carry the explicit token-eviction reason");
            Assert(!AnyJournalForToken(attempts[0].Token, "\"transactionOutcome\":\"ROLLED_BACK\""),
                "evicted attempt was inferred as rolled back");

            Assert(secondLinkAttempt.State.TransactionOutcome == EvidenceTransactionOutcome.COMMIT_OBSERVED,
                "second link token was not correlated by its own storage identity");

            // Separate from the fixed eight-token ring, the pending queue is
            // bounded.  Overflow invalidates old windows instead of letting a
            // later unrelated commit promote them.
            TestContext overflowContext = CreateContext("s05-overflow", 503);
            OperationEvidenceSession overflowSession = new OperationEvidenceSession();
            OperationEvidenceAttempt firstOverflow = null;
            OperationEvidenceAttempt lastOverflow = null;
            for (int index = 0; index < OperationEvidenceSession.MaxPendingAttempts + 1; index++)
            {
                lastOverflow = overflowSession.BeginAttempt(
                    overflowContext.Document,
                    overflowContext.Link,
                    "s05-overflow-" + index);
                if (index == 0)
                {
                    firstOverflow = lastOverflow;
                }
            }
            Assert(firstOverflow.State.Reason.Contains("PENDING_QUEUE_OVERFLOW"),
                "pending queue overflow did not invalidate the oldest attempt");
            Assert(overflowSession.PendingCount == 1,
                "pending queue overflow left more than one new window");
            OperationEvidenceObservationResult overflowEvent = Observe(
                overflowSession,
                overflowContext,
                UndoOperation.TransactionCommitted);
            Assert(overflowEvent.PromotedCount == 0,
                "pending queue overflow allowed an unreceipted attempt to promote");
            Assert(overflowSession.PendingCount == 0,
                "pending queue overflow left an unconfirmed window after observation");
        }

        private static void TestS06CommitThenGroupRollback()
        {
            TestContext context = CreateContext("s06", 601);
            Guid seed = Guid.NewGuid();
            OperationEvidenceReceiptRepository.ReceiptWriteResult seedWrite;
            Assert(OperationEvidenceReceiptRepository.TryAppend(
                context.Document,
                context.Link,
                seed,
                out seedWrite), "could not seed the pre-attempt receipt ring");
            Entity priorSnapshot = context.Storage.Snapshot(OperationEvidenceReceiptRepository.SchemaGuid);

            OperationEvidenceSession session = new OperationEvidenceSession();
            Guid documentSessionId;
            Assert(session.TryGetDocumentSessionId(context.Document, out documentSessionId) == false,
                "document session existed before first attempt");
            OperationEvidenceAttempt attempt = BeginAndMark(session, context, "s06");
            OperationEvidenceObservationResult committed = Observe(
                session,
                context,
                UndoOperation.TransactionCommitted);
            Assert(committed.PromotedCount == 1, "S06 commit was not observed");
            Assert(session.TryGetDocumentSessionId(context.Document, out documentSessionId),
                "document session was not retained after pending reached zero");
            Assert(documentSessionId == attempt.DocumentSessionId,
                "document session id changed after pending reached zero");
            IList<string> commitPathsBeforeRollback = JournalPathsForToken(attempt.Token)
                .Where(path => File.ReadAllText(path).Contains("\"eventKind\":\"COMMIT_OBSERVED\""))
                .ToList();
            Assert(commitPathsBeforeRollback.Count == 1,
                "S06 commit observation did not produce one token-scoped archive");
            string commitArchivePath = commitPathsBeforeRollback[0];
            byte[] commitArchiveBytes = File.ReadAllBytes(commitArchivePath);
            string commitArchiveHash = Sha256(commitArchivePath);

            context.Storage.RestoreSnapshot(OperationEvidenceReceiptRepository.SchemaGuid, priorSnapshot);
            OperationEvidenceObservationResult rollback = Observe(
                session,
                context,
                UndoOperation.TransactionGroupRolledBack);
            Assert(rollback.RolledBackCount == 1,
                "exact group rollback did not append a ROLLED_BACK correction");
            Assert(attempt.State.TransactionOutcome == EvidenceTransactionOutcome.ROLLED_BACK,
                "attempt did not retain ROLLED_BACK correction state");
            Assert(AnyJournalForToken(attempt.Token, "\"transactionOutcome\":\"COMMIT_OBSERVED\""),
                "original COMMIT_OBSERVED record was not preserved");
            Assert(AnyJournalForToken(attempt.Token, "\"eventKind\":\"ROLLED_BACK\""),
                "rollback correction record was not appended");
            Assert(commitArchiveBytes.SequenceEqual(File.ReadAllBytes(commitArchivePath)),
                "rollback correction changed the original COMMIT_OBSERVED archive bytes");
            Assert(String.Equals(commitArchiveHash, Sha256(commitArchivePath), StringComparison.Ordinal),
                "rollback correction changed the original COMMIT_OBSERVED archive hash");
            IList<string> s06Records = JournalTextsForToken(attempt.Token);
            string commitRecordId = JsonField(
                s06Records.First(text => text.Contains("\"eventKind\":\"COMMIT_OBSERVED\"")),
                "recordId");
            string rollbackRecordId = JsonField(
                s06Records.First(text => text.Contains("\"eventKind\":\"ROLLED_BACK\"")),
                "recordId");
            Assert(!String.IsNullOrWhiteSpace(commitRecordId) &&
                !String.IsNullOrWhiteSpace(rollbackRecordId) &&
                !String.Equals(commitRecordId, rollbackRecordId, StringComparison.Ordinal),
                "commit and rollback lifecycle records reused an immutable record identity");

            OperationEvidenceAttempt ambiguous = BeginAndMark(session, context, "s06-ambiguous");
            Assert(Observe(session, context, UndoOperation.TransactionCommitted).PromotedCount == 1,
                "ambiguous rollback fixture commit was not observed");
            OperationEvidenceReceiptRepository.ReceiptWriteResult changedRing;
            Assert(OperationEvidenceReceiptRepository.TryAppend(
                context.Document,
                context.Link,
                Guid.NewGuid(),
                out changedRing), "could not alter the receipt ring for ambiguous rollback");
            OperationEvidenceObservationResult unknownRollback = Observe(
                session,
                context,
                UndoOperation.TransactionGroupRolledBack);
            Assert(unknownRollback.RolledBackCount == 0,
                "ambiguous group rollback was inferred as exact");
            Assert(ambiguous.State.TransactionOutcome == EvidenceTransactionOutcome.UNCONFIRMED,
                "ambiguous group rollback was not retained as UNCONFIRMED");
            Assert(!AnyJournalForAttempt(ambiguous.AttemptId, "\"eventKind\":\"ROLLED_BACK\""),
                "ambiguous group rollback emitted a ROLLED_BACK record");

            OperationEvidenceAttempt missingToken = BeginAndMark(session, context, "s06-missing-token");
            Assert(Observe(session, context, UndoOperation.TransactionCommitted).PromotedCount == 1,
                "missing-token rollback fixture commit was not observed");
            for (int index = 0; index < OperationEvidenceReceiptRepository.RingCapacity; index++)
            {
                OperationEvidenceReceiptRepository.ReceiptWriteResult evict;
                Assert(OperationEvidenceReceiptRepository.TryAppend(
                    context.Document,
                    context.Link,
                    Guid.NewGuid(),
                    out evict), "could not evict the missing rollback token");
            }
            OperationEvidenceObservationResult missingRollback = Observe(
                session,
                context,
                UndoOperation.TransactionRolledBack);
            Assert(missingRollback.RolledBackCount == 0,
                "missing token was inferred as a matching rollback");
            Assert(missingToken.State.TransactionOutcome == EvidenceTransactionOutcome.UNCONFIRMED,
                "missing token rollback did not remain UNCONFIRMED");

            OperationEvidenceAttempt undoAttempt = BeginAndMark(session, context, "s06-undo");
            Assert(Observe(session, context, UndoOperation.TransactionCommitted).PromotedCount == 1,
                "S06 Undo fixture commit was not observed");
            OperationEvidenceObservationResult undone = Observe(
                session,
                context,
                UndoOperation.TransactionUndone);
            Assert(undone.RolledBackCount == 0,
                "Undo was inferred as a matching rollback");
            Assert(undoAttempt.State.TransactionOutcome == EvidenceTransactionOutcome.UNCONFIRMED,
                "Undo old token was not invalidated as UNCONFIRMED");
        }

        private static void TestFrameSentenceSourceContract()
        {
            string sourcePath = Path.Combine(_repoRoot, "src", "RevitWordImporter", "Revit", "NativeLayoutRenderer.cs");
            string source = File.ReadAllText(sourcePath);
            string expectedBaseCall = ": base(message, \"" + FrameTooSmallException.ExpectedTooSmall + "\")";
            Assert(source.Contains(expectedBaseCall),
                "production FrameTooSmallException base call does not contain the approved user sentence exactly");

            string expectedUserFormat = "private const string UserFormat = \"" +
                FrameShapeUnreadableException.UserFormatTemplate.Replace("\"", "\\\"") + "\";";
            string expectedDiagnosticFormat = "private const string DiagnosticFormat = \"" +
                FrameShapeUnreadableException.DiagnosticFormatTemplate.Replace("\"", "\\\"") + "\";";
            Assert(source.Contains(expectedUserFormat),
                "production FrameShapeUnreadableException UserFormat differs from the approved T1' template");
            Assert(source.Contains(expectedDiagnosticFormat),
                "production FrameShapeUnreadableException DiagnosticFormat differs from its diagnostic template");
            Assert(!source.Contains("private const string UserFormat = \"" +
                    FrameShapeUnreadableException.DiagnosticFormatTemplate.Replace("\"", "\\\"") + "\";") &&
                !source.Contains("private const string DiagnosticFormat = \"" +
                    FrameShapeUnreadableException.UserFormatTemplate.Replace("\"", "\\\"") + "\";"),
                "swapping the user and diagnostic formats must fail the source contract");
        }

        private static void TestS07FailureAndReceiptIOIsolation()
        {
            TestContext failedContext = CreateContext("s07-failure", 701);
            OperationEvidenceSession failedSession = new OperationEvidenceSession();
            OperationEvidenceAttempt failedAttempt = failedSession.BeginAttempt(
                failedContext.Document,
                failedContext.Link,
                "s07-failed");
            failedSession.MarkFailed(failedAttempt, "synthetic renderer failure");
            Assert(failedContext.Storage.WriteCount == 0,
                "failed render wrote an evidence receipt into model storage");
            Assert(!failedAttempt.ReceiptWritten, "failed render retained a receipt-written state");
            Assert(failedAttempt.State.BusinessOutcome == EvidenceBusinessOutcome.FAILED,
                "failed render did not retain FAILED business outcome");
            Assert(failedAttempt.State.TransactionOutcome == EvidenceTransactionOutcome.UNCONFIRMED,
                "failed render was treated as committed");

            TestContext ioContext = CreateContext("s07-io", 702);
            ioContext.Storage.ThrowOnSet = true;
            OperationEvidenceSession ioSession = new OperationEvidenceSession();
            OperationEvidenceAttempt ioAttempt = ioSession.BeginAttempt(
                ioContext.Document,
                ioContext.Link,
                "s07-io");
            string failure;
            Assert(!ioSession.TryWriteReceipt(ioContext.Document, ioAttempt, out failure),
                "receipt IO fault unexpectedly succeeded");
            Assert(ioContext.Storage.WriteCount == 0, "receipt IO fault partially wrote model storage");
            ioSession.MarkSucceeded(ioAttempt, "renderer succeeded while receipt IO failed");
            Assert(ioAttempt.State.TransactionOutcome == EvidenceTransactionOutcome.UNCONFIRMED,
                "receipt IO fault became a success transaction outcome");
            Assert(!ioAttempt.State.CanPublishSuccess,
                "receipt IO fault allowed success publication");

            TestContext nestedContext = CreateContext("s07-nested-commit-fault", 703);
            int nestedWrites = nestedContext.Storage.WriteCount;
            SubTransaction.ThrowOnCommitForTests = true;
            try
            {
                OperationEvidenceReceiptRepository.ReceiptWriteResult nestedFailure;
                Assert(!OperationEvidenceReceiptRepository.TryAppend(
                    nestedContext.Document,
                    nestedContext.Link,
                    Guid.NewGuid(),
                    out nestedFailure),
                    "nested receipt commit fault unexpectedly succeeded");
                Assert(nestedContext.Storage.WriteCount == nestedWrites,
                    "nested receipt commit fault left a post-mutation model write");
                OperationEvidenceReceiptRepository.OperationEvidenceReceipt nestedReceipt;
                Assert(!OperationEvidenceReceiptRepository.TryRead(
                    nestedContext.Document,
                    nestedContext.Link,
                    out nestedReceipt,
                    out failure),
                    "nested receipt commit fault left a readable receipt");
            }
            finally
            {
                SubTransaction.ThrowOnCommitForTests = false;
            }

            TestContext nestedStartContext = CreateContext("s07-nested-start-fault", 704);
            SubTransaction.ThrowOnStartForTests = true;
            try
            {
                OperationEvidenceReceiptRepository.ReceiptWriteResult nestedStartFailure;
                Assert(!OperationEvidenceReceiptRepository.TryAppend(
                    nestedStartContext.Document,
                    nestedStartContext.Link,
                    Guid.NewGuid(),
                    out nestedStartFailure),
                    "nested receipt start fault unexpectedly succeeded");
                Assert(nestedStartContext.Storage.WriteCount == 0,
                    "nested receipt start fault changed model storage");
            }
            finally
            {
                SubTransaction.ThrowOnStartForTests = false;
            }

            string updater = File.ReadAllText(Path.Combine(_repoRoot, "src", "RevitWordImporter", "Revit", "FrameReflowUpdater.cs"));
            int receiptIndex = updater.IndexOf("TryWriteEvidenceReceipt(", StringComparison.Ordinal);
            int commitIndex = updater.IndexOf("TransactionCommit.Require(subTransaction)", receiptIndex, StringComparison.Ordinal);
            int failedIndex = updater.IndexOf("TryMarkEvidenceFailed(", StringComparison.Ordinal);
            Assert(receiptIndex >= 0 && commitIndex > receiptIndex,
                "production updater does not write the receipt before subtransaction commit");
            Assert(failedIndex > 0, "production updater has no linked failed-outcome path");
            Assert(updater.Contains("TryRecordEvidenceUnavailable"),
                "production updater lacks the UNCONFIRMED setup-failure path");
            // That the updater uses the production evidence session is no
            // longer a text check: RF10 runs the real Execute with a real
            // session, and Run-V11-Final-Tests matches the session binding.
            int successBranchEnd = updater.IndexOf(
                "if (operationEvidenceSession == null)",
                commitIndex,
                StringComparison.Ordinal);
            Assert(successBranchEnd > commitIndex,
                "production updater has no explicit session-owned success branch");
            string successBranch = updater.Substring(receiptIndex, successBranchEnd - receiptIndex);
            Assert(!successBranch.Contains("TryWriteAutoReflowEvidence"),
                "receipt IO fault can fall through to the old bare success writer");
        }

        private static void TestS08DocumentLifecycleIsolation()
        {
            TestContext contextA = CreateContext("s08-a", 801);
            TestContext contextB = CreateContext("s08-b", 802);
            OperationEvidenceSession session = new OperationEvidenceSession();
            OperationEvidenceAttempt attemptA = BeginAndMark(session, contextA, "s08-a");
            OperationEvidenceAttempt attemptB = BeginAndMark(session, contextB, "s08-b");
            Assert(session.PendingCount == 2, "two-document lifecycle fixture did not retain both attempts");

            // Revit can surface a different managed wrapper for the closing
            // callback while it still represents the same native document.
            // The close alias is valid while closing is requested, then can
            // become invalid before the successful closed callback arrives.
            Document closingAlias = Document.CreateManagedWrapper(contextA.Document);
            Document.ResetIdentityCountersForTests();
            session.OnDocumentClosing(closingAlias);
            Assert(Document.EqualsInvocationCountForTests > 0,
                "closing wrapper was not matched through native Document.Equals");
            session.OnDocumentClosed(closingAlias, RevitAPIEventStatus.Cancelled);
            Assert(session.PendingCount == 2, "cancelled close discarded pending evidence");
            Assert(session.GetPendingAttempts(contextB.Document).Contains(attemptB),
                "closing document A affected document B pending state");

            // Failed close has the same keep-pending contract and must clear
            // the live closing alias so a later close can be re-armed.
            session.OnDocumentClosing(closingAlias);
            session.OnDocumentClosed(closingAlias, RevitAPIEventStatus.Failed);
            Assert(session.PendingCount == 2, "failed close discarded pending evidence");

            session.OnDocumentClosing(closingAlias);
            int equalsBeforeInvalidClose = Document.EqualsInvocationCountForTests;
            closingAlias.InvalidateForTests();
            session.OnDocumentClosed(closingAlias, RevitAPIEventStatus.Succeeded);
            Assert(Document.EqualsInvocationCountForTests == equalsBeforeInvalidClose,
                "successful close called Equals on an invalid closing wrapper");
            Assert(session.PendingCount == 1, "successful close did not seal only document A");
            Assert(session.GetPendingAttempts(contextB.Document).Contains(attemptB),
                "successful close of document A removed document B state");
            Guid closedDocumentSessionId;
            Assert(!session.TryGetDocumentSessionId(contextA.Document, out closedDocumentSessionId),
                "successful close left document A session state mapped by the original wrapper");
            Assert(attemptA.State.TransactionOutcome == EvidenceTransactionOutcome.UNCONFIRMED,
                "successful close did not seal document A as UNCONFIRMED");
            contextA.Document.InvalidateForTests();
            // The adapter map models application cleanup of the closed native
            // document.  Rebind the still-open document B before testing a
            // distinct native document reopening at the same path.
            ManagedFrameRepository.ResetForTests();
            ManagedFrameRepository.AddImportLinkStorage(
                contextB.Document,
                contextB.Link,
                contextB.Storage);

            OperationEvidenceObservationResult staleClosedDocument = Observe(
                session,
                contextA,
                UndoOperation.TransactionCommitted);
            Assert(staleClosedDocument.PromotedCount == 0,
                "an event from the successfully closed document promoted a pending token");

            // The original wrapper is invalid after close.  Reopening the
            // same path/title creates a distinct native document/session and
            // must never inherit the old document's token window.
            TestContext reopened = CreateContext(
                new Document("b01-test-user", "B01 s08-a"),
                "s08-reopened",
                803,
                LinkGuid);
            Assert(reopened.Document.Title == contextA.Document.Title &&
                reopened.Document.PathName == contextA.Document.PathName &&
                reopened.Document.GetHashCode() == contextA.Document.GetHashCode() &&
                reopened.Document.NativeDocumentIdForTests != contextA.Document.NativeDocumentIdForTests,
                "reopen fixture did not preserve path/title/hash while changing native identity");
            OperationEvidenceAttempt reopenedAttempt = BeginAndMark(
                session,
                reopened,
                "s08-reopened");
            Guid reopenedSessionId;
            Assert(session.TryGetDocumentSessionId(
                reopened.Document,
                out reopenedSessionId) &&
                reopenedSessionId != attemptA.DocumentSessionId,
                "reopened native document reused the closed document session id");

            Document reopenedAlias = Document.CreateManagedWrapper(reopened.Document);
            Document.ResetIdentityCountersForTests();
            OperationEvidenceObservationResult reopenedCommit = Observe(
                session,
                reopenedAlias,
                UndoOperation.TransactionCommitted,
                new List<ElementId> { reopened.Storage.Id });
            Assert(reopenedCommit.PromotedCount == 1 &&
                reopenedAttempt.State.TransactionOutcome == EvidenceTransactionOutcome.COMMIT_OBSERVED,
                "reopened native document did not correlate its own exact token");
            Assert(Document.EqualsInvocationCountForTests > 0,
                "reopened wrapper did not exercise native Document.Equals identity");

            // Invalid wrappers are fail-closed.  They cannot select the
            // still-pending document B, even when the storage delta matches.
            Document invalidB = Document.CreateInvalidWrapper(contextB.Document);
            OperationEvidenceObservationResult invalidWrapperEvent = Observe(
                session,
                invalidB,
                UndoOperation.TransactionCommitted,
                new List<ElementId> { contextB.Storage.Id });
            Assert(invalidWrapperEvent.PromotedCount == 0 &&
                (attemptB.State == null ||
                    attemptB.State.TransactionOutcome != EvidenceTransactionOutcome.COMMIT_OBSERVED),
                "invalid native wrapper promoted document B's pending token");

            session.OnShutdown();
            Assert(session.PendingCount == 0, "shutdown left pending evidence windows alive");
            OperationEvidenceObservationResult afterShutdown = Observe(
                session,
                contextB,
                UndoOperation.TransactionCommitted);
            Assert(afterShutdown.PromotedCount == 0,
                "post-shutdown transaction event promoted an unresolved attempt");
            Assert(attemptA.State.TransactionOutcome == EvidenceTransactionOutcome.UNCONFIRMED,
                "closed document A was inferred committed");
            Assert(attemptB.State.TransactionOutcome == EvidenceTransactionOutcome.UNCONFIRMED,
                "shutdown document B was inferred committed");
            Assert(reopenedAttempt.State.TransactionOutcome == EvidenceTransactionOutcome.COMMIT_OBSERVED,
                "shutdown changed the reopened document's observed commit outcome");
        }

        private static void TestS09JournalAtomicityAndIdentity()
        {
            OperationEvidenceJournal journal = new OperationEvidenceJournal(Guid.NewGuid());
            Guid attemptId = Guid.NewGuid();
            Guid token = Guid.NewGuid();
            EvidenceOutcomeRecord first = NewRecord(attemptId, token, "s09-record", "first-body");
            first.JournalId = "s09-fixed-journal";
            EvidenceOutcomeState firstState = journal.WriteCommitted(first, "atomic-test-user");
            Assert(firstState.EvidenceDelivery == EvidenceDeliveryOutcome.WRITTEN,
                "first committed journal write did not complete");

            string history = HistoryDirectory();
            string firstArchive = journal.GetJournalPath(first);
            Assert(File.Exists(firstArchive), "journal did not create the requested immutable JSON archive");
            string firstBytes = File.ReadAllText(firstArchive);
            string firstHash = Sha256(firstArchive);
            EvidenceOutcomeRecord changed = first.Clone();
            changed.Report = "changed-body-must-not-overwrite";
            EvidenceOutcomeState secondState = journal.WriteCommitted(changed, "atomic-test-user");
            Assert(secondState.EvidenceDelivery == EvidenceDeliveryOutcome.WRITTEN,
                "changed duplicate journal write did not complete as a new record");

            Assert(String.Equals(File.ReadAllText(firstArchive), firstBytes, StringComparison.Ordinal),
                "duplicate changed-body write overwrote an immutable archive");
            Assert(String.Equals(Sha256(firstArchive), firstHash, StringComparison.Ordinal),
                "duplicate changed-body write changed the original archive hash");
            string secondArchive = journal.GetJournalPath(changed);
            Assert(!String.Equals(firstArchive, secondArchive, StringComparison.Ordinal) &&
                File.Exists(secondArchive),
                "changed duplicate did not receive a fresh journal archive");
            foreach (string archive in new[] { firstArchive, secondArchive })
            {
                string text = File.ReadAllText(archive);
                Assert(text.StartsWith("{", StringComparison.Ordinal) && text.EndsWith("}", StringComparison.Ordinal),
                    "journal archive is not a complete JSON object: " + archive);
            }

            string phase4Latest = Phase1ArtifactWriter.GetPath("RWP_Phase4_AutoReflow.last.txt");
            string aliasLatest = Phase1ArtifactWriter.GetPath("RWP_V11_Phase2_AutoReflow.last.txt");
            string latest = File.ReadAllText(phase4Latest);
            string alias = File.ReadAllText(aliasLatest);
            Assert(latest.Contains("changed-body-must-not-overwrite") &&
                alias.Contains("changed-body-must-not-overwrite"),
                "latest alias was not atomically advanced to the completed new record");
            string json = File.ReadAllText(secondArchive);
            Assert(json.Contains("\"sourcePath\""), "JSON metadata omitted source identity");
            Assert(json.Contains("\"dllPath\""), "JSON metadata omitted DLL identity");
            Assert(json.Contains("\"dllSha256\""), "JSON metadata omitted DLL hash");
            Assert(json.Contains("\"buildProfile\":\"QA_NON_PAIR\""),
                "development journal did not identify the isolated QA_NON_PAIR build");

            // Make the history directory itself unavailable.  This exercises
            // the archive I/O failure path instead of merely checking source
            // text.  The directory is restored byte-for-byte afterwards.
            EvidenceOutcomeRecord historyFailure = NewRecord(
                Guid.NewGuid(),
                Guid.NewGuid(),
                "s09-history-failure",
                "history I/O failure");
            string historyBackup = history + ".backup-" + Guid.NewGuid().ToString("N");
            Directory.Move(history, historyBackup);
            File.WriteAllText(history, "history directory blocked");
            try
            {
                EvidenceOutcomeState historyFailureState = journal.WriteUnconfirmed(
                    historyFailure,
                    "atomic-test-user",
                    false);
                Assert(historyFailureState.EvidenceDelivery == EvidenceDeliveryOutcome.IO_FAILED,
                    "blocked history directory did not produce IO_FAILED");
            }
            finally
            {
                File.Delete(history);
                Directory.Move(historyBackup, history);
            }

            // Lock the alias while writing a new record.  A failed pair
            // publication must leave both latest files at their prior bytes;
            // updating only one alias would make the two product readers
            // disagree about the current outcome.
            string beforePhase4 = File.ReadAllText(phase4Latest);
            string beforeAlias = File.ReadAllText(aliasLatest);
            EvidenceOutcomeRecord aliasFailure = NewRecord(
                Guid.NewGuid(),
                Guid.NewGuid(),
                "s09-alias-failure",
                "alias I/O failure");
            using (FileStream aliasLock = new FileStream(
                aliasLatest,
                FileMode.Open,
                FileAccess.ReadWrite,
                FileShare.None))
            {
                EvidenceOutcomeState aliasFailureState = journal.WriteCommitted(
                    aliasFailure,
                    "atomic-test-user");
                Assert(aliasFailureState.EvidenceDelivery == EvidenceDeliveryOutcome.IO_FAILED,
                    "locked alias did not produce IO_FAILED");
            }
            Assert(String.Equals(File.ReadAllText(phase4Latest), beforePhase4, StringComparison.Ordinal) &&
                String.Equals(File.ReadAllText(aliasLatest), beforeAlias, StringComparison.Ordinal),
                "latest and alias were left in a torn pair after alias I/O failure");

            // Once the writer is available again, an explicit unconfirmed
            // latest state must replace the old successful cache.
            EvidenceOutcomeRecord pending = NewRecord(
                Guid.NewGuid(),
                Guid.NewGuid(),
                "s09-pending-after-failure",
                "pending after old success");
            pending.TransactionOutcome = "UNCONFIRMED";
            EvidenceOutcomeState pendingState = journal.WriteUnconfirmed(
                pending,
                "atomic-test-user",
                false);
            Assert(pendingState.EvidenceDelivery == EvidenceDeliveryOutcome.WRITTEN,
                "latest recovery write after I/O failure did not complete");
            Assert(File.ReadAllText(phase4Latest).Contains("pending after old success") &&
                File.ReadAllText(phase4Latest).Contains("Transaction outcome: UNCONFIRMED"),
                "old success cache was left as the current latest outcome");
            Assert(!Directory.GetFiles(history, "*.tmp").Any(),
                "partial temporary JSON/archive files were left after I/O failures");

            string journalSource = File.ReadAllText(Path.Combine(_repoRoot, "src", "RevitWordImporter", "Revit", "OperationEvidenceJournal.cs"));
            Assert(journalSource.Contains("WriteImmutable"), "journal source has no immutable writer");
            Assert(journalSource.Contains("File.Move(temporary, path)"),
                "journal source publishes final JSON before the complete temp payload is closed");
            Assert(journalSource.Contains("WriteLatestAtomically"),
                "journal source does not use the atomic latest/alias writer");
            Assert(!journalSource.Contains("B01"), "product journal source leaked the backlog identifier");
        }

        private static void TestS10LegacyAndCorruptReceiptFailClosed()
        {
            Schema.ResetForTests();
            string legacyGoldenPath = Phase1ArtifactWriter.Write(
                "S10-legacy-golden.txt",
                "LEGACY-COMMITTED-BYTES\r\nkeep exact bytes\r\n");
            string pairPendingGoldenPath = Phase1ArtifactWriter.Write(
                "S10-pair-pending-golden.txt",
                "PENDING\r\nlegacy pair pending record\r\n");
            string pairCommittedGoldenPath = Phase1ArtifactWriter.Write(
                "S10-pair-committed-golden.txt",
                "COMMITTED\r\nlegacy pair committed record\r\n");
            byte[] legacyGolden = File.ReadAllBytes(legacyGoldenPath);
            byte[] pairPendingGolden = File.ReadAllBytes(pairPendingGoldenPath);
            byte[] pairCommittedGolden = File.ReadAllBytes(pairCommittedGoldenPath);

            OperationEvidenceJournal newJournal = new OperationEvidenceJournal(Guid.NewGuid());
            EvidenceOutcomeRecord newProductRecord = NewRecord(
                Guid.NewGuid(),
                Guid.NewGuid(),
                "s10-new-product",
                "new Product outcome");
            newProductRecord.TransactionOutcome = "COMMIT_OBSERVED";
            EvidenceOutcomeState newProductState = newJournal.WriteCommitted(
                newProductRecord,
                "s10-test-user");
            Assert(newProductState.EvidenceDelivery == EvidenceDeliveryOutcome.WRITTEN,
                "new Product outcome did not write during legacy preservation fixture");
            string newLatest = File.ReadAllText(Phase1ArtifactWriter.GetPath("RWP_Phase4_AutoReflow.last.txt"));
            string[] newNoticeLines = newLatest.Split(new[] { '\r', '\n' }, StringSplitOptions.None);
            Assert(newNoticeLines.Count(line => line == EvidenceOutcomePolicy.CommitObservationNotice) == 1,
                "Product latest note did not contain exactly one fixed English line");
            Assert(!newLatest.Contains("トゥットゥルー"),
                "new Product latest note contains non-contract Japanese text");
            Assert(legacyGolden.SequenceEqual(File.ReadAllBytes(legacyGoldenPath)),
                "legacy committed bytes changed during new Product output");
            Assert(pairPendingGolden.SequenceEqual(File.ReadAllBytes(pairPendingGoldenPath)),
                "legacy Pair PENDING bytes changed during new Product output");
            Assert(pairCommittedGolden.SequenceEqual(File.ReadAllBytes(pairCommittedGoldenPath)),
                "legacy Pair COMMITTED bytes changed during new Product output");

            TestContext legacy = CreateContext("s10-legacy", 1001);
            int beforeRead = legacy.Storage.WriteCount;
            OperationEvidenceReceiptRepository.OperationEvidenceReceipt missing;
            string failure;
            Assert(!OperationEvidenceReceiptRepository.TryRead(
                legacy.Document,
                legacy.Link,
                out missing,
                out failure), "legacy missing-schema read unexpectedly succeeded");
            Assert(legacy.Storage.WriteCount == beforeRead,
                "legacy missing-schema read wrote a model entity");

            OperationEvidenceReceiptRepository.ReceiptWriteResult initial;
            Assert(OperationEvidenceReceiptRepository.TryAppend(
                legacy.Document,
                legacy.Link,
                Guid.NewGuid(),
                out initial), "could not create the valid receipt fixture");
            Schema schema = Schema.Lookup(OperationEvidenceReceiptRepository.SchemaGuid);
            Entity valid = legacy.Storage.Snapshot(OperationEvidenceReceiptRepository.SchemaGuid);
            int writesBeforeCorrupt = legacy.Storage.WriteCount;

            Entity badVersion = valid.Clone();
            badVersion.Set<int>(schema.GetField("SchemaVersion"), 99);
            legacy.Storage.RestoreSnapshot(OperationEvidenceReceiptRepository.SchemaGuid, badVersion);
            Assert(!OperationEvidenceReceiptRepository.TryRead(legacy.Document, legacy.Link, out missing, out failure),
                "unknown receipt schema version was reinitialized");
            Assert(legacy.Storage.WriteCount == writesBeforeCorrupt,
                "unknown receipt schema version changed model storage");
            OperationEvidenceReceiptRepository.ReceiptWriteResult badAppend;
            Assert(!OperationEvidenceReceiptRepository.TryAppend(
                legacy.Document,
                legacy.Link,
                Guid.NewGuid(),
                out badAppend), "append accepted a corrupt schema version");
            Assert(legacy.Storage.WriteCount == writesBeforeCorrupt,
                "append repaired corrupt schema by writing a new entity");

            Entity badCursor = valid.Clone();
            badCursor.Set<int>(schema.GetField("SchemaVersion"), 1);
            badCursor.Set<int>(schema.GetField("NextIndex"), 88);
            legacy.Storage.RestoreSnapshot(OperationEvidenceReceiptRepository.SchemaGuid, badCursor);
            Assert(!OperationEvidenceReceiptRepository.TryRead(legacy.Document, legacy.Link, out missing, out failure),
                "invalid receipt cursor was accepted");
            Assert(legacy.Storage.WriteCount == writesBeforeCorrupt,
                "invalid receipt cursor changed model storage");

            Entity badTokens = valid.Clone();
            badTokens.Set<int>(schema.GetField("SchemaVersion"), 1);
            badTokens.Set<int>(schema.GetField("NextIndex"), 0);
            badTokens.Set<IList<string>>(schema.GetField("Tokens"), new List<string> { "too-few" });
            legacy.Storage.RestoreSnapshot(OperationEvidenceReceiptRepository.SchemaGuid, badTokens);
            Assert(!OperationEvidenceReceiptRepository.TryRead(legacy.Document, legacy.Link, out missing, out failure),
                "invalid receipt token count was accepted");
            Assert(legacy.Storage.WriteCount == writesBeforeCorrupt,
                "invalid receipt token count changed model storage");

            SchemaBuilder conflictBuilder = new SchemaBuilder(OperationEvidenceReceiptRepository.SchemaGuid);
            conflictBuilder.SetSchemaName("ConflictingReceiptSchema");
            conflictBuilder.AddSimpleField("SchemaVersion", typeof(string));
            conflictBuilder.AddArrayField("Tokens", typeof(string));
            conflictBuilder.AddSimpleField("NextIndex", typeof(int));
            conflictBuilder.Finish();
            Assert(!OperationEvidenceReceiptRepository.TryRead(legacy.Document, legacy.Link, out missing, out failure),
                "schema field conflict was silently reinterpreted");
            Assert(legacy.Storage.WriteCount == writesBeforeCorrupt,
                "schema field conflict changed model storage");

            string writerSource = File.ReadAllText(Path.Combine(_repoRoot, "src", "RevitWordImporter", "Revit", "Phase1ArtifactWriter.cs"));
            Assert(writerSource.Contains("#if RWP_WORKSHARING_PAIR_QA"),
                "Pair QA conditional writer was removed while adding Product output");
            Assert(writerSource.Contains("TransactionScopedEvidence.PendingMarker"),
                "Pair QA pending/promoter marker was removed");
            string journalSource = File.ReadAllText(Path.Combine(_repoRoot, "src", "RevitWordImporter", "Revit", "OperationEvidenceJournal.cs"));
            Assert(journalSource.Contains("RWP_AutoReflowOutcome"),
                "new outcome journal stem is missing");
            Assert(!journalSource.Contains("B01"), "new Product output contains the B01 implementation label");
            string policySource = File.ReadAllText(Path.Combine(_repoRoot, "src", "RevitWordImporter", "Core", "EvidenceOutcomePolicy.cs"));
            Assert(policySource.Contains("ProductEvidenceCapabilityEnabled") &&
                policySource.Contains("#if RWP_WORKSHARING_PAIR_QA"),
                "build profile has no independent ProductEvidenceCapabilityEnabled flag");
        }

        private static void TestS11UnknownBusinessOutcomeIsNotSuccess()
        {
            // Only the exact upper-case contract string may read back as
            // success.  Empty, missing, unknown and wrongly cased values must
            // fall to FAILED and say why, as the other two axes already do.
            string[] values = { "SUCCEEDED", "FAILED", "", null, "UNKNOWN", "succeeded" };
            const string unrecognized = "Unrecognized business outcome";

            OperationEvidenceJournal journal = new OperationEvidenceJournal(Guid.NewGuid());
            for (int index = 0; index < values.Length; index++)
            {
                string value = values[index];
                string label = "business outcome '" + (value ?? "<null>") + "'";
                EvidenceOutcomeRecord record = NewRecord(
                    Guid.NewGuid(),
                    Guid.NewGuid(),
                    "s11-record-" + index,
                    "s11 body " + index);
                record.TransactionOutcome = "UNCONFIRMED";
                record.BusinessOutcome = value;

                EvidenceOutcomeState state = journal.WriteUnconfirmed(record, "s11-test-user", false);
                Assert(state.EvidenceDelivery == EvidenceDeliveryOutcome.WRITTEN,
                    label + " journal write did not complete");

                bool isSucceeded = String.Equals(value, "SUCCEEDED", StringComparison.Ordinal);
                bool isContractValue = isSucceeded ||
                    String.Equals(value, "FAILED", StringComparison.Ordinal);
                Assert(state.BusinessOutcome == (isSucceeded
                        ? EvidenceBusinessOutcome.SUCCEEDED
                        : EvidenceBusinessOutcome.FAILED),
                    label + " mapped to the wrong business outcome");
                Assert(state.Reason.Contains(unrecognized) == !isContractValue,
                    label + (isContractValue
                        ? " reason wrongly reports an unrecognized value"
                        : " reason does not report an unrecognized value"));
                Assert(!(record.Reason ?? String.Empty).Contains(unrecognized),
                    label + " read-back changed the record reason");
            }
        }

        // What an unconfirmed commit must never say about the model.
        private static readonly string[] CommitClaims = { "rolled back", "unchanged", "did not modify", "changed" };

        private static TransactionNotCommittedException RequireTransaction(
            Document document,
            TransactionStatus scripted)
        {
            Transaction.ScriptCommitStatusesForTests(scripted);
            Transaction transaction = new Transaction(document, "tc " + scripted);
            transaction.Start();
            try
            {
                TransactionCommit.Require(transaction);
                return null;
            }
            catch (TransactionNotCommittedException exception)
            {
                return exception;
            }
        }

        private static TransactionNotCommittedException RequireSubTransaction(
            Document document,
            TransactionStatus scripted)
        {
            SubTransaction.ScriptCommitStatusesForTests(scripted);
            SubTransaction subTransaction = new SubTransaction(document);
            subTransaction.Start();
            try
            {
                TransactionCommit.Require(subTransaction);
                return null;
            }
            catch (TransactionNotCommittedException exception)
            {
                return exception;
            }
        }

        private static void AssertNoCommitClaim(string text, string label)
        {
            string lower = text.ToLowerInvariant();
            foreach (string claim in CommitClaims)
            {
                Assert(!lower.Contains(claim),
                    label + ": the sentence claims '" + claim + "' although Revit did not confirm the commit: " + text);
            }
        }

        // TC01: the entry for a top-level Transaction.  Committed passes, a
        // Revit-reported RolledBack is the only discarded outcome, and every
        // other status is not confirmed and says nothing about the model.
        private static void TestTC01TransactionCommitStatusesBecomeTypedOutcomes()
        {
            Transaction.ResetForTests();
            Document document = new Document("b01-test-user", "B01 TC01");

            Assert(RequireTransaction(document, TransactionStatus.Committed) == null,
                "TC01 a committed transaction was rejected by the entry");

            TransactionNotCommittedException rolledBack = RequireTransaction(document, TransactionStatus.RolledBack);
            Assert(rolledBack != null && rolledBack.ChangesDiscarded && rolledBack.Status == TransactionStatus.RolledBack,
                "TC01 RolledBack did not become a discarded outcome");
            // The sentence speaks for the transaction only: an operation may
            // commit other work after it (Refresh records its failure), so it
            // must not say that the operation modified nothing.
            Assert(rolledBack.Message == TransactionCommit.Describe(TransactionStatus.RolledBack) &&
                rolledBack.Message.Contains("rolled back this transaction") &&
                rolledBack.Message.Contains("were not applied to the model") &&
                !rolledBack.Message.Contains("did not modify") &&
                !rolledBack.Message.Contains("this operation"),
                "TC01 the RolledBack message is not the transaction-scoped sentence: " + rolledBack.Message);

            TransactionStatus[] notConfirmed =
            {
                TransactionStatus.Pending,
                TransactionStatus.Error,
                TransactionStatus.Proceed,
                TransactionStatus.Uninitialized,
                TransactionStatus.Started
            };
            foreach (TransactionStatus status in notConfirmed)
            {
                string label = "TC01 " + status;
                TransactionNotCommittedException exception = RequireTransaction(document, status);
                Assert(exception != null, label + ": the entry let a status other than Committed pass");
                Assert(!exception.ChangesDiscarded && exception.Status == status,
                    label + ": the outcome was classified as discarded or lost its status");
                Assert(exception.Message == TransactionCommit.Describe(status),
                    label + ": the exception message is not the Describe sentence");
                Assert(exception.Message.Contains("did not confirm") &&
                    exception.Message.Contains(status.ToString()) &&
                    exception.Message.Contains("Undo"),
                    label + ": the sentence does not say that Revit did not confirm, the status, and where to check: " +
                    exception.Message);
                AssertNoCommitClaim(exception.Message, label);
            }

            Assert(rolledBack is InvalidOperationException,
                "TC01 the exception is not an InvalidOperationException, so existing generic catches would not see it as one");
        }

        // TC02: a SubTransaction that does not return Committed is never a
        // discarded outcome (the enclosing transaction decides) and is never
        // rolled back by the entry itself.
        private static void TestTC02SubTransactionNeverClaimsDiscard()
        {
            Transaction.ResetForTests();
            SubTransaction.ResetCountersForTests();
            Document document = new Document("b01-test-user", "B01 TC02");

            Assert(RequireSubTransaction(document, TransactionStatus.Committed) == null &&
                SubTransaction.CommitCountForTests == 1,
                "TC02 a committed SubTransaction was rejected by the entry");

            TransactionStatus[] notCommitted =
            {
                TransactionStatus.RolledBack,
                TransactionStatus.Pending,
                TransactionStatus.Error,
                TransactionStatus.Proceed,
                TransactionStatus.Uninitialized,
                TransactionStatus.Started
            };
            foreach (TransactionStatus status in notCommitted)
            {
                string label = "TC02 " + status;
                TransactionNotCommittedException exception = RequireSubTransaction(document, status);
                Assert(exception != null, label + ": the entry let a status other than Committed pass");
                Assert(!exception.ChangesDiscarded && exception.Status == status,
                    label + ": a SubTransaction outcome was classified as discarded or lost its status");
                Assert(exception.Message.Contains("did not confirm the nested change") &&
                    exception.Message.Contains(status.ToString()),
                    label + ": the sentence does not say that Revit did not confirm the nested change and the status: " +
                    exception.Message);
                AssertNoCommitClaim(exception.Message, label);
                Assert(SubTransaction.RollBackCountForTests == 0, label + ": the entry rolled the SubTransaction back");
            }

            // The same RolledBack status means different things for the two kinds.
            Assert(RequireTransaction(document, TransactionStatus.RolledBack).ChangesDiscarded &&
                !RequireSubTransaction(document, TransactionStatus.RolledBack).ChangesDiscarded,
                "TC02 RolledBack was not discarded for a Transaction only");
            SubTransaction.ResetCountersForTests();
        }

        // TC03: the classification table over every status, and the cleanup the
        // ordinary failure paths share (RollBack only while Started, a failing
        // RollBack keeps the original failure, a fatal one still gets out).
        private static void TestTC03ClassificationTableAndOrdinaryRollBackGuard()
        {
            foreach (TransactionStatus status in (TransactionStatus[])Enum.GetValues(typeof(TransactionStatus)))
            {
                Assert(TransactionCommit.IsDiscarded(status) == (status == TransactionStatus.RolledBack),
                    "TC03 IsDiscarded is not true for RolledBack alone: " + status);
                if (status == TransactionStatus.Committed)
                {
                    continue;
                }

                string sentence = TransactionCommit.Describe(status);
                Assert(sentence.EndsWith(".", StringComparison.Ordinal) &&
                    sentence.Contains("were not applied to the model") == (status == TransactionStatus.RolledBack),
                    "TC03 Describe(" + status + ") does not match its classification: " + sentence);
            }

            bool described = false;
            try
            {
                TransactionCommit.Describe(TransactionStatus.Committed);
                described = true;
            }
            catch (ArgumentException)
            {
            }

            Assert(!described, "TC03 Describe accepted a committed transaction");

            Document document = new Document("b01-test-user", "B01 TC03");

            // The result says whether the changes are known to be discarded.
            SubTransaction.ResetCountersForTests();
            SubTransaction started = new SubTransaction(document);
            started.Start();
            Assert(TransactionCommit.RollBackIfStillStarted(started),
                "TC03 a Started SubTransaction that was rolled back normally was not reported as discarded");
            Assert(SubTransaction.RollBackCountForTests == 1 && started.GetStatus() == TransactionStatus.RolledBack,
                "TC03 a Started SubTransaction was not rolled back exactly once");

            SubTransaction.ResetCountersForTests();
            Assert(TransactionCommit.RollBackIfStillStarted(new SubTransaction(document)),
                "TC03 a SubTransaction that never started has nothing to discard, but was not reported as discarded");
            Assert(SubTransaction.RollBackCountForTests == 0,
                "TC03 a SubTransaction that never started was rolled back");

            // Only a RolledBack status is a known discard; Committed, Pending
            // and Error may still leave the changes in the model.
            TransactionStatus[] ended =
            {
                TransactionStatus.Committed,
                TransactionStatus.RolledBack,
                TransactionStatus.Pending,
                TransactionStatus.Error
            };
            foreach (TransactionStatus status in ended)
            {
                SubTransaction.ResetCountersForTests();
                SubTransaction.ScriptCommitStatusesForTests(status);
                SubTransaction finished = new SubTransaction(document);
                finished.Start();
                finished.Commit();
                bool discarded = TransactionCommit.RollBackIfStillStarted(finished);
                Assert(SubTransaction.RollBackCountForTests == 0,
                    "TC03 a SubTransaction that Commit ended with " + status + " was rolled back");
                Assert(discarded == (status == TransactionStatus.RolledBack),
                    "TC03 a SubTransaction that Commit ended with " + status +
                    " was reported as " + (discarded ? "discarded" : "not discarded"));
            }

            // A RollBack that throws after it restored the state, and one that
            // throws before it changed anything, are both unconfirmed: the
            // caller cannot tell the two apart, so neither is a known discard.
            SubTransaction.ResetCountersForTests();
            SubTransaction.ScriptRollBackFaultsForTests(new InvalidOperationException("tc03 secondary failure"));
            SubTransaction failing = new SubTransaction(document);
            failing.Start();
            Assert(!TransactionCommit.RollBackIfStillStarted(failing),
                "TC03 a RollBack that threw was reported as a known discard");
            Assert(SubTransaction.RollBackCountForTests == 1,
                "TC03 a failing RollBack was not attempted exactly once, or its exception escaped");

            SubTransaction.ResetCountersForTests();
            SubTransaction.ScriptRollBackFaultsBeforeAnyChangeForTests(new InvalidOperationException("tc03 early failure"));
            SubTransaction failingEarly = new SubTransaction(document);
            failingEarly.Start();
            Assert(!TransactionCommit.RollBackIfStillStarted(failingEarly),
                "TC03 a RollBack that threw before changing anything was reported as a known discard");
            Assert(SubTransaction.RollBackCountForTests == 1 && failingEarly.GetStatus() == TransactionStatus.Started,
                "TC03 the early-failing RollBack changed the status, so the stub does not model the case");

            SubTransaction.ResetCountersForTests();
            Exception fatal = new Autodesk.Revit.Exceptions.RegenerationFailedException("tc03 fatal regeneration failure");
            SubTransaction.ScriptRollBackFaultsForTests(fatal);
            SubTransaction fatalOwner = new SubTransaction(document);
            fatalOwner.Start();
            Exception escaped = null;
            try
            {
                TransactionCommit.RollBackIfStillStarted(fatalOwner);
            }
            catch (Exception exception)
            {
                escaped = exception;
            }

            Assert(Object.ReferenceEquals(escaped, fatal),
                "TC03 a fatal regeneration failure from RollBack did not reach the caller unchanged");
            Document.ResetPoisonStateForTests();
            SubTransaction.ResetCountersForTests();
        }

        private static Transaction StartedTransaction(Document document, string name)
        {
            Transaction transaction = new Transaction(document, name);
            transaction.Start();
            return transaction;
        }

        // TC11: the cleanup for a top-level Transaction after an ordinary
        // failure reports a known discard in exactly three situations: it was
        // Started and RollBack returned RolledBack, it already reports
        // RolledBack, or it never started.  The last two are not rolled back.
        private static void TestTC11TransactionRollBackConfirmedDiscards()
        {
            Transaction.ResetForTests();
            Document document = new Document("b01-test-user", "B01 TC11");

            Transaction started = StartedTransaction(document, "tc11 started");
            Assert(TransactionCommit.RollBackIfStillStarted(started),
                "TC11 a Started Transaction whose RollBack returned RolledBack was not reported as discarded");
            Assert(Transaction.RollBackCountForTests == 1 && started.GetStatus() == TransactionStatus.RolledBack,
                "TC11 a Started Transaction was not rolled back exactly once");

            Transaction.ResetForTests();
            Transaction.ScriptCommitStatusesForTests(TransactionStatus.RolledBack);
            Transaction ended = StartedTransaction(document, "tc11 already rolled back");
            Assert(ended.Commit() == TransactionStatus.RolledBack,
                "TC11 the fixture did not end the Transaction as RolledBack");
            Assert(TransactionCommit.RollBackIfStillStarted(ended),
                "TC11 a Transaction that already reports RolledBack was not reported as discarded");
            Assert(Transaction.RollBackCountForTests == 0,
                "TC11 a Transaction that already reports RolledBack was rolled back again");

            Transaction.ResetForTests();
            Assert(TransactionCommit.RollBackIfStillStarted(new Transaction(document, "tc11 never started")),
                "TC11 a Transaction that never started has nothing to discard, but was not reported as discarded");
            Assert(Transaction.RollBackCountForTests == 0,
                "TC11 a Transaction that never started was rolled back");
        }

        // TC12: every other outcome is not a known discard, and the cleanup
        // never lets its own failure escape: the caller keeps the failure it
        // is about to rethrow or report.
        private static void TestTC12TransactionRollBackNotConfirmed()
        {
            Document document = new Document("b01-test-user", "B01 TC12");

            // RollBack returned anything but RolledBack (for example Pending
            // while failure handling is delayed): the changes may still be in
            // the model.
            TransactionStatus[] notRolledBack =
            {
                TransactionStatus.Pending,
                TransactionStatus.Error,
                TransactionStatus.Proceed,
                TransactionStatus.Committed,
                TransactionStatus.Started,
                TransactionStatus.Uninitialized
            };
            foreach (TransactionStatus returned in notRolledBack)
            {
                Transaction.ResetForTests();
                Transaction.ScriptRollBackStatusesForTests(returned);
                Transaction transaction = StartedTransaction(document, "tc12 rollback " + returned);
                Assert(!TransactionCommit.RollBackIfStillStarted(transaction),
                    "TC12 a RollBack that returned " + returned + " was reported as a known discard");
                Assert(Transaction.RollBackCountForTests == 1,
                    "TC12 a Started Transaction was not rolled back exactly once (RollBack returned " + returned + ")");
            }

            // A status that Commit already ended with, and that is not
            // RolledBack: RollBack is not legal, so it is not attempted, and
            // the changes may be in the model.
            TransactionStatus[] endedOtherwise =
            {
                TransactionStatus.Committed,
                TransactionStatus.Pending,
                TransactionStatus.Error,
                TransactionStatus.Proceed
            };
            foreach (TransactionStatus ending in endedOtherwise)
            {
                Transaction.ResetForTests();
                Transaction.ScriptCommitStatusesForTests(ending);
                Transaction transaction = StartedTransaction(document, "tc12 ended " + ending);
                Assert(transaction.Commit() == ending,
                    "TC12 the fixture did not end the Transaction as " + ending);
                Assert(!TransactionCommit.RollBackIfStillStarted(transaction),
                    "TC12 a Transaction that Commit ended with " + ending + " was reported as a known discard");
                Assert(Transaction.RollBackCountForTests == 0,
                    "TC12 a Transaction that Commit ended with " + ending + " was rolled back");
            }

            // RollBack throws an ordinary exception: unconfirmed, nothing
            // escapes, and the Transaction is still Started.
            Transaction.ResetForTests();
            Transaction.ScriptRollBackFaultsForTests(new InvalidOperationException("tc12 secondary failure"));
            Transaction failing = StartedTransaction(document, "tc12 rollback throws");
            bool discarded = true;
            Exception escaped = null;
            try
            {
                discarded = TransactionCommit.RollBackIfStillStarted(failing);
            }
            catch (Exception exception)
            {
                escaped = exception;
            }

            Assert(escaped == null, "TC12 an ordinary RollBack failure escaped the cleanup: " + escaped);
            Assert(!discarded, "TC12 a RollBack that threw was reported as a known discard");
            Assert(Transaction.RollBackCountForTests == 1 && failing.GetStatus() == TransactionStatus.Started,
                "TC12 the throwing RollBack was not attempted exactly once, or changed the status");

            // The status query throws an ordinary exception: same result, and
            // RollBack is not attempted because the status is unknown.
            Transaction.ResetForTests();
            Transaction.ScriptGetStatusFaultsForTests(new InvalidOperationException("tc12 status failure"));
            Transaction unreadable = StartedTransaction(document, "tc12 status throws");
            discarded = true;
            escaped = null;
            try
            {
                discarded = TransactionCommit.RollBackIfStillStarted(unreadable);
            }
            catch (Exception exception)
            {
                escaped = exception;
            }

            Assert(escaped == null, "TC12 an ordinary status query failure escaped the cleanup: " + escaped);
            Assert(!discarded && Transaction.RollBackCountForTests == 0,
                "TC12 a failing status query was reported as a known discard, or RollBack was attempted blind");
            Transaction.ResetForTests();
        }

        // TC13: a fatal regeneration failure from the cleanup is not an
        // ordinary failure.  It reaches the caller unchanged, whichever call
        // raised it.
        private static void TestTC13TransactionCleanupLetsFatalRegenerationThrough()
        {
            Document document = new Document("b01-test-user", "B01 TC13");

            Transaction.ResetForTests();
            Exception fatalRollBack = new Autodesk.Revit.Exceptions.RegenerationFailedException("tc13 fatal from RollBack");
            Transaction.ScriptRollBackFaultsForTests(fatalRollBack);
            Transaction rollingBack = StartedTransaction(document, "tc13 rollback");
            Exception escaped = null;
            try
            {
                TransactionCommit.RollBackIfStillStarted(rollingBack);
            }
            catch (Exception exception)
            {
                escaped = exception;
            }

            Assert(Object.ReferenceEquals(escaped, fatalRollBack),
                "TC13 a fatal regeneration failure from RollBack did not reach the caller unchanged: " + escaped);
            Assert(Transaction.RollBackCountForTests == 1,
                "TC13 RollBack was not attempted exactly once");

            document.ClearPoisonForTests();
            Transaction.ResetForTests();
            Exception fatalStatus = new Autodesk.Revit.Exceptions.RegenerationFailedException("tc13 fatal from GetStatus");
            Transaction.ScriptGetStatusFaultsForTests(fatalStatus);
            Transaction querying = StartedTransaction(document, "tc13 status");
            escaped = null;
            try
            {
                TransactionCommit.RollBackIfStillStarted(querying);
            }
            catch (Exception exception)
            {
                escaped = exception;
            }

            Assert(Object.ReferenceEquals(escaped, fatalStatus),
                "TC13 a fatal regeneration failure from the status query did not reach the caller unchanged: " + escaped);
            Assert(Transaction.RollBackCountForTests == 0,
                "TC13 RollBack was attempted after the status query raised a fatal failure");
            Transaction.ResetForTests();
        }

        // TC14: the outcome of a failed operation whose rollback was not
        // confirmed.  It is not discarded, reports no commit status, keeps the
        // failure as its inner exception, and says what is known and nothing
        // more.
        private static void TestTC14NotConfirmedAfterFailureKeepsTheFailure()
        {
            Exception failure = new InvalidOperationException("tc14 original failure");
            TransactionNotCommittedException outcome = TransactionCommit.NotConfirmedAfterFailure(failure);

            Assert(!outcome.ChangesDiscarded && outcome.Status == null,
                "TC14 the outcome is classified as discarded or invents a commit status");
            Assert(Object.ReferenceEquals(outcome.InnerException, failure),
                "TC14 the original failure is not the inner exception");
            Assert(outcome.Message.Contains("did not confirm") &&
                outcome.Message.Contains("discarded") &&
                outcome.Message.Contains("Undo"),
                "TC14 the sentence does not say that Revit did not confirm the discard and where to check: " +
                outcome.Message);
            AssertNoCommitClaim(outcome.Message, "TC14");
            Assert(outcome.Message.EndsWith("The operation failed with: " + failure.Message, StringComparison.Ordinal) &&
                outcome.Message == TransactionCommit.DescribeNotConfirmedAfterFailure(failure),
                "TC14 the sentence does not end with the original failure's message, or has a second owner: " +
                outcome.Message);
            Assert(outcome is InvalidOperationException,
                "TC14 the outcome is not an InvalidOperationException, so existing generic catches would not see it as one");

            bool described = false;
            try
            {
                TransactionCommit.DescribeNotConfirmedAfterFailure(null);
                described = true;
            }
            catch (ArgumentNullException)
            {
            }

            Assert(!described, "TC14 the sentence was built without a failure to report");
        }

        // TC15: the SubTransaction cleanup confirms a discard only when its
        // RollBack returns RolledBack, exactly like the Transaction cleanup.
        // Any other returned status (Pending while failure handling is
        // delayed, Error, ...) leaves the changes possibly in the model.
        private static void TestTC15SubTransactionRollBackStatusDecidesTheDiscard()
        {
            Document document = new Document("b01-test-user", "B01 TC15");

            SubTransaction.ResetCountersForTests();
            SubTransaction.ScriptRollBackStatusesForTests(TransactionStatus.RolledBack);
            SubTransaction rolledBack = new SubTransaction(document);
            rolledBack.Start();
            Assert(TransactionCommit.RollBackIfStillStarted(rolledBack),
                "TC15 a RollBack that returned RolledBack was not reported as discarded");
            Assert(SubTransaction.RollBackCountForTests == 1 && rolledBack.GetStatus() == TransactionStatus.RolledBack,
                "TC15 the SubTransaction was not rolled back exactly once");

            TransactionStatus[] notRolledBack =
            {
                TransactionStatus.Pending,
                TransactionStatus.Error,
                TransactionStatus.Proceed,
                TransactionStatus.Committed,
                TransactionStatus.Started,
                TransactionStatus.Uninitialized
            };
            foreach (TransactionStatus returned in notRolledBack)
            {
                SubTransaction.ResetCountersForTests();
                SubTransaction.ScriptRollBackStatusesForTests(returned);
                SubTransaction unfinished = new SubTransaction(document);
                unfinished.Start();
                Assert(!TransactionCommit.RollBackIfStillStarted(unfinished),
                    "TC15 a RollBack that returned " + returned + " was reported as a known discard");
                Assert(SubTransaction.RollBackCountForTests == 1,
                    "TC15 the Started SubTransaction was not rolled back exactly once (RollBack returned " + returned + ")");
            }

            SubTransaction.ResetCountersForTests();
        }

        // TC06: the receipt repository commits its nested transaction through
        // the entry.  A commit that is not confirmed is a receipt failure the
        // repository reports, a SubTransaction that Commit ended is not rolled
        // back, and a failing RollBack keeps the original failure.
        private static void TestTC06ReceiptRepositoryCommitOutcomesAndCleanup()
        {
            Schema.ResetForTests();
            SubTransaction.ResetCountersForTests();

            TestContext committedContext = CreateContext("tc06-committed", 1600);
            OperationEvidenceReceiptRepository.ReceiptWriteResult committed;
            Assert(OperationEvidenceReceiptRepository.TryAppend(
                    committedContext.Document,
                    committedContext.Link,
                    Guid.NewGuid(),
                    out committed) &&
                committed.Succeeded &&
                SubTransaction.CommitCountForTests == 1 &&
                SubTransaction.RollBackCountForTests == 0,
                "TC06 a confirmed nested commit did not produce a receipt");

            TransactionStatus[] notConfirmed =
            {
                TransactionStatus.RolledBack,
                TransactionStatus.Pending,
                TransactionStatus.Error
            };
            foreach (TransactionStatus status in notConfirmed)
            {
                string label = "TC06 nested commit " + status;
                SubTransaction.ResetCountersForTests();
                TestContext context = CreateContext("tc06-" + status, 1610 + (int)status);
                SubTransaction.ScriptCommitStatusesForTests(status);

                OperationEvidenceReceiptRepository.ReceiptWriteResult result;
                bool appended = OperationEvidenceReceiptRepository.TryAppend(
                    context.Document,
                    context.Link,
                    Guid.NewGuid(),
                    out result);

                Assert(!appended && !result.Succeeded && result.Receipt == null,
                    label + ": a receipt was reported although the nested commit was not confirmed");
                Assert(result.FailureReason.StartsWith("RECEIPT_WRITE_FAILED: ", StringComparison.Ordinal) &&
                    result.FailureReason.Contains("did not confirm the nested change") &&
                    result.FailureReason.Contains(status.ToString()),
                    label + ": the failure reason does not carry the commit outcome: " + result.FailureReason);
                Assert(SubTransaction.RollBackCountForTests == 0,
                    label + ": a SubTransaction that Commit had ended was rolled back");
                if (status == TransactionStatus.RolledBack)
                {
                    OperationEvidenceReceiptRepository.OperationEvidenceReceipt receipt;
                    string readFailure;
                    Assert(context.Storage.WriteCount == 0 &&
                        !OperationEvidenceReceiptRepository.TryRead(
                            context.Document,
                            context.Link,
                            out receipt,
                            out readFailure),
                        label + ": a nested change that Revit rolled back is still readable");
                }
            }

            SubTransaction.ResetCountersForTests();
            TestContext faultContext = CreateContext("tc06-rollback-fault", 1620);
            faultContext.Storage.ThrowOnSet = true;
            SubTransaction.ScriptRollBackFaultsForTests(
                new InvalidOperationException("tc06 secondary rollback failure"));
            OperationEvidenceReceiptRepository.ReceiptWriteResult faulted;
            Assert(!OperationEvidenceReceiptRepository.TryAppend(
                    faultContext.Document,
                    faultContext.Link,
                    Guid.NewGuid(),
                    out faulted),
                "TC06 a failing write unexpectedly produced a receipt");
            Assert(SubTransaction.RollBackCountForTests == 1,
                "TC06 the Started nested transaction was not rolled back exactly once");
            Assert(faulted.FailureReason.Contains("synthetic DataStorage write failure") &&
                !faulted.FailureReason.Contains("tc06 secondary rollback failure"),
                "TC06 a failing RollBack replaced the original write failure: " + faulted.FailureReason);

            // A RollBack that returns Pending is not a known discard, but the
            // repository has nothing to do with that answer: the receipt write
            // failed, and the original write failure is still the one reported.
            SubTransaction.ResetCountersForTests();
            TestContext pendingContext = CreateContext("tc06-rollback-pending", 1630);
            pendingContext.Storage.ThrowOnSet = true;
            SubTransaction.ScriptRollBackStatusesForTests(TransactionStatus.Pending);
            OperationEvidenceReceiptRepository.ReceiptWriteResult unfinished;
            Assert(!OperationEvidenceReceiptRepository.TryAppend(
                    pendingContext.Document,
                    pendingContext.Link,
                    Guid.NewGuid(),
                    out unfinished) &&
                unfinished.Receipt == null,
                "TC06 a failing write with an unfinished RollBack unexpectedly produced a receipt");
            Assert(SubTransaction.RollBackCountForTests == 1 &&
                unfinished.FailureReason.Contains("synthetic DataStorage write failure"),
                "TC06 an unfinished RollBack changed the reported write failure: " + unfinished.FailureReason);
            SubTransaction.ResetCountersForTests();
        }

        // AW01: evidence for an already committed change is a separate result.
        // The non-throwing write reports a failure instead of throwing it, names
        // the file it meant to write, and owns the one sentence that says the
        // change is committed while its evidence is missing; Write itself still
        // throws.
        private static void TestAW01NonThrowingArtifactWrite()
        {
            string okName = "RWP-AW01-ok.last.txt";
            ArtifactWriteResult written = Phase1ArtifactWriter.TryWrite(okName, "aw01 contents");
            string okPath = Phase1ArtifactWriter.GetPath(okName);
            Assert(written.Written && written.FilePath == okPath && written.Error.Length == 0 &&
                File.ReadAllText(okPath) == "aw01 contents",
                "AW01 a successful write did not report the written file");
            Assert(written.DescribeAfterCommit("Evidence") == "Evidence: " + okPath,
                "AW01 a written file is not shown as 'label: path'");

            // A directory where the file belongs makes the write fail.
            string blockedName = "RWP-AW01-blocked.last.txt";
            string blockedPath = Phase1ArtifactWriter.GetPath(blockedName);
            Directory.CreateDirectory(blockedPath);
            ArtifactWriteResult blocked = Phase1ArtifactWriter.TryWrite(blockedName, "aw01 blocked");
            Assert(!blocked.Written && blocked.FilePath == blockedPath && blocked.Error.Length > 0,
                "AW01 a failed write was not returned with the intended path and the error");
            string sentence = blocked.DescribeAfterCommit("Evidence");
            Assert(sentence.StartsWith(
                    "The model change was committed, but its evidence file could not be written.",
                    StringComparison.Ordinal) &&
                sentence.Contains(blockedPath) && sentence.Contains(blocked.Error),
                "AW01 the committed-without-evidence sentence is missing its parts: " + sentence);
            bool writeThrew = false;
            try
            {
                Phase1ArtifactWriter.Write(blockedName, "aw01 blocked");
            }
            catch (Exception)
            {
                writeThrew = true;
            }

            Assert(writeThrew, "AW01 Write no longer throws for a target that cannot be written");

            // A name that GetPath refuses has no intended path to report.
            ArtifactWriteResult invalid = Phase1ArtifactWriter.TryWrite("sub" + Path.DirectorySeparatorChar + "name.txt", "aw01");
            Assert(!invalid.Written && invalid.FilePath.Length == 0 && invalid.Error.Length > 0 &&
                !invalid.DescribeAfterCommit("Evidence").Contains("Intended path"),
                "AW01 an unresolvable file name was not returned as a failure without a path");
        }

        private static void AssertLatestCommitPair(
            OperationEvidenceAttempt attempt,
            string phase4Path,
            string phase2Path,
            string label)
        {
            string phase4 = File.ReadAllText(phase4Path);
            string phase2 = File.ReadAllText(phase2Path);
            AssertLatestCommitText(attempt, phase4, label + " Phase4 latest");
            AssertLatestCommitText(attempt, phase2, label + " Phase2 latest");
            Assert(String.Equals(phase4, phase2, StringComparison.Ordinal),
                label + " latest and alias text diverged");
        }

        private static void AssertLatestCommitText(
            OperationEvidenceAttempt attempt,
            string text,
            string label)
        {
            Assert(text.Contains("Attempt: " + attempt.AttemptId.ToString("D")) &&
                text.Contains("Token: " + attempt.Token.ToString("D")),
                label + " does not identify the current attempt and token");
            Assert(text.Contains("Event: COMMIT_OBSERVED") &&
                text.Contains("Transaction outcome: COMMIT_OBSERVED"),
                label + " does not retain COMMIT_OBSERVED");
            Assert(CountExactLines(text, EvidenceOutcomePolicy.CommitObservationNotice) == 1,
                label + " does not contain exactly one fixed English commit notice");
            Assert(!text.Contains("Transaction outcome: UNCONFIRMED"),
                label + " contains an UNCONFIRMED transaction outcome");
        }

        private static int CountExactLines(string text, string expectedLine)
        {
            return (text ?? String.Empty)
                .Split(new[] { '\r', '\n' }, StringSplitOptions.None)
                .Count(line => String.Equals(line, expectedLine, StringComparison.Ordinal));
        }

        private static EvidenceOutcomeRecord NewRecord(
            Guid attemptId,
            Guid token,
            string recordId,
            string report)
        {
            return new EvidenceOutcomeRecord
            {
                SchemaVersion = EvidenceOutcomeRecord.Schema,
                ProcessSessionId = Guid.NewGuid().ToString("D"),
                DocumentSessionId = Guid.NewGuid().ToString("D"),
                AttemptId = attemptId.ToString("D"),
                Token = token.ToString("D"),
                LinkGuid = LinkGuid.ToString("D"),
                StorageUniqueId = "storage-s09",
                RecordId = recordId,
                EventId = Guid.NewGuid().ToString("D"),
                EventKind = "COMMIT_OBSERVED",
                RecordedUtc = DateTime.UtcNow.ToString("o"),
                BusinessOutcome = "SUCCEEDED",
                TransactionOutcome = "COMMIT_OBSERVED",
                EvidenceDelivery = "NOT_WRITTEN",
                Reason = EvidenceOutcomePolicy.CommitObservationNotice,
                Report = report
            };
        }

        internal static string HistoryDirectory()
        {
            string generated = Path.GetDirectoryName(Phase1ArtifactWriter.GetPath("RWP-B01-history-probe.txt"));
            string history = Path.Combine(generated, "worksharing-history");
            Directory.CreateDirectory(history);
            return history;
        }

        internal static string ReadAllGeneratedText()
        {
            string generated = Path.GetDirectoryName(Phase1ArtifactWriter.GetPath("RWP-B01-generated-probe.txt"));
            IEnumerable<string> paths = Directory.Exists(generated)
                ? Directory.GetFiles(generated, "*", SearchOption.AllDirectories)
                : Enumerable.Empty<string>();
            return String.Join("\n", paths
                .Where(path => !path.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                .Select(path => File.ReadAllText(path)));
        }

        private static int CountJournalMatches(string fragment)
        {
            string history = HistoryDirectory();
            return Directory.GetFiles(history, "RWP_AutoReflowOutcome.*.json")
                .Count(path => File.ReadAllText(path).Contains(fragment));
        }

        private static bool AnyJournalForToken(Guid token, string fragment)
        {
            string tokenText = token.ToString("D");
            string history = HistoryDirectory();
            return Directory.GetFiles(history, "RWP_AutoReflowOutcome.*.json")
                .Select(path => File.ReadAllText(path))
                .Any(text => text.Contains(tokenText) && text.Contains(fragment));
        }

        internal static bool AnyJournalForAttempt(Guid attemptId, string fragment)
        {
            string attemptText = attemptId.ToString("D");
            string history = HistoryDirectory();
            return Directory.GetFiles(history, "RWP_AutoReflowOutcome.*.json")
                .Select(path => File.ReadAllText(path))
                .Any(text => text.Contains(attemptText) && text.Contains(fragment));
        }

        internal static int CountJournalForToken(Guid token, string fragment)
        {
            string tokenText = token.ToString("D");
            string history = HistoryDirectory();
            return Directory.GetFiles(history, "RWP_AutoReflowOutcome.*.json")
                .Select(path => File.ReadAllText(path))
                .Count(text => text.Contains(tokenText) && text.Contains(fragment));
        }

        internal static IList<string> JournalTextsForToken(Guid token)
        {
            return JournalPathsForToken(token)
                .Select(path => File.ReadAllText(path))
                .ToList();
        }

        private static IList<string> JournalPathsForToken(Guid token)
        {
            string tokenText = token.ToString("D");
            string history = HistoryDirectory();
            return Directory.GetFiles(history, "RWP_AutoReflowOutcome.*.json")
                .Where(path => File.ReadAllText(path).Contains(tokenText))
                .ToList();
        }

        private static string JsonField(string json, string name)
        {
            System.Text.RegularExpressions.Match match =
                System.Text.RegularExpressions.Regex.Match(
                    json ?? String.Empty,
                    "\\\"" + name + "\\\":\\\"([^\\\"]*)\\\"");
            return match.Success ? match.Groups[1].Value : String.Empty;
        }

        private static string Sha256(string path)
        {
            using (FileStream stream = File.OpenRead(path))
            using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
            {
                return String.Concat(sha.ComputeHash(stream).Select(value => value.ToString("x2")));
            }
        }

        internal static void Assert(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }
    }
}
