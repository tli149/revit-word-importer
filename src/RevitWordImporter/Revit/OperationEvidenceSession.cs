using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using RevitWordImporter.Core;

namespace RevitWordImporter.Revit
{
    /// <summary>
    /// Process-local first-stage correlation state.  A Document is held as an
    /// object reference in a small list and correlated through the live native
    /// Document.Equals identity contract.  Exact wrapper reference equality is
    /// only a fast path for the same live wrapper and the post-close wrapper
    /// captured by DocumentClosing.  Path, title, hash code, and project
    /// identity are never used as the document-session key.
    /// </summary>
    internal sealed class OperationEvidenceSession : IDisposable
    {
        internal const int MaxPendingAttempts = 256;

        private readonly object _sync = new object();
        private readonly IList<OperationEvidenceDocumentState> _documents =
            new List<OperationEvidenceDocumentState>();
        private readonly OperationEvidenceJournal _journal;
        private bool _shutdown;
        private int _centralUpdatesInProgress;

        public OperationEvidenceSession()
            : this(null)
        {
        }

        internal OperationEvidenceSession(OperationEvidenceJournal journal)
        {
            ProcessSessionId = Guid.NewGuid();
            _journal = journal ?? new OperationEvidenceJournal(ProcessSessionId);
        }

        public Guid ProcessSessionId { get; private set; }

        public int PendingCount
        {
            get
            {
                lock (_sync)
                {
                    return _documents.Sum(item => item.Pending.Count);
                }
            }
        }

        public OperationEvidenceAttempt BeginAttempt(
            Document document,
            Guid linkGuid,
            string recordId)
        {
            if (document == null)
            {
                throw new ArgumentNullException("document");
            }

            if (!IsLiveDocument(document))
            {
                throw new InvalidOperationException("The Revit document wrapper is not valid.");
            }

            if (linkGuid == Guid.Empty)
            {
                throw new ArgumentException("A link identity is required.", "linkGuid");
            }

            lock (_sync)
            {
                if (_shutdown)
                {
                    throw new InvalidOperationException("The operation evidence session is shut down.");
                }

                OperationEvidenceDocumentState state = GetOrCreateDocumentState(document);
                if (state.Pending.Count >= MaxPendingAttempts)
                {
                    InvalidateDocumentState(state, "PENDING_QUEUE_OVERFLOW");
                }

                Guid attemptId = Guid.NewGuid();
                Guid token = Guid.NewGuid();
                while (token == attemptId)
                {
                    token = Guid.NewGuid();
                }

                OperationEvidenceAttempt attempt = new OperationEvidenceAttempt
                {
                    Document = document,
                    DocumentSessionId = state.DocumentSessionId,
                    AttemptId = attemptId,
                    Token = token,
                    LinkGuid = linkGuid,
                    RecordId = String.IsNullOrWhiteSpace(recordId) ? linkGuid.ToString("D") : recordId,
                    ObservationGeneration = state.ObservationGeneration,
                    WindowValid = true,
                    BusinessMarked = false,
                    ReceiptWritten = false,
                    State = null,
                    Report = String.Empty,
                    UnconfirmedReason = "The transaction outcome has not been confirmed."
                };
                state.Pending.Add(attempt);
                return attempt;
            }
        }

        /// <summary>
        /// Writes the receipt in the caller's existing render subtransaction.
        /// Repository exceptions are converted to a failed receipt result and
        /// never escape into the user's transaction outcome.
        /// </summary>
        public bool TryWriteReceipt(
            Document document,
            OperationEvidenceAttempt attempt,
            out string failureReason)
        {
            failureReason = String.Empty;
            if (attempt == null || document == null ||
                !AreSameLiveDocument(document, attempt.Document))
            {
                failureReason = "DOCUMENT_IDENTITY_MISMATCH";
                return false;
            }

            OperationEvidenceReceiptRepository.ReceiptWriteResult result;
            bool succeeded = OperationEvidenceReceiptRepository.TryAppend(
                document,
                attempt.LinkGuid,
                attempt.Token,
                out result);
            RegisterReceiptResult(attempt, result);
            failureReason = result == null ? "RECEIPT_WRITE_FAILED" : result.FailureReason;
            return succeeded;
        }

        internal void RegisterReceiptResult(
            OperationEvidenceAttempt attempt,
            OperationEvidenceReceiptRepository.ReceiptWriteResult result)
        {
            if (attempt == null || result == null)
            {
                return;
            }

            lock (_sync)
            {
                attempt.ReceiptWritten = result.Succeeded;
                attempt.StorageElementId = result.StorageElementId;
                attempt.StorageUniqueId = result.StorageUniqueId ?? String.Empty;
                attempt.PriorTokens = result.PriorTokens == null
                    ? new List<Guid>()
                    : new List<Guid>(result.PriorTokens);
                attempt.PriorNextIndex = result.PriorNextIndex;
                if (!result.Succeeded)
                {
                    attempt.UnconfirmedReason = String.IsNullOrWhiteSpace(result.FailureReason)
                        ? "RECEIPT_WRITE_FAILED"
                        : result.FailureReason;
                }
            }
        }

