using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using RevitWordImporter.Docx;

namespace RevitWordImporter.Revit
{
    /// <summary>
    /// Returned by a lifecycle operation only after its transaction committed;
    /// an operation that did not commit throws instead.  Every read the result
    /// needs is therefore done before the commit, and a caller may treat the
    /// existence of a result as "committed".
    /// </summary>
    internal sealed class LinkLifecycleResult
    {
        public string Operation { get; set; }
        public Guid SourceLinkGuid { get; set; }
        public Guid TargetLinkGuid { get; set; }
        public Guid FrameGuid { get; set; }
        public int SourceFrameCount { get; set; }
        public int TargetFrameCount { get; set; }
        public int DeletedOwnedNoteCount { get; set; }
        public int RetainedShellCount { get; set; }
        public bool SourceRenderCompleted { get; set; }
        public bool TargetRenderCompleted { get; set; }
    }

    /// <summary>
    /// Phase 5 mutation boundary. Callers receive all-or-nothing Revit
    /// transactions; file snapshots are captured before the first mutation.
    /// </summary>
    internal static class LinkLifecycleEvidence
    {
        // Evidence for an operation that already committed, so a failed write
        // is returned for the caller to show beside the committed change.
        public static ArtifactWriteResult TryWrite(LinkLifecycleResult result)
        {
            string fileName = result.Operation == "Reassign" ? "RWP_V11_Phase5_Reassign.last.json" :
                result.Operation == "DeleteLink" ? "RWP_V11_Phase5_Delete.last.json" :
                "RWP_V11_Phase5_ShellMigration.last.json";
            string json = "{\n" +
                "  \"contract\": \"RWP v1.1 Phase 5 Link Lifecycle\",\n" +
                "  \"executedUtc\": \"" + DateTime.UtcNow.ToString("o") + "\",\n" +
                "  \"result\": \"COMMITTED\",\n" +
                "  \"operation\": \"" + result.Operation + "\",\n" +
                "  \"sourceLinkGuid\": \"" + result.SourceLinkGuid.ToString("D") + "\",\n" +
                "  \"targetLinkGuid\": \"" + result.TargetLinkGuid.ToString("D") + "\",\n" +
                "  \"frameGuid\": \"" + result.FrameGuid.ToString("D") + "\",\n" +
                "  \"sourceFrameCount\": " + result.SourceFrameCount + ",\n" +
                "  \"targetFrameCount\": " + result.TargetFrameCount + ",\n" +
                "  \"deletedOwnedNoteCount\": " + result.DeletedOwnedNoteCount + ",\n" +
                "  \"retainedShellCount\": " + result.RetainedShellCount + ",\n" +
                "  \"sourceRenderCompleted\": " + result.SourceRenderCompleted.ToString().ToLowerInvariant() + ",\n" +
                "  \"targetRenderCompleted\": " + result.TargetRenderCompleted.ToString().ToLowerInvariant() + "\n" +
                "}\n";
            if (result.Operation == "AssignShell" || result.Operation == "AssignLegacyFrame" || result.Operation == "CleanupToShell")
            {
                ArtifactWriteResult operationFile = Phase1ArtifactWriter.TryWrite("RWP_V11_Phase5_" + result.Operation + ".last.json", json);
                if (!operationFile.Written)
                {
                    return operationFile;
                }
            }
            return Phase1ArtifactWriter.TryWrite(fileName, json);
        }
    }
    internal static partial class LinkLifecycleService
    {
        // Extension point for QA builds; no implementation in the product, so the call is compiled away.
        static partial void OnMutationApplied(string stage);
        // Extension point for QA builds; no implementation in the product, so the call is compiled away.
        static partial void OnBeforeSourceRead(string sourcePath);

