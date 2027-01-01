using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using RevitWordImporter.Docx;

namespace RevitWordImporter.Revit
{
    internal sealed class Phase2IsolationBaseline
    {
        public Guid LinkGuid { get; set; }
        public string Sha256 { get; set; }
        public string CanonicalText { get; set; }
    }

    internal sealed class Phase2IsolationCheck
    {
        public string Operation { get; set; }
        public string ExecutedUtc { get; set; }
        public string BeforeSha256 { get; set; }
        public string AfterSha256 { get; set; }
        public bool ByteIdentical { get; set; }
        public bool SourceStateConsistent { get; set; }
    }

    internal static class Phase2IsolationEvidenceService
    {
        private const string BaselineFile = "RWP_V11_Phase2_IsolationBaseline.last.txt";
        private const string ChecksFile = "RWP_V11_Phase2_IsolationChecks.last.tsv";
        private const string ResultFile = "RWP_V11_Phase2_LinkIsolation.last.json";
        private const string ChangingGuardFile = "RWP_V11_Phase2_ChangingSourceGuard.last.json";

        public static string CaptureBaseline(Document document, ImportLinkRecord protectedLink)
        {
            LinkStateSnapshot snapshot = LinkStateSnapshotService.Capture(document, protectedLink);
            string contents =
                "Contract=rwp-v11-phase2-isolation-baseline-1\n" +
                "LinkGuid=" + protectedLink.LinkGuid.ToString("D") + "\n" +
                "Sha256=" + snapshot.Sha256 + "\n" +
                "CanonicalBase64=" + Convert.ToBase64String(Encoding.UTF8.GetBytes(snapshot.CanonicalText)) + "\n";
            string path = Phase1ArtifactWriter.Write(BaselineFile, contents);
            Phase1ArtifactWriter.Write(
                ChecksFile,
                "Operation\tExecutedUtc\tBeforeSha256\tAfterSha256\tByteIdentical\tSourceStateConsistent\n");
            return path;
        }

        public static Phase2IsolationCheck Verify(Document document, string operation)
        {
            Phase2IsolationBaseline baseline = ReadBaseline();
            ImportLinkRecord link = ManagedFrameRepository.GetImportLinks(document)
                .FirstOrDefault(item => item.LinkGuid == baseline.LinkGuid);
            if (link == null)
            {
                throw new InvalidOperationException("The protected Phase 2 baseline link no longer exists.");
            }

            LinkStateSnapshot current = LinkStateSnapshotService.Capture(document, link);
            Phase2IsolationCheck check = new Phase2IsolationCheck
            {
                Operation = operation,
                ExecutedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                BeforeSha256 = baseline.Sha256,
                AfterSha256 = current.Sha256,
                ByteIdentical = String.Equals(baseline.CanonicalText, current.CanonicalText, StringComparison.Ordinal),
                SourceStateConsistent = IsSourceStateConsistent(document, link)
            };

            File.AppendAllText(
                Phase1ArtifactWriter.GetPath(ChecksFile),
                EscapeTsv(check.Operation) + "\t" + check.ExecutedUtc + "\t" + check.BeforeSha256 + "\t" + check.AfterSha256 + "\t" +
                check.ByteIdentical.ToString() + "\t" + check.SourceStateConsistent.ToString() + "\n",
                new UTF8Encoding(false));

            if (!check.ByteIdentical)
            {
                Phase1ArtifactWriter.Write("RWP_V11_Phase2_ProtectedLink.before.txt", baseline.CanonicalText);
                Phase1ArtifactWriter.Write("RWP_V11_Phase2_ProtectedLink.after.txt", current.CanonicalText);
            }

            return check;
        }

