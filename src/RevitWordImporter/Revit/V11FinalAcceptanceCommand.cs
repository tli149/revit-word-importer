using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace RevitWordImporter.Revit
{
    [Transaction(TransactionMode.Manual)]
    public sealed class V11FinalAcceptanceCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            IList<string> failures = new List<string>();
            IList<AcceptanceCheck> checks = new List<AcceptanceCheck>();

            AddArtifactCheck(checks, failures, "AC-01", "Two-link identity and catalog fields",
                "RWP_V11_Phase1_LinkModel.last.json", "\"result\": \"PASS\"");
            AddArtifactCheck(checks, failures, "AC-02", "Render isolation",
                "RWP_V11_Phase2_LinkIsolation.last.json", "\"result\": \"PASS\"");
            AddArtifactCheck(checks, failures, "AC-03", "Drag, undo, and redo isolation",
                "RWP_V11_Phase2_LinkIsolation.last.json", "\"verificationCount\": 5");
            AddArtifactCheck(checks, failures, "AC-04", "Changed/unchanged sheet refresh",
                "RWP_V11_Phase4_RefreshBatch.last.json", "\"result\": \"SUCCEEDED\"");
            AddArtifactCheck(checks, failures, "AC-05", "Delete-to-shell lifecycle",
                "RWP_V11_Phase5_Delete.last.json", "\"result\": \"COMMITTED\"");
            AddArtifactCheck(checks, failures, "AC-06", "Source axis across sheets",
                "RWP_V11_Phase3_Acceptance.last.json", "\"sharedSourceAcrossSheetsPresent\": true");
            AddArtifactCheck(checks, failures, "AC-07", "Parser and hierarchy regressions",
                "RWP_V11_DeveloperAcceptance.last.json", "\"parserFixtureCount\": 7");
            checks.Add(new AcceptanceCheck(
                "AC-08",
                "Customer-only completion approval",
                "PENDING_CUSTOMER_ACCEPTANCE",
                "This command declares Ready for Acceptance only."));
            AddArtifactCheck(checks, failures, "AC-09", "One-link and multi-link assignment UX",
                "RWP_V11_Phase1_LinkModel.last.json", "\"assignedFrameCount\": 2");
            AddArtifactCheck(checks, failures, "AC-10", "v1 migration and identity persistence",
                "RWP_V11_Phase1_LinkModel.last.json", "\"rollbackMigrationExercised\": true");
            AddArtifactCheck(checks, failures, "AC-11", "Mixed-result refresh isolation",
                "RWP_V11_Phase4_SourceFailureFixtures.last.json", "\"companionLinkContinued\": true");
            AddArtifactCheck(checks, failures, "AC-12", "No hard cap and two-link support",
                "RWP_V11_DeveloperAcceptance.last.json", "\"applicationHardCapFound\": false");
            AddArtifactCheck(checks, failures, "AC-13", "Contract/layout invalidation",
                "RWP_V11_Phase4_InvalidationFixtures.last.json", "\"sourceShaUnchanged\": true");

            AddPhaseSummaryCheck(failures, "RWP_V11_Phase3_Acceptance.last.json");
            AddPhaseSummaryCheck(failures, "RWP_V11_Phase4_Acceptance.last.json");
            AddPhaseSummaryCheck(failures, "RWP_V11_Phase5_Acceptance.last.json");
            AddPerformanceCheck(failures);

            bool ready = failures.Count == 0;
            string json = BuildJson(ready, checks, failures);
            string path = Phase1ArtifactWriter.Write("RWP_V11_Acceptance.last.json", json);
            string status = ready ? "READY FOR CUSTOMER REVIEW" : "INCOMPLETE";
            string detail = failures.Count == 0
                ? "All implementation evidence and performance gates pass.\nCustomer visual review and explicit acceptance are still required."
                : String.Join("\n", failures);
            TaskDialog.Show("RWP v1.1 Final QA", status + "\n\n" + detail + "\n\nEvidence: " + path);
            if (!ready)
            {
                message = String.Join("; ", failures);
            }

            return ready ? Result.Succeeded : Result.Failed;
        }

        private static void AddArtifactCheck(
            IList<AcceptanceCheck> checks,
            IList<string> failures,
            string id,
            string criterion,
            string fileName,
            string requiredText)
        {
            string path = Phase1ArtifactWriter.GetPath(fileName);
            bool pass = File.Exists(path) &&
                File.ReadAllText(path).IndexOf(requiredText, StringComparison.Ordinal) >= 0;
            checks.Add(new AcceptanceCheck(id, criterion, pass ? "PASS" : "FAIL", fileName));
            if (!pass)
            {
                failures.Add(id + ": " + fileName + " is missing or does not contain " + requiredText + ".");
            }
        }

        private static void AddPhaseSummaryCheck(IList<string> failures, string fileName)
        {
            string path = Phase1ArtifactWriter.GetPath(fileName);
            if (!File.Exists(path) ||
                File.ReadAllText(path).IndexOf("\"result\": \"PASS\"", StringComparison.Ordinal) < 0)
            {
                failures.Add(fileName + " is missing or not PASS.");
            }
        }

        private static void AddPerformanceCheck(IList<string> failures)
        {
            string path = Phase1ArtifactWriter.GetPath("RWP_Phase1_LayoutBenchmark.last.csv");
            if (!File.Exists(path))
            {
                failures.Add("RWP_Phase1_LayoutBenchmark.last.csv is missing.");
                return;
            }

            IDictionary<int, int> targets = new Dictionary<int, int>
            {
                { 50, 750 },
                { 250, 3000 },
                { 500, 6000 }
            };
            IDictionary<int, bool> seen = targets.Keys.ToDictionary(key => key, key => false);
            string[] lines = File.ReadAllLines(path);
            for (int index = 1; index < lines.Length; index++)
            {
                string[] fields = lines[index].Split(',');
                int count;
                int target;
                bool within;
                if (fields.Length < 7 ||
                    !Int32.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out count) ||
                    !Int32.TryParse(fields[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out target) ||
                    !Boolean.TryParse(fields[5], out within) ||
                    !targets.ContainsKey(count))
                {
                    continue;
                }

                if (target == targets[count] && within)
                {
                    seen[count] = true;
                }
            }

            foreach (KeyValuePair<int, bool> result in seen)
            {
                if (!result.Value)
                {
                    failures.Add("Performance profile " + result.Key.ToString(CultureInfo.InvariantCulture) +
                        " paragraphs is missing, over target, or uses the wrong target.");
                }
            }
        }

        private static string BuildJson(
            bool ready,
            IEnumerable<AcceptanceCheck> checks,
            IEnumerable<string> failures)
        {
            IList<AcceptanceCheck> values = checks.ToList();
            IList<string> failureValues = failures.ToList();
            string checkJson = String.Join(",\n", values.Select(check =>
                "    { \"id\": \"" + Escape(check.Id) +
                "\", \"criterion\": \"" + Escape(check.Criterion) +
                "\", \"status\": \"" + Escape(check.Status) +
                "\", \"evidence\": \"" + Escape(check.Evidence) + "\" }"));
            string failureJson = String.Join(", ", failureValues.Select(item => "\"" + Escape(item) + "\""));
            return "{\n" +
                "  \"contract\": \"RWP v1.1 Final Acceptance\",\n" +
                "  \"executedUtc\": \"" + DateTime.UtcNow.ToString("o") + "\",\n" +
                "  \"result\": \"" + (ready ? "READY_FOR_CUSTOMER_REVIEW" : "INCOMPLETE") + "\",\n" +
                "  \"implementationEvidenceComplete\": " + ready.ToString().ToLowerInvariant() + ",\n" +
                "  \"customerAcceptanceRequired\": true,\n" +
                "  \"acceptanceChecks\": [\n" + checkJson + "\n  ],\n" +
                "  \"failures\": [" + failureJson + "]\n" +
                "}\n";
        }

        private static string Escape(string value)
        {
            return (value ?? String.Empty)
                .Replace("\\", "\\\\")
                .Replace("\"", "\\\"")
                .Replace("\r", "\\r")
                .Replace("\n", "\\n");
        }

        private sealed class AcceptanceCheck
        {
            public AcceptanceCheck(string id, string criterion, string status, string evidence)
            {
                Id = id;
                Criterion = criterion;
                Status = status;
                Evidence = evidence;
            }

            public string Id { get; private set; }
            public string Criterion { get; private set; }
            public string Status { get; private set; }
            public string Evidence { get; private set; }
        }
    }
}
