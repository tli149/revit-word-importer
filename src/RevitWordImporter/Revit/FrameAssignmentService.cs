using System;
using System.Linq;
using Autodesk.Revit.DB;
using RevitWordImporter.Core;

namespace RevitWordImporter.Revit
{
    internal static class FrameAssignmentService
    {
        public static void Assign(Document document, ImportLinkRecord link, ManagedFrameRecord record, bool cleanupLegacyProbe)
        {
            if (document == null || link == null || record == null || link.LinkGuid == Guid.Empty)
            {
                throw new ArgumentException("A document, link, and managed frame are required.");
            }

            link.RequireResolved();
            FamilyInstance frame = document.GetElement(record.FrameId) as FamilyInstance;
            Viewport viewport = document.GetElement(record.ViewportId) as Viewport;
            if (frame == null || viewport == null || viewport.SheetId != link.SheetId)
            {
                throw new InvalidOperationException("The target link and frame viewport must belong to the same sheet.");
            }

            Guid existing;
            if (FrameLinkMetadata.TryGetLinkGuid(frame, out existing) && existing != link.LinkGuid)
            {
                throw new InvalidOperationException("This frame is already assigned to a different RWP DOCX link.");
            }

            var frames = ManagedFrameRepository.GetManagedFramesForLink(document, link.SheetId, link.LinkGuid)
                .Where(item => item.FrameId != record.FrameId).ToList();
            ElementId typeId = link.EffectiveTextTypeId;
            if (ManagedFrameRepository.UsesLinkIndex(document, link) && (typeId == null || typeId == ElementId.InvalidElementId))
                typeId = RwpStyleRepository.GetOrDefault(document, link).TextTypeId;

            if (cleanupLegacyProbe)
            {
                CleanupLegacyProbe(document, frame, record);
            }

            record.FlowOrder = LinkModelPolicies.NextLinkLocalFlowOrder(frames.Select(item => item.FlowOrder));
            record.TextNoteId = ElementId.InvalidElementId;
            FrameMetadata.Attach(frame, ElementId.InvalidElementId);
            FrameLinkMetadata.Attach(frame, link.LinkGuid);
            ManagedFrameRepository.RegisterManagedFrame(document, record);
            if (ManagedFrameRepository.UsesLinkIndex(document, link))
            {
                frames.Add(record);
                ManagedFrameRepository.SaveLinkIndexIfChanged(document, link, frames, typeId);
            }
        }

        private const string LegacyProbePrefix = "Phase 0 managed paragraph. Frame width:";

        public static bool IsOwnershipValidatedLegacyProbe(Document document, FamilyInstance frame, ManagedFrameRecord record)
        {
            if (document == null || frame == null || record == null || record.TextNoteId == ElementId.InvalidElementId)
            {
                return false;
            }

            ElementId framePrimary;
            if (!FrameMetadata.TryGetAssociatedTextNoteId(frame, out framePrimary) || framePrimary != record.TextNoteId)
            {
                return false;
            }

            TextNote note = document.GetElement(record.TextNoteId) as TextNote;
            GeneratedTextNoteRecord generated;
            return note != null &&
                !GeneratedTextNoteMetadata.TryGet(note, out generated) &&
                (note.Text ?? String.Empty).StartsWith(LegacyProbePrefix, StringComparison.Ordinal);
        }

        public static void CleanupLegacyProbe(Document document, FamilyInstance frame, ManagedFrameRecord record)
        {
            if (record.TextNoteId == ElementId.InvalidElementId)
            {
                FrameMetadata.Attach(frame, ElementId.InvalidElementId);
                return;
            }

            Element noteElement = document.GetElement(record.TextNoteId);
            if (noteElement != null && !IsOwnershipValidatedLegacyProbe(document, frame, record))
            {
                throw new InvalidOperationException("Legacy cleanup blocked: the stored primary-note references do not identify an ownership-validated RWP Phase 0 probe. The referenced TextNote was preserved.");
            }

            if (noteElement != null)
            {
                document.Delete(noteElement.Id);
            }

            record.TextNoteId = ElementId.InvalidElementId;
            FrameMetadata.Attach(frame, ElementId.InvalidElementId);
        }
    }
}