        public void MarkSucceeded(OperationEvidenceAttempt attempt, string report)
        {
            if (attempt == null)
            {
                return;
            }

            lock (_sync)
            {
                if (_shutdown || !ContainsPending(attempt))
                {
                    return;
                }

                string normalizedReport = report ?? String.Empty;
                if (attempt.AttemptRecorded)
                {
                    if (attempt.AttemptBusinessOutcome == EvidenceBusinessOutcome.SUCCEEDED &&
                        String.Equals(attempt.Report ?? String.Empty, normalizedReport, StringComparison.Ordinal))
                    {
                        // Same lifecycle event/body: idempotent retry.
                        return;
                    }

                    attempt.WindowValid = false;
                    attempt.UnconfirmedReason =
                        "The same pending token was reused with a different updater outcome.";
                    attempt.State = EvidenceOutcomePolicy.InvalidateWindow(
                        attempt.State,
                        attempt.UnconfirmedReason);
                    EvidenceOutcomeRecord conflictRecord = CreateRecord(
                        attempt,
                        "UNCONFIRMED",
                        attempt.State);
                    attempt.State = _journal.WriteUnconfirmed(
                        conflictRecord,
                        GetActor(attempt.Document),
                        false);
                    RemovePending(attempt);
                    return;
                }

                attempt.BusinessMarked = true;
                attempt.AttemptRecorded = true;
                attempt.AttemptBusinessOutcome = EvidenceBusinessOutcome.SUCCEEDED;
                attempt.Report = normalizedReport;
                string reason = attempt.ReceiptWritten
                    ? "The renderer succeeded; commit observation is pending."
                    : AppendReason(
                        "The renderer succeeded; commit observation is pending.",
                        attempt.UnconfirmedReason);
                attempt.UnconfirmedReason = reason;
                attempt.State = EvidenceOutcomePolicy.SucceededUnconfirmed(reason);
                EvidenceOutcomeRecord record = CreateRecord(attempt, "ATTEMPT", attempt.State);
                EvidenceOutcomeState delivered = _journal.WriteUnconfirmed(
                    record,
                    GetActor(attempt.Document),
                    false);
                attempt.State = delivered;
            }
        }

        public void MarkFailed(OperationEvidenceAttempt attempt, string failureReport)
        {
            if (attempt == null)
            {
                return;
            }

            lock (_sync)
            {
                if (_shutdown || !ContainsPending(attempt))
                {
                    return;
                }

                string normalizedReport = failureReport ?? String.Empty;
                if (attempt.AttemptRecorded)
                {
                    if (attempt.AttemptBusinessOutcome == EvidenceBusinessOutcome.FAILED &&
                        String.Equals(attempt.Report ?? String.Empty, normalizedReport, StringComparison.Ordinal))
                    {
                        return;
                    }

                    attempt.WindowValid = false;
                    attempt.UnconfirmedReason =
                        "The same pending token was reused with a different updater outcome.";
                    attempt.State = EvidenceOutcomePolicy.InvalidateWindow(
                        attempt.State,
                        attempt.UnconfirmedReason);
                    EvidenceOutcomeRecord conflictRecord = CreateRecord(
                        attempt,
                        "UNCONFIRMED",
                        attempt.State);
                    attempt.State = _journal.WriteUnconfirmed(
                        conflictRecord,
                        GetActor(attempt.Document),
                        true);
                    RemovePending(attempt);
                    return;
                }

                attempt.BusinessMarked = true;
                attempt.AttemptRecorded = true;
                attempt.AttemptBusinessOutcome = EvidenceBusinessOutcome.FAILED;
                attempt.Report = normalizedReport;
                attempt.UnconfirmedReason = "The updater failed; the enclosing transaction outcome is unconfirmed.";
                attempt.State = EvidenceOutcomePolicy.FailedUnconfirmed(attempt.UnconfirmedReason);
                EvidenceOutcomeRecord record = CreateRecord(attempt, "FAILED", attempt.State);
                EvidenceOutcomeState delivered = _journal.WriteFailure(
                    record,
                    GetActor(attempt.Document));
                attempt.State = delivered;
                RemovePending(attempt);
            }
        }

        /// <summary>
        /// Best-effort fallback when evidence setup itself failed before an
        /// attempt could be registered.  It deliberately creates no model
        /// receipt and emits only an explicit UNCONFIRMED record.
        /// </summary>
        internal void RecordUnconfirmedWithoutAttempt(
            Document document,
            Guid linkGuid,
            string reason,
            string report,
            bool businessSucceeded)
        {
            if (document == null || linkGuid == Guid.Empty ||
                !IsLiveDocument(document))
            {
                return;
            }

            lock (_sync)
            {
                if (_shutdown)
                {
                    return;
                }

                OperationEvidenceDocumentState state = GetOrCreateDocumentState(document);
                Guid attemptId = Guid.NewGuid();
                Guid token = Guid.NewGuid();
                while (token == attemptId)
                {
                    token = Guid.NewGuid();
                }
                OperationEvidenceAttempt attempt = new OperationEvidenceAttempt
                {
                    Document = document,
                    DocumentSessionId = state.DocumentSessionId,
                    AttemptId = attemptId,
                    Token = token,
                    LinkGuid = linkGuid,
                    RecordId = linkGuid.ToString("D"),
                    ObservationGeneration = state.ObservationGeneration,
                    WindowValid = false,
                    BusinessMarked = true,
                    ReceiptWritten = false,
                    PriorTokens = new List<Guid>(),
                    UnconfirmedReason = String.IsNullOrWhiteSpace(reason)
                        ? "Evidence setup failed; the transaction outcome remains unconfirmed."
                        : reason,
                    Report = report ?? String.Empty
                };
                attempt.State = businessSucceeded
                    ? EvidenceOutcomePolicy.SucceededUnconfirmed(attempt.UnconfirmedReason)
                    : EvidenceOutcomePolicy.FailedUnconfirmed(attempt.UnconfirmedReason);
                attempt.EventId = Guid.NewGuid();
                EvidenceOutcomeRecord record = CreateRecord(attempt, "UNCONFIRMED", attempt.State);
                attempt.State = _journal.WriteUnconfirmed(
                    record,
                    GetActor(document),
                    !businessSucceeded);
            }
        }

