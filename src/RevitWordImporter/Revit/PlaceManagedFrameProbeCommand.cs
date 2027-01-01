using System;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace RevitWordImporter.Revit
{
    [Transaction(TransactionMode.Manual)]
    public sealed class PlaceManagedFrameProbeCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uiDocument = commandData.Application.ActiveUIDocument;
            Document document = uiDocument.Document;
            if (!WorksharingSafetyGate.TryAllowMutation(document, "Place legacy managed-frame probe", ref message))
            {
                return Result.Cancelled;
            }

            ViewSheet sheet = document.ActiveView as ViewSheet;
            if (sheet == null)
            {
                message = "Open a drawing sheet before placing the Phase 0 managed frame.";
                return Result.Failed;
            }

            string familyError;
            FamilySymbol symbol = FrameFamilyFactory.EnsureLoaded(document, out familyError);
            if (symbol == null)
            {
                message = familyError;
                return Result.Failed;
            }

            FrameFamilyFactory.WritePlacementDiagnostic(
                "Frame symbol resolved. Family='" + symbol.Family.Name + "', Symbol='" + symbol.Name + "'.");

            XYZ point;
            try
            {
                point = uiDocument.Selection.PickPoint("Pick the fixed top-left corner of the RWP frame.");
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                return Result.Cancelled;
            }

            double noteHeight;
            try
            {
                using (Transaction transaction = new Transaction(document, "RWP Phase 0: Place managed frame"))
                {
                    transaction.Start();
                    if (!symbol.IsActive)
                    {
                        symbol.Activate();
                        document.Regenerate();
                    }

                    FamilyInstance frame = document.Create.NewFamilyInstance(point, symbol, sheet);
                    frame.LookupParameter(FrameContract.WidthParameter).Set(1.0); // 12 in in Revit internal feet.
                    frame.LookupParameter(FrameContract.HeightParameter).Set(0.5); // 6 in in Revit internal feet.

                    ElementId textTypeId = document.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType);
                    double noteWidth = Math.Max(TextNote.GetMinimumAllowedWidth(document, textTypeId), 0.8);
                    TextNote note;
                    using (TextNoteOptions options = new TextNoteOptions(textTypeId))
                    {
                        options.HorizontalAlignment = HorizontalTextAlignment.Left;
                        options.VerticalAlignment = VerticalTextAlignment.Top;
                        note = TextNote.Create(
                            document,
                            sheet.Id,
                            point,
                            noteWidth,
                            "Phase 0 managed paragraph. Drag the RWP frame shape handle and confirm this note rewraps automatically.",
                            options);
                    }

                    document.Regenerate();
                    noteHeight = note.Height;
                    FrameMetadata.Attach(frame, note.Id);
                    transaction.Commit();
                }
            }
            catch (Exception exception)
            {
                FrameFamilyFactory.WritePlacementDiagnostic("Frame placement failed." + Environment.NewLine + Environment.NewLine + exception);
                message = "Frame placement failed after the family was generated. " + exception.Message;
                return Result.Failed;
            }

            FrameFamilyFactory.WritePlacementDiagnostic("Frame placement and linked TextNote creation succeeded.");

            TaskDialog.Show(
                "RWP Phase 0",
                String.Format("Managed frame created. Initial TextNote height: {0:F4} ft. Select the frame and drag both shape handles; the note width must reflow without another command.", noteHeight));
            return Result.Succeeded;
        }
    }
}
