using System;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace RevitWordImporter.Revit
{
    [Transaction(TransactionMode.Manual)]
    public sealed class PlaceFilledRegionFrameProbeCommand : IExternalCommand
    {
        private const double InitialWidthFeet = 1.2;
        private const double InitialHeightFeet = 0.65;

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uiDocument = commandData.Application.ActiveUIDocument;
            Document document = uiDocument.Document;
            if (!WorksharingSafetyGate.TryAllowMutation(document, "Place legacy Filled Region probe", ref message))
            {
                return Result.Cancelled;
            }

            ViewSheet sheet = document.ActiveView as ViewSheet;
            if (sheet == null)
            {
                message = "Open a drawing sheet before creating the Phase 0b Filled Region probe.";
                return Result.Failed;
            }

            XYZ point;
            try
            {
                point = uiDocument.Selection.PickPoint("Pick the top-left corner of the Phase 0b Filled Region frame.");
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                return Result.Cancelled;
            }

            try
            {
                using (Transaction transaction = new Transaction(document, "RWP Phase 0b: Place Filled Region frame"))
                {
                    transaction.Start();

                    ElementId filledRegionTypeId = document.GetDefaultElementTypeId(ElementTypeGroup.FilledRegionType);
                    if (filledRegionTypeId == ElementId.InvalidElementId)
                    {
                        message = "This project has no default Filled Region type.";
                        transaction.RollBack();
                        return Result.Failed;
                    }

                    FilledRegion frame = FilledRegion.Create(
                        document,
                        filledRegionTypeId,
                        sheet.Id,
                        FilledRegionFrameGeometry.CreateRectangle(point, InitialWidthFeet, InitialHeightFeet));

                    FilledRegionFrameBounds bounds;
                    if (!FilledRegionFrameGeometry.TryReadBounds(frame, out bounds))
                    {
                        message = "Revit created the Filled Region but its boundary could not be read back.";
                        transaction.RollBack();
                        return Result.Failed;
                    }

                    ElementId textTypeId = document.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType);
                    double requestedWidth = bounds.Width - (FrameContract.FramePaddingFeet * 2.0);
                    double noteWidth = Math.Max(
                        TextNote.GetMinimumAllowedWidth(document, textTypeId),
                        Math.Min(TextNote.GetMaximumAllowedWidth(document, textTypeId), requestedWidth));
                    TextNote note;
                    using (TextNoteOptions options = new TextNoteOptions(textTypeId))
                    {
                        options.HorizontalAlignment = HorizontalTextAlignment.Left;
                        options.VerticalAlignment = VerticalTextAlignment.Top;
                        note = TextNote.Create(
                            document,
                            sheet.Id,
                            new XYZ(
                                bounds.Left + FrameContract.FramePaddingFeet,
                                bounds.Top - FrameContract.FramePaddingFeet,
                                bounds.Elevation),
                            noteWidth,
                            "Phase 0b Filled Region paragraph. Create the frame, then resize a native boundary edge to prove automatic reflow.",
                            options);
                    }

                    FilledRegionFrameMetadata.Attach(frame, note.Id);
                    document.Regenerate();
                    FilledRegionFrameReflowUpdater.ReflowAssociatedTextNote(document, frame);
                    transaction.Commit();
                }
            }
            catch (Exception exception)
            {
                FrameFamilyFactory.WritePlacementDiagnostic(
                    "Phase 0b Filled Region creation failed." + Environment.NewLine + Environment.NewLine + exception);
                message = "Filled Region creation on the active ViewSheet failed. " + exception.Message;
                return Result.Failed;
            }

            FrameFamilyFactory.WritePlacementDiagnostic(
                "Phase 0b Filled Region and linked TextNote created on ViewSheet '" + sheet.Name + "'.");
            TaskDialog.Show(
                "RWP Phase 0b",
                "Filled Region frame created. Select its boundary and attempt a direct mouse drag in the canvas. " +
                "After accepting the edit, the linked text must show new Width and height values without running another command.");
            return Result.Succeeded;
        }
    }
}