        /// <summary>
        /// Entry point for the production DocumentChanged subscriber.
        /// </summary>
        public OperationEvidenceObservationResult OnDocumentChanged(DocumentChangedEventArgs args)
        {
            if (args == null)
            {
                InvalidateAllWindows("DOCUMENT_CHANGED_ARGS_MISSING");
                return new OperationEvidenceObservationResult();
            }

            Document document = args.GetDocument();
            ICollection<ElementId> modified = args.GetModifiedElementIds();
            return ObserveDocumentChanged(document, args.Operation, modified);
        }

        /// <summary>
        /// Synthetic-friendly observation entry point.  It still requires the
        /// same live native document identity, operation, storage delta, and
        /// exact token checks as the native event path.
        /// </summary>
        public OperationEvidenceObservationResult ObserveDocumentChanged(
            Document document,
            UndoOperation operation,
            ICollection<ElementId> modifiedElementIds)
        {
            OperationEvidenceObservationResult result = new OperationEvidenceObservationResult();
            lock (_sync)
            {
                OperationEvidenceDocumentState state;
                DocumentStateLookup lookup = LocateDocumentState(document, out state);
                if (lookup == DocumentStateLookup.Invalid ||
                    lookup == DocumentStateLookup.Ambiguous)
                {
                    // A callback whose native identity is invalid, throwing,
                    // or ambiguous breaks the continuous observation window
                    // even when it could not be assigned to one state.  Do
                    // not let a later unrelated wrapper promote stale work.
                    InvalidateAllWindowsUnderLock(
                        lookup == DocumentStateLookup.Ambiguous
                            ? "DOCUMENT_IDENTITY_AMBIGUOUS"
                            : "DOCUMENT_IDENTITY_UNVERIFIABLE");
                    return result;
                }

                if (state != null && state.ReminderFrameId != null)
                {
                    // Cancelling the change also cancels its reminder, and Revit may not report the cancel.
                    // So only a saved change by the user counts, not Word Importer's own next change.
                    state.UpdateReminderShown = operation == UndoOperation.TransactionCommitted && !TransactionCommit.InProgress &&
                        ContainsElementId(modifiedElementIds, state.ReminderFrameId);
                    state.ReminderFrameId = null;
                }

                if (state == null || (state.Pending.Count == 0 && state.Observed.Count == 0))
                {
                    return result;
                }

                state.ObservationGeneration++;
                IList<OperationEvidenceAttempt> pending = state.Pending.ToList();
                Guid eventId = Guid.NewGuid();
                ISet<OperationEvidenceAttempt> duplicateAttempts =
                    FindDuplicatePendingAttempts(pending);
                foreach (OperationEvidenceAttempt duplicate in pending.ToList())
                {
                    if (!duplicateAttempts.Contains(duplicate))
                    {
                        continue;
                    }

                    FinalizeUnconfirmed(
                        state,
                        duplicate,
                        "DUPLICATE_PENDING_TOKEN: token identity was reused by more than one attempt.",
                        eventId,
                        result);
                }

                pending = pending
                    .Where(attempt => !duplicateAttempts.Contains(attempt))
                    .ToList();
                foreach (OperationEvidenceAttempt attempt in pending)
                {
                    if (!attempt.WindowValid || attempt.ObservationGeneration + 1 != state.ObservationGeneration)
                    {
                        FinalizeUnconfirmed(
                            state,
                            attempt,
                            "OBSERVATION_WINDOW_INVALIDATED",
                            eventId,
                            result);
                        continue;
                    }

                    bool storageDelta = ContainsElementId(modifiedElementIds, attempt.StorageElementId);
                    OperationEvidenceReceiptRepository.OperationEvidenceReceipt receipt = null;
                    string receiptFailure = String.Empty;
                    bool receiptReadable = storageDelta &&
                        OperationEvidenceReceiptRepository.TryRead(
                            document,
                            attempt.LinkGuid,
                            out receipt,
                            out receiptFailure);
                    bool storageIdentity = receiptReadable &&
                        !String.IsNullOrWhiteSpace(attempt.StorageUniqueId) &&
                        String.Equals(receipt.StorageUniqueId, attempt.StorageUniqueId, StringComparison.Ordinal);
                    bool exactToken = storageIdentity && receipt.Contains(attempt.Token);

                    if (operation == UndoOperation.TransactionCommitted &&
                        attempt.BusinessMarked &&
                        attempt.ReceiptWritten &&
                        storageDelta &&
                        exactToken)
                    {
                        attempt.EventId = eventId;
                        attempt.State = EvidenceOutcomePolicy.ObserveCommit(attempt.State);
                        EvidenceOutcomeRecord record = CreateRecord(attempt, "COMMIT_OBSERVED", attempt.State);
                        attempt.State = _journal.WriteCommitted(record, GetActor(document));
                        attempt.WindowValid = false;
                        attempt.CommittedTokens = receipt.Tokens;
                        attempt.CommittedNextIndex = receipt.NextIndex;
                        attempt.CommittedGeneration = state.ObservationGeneration;
                        state.Observed.Add(attempt);
                        TrimObserved(state);
                        RemovePending(attempt);
                        result.PromotedCount++;
                        continue;
                    }

                    if ((operation == UndoOperation.TransactionRolledBack ||
                        operation == UndoOperation.TransactionGroupRolledBack) &&
                        attempt.BusinessMarked &&
                        attempt.ReceiptWritten &&
                        storageDelta &&
                        storageIdentity &&
                        IsProvenRollback(attempt, receiptReadable, receipt))
                    {
                        attempt.EventId = eventId;
                        attempt.State = EvidenceOutcomePolicy.ObserveRollback(attempt.State, true);
                        attempt.UnconfirmedReason = attempt.State.Reason;
                        EvidenceOutcomeRecord record = CreateRecord(attempt, "ROLLED_BACK", attempt.State);
                        attempt.State = _journal.WriteUnconfirmed(record, GetActor(document), true);
                        attempt.WindowValid = false;
                        RemovePending(attempt);
                        result.RolledBackCount++;
                        continue;
                    }

                    string reason = BuildUnconfirmedReason(
                        operation,
                        attempt,
                        storageDelta,
                        receiptReadable,
                        exactToken,
                        receiptFailure);
                    FinalizeUnconfirmed(state, attempt, reason, eventId, result);
                }

                ObserveCommittedCorrections(state, operation, modifiedElementIds, eventId, result);
            }

            return result;
        }