        public static LinkLifecycleResult ReassignFrame(Document document, Guid frameGuid, Guid targetLinkGuid)
        {
            RequireMutationAllowed(document);
            ManagedFrameAssetRecord asset = FindAsset(document, frameGuid);
            if (asset.Kind != ManagedFrameAssignmentKind.Assigned)
            {
                throw new InvalidOperationException("Only an assigned managed frame can be reassigned.");
            }
            if (asset.LinkGuid == targetLinkGuid)
            {
                throw new InvalidOperationException("The frame already belongs to the selected target link.");
            }

            ImportLinkRecord source = FindLink(document, asset.LinkGuid);
            ImportLinkRecord target = FindLink(document, targetLinkGuid);
            if (source.SheetId != target.SheetId)
            {
                throw new InvalidOperationException("Frame reassignment is allowed only between links on the same sheet.");
            }

            FamilyInstance frame = document.GetElement(asset.Frame.FrameId) as FamilyInstance;
            ValidateAssignedPrimary(document, frame, asset.Frame, source.LinkGuid);
            PreparedLifecycleSource sourceInput = Prepare(document, source);
            PreparedLifecycleSource targetInput = Prepare(document, target);
            Transaction transaction = new Transaction(document, "Word Importer: Move frame");
            bool started = false;
            try
            {
                transaction.Start();
                started = true;
                ManagedFrameRepository.MergeProjectIndex(document);
                FrameLinkMetadata.Clear(frame);
                FrameAssignmentService.Assign(document, target, asset.Frame, false);
                CompactFlowOrders(document, source);
                CompactFlowOrders(document, target);
                OnMutationApplied("AfterReassignMutation");

                bool sourceRendered = RenderOrInvalidateNoFrames(document, sourceInput);
                bool targetRendered = RenderOrInvalidateNoFrames(document, targetInput);
                // Every document read the result needs happens before the commit,
                // so nothing after it can throw: a caller that receives a result
                // knows the transaction committed, and any exception means it did not.
                LinkLifecycleResult result = new LinkLifecycleResult
                {
                    Operation = "Reassign",
                    SourceLinkGuid = source.LinkGuid,
                    TargetLinkGuid = target.LinkGuid,
                    FrameGuid = frameGuid,
                    SourceFrameCount = ManagedFrameRepository.GetManagedFramesForLink(document, source.SheetId, source.LinkGuid).Count,
                    TargetFrameCount = ManagedFrameRepository.GetManagedFramesForLink(document, target.SheetId, target.LinkGuid).Count,
                    SourceRenderCompleted = sourceRendered,
                    TargetRenderCompleted = targetRendered
                };
                TransactionCommit.Require(transaction);
                return result;
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException)
            {
                TransactionCommit.AbandonAfterFatalRegeneration(transaction, started);
                throw;
            }
            catch (Exception failure)
            {
                Exception replacement = RollBackAfterFailure(transaction, failure);
                if (replacement != null)
                {
                    throw replacement;
                }
                throw;
            }
        }

        public static LinkLifecycleResult AssignShell(Document document, Guid frameGuid, Guid targetLinkGuid, bool cleanupLegacyProbe)
        {
            RequireMutationAllowed(document);
            ManagedFrameAssetRecord asset = FindAsset(document, frameGuid);
            if (asset.Kind == ManagedFrameAssignmentKind.Assigned)
            {
                throw new InvalidOperationException("The selected frame is already assigned.");
            }
            if (asset.Kind == ManagedFrameAssignmentKind.LegacyProbePresent && !cleanupLegacyProbe)
            {
                throw new InvalidOperationException("Use Assign Legacy Frame for an asset that still has a legacy probe.");
            }

            ImportLinkRecord target = FindLink(document, targetLinkGuid);
            Viewport viewport = document.GetElement(asset.Frame.ViewportId) as Viewport;
            if (viewport == null || viewport.SheetId != target.SheetId)
            {
                throw new InvalidOperationException("The shell and target link must belong to the same sheet.");
            }

            PreparedLifecycleSource targetInput = Prepare(document, target);
            Transaction transaction = new Transaction(document, cleanupLegacyProbe ? "Word Importer: Use old frame" : "Word Importer: Use empty frame");
            bool started = false;
            try
            {
                transaction.Start();
                started = true;
                ManagedFrameRepository.MergeProjectIndex(document);
                FrameAssignmentService.Assign(document, target, asset.Frame, cleanupLegacyProbe);
                CompactFlowOrders(document, target);
                OnMutationApplied("AfterAssignMutation");
                bool rendered = RenderOrInvalidateNoFrames(document, targetInput);
                // Read before the commit for the same reason as in ReassignFrame.
                LinkLifecycleResult result = new LinkLifecycleResult
                {
                    Operation = cleanupLegacyProbe ? "AssignLegacyFrame" : "AssignShell",
                    TargetLinkGuid = target.LinkGuid,
                    FrameGuid = frameGuid,
                    TargetFrameCount = ManagedFrameRepository.GetManagedFramesForLink(document, target.SheetId, target.LinkGuid).Count,
                    TargetRenderCompleted = rendered
                };
                TransactionCommit.Require(transaction);
                return result;
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException)
            {
                TransactionCommit.AbandonAfterFatalRegeneration(transaction, started);
                throw;
            }
            catch (Exception failure)
            {
                Exception replacement = RollBackAfterFailure(transaction, failure);
                if (replacement != null)
                {
                    throw replacement;
                }
                throw;
            }
        }

