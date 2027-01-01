using System;
using Autodesk.Revit.DB;
using RevitWordImporter.Revit;

namespace RwpB01EvidenceTests
{
    internal static class TransactionCommitCleanupTests
    {
        internal static void TestFatalAbandonmentReturnsOnlyObservedRollback()
        {
            Document.ResetPoisonStateForTests();
            Transaction.ResetForTests();
            SubTransaction.ResetCountersForTests();
            Document document = new Document("cleanup", "cleanup");
            Transaction transaction = new Transaction(document, "cleanup");
            transaction.Start();
            Program.Assert(TransactionCommit.AbandonAfterFatalRegeneration(transaction, true),
                "A top-level RolledBack return must be confirmed.");
            Program.Assert(!TransactionCommit.AbandonAfterFatalRegeneration(transaction, false),
                "A transaction that never started must not report a rollback.");
            Transaction unconfirmed = new Transaction(document, "unconfirmed");
            unconfirmed.Start();
            Transaction.ScriptRollBackStatusesForTests(TransactionStatus.Pending);
            Program.Assert(!TransactionCommit.AbandonAfterFatalRegeneration(unconfirmed, true),
                "A non-RolledBack top-level status must not be confirmed.");

            SubTransaction sub = new SubTransaction(document);
            sub.Start();
            Program.Assert(TransactionCommit.AbandonAfterFatalRegeneration(sub, true),
                "A nested RolledBack return must be confirmed.");
            Program.Assert(Transaction.GetStatusCountForTests == 0 &&
                SubTransaction.GetStatusCountForTests == 0 && Document.PoisonAccessCountForTests == 0,
                "Fatal abandonment must not query transaction status.");
        }

        internal static void TestFatalAbandonmentSwallowsRollbackFault()
        {
            SubTransaction.ResetCountersForTests();
            Document document = new Document("cleanup", "cleanup");
            SubTransaction sub = new SubTransaction(document);
            sub.Start();
            SubTransaction.ScriptRollBackFaultsBeforeAnyChangeForTests(
                new InvalidOperationException("rollback fault"));
            Program.Assert(!TransactionCommit.AbandonAfterFatalRegeneration(sub, true),
                "A throwing rollback must be unconfirmed.");
            Transaction transaction = new Transaction(document, "cleanup");
            transaction.Start();
            Transaction.ScriptRollBackFaultsForTests(new InvalidOperationException("rollback fault"));
            Program.Assert(!TransactionCommit.AbandonAfterFatalRegeneration(transaction, true),
                "A throwing top-level rollback must be unconfirmed.");
        }

        internal static void TestGroupDisposeSuppressesAfterFatalOrObservedClosure()
        {
            TransactionGroup.ResetForTests();
            Document document = new Document("cleanup", "cleanup");
            InvalidOperationException ordinaryFailure = new InvalidOperationException("ordinary dispose");
            TransactionGroup.ScriptDisposeFaultsForTests(ordinaryFailure);
            Exception ordinaryReported = TransactionCommit.DisposeOwned(new TransactionGroup(document, "cleanup"));
            Program.Assert(Object.ReferenceEquals(ordinaryReported, ordinaryFailure),
                "An ordinary group Dispose failure must be suppressed and returned.");

            Autodesk.Revit.Exceptions.RegenerationFailedException fatalFailure =
                new Autodesk.Revit.Exceptions.RegenerationFailedException("fatal dispose");
            TransactionGroup.ScriptDisposeFaultsForTests(fatalFailure);
            Exception fatalReported = TransactionCommit.DisposeOwned(new TransactionGroup(document, "fatal"));
            Program.Assert(Object.ReferenceEquals(fatalReported, fatalFailure),
                "A fatal group Dispose failure must be suppressed and returned.");

            TransactionGroup.ScriptAssimilateOutcomesForTests(TransactionStatus.Committed);
            TransactionGroup closedGroup = new TransactionGroup(document, "closed");
            GroupClosureResult closure = TransactionCommit.CloseGroup(closedGroup, GroupClosureOperation.Assimilate);
            TransactionGroup.ScriptDisposeFaultsForTests(new InvalidOperationException("observed closure"));
            Exception closureDisposeFailure = TransactionCommit.DisposeOwned(closedGroup);
            Program.Assert(closure.Confirmed && closureDisposeFailure is InvalidOperationException,
                "Dispose must not replace a group closure result already observed.");

            TransactionGroup.ScriptDisposeFaultsForTests(new InvalidOperationException("ordinary"));
            Exception unownedResult = TransactionCommit.DisposeOwned(new TransactionGroup(document, "cleanup"));
            Program.Assert(unownedResult is InvalidOperationException,
                "Dispose without a prior closure must report its ordinary failure as data.");
        }

        internal static void TestFatalTransactionDisposeIsReportedAfterFatalCleanup()
        {
            Transaction.ResetForTests();
            Document document = new Document("cleanup", "cleanup");
            Transaction transaction = new Transaction(document, "cleanup");
            transaction.Start();
            Autodesk.Revit.Exceptions.RegenerationFailedException fatal =
                new Autodesk.Revit.Exceptions.RegenerationFailedException("fatal transaction dispose");
            Transaction.ScriptDisposeFaultsForTests(fatal);

            Exception reported = TransactionCommit.DisposeOwnedReporting(transaction, true);
            Program.Assert(Object.ReferenceEquals(reported, fatal),
                "A fatal transaction Dispose failure must stay suppressed and be reported to its owner.");
        }