        /// <summary>
        /// Callback failures, subscription gaps, and queue overflow invalidate
        /// every outstanding window.  They never turn an absent token into a
        /// rollback and never allow a later unrelated commit to promote it.
        /// </summary>
        public void InvalidateAllWindows(string reason)
        {
            lock (_sync)
            {
                InvalidateAllWindowsUnderLock(reason);
            }
        }

        /// <summary>
        /// The reminder that text does not follow the frame is due once for each open document,
        /// and only for a change made here, not for one that arrives from the central model.
        /// </summary>
        internal bool IsUpdateReminderDue(Document document)
        {
            lock (_sync)
            {
                OperationEvidenceDocumentState state;
                DocumentStateLookup lookup = LocateDocumentState(document, out state);
                return !_shutdown && _centralUpdatesInProgress == 0 && (lookup == DocumentStateLookup.Missing ||
                    (lookup == DocumentStateLookup.Match && !state.UpdateReminderShown));
            }
        }

        internal void UpdateReminderPosted(Document document, ElementId frameId)
        {
            lock (_sync)
            {
                GetOrCreateDocumentState(document).ReminderFrameId = frameId;
            }
        }

        // Revit runs the updater for changes that Reload Latest or a synchronization brings in, and a synchronization
        // can reload inside itself. One count serves every document: the user can't change another one meanwhile,
        // and if another add-in does, that document's reminder stays due.
        internal void CentralUpdateStarted()
        {
            lock (_sync)
            {
                _centralUpdatesInProgress++;
                // A frame still waiting here belongs to a cancelled change. An arriving change must not count as saving it.
                foreach (OperationEvidenceDocumentState state in _documents) state.ReminderFrameId = null;
            }
        }

        internal void CentralUpdateEnded()
        {
            lock (_sync)
            {
                if (_centralUpdatesInProgress > 0) _centralUpdatesInProgress--;
            }
        }

        public void OnDocumentClosing(Document document)
        {
            lock (_sync)
            {
                OperationEvidenceDocumentState state;
                DocumentStateLookup lookup = LocateDocumentState(document, out state);
                if (lookup == DocumentStateLookup.Invalid ||
                    lookup == DocumentStateLookup.Ambiguous)
                {
                    InvalidateAllWindowsUnderLock(
                        lookup == DocumentStateLookup.Ambiguous
                            ? "DOCUMENT_IDENTITY_AMBIGUOUS"
                            : "DOCUMENT_IDENTITY_UNVERIFIABLE");
                    return;
                }

                if (state != null)
                {
                    state.ClosingRequested = true;
                    state.ClosingDocument = document;
                }
            }
        }

        public void OnDocumentClosed(Document document, RevitAPIEventStatus status)
        {
            lock (_sync)
            {
                // DocumentClosed is delivered after the native document has
                // gone away.  Its wrapper may therefore be invalid, and a
                // native Equals call is no longer permitted.  Only the exact
                // wrapper captured by the preceding DocumentClosing event may
                // close a state; an unknown mapping must not clean another
                // document's pending work.
                bool ambiguousClosingDocument;
                OperationEvidenceDocumentState state = FindClosingDocumentState(
                    document,
                    out ambiguousClosingDocument);
                if (ambiguousClosingDocument)
                {
                    // The exact wrapper is shared by more than one state.
                    // Do not choose one pending document by list order; the
                    // close callback has broken identity continuity globally.
                    InvalidateAllWindowsUnderLock(
                        "CLOSING_DOCUMENT_IDENTITY_AMBIGUOUS");
                    return;
                }

                if (state == null)
                {
                    return;
                }

                if (status != RevitAPIEventStatus.Succeeded)
                {
                    // Closing was cancelled or failed.  Keep pending attempts
                    // alive; another document must not seal them.
                    state.ClosingRequested = false;
                    state.ClosingDocument = null;
                    return;
                }

                foreach (OperationEvidenceAttempt attempt in state.Pending.ToList())
                {
                    FinalizeUnconfirmed(
                        state,
                        attempt,
                        "DOCUMENT_CLOSED_BEFORE_COMMIT_OBSERVED",
                        Guid.NewGuid(),
                        null);
                }

                state.ClosingRequested = false;
                state.ClosingDocument = null;
                _documents.Remove(state);
            }
        }

