using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using RevitWordImporter.Core;
using RevitWordImporter.Docx;

namespace RevitWordImporter.Revit
{
    internal sealed class SourceProbeResult
    {
        public string CanonicalPath { get; set; }
        public SourceAccessState Access { get; set; }
        public string Sha256 { get; set; }
        public string Detail { get; set; }
    }

    internal interface IManageLinksSourceProbe
    {
        SourceProbeResult Probe(string canonicalPath);
    }

    internal sealed class StableManageLinksSourceProbe : IManageLinksSourceProbe
    {
        public SourceProbeResult Probe(string canonicalPath)
        {
            try
            {
                StableDocxSnapshot snapshot = new StableDocxSnapshotService().Capture(canonicalPath);
                return new SourceProbeResult
                {
                    CanonicalPath = canonicalPath,
                    Access = SourceAccessState.Available,
                    Sha256 = snapshot.Sha256,
                    Detail = "Stable source snapshot captured."
                };
            }
            catch (FileNotFoundException exception)
            {
                return Failure(canonicalPath, SourceAccessState.Missing, exception.Message);
            }
            catch (DirectoryNotFoundException exception)
            {
                return Failure(canonicalPath, SourceAccessState.Missing, exception.Message);
            }
            catch (DocxSourceChangedException exception)
            {
                return Failure(canonicalPath, SourceAccessState.Changing, exception.Message);
            }
            catch (UnauthorizedAccessException exception)
            {
                return Failure(canonicalPath, SourceAccessState.Unreadable, exception.Message);
            }
            catch (IOException exception)
            {
                return Failure(canonicalPath, SourceAccessState.Unreadable, exception.Message);
            }
            catch (Exception exception)
            {
                return Failure(canonicalPath, SourceAccessState.Unreadable, exception.Message);
            }
        }

        private static SourceProbeResult Failure(string path, SourceAccessState state, string detail)
        {
            return new SourceProbeResult
            {
                CanonicalPath = path,
                Access = state,
                Sha256 = String.Empty,
                Detail = detail ?? String.Empty
            };
        }
    }

    internal sealed class ManageLinksFrameEntry
    {
        public Guid FrameGuid { get; set; }
        public long FrameId { get; set; }
        public string DraftingViewName { get; set; }
        public int FlowOrder { get; set; }
        public string Bounds { get; set; }
        public int GeneratedNoteCount { get; set; }
    }

    internal sealed class ManageLinksCatalogEntry
    {
        public Guid LinkGuid { get; set; }
        public long SheetId { get; set; }
        public string SheetNumber { get; set; }
        public string SheetName { get; set; }
        public string SourcePath { get; set; }
        public SourceAccessState SourceAccess { get; set; }
        public string SourceAccessDetail { get; set; }
        public string CurrentSourceSha256 { get; set; }
        public SourceFreshnessProjection SourceFreshness { get; set; }
        public CompatibilityProjection Compatibility { get; set; }
        public AssignmentProjection Assignment { get; set; }
        public string LastRefreshCheckUtc { get; set; }
        public string LastRefreshResult { get; set; }
        public string LastSuccessfulRenderUtc { get; set; }
        public string PresetName { get; set; }
        public string PresetReadError { get; set; }
        public bool ResolutionUnavailable { get; set; }
        public string FrameProblemSentence { get; set; }
        public int FrameCount { get; set; }
        public int GeneratedNoteCount { get; set; }
        public int OverflowParagraphCount { get; set; }
        public IList<ManageLinksFrameEntry> Frames { get; set; }
    }

    internal sealed class ManageLinksSheetGroup
    {
        public long SheetId { get; set; }
        public string SheetNumber { get; set; }
        public string SheetName { get; set; }
        public IList<ManageLinksCatalogEntry> Links { get; set; }
        public int UnassignedShellCount { get; set; }
        public int LegacyCleanupRequiredCount { get; set; }
    }

    internal sealed class ManageLinksSourceGroup
    {
        public string SourcePath { get; set; }
        public SourceAccessState SourceAccess { get; set; }
        public int ProbeCount { get; set; }
        public IList<ManageLinksCatalogEntry> Links { get; set; }
        public int SheetCount { get; set; }
    }

