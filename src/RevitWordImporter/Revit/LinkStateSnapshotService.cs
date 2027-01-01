using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Autodesk.Revit.DB;

namespace RevitWordImporter.Revit
{
    internal sealed class LinkStateSnapshot
    {
        public Guid LinkGuid { get; set; }
        public string CanonicalText { get; set; }
        public string Sha256 { get; set; }
    }

    /// <summary>
    /// Deterministic, link-owned state projection used to prove that an
    /// operation on link A did not mutate link B.
    /// </summary>
    internal static class LinkStateSnapshotService
    {
        public static LinkStateSnapshot Capture(Document document, ImportLinkRecord link)
        {
            return CaptureInternal(document, link, false);
        }

        public static LinkStateSnapshot CaptureRefreshInvariant(Document document, ImportLinkRecord link)
        {
            return CaptureInternal(document, link, document != null && !document.IsWorkshared);
        }

        private static LinkStateSnapshot CaptureInternal(Document document, ImportLinkRecord link, bool omitRefreshAudit)
        {
            if (document == null || link == null || link.LinkGuid == Guid.Empty)
            {
                throw new ArgumentException("A document and import link are required for a canonical snapshot.");
            }

            StringBuilder text = new StringBuilder();
            Add(text, "contract", "rwp-v11-link-state-1");
            Add(text, "link.guid", link.LinkGuid.ToString("D"));
            Add(text, "link.sourcePath", link.SourcePath);
            Add(text, "link.sourceHash", link.SourceHash);
            Add(text, "link.sheetId", Id(link.SheetId));
            Add(text, "link.parserVersion", link.ParserVersion);
            Add(text, "link.lastRefreshUtcTicks", link.LastRefreshUtcTicks.ToString(CultureInfo.InvariantCulture));
            link.RequireResolved();
            if (link.HasLinkIndex)
            {
                // Preserve stored order and stale entries, even when the resolved frames match.
                const string indexKey = "link.index";
                Add(text, indexKey, link.SheetUniqueId);
                Add(text, indexKey, link.TextTypeUniqueId);
                foreach (string uid in link.FrameUniqueIds) Add(text, indexKey, uid);
            }

            LinkRenderStateRecord state = LinkRenderStateRepository.Get(document, link.LinkGuid);
            if (state == null)
            {
                Add(text, "renderState", "missing");
            }
            else
            {
                Add(text, "renderState.version", state.StateVersion.ToString(CultureInfo.InvariantCulture));
                Add(text, "renderState.baseline", state.RenderBaselineKind.ToString());
                Add(text, "renderState.sourceSha256", state.LastRenderedSourceSha256);
                Add(text, "renderState.parserVersion", state.LastRenderedParserVersion);
                Add(text, "renderState.layoutContractVersion", state.LastRenderedLayoutContractVersion);
                Add(text, "renderState.layoutInputSha256", state.LastRenderedLayoutInputSha256);
                Add(text, "renderState.lastSuccessfulRenderUtcTicks", state.LastSuccessfulRenderUtcTicks.ToString(CultureInfo.InvariantCulture));
                if (!omitRefreshAudit)
                {
                    Add(text, "renderState.lastRefreshCheckUtcTicks", state.LastRefreshCheckUtcTicks.ToString(CultureInfo.InvariantCulture));
                    Add(text, "renderState.lastRefreshResultCode", state.LastRefreshResultCode);
                }
            }

            RwpStylePreset style = RwpStyleRepository.GetOrDefault(document, link.LinkGuid);
            Add(text, "style.name", style.PresetName);
            Add(text, "style.textTypeId", Id(style.TextTypeId));
            Add(text, "style.indentStepFeet", Number(style.IndentStepFeet));
            Add(text, "style.labelGapFeet", Number(style.LabelGapFeet));
            Add(text, "style.framePaddingFeet", Number(style.FramePaddingFeet));
            Add(text, "style.paragraphSpacingFeet", Number(style.ParagraphSpacingFeet));
            Add(text, "style.overflowSafetyFeet", Number(style.OverflowSafetyFeet));

            IList<ManagedFrameRecord> frames = ManagedFrameRepository.GetManagedFramesForLink(document, link.SheetId, link.LinkGuid);
            Add(text, "frames.count", frames.Count.ToString(CultureInfo.InvariantCulture));
            int frameIndex = 0;
            foreach (ManagedFrameRecord record in frames.OrderBy(item => item.FlowOrder).ThenBy(item => item.FrameGuid))
            {
                string prefix = "frames[" + frameIndex.ToString(CultureInfo.InvariantCulture) + "].";
                FamilyInstance frame = document.GetElement(record.FrameId) as FamilyInstance;
                Viewport viewport = document.GetElement(record.ViewportId) as Viewport;
                LocationPoint location = frame == null ? null : frame.Location as LocationPoint;
                Parameter width = frame == null ? null : frame.LookupParameter(FrameContract.WidthParameter);
                Parameter height = frame == null ? null : frame.LookupParameter(FrameContract.HeightParameter);
                Guid assigned;
                Add(text, prefix + "guid", record.FrameGuid.ToString("D"));
                Add(text, prefix + "frameId", Id(record.FrameId));
                Add(text, prefix + "textNoteId", Id(record.TextNoteId));
                Add(text, prefix + "draftingViewId", Id(record.DraftingViewId));
                Add(text, prefix + "viewportId", Id(record.ViewportId));
                Add(text, prefix + "flowOrder", record.FlowOrder.ToString(CultureInfo.InvariantCulture));
                Add(text, prefix + "requiredViewScale", record.RequiredViewScale.ToString(CultureInfo.InvariantCulture));
                Add(text, prefix + "assignedLink", frame != null && FrameLinkMetadata.TryGetLinkGuid(frame, out assigned) ? assigned.ToString("D") : "missing");
                Add(text, prefix + "widthFeet", width == null ? "missing" : Number(width.AsDouble()));
                Add(text, prefix + "heightFeet", height == null ? "missing" : Number(height.AsDouble()));
                Add(text, prefix + "location", location == null ? "missing" : Point(location.Point));
                Add(text, prefix + "viewportSheetId", viewport == null ? "missing" : Id(viewport.SheetId));
                Add(text, prefix + "viewportCenter", viewport == null ? "missing" : Point(viewport.GetBoxCenter()));
                frameIndex++;
            }

            IList<GeneratedTextNoteRecord> notes = GeneratedTextNoteMetadata.GetForLink(document, link.LinkGuid)
                .OrderBy(item => item.FrameGuid)
                .ThenBy(item => item.ParagraphIndex)
                .ThenBy(item => item.Role)
                .ThenBy(item => item.NoteId.Value)
                .ToList();
            Add(text, "notes.count", notes.Count.ToString(CultureInfo.InvariantCulture));
            int noteIndex = 0;
            foreach (GeneratedTextNoteRecord record in notes)
            {
                string prefix = "notes[" + noteIndex.ToString(CultureInfo.InvariantCulture) + "].";
                TextNote note = document.GetElement(record.NoteId) as TextNote;
                Add(text, prefix + "id", Id(record.NoteId));
                Add(text, prefix + "frameGuid", record.FrameGuid.ToString("D"));
                Add(text, prefix + "paragraphIndex", record.ParagraphIndex.ToString(CultureInfo.InvariantCulture));
                Add(text, prefix + "role", record.Role.ToString());
                Add(text, prefix + "text", note == null ? "missing" : note.Text);
                Add(text, prefix + "typeId", note == null ? "missing" : Id(note.GetTypeId()));
                Add(text, prefix + "coord", note == null ? "missing" : Point(note.Coord));
                Add(text, prefix + "width", note == null ? "missing" : Number(note.Width));
                Add(text, prefix + "height", note == null ? "missing" : Number(note.Height));
                noteIndex++;
            }

            string canonical = text.ToString();
            return new LinkStateSnapshot
            {
                LinkGuid = link.LinkGuid,
                CanonicalText = canonical,
                Sha256 = Hash(canonical)
            };
        }

        private static void Add(StringBuilder text, string key, string value)
        {
            text.Append(key).Append('=').Append(Escape(value)).Append('\n');
        }

        private static string Escape(string value)
        {
            return (value ?? String.Empty)
                .Replace("\\", "\\\\")
                .Replace("\r", "\\r")
                .Replace("\n", "\\n")
                .Replace("=", "\\=");
        }

        private static string Id(ElementId id)
        {
            return id == null ? "null" : id.Value.ToString(CultureInfo.InvariantCulture);
        }

        private static string Number(double value)
        {
            return value.ToString("R", CultureInfo.InvariantCulture);
        }

        private static string Point(XYZ point)
        {
            return point == null ? "null" : Number(point.X) + "," + Number(point.Y) + "," + Number(point.Z);
        }

        private static string Hash(string canonical)
        {
            using (SHA256 sha = SHA256.Create())
            {
                return String.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(canonical)).Select(item => item.ToString("x2", CultureInfo.InvariantCulture)));
            }
        }
    }
}
