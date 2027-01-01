using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace RevitWordImporter.Revit
{
    [Transaction(TransactionMode.Manual)]
    public sealed class V11Phase3RunStateFixturesCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                string json = Phase3FixtureEvidenceService.Run();
                bool pass = json.Contains("\"result\": \"PASS\"");
                TaskDialog.Show(
                    "RWP v1.1 Phase 3 QA",
                    (pass ? "PASS" : "FAIL") + " — state projection fixtures\n\nEvidence: " +
                    Phase1ArtifactWriter.GetPath(Phase3FixtureEvidenceService.EvidenceFileName));
                if (!pass)
                {
                    message = "One or more Phase 3 state projection fixtures failed.";
                    return Result.Failed;
                }
                return Result.Succeeded;
            }
            catch (Exception exception)
            {
                message = "Could not run the Phase 3 state projection fixtures. " + exception.Message;
                return Result.Failed;
            }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class V11Phase3FinalizeCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uiDocument = commandData == null ? null : commandData.Application.ActiveUIDocument;
            Document document = uiDocument == null ? null : uiDocument.Document;
            if (document == null)
            {
                message = "Open the Phase 3 QA project before finalizing evidence.";
                return Result.Failed;
            }

            try
            {
                ManageLinksCatalog catalog = ManageLinksCatalogService.Build(document);
                string catalogPath = ManageLinksCatalogService.Export(catalog);
                string fixtures = Phase3FixtureEvidenceService.Run();
                bool fixturesPass = fixtures.Contains("\"result\": \"PASS\"");
                string worksharedPath = Phase1ArtifactWriter.GetPath("RWP_V11_Phase3_WorksharedReadonly.last.json");
                bool worksharedPass = File.Exists(worksharedPath) && File.ReadAllText(worksharedPath).Contains("\"result\": \"READ_ONLY\"");
                IList<string> failures = new List<string>();
                if (!catalog.AxesConsistent) { failures.Add("Sheet and source axes do not contain the same Link GUID set."); }
                if (!catalog.EachDistinctSourceProbedOnce) { failures.Add("A distinct source path was probed more than once."); }
                if (!catalog.SameSheetTwoLinkCasePresent) { failures.Add("No sheet contains at least two links."); }
                if (!catalog.SharedSourceAcrossSheetsPresent) { failures.Add("No source is linked to at least two sheets."); }
                if (!fixturesPass) { failures.Add("State projection fixtures are not green."); }
                if (!worksharedPass) { failures.Add("Workshared read-only evidence is missing; open Manage Links once in a workshared test document."); }

                bool pass = failures.Count == 0;
                StringBuilder json = new StringBuilder();
                json.AppendLine("{");
                json.AppendLine("  \"contract\": \"RWP v1.1 Phase 3 Acceptance Summary\",");
                json.AppendLine("  \"executedUtc\": \"" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + "\",");
                json.AppendLine("  \"result\": \"" + (pass ? "PASS" : "INCOMPLETE") + "\",");
                json.AppendLine("  \"catalogAxesConsistent\": " + catalog.AxesConsistent.ToString().ToLowerInvariant() + ",");
                json.AppendLine("  \"distinctSourcesProbedOnce\": " + catalog.EachDistinctSourceProbedOnce.ToString().ToLowerInvariant() + ",");
                json.AppendLine("  \"sameSheetTwoLinkCasePresent\": " + catalog.SameSheetTwoLinkCasePresent.ToString().ToLowerInvariant() + ",");
                json.AppendLine("  \"sharedSourceAcrossSheetsPresent\": " + catalog.SharedSourceAcrossSheetsPresent.ToString().ToLowerInvariant() + ",");
                json.AppendLine("  \"stateFixturesPass\": " + fixturesPass.ToString().ToLowerInvariant() + ",");
                json.AppendLine("  \"worksharedReadOnlyPass\": " + worksharedPass.ToString().ToLowerInvariant() + ",");
                json.AppendLine("  \"failures\": [" + String.Join(", ", failures.Select(item => "\"" + EscapeJson(item) + "\"")) + "]");
                json.AppendLine("}");
                string summaryPath = Phase1ArtifactWriter.Write("RWP_V11_Phase3_Acceptance.last.json", json.ToString());

                TaskDialog.Show(
                    "RWP v1.1 Phase 3 QA",
                    (pass ? "PASS" : "INCOMPLETE") + " — Phase 3 acceptance evidence\n\n" +
                    (failures.Count == 0 ? "All live and fixture gates passed." : String.Join("\n", failures.Select(item => "• " + item))) +
                    "\n\nCatalog: " + catalogPath + "\nSummary: " + summaryPath);
                if (!pass)
                {
                    message = "Phase 3 live acceptance evidence is incomplete. See " + summaryPath;
                    return Result.Failed;
                }
                return Result.Succeeded;
            }
            catch (Exception exception)
            {
                message = "Could not finalize Phase 3 evidence. " + exception.Message;
                return Result.Failed;
            }
        }

        private static string EscapeJson(string value)
        {
            return (value ?? String.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }
}