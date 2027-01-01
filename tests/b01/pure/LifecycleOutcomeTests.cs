using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using RevitWordImporter.Docx;
using RevitWordImporter.Revit;

// LC cases for the real LinkLifecycleService.cs: how each of its four
// operations ends its transaction when the commit is not confirmed or an
// ordinary failure interrupts the mutation.  The cases run every operation, so
// a catch that stops using the shared cleanup is seen on that operation alone.
// The collaborators that need Revit are same-name stand-ins (the three below,
// and the ones in FrameReflowFailureTests.cs and ManagedFrameRepositoryAdapter.cs
// that these cases extended); they hold no product constants or messages and
// only report what a test scripted.  ManageLinksCommand.RunLifecycle (the
// dialog) is not compiled here: the cases assert the exception it receives.

namespace RevitWordImporter.Revit
{
    internal static partial class LinkLifecycleService
    {
        internal static Document FatalMutationDocumentForTests { get; set; }
        internal static Exception FatalMutationFailureForTests { get; set; }

        static partial void OnMutationApplied(string stage)
        {
            if (FatalMutationFailureForTests != null)
            {
                FatalMutationDocumentForTests.RaiseForTests(FatalMutationFailureForTests);
            }
        }
    }

    // Stands for the collaborator that changes frames inside the lifecycle
    // transaction.  It is the first collaborator Reassign, Assign and Cleanup
    // call after their transaction started, so a scripted fault is an ordinary
    // failure in the middle of the mutation.
    internal static class FrameAssignmentService
    {
        public static Exception FaultForTests { get; set; }

        public static void ResetForTests()
        {
            FaultForTests = null;
        }

        public static void Assign(
            Document document,
            ImportLinkRecord link,
            ManagedFrameRecord record,
            bool cleanupLegacyProbe)
        {
            document.RecordNativeAccess("FrameAssignmentService.Assign");
            RaiseScriptedFault(document);
        }

        public static void CleanupLegacyProbe(Document document, FamilyInstance frame, ManagedFrameRecord record)
        {
            document.RecordNativeAccess("FrameAssignmentService.CleanupLegacyProbe");
            RaiseScriptedFault(document);
        }

        private static void RaiseScriptedFault(Document document)
        {
            if (FaultForTests != null)
            {
                document.RaiseForTests(FaultForTests);
            }
        }
    }

    // Only the members LinkLifecycleService reads.  No test note carries an
    // ownership marker, so no link owns a generated note.
    internal sealed class GeneratedTextNoteRecord
    {
        public ElementId NoteId { get; set; }
        public Guid LinkGuid { get; set; }
        public Guid FrameGuid { get; set; }
    }

    internal static class GeneratedTextNoteMetadata
    {
        public static IList<GeneratedTextNoteRecord> GetForLink(Document document, Guid linkGuid)
        {
            document.RecordNativeAccess("GeneratedTextNoteMetadata.GetForLink");
            return new List<GeneratedTextNoteRecord>();
        }

        public static bool TryGet(TextNote note, out GeneratedTextNoteRecord record)
        {
            note.NativeAccess("GeneratedTextNoteMetadata.TryGet");
            record = null;
            return false;
        }
    }
}

namespace RwpB01EvidenceTests
{
    internal static class LifecycleOutcomeTests
    {
        private enum LifecycleOperation
        {
            ReassignFrame,
            AssignShell,
            CleanupLegacyToShell,
            DeleteLink
        }

        private static readonly LifecycleOperation[] Operations =
        {
            LifecycleOperation.ReassignFrame,
            LifecycleOperation.AssignShell,
            LifecycleOperation.CleanupLegacyToShell,
            LifecycleOperation.DeleteLink
        };

        private sealed class LifecycleFixture
        {
            public Func<LinkLifecycleResult> Run { get; set; }
        }

        private static int _nextElementId = 91000;
        private static Document LifecycleDocumentForTests;

