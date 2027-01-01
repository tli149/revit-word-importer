using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;

namespace RevitWordImporter.Revit
{
    /// <summary>
    /// Stores only the fixed-size token receipt on the DataStorage that already
    /// owns the linked import.  This class never creates a new DataStorage and
    /// is called only from the successful render subtransaction.
    /// </summary>
    internal static class OperationEvidenceReceiptRepository
    {
        internal const int RingCapacity = 8;

        // This schema was added after the others. Existing RWP schemas are intentionally not
        // changed, so old models remain valid legacy models until a normal
        // successful render first encounters this repository.
        internal static readonly Guid SchemaGuid =
            new Guid("4B80D4C6-1A6E-47E5-8FE4-7B5A6E130F4C");

        private const string SchemaName = "RwpAutoReflowOutcomeReceipt";
        private const string SchemaVersionField = "SchemaVersion";
        private const string TokensField = "Tokens";
        private const string NextIndexField = "NextIndex";
        private const int CurrentSchemaVersion = 1;

        internal sealed class ReceiptWriteResult
        {
            public bool Succeeded { get; set; }
            public ElementId StorageElementId { get; set; }
            public string StorageUniqueId { get; set; }
            public string FailureReason { get; set; }
            public OperationEvidenceReceipt Receipt { get; set; }
            public IList<Guid> PriorTokens { get; set; }
            public int PriorNextIndex { get; set; }
        }

        internal sealed class OperationEvidenceReceipt
        {
            private readonly IList<Guid> _tokens;

            public OperationEvidenceReceipt(
                string storageUniqueId,
                IList<Guid> tokens,
                int nextIndex)
            {
                StorageUniqueId = storageUniqueId ?? String.Empty;
                _tokens = tokens == null ? new List<Guid>() : new List<Guid>(tokens);
                NextIndex = nextIndex;
            }

            public string StorageUniqueId { get; private set; }

            public int NextIndex { get; private set; }

            public IList<Guid> Tokens
            {
                get { return new List<Guid>(_tokens); }
            }

            public bool Contains(Guid token)
            {
                return token != Guid.Empty && _tokens.Contains(token);
            }
        }