    internal sealed class ManageLinksCatalog
    {
        public string ExecutedUtc { get; set; }
        public bool IsWorkshared { get; set; }
        public bool MutationActionsEnabled { get; set; }
        public bool UpdateActionsEnabled { get; set; }
        internal string Banner { get; set; }
        public long ActiveSheetId { get; set; }
        public long BuildElapsedMilliseconds { get; set; }
        public int DistinctSourceCount { get; set; }
        public int SourceProbeExecutionCount { get; set; }
        public bool EachDistinctSourceProbedOnce { get; set; }
        public bool AxesConsistent { get; set; }
        public bool SameSheetTwoLinkCasePresent { get; set; }
        public bool SharedSourceAcrossSheetsPresent { get; set; }
        public IList<ManageLinksCatalogEntry> Links { get; set; }
        public IList<ManageLinksSheetGroup> Sheets { get; set; }
        public IList<ManageLinksSourceGroup> Sources { get; set; }
    }

    internal static class ManageLinksCatalogService
    {
        // Measure calls at the probe boundary so later duplicate probes are reported, not assumed away.
        // The current distinct-path loop produces a count of 1 for each source.
        private sealed class CountingManageLinksSourceProbe : IManageLinksSourceProbe
        {
            private readonly IManageLinksSourceProbe _inner;
            private readonly IDictionary<string, int> _probeCounts;

            public CountingManageLinksSourceProbe(IManageLinksSourceProbe inner)
            {
                _inner = inner;
                _probeCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            }

            public IDictionary<string, int> ProbeCounts
            {
                get { return _probeCounts; }
            }

            public SourceProbeResult Probe(string canonicalPath)
            {
                int count;
                _probeCounts.TryGetValue(canonicalPath, out count);
                _probeCounts[canonicalPath] = count + 1;
                return _inner.Probe(canonicalPath);
            }
        }

        public const string EvidenceFileName = "RWP_V11_Phase3_ManageLinks.last.json";

        public static ManageLinksCatalog Build(Document document)
        {
            return Build(document, new StableManageLinksSourceProbe());
        }

