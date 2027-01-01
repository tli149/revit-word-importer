using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using RevitWordImporter.Core;

namespace RevitWordImporter.Revit
{
    /// <summary>
    /// Writes the first-stage updater outcome outside the Revit model.  Every
    /// write is best effort and is deliberately isolated from the model
    /// transaction.  A journal name contains an attempt UUID and caller record
    /// id; it does not expose the development backlog number.
    /// </summary>
    internal sealed class OperationEvidenceJournal
    {
        internal const string JournalStem = "RWP_AutoReflowOutcome";

        private readonly object _sync = new object();
        private readonly Guid _processSessionId;

        public OperationEvidenceJournal(Guid processSessionId)
        {
            _processSessionId = processSessionId == Guid.Empty ? Guid.NewGuid() : processSessionId;
        }

        public Guid ProcessSessionId
        {
            get { return _processSessionId; }
        }

        /// <summary>
        /// Records an attempt whose business work completed but whose enclosing
        /// transaction is not yet observed.  This also replaces the legacy
        /// latest text with an explicit unconfirmed state, so an older success
        /// cannot be mistaken for the current attempt.
        /// </summary>
        public EvidenceOutcomeState WriteUnconfirmed(
            EvidenceOutcomeRecord record,
            string actor,
            bool failureLatest)
        {
            if (record == null)
            {
                return EvidenceOutcomePolicy.WithDelivery(null, EvidenceDeliveryOutcome.IO_FAILED);
            }

            try
            {
                record.FixedNotice = String.Empty;
                EnsureProvenance(record);
                record.EvidenceDelivery = "WRITTEN";
                lock (_sync)
                {
                    WriteJournalJson(record);
                    WriteLegacyLatest(record, actor, failureLatest);
                }

                return EvidenceOutcomePolicy.WithDelivery(
                    StateFromRecord(record),
                    EvidenceDeliveryOutcome.WRITTEN);
            }
            catch (Exception exception)
            {
                record.EvidenceDelivery = "IO_FAILED";
                record.Reason = AppendReason(record.Reason, "Evidence I/O failed: " + exception.Message);
                TryWriteJournalJson(record);
                return EvidenceOutcomePolicy.WithDelivery(
                    StateFromRecord(record),
                    EvidenceDeliveryOutcome.IO_FAILED);
            }
        }

        /// <summary>
        /// Records the first commit observation.  The JSON archive is complete
        /// before the legacy latest/alias files are replaced.
        /// </summary>
        public EvidenceOutcomeState WriteCommitted(
            EvidenceOutcomeRecord record,
            string actor)
        {
            if (record == null)
            {
                return EvidenceOutcomePolicy.WithDelivery(null, EvidenceDeliveryOutcome.IO_FAILED);
            }

            try
            {
                record.FixedNotice = EvidenceOutcomePolicy.CommitObservationNotice;
                EnsureProvenance(record);
                record.EvidenceDelivery = "WRITTEN";
                lock (_sync)
                {
                    WriteJournalJson(record);
                    WriteLegacyCommitted(record, actor);
                }

                return EvidenceOutcomePolicy.WithDelivery(
                    StateFromRecord(record),
                    EvidenceDeliveryOutcome.WRITTEN);
            }
            catch (Exception exception)
            {
                record.EvidenceDelivery = "IO_FAILED";
                record.Reason = AppendReason(record.Reason, "Evidence I/O failed: " + exception.Message);
                TryWriteJournalJson(record);
                return EvidenceOutcomePolicy.WithDelivery(
                    StateFromRecord(record),
                    EvidenceDeliveryOutcome.IO_FAILED);
            }
        }

        public EvidenceOutcomeState WriteFailure(
            EvidenceOutcomeRecord record,
            string actor)
        {
            return WriteUnconfirmed(record, actor, true);
        }