        /// <summary>
        /// Append a new token to the existing link DataStorage.  Every failure
        /// is returned to the caller; no exception is allowed to become the
        /// user's render/transaction result.
        /// </summary>
        public static bool TryAppend(
            Document document,
            Guid linkGuid,
            Guid token,
            out ReceiptWriteResult result)
        {
            result = new ReceiptWriteResult
            {
                FailureReason = "RECEIPT_NOT_WRITTEN"
            };

            if (document == null)
            {
                result.FailureReason = "DOCUMENT_NOT_AVAILABLE";
                return false;
            }

            if (linkGuid == Guid.Empty || token == Guid.Empty)
            {
                result.FailureReason = "LINK_OR_TOKEN_IDENTITY_MISSING";
                return false;
            }

            DataStorage storage = null;
            try
            {
                // FindImportLinkStorage is deliberately used instead of
                // DataStorage.Create.  Receipt evidence must stay inside the
                // successful link write set.
                storage = ManagedFrameRepository.FindImportLinkStorage(document, linkGuid);
                if (storage == null)
                {
                    result.FailureReason = "LINK_STORAGE_NOT_FOUND";
                    return false;
                }

                string storageUniqueId = storage.UniqueId;
                result.StorageElementId = storage.Id;
                Schema schema = GetOrCreateSchema();
                IList<Guid> tokens;
                int nextIndex;
                Entity existingEntity = storage.GetEntity(schema);
                if (!existingEntity.IsValid())
                {
                    tokens = CreateEmptyRing();
                    nextIndex = 0;
                }
                else if (!TryReadEntity(existingEntity, schema, out tokens, out nextIndex))
                {
                    result.StorageUniqueId = storageUniqueId;
                    result.FailureReason = "RECEIPT_ENTITY_INVALID_OR_SCHEMA_CONFLICT";
                    return false;
                }

                result.PriorTokens = new List<Guid>(tokens);
                result.PriorNextIndex = nextIndex;

                // A UUID collision would make the event ambiguous.  Leave the
                // model receipt untouched and fail closed instead.
                if (tokens.Contains(token))
                {
                    result.StorageUniqueId = storageUniqueId;
                    result.FailureReason = "TOKEN_ALREADY_PRESENT";
                    return false;
                }

                if (nextIndex < 0 || nextIndex >= RingCapacity)
                {
                    result.StorageUniqueId = storageUniqueId;
                    result.FailureReason = "RECEIPT_CURSOR_INVALID";
                    return false;
                }

                tokens[nextIndex] = token;
                int updatedNextIndex = (nextIndex + 1) % RingCapacity;
                Entity entity = new Entity(schema);
                entity.Set<int>(schema.GetField(SchemaVersionField), CurrentSchemaVersion);
                entity.Set<IList<string>>(
                    schema.GetField(TokensField),
                    tokens.Select(item => item == Guid.Empty ? String.Empty : item.ToString("D")).ToList());
                entity.Set<int>(schema.GetField(NextIndexField), updatedNextIndex);

                // Keep a native receipt failure inside a nested subtransaction
                // owned by this repository.  The caller's render
                // subtransaction remains available to commit its business
                // result even when SetEntity or the nested commit fails.
                SubTransaction receiptTransaction = new SubTransaction(document);
                bool started = false;
                try
                {
                    receiptTransaction.Start();
                    started = true;
                    storage.SetEntity(entity);
                    TransactionCommit.Require(receiptTransaction);
                }
                catch (Autodesk.Revit.Exceptions.RegenerationFailedException)
                {
                    TransactionCommit.AbandonAfterFatalRegeneration(receiptTransaction, started);
                    throw;
                }
                catch
                {
                    // A Commit that did not return Committed has already ended
                    // the nested transaction; only a Started one is rolled back,
                    // and a failing RollBack must not replace this failure.
                    TransactionCommit.RollBackIfStillStarted(receiptTransaction);
                    throw;
                }

                result.Succeeded = true;
                result.StorageUniqueId = storageUniqueId;
                result.Receipt = new OperationEvidenceReceipt(storageUniqueId, tokens, updatedNextIndex);
                result.FailureReason = String.Empty;
                return true;
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException)
            {
                throw;
            }
            catch (Exception exception)
            {
                if (storage != null)
                {
                    try
                    {
                        result.StorageUniqueId = storage.UniqueId;
                    }
                    catch
                    {
                        // The storage object itself may have become invalid;
                        // keep the safe empty identity in that case.
                    }
                }

                result.FailureReason = "RECEIPT_WRITE_FAILED: " + exception.Message;
                result.Succeeded = false;
                result.Receipt = null;
                return false;
            }
        }

        /// <summary>
        /// Compatibility overload useful to the updater and pure harness.
        /// </summary>
        public static bool TryAppend(
            Document document,
            Guid linkGuid,
            Guid token,
            out string storageUniqueId,
            out string failureReason)
        {
            ReceiptWriteResult result;
            bool succeeded = TryAppend(document, linkGuid, token, out result);
            storageUniqueId = result.StorageUniqueId;
            failureReason = result.FailureReason;
            return succeeded;
        }

        /// <summary>
        /// Read the existing ring in a DocumentChanged callback.  Reading a
        /// missing schema means a legacy model and therefore no matching token;
        /// it does not create or dirty the model.
        /// </summary>
        public static bool TryRead(
            Document document,
            Guid linkGuid,
            out OperationEvidenceReceipt receipt,
            out string failureReason)
        {
            receipt = null;
            failureReason = String.Empty;
            if (document == null || linkGuid == Guid.Empty)
            {
                failureReason = "DOCUMENT_OR_LINK_IDENTITY_MISSING";
                return false;
            }

            try
            {
                DataStorage storage = ManagedFrameRepository.FindImportLinkStorage(document, linkGuid);
                if (storage == null)
                {
                    failureReason = "LINK_STORAGE_NOT_FOUND";
                    return false;
                }

                Schema schema = Schema.Lookup(SchemaGuid);
                if (schema == null)
                {
                    failureReason = "RECEIPT_SCHEMA_NOT_PRESENT";
                    return false;
                }

                if (!IsCompatibleSchema(schema))
                {
                    failureReason = "RECEIPT_SCHEMA_FIELDS_CONFLICT";
                    return false;
                }

                IList<Guid> tokens;
                int nextIndex;
                if (!TryReadEntity(storage, schema, out tokens, out nextIndex))
                {
                    failureReason = "RECEIPT_ENTITY_NOT_PRESENT_OR_INVALID";
                    return false;
                }

                receipt = new OperationEvidenceReceipt(storage.UniqueId, tokens, nextIndex);
                return true;
            }
            catch (Exception exception)
            {
                failureReason = "RECEIPT_READ_FAILED: " + exception.Message;
                return false;
            }
        }