        internal static ManageLinksCatalog Build(Document document, IManageLinksSourceProbe sourceProbe)
        {
            if (document == null || sourceProbe == null)
            {
                throw new ArgumentException("A Revit document and source probe are required for the Manage Links catalog.");
            }

            CountingManageLinksSourceProbe countingSourceProbe = new CountingManageLinksSourceProbe(sourceProbe);
            sourceProbe = countingSourceProbe;
            Stopwatch stopwatch = Stopwatch.StartNew();
            IList<ImportLinkRecord> links = ManagedFrameRepository.GetImportLinks(document)
                .OrderBy(item => item.SheetId.Value)
                .ThenBy(item => LinkModelPolicies.CanonicalSourcePath(item.SourcePath), StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.LinkGuid)
                .ToList();
            IDictionary<string, SourceProbeResult> probes = new Dictionary<string, SourceProbeResult>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in links.Select(item => LinkModelPolicies.CanonicalSourcePath(item.SourcePath)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(item => item, StringComparer.OrdinalIgnoreCase))
            {
                probes[path] = sourceProbe.Probe(path);
            }

            IList<ManageLinksCatalogEntry> entries = new List<ManageLinksCatalogEntry>();
            foreach (ImportLinkRecord link in links)
            {
                string canonicalPath = LinkModelPolicies.CanonicalSourcePath(link.SourcePath);
                SourceProbeResult probe = probes[canonicalPath];
                IList<ManagedFrameRecord> frames = new List<ManagedFrameRecord>();
                bool resolutionUnavailable = false;
                string resolutionError = null;
                string frameProblemSentence = null;
                LinkRenderStateRecord state = null;
                RwpStylePreset style = null;
                string presetName;
                string presetReadError = null;
                bool readingStyle = false;
                try
                {
                    link.RequireResolved();
                    frames = ManagedFrameRepository.GetManagedFramesForLink(document, link.SheetId, link.LinkGuid);
                    state = LinkRenderStateRepository.Get(document, link.LinkGuid);
                    readingStyle = true;
                    style = RwpStyleRepository.GetOrDefault(document, link);
                    presetName = style.PresetName;
                }
                catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                catch (Exception exception)
                {
                    resolutionUnavailable = exception is LinkFramesUnresolvedException || ManagedFrameRepository.UsesLinkIndex(document, link);
                    // Without a link index, unreadable frames must not look like a link that has none.
                    if (!resolutionUnavailable && !readingStyle) throw;
                    resolutionError = exception.Message;
                    LinkFramesUnresolvedException problem = exception as LinkFramesUnresolvedException;
                    frameProblemSentence = problem == null ? null : problem.UserSentence;
                    presetName = resolutionUnavailable ? "Unavailable" : "Unavailable: " + exception.Message;
                    presetReadError = exception.Message;
                }

                IList<GeneratedTextNoteRecord> owned = GeneratedTextNoteMetadata.GetForLink(document, link.LinkGuid);
                string currentLayoutInput = String.Empty;
                string assignmentError = String.Empty;
                if (resolutionUnavailable) assignmentError = resolutionError;
                if (frames.Count > 0 && !resolutionUnavailable)
                {
                    try
                    {
                        currentLayoutInput = LayoutInputFingerprintService.Compute(document, link, frames, style, owned);
                    }
                    catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                    catch (Exception exception)
                    {
                        assignmentError = exception.Message;
                    }
                }

                SourceFreshnessProjection freshness = LinkFreshnessPolicies.ProjectSourceFreshness(
                    probe.Access,
                    probe.Sha256,
                    state == null ? String.Empty : state.LastRenderedSourceSha256);
                CompatibilityProjection compatibility = LinkFreshnessPolicies.ProjectCompatibility(
                    state == null ? String.Empty : state.RenderBaselineKind.ToString(),
                    state == null ? String.Empty : state.LastRenderedParserVersion,
                    state == null ? String.Empty : state.LastRenderedLayoutContractVersion,
                    DocxImportService.ParserVersion,
                    LinkRenderStateRepository.CurrentLayoutContractVersion);
                AssignmentProjection assignment = LinkFreshnessPolicies.ProjectAssignment(
                    frames.Count,
                    state == null ? String.Empty : state.LastRenderedLayoutInputSha256,
                    currentLayoutInput);
                if (!String.IsNullOrWhiteSpace(assignmentError))
                {
                    assignment.State = AssignmentLayoutState.LayoutChanged;
                    assignment.Reason = "Layout inputs could not be projected: " + assignmentError;
                }
                RefreshPlanDecision decision = LinkRefreshPlanner.Plan(
                    probe.Access,
                    freshness.State,
                    compatibility.State,
                    assignment.State);
                int overflowParagraphCount = decision.Action == RefreshPlanAction.Skip
                    ? GeneratedTextNoteMetadata.GetOverflowParagraphCount(owned)
                    : 0;

                ViewSheet sheet = document.GetElement(link.SheetId) as ViewSheet;
                entries.Add(new ManageLinksCatalogEntry
                {
                    LinkGuid = link.LinkGuid,
                    SheetId = link.SheetId.Value,
                    SheetNumber = sheet == null ? "<missing>" : sheet.SheetNumber,
                    SheetName = sheet == null ? "<missing>" : sheet.Name,
                    SourcePath = canonicalPath,
                    SourceAccess = probe.Access,
                    SourceAccessDetail = probe.Detail,
                    CurrentSourceSha256 = probe.Sha256 ?? String.Empty,
                    SourceFreshness = freshness,
                    Compatibility = compatibility,
                    Assignment = assignment,
                    LastRefreshCheckUtc = document.IsWorkshared ? null : state == null ? String.Empty : FormatTicks(state.LastRefreshCheckUtcTicks),
                    LastRefreshResult = document.IsWorkshared ? null : state == null ? "Legacy / render basis unknown" : (state.LastRefreshResultCode ?? String.Empty),
                    LastSuccessfulRenderUtc = state == null ? String.Empty : FormatTicks(state.LastSuccessfulRenderUtcTicks),
                    PresetName = presetName,
                    PresetReadError = presetReadError,
                    ResolutionUnavailable = resolutionUnavailable,
                    FrameProblemSentence = frameProblemSentence,
                    FrameCount = frames.Count,
                    GeneratedNoteCount = owned.Count,
                    OverflowParagraphCount = overflowParagraphCount,
                    Frames = frames.Select(item => ProjectFrame(document, item)).ToList()
                });
            }

            IList<ManageLinksSheetGroup> sheets = entries
                .GroupBy(item => item.SheetId)
                .OrderBy(group => group.Key)
                .Select(group => ProjectSheet(document, group.Key, group.ToList()))
                .ToList();
            IList<ManageLinksSourceGroup> sources = entries
                .GroupBy(item => item.SourcePath, StringComparer.OrdinalIgnoreCase)
                .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
                .Select(group => new ManageLinksSourceGroup
                {
                    SourcePath = group.Key,
                    SourceAccess = probes[group.Key].Access,
                    ProbeCount = countingSourceProbe.ProbeCounts[group.Key],
                    Links = group.OrderBy(item => item.SheetId).ThenBy(item => item.LinkGuid).ToList(),
                    SheetCount = group.Select(item => item.SheetId).Distinct().Count()
                })
                .ToList();

            stopwatch.Stop();
            int sheetAxisCount = sheets.Sum(item => item.Links.Count);
            int sourceAxisCount = sources.Sum(item => item.Links.Count);
            ViewSheet activeSheet = document.ActiveView as ViewSheet;
            bool mutations;
            bool updates;
            string banner = WorksharingSafetyGate.ManageLinksPermissions(document, out mutations, out updates);
            return new ManageLinksCatalog
            {
                ExecutedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                IsWorkshared = document.IsWorkshared,
                MutationActionsEnabled = mutations,
                UpdateActionsEnabled = updates,
                Banner = banner,
                ActiveSheetId = activeSheet == null ? -1L : activeSheet.Id.Value,
                BuildElapsedMilliseconds = stopwatch.ElapsedMilliseconds,
                DistinctSourceCount = probes.Count,
                SourceProbeExecutionCount = countingSourceProbe.ProbeCounts.Values.Sum(),
                EachDistinctSourceProbedOnce = countingSourceProbe.ProbeCounts.Count == probes.Count && countingSourceProbe.ProbeCounts.Values.All(item => item == 1),
                AxesConsistent = sheetAxisCount == entries.Count && sourceAxisCount == entries.Count &&
                    SameLinkSet(entries, sheets.SelectMany(item => item.Links)) && SameLinkSet(entries, sources.SelectMany(item => item.Links)),
                SameSheetTwoLinkCasePresent = sheets.Any(item => item.Links.Count >= 2),
                SharedSourceAcrossSheetsPresent = sources.Any(item => item.SheetCount >= 2),
                Links = entries,
                Sheets = sheets,
                Sources = sources
            };
        }

