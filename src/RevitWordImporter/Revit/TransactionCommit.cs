using System;
using Autodesk.Revit.DB;

namespace RevitWordImporter.Revit
{
    // Transaction.Commit and SubTransaction.Commit report their outcome in the
    // returned status instead of throwing.  A caller that drops the status
    // reports success for work Revit may have rolled back or may not have
    // finished.  Every caller that reports an outcome therefore commits through
    // this entry, so the classification (committed, rolled back, not
    // confirmed) and the sentences that describe a commit that did not happen
    // have exactly one owner. Transaction group closure is centralized here;
    // the caller that owns a group prevents a second closure attempt.

    /// <summary>
    /// Commits a transaction and turns every status other than Committed into a
    /// <see cref="TransactionNotCommittedException"/>.  Only a top-level
    /// Transaction that Revit reports as RolledBack may be described as having
    /// had its changes discarded.  Anything else, and every SubTransaction that
    /// does not return Committed, is not confirmed: the outcome may still be
    /// decided by Revit's failure handling or by the enclosing transaction.
    /// </summary>
    internal static class TransactionCommit
    {
        internal static void Start(Transaction transaction)
        {
            TransactionStatus status = transaction.Start();
            if (status != TransactionStatus.Started) throw new InvalidOperationException(status.ToString());
        }

        internal static ChainedRenderFailurePreprocessor Configure(Transaction transaction, bool deleteWarnings)
        {
            var preprocessor = new ChainedRenderFailurePreprocessor(deleteWarnings);
            FailureHandlingOptions options = transaction.GetFailureHandlingOptions();
            options.SetFailuresPreprocessor(preprocessor);
            options.SetClearAfterRollback(true);
            transaction.SetFailureHandlingOptions(options);
            return preprocessor;
        }

        // The owner of a transaction knows when cleanup (including any group) has finished.
        internal static Exception WithFailures(Exception failure, ChainedRenderFailurePreprocessor failures,
            Document document, bool discarded, ElementId sheetId = null)
        {
            if (failures == null || !failures.HasErrors) return failure;
            if (discarded && !(failure is Autodesk.Revit.Exceptions.RegenerationFailedException))
                failures.AfterRollback(document, sheetId);
            return new TransactionNotCommittedException(failure, discarded, failures);
        }

        // Undoes WithFailures, so callers can still tell what the command itself reported.
        internal static Exception Cause(Exception failure)
        {
            var commit = failure as TransactionNotCommittedException;
            return commit == null || commit.Failures == null ? failure : commit.InnerException;
        }

        // Callers that report an outcome use Require; callers that must record
        // the raw status use Observe and stay responsible for classification.
        // This is the only place allowed to call Commit or close a group, which a test checks.
        public static TransactionStatus Observe(Transaction transaction)
        {
            InProgress = true;
            try { return transaction.Commit(); }
            finally { InProgress = false; }
        }

        // Revit runs updaters inside Commit, so they can tell Word Importer's changes from the user's.
        internal static bool InProgress { get; private set; }

        public static void Require(Transaction transaction)
        {
            TransactionStatus status = Observe(transaction);
            if (status != TransactionStatus.Committed)
            {
                throw new TransactionNotCommittedException(status, IsDiscarded(status), Describe(status));
            }
        }

        public static void Require(SubTransaction subTransaction)
        {
            TransactionStatus status = subTransaction.Commit();
            if (status != TransactionStatus.Committed)
            {
                throw new TransactionNotCommittedException(status, false, DescribeNested(status));
            }
        }

        /// <summary>
        /// True only for the one status after which a caller may say the
        /// transaction's changes were not applied: a top-level Transaction that
        /// Revit rolled back.
        /// </summary>
        public static bool IsDiscarded(TransactionStatus status)
        {
            return status == TransactionStatus.RolledBack;
        }

        /// <summary>
        /// One sentence for a top-level Transaction whose Commit did not return
        /// Committed.  Callers add their own prefix only when
        /// <see cref="IsDiscarded"/> is true.
        /// </summary>
        public static string Describe(TransactionStatus status)
        {
            if (status == TransactionStatus.Committed)
            {
                throw new ArgumentException("A committed transaction has nothing to describe.", "status");
            }

            if (IsDiscarded(status))
            {
                // Scoped to the transaction on purpose: an operation may commit
                // other work after this rollback (Refresh records its failure in
                // a new transaction), so "the operation changed nothing" would
                // not be true for every caller.
                return "Revit rolled back this transaction, so its changes were not applied to the model.";
            }

            // Pending means Revit's failure handling has not finished and the
            // user may still be asked; Error and the rest are unknown.  Neither
            // allows a claim about the model, so the user is sent to check it.
            return "Revit did not confirm whether this operation was committed (transaction status: " +
                status + "). " + CheckTheModel;
        }

