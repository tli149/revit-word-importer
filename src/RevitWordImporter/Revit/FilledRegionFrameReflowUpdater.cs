using System;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace RevitWordImporter.Revit
{
    /// <summary>
    /// Phase 0b proof that a native FilledRegion geometry edit can update an
    /// associated TextNote.  Its trigger filters FilledRegion only, so moving
    /// or resizing the note cannot recursively invoke this updater.
    /// </summary>
    internal sealed class FilledRegionFrameReflowUpdater : IUpdater
    {
        private static readonly Guid UpdaterGuid = new Guid("043571D5-7240-4781-B1CF-F9F1E11773BE");
        private readonly UpdaterId _updaterId;

        public FilledRegionFrameReflowUpdater(AddInId addInId)
        {
            _updaterId = new UpdaterId(addInId, UpdaterGuid);
        }

        public void Execute(UpdaterData data)
        {
            Document document = data.GetDocument();
            if (WorksharingSafetyGate.IsMutationBlocked(document))
            {
                return;
            }

            foreach (ElementId changedId in data.GetModifiedElementIds())
            {
                FilledRegion frame = document.GetElement(changedId) as FilledRegion;
                if (frame != null)
                {
                    ReflowAssociatedTextNote(document, frame);
                }
            }
        }

        public string GetAdditionalInformation()
        {
            return "Reflows a linked TextNote after an RWP Phase 0b FilledRegion geometry edit.";
        }

        public ChangePriority GetChangePriority()
        {
            return ChangePriority.Annotations;
        }

        public UpdaterId GetUpdaterId()
        {
            return _updaterId;
        }

        public string GetUpdaterName()
        {
            return "RWP Phase 0b Filled Region Reflow Updater";
        }

        public static void ReflowAssociatedTextNote(Document document, FilledRegion frame)
        {
            if (WorksharingSafetyGate.IsMutationBlocked(document))
            {
                return;
            }

            ElementId textNoteId;
            FilledRegionFrameBounds bounds;
            if (!FilledRegionFrameMetadata.TryGetAssociatedTextNoteId(frame, out textNoteId) ||
                !FilledRegionFrameGeometry.TryReadBounds(frame, out bounds))
            {
                return;
            }

            TextNote note = document.GetElement(textNoteId) as TextNote;
            if (note == null)
            {
                return;
            }

            double requestedWidth = bounds.Width - (FrameContract.FramePaddingFeet * 2.0);
            double minimum = TextNote.GetMinimumAllowedWidth(document, note.GetTypeId());
            double maximum = TextNote.GetMaximumAllowedWidth(document, note.GetTypeId());
            note.Width = Math.Max(minimum, Math.Min(maximum, requestedWidth));
            note.Coord = new XYZ(
                bounds.Left + FrameContract.FramePaddingFeet,
                bounds.Top - FrameContract.FramePaddingFeet,
                bounds.Elevation);
            note.Text = String.Format(
                "Phase 0b Filled Region paragraph. Width: {0:F3} ft; height: {1:F3} ft. " +
                "Resize a native boundary edge and this text must update automatically.",
                bounds.Width,
                bounds.Height);
        }
    }
}