        // BL02: reassignment renders the target link through the real baseline
        // entry, using the prepared snapshot and the target's caller frame list.
        internal static void TestLifecycleRenderRecordsBaselineThroughRealEntry()
        {
            ResetStandIns();
            Document document = new Document("lc-user", "LC baseline " + Guid.NewGuid().ToString("N"));
            ViewSheet sheet = new ViewSheet(document, NextElementId(), "LC-101");
            ImportLinkRecord source = AddLink(document, sheet, "lc-source-a.docx");
            ImportLinkRecord target = AddLink(document, sheet, "lc-source-b.docx");
            ManagedFrameRecord frame = AddFrame(document, source.LinkGuid);
            FrameLinkMetadata.BindForTests(document.GetElement(frame.FrameId) as FamilyInstance, source.LinkGuid);

            // Assignment does not move repository membership in this stand-in.
            // An existing target frame makes the real service render the target.
            ManagedFrameRecord targetFrame = AddFrame(document, target.LinkGuid);
            ImportLinkRecord renderedTarget = null;
            IList<ManagedFrameRecord> targetFramesAtRender = null;
            RwpStylePreset targetStyleAtRender = null;
            int targetRenderStart = -1;
            SyntheticCallLog.Reset();
            NativeLayoutRenderer.RenderObserverForTests = delegate(Document renderDocument)
            {
                ImportLinkRecord rendered = NativeLayoutRenderer.LastLinkForTests;
                if (rendered.LinkGuid != target.LinkGuid)
                {
                    return;
                }

                Program.Assert(Object.ReferenceEquals(document, renderDocument) &&
                    NativeLayoutRenderer.LastFramesForTests != null &&
                    NativeLayoutRenderer.LastFramesForTests.Contains(targetFrame) &&
                    Object.ReferenceEquals(
                        ManagedFrameRepository.LastFramesForLinkForTests,
                        NativeLayoutRenderer.LastFramesForTests),
                    "BL02: target rendering did not use the target's repository frame list");
                renderedTarget = rendered;
                targetFramesAtRender = ManagedFrameRepository.LastFramesForLinkForTests;
                targetStyleAtRender = NativeLayoutRenderer.LastStyleForTests;
                targetRenderStart = SyntheticCallLog.Snapshot().Count;
            };

            long refreshStarted = DateTime.UtcNow.Ticks;
            LinkLifecycleResult result;
            try
            {
                result = LinkLifecycleService.ReassignFrame(document, frame.FrameGuid, target.LinkGuid);
            }
            finally
            {
                NativeLayoutRenderer.RenderObserverForTests = null;
            }

            ImportLinkRecord recordedTarget = LinkRenderStateRepository.LastSuccessfulLinkForTests;
            Program.Assert(result != null && result.TargetRenderCompleted &&
                renderedTarget != null && targetRenderStart >= 0 &&
                recordedTarget != null && recordedTarget.LinkGuid == target.LinkGuid &&
                recordedTarget.SourcePath == target.SourcePath &&
                recordedTarget.SourceHash == DocxImportService.SourceHashFor(target.SourcePath) &&
                recordedTarget.ParserVersion == DocxImportService.ParserVersion &&
                recordedTarget.LastRefreshUtcTicks >= refreshStarted &&
                recordedTarget.LastRefreshUtcTicks <= DateTime.UtcNow.Ticks,
                "BL02: the rendered target did not receive its snapshot hash, parser version, and refresh time");
            List<string> calls = SyntheticCallLog.Snapshot();
            int upsert = calls.IndexOf(SyntheticCallLog.LinkUpsert, targetRenderStart);
            int merge = calls.IndexOf(SyntheticCallLog.ProjectMerge);
            int indexSave = calls.IndexOf(SyntheticCallLog.LinkIndexSave, targetRenderStart);
            int fingerprint = calls.IndexOf(StandInCall.Fingerprint, targetRenderStart);
            int baseline = calls.IndexOf(StandInCall.BaselineMark, targetRenderStart);
            Program.Assert(upsert >= targetRenderStart && merge >= 0 && merge < targetRenderStart && indexSave > upsert && fingerprint > indexSave && baseline > fingerprint &&
                upsert == calls.LastIndexOf(SyntheticCallLog.LinkUpsert) &&
                merge == calls.LastIndexOf(SyntheticCallLog.ProjectMerge) &&
                indexSave == calls.LastIndexOf(SyntheticCallLog.LinkIndexSave) &&
                fingerprint == calls.LastIndexOf(StandInCall.Fingerprint) &&
                baseline == calls.LastIndexOf(StandInCall.BaselineMark),
                "BL02: target baseline calls were not ordered once each as project merge, upsert, link index save, fingerprint, mark: " +
                String.Join(" > ", calls));
            Program.Assert(targetFramesAtRender != null &&
                Object.ReferenceEquals(targetFramesAtRender, ManagedFrameRepository.LastIndexSaveFramesForTests) &&
                Object.ReferenceEquals(targetFramesAtRender, LayoutInputFingerprintService.LastFramesForTests),
                "BL02: index and fingerprint must receive the exact frame list used for target rendering");
            Program.Assert(Object.ReferenceEquals(renderedTarget, recordedTarget) &&
                Object.ReferenceEquals(renderedTarget, ManagedFrameRepository.LastUpsertedLinkForTests) &&
                Object.ReferenceEquals(renderedTarget, LayoutInputFingerprintService.LastLinkForTests) &&
                Object.ReferenceEquals(document, ManagedFrameRepository.LastUpsertDocumentForTests) &&
                Object.ReferenceEquals(document, LayoutInputFingerprintService.LastDocumentForTests) &&
                Object.ReferenceEquals(document, LinkRenderStateRepository.LastSuccessfulDocumentForTests),
                "BL02: target baseline bookkeeping used a different document or link record from rendering");
            Program.Assert(targetStyleAtRender != null &&
                Object.ReferenceEquals(targetStyleAtRender, LayoutInputFingerprintService.LastStyleForTests),
                "BL02: the fingerprint did not receive the style used for target rendering");
            Program.Assert(LayoutInputFingerprintService.LastFingerprintForTests != null &&
                LinkRenderStateRepository.LastSuccessfulFingerprintForTests ==
                    LayoutInputFingerprintService.LastFingerprintForTests,
                "BL02: the successful baseline did not receive the computed fingerprint");
        }