        /// <summary>
        /// One sentence for a failure whose transaction could not be confirmed
        /// as discarded (see <see cref="RollBackIfStillStarted(Transaction)"/>),
        /// or after which nothing may be asked of the document at all (a fatal
        /// regeneration failure).  It ends with the failure's own message, so
        /// the user still learns why the operation failed.  It reads only the
        /// exception, never the document.
        /// </summary>
        public static string DescribeNotConfirmedAfterFailure(Exception failure)
        {
            if (failure == null)
            {
                throw new ArgumentNullException("failure");
            }

            return DescribeNotConfirmedAfterFailureMessage(failure.Message);
        }

        public static string DescribeNotConfirmedAfterFailureMessage(string failureMessage)
        {
            return "Revit did not confirm that this operation's changes were discarded after it failed. " +
                CheckTheModel + " The operation failed with: " + failureMessage;
        }

        /// <summary>
        /// The exception for an ordinary failure whose transaction could not be
        /// confirmed as discarded.  It reports no transaction status because
        /// none was observed, and it keeps the failure that led here as its
        /// InnerException.
        /// </summary>
        public static TransactionNotCommittedException NotConfirmedAfterFailure(Exception failure)
        {
            return new TransactionNotCommittedException(DescribeNotConfirmedAfterFailure(failure), failure);
        }

        /// <summary>
        /// Ends a SubTransaction after an ordinary failure.  RollBack is legal
        /// only while the status is Started: a SubTransaction whose Commit
        /// already ended it (even without returning Committed) must not be
        /// rolled back, and a second exception from here would hide the failure
        /// the caller is about to rethrow or report.  Not for use after a fatal
        /// regeneration failure; use <see cref="AbandonAfterFatalRegeneration(SubTransaction, bool)"/>.
        /// </summary>
        /// <returns>
        /// True only when the SubTransaction's changes are known to be
        /// discarded: it was Started and RollBack returned RolledBack, it
        /// already reports RolledBack, or it never started (nothing to
        /// discard).  False when RollBack or the status query threw, when
        /// RollBack returned any other status, and for every other status
        /// (Committed, Pending, Error, ...), because the changes may still be in
        /// the model and the caller must not act as if they were gone.
        /// </returns>
        public static bool RollBackIfStillStarted(SubTransaction subTransaction)
        {
            return DiscardIfStillStarted(subTransaction.GetStatus, subTransaction.RollBack);
        }

        /// <summary>
        /// Ends a top-level Transaction after an ordinary failure, under the
        /// same rules and with the same result as the SubTransaction overload.
        /// </summary>
        public static bool RollBackIfStillStarted(Transaction transaction)
        {
            return DiscardIfStillStarted(transaction.GetStatus, transaction.RollBack);
        }

        /// <summary>
        /// Abandons an owned transaction after a fatal regeneration failure.
        /// Revit forbids any document query after RegenerationFailedException;
        /// only the owned transaction may be abandoned.  If that cleanup also
        /// throws because the document is corrupted, the caller must still
        /// rethrow the original fatal exception.
        /// </summary>
        public static bool AbandonAfterFatalRegeneration(SubTransaction owned, bool started)
        {
            if (!started)
            {
                return false;
            }

            return AbandonAfterFatalRegeneration(owned.RollBack);
        }

        /// <summary>
        /// Abandons an owned transaction after a fatal regeneration failure.
        /// See <see cref="AbandonAfterFatalRegeneration(SubTransaction, bool)"/>.
        /// </summary>
        public static bool AbandonAfterFatalRegeneration(Transaction owned, bool started)
        {
            if (!started)
            {
                return false;
            }

            return AbandonAfterFatalRegeneration(owned.RollBack);
        }

        /// <summary>
        /// Attempts the requested group closure once and returns its status or
        /// exception as data. The caller must inspect FatalRegeneration, stop
        /// document access after a fatal result, and must not call this entry again.
        /// </summary>
        internal static GroupClosureResult CloseGroup(TransactionGroup owned, GroupClosureOperation operation)
        {
            try
            {
                TransactionStatus status = operation == GroupClosureOperation.Assimilate
                    ? owned.Assimilate()
                    : owned.RollBack();
                return new GroupClosureResult(operation, status, false, null);
            }
            catch (Exception exception)
            {
                // Returning failures as data preserves the failure already being handled by the caller.
                return new GroupClosureResult(operation, null, true, exception);
            }
        }

        public static void DisposeOwned(Transaction owned, bool afterFatalRegeneration)
        {
            DisposeOwnedReporting(owned, afterFatalRegeneration);
        }

        public static Exception DisposeOwnedReporting(Transaction owned, bool afterFatalRegeneration)
        {
            if (!afterFatalRegeneration)
            {
                owned.Dispose();
                return null;
            }

            try
            {
                owned.Dispose();
                return null;
            }
            catch (Exception exception)
            {
                // The caller keeps the original failure and may record a fatal cleanup failure as typed outcome data.
                return exception;
            }
        }