        public void OnShutdown()
        {
            lock (_sync)
            {
                if (_shutdown)
                {
                    return;
                }

                foreach (OperationEvidenceDocumentState state in _documents.ToList())
                {
                    foreach (OperationEvidenceAttempt attempt in state.Pending.ToList())
                    {
                        FinalizeUnconfirmed(
                            state,
                            attempt,
                            "REVIT_SHUTDOWN_BEFORE_COMMIT_OBSERVED",
                            Guid.NewGuid(),
                            null);
                    }
                }

                _documents.Clear();
                _shutdown = true;
            }
        }

        public IList<OperationEvidenceAttempt> GetPendingAttempts(Document document)
        {
            lock (_sync)
            {
                OperationEvidenceDocumentState state = FindDocumentState(document);
                return state == null
                    ? new List<OperationEvidenceAttempt>()
                    : state.Pending.ToList();
            }
        }

        public bool TryGetDocumentSessionId(Document document, out Guid documentSessionId)
        {
            lock (_sync)
            {
                OperationEvidenceDocumentState state = FindDocumentState(document);
                documentSessionId = state == null ? Guid.Empty : state.DocumentSessionId;
                return state != null;
            }
        }

        public void Dispose()
        {
            OnShutdown();
        }

        private void FinalizeUnconfirmed(
            OperationEvidenceDocumentState state,
            OperationEvidenceAttempt attempt,
            string reason,
            Guid eventId,
            OperationEvidenceObservationResult result)
        {
            attempt.EventId = eventId;
            attempt.WindowValid = false;
            attempt.UnconfirmedReason = reason;
            EvidenceOutcomeState prior = attempt.State;
            if (prior == null)
            {
                prior = attempt.BusinessMarked
                    ? EvidenceOutcomePolicy.SucceededUnconfirmed(reason)
                    : EvidenceOutcomePolicy.FailedUnconfirmed(reason);
            }

            attempt.State = EvidenceOutcomePolicy.InvalidateWindow(prior, reason);
            string eventKind = "UNCONFIRMED";
            EvidenceOutcomeRecord record = CreateRecord(attempt, eventKind, attempt.State);
            attempt.State = _journal.WriteUnconfirmed(
                record,
                GetActor(attempt.Document),
                !attempt.BusinessMarked || prior.BusinessOutcome == EvidenceBusinessOutcome.FAILED);
            RemovePending(attempt);
            if (result != null)
            {
                result.UnconfirmedCount++;
            }
        }

        private void InvalidateDocumentState(OperationEvidenceDocumentState state, string reason)
        {
            foreach (OperationEvidenceAttempt attempt in state.Pending.ToList())
            {
                FinalizeUnconfirmed(state, attempt, reason, Guid.NewGuid(), null);
            }

            state.Pending.Clear();
            // A callback failure or queue eviction also invalidates the bounded
            // post-commit correction window.  The already-written commit
            // records remain immutable; only a later correction may be lost.
            state.Observed.Clear();
        }

        private void InvalidateAllWindowsUnderLock(string reason)
        {
            foreach (OperationEvidenceDocumentState state in _documents.ToList())
            {
                InvalidateDocumentState(state, reason);
            }

            _documents.Clear();
        }