        public static LinkLifecycleResult CleanupLegacyToShell(Document document, Guid frameGuid)
        {
            RequireMutationAllowed(document);
            ManagedFrameAssetRecord asset = FindAsset(document, frameGuid);
            if (asset.Kind != ManagedFrameAssignmentKind.LegacyProbePresent)
            {
                throw new InvalidOperationException("The selected asset does not require legacy cleanup.");
            }

            FamilyInstance frame = document.GetElement(asset.Frame.FrameId) as FamilyInstance;
            Transaction transaction = new Transaction(document, "Word Importer: Convert old frame");
            bool started = false;
            try
            {
                transaction.Start();
                started = true;
                ManagedFrameRepository.MergeProjectIndex(document);
                FrameAssignmentService.CleanupLegacyProbe(document, frame, asset.Frame);
                FrameLinkMetadata.Clear(frame);
                asset.Frame.FlowOrder = 0;
                ManagedFrameRepository.RegisterManagedFrame(document, asset.Frame);
                OnMutationApplied("AfterCleanupMutation");
                TransactionCommit.Require(transaction);
                return new LinkLifecycleResult { Operation = "CleanupToShell", FrameGuid = frameGuid, RetainedShellCount = 1 };
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException)
            {
                TransactionCommit.AbandonAfterFatalRegeneration(transaction, started);
                throw;
            }
            catch (Exception failure)
            {
                Exception replacement = RollBackAfterFailure(transaction, failure);
                if (replacement != null)
                {
                    throw replacement;
                }
                throw;
            }
        }

        public static LinkLifecycleResult DeleteLink(Document document, Guid linkGuid)
        {
            RequireMutationAllowed(document);
            ImportLinkRecord link = FindLink(document, linkGuid);
            IList<ManagedFrameRecord> frames = ManagedFrameRepository.GetManagedFramesForLink(document, link.SheetId, linkGuid);
            foreach (ManagedFrameRecord record in frames)
            {
                ValidateAssignedPrimary(document, document.GetElement(record.FrameId) as FamilyInstance, record, linkGuid);
            }

            IList<GeneratedTextNoteRecord> ownedNotes = GeneratedTextNoteMetadata.GetForLink(document, linkGuid);
            Transaction transaction = new Transaction(document, "Word Importer: Delete link");
            bool started = false;
            try
            {
                transaction.Start();
                started = true;
                ManagedFrameRepository.MergeProjectIndex(document);
                foreach (GeneratedTextNoteRecord owned in ownedNotes)
                {
                    if (document.GetElement(owned.NoteId) != null)
                    {
                        document.Delete(owned.NoteId);
                    }
                }

                foreach (ManagedFrameRecord record in frames)
                {
                    FamilyInstance frame = document.GetElement(record.FrameId) as FamilyInstance;
                    FrameLinkMetadata.Clear(frame);
                    FrameMetadata.Attach(frame, ElementId.InvalidElementId);
                    record.TextNoteId = ElementId.InvalidElementId;
                    record.FlowOrder = 0;
                    ManagedFrameRepository.RegisterManagedFrame(document, record);
                }

                RwpStyleRepository.Delete(document, linkGuid);
                if (!ManagedFrameRepository.DeleteImportLink(document, linkGuid))
                {
                    throw new InvalidOperationException("The link storage disappeared during deletion.");
                }
                OnMutationApplied("AfterDeleteMutation");
                TransactionCommit.Require(transaction);
                return new LinkLifecycleResult
                {
                    Operation = "DeleteLink",
                    SourceLinkGuid = linkGuid,
                    DeletedOwnedNoteCount = ownedNotes.Count,
                    RetainedShellCount = frames.Count
                };
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException)
            {
                TransactionCommit.AbandonAfterFatalRegeneration(transaction, started);
                throw;
            }
            catch (Exception failure)
            {
                Exception replacement = RollBackAfterFailure(transaction, failure);
                if (replacement != null)
                {
                    throw replacement;
                }
                throw;
            }
        }