        internal static void TestUnresolvedLinkStopsBeforeTransaction()
        {
            ResetStandIns();
            Document document = new Document("lc-user", "LC unresolved " + Guid.NewGuid().ToString("N"));
            ViewSheet sheet = new ViewSheet(document, NextElementId(), "LC-102");
            ImportLinkRecord link = AddLink(document, sheet, "lc-unresolved.docx");
            link.HasLinkIndex = true;
            link.LinkIndexResolved = false;
            link.LinkResolutionError = "The link frame index is ambiguous.";
            bool rejected = false;
            try { LinkLifecycleService.DeleteLink(document, link.LinkGuid); }
            catch (LinkFramesUnresolvedException) { rejected = true; }
            Program.Assert(rejected && Transaction.StartCountForTests == 0,
                "BL03: an unresolved link opened a lifecycle transaction");
        }

        // LC01: Revit rolled the commit back.  The operation fails with the
        // discarded outcome unchanged, which is what lets the dialog say that
        // nothing was committed, and no second RollBack is attempted on a
        // transaction that already ended.
        internal static void TestCommitRolledBackReportsADiscardedOutcome()
        {
            foreach (LifecycleOperation operation in Operations)
            {
                string label = "LC01 " + operation;

                // Control: with nothing scripted the fixture reaches a committed
                // result, so the failure below comes from the scripted status.
                LifecycleFixture control = NewFixture(operation);
                Program.Assert(control.Run() != null &&
                    Transaction.StartCountForTests == 1 && Transaction.RollBackCountForTests == 0,
                    label + ": the fixture does not reach a committed result");

                LifecycleFixture fixture = NewFixture(operation);
                Transaction.ScriptCommitStatusesForTests(TransactionStatus.RolledBack);
                Exception thrown = RunExpectingFailure(fixture, label);

                TransactionNotCommittedException typed = thrown as TransactionNotCommittedException;
                Program.Assert(typed != null && typed.ChangesDiscarded &&
                    typed.Status == TransactionStatus.RolledBack && typed.InnerException == null &&
                    typed.Message == TransactionCommit.Describe(TransactionStatus.RolledBack),
                    label + ": a rolled-back commit did not reach the caller as the discarded outcome: " + thrown);
                Program.Assert(Transaction.RollBackCountForTests == 0,
                    label + ": a transaction Revit reported as RolledBack was rolled back again");
            }
        }