        internal string GetJournalPath(EvidenceOutcomeRecord record)
        {
            if (record == null)
            {
                throw new ArgumentNullException("record");
            }

            string attempt = SanitizeFilePart(
                String.IsNullOrWhiteSpace(record.JournalId) ? record.AttemptId : record.JournalId);
            if (String.IsNullOrEmpty(attempt))
            {
                attempt = Guid.NewGuid().ToString("D");
            }

            string recordId = SanitizeFilePart(record.RecordId);
            if (String.IsNullOrEmpty(recordId))
            {
                recordId = "unknown-record";
            }

            string directory = GetHistoryDirectory();
            return Path.Combine(
                directory,
                JournalStem + "." + attempt + "." + recordId + ".json");
        }

        private void WriteJournalJson(EvidenceOutcomeRecord record)
        {
            EnsureProvenance(record);
            if (String.IsNullOrWhiteSpace(record.JournalId))
            {
                record.JournalId = Guid.NewGuid().ToString("N");
            }

            string path = GetJournalPath(record);
            string contents = Serialize(record);
            if (File.Exists(path))
            {
                string existing = File.ReadAllText(path, Encoding.UTF8);
                if (String.Equals(existing, contents, StringComparison.Ordinal))
                {
                    return;
                }

                // A journal path is an immutable archive.  A retry or a later
                // lifecycle event receives a new UUID instead of replacing the
                // earlier bytes.
                record.JournalId = Guid.NewGuid().ToString("D");
                path = GetJournalPath(record);
                contents = Serialize(record);
            }

            WriteImmutable(path, contents);
        }

        private void TryWriteJournalJson(EvidenceOutcomeRecord record)
        {
            try
            {
                lock (_sync)
                {
                    WriteJournalJson(record);
                }
            }
            catch
            {
                // The caller already receives IO_FAILED.  Never throw into a
                // Revit updater because external evidence could not be written.
            }
        }

        private static string GetHistoryDirectory()
        {
            string generated = Path.GetDirectoryName(Phase1ArtifactWriter.GetPath("RWP_AutoReflowOutcome.path-probe"));
            string history = Path.Combine(generated, "worksharing-history");
            Directory.CreateDirectory(history);
            return history;
        }

        private static void WriteLegacyLatest(
            EvidenceOutcomeRecord record,
            string actor,
            bool failureLatest)
        {
            string text = BuildLegacyText(record);
            EnsureLatestPairWritable(
                failureLatest ? "RWP_Phase4_AutoReflow.last-error.txt" : "RWP_Phase4_AutoReflow.last.txt",
                failureLatest ? "RWP_V11_Phase2_AutoReflow.last-error.txt" : "RWP_V11_Phase2_AutoReflow.last.txt");
            string archivePath;
            Phase1ArtifactWriter.WriteWithArchiveAfterArchive(
                failureLatest ? "RWP_Phase4_AutoReflow.last-error.txt" : "RWP_Phase4_AutoReflow.last.txt",
                actor,
                text,
                out archivePath);
            Phase1ArtifactWriter.WriteLatestAtomically(
                failureLatest ? "RWP_V11_Phase2_AutoReflow.last-error.txt" : "RWP_V11_Phase2_AutoReflow.last.txt",
                text);
        }

        private static void WriteLegacyCommitted(
            EvidenceOutcomeRecord record,
            string actor)
        {
            string text = BuildLegacyText(record);
            EnsureLatestPairWritable(
                "RWP_Phase4_AutoReflow.last.txt",
                "RWP_V11_Phase2_AutoReflow.last.txt");
            string archivePath;
            Phase1ArtifactWriter.WriteWithArchiveAfterArchive(
                "RWP_Phase4_AutoReflow.last.txt",
                actor,
                text,
                out archivePath);
            Phase1ArtifactWriter.WriteLatestAtomically(
                "RWP_V11_Phase2_AutoReflow.last.txt",
                text);
        }

