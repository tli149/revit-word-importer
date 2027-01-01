using System;

namespace RevitWordImporter.Core
{
    /// <summary>
    /// The three first-stage outcome axes are deliberately independent.  In
    /// particular, a successful renderer does not imply that Revit committed
    /// the enclosing user transaction, and a committed transaction does not
    /// imply that the whole user operation is final.
    /// </summary>
    internal enum EvidenceBusinessOutcome
    {
        SUCCEEDED,
        FAILED,

        // Friendly aliases keep synthetic tests readable without changing the
        // serialized contract, which is the upper-case spelling above.
        Succeeded = SUCCEEDED,
        Failed = FAILED
    }

    internal enum EvidenceTransactionOutcome
    {
        UNCONFIRMED,
        COMMIT_OBSERVED,
        ROLLED_BACK,

        Unconfirmed = UNCONFIRMED,
        CommitObserved = COMMIT_OBSERVED,
        RolledBack = ROLLED_BACK
    }

    internal enum EvidenceDeliveryOutcome
    {
        NOT_WRITTEN,
        WRITTEN,
        IO_FAILED,

        NotWritten = NOT_WRITTEN,
        Written = WRITTEN,
        IoFailed = IO_FAILED
    }

    /// <summary>
    /// Immutable-in-use state for one externally recorded updater attempt.
    /// The class is intentionally independent of Autodesk.Revit types so the
    /// correlation rules can be exercised by the S01-S10 pure harness.
    /// </summary>
    internal sealed class EvidenceOutcomeState
    {
        public EvidenceOutcomeState(
            EvidenceBusinessOutcome businessOutcome,
            EvidenceTransactionOutcome transactionOutcome,
            EvidenceDeliveryOutcome evidenceDelivery,
            string reason)
        {
            BusinessOutcome = businessOutcome;
            TransactionOutcome = transactionOutcome;
            EvidenceDelivery = evidenceDelivery;
            Reason = reason ?? String.Empty;
        }

        public EvidenceBusinessOutcome BusinessOutcome { get; private set; }

        public EvidenceTransactionOutcome TransactionOutcome { get; private set; }

        public EvidenceDeliveryOutcome EvidenceDelivery { get; private set; }

        public string Reason { get; private set; }

        public bool IsCommitObserved
        {
            get { return TransactionOutcome == EvidenceTransactionOutcome.COMMIT_OBSERVED; }
        }

        public bool IsUnconfirmed
        {
            get { return TransactionOutcome == EvidenceTransactionOutcome.UNCONFIRMED; }
        }

        public bool CanPublishSuccess
        {
            get
            {
                return BusinessOutcome == EvidenceBusinessOutcome.SUCCEEDED &&
                    TransactionOutcome == EvidenceTransactionOutcome.COMMIT_OBSERVED &&
                    EvidenceDelivery == EvidenceDeliveryOutcome.WRITTEN;
            }
        }

        internal EvidenceOutcomeState With(
            EvidenceBusinessOutcome businessOutcome,
            EvidenceTransactionOutcome transactionOutcome,
            EvidenceDeliveryOutcome evidenceDelivery,
            string reason)
        {
            return new EvidenceOutcomeState(businessOutcome, transactionOutcome, evidenceDelivery, reason);
        }
    }

    /// <summary>
    /// Fail-closed transitions used by the production session and by the pure
    /// first-stage policy tests.  No transition in this class infers a rollback
    /// from a missing event or missing token.
    /// </summary>
    internal static class EvidenceOutcomePolicy
    {
        // This is the Product/ordinary-QA evidence capability.  It is kept
        // separate from WorksharingBuildInfo's legacy Pair flags: those flags
        // describe the disposable two-user harness and must not be repurposed
        // to gate the production outcome observer.
#if RWP_WORKSHARING_PAIR_QA
        internal const bool ProductEvidenceCapabilityEnabled = false;
#else
        internal const bool ProductEvidenceCapabilityEnabled = true;
#endif

        internal const string CommitObservationNotice =
            "Observed the transaction commit; whether the overall operation is finalized is unknown.";

        public static EvidenceOutcomeState SucceededUnconfirmed(string reason)
        {
            return new EvidenceOutcomeState(
                EvidenceBusinessOutcome.SUCCEEDED,
                EvidenceTransactionOutcome.UNCONFIRMED,
                EvidenceDeliveryOutcome.NOT_WRITTEN,
                NormalizeReason(reason, "The transaction outcome has not been confirmed."));
        }

        public static EvidenceOutcomeState FailedUnconfirmed(string reason)
        {
            return new EvidenceOutcomeState(
                EvidenceBusinessOutcome.FAILED,
                EvidenceTransactionOutcome.UNCONFIRMED,
                EvidenceDeliveryOutcome.NOT_WRITTEN,
                NormalizeReason(reason, "The updater failed; the enclosing transaction outcome is unconfirmed."));
        }

        public static EvidenceOutcomeState ObserveCommit(EvidenceOutcomeState prior)
        {
            if (prior == null || prior.BusinessOutcome != EvidenceBusinessOutcome.SUCCEEDED)
            {
                return prior == null
                    ? FailedUnconfirmed("A commit was observed without a matching successful attempt.")
                    : prior.With(
                        prior.BusinessOutcome,
                        EvidenceTransactionOutcome.UNCONFIRMED,
                        EvidenceDeliveryOutcome.NOT_WRITTEN,
                        "A commit was observed without a matching successful attempt.");
            }

            return prior.With(
                EvidenceBusinessOutcome.SUCCEEDED,
                EvidenceTransactionOutcome.COMMIT_OBSERVED,
                EvidenceDeliveryOutcome.NOT_WRITTEN,
                CommitObservationNotice);
        }