        // LC02: Revit does not confirm the commit (Pending or Error).  The
        // not-confirmed outcome reaches the caller with its own status and
        // sentence, and nothing is rolled back: the transaction already ended,
        // and Revit's failure handling may still decide it.
        internal static void TestUnconfirmedCommitIsNotReportedAsDiscarded()
        {
            foreach (LifecycleOperation operation in Operations)
            {
                foreach (TransactionStatus status in new[] { TransactionStatus.Pending, TransactionStatus.Error })
                {
                    string label = "LC02 " + operation + " commit " + status;
                    LifecycleFixture fixture = NewFixture(operation);
                    Transaction.ScriptCommitStatusesForTests(status);
                    Exception thrown = RunExpectingFailure(fixture, label);

                    TransactionNotCommittedException typed = thrown as TransactionNotCommittedException;
                    Program.Assert(typed != null && !typed.ChangesDiscarded && typed.Status == status &&
                        typed.InnerException == null && typed.Message == TransactionCommit.Describe(status),
                        label + ": the not-confirmed commit did not reach the caller as it is: " + thrown);
                    Program.Assert(Transaction.RollBackCountForTests == 0,
                        label + ": a transaction that Commit already ended was rolled back");
                }
            }
        }

        // LC03: an ordinary failure, and Revit does not confirm the rollback
        // (RollBack returns a status other than RolledBack).  The changes may
        // still be in the model, so the original exception, which reads as
        // "nothing was committed", must not reach the caller alone.
        internal static void TestUnconfirmedRollBackAfterFailureIsNotReportedAsNothingCommitted()
        {
            foreach (LifecycleOperation operation in Operations)
            {
                foreach (TransactionStatus status in new[] { TransactionStatus.Pending, TransactionStatus.Error })
                {
                    string label = "LC03 " + operation + " rollback " + status;
                    LifecycleFixture fixture = NewFixture(operation);
                    Exception failure = new InvalidOperationException("lc03 mutation failure " + operation);
                    ArmOrdinaryFailure(operation, failure);
                    Transaction.ScriptRollBackStatusesForTests(status);

                    Exception thrown = RunExpectingFailure(fixture, label);

                    AssertNotConfirmedWithOriginalInside(thrown, failure, label);
                    Program.Assert(Transaction.RollBackCountForTests == 1,
                        label + ": the Started transaction was not rolled back exactly once");
                }
            }
        }

        // LC04: an ordinary failure, and the cleanup itself fails: RollBack
        // throws, or the status query does.  The discard is unconfirmed, and the
        // exception from the cleanup must not replace the original failure.
        internal static void TestFailingCleanupAfterFailureKeepsTheOriginalFailureInside()
        {
            foreach (LifecycleOperation operation in Operations)
            {
                string label = "LC04 " + operation + " rollback throws";
                LifecycleFixture fixture = NewFixture(operation);
                Exception failure = new InvalidOperationException("lc04 mutation failure " + operation);
                Exception rollBackFault = new InvalidOperationException("lc04 rollback failure " + operation);
                ArmOrdinaryFailure(operation, failure);
                Transaction.ScriptRollBackFaultsForTests(rollBackFault);

                Exception thrown = RunExpectingFailure(fixture, label);

                AssertNotConfirmedWithOriginalInside(thrown, failure, label);
                Program.Assert(Transaction.RollBackCountForTests == 1,
                    label + ": RollBack was not attempted exactly once");
                Program.Assert(!Object.ReferenceEquals(thrown.InnerException, rollBackFault),
                    label + ": the RollBack failure replaced the original failure");

                label = "LC04 " + operation + " status query throws";
                fixture = NewFixture(operation);
                failure = new InvalidOperationException("lc04 mutation failure " + operation);
                ArmOrdinaryFailure(operation, failure);
                Transaction.ScriptGetStatusFaultsForTests(new InvalidOperationException("lc04 status failure"));

                thrown = RunExpectingFailure(fixture, label);

                AssertNotConfirmedWithOriginalInside(thrown, failure, label);
                Program.Assert(Transaction.RollBackCountForTests == 0,
                    label + ": RollBack was attempted although the status could not be read");
            }
        }

        // LC05: an ordinary failure and a confirmed rollback.  The original
        // exception reaches the caller unchanged (the same object), so the
        // dialog may still say nothing was committed.
        internal static void TestConfirmedRollBackRethrowsTheOriginalFailureUnchanged()
        {
            foreach (LifecycleOperation operation in Operations)
            {
                string label = "LC05 " + operation;
                LifecycleFixture fixture = NewFixture(operation);
                Exception failure = new InvalidOperationException("lc05 mutation failure " + operation);
                ArmOrdinaryFailure(operation, failure);

                Exception thrown = RunExpectingFailure(fixture, label);

                Program.Assert(Object.ReferenceEquals(thrown, failure),
                    label + ": the original failure did not reach the caller unchanged: " + thrown);
                Program.Assert(Transaction.StartCountForTests == 1 && Transaction.RollBackCountForTests == 1,
                    label + ": the transaction was not started and rolled back exactly once");
            }
        }

