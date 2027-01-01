using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitWordImporter.Core;
using RevitWordImporter.Docx;

namespace RevitWordImporter.Revit
{
    [Transaction(TransactionMode.Manual)]
    public sealed class V11Phase4RunPlannerFixturesCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            IList<string> failures = new List<string>();
            Check(failures, "unchanged", RefreshPlanAction.Skip, LinkRefreshPlanner.Plan(SourceAccessState.Available, SourceShaFreshnessState.Unchanged, RenderCompatibilityState.Compatible, AssignmentLayoutState.Current));
            Check(failures, "source-changed", RefreshPlanAction.Render, LinkRefreshPlanner.Plan(SourceAccessState.Available, SourceShaFreshnessState.Changed, RenderCompatibilityState.Compatible, AssignmentLayoutState.Current));
            Check(failures, "contract-changed", RefreshPlanAction.Render, LinkRefreshPlanner.Plan(SourceAccessState.Available, SourceShaFreshnessState.Unchanged, RenderCompatibilityState.ContractChanged, AssignmentLayoutState.Current));
            Check(failures, "layout-changed", RefreshPlanAction.Render, LinkRefreshPlanner.Plan(SourceAccessState.Available, SourceShaFreshnessState.Unchanged, RenderCompatibilityState.Compatible, AssignmentLayoutState.LayoutChanged));
            Check(failures, "missing", RefreshPlanAction.Blocked, LinkRefreshPlanner.Plan(SourceAccessState.Missing, SourceShaFreshnessState.NotBaselined, RenderCompatibilityState.Compatible, AssignmentLayoutState.Current));
            Check(failures, "changing", RefreshPlanAction.Blocked, LinkRefreshPlanner.Plan(SourceAccessState.Changing, SourceShaFreshnessState.NotBaselined, RenderCompatibilityState.Compatible, AssignmentLayoutState.Current));
            Check(failures, "unreadable", RefreshPlanAction.Blocked, LinkRefreshPlanner.Plan(SourceAccessState.Unreadable, SourceShaFreshnessState.NotBaselined, RenderCompatibilityState.Compatible, AssignmentLayoutState.Current));
            bool pass = failures.Count == 0;
            StringBuilder json = new StringBuilder();
            json.AppendLine("{");
            json.AppendLine("  \"contract\": \"RWP v1.1 Phase 4 Planner Fixtures\",");
            json.AppendLine("  \"executedUtc\": \"" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + "\",");
            json.AppendLine("  \"result\": \"" + (pass ? "PASS" : "FAIL") + "\",");
            json.AppendLine("  \"caseCount\": 7,");
            json.AppendLine("  \"failures\": [" + String.Join(", ", Quote(failures)) + "]");
            json.AppendLine("}");
            string path = Phase1ArtifactWriter.Write("RWP_V11_Phase4_PlannerFixtures.last.json", json.ToString());
            TaskDialog.Show("RWP v1.1 Phase 4 QA", (pass ? "PASS" : "FAIL") + " — planner fixtures\n\nEvidence: " + path);
            if (!pass) { message = "Phase 4 planner fixtures failed."; return Result.Failed; }
            return Result.Succeeded;
        }

        private static void Check(IList<string> failures, string name, RefreshPlanAction expected, RefreshPlanDecision actual)
        {
            if (actual == null || actual.Action != expected) { failures.Add(name); }
        }

        private static IEnumerable<string> Quote(IEnumerable<string> values)
        {
            foreach (string value in values) { yield return "\"" + (value ?? String.Empty).Replace("\"", "\\\"") + "\""; }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class V11Phase4SourceFailureFixturesCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uiDocument = commandData == null ? null : commandData.Application.ActiveUIDocument;
            Document document = uiDocument == null ? null : uiDocument.Document;
            ViewSheet sheet = document == null ? null : document.ActiveView as ViewSheet;
            IList<ImportLinkRecord> links = sheet == null ? new List<ImportLinkRecord>() : ManagedFrameRepository.GetImportLinksForSheet(document, sheet.Id);
            if (sheet == null || links.Count < 2) { message = "Open a sheet with at least two RWP links before running source failure fixtures."; return Result.Failed; }
            ImportLinkRecord target = links[0];
            string[] cases = { "Missing", "Changing", "Unreadable" };
            IList<string> failures = new List<string>();
            foreach (string caseName in cases)
            {
                LinkRenderCore.SourceReadFault = delegate(string path)
                {
                    if (String.Equals(path, target.SourcePath, StringComparison.OrdinalIgnoreCase))
                    {
                        if (caseName == "Missing") { throw new FileNotFoundException("Injected missing source fixture.", path); }
                        if (caseName == "Changing") { throw new DocxSourceChangedException("The DOCX changed while RWP was reading it. Injected fixture."); }
                        throw new UnauthorizedAccessException("Injected unreadable source fixture.");
                    }
                };
                RefreshBatch batch;
                try { batch = LinkRefreshService.Execute(document, sheet, links, "SourceFailure" + caseName); }
                finally { LinkRenderCore.SourceReadFault = null; }
                LinkRefreshResult blocked = batch.Links.FirstOrDefault(item => item.LinkGuid == target.LinkGuid);
                bool companionContinued = batch.Links.Any(item => item.LinkGuid != target.LinkGuid && item.ResultCode != "Failed");
                if (blocked == null || blocked.Action != RefreshPlanAction.Blocked || blocked.RenderTransactionStarted || !blocked.RefreshInvariantUnchanged || !companionContinued)
                {
                    failures.Add(caseName);
                }
            }
            bool pass = failures.Count == 0;
            string json = "{\n" +
                "  \"contract\": \"RWP v1.1 Phase 4 Source Failure Fixtures\",\n" +
                "  \"executedUtc\": \"" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + "\",\n" +
                "  \"result\": \"" + (pass ? "PASS" : "FAIL") + "\",\n" +
                "  \"caseCount\": 3,\n" +
                "  \"blockedLinkRenderTransactionStarted\": false,\n" +
                "  \"companionLinkContinued\": " + pass.ToString().ToLowerInvariant() + ",\n" +
                "  \"failures\": [" + String.Join(", ", Quote(failures)) + "]\n" +
                "}\n";
            string evidence = Phase1ArtifactWriter.Write("RWP_V11_Phase4_SourceFailureFixtures.last.json", json);
            TaskDialog.Show("RWP v1.1 Phase 4 QA", (pass ? "PASS" : "FAIL") + " — missing/changing/unreadable batch fixtures\n\nEvidence: " + evidence);
            if (!pass) { message = "Phase 4 source failure fixtures failed."; return Result.Failed; }
            return Result.Succeeded;
        }

        private static IEnumerable<string> Quote(IEnumerable<string> values)
        {
            foreach (string value in values) { yield return "\"" + value.Replace("\"", "\\\"") + "\""; }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class V11Phase4InvalidationFixturesCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uiDocument = commandData == null ? null : commandData.Application.ActiveUIDocument;
            Document document = uiDocument == null ? null : uiDocument.Document;
            ViewSheet sheet = document == null ? null : document.ActiveView as ViewSheet;
            ImportLinkRecord link = sheet == null ? null : ManagedFrameRepository.GetImportLinksForSheet(document, sheet.Id)
                .FirstOrDefault(item => ManagedFrameRepository.GetManagedFramesForLink(document, item.SheetId, item.LinkGuid).Count > 0);
            if (sheet == null || link == null) { message = "Open a sheet with a framed RWP link before running invalidation fixtures."; return Result.Failed; }

            LinkRefreshResult baseline = LinkRefreshService.Execute(document, sheet, new[] { link }, "FixtureBaseline").Links[0];
            if (!baseline.Succeeded) { message = "Could not establish the successful-render fixture baseline."; return Result.Failed; }
            ImportLinkRecord current = ManagedFrameRepository.GetImportLinks(document).First(item => item.LinkGuid == link.LinkGuid);
            string baselineSourceSha = current.SourceHash;

            SeedState(document, link.LinkGuid, true);
            LinkRefreshResult contract = LinkRefreshService.Execute(document, sheet, new[] { current }, "ContractChangedFixture").Links[0];
            current = ManagedFrameRepository.GetImportLinks(document).First(item => item.LinkGuid == link.LinkGuid);
            LinkRenderStateRecord afterContract = LinkRenderStateRepository.Get(document, link.LinkGuid);
            bool contractPass = contract.ResultCode == "Rendered" &&
                String.Equals(afterContract.LastRenderedLayoutContractVersion, LinkRenderStateRepository.CurrentLayoutContractVersion, StringComparison.Ordinal) &&
                String.Equals(current.SourceHash, baselineSourceSha, StringComparison.OrdinalIgnoreCase);

            SeedState(document, link.LinkGuid, false);
            LinkRefreshResult layout = LinkRefreshService.Execute(document, sheet, new[] { current }, "LayoutChangedFixture").Links[0];
            current = ManagedFrameRepository.GetImportLinks(document).First(item => item.LinkGuid == link.LinkGuid);
            LinkRenderStateRecord afterLayout = LinkRenderStateRepository.Get(document, link.LinkGuid);
            bool layoutPass = layout.ResultCode == "Rendered" && afterLayout.LastRenderedLayoutInputSha256 != "qa-stale-layout-input" &&
                String.Equals(current.SourceHash, baselineSourceSha, StringComparison.OrdinalIgnoreCase);
            bool pass = contractPass && layoutPass;
            string json = "{\n" +
                "  \"contract\": \"RWP v1.1 Phase 4 Invalidation Fixtures\",\n" +
                "  \"executedUtc\": \"" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + "\",\n" +
                "  \"result\": \"" + (pass ? "PASS" : "FAIL") + "\",\n" +
                "  \"contractChangedRenderedAndRepaired\": " + contractPass.ToString().ToLowerInvariant() + ",\n" +
                "  \"layoutChangedRenderedAndRepaired\": " + layoutPass.ToString().ToLowerInvariant() + ",\n" +
                "  \"sourceShaUnchanged\": " + String.Equals(current.SourceHash, baselineSourceSha, StringComparison.OrdinalIgnoreCase).ToString().ToLowerInvariant() + "\n" +
                "}\n";
            string evidence = Phase1ArtifactWriter.Write("RWP_V11_Phase4_InvalidationFixtures.last.json", json);
            TaskDialog.Show("RWP v1.1 Phase 4 QA", (pass ? "PASS" : "FAIL") + " — contract/layout invalidation repair fixtures\n\nEvidence: " + evidence);
            if (!pass) { message = "Phase 4 invalidation fixtures failed."; return Result.Failed; }
            return Result.Succeeded;
        }

        private static void SeedState(Document document, Guid linkGuid, bool contract)
        {
            using (Transaction transaction = new Transaction(document, contract ? "Seed RWP contract invalidation" : "Seed RWP layout invalidation"))
            {
                transaction.Start();
                LinkRenderStateRecord state = LinkRenderStateRepository.Get(document, linkGuid);
                if (contract) { state.LastRenderedLayoutContractVersion = "qa-stale-layout-contract"; }
                else { state.LastRenderedLayoutInputSha256 = "qa-stale-layout-input"; }
                LinkRenderStateRepository.Upsert(document, linkGuid, state);
                transaction.Commit();
            }
        }
    }
    [Transaction(TransactionMode.Manual)]
    public sealed class V11Phase4EvidenceFailureFixtureCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uiDocument = commandData == null ? null : commandData.Application.ActiveUIDocument;
            Document document = uiDocument == null ? null : uiDocument.Document;
            ViewSheet sheet = document == null ? null : document.ActiveView as ViewSheet;
            if (sheet == null) { message = "Open a sheet with an RWP link before running the evidence failure fixture."; return Result.Failed; }
            IList<ImportLinkRecord> links = ManagedFrameRepository.GetImportLinksForSheet(document, sheet.Id);
            if (links.Count == 0) { message = "The active sheet has no RWP links."; return Result.Failed; }
            ImportLinkRecord link = links[0];
            LinkRenderStateRecord before = LinkRenderStateRepository.Get(document, link.LinkGuid);
            long beforeCheck = before == null ? 0L : before.LastRefreshCheckUtcTicks;
            RefreshBatch batch = LinkRefreshService.Execute(document, sheet, new[] { link }, "EvidenceFailureFixture");
            ArtifactWriteResult writeResult;
            Phase1ArtifactWriter.WriteFault = delegate(string fileName)
            {
                if (fileName == RefreshEvidence.BatchFileName)
                {
                    throw new UnauthorizedAccessException("Injected EvidenceWriteFailed after the model operation completed.");
                }
            };
            try
            {
                writeResult = RefreshEvidence.TryWrite(batch);
            }
            finally
            {
                Phase1ArtifactWriter.WriteFault = null;
            }
            LinkRenderStateRecord after = LinkRenderStateRepository.Get(document, link.LinkGuid);
            long afterCheck = after == null ? 0L : after.LastRefreshCheckUtcTicks;
            bool pass = !writeResult.Written && afterCheck > beforeCheck && writeResult.Error.IndexOf("Injected EvidenceWriteFailed", StringComparison.Ordinal) >= 0;
            string json = "{\n" +
                "  \"contract\": \"RWP v1.1 Phase 4 Evidence Failure Fixture\",\n" +
                "  \"executedUtc\": \"" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + "\",\n" +
                "  \"result\": \"" + (pass ? "PASS" : "FAIL") + "\",\n" +
                "  \"modelOperationRetained\": " + (afterCheck > beforeCheck).ToString().ToLowerInvariant() + ",\n" +
                "  \"evidenceWriteFailed\": " + (!writeResult.Written).ToString().ToLowerInvariant() + ",\n" +
                "  \"commandContract\": \"Result.Succeeded after committed model work\",\n" +
                "  \"intendedPath\": \"" + Escape(writeResult.FilePath) + "\",\n" +
                "  \"error\": \"" + Escape(writeResult.Error) + "\"\n" +
                "}\n";
            string fixturePath = Phase1ArtifactWriter.Write("RWP_V11_Phase4_EvidenceFailureFixture.last.json", json);
            TaskDialog.Show("RWP v1.1 Phase 4 QA", (pass ? "PASS" : "FAIL") + " — evidence-write failure fixture\n\nCommitted refresh state retained: " + (afterCheck > beforeCheck) + "\nInjected write failure observed: " + (!writeResult.Written) + "\n\nEvidence: " + fixturePath);
            if (!pass) { message = "Phase 4 evidence failure fixture failed."; return Result.Failed; }
            return Result.Succeeded;
        }

        private static string Escape(string value)
        {
            return (value ?? String.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n");
        }
    }
    [Transaction(TransactionMode.Manual)]
    public sealed class V11Phase4FinalizeCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            string batchPath = Phase1ArtifactWriter.GetPath(RefreshEvidence.BatchFileName);
            string fixturesPath = Phase1ArtifactWriter.GetPath("RWP_V11_Phase4_PlannerFixtures.last.json");
            string evidenceFailurePath = Phase1ArtifactWriter.GetPath("RWP_V11_Phase4_EvidenceFailureFixture.last.json");
            string sourceFailuresPath = Phase1ArtifactWriter.GetPath("RWP_V11_Phase4_SourceFailureFixtures.last.json");
            string invalidationsPath = Phase1ArtifactWriter.GetPath("RWP_V11_Phase4_InvalidationFixtures.last.json");
            IList<string> failures = new List<string>();
            string batch = File.Exists(batchPath) ? File.ReadAllText(batchPath) : String.Empty;
            string fixtures = File.Exists(fixturesPath) ? File.ReadAllText(fixturesPath) : String.Empty;
            string evidenceFailure = File.Exists(evidenceFailurePath) ? File.ReadAllText(evidenceFailurePath) : String.Empty;
            string sourceFailures = File.Exists(sourceFailuresPath) ? File.ReadAllText(sourceFailuresPath) : String.Empty;
            string invalidations = File.Exists(invalidationsPath) ? File.ReadAllText(invalidationsPath) : String.Empty;
            if (String.IsNullOrWhiteSpace(batch)) { failures.Add("Refresh batch evidence is missing."); }
            if (!batch.Contains("\"operation\": \"RefreshAllChanged\"")) { failures.Add("The final evidence is not a sheet Refresh All Changed batch."); }
            if (!batch.Contains("\"renderedCount\": 1") && !batch.Contains("\"renderedCount\": 2")) { failures.Add("The final batch contains no rendered link."); }
            if (!batch.Contains("\"skippedCount\": 1") && !batch.Contains("\"skippedCount\": 2")) { failures.Add("The final batch contains no unchanged skipped link."); }
            if (!batch.Contains("\"failedCount\": 0")) { failures.Add("The final batch contains a failed link."); }
            if (!batch.Contains("\"blockedCount\": 0")) { failures.Add("The final batch contains a blocked link."); }
            if (!batch.Contains("\"refreshInvariantUnchanged\": true")) { failures.Add("No skipped link proves refresh-invariant state equality."); }
            if (!fixtures.Contains("\"result\": \"PASS\"")) { failures.Add("Planner fixtures are missing or not green."); }
            if (!evidenceFailure.Contains("\"result\": \"PASS\"") || !evidenceFailure.Contains("\"modelOperationRetained\": true")) { failures.Add("Evidence-write failure fixture is missing or not green."); }
            if (!sourceFailures.Contains("\"result\": \"PASS\"") || !sourceFailures.Contains("\"companionLinkContinued\": true")) { failures.Add("Source failure batch fixtures are missing or not green."); }
            if (!invalidations.Contains("\"result\": \"PASS\"") || !invalidations.Contains("\"contractChangedRenderedAndRepaired\": true") || !invalidations.Contains("\"layoutChangedRenderedAndRepaired\": true")) { failures.Add("Contract/layout invalidation fixtures are missing or not green."); }
            bool pass = failures.Count == 0;
            StringBuilder json = new StringBuilder();
            json.AppendLine("{");
            json.AppendLine("  \"contract\": \"RWP v1.1 Phase 4 Acceptance Summary\",");
            json.AppendLine("  \"executedUtc\": \"" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + "\",");
            json.AppendLine("  \"result\": \"" + (pass ? "PASS" : "INCOMPLETE") + "\",");
            json.AppendLine("  \"refreshBatchPass\": " + (failures.Count == 0).ToString().ToLowerInvariant() + ",");
            json.AppendLine("  \"plannerFixturesPass\": " + fixtures.Contains("\"result\": \"PASS\"").ToString().ToLowerInvariant() + ",");
            json.AppendLine("  \"failures\": [" + String.Join(", ", Quote(failures)) + "]");
            json.AppendLine("}");
            string summaryPath = Phase1ArtifactWriter.Write("RWP_V11_Phase4_Acceptance.last.json", json.ToString());
            TaskDialog.Show("RWP v1.1 Phase 4 QA", (pass ? "PASS" : "INCOMPLETE") + " — Phase 4 acceptance evidence\n\n" + (pass ? "All Phase 4 gates passed." : String.Join("\n", failures)) + "\n\nSummary: " + summaryPath);
            if (!pass) { message = "Phase 4 live evidence is incomplete. See " + summaryPath; return Result.Failed; }
            return Result.Succeeded;
        }

        private static IEnumerable<string> Quote(IEnumerable<string> values)
        {
            foreach (string value in values) { yield return "\"" + (value ?? String.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"") + "\""; }
        }
    }
}