        private static PreparedLifecycleSource Prepare(Document document, ImportLinkRecord link)
        {
            OnBeforeSourceRead(link.SourcePath);
            return new PreparedLifecycleSource
            {
                Link = link,
                Source = new DocxImportService().ReadSnapshot(link.SourcePath),
                Style = RwpStyleRepository.GetOrDefault(document, link)
            };
        }

        private static bool RenderOrInvalidateNoFrames(Document document, PreparedLifecycleSource prepared)
        {
            IList<ManagedFrameRecord> frames = ManagedFrameRepository.GetManagedFramesForLink(document, prepared.Link.SheetId, prepared.Link.LinkGuid);
            if (frames.Count == 0)
            {
                foreach (GeneratedTextNoteRecord note in GeneratedTextNoteMetadata.GetForLink(document, prepared.Link.LinkGuid))
                {
                    if (document.GetElement(note.NoteId) != null)
                    {
                        document.Delete(note.NoteId);
                    }
                }
                ManagedFrameRepository.SaveLinkIndexIfChanged(document, prepared.Link, frames, prepared.Style == null ? ElementId.InvalidElementId : prepared.Style.TextTypeId);
                LinkRenderStateRepository.MarkNoFrames(document, prepared.Link.LinkGuid);
                return false;
            }

            NativeLayoutRenderer renderer = new NativeLayoutRenderer();
            renderer.Validate(document, prepared.Link, frames, prepared.Source.ReadResult, prepared.Style);
            LinkRenderCore.RenderAndRecordInOpenTransaction(
                document, prepared.Link, frames, prepared.Source, prepared.Style, renderer, null);
            return true;
        }

        private static void CompactFlowOrders(Document document, ImportLinkRecord link)
        {
            IList<ManagedFrameRecord> frames = ManagedFrameRepository.GetManagedFramesForLink(document, link.SheetId, link.LinkGuid)
                .OrderBy(item => item.FlowOrder).ThenBy(item => item.FrameGuid).ToList();
            for (int index = 0; index < frames.Count; index++)
            {
                frames[index].FlowOrder = index;
                ManagedFrameRepository.RegisterManagedFrame(document, frames[index]);
            }
        }

        private static void ValidateAssignedPrimary(Document document, FamilyInstance frame, ManagedFrameRecord record, Guid linkGuid)
        {
            if (frame == null)
            {
                throw new InvalidOperationException("A managed frame no longer exists.");
            }

            if (record.PrimaryAmbiguous || (record.StoredTextNoteId != null && record.StoredTextNoteId != record.TextNoteId))
                throw new LinkFramesUnresolvedException("The stored primary does not identify the unique first note.");
            ElementId framePrimary;
            bool frameHasPrimary = FrameMetadata.TryGetAssociatedTextNoteId(frame, out framePrimary);
            bool recordHasPrimary = record.TextNoteId != ElementId.InvalidElementId;
            if (!frameHasPrimary && !recordHasPrimary)
            {
                return;
            }
            if (!frameHasPrimary || !recordHasPrimary || framePrimary != record.TextNoteId)
            {
                throw new InvalidOperationException("Lifecycle mutation blocked: the two stored primary-note references contradict each other.");
            }

            TextNote note = document.GetElement(record.TextNoteId) as TextNote;
            GeneratedTextNoteRecord ownership;
            if (note == null || !GeneratedTextNoteMetadata.TryGet(note, out ownership) || ownership.LinkGuid != linkGuid || ownership.FrameGuid != record.FrameGuid)
            {
                throw new InvalidOperationException("Lifecycle mutation blocked: a stored primary-note reference does not identify an ownership-validated note for this link and frame. The referenced element was preserved.");
            }
        }