        public static string Export(ManageLinksCatalog catalog)
        {
            string json = ToJson(catalog);
            Phase1ArtifactWriter.Write(EvidenceFileName, json);
            if (catalog.IsWorkshared && !catalog.UpdateActionsEnabled)
            {
                string workshared =
                    "{\n" +
                    "  \"contract\": \"RWP v1.1 Phase 3 Workshared Read-only\",\n" +
                    "  \"executedUtc\": \"" + catalog.ExecutedUtc + "\",\n" +
                    "  \"result\": \"READ_ONLY\",\n" +
                    "  \"isWorkshared\": true,\n" +
                    "  \"catalogAvailable\": true,\n" +
                    "  \"mutationActionsEnabled\": " + catalog.MutationActionsEnabled.ToString().ToLowerInvariant() + ",\n" +
                    "  \"updateActionsEnabled\": " + catalog.UpdateActionsEnabled.ToString().ToLowerInvariant() + "\n" +
                    "}\n";
                Phase1ArtifactWriter.Write("RWP_V11_Phase3_WorksharedReadonly.last.json", workshared);
            }
            return Phase1ArtifactWriter.GetPath(EvidenceFileName);
        }

        public static string ToJson(ManageLinksCatalog catalog)
        {
            if (catalog == null)
            {
                throw new ArgumentNullException("catalog");
            }

            StringBuilder json = new StringBuilder();
            json.AppendLine("{");
            Property(json, 1, "contract", "RWP v1.1 Phase 3 Manage Links", true);
            Property(json, 1, "executedUtc", catalog.ExecutedUtc, true);
            Property(json, 1, "catalogResult", catalog.AxesConsistent && catalog.EachDistinctSourceProbedOnce ? "CONSISTENT" : "INCONSISTENT", true);
            Property(json, 1, "isWorkshared", catalog.IsWorkshared, true);
            Property(json, 1, "mutationActionsEnabled", catalog.MutationActionsEnabled, true);
            Property(json, 1, "updateActionsEnabled", catalog.UpdateActionsEnabled, true);
            Property(json, 1, "activeSheetId", catalog.ActiveSheetId, true);
            Property(json, 1, "buildElapsedMilliseconds", catalog.BuildElapsedMilliseconds, true);
            Property(json, 1, "linkCount", catalog.Links.Count, true);
            Property(json, 1, "sheetAxisLinkCount", catalog.Sheets.Sum(item => item.Links.Count), true);
            Property(json, 1, "sourceAxisLinkCount", catalog.Sources.Sum(item => item.Links.Count), true);
            Property(json, 1, "distinctSourceCount", catalog.DistinctSourceCount, true);
            Property(json, 1, "sourceProbeExecutionCount", catalog.SourceProbeExecutionCount, true);
            Property(json, 1, "eachDistinctSourceProbedOnce", catalog.EachDistinctSourceProbedOnce, true);
            Property(json, 1, "axesConsistent", catalog.AxesConsistent, true);
            Property(json, 1, "sameSheetTwoLinkCasePresent", catalog.SameSheetTwoLinkCasePresent, true);
            Property(json, 1, "sharedSourceAcrossSheetsPresent", catalog.SharedSourceAcrossSheetsPresent, true);

            json.AppendLine("  \"links\": [");
            for (int index = 0; index < catalog.Links.Count; index++)
            {
                AppendLink(json, catalog.Links[index], catalog.IsWorkshared, 2, index + 1 < catalog.Links.Count);
            }
            json.AppendLine("  ],");

            json.AppendLine("  \"sheetAxis\": [");
            for (int index = 0; index < catalog.Sheets.Count; index++)
            {
                ManageLinksSheetGroup sheet = catalog.Sheets[index];
                json.AppendLine("    {");
                Property(json, 3, "sheetId", sheet.SheetId, true);
                Property(json, 3, "sheetNumber", sheet.SheetNumber, true);
                Property(json, 3, "sheetName", sheet.SheetName, true);
                Property(json, 3, "linkCount", sheet.Links.Count, true);
                Property(json, 3, "unassignedShellCount", sheet.UnassignedShellCount, true);
                Property(json, 3, "legacyCleanupRequiredCount", sheet.LegacyCleanupRequiredCount, true);
                StringArray(json, 3, "linkGuids", sheet.Links.Select(item => item.LinkGuid.ToString("D")), false);
                json.Append("    }").AppendLine(index + 1 < catalog.Sheets.Count ? "," : String.Empty);
            }
            json.AppendLine("  ],");

            json.AppendLine("  \"sourceAxis\": [");
            for (int index = 0; index < catalog.Sources.Count; index++)
            {
                ManageLinksSourceGroup source = catalog.Sources[index];
                json.AppendLine("    {");
                Property(json, 3, "sourcePath", source.SourcePath, true);
                Property(json, 3, "sourceAccess", source.SourceAccess.ToString(), true);
                Property(json, 3, "probeCount", source.ProbeCount, true);
                Property(json, 3, "linkCount", source.Links.Count, true);
                Property(json, 3, "sheetCount", source.SheetCount, true);
                StringArray(json, 3, "linkGuids", source.Links.Select(item => item.LinkGuid.ToString("D")), true);
                StringArray(json, 3, "sheets", source.Links.Select(item => item.SheetNumber + " - " + item.SheetName).Distinct(), false);
                json.Append("    }").AppendLine(index + 1 < catalog.Sources.Count ? "," : String.Empty);
            }
            json.AppendLine("  ]");
            json.AppendLine("}");
            return json.ToString();
        }