        public static Exception DisposeOwned(TransactionGroup owned)
        {
            try
            {
                owned.Dispose();
                return null;
            }
            catch (Exception exception)
            {
                // A cleanup failure must not replace an observed result or a failure already prepared for the caller.
                return exception;
            }
        }

        // Keep fatal cleanup shared so neither transaction kind queries status
        // or lets a cleanup exception replace the original fatal failure.
        private static bool AbandonAfterFatalRegeneration(Func<TransactionStatus> rollBack)
        {
            try
            {
                return rollBack() == TransactionStatus.RolledBack;
            }
            catch
            {
                // The caller rethrows the original fatal exception.
                return false;
            }
        }

        // The one owner of the cleanup rules for both kinds of transaction.
        // Both RollBack calls report their outcome in the returned status, and
        // it may differ from GetStatus (failure handling can delay a rollback),
        // so only a returned RolledBack counts as discarded.
        private static bool DiscardIfStillStarted(Func<TransactionStatus> getStatus, Func<TransactionStatus> rollBack)
        {
            try
            {
                TransactionStatus status = getStatus();
                if (status == TransactionStatus.Started)
                {
                    return rollBack() == TransactionStatus.RolledBack;
                }

                return status == TransactionStatus.RolledBack || status == TransactionStatus.Uninitialized;
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException)
            {
                // A fatal regeneration failure is never an ordinary failure:
                // it must reach Revit instead of being swallowed with the rest.
                throw;
            }
            catch
            {
                // Deliberately ignored: the caller rethrows or reports the
                // exception that led here, and that one is the useful one.
                // The discard is unconfirmed, which the result says.
                return false;
            }
        }

        private const string CheckTheModel = "Check the model and its Undo history before continuing.";

        internal const string NothingWasChanged = "Nothing was changed.";
        internal const string RevitUndidTheChange = "Revit undid the change, so the model was not changed.";
        internal const string CheckTheModelBeforeContinuing = "Check the model and its Undo list before you continue.";

        private static string DescribeNested(TransactionStatus status)
        {
            return "Revit did not confirm the nested change (transaction status: " + status +
                "); the enclosing transaction decides whether it is kept.";
        }
    }

    internal enum GroupClosureOperation
    {
        Assimilate,
        RollBack
    }

    internal sealed class GroupClosureResult
    {
        internal GroupClosureResult(
            GroupClosureOperation operation,
            TransactionStatus? status,
            bool threw,
            Exception failure)
        {
            Operation = operation;
            Status = status;
            Threw = threw;
            Failure = failure;
        }

        internal GroupClosureOperation Operation { get; private set; }

        internal TransactionStatus? Status { get; private set; }

        internal bool Threw { get; private set; }

        internal Exception Failure { get; private set; }

        internal bool FatalRegeneration
        {
            get { return Failure is Autodesk.Revit.Exceptions.RegenerationFailedException; }
        }

        internal bool EndedGroup
        {
            get
            {
                return !Threw && Status.HasValue &&
                    (Status.Value == TransactionStatus.Committed || Status.Value == TransactionStatus.RolledBack);
            }
        }

        internal bool Confirmed
        {
            get
            {
                if (Threw || !Status.HasValue)
                {
                    return false;
                }

                return (Operation == GroupClosureOperation.Assimilate && Status.Value == TransactionStatus.Committed) ||
                    (Operation == GroupClosureOperation.RollBack && Status.Value == TransactionStatus.RolledBack);
            }
        }
    }

    /// <summary>
    /// A commit that did not return Committed, or an ordinary failure whose
    /// rollback could not be confirmed.  <see cref="ChangesDiscarded"/> is true
    /// only when Revit itself reported the top-level transaction as RolledBack;
    /// otherwise the outcome is not confirmed.
    /// </summary>
    internal sealed class TransactionNotCommittedException : InvalidOperationException
    {
        internal TransactionNotCommittedException(TransactionStatus status, bool changesDiscarded, string message)
            : base(message)
        {
            Status = status;
            ChangesDiscarded = changesDiscarded;
        }

        // For a failure whose rollback was not confirmed: no commit status was
        // observed, so none is reported, and the discard is never claimed.
        internal TransactionNotCommittedException(string message, Exception failure)
            : base(message, failure)
        {
            ChangesDiscarded = false;
        }

        /// <summary>
        /// The status Revit returned from Commit, or null when the exception
        /// reports a failure whose rollback was not confirmed.
        /// </summary>
        public TransactionStatus? Status { get; private set; }

        public bool ChangesDiscarded { get; private set; }
        internal ChainedRenderFailurePreprocessor Failures { get; private set; }

        internal TransactionNotCommittedException(Exception cause, bool discarded, ChainedRenderFailurePreprocessor failures)
            : base(cause.Message, cause)
        {
            var original = cause as TransactionNotCommittedException;
            Status = original == null ? null : original.Status;
            ChangesDiscarded = discarded;
            Failures = failures;
        }

        public override string ToString()
        {
            return Failures == null ? base.ToString() : Failures.WithDiagnostics(base.ToString());
        }
    }
}
