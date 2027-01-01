using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using RevitWordImporter.Core;
using RevitWordImporter.Docx;

namespace RevitWordImporter.Revit
{
    internal static class Phase3FixtureEvidenceService
    {
        public const string EvidenceFileName = "RWP_V11_Phase3_StateFixtures.last.json";

        public static string Run()
        {
            IList<string> failures = new List<string>();
            string sourceFixture = Phase1ArtifactWriter.GetPath("RWP_V11_Phase3_SourceProbeFixture.docx");
            string missingFixture = sourceFixture + ".missing";
            SourceProbeResult availableProbe = null;
            SourceProbeResult missingProbe = null;
            SourceProbeResult changingProbe = null;
            SourceProbeResult unreadableProbe = null;
            try
            {
                File.WriteAllBytes(sourceFixture, Encoding.UTF8.GetBytes("RWP Phase 3 stable source fixture"));
                availableProbe = new StableManageLinksSourceProbe().Probe(sourceFixture);
                if (File.Exists(missingFixture)) { File.Delete(missingFixture); }
                missingProbe = new StableManageLinksSourceProbe().Probe(missingFixture);

                File.WriteAllBytes(sourceFixture, Encoding.UTF8.GetBytes("RWP Phase 3 changing source fixture"));
                StableDocxSnapshotService.AfterReadForTests = delegate { File.AppendAllText(sourceFixture, " changed"); };
                try
                {
                    changingProbe = new StableManageLinksSourceProbe().Probe(sourceFixture);
                }
                finally
                {
                    StableDocxSnapshotService.AfterReadForTests = null;
                }

                File.WriteAllBytes(sourceFixture, Encoding.UTF8.GetBytes("RWP Phase 3 unreadable source fixture"));
                using (FileStream locked = new FileStream(sourceFixture, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    unreadableProbe = new StableManageLinksSourceProbe().Probe(sourceFixture);
                }
            }
            finally
            {
                try { if (File.Exists(sourceFixture)) { File.Delete(sourceFixture); } } catch { }
                try { if (File.Exists(missingFixture)) { File.Delete(missingFixture); } } catch { }
            }
            Expect(failures, availableProbe != null && availableProbe.Access == SourceAccessState.Available, "Actual Available source probe");
            Expect(failures, missingProbe != null && missingProbe.Access == SourceAccessState.Missing, "Actual Missing source probe");
            Expect(failures, changingProbe != null && changingProbe.Access == SourceAccessState.Changing, "Actual Changing source probe");
            Expect(failures, unreadableProbe != null && unreadableProbe.Access == SourceAccessState.Unreadable, "Actual Unreadable source probe");

            SourceFreshnessProjection notBaselined = LinkFreshnessPolicies.ProjectSourceFreshness(SourceAccessState.Available, "aa", String.Empty);
            SourceFreshnessProjection unchanged = LinkFreshnessPolicies.ProjectSourceFreshness(SourceAccessState.Available, "aa", "AA");
            SourceFreshnessProjection changed = LinkFreshnessPolicies.ProjectSourceFreshness(SourceAccessState.Available, "bb", "aa");
            SourceFreshnessProjection notEvaluated = LinkFreshnessPolicies.ProjectSourceFreshness(SourceAccessState.Changing, String.Empty, "aa");
            Expect(failures, notBaselined.State == SourceShaFreshnessState.NotBaselined, "NotBaselined freshness");
            Expect(failures, unchanged.State == SourceShaFreshnessState.Unchanged, "Unchanged freshness");
            Expect(failures, changed.State == SourceShaFreshnessState.Changed, "Changed freshness");
            Expect(failures, !notEvaluated.Evaluated && notEvaluated.DisplayName == "NotEvaluated", "Unavailable-source freshness projection");

            CompatibilityProjection unrendered = LinkFreshnessPolicies.ProjectCompatibility("NewUnrendered", String.Empty, String.Empty, "p2", "l2");
            CompatibilityProjection unknown = LinkFreshnessPolicies.ProjectCompatibility("LegacyUnknown", String.Empty, String.Empty, "p2", "l2");
            CompatibilityProjection compatible = LinkFreshnessPolicies.ProjectCompatibility("Successful", "p2", "l2", "p2", "l2");
            CompatibilityProjection contractChanged = LinkFreshnessPolicies.ProjectCompatibility("Successful", "p1", "l2", "p2", "l2");
            Expect(failures, unrendered.State == RenderCompatibilityState.Unrendered, "Unrendered compatibility");
            Expect(failures, unknown.State == RenderCompatibilityState.UnknownMigration, "UnknownMigration compatibility");
            Expect(failures, compatible.State == RenderCompatibilityState.Compatible, "Compatible contract");
            Expect(failures, contractChanged.State == RenderCompatibilityState.ContractChanged, "ContractChanged compatibility");

            AssignmentProjection noFrames = LinkFreshnessPolicies.ProjectAssignment(0, "x", "x");
            AssignmentProjection notLayoutBaselined = LinkFreshnessPolicies.ProjectAssignment(1, String.Empty, "x");
            AssignmentProjection current = LinkFreshnessPolicies.ProjectAssignment(2, "x", "X");
            AssignmentProjection layoutChanged = LinkFreshnessPolicies.ProjectAssignment(1, "x", "y");
            Expect(failures, noFrames.State == AssignmentLayoutState.NoFrames, "NoFrames assignment");
            Expect(failures, notLayoutBaselined.State == AssignmentLayoutState.NotBaselined, "NotBaselined assignment");
            Expect(failures, current.State == AssignmentLayoutState.Current, "Current assignment");
            Expect(failures, layoutChanged.State == AssignmentLayoutState.LayoutChanged, "LayoutChanged assignment");

            string[] accessCoverage = Enum.GetNames(typeof(SourceAccessState));
            Expect(failures, accessCoverage.SequenceEqual(new[] { "Available", "Missing", "Changing", "Unreadable" }), "Source-access enum coverage");

            bool pass = failures.Count == 0;
            StringBuilder json = new StringBuilder();
            json.AppendLine("{");
            json.AppendLine("  \"contract\": \"RWP v1.1 Phase 3 State Fixtures\",");
            json.AppendLine("  \"executedUtc\": \"" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + "\",");
            json.AppendLine("  \"result\": \"" + (pass ? "PASS" : "FAIL") + "\",");
            json.AppendLine("  \"sourceAccessCoverage\": [\"Available\", \"Missing\", \"Changing\", \"Unreadable\"],");
            json.AppendLine("  \"actualSourceProbeResults\": {\"Available\": \"" + availableProbe.Access + "\", \"Missing\": \"" + missingProbe.Access + "\", \"Changing\": \"" + changingProbe.Access + "\", \"Unreadable\": \"" + unreadableProbe.Access + "\"},");
            json.AppendLine("  \"sourceFreshnessCoverage\": [\"NotBaselined\", \"Unchanged\", \"Changed\", \"NotEvaluatedWhenUnavailable\"],");
            json.AppendLine("  \"renderCompatibilityCoverage\": [\"Unrendered\", \"UnknownMigration\", \"Compatible\", \"ContractChanged\"],");
            json.AppendLine("  \"assignmentLayoutCoverage\": [\"NoFrames\", \"NotBaselined\", \"Current\", \"LayoutChanged\"],");
            json.AppendLine("  \"failures\": [" + String.Join(", ", failures.Select(item => "\"" + EscapeJson(item) + "\"")) + "]");
            json.AppendLine("}");
            Phase1ArtifactWriter.Write(EvidenceFileName, json.ToString());
            return json.ToString();
        }

        private static void Expect(IList<string> failures, bool condition, string label)
        {
            if (!condition)
            {
                failures.Add(label + " failed.");
            }
        }

        private static string EscapeJson(string value)
        {
            return (value ?? String.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }
}