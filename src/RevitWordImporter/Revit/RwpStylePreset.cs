using System;
using Autodesk.Revit.DB;

namespace RevitWordImporter.Revit
{
    /// <summary>
    /// A paper-space Revit-side presentation preset. Word appearance is never
    /// imported; this record controls the native TextNote rendering of one
    /// persisted DOCX link.
    /// </summary>
    internal sealed class RwpStylePreset
    {
        public Guid LinkGuid { get; set; }
        public string PresetName { get; set; }
        public ElementId TextTypeId { get; set; }
        public double IndentStepFeet { get; set; }
        public double LabelGapFeet { get; set; }
        public double FramePaddingFeet { get; set; }
        public double ParagraphSpacingFeet { get; set; }
        public double OverflowSafetyFeet { get; set; }

        public static RwpStylePreset CreateDefault(Document document, Guid linkGuid)
        {
            if (document == null)
            {
                throw new ArgumentNullException("document");
            }

            ElementId textTypeId = document.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType);
            if (textTypeId == ElementId.InvalidElementId)
            {
                throw new InvalidOperationException("This project has no default Text Note type.");
            }

            return new RwpStylePreset
            {
                LinkGuid = linkGuid,
                PresetName = "RWP Default",
                TextTypeId = textTypeId,
                IndentStepFeet = 1.0 / 48.0,       // 0.25 in
                LabelGapFeet = 0.02,               // 0.24 in
                FramePaddingFeet = 1.0 / 96.0,     // 0.125 in
                ParagraphSpacingFeet = 1.0 / 96.0, // 0.125 in
                OverflowSafetyFeet = 1.0 / 192.0   // 0.0625 in
            };
        }

        public void Validate(Document document, Guid expectedLinkGuid)
        {
            if (document == null || expectedLinkGuid == Guid.Empty || LinkGuid != expectedLinkGuid)
            {
                throw new ArgumentException("The RWP style preset does not belong to the linked source.");
            }

            if (!(document.GetElement(TextTypeId) is TextNoteType))
            {
                throw new InvalidOperationException("The RWP style refers to a missing Text Note type.");
            }

            if (IndentStepFeet < 0.0 || LabelGapFeet < 0.0 || FramePaddingFeet < 0.0 ||
                ParagraphSpacingFeet < 0.0 || OverflowSafetyFeet < 0.0)
            {
                throw new InvalidOperationException("RWP style paper-space values cannot be negative.");
            }
        }
    }
}
