using System;
using System.Collections.Generic;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitWordImporter.Docx;

namespace RevitWordImporter.Revit
{
    /// <summary>
    /// Read-only evidence command for the two-user conflict procedure.  It
    /// never checks out an element or changes ownership.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class WorksharingPreflightCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            Document document = commandData.Application.ActiveUIDocument.Document;
            StringBuilder report = new StringBuilder();
            report.AppendLine("RWP Phase 1 worksharing preflight");
            report.AppendLine("Build mode: " + WorksharingBuildInfo.Mode);
            report.AppendLine("Revit user: " + document.Application.Username);
            report.AppendLine("Document: " + document.Title);
            report.AppendLine("Document is workshared: " + document.IsWorkshared);
            report.AppendLine("RWP mutation safety: " + WorksharingSafetyGate.DescribeMutationState(document));

            IList<ManagedFrameRecord> records = ManagedFrameRepository.GetManagedFrames(document);
            report.AppendLine("Managed frames: " + records.Count);
            int missingGeometryBaselines = 0;
            foreach (ManagedFrameRecord record in records)
            {
                FamilyInstance frame = document.GetElement(record.FrameId) as FamilyInstance;
                Guid linkGuid;
                bool assigned = FrameLinkMetadata.TryGetLinkGuid(frame, out linkGuid);
                bool hasBaseline = assigned && FrameSuccessfulGeometryRepository.HasBaseline(frame, linkGuid);
                if (!hasBaseline)
                {
                    missingGeometryBaselines++;
                }
                report.AppendLine(String.Format(
                    "Frame {0}: {1}; successful-geometry-baseline={2}",
                    record.FrameGuid,
                    ManageFramesCommand.DescribeCheckout(document, record.FrameId),
                    hasBaseline ? "ready" : "missing"));
            }

            IList<ImportLinkRecord> links = ManagedFrameRepository.GetImportLinks(document);
            int blockedSources = 0;
            report.AppendLine("Import links: " + links.Count);
            foreach (ImportLinkRecord link in links)
            {
                try
                {
                    DocxSourceSnapshot snapshot = new DocxImportService().ReadSnapshot(link.SourcePath);
                    report.AppendLine(
                        "Source " + link.LinkGuid.ToString("D") +
                        ": READY; bytes-hash=" + snapshot.SourceHash +
                        "; path=" + link.SourcePath);
                }
                catch (Exception exception)
                {
                    blockedSources++;
                    report.AppendLine(
                        "Source " + link.LinkGuid.ToString("D") +
                        ": BLOCKED; " + exception.GetType().Name + ": " + exception.Message +
                        "; path=" + link.SourcePath);
                }
            }

            string readiness;
            if (!WorksharingBuildInfo.PairQaMutationsEnabled)
            {
                readiness = "STOP. This is not the Worksharing Pair QA build.";
            }
            else if (!document.IsWorkshared)
            {
                readiness = "STOP. Open a local copy of the disposable workshared central model.";
            }
            else if (blockedSources > 0)
            {
                readiness = "STOP. At least one linked DOCX cannot be read on this laptop. Use one shared path that both laptops can read.";
            }
            else if (links.Count == 0)
            {
                readiness = "SETUP ON TESTER A. Import the shared DOCX, then place and render one managed frame.";
            }
            else if (records.Count == 0)
            {
                readiness = "SETUP ON TESTER A. Place one managed frame and run Render Linked DOCX.";
            }
            else if (missingGeometryBaselines > 0)
            {
                readiness = "SETUP ON TESTER A. Run Render Linked DOCX once to create the recovery baseline; then synchronize and relinquish. Tester B reloads latest. Both testers run Preflight again.";
            }
            else
            {
                readiness = "READY ON THIS LAPTOP. Continue only if the other tester also sees READY.";
            }
            report.AppendLine("PAIR TEST READINESS: " + readiness);
            report.AppendLine("Blocked sources: " + blockedSources);
            report.AppendLine("Missing successful geometry baselines: " + missingGeometryBaselines);

            string archivePath;
            string artifactPath = Phase1ArtifactWriter.WriteWithArchive(
                "RWP_Phase1_WorksharingPreflight.last.txt",
                document.Application.Username,
                report.ToString(),
                out archivePath);
            TaskDialog.Show(
                "RWP Worksharing Preflight",
                readiness + Environment.NewLine + Environment.NewLine +
                report.ToString() + Environment.NewLine +
                (document.IsWorkshared && WorksharingBuildInfo.PairQaMutationsEnabled
                    ? WorksharingBuildInfo.PairQaWarning
                    : document.IsWorkshared
                    ? "This read-only preflight is permitted. RWP mutation commands are blocked until the two-user deployment gate is passed."
                    : "The normal release is single-user-only. Use a future QA/pair-test build and a disposable central model for the conflict procedure.") +
                Environment.NewLine + "Latest evidence: " + artifactPath +
                Environment.NewLine + "Archived evidence: " + archivePath);
            return Result.Succeeded;
        }
    }
}