        public static IList<Guid> ReadTokens(Document document, Guid linkGuid)
        {
            OperationEvidenceReceipt receipt;
            string ignored;
            return TryRead(document, linkGuid, out receipt, out ignored) && receipt != null
                ? receipt.Tokens
                : new List<Guid>();
        }

        private static IList<Guid> CreateEmptyRing()
        {
            IList<Guid> tokens = new List<Guid>();
            for (int i = 0; i < RingCapacity; i++)
            {
                tokens.Add(Guid.Empty);
            }

            return tokens;
        }

        private static bool TryReadEntity(
            DataStorage storage,
            Schema schema,
            out IList<Guid> tokens,
            out int nextIndex)
        {
            tokens = CreateEmptyRing();
            nextIndex = 0;
            if (storage == null || schema == null)
            {
                return false;
            }

            Entity entity = storage.GetEntity(schema);
            return TryReadEntity(entity, schema, out tokens, out nextIndex);
        }

        private static bool TryReadEntity(
            Entity entity,
            Schema schema,
            out IList<Guid> tokens,
            out int nextIndex)
        {
            tokens = CreateEmptyRing();
            nextIndex = 0;
            if (schema == null)
            {
                return false;
            }

            if (!entity.IsValid())
            {
                return false;
            }

            int schemaVersion = entity.Get<int>(schema.GetField(SchemaVersionField));
            if (schemaVersion != CurrentSchemaVersion)
            {
                return false;
            }

            IList<string> stored = entity.Get<IList<string>>(schema.GetField(TokensField));
            if (stored == null || stored.Count != RingCapacity)
            {
                return false;
            }

            nextIndex = entity.Get<int>(schema.GetField(NextIndexField));
            if (nextIndex < 0 || nextIndex >= RingCapacity)
            {
                return false;
            }

            for (int i = 0; i < RingCapacity; i++)
            {
                if (String.IsNullOrWhiteSpace(stored[i]))
                {
                    tokens[i] = Guid.Empty;
                    continue;
                }

                Guid parsed;
                if (!Guid.TryParse(stored[i], out parsed) || parsed == Guid.Empty)
                {
                    return false;
                }

                tokens[i] = parsed;
            }

            return true;
        }

        private static Schema GetOrCreateSchema()
        {
            Schema existing = Schema.Lookup(SchemaGuid);
            if (existing != null)
            {
                // A schema GUID is not enough to establish compatibility.  A
                // conflicting persisted schema must remain untouched and fail
                // closed instead of being reinterpreted as an empty ring.
                if (!String.Equals(existing.SchemaName, SchemaName, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("RECEIPT_SCHEMA_NAME_CONFLICT");
                }

                if (!IsCompatibleSchema(existing))
                {
                    throw new InvalidOperationException("RECEIPT_SCHEMA_FIELDS_CONFLICT");
                }

                return existing;
            }

            SchemaBuilder builder = new SchemaBuilder(SchemaGuid);
            builder.SetSchemaName(SchemaName);
            builder.SetReadAccessLevel(AccessLevel.Public);
            builder.SetWriteAccessLevel(AccessLevel.Public);
            builder.SetDocumentation("RWP automatic reflow transaction-outcome receipt ring.");
            builder.AddSimpleField(SchemaVersionField, typeof(int));
            builder.AddArrayField(TokensField, typeof(string));
            builder.AddSimpleField(NextIndexField, typeof(int));
            return builder.Finish();
        }

        private static bool IsCompatibleSchema(Schema schema)
        {
            if (schema == null ||
                !String.Equals(schema.SchemaName, SchemaName, StringComparison.Ordinal))
            {
                return false;
            }

            IList<Field> fields = schema.ListFields();
            if (fields == null || fields.Count != 3)
            {
                return false;
            }

            Field version = schema.GetField(SchemaVersionField);
            Field tokens = schema.GetField(TokensField);
            Field cursor = schema.GetField(NextIndexField);
            return version != null &&
                tokens != null &&
                cursor != null &&
                version.ValueType == typeof(int) &&
                version.ContainerType == ContainerType.Simple &&
                tokens.ValueType == typeof(string) &&
                tokens.ContainerType == ContainerType.Array &&
                cursor.ValueType == typeof(int) &&
                cursor.ContainerType == ContainerType.Simple;
        }
    }
}