        private static ManagedFrameAssetRecord FindAsset(Document document, Guid frameGuid)
        {
            IList<ManagedFrameAssetRecord> matches = ManagedFrameRepository.GetManagedFrames(document)
                .Select(record =>
                {
                    FamilyInstance frame = document.GetElement(record.FrameId) as FamilyInstance;
                    Guid linkGuid;
                    if (FrameLinkMetadata.TryGetLinkGuid(frame, out linkGuid))
                    {
                        return new ManagedFrameAssetRecord { Frame = record, Kind = ManagedFrameAssignmentKind.Assigned, LinkGuid = linkGuid };
                    }
                    bool legacy = record.TextNoteId != ElementId.InvalidElementId && document.GetElement(record.TextNoteId) != null;
                    return new ManagedFrameAssetRecord { Frame = record, Kind = legacy ? ManagedFrameAssignmentKind.LegacyProbePresent : ManagedFrameAssignmentKind.UnassignedShell, LinkGuid = Guid.Empty };
                })
                .Where(item => item.Frame.FrameGuid == frameGuid).ToList();
            if (matches.Count != 1)
            {
                throw new InvalidOperationException(matches.Count == 0 ? "The selected managed frame asset no longer exists." : "More than one managed frame asset has the selected frame identity.");
            }
            return matches[0];
        }

        private static ImportLinkRecord FindLink(Document document, Guid linkGuid)
        {
            IList<ImportLinkRecord> matches = ManagedFrameRepository.GetImportLinks(document).Where(item => item.LinkGuid == linkGuid).ToList();
            if (matches.Count == 0) throw new InvalidOperationException("The selected RWP DOCX link no longer exists.");
            if (matches.Count > 1) throw new LinkFramesUnresolvedException(ImportLinkRecord.DuplicateLink);
            ImportLinkRecord link = matches[0];
            link.RequireResolved();
            return link;
        }

        // Ends a lifecycle transaction after an ordinary failure and says what
        // the caller must throw.  Null means the original stands: the discard is
        // confirmed (the dialog may then say nothing was committed), or the
        // original already says the commit was not confirmed.  Otherwise the
        // rollback is unconfirmed, the changes may still be in the model, and
        // the original (which would read as "nothing was committed") is
        // replaced by an exception that says so and keeps the original inside.
        // The caller rethrows with a bare throw so the original keeps its stack.
        private static Exception RollBackAfterFailure(Transaction transaction, Exception failure)
        {
            if (TransactionCommit.RollBackIfStillStarted(transaction))
            {
                return null;
            }

            TransactionNotCommittedException typed = failure as TransactionNotCommittedException;
            if (typed != null && !typed.ChangesDiscarded)
            {
                return null;
            }

            return TransactionCommit.NotConfirmedAfterFailure(failure);
        }

        private static void RequireMutationAllowed(Document document)
        {
            if (document == null)
            {
                throw new ArgumentNullException("document");
            }
            string reason;
            if (WorksharingSafetyGate.IsMutationBlocked(document, Mutation.Lifecycle, out reason))
            {
                throw new InvalidOperationException(reason);
            }
        }

        private sealed class PreparedLifecycleSource
        {
            public ImportLinkRecord Link { get; set; }
            public DocxSourceSnapshot Source { get; set; }
            public RwpStylePreset Style { get; set; }
        }
    }
}