        public static string Finalize(Document document, ElementId sheetId)
        {
            string[] required = { "Render A", "Edit Style A", "Drag A", "Undo A", "Redo A" };
            IList<Phase2IsolationCheck> checks = ReadChecks();
            Phase2IsolationBaseline baseline = ReadBaseline();
            ImportLinkRecord protectedLink = ManagedFrameRepository.GetImportLinks(document)
                .FirstOrDefault(item => item.LinkGuid == baseline.LinkGuid);
            IList<string> failures = new List<string>();

            foreach (string operation in required)
            {
                Phase2IsolationCheck latest = checks.LastOrDefault(item => String.Equals(item.Operation, operation, StringComparison.Ordinal));
                if (latest == null)
                {
                    failures.Add("Missing isolation verification for " + operation + ".");
                }
                else if (!latest.ByteIdentical || !latest.SourceStateConsistent)
                {
                    failures.Add(operation + " did not preserve byte-identical protected-link state and source consistency.");
                }
            }

            if (protectedLink == null)
            {
                failures.Add("The protected baseline link is missing.");
            }
            else
            {
                LinkStateSnapshot current = LinkStateSnapshotService.Capture(document, protectedLink);
                if (!String.Equals(current.CanonicalText, baseline.CanonicalText, StringComparison.Ordinal))
                {
                    failures.Add("The protected link no longer matches its canonical baseline.");
                }
            }

            IList<ImportLinkRecord> sheetLinks = ManagedFrameRepository.GetImportLinksForSheet(document, sheetId);
            if (sheetLinks.Count < 2)
            {
                failures.Add("The active sheet needs at least two links for Phase 2 isolation validation.");
            }

            foreach (ImportLinkRecord link in sheetLinks)
            {
                if (!IsSourceStateConsistent(document, link))
                {
                    failures.Add("Persisted source/render state is inconsistent for link " + link.LinkGuid.ToString("D") + ".");
                }
            }

            string changingGuardPath = Phase1ArtifactWriter.GetPath(ChangingGuardFile);
            if (!File.Exists(changingGuardPath) ||
                !File.ReadAllText(changingGuardPath).Contains("\"result\": \"PASS\""))
            {
                failures.Add("The changing-during-read no-commit guard has not passed.");
            }

            string autoReflowPath = Phase1ArtifactWriter.GetPath("RWP_V11_Phase2_AutoReflow.last.txt");
            if (!File.Exists(autoReflowPath) || !File.ReadAllText(autoReflowPath).Contains("automatic reflow"))
            {
                failures.Add("Phase 2 automatic reflow evidence is missing.");
            }

            bool pass = failures.Count == 0;
            StringBuilder json = new StringBuilder();
            json.AppendLine("{");
            json.AppendLine("  \"contract\": \"RWP v1.1 Phase 2 Link Isolation\",");
            json.AppendLine("  \"executedUtc\": \"" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + "\",");
            json.AppendLine("  \"result\": \"" + (pass ? "PASS" : "FAIL") + "\",");
            json.AppendLine("  \"sheetId\": " + sheetId.Value.ToString(CultureInfo.InvariantCulture) + ",");
            json.AppendLine("  \"protectedLinkGuid\": \"" + baseline.LinkGuid.ToString("D") + "\",");
            json.AppendLine("  \"protectedBaselineSha256\": \"" + baseline.Sha256 + "\",");
            json.AppendLine("  \"verificationCount\": " + checks.Count.ToString(CultureInfo.InvariantCulture) + ",");
            json.AppendLine("  \"requiredOperations\": [" + String.Join(", ", required.Select(item => "\"" + item + "\"")) + "],");
            json.AppendLine("  \"failures\": [" + String.Join(", ", failures.Select(item => "\"" + EscapeJson(item) + "\"")) + "]");
            json.AppendLine("}");
            Phase1ArtifactWriter.Write(ResultFile, json.ToString());
            return json.ToString();
        }

