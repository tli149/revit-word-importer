using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Autodesk.Revit.DB;
using RevitWordImporter.Core;

namespace RevitWordImporter.Revit
{
    internal static class LayoutInputFingerprintService
    {
        public static string Compute(Document document, ImportLinkRecord link, IEnumerable<ManagedFrameRecord> frames, RwpStylePreset style)
        {
            if (document == null || link == null)
            {
                throw new ArgumentException("A document and import link are required for a layout-input fingerprint.");
            }

            IList<GeneratedTextNoteRecord> owned = GeneratedTextNoteMetadata.GetForLink(document, link.LinkGuid);
            return Compute(document, link, frames, style, owned);
        }

        internal static string Compute(
            Document document,
            ImportLinkRecord link,
            IEnumerable<ManagedFrameRecord> frames,
            RwpStylePreset style,
            IList<GeneratedTextNoteRecord> owned)
        {
            bool indexed = ManagedFrameRepository.UsesLinkIndex(document, link);
            StringBuilder canonical = new StringBuilder();
            canonical.Append("layout-input-v2|").Append(link.LinkGuid.ToString("D"));
            foreach (ManagedFrameRecord record in frames.OrderBy(item => item.FlowOrder).ThenBy(item => item.FrameGuid))
            {
                FamilyInstance frame = document.GetElement(record.FrameId) as FamilyInstance;
                View draftingView = document.GetElement(record.DraftingViewId) as View;
                Viewport viewport = document.GetElement(record.ViewportId) as Viewport;
                Transform frameTransform = frame == null ? null : frame.GetTransform();
                Parameter width = frame == null ? null : frame.LookupParameter(FrameContract.WidthParameter);
                Parameter height = frame == null ? null : frame.LookupParameter(FrameContract.HeightParameter);
                LocationPoint location = frame == null ? null : frame.Location as LocationPoint;
                // The frame fields now describe the family lines. Seed-oriented frames still
                // use the lower left and the size parameters. Keep both versions so the
                // measurement change invalidates only links whose recorded inputs differ.
                BoundingBoxXYZ frameBounds;
                NativeLayoutRenderer.TryGetFrameBounds(frame, draftingView, out frameBounds);
                Outline viewportBounds = viewport == null ? null : viewport.GetBoxOutline();

                canonical.Append('|').Append(record.FrameGuid.ToString("D"));
                canonical.Append(":flow=").Append(record.FlowOrder.ToString(CultureInfo.InvariantCulture));
                canonical.Append(":requiredScale=").Append(record.RequiredViewScale.ToString(CultureInfo.InvariantCulture));
                if (indexed)
                {
                    ViewSheet sheet = viewport == null ? null : document.GetElement(viewport.SheetId) as ViewSheet;
                    canonical.Append(":frameUid=").Append(frame == null ? "missing" : frame.UniqueId);
                    canonical.Append(":viewUid=").Append(draftingView == null ? "missing" : draftingView.UniqueId);
                    canonical.Append(":viewportUid=").Append(viewport == null ? "missing" : viewport.UniqueId);
                    canonical.Append(":sheetUid=").Append(sheet == null ? "missing" : sheet.UniqueId);
                }
                else
                {
                    canonical.Append(":frameId=").Append(Id(record.FrameId));
                    canonical.Append(":viewId=").Append(Id(record.DraftingViewId));
                    canonical.Append(":viewportId=").Append(Id(record.ViewportId));
                }
                canonical.Append(":width=").Append(DoubleParameter(width));
                canonical.Append(":height=").Append(DoubleParameter(height));
                canonical.Append(":location=").Append(Point(location == null ? null : location.Point));
                canonical.Append(":frameMin=").Append(Point(frameBounds == null ? null : frameBounds.Min));
                canonical.Append(":frameMax=").Append(Point(frameBounds == null ? null : frameBounds.Max));
                canonical.Append(":basisX=").Append(Point(frameTransform == null ? null : frameTransform.BasisX));
                canonical.Append(":basisY=").Append(Point(frameTransform == null ? null : frameTransform.BasisY));
                canonical.Append(":mirrored=").Append(frame == null ? "missing" : frame.Mirrored ? "true" : "false");
                canonical.Append(":actualScale=").Append(draftingView == null ? "missing" : draftingView.Scale.ToString(CultureInfo.InvariantCulture));
                if (!indexed) canonical.Append(":viewportSheet=").Append(viewport == null ? "missing" : Id(viewport.SheetId));
                canonical.Append(":viewportCenter=").Append(Point(viewport == null ? null : viewport.GetBoxCenter()));
                canonical.Append(":viewportMin=").Append(Point(viewportBounds == null ? null : viewportBounds.MinimumPoint));
                canonical.Append(":viewportMax=").Append(Point(viewportBounds == null ? null : viewportBounds.MaximumPoint));
            }

            TextNoteType textType = style == null ? null : document.GetElement(style.TextTypeId) as TextNoteType;
            canonical.Append("|style:").Append(style == null ? "default" : indexed ? (textType == null ? "missing" : textType.UniqueId) : Id(style.TextTypeId));
            if (style != null)
            {
                canonical.Append(':').Append(style.IndentStepFeet.ToString("R", CultureInfo.InvariantCulture));
                canonical.Append(':').Append(style.LabelGapFeet.ToString("R", CultureInfo.InvariantCulture));
                canonical.Append(':').Append(style.FramePaddingFeet.ToString("R", CultureInfo.InvariantCulture));
                canonical.Append(':').Append(style.ParagraphSpacingFeet.ToString("R", CultureInfo.InvariantCulture));
                canonical.Append(':').Append(style.OverflowSafetyFeet.ToString("R", CultureInfo.InvariantCulture));
                if (!indexed) canonical.Append("|textType:").Append(textType == null ? "missing" : textType.Name);
                if (textType != null)
                {
                    IEnumerable<Parameter> parameters = indexed
                        ? new BuiltInParameter[] { BuiltInParameter.TEXT_FONT, BuiltInParameter.TEXT_SIZE, BuiltInParameter.TEXT_WIDTH_SCALE, BuiltInParameter.TEXT_STYLE_BOLD, BuiltInParameter.TEXT_STYLE_ITALIC, BuiltInParameter.TEXT_STYLE_UNDERLINE, BuiltInParameter.TEXT_TAB_SIZE, BuiltInParameter.TEXT_DIST_TO_LINE, BuiltInParameter.TEXT_BOX_VISIBILITY }.Select(textType.get_Parameter)
                        : textType.Parameters.Cast<Parameter>().OrderBy(item => item.Id.Value);
                    foreach (Parameter parameter in parameters)
                    {
                        if (!indexed) canonical.Append('|').Append(parameter.Id.Value.ToString(CultureInfo.InvariantCulture)).Append('=');
                        else canonical.Append("|type=");
                        canonical.Append(indexed && parameter != null && parameter.StorageType == StorageType.ElementId ? "unset" : ParameterValue(parameter));
                    }
                }
            }

            if (indexed)
            {
                var marks = new SortedDictionary<string, string>(StringComparer.Ordinal);
                foreach (GeneratedTextNoteRecord record in owned)
                {
                    int count;
                    if (!GeneratedTextNoteMetadata.TryGetOverflowCount(record, out count)) continue;
                    TextNote note = document.GetElement(record.NoteId) as TextNote;
                    if (note == null) throw new InvalidOperationException("An owned text mark could not be read.");
                    Element owner = document.GetElement(note.OwnerViewId);
                    marks.Add(note.UniqueId, (owner == null ? "missing" : owner.UniqueId) + ":" + count.ToString(CultureInfo.InvariantCulture));
                }
                foreach (var mark in marks) canonical.Append("|mark=").Append(mark.Key).Append(':').Append(mark.Value);
            }
            else AppendOverflowMarks(canonical, document, owned);

            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(canonical.ToString()));
                return String.Concat(hash.Select(item => item.ToString("x2", CultureInfo.InvariantCulture)));
            }
        }

        private static void AppendOverflowMarks(
            StringBuilder canonical,
            Document document,
            IList<GeneratedTextNoteRecord> owned)
        {
            // The order is by element id because the collector does not promise one.
            foreach (GeneratedTextNoteRecord record in owned.OrderBy(item => item.NoteId.Value))
            {
                int count;
                if (!GeneratedTextNoteMetadata.TryGetOverflowCount(record, out count))
                {
                    continue;
                }

                TextNote note = document.GetElement(record.NoteId) as TextNote;
                if (note == null)
                {
                    throw new InvalidOperationException("An owned text mark could not be read.");
                }

                canonical.Append("|mark=")
                    .Append(Id(record.NoteId))
                    .Append(':')
                    .Append(Id(note.OwnerViewId))
                    .Append(':')
                    .Append(count.ToString(CultureInfo.InvariantCulture));
            }
        }

        private static string ParameterValue(Parameter parameter)
        {
            if (parameter == null || !parameter.HasValue)
            {
                return "unset";
            }

            switch (parameter.StorageType)
            {
                case StorageType.Double:
                    return parameter.AsDouble().ToString("R", CultureInfo.InvariantCulture);
                case StorageType.Integer:
                    return parameter.AsInteger().ToString(CultureInfo.InvariantCulture);
                case StorageType.ElementId:
                    return Id(parameter.AsElementId());
                case StorageType.String:
                    return Escape(parameter.AsString());
                default:
                    return "none";
            }
        }

        private static string DoubleParameter(Parameter parameter)
        {
            return parameter == null || !parameter.HasValue
                ? "missing"
                : parameter.AsDouble().ToString("R", CultureInfo.InvariantCulture);
        }

        private static string Id(ElementId id)
        {
            return id == null ? "null" : id.Value.ToString(CultureInfo.InvariantCulture);
        }

        private static string Point(XYZ point)
        {
            return point == null
                ? "missing"
                : point.X.ToString("R", CultureInfo.InvariantCulture) + "," +
                  point.Y.ToString("R", CultureInfo.InvariantCulture) + "," +
                  point.Z.ToString("R", CultureInfo.InvariantCulture);
        }

        private static string Escape(string value)
        {
            return (value ?? String.Empty).Replace("\\", "\\\\").Replace("|", "\\|").Replace("=", "\\=");
        }
    }
}