        private void ObserveCommittedCorrections(
            OperationEvidenceDocumentState state,
            UndoOperation operation,
            ICollection<ElementId> modifiedElementIds,
            Guid eventId,
            OperationEvidenceObservationResult result)
        {
            if (state == null || state.Observed.Count == 0)
            {
                return;
            }

            foreach (OperationEvidenceAttempt attempt in state.Observed.ToList())
            {
                // A commit becomes observed during this same callback.  Its
                // correction window starts with the next DocumentChanged
                // event, so retain it for now.
                if (state.ObservationGeneration <= attempt.CommittedGeneration)
                {
                    continue;
                }

                // The correction must be the immediately following event in
                // this still-open native Document session.  A later
                // event cannot be allowed to promote an old pending token.
                bool immediateNextEvent = state.ObservationGeneration ==
                    attempt.CommittedGeneration + 1;
                bool rollbackOperation = operation == UndoOperation.TransactionRolledBack ||
                    operation == UndoOperation.TransactionGroupRolledBack;
                bool storageDelta = ContainsElementId(modifiedElementIds, attempt.StorageElementId);
                if (!immediateNextEvent)
                {
                    state.Observed.Remove(attempt);
                    continue;
                }

                // A subsequent ordinary commit closes the bounded correction
                // window for the older observed attempt without rewriting its
                // immutable COMMIT_OBSERVED record or changing the current
                // outcome.
                if (operation == UndoOperation.TransactionCommitted)
                {
                    state.Observed.Remove(attempt);
                    continue;
                }

                if (!rollbackOperation || !storageDelta)
                {
                    RecordCorrectionUnconfirmed(
                        state,
                        attempt,
                        operation == UndoOperation.TransactionRolledBack ||
                            operation == UndoOperation.TransactionGroupRolledBack
                            ? "Rollback correlation was not proven; the prior commit observation remains historical."
                            : "The post-commit observation window closed without a matching rollback.",
                        eventId);
                    state.Observed.Remove(attempt);
                    continue;
                }

                OperationEvidenceReceiptRepository.OperationEvidenceReceipt receipt;
                string receiptFailure;
                bool receiptReadable = OperationEvidenceReceiptRepository.TryRead(
                    state.Document,
                    attempt.LinkGuid,
                    out receipt,
                    out receiptFailure);
                bool sameStorage = receiptReadable &&
                    String.Equals(
                        receipt.StorageUniqueId,
                        attempt.StorageUniqueId,
                        StringComparison.Ordinal);
                bool restoredPriorRing = sameStorage &&
                    SameRing(receipt, attempt.PriorTokens, attempt.PriorNextIndex) &&
                    !receipt.Contains(attempt.Token);

                if (!restoredPriorRing)
                {
                    // Eviction, an unreadable receipt, a replacement storage,
                    // or any other ambiguous state is UNCONFIRMED.  It never
                    // rewrites the preceding COMMIT_OBSERVED record as a
                    // rollback.
                    RecordCorrectionUnconfirmed(
                        state,
                        attempt,
                        "Rollback correlation was not proven; the prior commit observation remains historical.",
                        eventId);
                    state.Observed.Remove(attempt);
                    continue;
                }

                attempt.EventId = eventId;
                attempt.State = EvidenceOutcomePolicy.ObserveRollback(attempt.State, true);
                attempt.UnconfirmedReason = attempt.State.Reason;
                EvidenceOutcomeRecord record = CreateRecord(attempt, "ROLLED_BACK", attempt.State);
                attempt.State = _journal.WriteUnconfirmed(record, GetActor(state.Document), true);
                state.Observed.Remove(attempt);
                if (result != null)
                {
                    result.RolledBackCount++;
                }
            }
        }

        private void RecordCorrectionUnconfirmed(
            OperationEvidenceDocumentState state,
            OperationEvidenceAttempt attempt,
            string reason,
            Guid eventId)
        {
            attempt.EventId = eventId;
            attempt.UnconfirmedReason = reason;
            attempt.State = EvidenceOutcomePolicy.InvalidateWindow(attempt.State, reason);
            EvidenceOutcomeRecord record = CreateRecord(attempt, "UNCONFIRMED", attempt.State);
            attempt.State = _journal.WriteUnconfirmed(
                record,
                GetActor(state.Document),
                false);
        }

        private static bool SameRing(
            OperationEvidenceReceiptRepository.OperationEvidenceReceipt receipt,
            IList<Guid> expectedTokens,
            int expectedNextIndex)
        {
            if (receipt == null || expectedTokens == null ||
                receipt.NextIndex != expectedNextIndex)
            {
                return false;
            }

            IList<Guid> actualTokens = receipt.Tokens;
            if (actualTokens.Count != expectedTokens.Count)
            {
                return false;
            }

            for (int index = 0; index < actualTokens.Count; index++)
            {
                if (actualTokens[index] != expectedTokens[index])
                {
                    return false;
                }
            }

            return true;
        }

        private static void TrimObserved(OperationEvidenceDocumentState state)
        {
            const int maxObserved = 8;
            while (state.Observed.Count > maxObserved)
            {
                state.Observed.RemoveAt(0);
            }
        }

        private bool ContainsPending(OperationEvidenceAttempt attempt)
        {
            return _documents.Any(state => state.Pending.Contains(attempt));
        }

        private void RemovePending(OperationEvidenceAttempt attempt)
        {
            foreach (OperationEvidenceDocumentState state in _documents)
            {
                if (state.Pending.Remove(attempt))
                {
                    return;
                }
            }
        }

        private OperationEvidenceDocumentState GetOrCreateDocumentState(Document document)
        {
            OperationEvidenceDocumentState existing;
            DocumentStateLookup lookup = LocateDocumentState(document, out existing);
            if (lookup == DocumentStateLookup.Match)
            {
                return existing;
            }

            if (lookup != DocumentStateLookup.Missing)
            {
                InvalidateAllWindowsUnderLock(
                    lookup == DocumentStateLookup.Ambiguous
                        ? "DOCUMENT_IDENTITY_AMBIGUOUS"
                        : "DOCUMENT_IDENTITY_UNVERIFIABLE");
                throw new InvalidOperationException(
                    "The Revit document identity could not be established without ambiguity.");
            }

            OperationEvidenceDocumentState created = new OperationEvidenceDocumentState
            {
                Document = document,
                DocumentSessionId = Guid.NewGuid(),
                ObservationGeneration = 0,
                ClosingRequested = false
            };
            _documents.Add(created);
            return created;
        }

        private OperationEvidenceDocumentState FindDocumentState(Document document)
        {
            OperationEvidenceDocumentState state;
            return LocateDocumentState(document, out state) == DocumentStateLookup.Match
                ? state
                : null;
        }

        private OperationEvidenceDocumentState FindClosingDocumentState(
            Document document,
            out bool ambiguous)
        {
            ambiguous = false;
            if (document == null)
            {
                return null;
            }

            OperationEvidenceDocumentState match = null;
            foreach (OperationEvidenceDocumentState state in _documents)
            {
                if (state == null || !state.ClosingRequested || state.ClosingDocument == null ||
                    !Object.ReferenceEquals(state.ClosingDocument, document))
                {
                    continue;
                }

                if (match != null)
                {
                    // A duplicated closing wrapper is ambiguous.  Do not
                    // choose one document state by list order.
                    ambiguous = true;
                    return null;
                }

                match = state;
            }

            return match;
        }