        // LC06: a fatal regeneration failure raised while rolling back is not
        // an ordinary failure.  It reaches the caller as it is: not wrapped, and
        // not replaced by the failure that led to the rollback.
        internal static void TestFatalRegenerationFromRollBackReachesTheCaller()
        {
            foreach (LifecycleOperation operation in Operations)
            {
                string label = "LC06 " + operation;
                LifecycleFixture fixture = NewFixture(operation);
                Exception failure = new InvalidOperationException("lc06 mutation failure " + operation);
                Exception fatal = new Autodesk.Revit.Exceptions.RegenerationFailedException("lc06 fatal " + operation);
                ArmOrdinaryFailure(operation, failure);
                Transaction.ScriptRollBackFaultsForTests(fatal);

                Exception thrown = RunExpectingFailure(fixture, label);

                Program.Assert(Object.ReferenceEquals(thrown, fatal),
                    label + ": the fatal regeneration failure did not reach the caller unchanged: " + thrown);
            }
        }

        // LC07: a fatal regeneration failure after the mutation skips status
        // inspection, attempts one rollback, and reaches the caller unchanged.
        internal static void TestFatalMutationRegenerationUsesFatalCleanup()
        {
            foreach (LifecycleOperation operation in Operations)
            {
                string label = "LC07 " + operation;
                LifecycleFixture fixture = NewFixture(operation);
                Document.ResetPoisonStateForTests();
                Exception fatal = new Autodesk.Revit.Exceptions.RegenerationFailedException("lc07 fatal " + operation);
                LinkLifecycleService.FatalMutationDocumentForTests = LifecycleDocumentForTests;
                LinkLifecycleService.FatalMutationFailureForTests = fatal;
                Document.ThrowOnPoisonAccessForTests = true;

                Exception thrown;
                try
                {
                    thrown = RunExpectingFailure(fixture, label);
                }
                finally
                {
                    LinkLifecycleService.FatalMutationDocumentForTests = null;
                    LinkLifecycleService.FatalMutationFailureForTests = null;
                }

                Program.Assert(Object.ReferenceEquals(thrown, fatal),
                    label + ": the original fatal exception did not reach the caller unchanged");
                Program.Assert(Transaction.RollBackCountForTests == 1,
                    label + ": fatal cleanup did not attempt exactly one RollBack");
                IList<string> cleanupAccesses = Document.PostFatalCleanupAccessLogForTests;
                Program.Assert(cleanupAccesses.Count == 1 && cleanupAccesses[0] == "Transaction.RollBack",
                    label + ": cleanup made an access other than the one RollBack");
                Program.Assert(Document.PoisonAccessCountForTests == 0,
                    label + ": a document member was queried after the fatal failure");
            }
        }

        // The not-confirmed outcome of a failed operation: not discarded, no
        // commit status, TransactionCommit's own sentence, and the original
        // failure kept as the inner exception.
        private static void AssertNotConfirmedWithOriginalInside(Exception thrown, Exception failure, string label)
        {
            TransactionNotCommittedException typed = thrown as TransactionNotCommittedException;
            Program.Assert(typed != null && !typed.ChangesDiscarded && typed.Status == null,
                label + ": the caller did not get a not-confirmed, status-free outcome: " + thrown);
            Program.Assert(Object.ReferenceEquals(typed.InnerException, failure),
                label + ": the original failure is not the inner exception: " + typed.InnerException);
            Program.Assert(typed.Message == TransactionCommit.NotConfirmedAfterFailure(failure).Message,
                label + ": the message is not TransactionCommit's not-confirmed sentence: " + typed.Message);
        }

        private static Exception RunExpectingFailure(LifecycleFixture fixture, string label)
        {
            try
            {
                fixture.Run();
            }
            catch (Exception exception)
            {
                return exception;
            }

            throw new InvalidOperationException(label + ": the operation returned a result although its transaction did not commit");
        }

        // One failure inside the mutation, raised by the first collaborator the
        // operation calls after its transaction started.
        private static void ArmOrdinaryFailure(LifecycleOperation operation, Exception failure)
        {
            if (operation == LifecycleOperation.DeleteLink)
            {
                ManagedFrameRepository.RegisterManagedFrameFaultForTests = failure;
                return;
            }

            FrameAssignmentService.FaultForTests = failure;
        }