        private static ManageLinksFrameEntry ProjectFrame(Document document, ManagedFrameRecord frame)
        {
            View view = document.GetElement(frame.DraftingViewId) as View;
            FamilyInstance instance = document.GetElement(frame.FrameId) as FamilyInstance;
            Parameter width = instance == null ? null : instance.LookupParameter(FrameContract.WidthParameter);
            Parameter height = instance == null ? null : instance.LookupParameter(FrameContract.HeightParameter);
            string bounds = width == null || height == null
                ? "missing"
                : width.AsDouble().ToString("R", CultureInfo.InvariantCulture) + " x " + height.AsDouble().ToString("R", CultureInfo.InvariantCulture) + " ft";
            return new ManageLinksFrameEntry
            {
                FrameGuid = frame.FrameGuid,
                FrameId = frame.FrameId.Value,
                DraftingViewName = view == null ? "<missing>" : view.Name,
                FlowOrder = frame.FlowOrder,
                Bounds = bounds,
                GeneratedNoteCount = GeneratedTextNoteMetadata.CountForFrame(document, frame.FrameGuid)
            };
        }

        private static ManageLinksSheetGroup ProjectSheet(Document document, long sheetId, IList<ManageLinksCatalogEntry> links)
        {
            ViewSheet sheet = document.GetElement(new ElementId(sheetId)) as ViewSheet;
            IList<ManagedFrameAssetRecord> assets = ManagedFrameRepository.GetFrameAssetsForSheet(document, new ElementId(sheetId));
            return new ManageLinksSheetGroup
            {
                SheetId = sheetId,
                SheetNumber = sheet == null ? "<missing>" : sheet.SheetNumber,
                SheetName = sheet == null ? "<missing>" : sheet.Name,
                Links = links.OrderBy(item => item.SourcePath, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.LinkGuid).ToList(),
                UnassignedShellCount = assets.Count(item => item.Kind == ManagedFrameAssignmentKind.UnassignedShell),
                LegacyCleanupRequiredCount = assets.Count(item => item.Kind == ManagedFrameAssignmentKind.LegacyProbePresent)
            };
        }