        public static string RunChangingSourceGuard(Document document, ImportLinkRecord link)
        {
            LinkStateSnapshot before = LinkStateSnapshotService.Capture(document, link);
            string fixture = Phase1ArtifactWriter.GetPath("RWP_V11_Phase2_ChangingSourceFixture.docx");
            bool rejected = false;
            try
            {
                File.Copy(link.SourcePath, fixture, true);
                try
                {
                    new StableDocxSnapshotService().Capture(
                        fixture,
                        delegate { File.AppendAllText(fixture, "RWP changing-source guard"); });
                }
                catch (IOException)
                {
                    rejected = true;
                }
            }
            finally
            {
                try { if (File.Exists(fixture)) { File.Delete(fixture); } } catch { }
            }

            LinkStateSnapshot after = LinkStateSnapshotService.Capture(document, link);
            bool unchanged = String.Equals(before.CanonicalText, after.CanonicalText, StringComparison.Ordinal);
            bool pass = rejected && unchanged;
            string json =
                "{\n" +
                "  \"contract\": \"RWP v1.1 Phase 2 Changing Source Guard\",\n" +
                "  \"executedUtc\": \"" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + "\",\n" +
                "  \"result\": \"" + (pass ? "PASS" : "FAIL") + "\",\n" +
                "  \"linkGuid\": \"" + link.LinkGuid.ToString("D") + "\",\n" +
                "  \"changingReadRejected\": " + rejected.ToString().ToLowerInvariant() + ",\n" +
                "  \"authoritativeLinkStateByteIdentical\": " + unchanged.ToString().ToLowerInvariant() + ",\n" +
                "  \"beforeSha256\": \"" + before.Sha256 + "\",\n" +
                "  \"afterSha256\": \"" + after.Sha256 + "\"\n" +
                "}\n";
            Phase1ArtifactWriter.Write(ChangingGuardFile, json);
            return json;
        }

        private static bool IsSourceStateConsistent(Document document, ImportLinkRecord link)
        {
            try
            {
                LinkRenderStateRecord state = LinkRenderStateRepository.Get(document, link.LinkGuid);
                if (state == null || state.RenderBaselineKind != RenderBaselineKind.Successful)
                {
                    return false;
                }

                DocxSourceSnapshot snapshot = new DocxImportService().ReadSnapshot(link.SourcePath);
                return String.Equals(snapshot.SourceHash, link.SourceHash, StringComparison.OrdinalIgnoreCase) &&
                    String.Equals(link.SourceHash, state.LastRenderedSourceSha256, StringComparison.OrdinalIgnoreCase) &&
                    String.Equals(link.ParserVersion, state.LastRenderedParserVersion, StringComparison.Ordinal);
            }
            catch
            {
                return false;
            }
        }

        private static Phase2IsolationBaseline ReadBaseline()
        {
            string path = Phase1ArtifactWriter.GetPath(BaselineFile);
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("Capture the protected link baseline before verification.", path);
            }

            IDictionary<string, string> values = File.ReadAllLines(path)
                .Where(line => line.Contains("="))
                .Select(line => new { Index = line.IndexOf('='), Line = line })
                .ToDictionary(item => item.Line.Substring(0, item.Index), item => item.Line.Substring(item.Index + 1), StringComparer.Ordinal);
            Guid linkGuid;
            if (!values.ContainsKey("LinkGuid") || !Guid.TryParse(values["LinkGuid"], out linkGuid) ||
                !values.ContainsKey("Sha256") || !values.ContainsKey("CanonicalBase64"))
            {
                throw new InvalidDataException("The Phase 2 isolation baseline is malformed.");
            }

            return new Phase2IsolationBaseline
            {
                LinkGuid = linkGuid,
                Sha256 = values["Sha256"],
                CanonicalText = Encoding.UTF8.GetString(Convert.FromBase64String(values["CanonicalBase64"]))
            };
        }

        private static IList<Phase2IsolationCheck> ReadChecks()
        {
            IList<Phase2IsolationCheck> checks = new List<Phase2IsolationCheck>();
            string path = Phase1ArtifactWriter.GetPath(ChecksFile);
            if (!File.Exists(path))
            {
                return checks;
            }

            foreach (string line in File.ReadAllLines(path).Skip(1))
            {
                string[] fields = line.Split('\t');
                bool bytes;
                bool source;
                if (fields.Length == 6 && Boolean.TryParse(fields[4], out bytes) && Boolean.TryParse(fields[5], out source))
                {
                    checks.Add(new Phase2IsolationCheck
                    {
                        Operation = fields[0],
                        ExecutedUtc = fields[1],
                        BeforeSha256 = fields[2],
                        AfterSha256 = fields[3],
                        ByteIdentical = bytes,
                        SourceStateConsistent = source
                    });
                }
            }
            return checks;
        }

        private static string EscapeTsv(string value)
        {
            return (value ?? String.Empty).Replace("\t", " ").Replace("\r", " ").Replace("\n", " ");
        }

        private static string EscapeJson(string value)
        {
            return (value ?? String.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }
}