        private static void EnsureLatestPairWritable(
            string phase4FileName,
            string aliasFileName)
        {
            ProbeLatestWritable(Phase1ArtifactWriter.GetPath(phase4FileName));
            ProbeLatestWritable(Phase1ArtifactWriter.GetPath(aliasFileName));
        }

        private static void ProbeLatestWritable(string path)
        {
            if (!File.Exists(path))
            {
                return;
            }

            FileAttributes attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReadOnly) != 0)
            {
                throw new UnauthorizedAccessException("Latest evidence file is read-only: " + path);
            }

            // Request all sharing modes.  An existing external reader that
            // denied sharing must be detected before either member of the pair
            // is replaced.
            using (FileStream probe = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite))
            {
            }
        }

        private static string BuildLegacyText(EvidenceOutcomeRecord record)
        {
            StringBuilder text = new StringBuilder();
            text.AppendLine("RWP Phase 4 automatic reflow outcome");
            text.AppendLine("Schema: " + Safe(record.SchemaVersion));
            text.AppendLine("Process session: " + Safe(record.ProcessSessionId));
            text.AppendLine("Document session: " + Safe(record.DocumentSessionId));
            text.AppendLine("Attempt: " + Safe(record.AttemptId));
            text.AppendLine("Token: " + Safe(record.Token));
            text.AppendLine("Link ID: " + Safe(record.LinkGuid));
            text.AppendLine("Storage: " + Safe(record.StorageUniqueId));
            text.AppendLine("Record ID: " + Safe(record.RecordId));
            text.AppendLine("Event: " + Safe(record.EventKind));
            text.AppendLine("Business outcome: " + Safe(record.BusinessOutcome));
            text.AppendLine("Transaction outcome: " + Safe(record.TransactionOutcome));
            text.AppendLine("Evidence delivery: " + Safe(record.EvidenceDelivery));
            text.AppendLine("Reason: " + Safe(record.Reason));
            text.AppendLine("Build profile: " + Safe(record.BuildProfile));
            text.AppendLine("Build provenance: " + Safe(record.BuildProvenance));
            text.AppendLine("DLL path: " + Safe(record.DllPath));
            text.AppendLine("DLL bytes: " + Safe(record.DllBytes));
            text.AppendLine("DLL SHA-256: " + Safe(record.DllSha256));
            if (!String.IsNullOrWhiteSpace(record.FixedNotice))
            {
                text.AppendLine(record.FixedNotice);
            }

            if (!String.IsNullOrWhiteSpace(record.Report))
            {
                text.AppendLine();
                text.AppendLine(record.Report);
            }

            return text.ToString();
        }

        private static EvidenceOutcomeState StateFromRecord(EvidenceOutcomeRecord record)
        {
            // An unknown business outcome must never read back as success.  Like
            // the transaction and delivery axes below, anything unrecognized
            // falls to the non-success value and says so in the reason.
            string succeededToken = EvidenceOutcomePolicy.ToContractString(EvidenceBusinessOutcome.SUCCEEDED);
            string failedToken = EvidenceOutcomePolicy.ToContractString(EvidenceBusinessOutcome.FAILED);
            EvidenceBusinessOutcome business = EvidenceBusinessOutcome.FAILED;
            string reason = record.Reason;
            if (String.Equals(record.BusinessOutcome, succeededToken, StringComparison.Ordinal))
            {
                business = EvidenceBusinessOutcome.SUCCEEDED;
            }
            else if (!String.Equals(record.BusinessOutcome, failedToken, StringComparison.Ordinal))
            {
                reason = AppendReason(
                    reason,
                    "Unrecognized business outcome '" + (record.BusinessOutcome ?? "<null>") +
                    "'; treated as " + failedToken + ".");
            }

            EvidenceTransactionOutcome transaction = EvidenceTransactionOutcome.UNCONFIRMED;
            if (String.Equals(record.TransactionOutcome, "COMMIT_OBSERVED", StringComparison.Ordinal))
            {
                transaction = EvidenceTransactionOutcome.COMMIT_OBSERVED;
            }
            else if (String.Equals(record.TransactionOutcome, "ROLLED_BACK", StringComparison.Ordinal))
            {
                transaction = EvidenceTransactionOutcome.ROLLED_BACK;
            }

            EvidenceDeliveryOutcome delivery = EvidenceDeliveryOutcome.NOT_WRITTEN;
            if (String.Equals(record.EvidenceDelivery, "WRITTEN", StringComparison.Ordinal))
            {
                delivery = EvidenceDeliveryOutcome.WRITTEN;
            }
            else if (String.Equals(record.EvidenceDelivery, "IO_FAILED", StringComparison.Ordinal))
            {
                delivery = EvidenceDeliveryOutcome.IO_FAILED;
            }

            return new EvidenceOutcomeState(business, transaction, delivery, reason);
        }

        private static string AppendReason(string current, string addition)
        {
            if (String.IsNullOrWhiteSpace(current))
            {
                return addition;
            }

            return current.TrimEnd() + " " + addition;
        }

        private static string Safe(string value)
        {
            return value ?? String.Empty;
        }

        private static string SanitizeFilePart(string value)
        {
            if (String.IsNullOrWhiteSpace(value))
            {
                return String.Empty;
            }

            StringBuilder safe = new StringBuilder();
            foreach (char character in value.Trim())
            {
                if ((character >= 'a' && character <= 'z') ||
                    (character >= 'A' && character <= 'Z') ||
                    (character >= '0' && character <= '9') ||
                    character == '-' ||
                    character == '_')
                {
                    safe.Append(character);
                }
                else
                {
                    safe.Append('_');
                }

                if (safe.Length >= 96)
                {
                    break;
                }
            }

            return safe.ToString();
        }

        private static string Serialize(EvidenceOutcomeRecord record)
        {
            StringBuilder json = new StringBuilder();
            json.Append("{");
            AppendJson(json, "schema", EvidenceOutcomeRecord.Schema);
            AppendJson(json, "schemaVersion", record.SchemaVersion);
            AppendJson(json, "processSessionId", record.ProcessSessionId);
            AppendJson(json, "documentSessionId", record.DocumentSessionId);
            AppendJson(json, "attemptId", record.AttemptId);
            AppendJson(json, "token", record.Token);
            AppendJson(json, "linkGuid", record.LinkGuid);
            AppendJson(json, "storageUniqueId", record.StorageUniqueId);
            AppendJson(json, "recordId", record.RecordId);
            AppendJson(json, "eventId", record.EventId);
            AppendJson(json, "eventKind", record.EventKind);
            AppendJson(json, "recordedUtc", record.RecordedUtc);
            AppendJson(json, "businessOutcome", record.BusinessOutcome);
            AppendJson(json, "transactionOutcome", record.TransactionOutcome);
            AppendJson(json, "evidenceDelivery", record.EvidenceDelivery);
            AppendJson(json, "reason", record.Reason);
            AppendJson(json, "fixedNotice", record.FixedNotice);
            AppendJson(json, "report", record.Report);
            AppendJson(json, "journalId", record.JournalId);
            AppendJson(json, "sourcePath", record.SourcePath);
            AppendJson(json, "sourceBytes", record.SourceBytes);
            AppendJson(json, "sourceSha256", record.SourceSha256);
            AppendJson(json, "dllPath", record.DllPath);
            AppendJson(json, "dllBytes", record.DllBytes);
            AppendJson(json, "dllSha256", record.DllSha256);
            AppendJson(json, "buildProfile", record.BuildProfile);
            AppendJson(json, "buildProvenance", record.BuildProvenance);
            if (json[json.Length - 1] == ',')
            {
                json.Length--;
            }

            json.Append("}");
            return json.ToString();
        }

        private static void AppendJson(StringBuilder json, string name, string value)
        {
            json.Append('"');
            json.Append(EvidenceJson.Escape(name));
            json.Append("\":\"");
            json.Append(EvidenceJson.Escape(value));
            json.Append("\",");
        }

        private static void EnsureProvenance(EvidenceOutcomeRecord record)
        {
            if (record == null)
            {
                return;
            }

            if (String.IsNullOrWhiteSpace(record.SourcePath))
            {
                record.SourcePath = "UNAVAILABLE_RUNTIME";
            }

            if (String.IsNullOrWhiteSpace(record.SourceBytes))
            {
                record.SourceBytes = "UNAVAILABLE_RUNTIME";
            }

            if (String.IsNullOrWhiteSpace(record.SourceSha256))
            {
                record.SourceSha256 = "UNAVAILABLE_RUNTIME";
            }

            if (String.IsNullOrWhiteSpace(record.DllPath) ||
                String.IsNullOrWhiteSpace(record.DllBytes) ||
                String.IsNullOrWhiteSpace(record.DllSha256))
            {
                string path = typeof(OperationEvidenceJournal).Assembly.Location;
                record.DllPath = String.IsNullOrWhiteSpace(path) ? "UNAVAILABLE_RUNTIME" : path;
                try
                {
                    FileInfo info = new FileInfo(path);
                    if (!info.Exists)
                    {
                        record.DllBytes = "UNAVAILABLE_RUNTIME";
                        record.DllSha256 = "UNAVAILABLE_RUNTIME";
                    }
                    else
                    {
                        record.DllBytes = info.Length.ToString();
                        using (FileStream stream = File.OpenRead(path))
                        using (SHA256 sha = SHA256.Create())
                        {
                            record.DllSha256 = ToLowerHex(sha.ComputeHash(stream));
                        }
                    }
                }
                catch
                {
                    record.DllBytes = "UNAVAILABLE_RUNTIME";
                    record.DllSha256 = "UNAVAILABLE_RUNTIME";
                }
            }

            if (String.IsNullOrWhiteSpace(record.BuildProfile))
            {
#if RWP_WORKSHARING_PAIR_QA
                record.BuildProfile = "WORKSHARING_PAIR_QA";
#elif RWP_QA_TEST_HOOKS
                record.BuildProfile = "QA_NON_PAIR";
#else
                record.BuildProfile = "ProductLocked";
#endif
            }

            if (String.IsNullOrWhiteSpace(record.BuildProvenance))
            {
                try
                {
                    record.BuildProvenance =
                        "assembly=" + typeof(OperationEvidenceJournal).Assembly.FullName +
                        "; source identity unavailable at runtime; consult build manifest";
                }
                catch
                {
                    record.BuildProvenance =
                        "runtime assembly identity unavailable; source identity unavailable at runtime";
                }
            }
        }

        private static string ToLowerHex(byte[] bytes)
        {
            if (bytes == null)
            {
                return "UNAVAILABLE_RUNTIME";
            }

            StringBuilder text = new StringBuilder(bytes.Length * 2);
            foreach (byte value in bytes)
            {
                text.Append(value.ToString("x2"));
            }

            return text.ToString();
        }

        private static void WriteImmutable(string path, string contents)
        {
            string directory = Path.GetDirectoryName(path);
            string temporary = Path.Combine(
                directory,
                "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (FileStream stream = new FileStream(
                    temporary,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.Read))
                using (StreamWriter writer = new StreamWriter(stream, new UTF8Encoding(false)))
                {
                    writer.Write(contents);
                    writer.Flush();
                    stream.Flush(true);
                }

                // Publish the final archive name only after the full UTF-8
                // payload is closed.  Move is create-only: a retry can never
                // replace an existing journal archive.
                File.Move(temporary, path);
            }
            catch
            {
                if (File.Exists(temporary))
                {
                    File.Delete(temporary);
                }

                throw;
            }
        }
    }
}