        private DocumentStateLookup LocateDocumentState(
            Document document,
            out OperationEvidenceDocumentState state)
        {
            state = null;
            if (!IsLiveDocument(document))
            {
                return DocumentStateLookup.Invalid;
            }

            foreach (OperationEvidenceDocumentState candidate in _documents)
            {
                if (candidate == null || !IsLiveDocument(candidate.Document))
                {
                    // An invalid state cannot safely be distinguished from a
                    // newly opened document.  Leave all state unresolved.
                    return DocumentStateLookup.Invalid;
                }

                bool equal;
                if (!TryCompareNativeDocuments(document, candidate.Document, out equal))
                {
                    // Equality exceptions and asymmetric results are identity
                    // failures, never reasons to fall back to path/title/hash.
                    state = null;
                    return DocumentStateLookup.Invalid;
                }

                if (!equal)
                {
                    continue;
                }

                if (state != null)
                {
                    state = null;
                    return DocumentStateLookup.Ambiguous;
                }

                state = candidate;
            }

            return state == null
                ? DocumentStateLookup.Missing
                : DocumentStateLookup.Match;
        }

        private static bool AreSameLiveDocument(Document left, Document right)
        {
            if (!IsLiveDocument(left) || !IsLiveDocument(right))
            {
                return false;
            }

            bool equal;
            return TryCompareNativeDocuments(left, right, out equal) && equal;
        }

