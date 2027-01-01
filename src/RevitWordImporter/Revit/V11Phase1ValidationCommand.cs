using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace RevitWordImporter.Revit
{
    [Transaction(TransactionMode.Manual)]
    public sealed class V11Phase1ValidationCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uiDocument = commandData.Application.ActiveUIDocument;
            Document document = uiDocument == null ? null : uiDocument.Document;
            ViewSheet sheet = document == null ? null : document.ActiveView as ViewSheet;
            if (sheet == null)
            {
                message = "Open the Phase 1 QA sheet before running the link-model validation.";
                return Result.Failed;
            }

            IList<string> failures = new List<string>();
            IList<ImportLinkRecord> links = ManagedFrameRepository.GetImportLinksForSheet(document, sheet.Id);
            IList<ManagedFrameAssetRecord> assets = ManagedFrameRepository.GetFrameAssetsForSheet(document, sheet.Id);
            if (links.Count < 2)
            {
                failures.Add("The active sheet must contain at least two RWP DOCX links.");
            }

            if (links.Select(item => item.LinkGuid).Distinct().Count() != links.Count)
            {
                failures.Add("Link GUIDs are not unique.");
            }

            foreach (ManagedFrameAssetRecord asset in assets.Where(item => item.Kind == ManagedFrameAssignmentKind.Assigned))
            {
                if (!links.Any(item => item.LinkGuid == asset.LinkGuid))
                {
                    failures.Add("Frame " + asset.Frame.FrameGuid.ToString("D") + " is assigned outside the active sheet link set.");
                }
            }

            foreach (ImportLinkRecord link in links)
            {
                LinkRenderStateRecord state = LinkRenderStateRepository.Get(document, link.LinkGuid);
                if (state == null)
                {
                    failures.Add("Link " + link.LinkGuid.ToString("D") + " has no readable render-state projection.");
                }
            }

            bool migrationExercised = false;
            ManagedFrameAssetRecord legacy = assets.FirstOrDefault(item => item.Kind == ManagedFrameAssignmentKind.LegacyProbePresent);
            if (legacy == null)
            {
                failures.Add("The active sheet needs one retained Phase 0 legacy probe frame for migration validation.");
            }
            else if (links.Count > 0)
            {
                ElementId legacyNoteId = legacy.Frame.TextNoteId;
                using (Transaction cleanup = new Transaction(document, "Validate RWP legacy cleanup rollback"))
                {
                    cleanup.Start();
                    FamilyInstance cleanupFrame = document.GetElement(legacy.Frame.FrameId) as FamilyInstance;
                    FrameAssignmentService.CleanupLegacyProbe(document, cleanupFrame, legacy.Frame);
                    if (document.GetElement(legacyNoteId) != null || legacy.Frame.TextNoteId != ElementId.InvalidElementId)
                    {
                        failures.Add("Legacy Cleanup did not produce a zero-note shell.");
                    }
                    cleanup.RollBack();
                }

                ManagedFrameRecord restored;
                if (!ManagedFrameRepository.TryGetManagedFrame(document, legacy.Frame.FrameId, out restored) ||
                    restored.TextNoteId != legacyNoteId || document.GetElement(legacyNoteId) == null)
                {
                    failures.Add("A rolled-back legacy Cleanup did not restore the probe note and primary-note ID.");
                }

                using (Transaction transaction = new Transaction(document, "Validate RWP legacy frame migration"))
                {
                    transaction.Start();
                    ManagedFrameRecord migrationRecord = restored ?? legacy.Frame;
                    FrameAssignmentService.Assign(document, links[0], migrationRecord, true);
                    FamilyInstance frame = document.GetElement(migrationRecord.FrameId) as FamilyInstance;
                    Guid assigned;
                    if (document.GetElement(legacyNoteId) != null ||
                        migrationRecord.TextNoteId != ElementId.InvalidElementId ||
                        !FrameLinkMetadata.TryGetLinkGuid(frame, out assigned) || assigned != links[0].LinkGuid)
                    {
                        failures.Add("Legacy cleanup/assign left a stale note or incorrect Link GUID.");
                    }
                    else
                    {
                        migrationExercised = true;
                    }

                    transaction.RollBack();
                }
            }

            int assignedCount = assets.Count(item => item.Kind == ManagedFrameAssignmentKind.Assigned);
            int shellCount = assets.Count(item => item.Kind == ManagedFrameAssignmentKind.UnassignedShell);
            int legacyCount = assets.Count(item => item.Kind == ManagedFrameAssignmentKind.LegacyProbePresent);
            bool pass = failures.Count == 0;
            string json = BuildJson(pass, sheet, links.Count, assignedCount, shellCount, legacyCount, migrationExercised, failures);
            string path = Phase1ArtifactWriter.Write("RWP_V11_Phase1_LinkModel.last.json", json);
            TaskDialog.Show("RWP v1.1 Phase 1 QA", (pass ? "PASS" : "FAIL") + Environment.NewLine + "Evidence: " + path + Environment.NewLine + String.Join(Environment.NewLine, failures));
            if (!pass)
            {
                message = String.Join(" ", failures);
                return Result.Failed;
            }

            return Result.Succeeded;
        }

        private static string BuildJson(bool pass, ViewSheet sheet, int links, int assigned, int shells, int legacy, bool migration, IList<string> failures)
        {
            StringBuilder json = new StringBuilder();
            json.AppendLine("{");
            json.AppendLine("  \"contract\": \"RWP v1.1 Phase 1 Link Model\",");
            json.AppendLine("  \"executedUtc\": \"" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + "\",");
            json.AppendLine("  \"result\": \"" + (pass ? "PASS" : "FAIL") + "\",");
            json.AppendLine("  \"sheetId\": " + sheet.Id.Value.ToString(CultureInfo.InvariantCulture) + ",");
            json.AppendLine("  \"linkCount\": " + links.ToString(CultureInfo.InvariantCulture) + ",");
            json.AppendLine("  \"assignedFrameCount\": " + assigned.ToString(CultureInfo.InvariantCulture) + ",");
            json.AppendLine("  \"unassignedShellCount\": " + shells.ToString(CultureInfo.InvariantCulture) + ",");
            json.AppendLine("  \"legacyProbePresentCount\": " + legacy.ToString(CultureInfo.InvariantCulture) + ",");
            json.AppendLine("  \"rollbackMigrationExercised\": " + (migration ? "true" : "false") + ",");
            json.AppendLine("  \"failures\": [" + String.Join(", ", failures.Select(item => "\"" + Escape(item) + "\"")) + "]");
            json.AppendLine("}");
            return json.ToString();
        }

        private static string Escape(string value)
        {
            return (value ?? String.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }
}
