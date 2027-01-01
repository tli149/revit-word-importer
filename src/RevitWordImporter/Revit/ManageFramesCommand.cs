using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace RevitWordImporter.Revit
{
    [Transaction(TransactionMode.Manual)]
    public sealed class ManageFramesCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            Document document = commandData.Application.ActiveUIDocument.Document;
            IList<ManagedFrameRecord> records = ManagedFrameRepository.GetManagedFrames(document);
            IList<ImportLinkRecord> links = ManagedFrameRepository.GetImportLinks(document);
            ISet<Guid> knownLinks = new HashSet<Guid>();
            foreach (ImportLinkRecord importLink in links)
            {
                knownLinks.Add(importLink.LinkGuid);
            }

            StringBuilder report = new StringBuilder();
            report.AppendLine("RWP managed frame report");
            report.AppendLine("Build mode: " + WorksharingBuildInfo.Mode);
            report.AppendLine("Revit user: " + document.Application.Username);
            report.AppendLine("Document: " + document.Title);
            report.AppendLine("Worksharing mutation safety: " + WorksharingSafetyGate.DescribeMutationState(document));
            report.AppendLine("Frames: " + records.Count);

            foreach (ManagedFrameRecord record in records)
            {
                FamilyInstance frame = document.GetElement(record.FrameId) as FamilyInstance;
                TextNote note = document.GetElement(record.TextNoteId) as TextNote;
                View draftingView = document.GetElement(record.DraftingViewId) as View;
                Viewport viewport = document.GetElement(record.ViewportId) as Viewport;
                bool scaleValid = draftingView != null && draftingView.Scale == record.RequiredViewScale;
                Guid linkGuid = Guid.Empty;
                if (frame == null || !FrameLinkMetadata.TryGetLinkGuid(frame, out linkGuid))
                {
                    linkGuid = Guid.Empty;
                }

                bool geometryBaselineReady =
                    frame != null &&
                    linkGuid != Guid.Empty &&
                    FrameSuccessfulGeometryRepository.HasBaseline(frame, linkGuid);
                BoundingBoxXYZ bounds;
                bool foundInView = draftingView is ViewDrafting &&
                    NativeLayoutRenderer.TryGetFrameBounds(frame, draftingView, out bounds);
                string primaryNote = record.TextNoteId == ElementId.InvalidElementId
                    ? "none"
                    : (note == null ? "missing" : "ok");
                report.AppendLine(String.Format(
                    "element-id={0}; {1}: frame={2}; primary-note={3}; generated-notes={4}; link={5}; view={6}; found-in-view={7}; viewport={8}; 1:1={9}; geometry-baseline={10}; checkout={11}",
                    record.FrameId.Value.ToString(CultureInfo.InvariantCulture),
                    record.FrameGuid,
                    frame == null ? "missing" : "ok",
                    primaryNote,
                    GeneratedTextNoteMetadata.CountForFrame(document, record.FrameGuid),
                    DescribeLink(linkGuid, knownLinks),
                    draftingView == null ? "missing" : draftingView.Name,
                    foundInView ? "yes" : "no",
                    viewport == null ? "missing" : "ok",
                    scaleValid ? "ok" : "invalid",
                    geometryBaselineReady ? "ready" : "missing",
                    DescribeCheckout(document, record.FrameId)));
            }

            report.AppendLine("Import links: " + links.Count);
            foreach (ImportLinkRecord link in links)
            {
                ViewSheet sheet = document.GetElement(link.SheetId) as ViewSheet;
                RwpStylePreset style = RwpStyleRepository.Get(document, link.LinkGuid);
                TextNoteType textType = style == null ? null : document.GetElement(style.TextTypeId) as TextNoteType;
                report.AppendLine(String.Format(
                    "{0}: sheet={1}; source={2}; exists={3}; parser={4}; refreshed UTC={5}; style={6}; text-type={7}; indent={8:F3} in",
                    link.LinkGuid,
                    sheet == null ? "missing" : sheet.SheetNumber,
                    link.SourcePath,
                    File.Exists(link.SourcePath),
                    link.ParserVersion,
                    new DateTime(link.LastRefreshUtcTicks, DateTimeKind.Utc).ToString("o"),
                    style == null ? "RWP Default (not persisted)" : style.PresetName,
                    style == null ? "default" : (textType == null ? "missing" : textType.Name),
                    style == null ? (1.0 / 48.0) * 12.0 : style.IndentStepFeet * 12.0));
            }

            IList<KeyValuePair<FamilyInstance, Guid>> unindexedFrames = ManagedFrameRepository.GetUnindexedLinkedFrames(document);
            report.AppendLine("Other frames assigned to a link (not listed above): " + unindexedFrames.Count);
            foreach (KeyValuePair<FamilyInstance, Guid> pair in unindexedFrames)
            {
                ElementId ownerViewId = pair.Key.OwnerViewId;
                View ownerView = ownerViewId == null || ownerViewId == ElementId.InvalidElementId
                    ? null
                    : document.GetElement(ownerViewId) as View;
                report.AppendLine(String.Format(
                    "element-id={0}; link={1}; view={2}",
                    pair.Key.Id.Value.ToString(CultureInfo.InvariantCulture),
                    DescribeLink(pair.Value, knownLinks),
                    ownerView == null ? "missing" : ownerView.Name));
            }

            string archivePath;
            string artifactPath = Phase1ArtifactWriter.WriteWithArchive(
                "RWP_Phase1_ManagedFrames.last.txt",
                document.Application.Username,
                report.ToString(),
                out archivePath);
            ProductDialog.Show(
                "Word Importer - Frame Report",
                report.ToString() + Environment.NewLine +
                "Latest evidence: " + artifactPath + Environment.NewLine +
                "Archived evidence: " + archivePath);
            return Result.Succeeded;
        }

        internal static string DescribeCheckout(Document document, ElementId elementId)
        {
            if (!document.IsWorkshared)
            {
                return "not workshared";
            }

            string owner;
            CheckoutStatus status = WorksharingUtils.GetCheckoutStatus(document, elementId, out owner);
            return String.IsNullOrWhiteSpace(owner) ? status.ToString() : status + " (" + owner + ")";
        }

        private static string DescribeLink(Guid linkGuid, ISet<Guid> knownLinks)
        {
            if (linkGuid == Guid.Empty)
            {
                return "unassigned";
            }

            string description = linkGuid.ToString("D");
            if (!knownLinks.Contains(linkGuid))
            {
                description += " (missing)";
            }

            return description;
        }
    }
}
