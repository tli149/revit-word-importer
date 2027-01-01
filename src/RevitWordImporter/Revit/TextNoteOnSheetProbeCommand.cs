using System;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace RevitWordImporter.Revit
{
    [Transaction(TransactionMode.Manual)]
    public sealed class TextNoteOnSheetProbeCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uiDocument = commandData.Application.ActiveUIDocument;
            Document document = uiDocument.Document;
            if (!WorksharingSafetyGate.TryAllowMutation(document, "Place legacy TextNote probe", ref message))
            {
                return Result.Cancelled;
            }

            ViewSheet sheet = document.ActiveView as ViewSheet;
            if (sheet == null)
            {
                message = "Open a drawing sheet before creating the TextNote probe.";
                return Result.Failed;
            }

            XYZ point;
            try
            {
                point = uiDocument.Selection.PickPoint("Pick a point for the TextNote probe.");
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                return Result.Cancelled;
            }

            double height;
            using (Transaction transaction = new Transaction(document, "RWP Phase 0: TextNote on sheet"))
            {
                transaction.Start();
                ElementId textTypeId = document.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType);
                double width = Math.Max(TextNote.GetMinimumAllowedWidth(document, textTypeId), 0.8);
                TextNote note;
                using (TextNoteOptions options = new TextNoteOptions(textTypeId))
                {
                    options.HorizontalAlignment = HorizontalTextAlignment.Left;
                    options.VerticalAlignment = VerticalTextAlignment.Top;
                    note = TextNote.Create(
                        document,
                        sheet.Id,
                        point,
                        width,
                        "Phase 0 TextNote: this confirms a wrapped TextNote can be created and measured directly on a ViewSheet.",
                        options);
                }

                document.Regenerate();
                height = note.Height;
                transaction.Commit();
            }

            TaskDialog.Show("RWP Phase 0", String.Format("TextNote created on sheet. Measured height: {0:F4} ft.", height));
            return Result.Succeeded;
        }
    }
}