        private static void ResetStandIns()
        {
            ManagedFrameRepository.ResetForTests();
            Transaction.ResetForTests();
            FrameAssignmentService.ResetForTests();
            FrameLinkMetadata.ResetForTests();
            LinkRenderStateRepository.ResetForTests();
            NativeLayoutRenderer.ResetForTests();
            DocxImportService.ResetForTests();
            LayoutInputFingerprintService.ResetForTests();
        }

        // A fresh document with two links on one sheet and the one frame the
        // operation needs, set up so the operation reaches its transaction.
        private static LifecycleFixture NewFixture(LifecycleOperation operation)
        {
            ResetStandIns();
            Document document = new Document("lc-user", "LC " + Guid.NewGuid().ToString("N"));
            LifecycleDocumentForTests = document;
            ViewSheet sheet = new ViewSheet(document, NextElementId(), "LC-101");
            ImportLinkRecord source = AddLink(document, sheet, "lc-source-a.docx");
            ImportLinkRecord target = AddLink(document, sheet, "lc-source-b.docx");

            switch (operation)
            {
                case LifecycleOperation.ReassignFrame:
                    {
                        ManagedFrameRecord frame = AddFrame(document, source.LinkGuid);
                        FrameLinkMetadata.BindForTests(document.GetElement(frame.FrameId) as FamilyInstance, source.LinkGuid);
                        return new LifecycleFixture
                        {
                            Run = delegate { return LinkLifecycleService.ReassignFrame(document, frame.FrameGuid, target.LinkGuid); }
                        };
                    }

                case LifecycleOperation.AssignShell:
                    {
                        ManagedFrameRecord shell = AddFrame(document, Guid.Empty);
                        Viewport viewport = new Viewport(document, NextElementId(), sheet.Id);
                        document.AddElementForTests(viewport);
                        shell.ViewportId = viewport.IdForTests;
                        return new LifecycleFixture
                        {
                            Run = delegate { return LinkLifecycleService.AssignShell(document, shell.FrameGuid, target.LinkGuid, false); }
                        };
                    }

                case LifecycleOperation.CleanupLegacyToShell:
                    {
                        ManagedFrameRecord legacy = AddFrame(document, Guid.Empty);
                        TextNote note = new TextNote(document, NextElementId());
                        document.AddElementForTests(note);
                        legacy.TextNoteId = note.IdForTests;
                        return new LifecycleFixture
                        {
                            Run = delegate { return LinkLifecycleService.CleanupLegacyToShell(document, legacy.FrameGuid); }
                        };
                    }

                default:
                    {
                        ManagedFrameRecord assigned = AddFrame(document, source.LinkGuid);
                        FrameLinkMetadata.BindForTests(document.GetElement(assigned.FrameId) as FamilyInstance, source.LinkGuid);
                        return new LifecycleFixture
                        {
                            Run = delegate { return LinkLifecycleService.DeleteLink(document, source.LinkGuid); }
                        };
                    }
            }
        }

        private static ImportLinkRecord AddLink(Document document, ViewSheet sheet, string sourcePath)
        {
            ImportLinkRecord link = new ImportLinkRecord
            {
                LinkGuid = Guid.NewGuid(),
                SourcePath = sourcePath,
                SheetId = sheet.Id
            };
            ManagedFrameRepository.AddImportLinkForTests(document, link);
            return link;
        }

        // A frame with no note and no viewport yet, filed under the link that
        // owns it (Guid.Empty for a shell that belongs to no link).
        private static ManagedFrameRecord AddFrame(Document document, Guid linkKey)
        {
            ManagedFrameRecord record = new ManagedFrameRecord
            {
                FrameGuid = Guid.NewGuid(),
                FrameId = new ElementId(NextElementId()),
                TextNoteId = ElementId.InvalidElementId,
                DraftingViewId = ElementId.InvalidElementId,
                ViewportId = ElementId.InvalidElementId,
                FlowOrder = 0,
                RequiredViewScale = 1
            };
            document.AddElementForTests(new FamilyInstance(document, record.FrameId.IntegerValue));
            ManagedFrameRepository.AddManagedFrameForTests(document, linkKey, record);
            return record;
        }

        private static int NextElementId()
        {
            return _nextElementId++;
        }
    }
}