        internal static void TestGroupClosureCapturesStatusAndOrdinaryFaultOnce()
        {
            Document document = new Document("cleanup", "cleanup");
            TransactionGroup.ResetForTests();
            TransactionGroup.ScriptAssimilateOutcomesForTests(TransactionStatus.Committed);
            GroupClosureResult success = TransactionCommit.CloseGroup(
                new TransactionGroup(document, "cleanup"), GroupClosureOperation.Assimilate);
            Program.Assert(success.Operation == GroupClosureOperation.Assimilate &&
                success.Status == TransactionStatus.Committed && !success.Threw &&
                TransactionGroup.AssimilateCountForTests == 1,
                "Assimilate must be called once and its status recorded.");

            TransactionGroup.ScriptRollBackOutcomesForTests(TransactionStatus.RolledBack);
            GroupClosureResult rolledBack = TransactionCommit.CloseGroup(
                new TransactionGroup(document, "cleanup"), GroupClosureOperation.RollBack);
            Program.Assert(rolledBack.Operation == GroupClosureOperation.RollBack &&
                rolledBack.Status == TransactionStatus.RolledBack && !rolledBack.Threw &&
                TransactionGroup.RollBackCountForTests == 1,
                "RollBack must be called once and its status recorded.");

            TransactionGroup.ScriptRollBackFaultsForTests(new InvalidOperationException("group fault"));
            GroupClosureResult failure = TransactionCommit.CloseGroup(
                new TransactionGroup(document, "cleanup"), GroupClosureOperation.RollBack);
            Program.Assert(failure.Operation == GroupClosureOperation.RollBack &&
                !failure.Status.HasValue && failure.Threw && TransactionGroup.RollBackCountForTests == 2,
                "An ordinary group exception must be captured without retry.");
        }

        internal static void TestGroupClosureCapturesFatalFault()
        {
            TransactionGroup.ResetForTests();
            Document document = new Document("cleanup", "cleanup");
            Autodesk.Revit.Exceptions.RegenerationFailedException fatal =
                new Autodesk.Revit.Exceptions.RegenerationFailedException("fatal");
            TransactionGroup.ScriptAssimilateFaultsForTests(fatal);
            GroupClosureResult result = TransactionCommit.CloseGroup(
                new TransactionGroup(document, "cleanup"), GroupClosureOperation.Assimilate);
            Program.Assert(Object.ReferenceEquals(result.Failure, fatal) && result.FatalRegeneration &&
                result.Threw && !result.Confirmed && !result.EndedGroup &&
                TransactionGroup.AssimilateCountForTests == 1,
                "A fatal group exception must be captured as fatal after one operation.");
        }

        internal static void TestGroupClosureConfirmedClassification()
        {
            GroupClosureResult assimilated = new GroupClosureResult(
                GroupClosureOperation.Assimilate, TransactionStatus.Committed, false, null);
            GroupClosureResult rolledBack = new GroupClosureResult(
                GroupClosureOperation.RollBack, TransactionStatus.RolledBack, false, null);
            Program.Assert(assimilated.Confirmed, "Assimilate with Committed must be confirmed.");
            Program.Assert(rolledBack.Confirmed, "RollBack with RolledBack must be confirmed.");

            TransactionStatus[] statuses = new TransactionStatus[]
            {
                TransactionStatus.Uninitialized,
                TransactionStatus.Started,
                TransactionStatus.Committed,
                TransactionStatus.RolledBack,
                TransactionStatus.Pending,
                TransactionStatus.Error,
                TransactionStatus.Proceed
            };
            foreach (TransactionStatus status in statuses)
            {
                if (status != TransactionStatus.Committed)
                {
                    Program.Assert(!new GroupClosureResult(
                        GroupClosureOperation.Assimilate, status, false, null).Confirmed,
                        "Assimilate status " + status + " must not be confirmed.");
                }

                if (status != TransactionStatus.RolledBack)
                {
                    Program.Assert(!new GroupClosureResult(
                        GroupClosureOperation.RollBack, status, false, null).Confirmed,
                        "RollBack status " + status + " must not be confirmed.");
                }
            }

            Program.Assert(!new GroupClosureResult(
                GroupClosureOperation.Assimilate, null, false, null).Confirmed,
                "An Assimilate with no status must not be confirmed.");
            Program.Assert(!new GroupClosureResult(
                GroupClosureOperation.RollBack, null, false, null).Confirmed,
                "A RollBack with no status must not be confirmed.");
            Program.Assert(!new GroupClosureResult(
                GroupClosureOperation.RollBack, null, true, new InvalidOperationException("threw")).EndedGroup,
                "A thrown closure without a returned terminal status must leave group disposal open.");
            Program.Assert(!new GroupClosureResult(
                GroupClosureOperation.Assimilate, TransactionStatus.Committed, true,
                new InvalidOperationException("threw")).Confirmed,
                "An operation that threw must not be confirmed.");

            Program.Assert(new GroupClosureResult(
                GroupClosureOperation.Assimilate, TransactionStatus.Committed, false, null).EndedGroup &&
                new GroupClosureResult(
                    GroupClosureOperation.RollBack, TransactionStatus.RolledBack, false, null).EndedGroup,
                "Committed and RolledBack are terminal group statuses.");
            TransactionStatus[] unfinishedStatuses = new TransactionStatus[]
            {
                TransactionStatus.Uninitialized,
                TransactionStatus.Started,
                TransactionStatus.Pending,
                TransactionStatus.Error,
                TransactionStatus.Proceed
            };
            foreach (TransactionStatus status in unfinishedStatuses)
            {
                Program.Assert(!new GroupClosureResult(
                    GroupClosureOperation.Assimilate, status, false, null).EndedGroup,
                    "Non-terminal group status " + status + " must leave the group open.");
            }
        }
    }
}