        private static bool TryCompareNativeDocuments(
            Document left,
            Document right,
            out bool equal)
        {
            equal = false;
            if (left == null || right == null)
            {
                return false;
            }

            if (Object.ReferenceEquals(left, right))
            {
                equal = true;
                return true;
            }

            try
            {
                bool leftToRight = left.Equals(right);
                bool rightToLeft = right.Equals(left);
                if (leftToRight != rightToLeft)
                {
                    return false;
                }

                equal = leftToRight;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool IsLiveDocument(Document document)
        {
            if (document == null)
            {
                return false;
            }

            try
            {
                return document.IsValidObject;
            }
            catch
            {
                return false;
            }
        }

        private static bool ContainsElementId(ICollection<ElementId> ids, ElementId target)
        {
            if (ids == null || target == null || target == ElementId.InvalidElementId)
            {
                return false;
            }

            foreach (ElementId id in ids)
            {
                if (id != null && id == target)
                {
                    return true;
                }
            }

            return false;
        }

        private static ISet<OperationEvidenceAttempt> FindDuplicatePendingAttempts(
            IList<OperationEvidenceAttempt> pending)
        {
            IDictionary<Guid, IList<OperationEvidenceAttempt>> groups =
                new Dictionary<Guid, IList<OperationEvidenceAttempt>>();
            ISet<OperationEvidenceAttempt> duplicates =
                new HashSet<OperationEvidenceAttempt>();
            if (pending == null)
            {
                return duplicates;
            }

            foreach (OperationEvidenceAttempt attempt in pending)
            {
                if (attempt == null || attempt.Token == Guid.Empty)
                {
                    continue;
                }

                IList<OperationEvidenceAttempt> group;
                if (!groups.TryGetValue(attempt.Token, out group))
                {
                    group = new List<OperationEvidenceAttempt>();
                    groups[attempt.Token] = group;
                }

                group.Add(attempt);
            }

            foreach (IList<OperationEvidenceAttempt> group in groups.Values)
            {
                if (group.Count < 2)
                {
                    continue;
                }

                // Once the same token is pending for more than one attempt,
                // the event cannot identify a unique owner.  Even when one
                // append previously succeeded, fail closed for every member;
                // promoting the apparent first owner would make the result
                // depend on callback/order luck.
                foreach (OperationEvidenceAttempt attempt in group)
                {
                    duplicates.Add(attempt);
                }
            }

            return duplicates;
        }

        private static bool IsProvenRollback(
            OperationEvidenceAttempt attempt,
            bool receiptReadable,
            OperationEvidenceReceiptRepository.OperationEvidenceReceipt current)
        {
            if (!receiptReadable || current == null || attempt.PriorTokens == null)
            {
                return false;
            }

            IList<Guid> now = current.Tokens;
            if (current.NextIndex != attempt.PriorNextIndex || now.Count != attempt.PriorTokens.Count)
            {
                return false;
            }

            for (int i = 0; i < now.Count; i++)
            {
                if (now[i] != attempt.PriorTokens[i])
                {
                    return false;
                }
            }

            return !now.Contains(attempt.Token);
        }

        private static string BuildUnconfirmedReason(
            UndoOperation operation,
            OperationEvidenceAttempt attempt,
            bool storageDelta,
            bool receiptReadable,
            bool exactToken,
            string receiptFailure)
        {
            if (operation == UndoOperation.TransactionRolledBack ||
                operation == UndoOperation.TransactionGroupRolledBack)
            {
                return "Rollback correlation was not proven; the attempt remains unconfirmed.";
            }

            if (!storageDelta)
            {
                return "The observed transaction did not modify the pending link storage.";
            }

            if (!attempt.BusinessMarked)
            {
                return "The observed transaction had no completed updater attempt.";
            }

            if (!attempt.ReceiptWritten)
            {
                return String.IsNullOrWhiteSpace(attempt.UnconfirmedReason)
                    ? "The link receipt was not written; the transaction outcome remains unconfirmed."
                    : attempt.UnconfirmedReason;
            }

            if (!receiptReadable)
            {
                return String.IsNullOrWhiteSpace(receiptFailure)
                    ? "The link receipt could not be read during the observation window."
                    : "The link receipt could not be read during the observation window: " + receiptFailure;
            }

            if (!exactToken)
            {
                return "TOKEN_EVICTED_BEFORE_OBSERVATION: the exact pending token was not present.";
            }

            return "The observation window did not prove a matching commit.";
        }

        private EvidenceOutcomeRecord CreateRecord(
            OperationEvidenceAttempt attempt,
            string eventKind,
            EvidenceOutcomeState state)
        {
            return new EvidenceOutcomeRecord
            {
                SchemaVersion = EvidenceOutcomeRecord.Schema,
                ProcessSessionId = ProcessSessionId.ToString("D"),
                DocumentSessionId = attempt.DocumentSessionId.ToString("D"),
                AttemptId = attempt.AttemptId.ToString("D"),
                Token = attempt.Token.ToString("D"),
                LinkGuid = attempt.LinkGuid.ToString("D"),
                StorageUniqueId = attempt.StorageUniqueId ?? String.Empty,
                // Each lifecycle event is its own immutable journal record;
                // the caller-supplied id remains the correlation stem only.
                // A compact per-event identifier keeps the required journal
                // filename below Windows MAX_PATH even in deep workspaces;
                // LinkGuid/AttemptId remain the correlation fields in JSON.
                RecordId = Guid.NewGuid().ToString("N"),
                EventId = attempt.EventId.ToString("D"),
                EventKind = eventKind,
                RecordedUtc = DateTime.UtcNow.ToString("o"),
                BusinessOutcome = EvidenceOutcomePolicy.ToContractString(
                    state == null ? EvidenceBusinessOutcome.FAILED : state.BusinessOutcome),
                TransactionOutcome = EvidenceOutcomePolicy.ToContractString(
                    state == null ? EvidenceTransactionOutcome.UNCONFIRMED : state.TransactionOutcome),
                EvidenceDelivery = EvidenceOutcomePolicy.ToContractString(
                    state == null ? EvidenceDeliveryOutcome.NOT_WRITTEN : state.EvidenceDelivery),
                Reason = state == null ? "The transaction outcome has not been confirmed." : state.Reason,
                FixedNotice = state != null && state.IsCommitObserved
                    ? EvidenceOutcomePolicy.CommitObservationNotice
                    : String.Empty,
                Report = attempt.Report ?? String.Empty
            };
        }

        private static string GetActor(Document document)
        {
            if (!IsLiveDocument(document))
            {
                return "unknown-user";
            }

            try
            {
                return document.Application == null
                    ? "unknown-user"
                    : document.Application.Username;
            }
            catch
            {
                return "unknown-user";
            }
        }

        private static string AppendReason(string prefix, string suffix)
        {
            if (String.IsNullOrWhiteSpace(suffix))
            {
                return prefix;
            }

            return prefix + " " + suffix;
        }

        private sealed class OperationEvidenceDocumentState
        {
            public Document Document { get; set; }
            public Document ClosingDocument { get; set; }
            public Guid DocumentSessionId { get; set; }
            public int ObservationGeneration { get; set; }
            public bool ClosingRequested { get; set; }
            public ElementId ReminderFrameId { get; set; }
            public bool UpdateReminderShown { get; set; }
            public IList<OperationEvidenceAttempt> Pending { get; private set; }
            public IList<OperationEvidenceAttempt> Observed { get; private set; }

            public OperationEvidenceDocumentState()
            {
                Pending = new List<OperationEvidenceAttempt>();
                Observed = new List<OperationEvidenceAttempt>();
            }
        }

        private enum DocumentStateLookup
        {
            Missing,
            Match,
            Invalid,
            Ambiguous
        }
    }

    internal sealed class OperationEvidenceAttempt
    {
        public Document Document { get; internal set; }
        public Guid DocumentSessionId { get; internal set; }
        public Guid AttemptId { get; internal set; }
        public Guid Token { get; internal set; }
        public Guid LinkGuid { get; internal set; }
        public string RecordId { get; internal set; }
        public ElementId StorageElementId { get; internal set; }
        public string StorageUniqueId { get; internal set; }
        public IList<Guid> PriorTokens { get; internal set; }
        public int PriorNextIndex { get; internal set; }
        public int ObservationGeneration { get; internal set; }
        public Guid EventId { get; internal set; }
        public bool WindowValid { get; internal set; }
        public bool BusinessMarked { get; internal set; }
        public bool AttemptRecorded { get; internal set; }
        public EvidenceBusinessOutcome AttemptBusinessOutcome { get; internal set; }
        public bool ReceiptWritten { get; internal set; }
        public EvidenceOutcomeState State { get; internal set; }
        public string UnconfirmedReason { get; internal set; }
        public string Report { get; internal set; }
        public IList<Guid> CommittedTokens { get; internal set; }
        public int CommittedNextIndex { get; internal set; }
        public int CommittedGeneration { get; internal set; }
    }

    internal sealed class OperationEvidenceObservationResult
    {
        public int PromotedCount { get; internal set; }
        public int RolledBackCount { get; internal set; }
        public int UnconfirmedCount { get; internal set; }
    }
}