        private static bool SameLinkSet(IEnumerable<ManageLinksCatalogEntry> expected, IEnumerable<ManageLinksCatalogEntry> actual)
        {
            string[] left = expected.Select(item => item.LinkGuid.ToString("D")).OrderBy(item => item, StringComparer.Ordinal).ToArray();
            string[] right = actual.Select(item => item.LinkGuid.ToString("D")).OrderBy(item => item, StringComparer.Ordinal).ToArray();
            return left.SequenceEqual(right);
        }

        private static string FormatTicks(long ticks)
        {
            if (ticks <= 0)
            {
                return String.Empty;
            }
            try
            {
                return new DateTime(ticks, DateTimeKind.Utc).ToString("o", CultureInfo.InvariantCulture);
            }
            catch
            {
                return "Invalid ticks: " + ticks.ToString(CultureInfo.InvariantCulture);
            }
        }

        private static void AppendLink(StringBuilder json, ManageLinksCatalogEntry link, bool shared, int indent, bool comma)
        {
            string pad = new string(' ', indent * 2);
            json.AppendLine(pad + "{");
            Property(json, indent + 1, "linkGuid", link.LinkGuid.ToString("D"), true);
            Property(json, indent + 1, "sheetId", link.SheetId, true);
            Property(json, indent + 1, "sheetNumber", link.SheetNumber, true);
            Property(json, indent + 1, "sheetName", link.SheetName, true);
            Property(json, indent + 1, "sourcePath", link.SourcePath, true);
            Property(json, indent + 1, "sourceAccess", link.SourceAccess.ToString(), true);
            Property(json, indent + 1, "sourceAccessDetail", link.SourceAccessDetail, true);
            Property(json, indent + 1, "currentSourceSha256", link.CurrentSourceSha256, true);
            Property(json, indent + 1, "sourceShaFreshness", link.SourceFreshness.DisplayName, true);
            Property(json, indent + 1, "sourceShaFreshnessEvaluated", link.SourceFreshness.Evaluated, true);
            Property(json, indent + 1, "sourceShaFreshnessReason", link.SourceFreshness.Reason, true);
            Property(json, indent + 1, "renderCompatibility", link.Compatibility.State.ToString(), true);
            Property(json, indent + 1, "renderCompatibilityReason", link.Compatibility.Reason, true);
            Property(json, indent + 1, "assignmentLayout", link.ResolutionUnavailable ? "Unavailable" : link.Assignment.State.ToString(), true);
            Property(json, indent + 1, "assignmentLayoutReason", link.Assignment.Reason, true);
            if (!shared)
            {
                Property(json, indent + 1, "lastRefreshCheckUtc", link.LastRefreshCheckUtc, true);
                Property(json, indent + 1, "lastRefreshResult", link.LastRefreshResult, true);
            }
            Property(json, indent + 1, "lastSuccessfulRenderUtc", link.LastSuccessfulRenderUtc, true);
            Property(json, indent + 1, "presetName", link.PresetName, true);
            Property(json, indent + 1, "frameCount", link.FrameCount, true);
            Property(json, indent + 1, "generatedNoteCount", link.GeneratedNoteCount, true);
            if (link.OverflowParagraphCount > 0)
            {
                Property(json, indent + 1, "overflowParagraphCount", link.OverflowParagraphCount, true);
            }
            json.AppendLine(new string(' ', (indent + 1) * 2) + "\"frames\": [");
            for (int index = 0; index < link.Frames.Count; index++)
            {
                ManageLinksFrameEntry frame = link.Frames[index];
                string framePad = new string(' ', (indent + 2) * 2);
                json.AppendLine(framePad + "{");
                Property(json, indent + 3, "frameGuid", frame.FrameGuid.ToString("D"), true);
                Property(json, indent + 3, "frameId", frame.FrameId, true);
                Property(json, indent + 3, "draftingViewName", frame.DraftingViewName, true);
                Property(json, indent + 3, "flowOrder", frame.FlowOrder, true);
                Property(json, indent + 3, "bounds", frame.Bounds, true);
                Property(json, indent + 3, "generatedNoteCount", frame.GeneratedNoteCount, false);
                json.Append(framePad + "}").AppendLine(index + 1 < link.Frames.Count ? "," : String.Empty);
            }
            json.AppendLine(new string(' ', (indent + 1) * 2) + "]");
            json.Append(pad + "}").AppendLine(comma ? "," : String.Empty);
        }