        public static EvidenceOutcomeState ObserveRollback(EvidenceOutcomeState prior, bool exactCorrelation)
        {
            if (prior == null)
            {
                return FailedUnconfirmed("Rollback correlation was not available.");
            }

            if (!exactCorrelation)
            {
                return prior.With(
                    prior.BusinessOutcome,
                    EvidenceTransactionOutcome.UNCONFIRMED,
                    EvidenceDeliveryOutcome.NOT_WRITTEN,
                    "Rollback correlation was not proven; the attempt remains unconfirmed.");
            }

            return prior.With(
                prior.BusinessOutcome,
                EvidenceTransactionOutcome.ROLLED_BACK,
                EvidenceDeliveryOutcome.NOT_WRITTEN,
                "The matching rollback was observed for this attempt.");
        }

        public static EvidenceOutcomeState InvalidateWindow(EvidenceOutcomeState prior, string reason)
        {
            if (prior == null)
            {
                return FailedUnconfirmed(NormalizeReason(reason, "The observation window was invalidated."));
            }

            return prior.With(
                prior.BusinessOutcome,
                EvidenceTransactionOutcome.UNCONFIRMED,
                EvidenceDeliveryOutcome.NOT_WRITTEN,
                NormalizeReason(reason, "The transaction outcome has not been confirmed."));
        }

        public static EvidenceOutcomeState WithDelivery(EvidenceOutcomeState prior, EvidenceDeliveryOutcome delivery)
        {
            if (prior == null)
            {
                return new EvidenceOutcomeState(
                    EvidenceBusinessOutcome.FAILED,
                    EvidenceTransactionOutcome.UNCONFIRMED,
                    delivery,
                    "No attempt state was available for evidence delivery.");
            }

            return prior.With(prior.BusinessOutcome, prior.TransactionOutcome, delivery, prior.Reason);
        }

        public static bool IsSuccessPublicationAllowed(EvidenceOutcomeState state)
        {
            return state != null &&
                state.BusinessOutcome == EvidenceBusinessOutcome.SUCCEEDED &&
                state.TransactionOutcome == EvidenceTransactionOutcome.COMMIT_OBSERVED &&
                state.EvidenceDelivery == EvidenceDeliveryOutcome.WRITTEN;
        }

        internal static string ToContractString(EvidenceBusinessOutcome value)
        {
            return value == EvidenceBusinessOutcome.FAILED ? "FAILED" : "SUCCEEDED";
        }

        internal static string ToContractString(EvidenceTransactionOutcome value)
        {
            if (value == EvidenceTransactionOutcome.COMMIT_OBSERVED)
            {
                return "COMMIT_OBSERVED";
            }

            if (value == EvidenceTransactionOutcome.ROLLED_BACK)
            {
                return "ROLLED_BACK";
            }

            return "UNCONFIRMED";
        }

        internal static string ToContractString(EvidenceDeliveryOutcome value)
        {
            if (value == EvidenceDeliveryOutcome.WRITTEN)
            {
                return "WRITTEN";
            }

            if (value == EvidenceDeliveryOutcome.IO_FAILED)
            {
                return "IO_FAILED";
            }

            return "NOT_WRITTEN";
        }

        private static string NormalizeReason(string reason, string fallback)
        {
            return String.IsNullOrWhiteSpace(reason) ? fallback : reason.Trim();
        }
    }

    /// <summary>
    /// Plain record data consumed by the JSON journal.  It deliberately has no
    /// Autodesk.Revit references so reader and policy tests can parse it in a
    /// small synthetic assembly.
    /// </summary>
    internal sealed class EvidenceOutcomeRecord
    {
        public const string Schema = "RWP.AutoReflowOutcome.r1";

        public string SchemaVersion { get; set; }
        public string ProcessSessionId { get; set; }
        public string DocumentSessionId { get; set; }
        public string AttemptId { get; set; }
        public string Token { get; set; }
        public string LinkGuid { get; set; }
        public string StorageUniqueId { get; set; }
        public string RecordId { get; set; }
        public string EventId { get; set; }
        public string EventKind { get; set; }
        public string RecordedUtc { get; set; }
        public string BusinessOutcome { get; set; }
        public string TransactionOutcome { get; set; }
        public string EvidenceDelivery { get; set; }
        public string Reason { get; set; }
        public string FixedNotice { get; set; }
        public string Report { get; set; }
        public string JournalId { get; set; }
        public string SourcePath { get; set; }
        public string SourceBytes { get; set; }
        public string SourceSha256 { get; set; }
        public string DllPath { get; set; }
        public string DllBytes { get; set; }
        public string DllSha256 { get; set; }
        public string BuildProfile { get; set; }
        public string BuildProvenance { get; set; }

        public EvidenceOutcomeRecord Clone()
        {
            return new EvidenceOutcomeRecord
            {
                SchemaVersion = SchemaVersion,
                ProcessSessionId = ProcessSessionId,
                DocumentSessionId = DocumentSessionId,
                AttemptId = AttemptId,
                Token = Token,
                LinkGuid = LinkGuid,
                StorageUniqueId = StorageUniqueId,
                RecordId = RecordId,
                EventId = EventId,
                EventKind = EventKind,
                RecordedUtc = RecordedUtc,
                BusinessOutcome = BusinessOutcome,
                TransactionOutcome = TransactionOutcome,
                EvidenceDelivery = EvidenceDelivery,
                Reason = Reason,
                FixedNotice = FixedNotice,
                Report = Report,
                JournalId = JournalId,
                SourcePath = SourcePath,
                SourceBytes = SourceBytes,
                SourceSha256 = SourceSha256,
                DllPath = DllPath,
                DllBytes = DllBytes,
                DllSha256 = DllSha256,
                BuildProfile = BuildProfile,
                BuildProvenance = BuildProvenance
            };
        }
    }
}