        private static void Property(StringBuilder json, int indent, string name, string value, bool comma)
        {
            json.Append(new string(' ', indent * 2)).Append('"').Append(EvidenceJson.Escape(name)).Append("\": \"")
                .Append(EvidenceJson.Escape(value)).Append('"').AppendLine(comma ? "," : String.Empty);
        }

        private static void Property(StringBuilder json, int indent, string name, bool value, bool comma)
        {
            json.Append(new string(' ', indent * 2)).Append('"').Append(EvidenceJson.Escape(name)).Append("\": ")
                .Append(value ? "true" : "false").AppendLine(comma ? "," : String.Empty);
        }

        private static void Property(StringBuilder json, int indent, string name, long value, bool comma)
        {
            json.Append(new string(' ', indent * 2)).Append('"').Append(EvidenceJson.Escape(name)).Append("\": ")
                .Append(value.ToString(CultureInfo.InvariantCulture)).AppendLine(comma ? "," : String.Empty);
        }

        private static void StringArray(StringBuilder json, int indent, string name, IEnumerable<string> values, bool comma)
        {
            json.Append(new string(' ', indent * 2)).Append('"').Append(EvidenceJson.Escape(name)).Append("\": [")
                .Append(String.Join(", ", values.Select(item => "\"" + EvidenceJson.Escape(item) + "\"")))
                .Append(']').AppendLine(comma ? "," : String.Empty);
        }

    }
}
