using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.UI;
using RevitWordImporter.Core;
using RevitWordImporter.Docx;
using RevitWordImporter.Revit;

// The same-name stand-ins below replace product types whose real
// implementations need Revit or the DOCX parser.  Each exposes only the members
// the real FrameReflowUpdater and LinkLifecycleService use, a test control per
// outcome (success, ordinary exception, typed fatal) and call counters.  They
// hold no product control code, constants, state words, GUIDs or messages.
// Where a stand-in stands for a native read it records an access on the
// Document first, so a poisoned document rejects it.

namespace RwpB01EvidenceTests
{
    // Names the stand-ins write to the shared call log, owned here with them.
    internal static class StandInCall
    {
        public const string SnapshotRead = "snapshot.read";
        public const string Validate = "renderer.validate";
        public const string Render = "renderer.render";
        public const string RenderComplete = "renderer.complete";
        public const string GeometryRestore = "geometry.restore";
        public const string GeometryReadBack = "geometry.readback";
        public const string Fingerprint = "fingerprint.compute";
        public const string BaselineMark = "baseline.mark";
    }
}

namespace RevitWordImporter.Docx
{
    // The real parser is not compiled into this harness; only DocxModels is.
    // Reading a snapshot never touches the Revit document, so a fault here is
    // always an ordinary exception.
    internal sealed class DocxImportService
    {
        // A test-only value.  It is not the product's parser version and no
        // test compares against the product's value.
        public const string ParserVersion = "test-only-parser-version";

        private static readonly IList<string> ReadPaths = new List<string>();

        public static Exception FaultForTests { get; set; }

        // Null applies the fault to every path.
        public static string FaultPathForTests { get; set; }

        public static IList<string> ReadPathsForTests
        {
            get { return new List<string>(ReadPaths); }
        }

        public static string SourceHashFor(string sourcePath)
        {
            return "test-source-hash:" + sourcePath;
        }

        public static void ResetForTests()
        {
            ReadPaths.Clear();
            FaultForTests = null;
            FaultPathForTests = null;
        }

        public DocxSourceSnapshot ReadSnapshot(string sourcePath)
        {
            ReadPaths.Add(sourcePath);
            Autodesk.Revit.DB.SyntheticCallLog.Add(RwpB01EvidenceTests.StandInCall.SnapshotRead);
            if (FaultForTests != null &&
                (FaultPathForTests == null ||
                    String.Equals(FaultPathForTests, sourcePath, StringComparison.Ordinal)))
            {
                throw FaultForTests;
            }

            return new DocxSourceSnapshot
            {
                SourcePath = sourcePath,
                SourceHash = SourceHashFor(sourcePath),
                ReadResult = new DocxReadResult()
            };
        }
    }

    internal sealed class DocxSourceSnapshot
    {
        public string BuildReport() { return "test preview"; }
        public DocxSourceSnapshot Preview { get { return this; } }
        public string UserWarnings { get { return String.Empty; } }
        public string UserDetails { get { return String.Empty; } }
        public string SourcePath { get; set; }
        public string SourceHash { get; set; }
        public DocxReadResult ReadResult { get; set; }
    }
}

namespace RevitWordImporter.Revit
{
    internal static class RwpFontAvailability
    {
        public static bool IsInstalled(string name) { return true; }
        public static IList<string> GetInstalledFonts(out bool available) { throw new NotSupportedException(); }
    }

    internal static class FrameFamilyFactory
    {
        internal static int LoadCalls;
        public static FamilySymbol EnsureLoaded(Document document, out string error, ImportLinkRecord link)
        {
            LoadCalls++;
            error = null;
            return new FamilySymbol(document, 9120, new Family(document, 9121));
        }
        public static void WritePlacementDiagnostic(string detail) { SyntheticCallLog.Add(detail); }
    }

    internal sealed class NativeLayoutResult
    {
        public int FrameCount { get; set; }
        public int PlacedParagraphCount { get; set; }
        public int SourceParagraphCount { get; set; }
        public string StylePresetName { get; set; }
        public string BuildAnchorCsv() { return String.Empty; }
        public int OverflowParagraphCount { get; set; }

        public string BuildReport()
        {
            return "test layout report";
        }
    }

    // Stands for the three Regenerate sites of the real renderer.  Render makes
    // RegenerateCallsInRenderForTests calls on the Document, and the Document's
    // own script decides which of them fails, so a test can place the fatal
    // failure at the first, second or third call.  Which real renderer site a
    // call position stands for is only a label in the test.
    internal sealed class NativeLayoutRenderer
    {
        public string DiagnosticTrace { get { return String.Empty; } }
        public static Exception ValidateFaultForTests { get; set; }

        public static Exception RenderFaultForTests { get; set; }

        public static int RegenerateCallsInRenderForTests { get; set; }

        public static Action<Document> RenderObserverForTests { get; set; }

        public static Func<Guid, int> OverflowForTests { get; set; }

        public static int ValidateCountForTests { get; private set; }

        public static int RenderCountForTests { get; private set; }

        public static ImportLinkRecord LastLinkForTests { get; private set; }

        public static IList<ManagedFrameRecord> LastFramesForTests { get; private set; }

        public static RwpStylePreset LastStyleForTests { get; private set; }

        public static void ResetForTests()
        {
            ValidateFaultForTests = null;
            RenderFaultForTests = null;
            RegenerateCallsInRenderForTests = 0;
            RenderObserverForTests = null;
            OverflowForTests = null;
            ValidateCountForTests = 0;
            RenderCountForTests = 0;
            LastLinkForTests = null;
            LastFramesForTests = null;
            LastStyleForTests = null;
        }

        public void Validate(
            Document document,
            ImportLinkRecord link,
            IList<ManagedFrameRecord> frameRecords,
            DocxReadResult source,
            RwpStylePreset style)
        {
            ValidateCountForTests++;
            SyntheticCallLog.Add(RwpB01EvidenceTests.StandInCall.Validate);
            document.RecordNativeAccess("NativeLayoutRenderer.Validate");
            if (ValidateFaultForTests != null)
            {
                document.RaiseForTests(ValidateFaultForTests);
            }
        }

        public NativeLayoutResult Render(
            Document document,
            ImportLinkRecord link,
            IList<ManagedFrameRecord> frameRecords,
            DocxReadResult source,
            RwpStylePreset style)
        {
            RenderCountForTests++;
            SyntheticCallLog.Add(RwpB01EvidenceTests.StandInCall.Render);
            document.RecordNativeAccess("NativeLayoutRenderer.Render");
            LastLinkForTests = link;
            LastFramesForTests = frameRecords;
            LastStyleForTests = style;
            if (RenderObserverForTests != null)
            {
                RenderObserverForTests(document);
            }

            for (int call = 0; call < RegenerateCallsInRenderForTests; call++)
            {
                document.Regenerate();
            }

            if (RenderFaultForTests != null)
            {
                document.RaiseForTests(RenderFaultForTests);
            }

            SyntheticCallLog.Add(RwpB01EvidenceTests.StandInCall.RenderComplete);
            return new NativeLayoutResult
            {
                OverflowParagraphCount = OverflowForTests == null ? 0 : OverflowForTests(link.LinkGuid)
            };
        }
    }

    internal sealed class FrameGeometryRestoreResult
    {
        public int FrameCount { get; set; }
        public int FailureCount { get; set; }
        public string Detail { get; set; }

        // Settable instead of derived: the restore stand-in decides it, and a
        // result the updater builds itself for a failed recovery stays
        // incomplete by default.
        public bool IsComplete { get; set; }

        public string BuildSummary()
        {
            return "test restore summary: frames=" + FrameCount +
                "; failures=" + FailureCount +
                "; detail=" + (Detail ?? String.Empty);
        }
    }

    internal static class FrameSuccessfulGeometryRepository
    {
        public const string RestoreDetail = "test restore detail";

        public static Exception FaultForTests { get; set; }

        public static bool IncompleteForTests { get; set; }

        public static Exception ReadBackFaultForTests { get; set; }

        public static int RestoreCountForTests { get; private set; }

        public static Guid LastLinkGuidForTests { get; private set; }

        public static FrameGeometryRestoreResult LastRestoreResultForTests { get; private set; }

        public static FrameGeometryRestoreResult LastReadBackResultForTests { get; private set; }

        public static int ReadBackRegenerateCountForTests { get; private set; }

        public static int ReadBackCommitCountForTests { get; private set; }

        public static int ReadBackCountForTests { get; private set; }

        public static void ResetForTests()
        {
            FaultForTests = null;
            IncompleteForTests = false;
            ReadBackFaultForTests = null;
            RestoreCountForTests = 0;
            LastLinkGuidForTests = Guid.Empty;
            LastRestoreResultForTests = null;
            LastReadBackResultForTests = null;
            ReadBackRegenerateCountForTests = 0;
            ReadBackCommitCountForTests = 0;
            ReadBackCountForTests = 0;
        }

        public static FrameGeometryRestoreResult Restore(
            Document document,
            Guid linkGuid,
            IList<ManagedFrameRecord> frames)
        {
            RestoreCountForTests++;
            LastLinkGuidForTests = linkGuid;
            SyntheticCallLog.Add(RwpB01EvidenceTests.StandInCall.GeometryRestore);
            document.RecordNativeAccess("FrameSuccessfulGeometryRepository.Restore");
            if (FaultForTests != null)
            {
                document.RaiseForTests(FaultForTests);
            }

            LastRestoreResultForTests = new FrameGeometryRestoreResult
            {
                FrameCount = frames == null ? 0 : frames.Count,
                FailureCount = IncompleteForTests ? 1 : 0,
                Detail = RestoreDetail,
                IsComplete = !IncompleteForTests
            };
            return LastRestoreResultForTests;
        }

        public static void VerifyRestoredGeometry(
            Document document,
            Guid linkGuid,
            IList<ManagedFrameRecord> frames,
            FrameGeometryRestoreResult result)
        {
            ReadBackCountForTests++;
            LastReadBackResultForTests = result;
            ReadBackRegenerateCountForTests = document.RegenerateCallCountForTests;
            ReadBackCommitCountForTests = SubTransaction.CommitCountForTests;
            SyntheticCallLog.Add(RwpB01EvidenceTests.StandInCall.GeometryReadBack);
            document.RecordNativeAccess("FrameSuccessfulGeometryRepository.VerifyRestoredGeometry");
            if (ReadBackFaultForTests != null)
            {
                result.FailureCount++;
                result.IsComplete = false;
                result.Detail = (result.Detail ?? String.Empty) + "; synthetic read-back failure: " +
                    ReadBackFaultForTests.Message;
            }
        }
    }

    // RwpStylePreset is the real type; the preset comes from its own factory so
    // no style constant is copied here.
    internal static class RwpStyleRepository
    {
        public static void Upsert(Document document, RwpStylePreset style) { document.RecordNativeAccess("Style.Upsert"); }
        public static RwpStylePreset GetOrDefault(Document document, ImportLinkRecord link)
        {
            return GetOrDefault(document, link.LinkGuid);
        }

        public static RwpStylePreset GetOrDefault(Document document, Guid linkGuid)
        {
            return RwpStylePreset.CreateDefault(document, linkGuid);
        }

        // Only the real LinkLifecycleService calls this; the stand-in has no
        // stored presets, so there is never anything left behind.
        public static bool Delete(Document document, Guid linkGuid)
        {
            document.RecordNativeAccess("RwpStyleRepository.Delete");
            return true;
        }
    }

    internal static class LinkRenderStateRepository
    {
        public static void EnsureForImport(Document document, Guid linkGuid, bool created)
        {
            document.RecordNativeAccess("EnsureForImport");
        }
        private static readonly IList<KeyValuePair<Guid, string>> RefreshChecks =
            new List<KeyValuePair<Guid, string>>();

        public static Exception RecordRefreshCheckFaultForTests { get; set; }
        public static Exception MarkSuccessfulFaultForTests { get; set; }

        public static int MarkSuccessfulCountForTests { get; private set; }

        public static ImportLinkRecord LastSuccessfulLinkForTests { get; private set; }

        public static Document LastSuccessfulDocumentForTests { get; private set; }

        public static string LastSuccessfulFingerprintForTests { get; private set; }

        // The refresh-check records Refresh wrote, in order, as link and code.
        public static IList<KeyValuePair<Guid, string>> RefreshChecksForTests
        {
            get { return new List<KeyValuePair<Guid, string>>(RefreshChecks); }
        }

        public static void ResetForTests()
        {
            MarkSuccessfulCountForTests = 0;
            LastSuccessfulLinkForTests = null;
            LastSuccessfulDocumentForTests = null;
            LastSuccessfulFingerprintForTests = null;
            RefreshChecks.Clear();
            RecordRefreshCheckFaultForTests = null;
            MarkSuccessfulFaultForTests = null;
        }

        public static void RecordRefreshCheck(Document document, Guid linkGuid, string code)
        {
            document.RecordNativeAccess("LinkRenderStateRepository.RecordRefreshCheck");
            if (RecordRefreshCheckFaultForTests != null) { document.RaiseForTests(RecordRefreshCheckFaultForTests); }
            RefreshChecks.Add(new KeyValuePair<Guid, string>(linkGuid, code));
        }

        public static void MarkSuccessful(Document document, ImportLinkRecord link, string layoutInputSha256)
        {
            MarkSuccessfulCountForTests++;
            LastSuccessfulLinkForTests = link;
            LastSuccessfulDocumentForTests = document;
            LastSuccessfulFingerprintForTests = layoutInputSha256;
            SyntheticCallLog.Add(RwpB01EvidenceTests.StandInCall.BaselineMark);
            document.RecordNativeAccess("LinkRenderStateRepository.MarkSuccessful");
            if (MarkSuccessfulFaultForTests != null) { document.RaiseForTests(MarkSuccessfulFaultForTests); }
        }

        public static void MarkNoFrames(Document document, Guid linkGuid)
        {
            document.RecordNativeAccess("LinkRenderStateRepository.MarkNoFrames");
        }
    }

    internal static class LayoutInputFingerprintService
    {
        public static int ComputeCountForTests { get; private set; }

        public static IList<ManagedFrameRecord> LastFramesForTests { get; private set; }

        public static Document LastDocumentForTests { get; private set; }

        public static ImportLinkRecord LastLinkForTests { get; private set; }

        public static RwpStylePreset LastStyleForTests { get; private set; }

        public static string LastFingerprintForTests { get; private set; }

        public static void ResetForTests()
        {
            ComputeCountForTests = 0;
            LastFramesForTests = null;
            LastDocumentForTests = null;
            LastLinkForTests = null;
            LastStyleForTests = null;
            LastFingerprintForTests = null;
        }

        public static string Compute(
            Document document,
            ImportLinkRecord link,
            IEnumerable<ManagedFrameRecord> frames,
            RwpStylePreset style)
        {
            ComputeCountForTests++;
            LastFramesForTests = frames as IList<ManagedFrameRecord>;
            LastDocumentForTests = document;
            LastLinkForTests = link;
            LastStyleForTests = style;
            SyntheticCallLog.Add(RwpB01EvidenceTests.StandInCall.Fingerprint);
            document.RecordNativeAccess("LayoutInputFingerprintService.Compute");
            LastFingerprintForTests = link.SourcePath;
            return LastFingerprintForTests;
        }
    }

    internal static class FrameLinkMetadata
    {
        private static readonly IDictionary<FamilyInstance, Guid> Bindings =
            new Dictionary<FamilyInstance, Guid>();

        public static void BindForTests(FamilyInstance frame, Guid linkGuid)
        {
            Bindings[frame] = linkGuid;
        }

        public static void ResetForTests()
        {
            Bindings.Clear();
        }

        public static bool TryGetLinkGuid(FamilyInstance frame, out Guid linkGuid)
        {
            frame.NativeAccess("FrameLinkMetadata.TryGetLinkGuid");
            return Bindings.TryGetValue(frame, out linkGuid);
        }

        public static void Clear(FamilyInstance frame)
        {
            frame.NativeAccess("FrameLinkMetadata.Clear");
            Bindings.Remove(frame);
        }
    }

    // No test frame carries an old single-note association; the legacy
    // text-note reflow path is compiled but not exercised.
    internal static class FrameMetadata
    {
        public static bool TryGetAssociatedTextNoteId(FamilyInstance frame, out ElementId textNoteId)
        {
            frame.NativeAccess("FrameMetadata.TryGetAssociatedTextNoteId");
            textNoteId = null;
            return false;
        }

        public static void Attach(FamilyInstance frame, ElementId textNoteId)
        {
            frame.NativeAccess("FrameMetadata.Attach");
        }
    }
}

namespace RwpB01EvidenceTests
{
    // RF cases for the real FrameReflowUpdater.Execute.  The updater, the
    // evidence session, the receipt repository, the journal and the gate are
    // the production sources; the Revit API, the DOCX parser, the renderer and
    // the other collaborators are the stubs and stand-ins above.
    //
    // Limits that apply to every case:
    //  * A synthetic RegenerationFailedException and a poisoned stub Document
    //    model the API rule that a failed regeneration forbids reading the
    //    document.  No native Revit document is corrupted and no native
    //    Regenerate failure is reproduced.
    //  * The renderer is a stand-in.  The three real renderer sites are
    //    represented only by the position of the failing Regenerate call inside
    //    Render; the updater cannot tell them apart.
    //  * "Interval one" is the time from the fatal failure until Execute hands
    //    it back to the caller.  "Interval two" begins when a test clears the
    //    poison to assume that Revit has returned control and a later callback
    //    may read the API.  That assumption is not evidence that a native
    //    document recovered.
    internal static class FrameReflowFailureTests
    {
        private const string OldSourceHash = "test-old-source-hash";

        private static int _nextElementId = 60000;

        // BL01: successful reflow uses the real baseline entry, preserving the
        // snapshot values, call order, and exact frame list supplied by reflow.
        internal static void TestSuccessfulReflowRecordsBaselineThroughRealEntry()
        {
            Scenario scenario = NewScenario(1, false);
            LinkFixture link = scenario.Links[0];

            Exception thrown = ExecuteAndCapture(scenario);

            Program.Assert(thrown == null, "BL01: the reflow unexpectedly failed: " + thrown);
            Program.Assert(link.Link.SourceHash == DocxImportService.SourceHashFor(link.Link.SourcePath) &&
                link.Link.ParserVersion == DocxImportService.ParserVersion &&
                link.Link.LastRefreshUtcTicks > 0,
                "BL01: the link did not receive the snapshot hash, parser version, and refresh time");
            List<string> calls = SyntheticCallLog.Snapshot();
            int upsert = calls.IndexOf(SyntheticCallLog.LinkUpsert);
            int fingerprint = calls.IndexOf(StandInCall.Fingerprint);
            int baseline = calls.IndexOf(StandInCall.BaselineMark);
            Program.Assert(upsert >= 0 && fingerprint > upsert && baseline > fingerprint,
                "BL01: successful baseline calls were not ordered upsert, fingerprint, mark: " +
                String.Join(" > ", calls));
            Program.Assert(Object.ReferenceEquals(
                ManagedFrameRepository.LastFramesForLinkForTests,
                LayoutInputFingerprintService.LastFramesForTests),
                "BL01: the fingerprint did not receive the frame list returned to the caller");
            Program.Assert(Object.ReferenceEquals(link.Link, LinkRenderStateRepository.LastSuccessfulLinkForTests),
                "BL01: the baseline was recorded for a different link record");
        }

        private sealed class LinkFixture
        {
            public Guid LinkGuid { get; set; }
            public ImportLinkRecord Link { get; set; }
            public ManagedFrameRecord Frame { get; set; }
            public FamilyInstance FrameElement { get; set; }
            public DataStorage Storage { get; set; }
        }

        private sealed class Scenario
        {
            public Scenario()
            {
                Links = new List<LinkFixture>();
            }

            public Document Document { get; set; }
            public OperationEvidenceSession Session { get; set; }
            public IList<LinkFixture> Links { get; private set; }
            public FrameReflowUpdater Updater { get; set; }
        }

        internal static void TestWarningsAreNotPostedOnSuccess()
        {
            Scenario scenario = NewScenario(1, false);

            Exception thrown = ExecuteAndCapture(scenario);

            Program.Assert(thrown == null, "B29 success: the reflow unexpectedly failed: " + thrown);
            Program.Assert(scenario.Document.PostedFailuresForTests.Count == 0,
                "B29 success: a failure warning was posted for a successful reflow");
        }

        internal static void TestRestoredWarningUsesTheLinkFrameIds()
        {
            Scenario scenario = NewScenario(1, false);
            NativeLayoutRenderer.RenderFaultForTests = NewOrdinary("B29 restored warning");

            Exception thrown = ExecuteAndCapture(scenario);

            Program.Assert(thrown == null, "B29 restored warning: the failure escaped Execute: " + thrown);
            IList<FailureMessage> posted = scenario.Document.PostedFailuresForTests;
            Program.Assert(posted.Count == 1 && posted[0].FailureDefinitionId.Equals(GetFailureId("RestoredFailureId")),
                "B29 restored warning: the restored definition was not posted exactly once");
            Program.Assert(posted[0].FailingElements.Count == 1 &&
                posted[0].FailingElements[0] == scenario.Links[0].Frame.FrameId,
                "B29 restored warning: the warning did not select the failed link's frame");
        }

        internal static void TestIncompleteRestoreWarningIsPosted()
        {
            Scenario scenario = NewScenario(1, false);
            NativeLayoutRenderer.RenderFaultForTests = NewOrdinary("B29 incomplete warning");
            FrameSuccessfulGeometryRepository.IncompleteForTests = true;

            Exception thrown = ExecuteAndCapture(scenario);

            Program.Assert(thrown == null, "B29 incomplete warning: the failure escaped Execute: " + thrown);
            IList<FailureMessage> posted = scenario.Document.PostedFailuresForTests;
            Program.Assert(posted.Count == 1 && posted[0].FailureDefinitionId.Equals(
                GetFailureId("IncompleteRestoreFailureId")),
                "B29 incomplete warning: the incomplete-restore definition was not posted exactly once");
            Program.Assert(posted[0].FailingElements.Count == 1 &&
                posted[0].FailingElements[0] == scenario.Links[0].Frame.FrameId,
                "B29 incomplete warning: the warning did not select the failed link's frame");
        }

        internal static void TestNoWarningWhenCleanupStopsRemainingLinks()
        {
            Scenario scenario = NewScenario(1, false);
            NativeLayoutRenderer.RenderFaultForTests = NewOrdinary("B29 unresolved cleanup");
            SubTransaction.ScriptCommitStatusesForTests(TransactionStatus.Pending);

            Exception thrown = ExecuteAndCapture(scenario);

            Program.Assert(thrown == null, "B29 unresolved cleanup: the failure escaped Execute: " + thrown);
            Program.Assert(scenario.Document.PostedFailuresForTests.Count == 0,
                "B29 unresolved cleanup: a warning was posted before cleanup was confirmed");
        }

        internal static void TestNoWarningOrDocumentAccessAfterFatalRegeneration()
        {
            Scenario scenario = NewScenario(1, false);
            NativeLayoutRenderer.RenderFaultForTests = NewFatal("B29 fatal regeneration");

            Exception thrown = ExecuteAndCapture(scenario);

            Program.Assert(thrown is Autodesk.Revit.Exceptions.RegenerationFailedException,
                "B29 fatal: the regeneration failure did not reach the caller");
            Program.Assert(scenario.Document.PostedFailuresForTests.Count == 0 &&
                Document.PoisonAccessCountForTests == 0,
                "B29 fatal: a warning or document access followed the fatal regeneration failure");
        }

        internal static void TestConstructorDoesNotRegisterExistingFailureIds()
        {
            Scenario scenario = NewScenario(0, false);
            FailureDefinitionRegistry registry =
                Autodesk.Revit.ApplicationServices.Application.GetFailureDefinitionRegistry();
            int registrationCount = registry.RegistrationCountForTests;

            new FrameReflowUpdater(new AddInId(Guid.NewGuid()));

            Program.Assert(registrationCount == 3 && registry.RegistrationCountForTests == registrationCount,
                "B29 registration: an updater constructor registered definitions that already existed");
        }

        internal static void TestNoWarningWhenFailureDefinitionIsNotRegistered()
        {
            Scenario scenario = NewScenario(1, false);
            FailureDefinitionRegistry registry =
                Autodesk.Revit.ApplicationServices.Application.GetFailureDefinitionRegistry();
            registry.RemoveForTests(GetFailureId("RestoredFailureId"));
            registry.RemoveForTests(GetFailureId("IncompleteRestoreFailureId"));
            NativeLayoutRenderer.RenderFaultForTests = NewOrdinary("B29 missing warning definition");

            Exception thrown = ExecuteAndCapture(scenario);

            Program.Assert(thrown == null, "B29 missing definition: the failure escaped Execute: " + thrown);
            Program.Assert(scenario.Document.PostedFailuresForTests.Count == 0,
                "B29 missing definition: a failure was posted without a registered definition");
        }

        internal static void TestNamedFrameRestoredWarning()
        {
            Scenario scenario = NewScenario(1, false);
            IList<ManagedFrameRecord> frames = AddFramesForLink(scenario, scenario.Links[0], 2);
            FrameShapeUnreadableException problem = new FrameShapeUnreadableException(
                frames[1].FrameId.Value,
                "GENERAL NOTES - RF14");
            NativeLayoutRenderer.ValidateFaultForTests = problem;

            Exception thrown = ExecuteAndCapture(scenario);

            Program.Assert(thrown == null, "RF14 validation: the failure escaped Execute: " + thrown);
            AssertNamedWarning(scenario, frames, problem, false, "RF14 validation");
            string evidence = ReadFailureText(scenario.Links[0], false);
            Program.Assert(evidence.Contains(problem.FrameElementId.ToString()) &&
                evidence.Contains(problem.DraftingViewName),
                "RF14 validation: failure evidence omitted the frame id or view name");

            scenario = NewScenario(1, false);
            frames = AddFramesForLink(scenario, scenario.Links[0], 2);
            problem = new FrameShapeUnreadableException(frames[1].FrameId.Value, "GENERAL NOTES - RF14");
            NativeLayoutRenderer.RenderFaultForTests = problem;
            thrown = ExecuteAndCapture(scenario);
            Program.Assert(thrown == null, "RF14 drawing: the failure escaped Execute: " + thrown);
            AssertNamedWarning(scenario, frames, problem, false, "RF14 drawing");
        }

        internal static void TestNamedFrameIncompleteWarning()
        {
            Scenario scenario = NewScenario(1, false);
            IList<ManagedFrameRecord> frames = AddFramesForLink(scenario, scenario.Links[0], 2);
            NativeLayoutRenderer.ValidateFaultForTests = new FrameShapeUnreadableException(
                frames[1].FrameId.Value,
                "GENERAL NOTES - RF15");
            FrameSuccessfulGeometryRepository.IncompleteForTests = true;

            Exception thrown = ExecuteAndCapture(scenario);

            Program.Assert(thrown == null, "RF15: the failure escaped Execute: " + thrown);
            AssertNamedWarning(scenario, frames, null, true, "RF15");
            Program.Assert(FrameSuccessfulGeometryRepository.LastRestoreResultForTests.FailureCount > 0,
                "RF15: the incomplete restore result was not retained");

            scenario = NewScenario(1, false);
            NativeLayoutRenderer.ValidateFaultForTests = new FrameShapeUnreadableException(
                scenario.Links[0].Frame.FrameId.Value,
                "GENERAL NOTES - RF15 single");
            FrameSuccessfulGeometryRepository.IncompleteForTests = true;
            thrown = ExecuteAndCapture(scenario);
            Program.Assert(thrown == null, "RF15 single frame: the failure escaped Execute: " + thrown);
            Program.Assert(scenario.Document.PostedFailuresForTests.Count == 1 &&
                scenario.Document.PostedFailuresForTests[0].AdditionalElements.Count == 0,
                "RF15 single frame: the additional element list was not empty");
        }

        internal static void TestUnnamedOrForeignFrameWarning()
        {
            Scenario scenario = NewScenario(1, false);
            IList<ManagedFrameRecord> frames = AddFramesForLink(scenario, scenario.Links[0], 2);
            NativeLayoutRenderer.ValidateFaultForTests = NewOrdinary("RF16 unnamed");
            Exception thrown = ExecuteAndCapture(scenario);
            Program.Assert(thrown == null, "RF16 ordinary: the failure escaped Execute: " + thrown);
            AssertAllFramesFailing(scenario, frames, "RF16 ordinary");

            scenario = NewScenario(1, false);
            frames = AddFramesForLink(scenario, scenario.Links[0], 2);
            NativeLayoutRenderer.ValidateFaultForTests = new FrameShapeUnreadableException(
                Int64.MaxValue,
                "GENERAL NOTES - RF16 foreign");
            thrown = ExecuteAndCapture(scenario);
            Program.Assert(thrown == null, "RF16 foreign: the failure escaped Execute: " + thrown);
            AssertAllFramesFailing(scenario, frames, "RF16 foreign");
        }

        internal static void TestRegisteredReflowWording()
        {
            FailureDefinitionRegistry registry =
                Autodesk.Revit.ApplicationServices.Application.GetFailureDefinitionRegistry();
            FailureDefinitionId restoredId = GetFailureId("RestoredFailureId");
            FailureDefinitionId incompleteId = GetFailureId("IncompleteRestoreFailureId");
            FailureDefinitionAccessor restored = registry.FindFailureDefinition(restoredId);
            FailureDefinitionAccessor incomplete = registry.FindFailureDefinition(incompleteId);
            Program.Assert(restored != null && restored.Definition.Severity == FailureSeverity.Warning &&
                restored.Definition.Message == "Word Importer couldn't update the text to match the frame. The frame is back to its previous size.",
                "RF17 restored definition has different wording or severity");
            Program.Assert(incomplete != null && incomplete.Definition.Severity == FailureSeverity.Warning &&
                incomplete.Definition.Message == "Word Importer couldn't update the text to match the frame. Some frames may not be back to their previous size. Check the frames and their text on the sheet before you continue.",
                "RF17 incomplete definition has different wording or severity");

            int registrationCount = registry.RegistrationCountForTests;
            new FrameReflowUpdater(new AddInId(Guid.NewGuid()));
            Program.Assert(registry.RegistrationCountForTests == registrationCount,
                "RF17 registered definitions were registered again");
        }

        private static Scenario NewSharedScenario()
        {
            Scenario scenario = NewScenario(1, true);
            Transaction.DuringCommitForTests = null;
            scenario.Document.SharedForTests = true;
            scenario.Document.SetPathNameForTests(@"C:\local\Project_rf.rvt");
            return scenario;
        }

        // One change by the user: the updater runs, then Revit may report what became of the transaction.
        private static void AssertReminder(Scenario scenario, int expected, UndoOperation? outcome, string label)
        {
            Document document = scenario.Document;
            int before = document.PostedFailuresForTests.Count;
            Exception thrown = ExecuteAndCapture(scenario);
            Program.Assert(thrown == null, label + " escaped: " + thrown);
            var posted = document.PostedFailuresForTests.Skip(before).ToList();
            Program.Assert(posted.Count == expected && posted.All(item => item.FailureDefinitionId.Equals(GetFailureId("UpdateReminderId")) &&
                item.FailingElements.Single() == scenario.Links[0].FrameElement.IdForTests && item.AdditionalElements.Count == 0),
                label + ": expected " + expected + " reminders, got " + posted.Count);
            Program.Assert(document.WritesForTests == 0 && SubTransaction.CreatedCountForTests == 0 && TaskDialog.ShowCountForTests == 0 &&
                DocxImportService.ReadPathsForTests.Count == 0 && scenario.Links[0].Storage.WriteCount == 0 &&
                scenario.Session.PendingCount == 0 && FrameSuccessfulGeometryRepository.RestoreCountForTests == 0,
                label + ": the reminder changed the model or read Word");
            if (outcome.HasValue) Report(scenario, outcome.Value, scenario.Links[0].FrameElement.IdForTests);
        }

        private static void Report(Scenario scenario, UndoOperation outcome, ElementId changed)
        {
            scenario.Session.ObserveDocumentChanged(scenario.Document, outcome, new List<ElementId> { changed });
        }

        internal static void TestReminderIsShownOnce()
        {
            Scenario scenario = NewSharedScenario();
            FailureDefinition definition = Autodesk.Revit.ApplicationServices.Application.GetFailureDefinitionRegistry()
                .FindFailureDefinition(GetFailureId("UpdateReminderId")).Definition;
            Program.Assert(definition.Severity == FailureSeverity.Warning && definition.Message ==
                "In a workshared model, text doesn't follow the frame. When you finish changing the frame, use Update Word Text.",
                "Reminder wording or severity");
            AssertReminder(scenario, 1, UndoOperation.TransactionCommitted, "first change");
            AssertReminder(scenario, 0, UndoOperation.TransactionCommitted, "second change");
            Report(scenario, UndoOperation.TransactionUndone, scenario.Links[0].FrameElement.IdForTests);
            Report(scenario, UndoOperation.TransactionRedone, scenario.Links[0].FrameElement.IdForTests);
            AssertReminder(scenario, 0, null, "after undo and redo");

            Scenario other = new Scenario { Session = scenario.Session, Updater = scenario.Updater, Document = new Document("rf-user", "RF other") };
            other.Document.SharedForTests = true;
            other.Document.SetPathNameForTests(@"C:\local\Other_rf.rvt");
            other.Links.Add(AddLink(other.Document));
            AssertReminder(other, 1, UndoOperation.TransactionCommitted, "second document");
            AssertReminder(other, 0, null, "second document again");

            scenario.Session.OnDocumentClosing(scenario.Document);
            scenario.Session.OnDocumentClosed(scenario.Document, RevitAPIEventStatus.Cancelled);
            AssertReminder(scenario, 0, null, "after a cancelled close");
            scenario.Session.OnDocumentClosing(scenario.Document);
            scenario.Session.OnDocumentClosed(scenario.Document, RevitAPIEventStatus.Succeeded);
            AssertReminder(other, 0, null, "other document after the close");
            AssertReminder(scenario, 1, null, "opened again");
        }

        internal static void TestCancelledReminderIsShownAgain()
        {
            foreach (UndoOperation? outcome in new UndoOperation?[] { null, UndoOperation.TransactionRolledBack,
                UndoOperation.TransactionGroupRolledBack, UndoOperation.TransactionUndone, UndoOperation.TransactionRedone })
            {
                Scenario scenario = NewSharedScenario();
                AssertReminder(scenario, 1, outcome, "cancelled " + outcome);
                if (!outcome.HasValue) Report(scenario, UndoOperation.TransactionCommitted, new ElementId(NextElementId()));
                AssertReminder(scenario, 1, UndoOperation.TransactionCommitted, "after " + outcome);
                AssertReminder(scenario, 0, null, "saved after " + outcome);
            }
            Scenario silent = NewSharedScenario();
            AssertReminder(silent, 1, null, "cancelled before Update Word Text");
            using (Transaction transaction = new Transaction(silent.Document, "Word Importer: test"))
            {
                Transaction.DuringCommitForTests = () => Report(silent, UndoOperation.TransactionCommitted,
                    silent.Links[0].FrameElement.IdForTests);
                TransactionCommit.Observe(transaction);
                Transaction.DuringCommitForTests = null;
            }
            AssertReminder(silent, 1, null, "cancelled without a report");
            AssertReminder(silent, 1, UndoOperation.TransactionCommitted, "changed again");
            AssertReminder(silent, 0, null, "saved");
        }

        internal static void TestReminderIsNotShown()
        {
            Scenario scenario = NewSharedScenario();
            ElementId frame = scenario.Links[0].FrameElement.IdForTests;
            scenario.Document.SetPathNameForTests(Document.CentralFile);
            AssertReminder(scenario, 0, null, "central file");
            scenario.Document.SetPathNameForTests(@"C:\local\Project_rf.rvt");
            ManagedFrameRepository.CopiesForTests.Add(frame);
            AssertReminder(scenario, 0, null, "copied frame");
            ManagedFrameRepository.CopiesForTests.Clear();
            scenario.Updater.Execute(new UpdaterData(scenario.Document, new List<ElementId> { scenario.Links[0].Storage.Id }));
            Program.Assert(scenario.Document.PostedFailuresForTests.Count == 0, "another element");
            using (Transaction transaction = new Transaction(scenario.Document, "Word Importer: test"))
            {
                Transaction.DuringCommitForTests = () => AssertReminder(scenario, 0, null, "Word Importer's own change");
                TransactionCommit.Observe(transaction);
                Transaction.DuringCommitForTests = () => { throw NewOrdinary("commit"); };
                try { TransactionCommit.Observe(transaction); }
                catch (Exception) { }
                Transaction.DuringCommitForTests = null;
            }
            AssertReminder(scenario, 1, UndoOperation.TransactionCommitted, "the user's change afterwards");

            Scenario standalone = NewScenario(1, true);
            Program.Assert(ExecuteAndCapture(standalone) == null && standalone.Document.PostedFailuresForTests.Count == 0 &&
                DocxImportService.ReadPathsForTests.Count == 1, "The standalone updater changed.");
        }

        internal static void TestReminderIsNotShownForCentralChanges()
        {
            // Reload Latest, then a synchronization that reloads inside itself.
            foreach (int depth in new[] { 1, 2 })
            {
                Scenario scenario = NewSharedScenario();
                string label = "central update " + depth;
                for (int index = 0; index < depth; index++) scenario.Session.CentralUpdateStarted();
                AssertReminder(scenario, 0, UndoOperation.TransactionCommitted, label + " arriving");
                // Losing the evidence windows forgets every document, but the update is still running.
                scenario.Session.InvalidateAllWindows("test");
                AssertReminder(scenario, 0, UndoOperation.TransactionCommitted, label + " after the documents are forgotten");
                for (int index = 1; index < depth; index++)
                {
                    scenario.Session.CentralUpdateEnded();
                    AssertReminder(scenario, 0, UndoOperation.TransactionCommitted, label + " still arriving");
                }
                scenario.Session.CentralUpdateEnded();
                AssertReminder(scenario, 1, UndoOperation.TransactionCommitted, label + " the user's first change");
                AssertReminder(scenario, 0, null, label + " the user's second change");

                scenario.Session.CentralUpdateStarted();
                scenario.Session.CentralUpdateEnded();
                AssertReminder(scenario, 0, null, label + " later, after the reminder");
            }

            Scenario cancelled = NewSharedScenario();
            AssertReminder(cancelled, 1, null, "cancelled before the reload");
            cancelled.Session.CentralUpdateStarted();
            cancelled.Session.CentralUpdateEnded();
            // Revit doesn't promise to report the arriving change before the reload ends.
            Report(cancelled, UndoOperation.TransactionCommitted, cancelled.Links[0].FrameElement.IdForTests);
            AssertReminder(cancelled, 1, null, "changed again after the reload");

            Scenario unmatched = NewSharedScenario();
            unmatched.Session.CentralUpdateEnded();
            unmatched.Session.CentralUpdateStarted();
            AssertReminder(unmatched, 0, null, "arriving after an end without a start");
        }

        internal static void TestFailedReminderIsShownLater()
        {
            Scenario scenario = NewSharedScenario();
            scenario.Document.PostFailureFaultForTests = NewOrdinary("post");
            AssertReminder(scenario, 0, UndoOperation.TransactionCommitted, "refused by Revit");
            Program.Assert(File.ReadAllText(Phase1ArtifactWriter.GetPath("RWP_Phase4_AutoReflow.last-error.txt"))
                .Contains("Word Importer could not show the update reminder."), "The failed reminder left no record.");
            scenario.Document.PostFailureFaultForTests = null;
            AssertReminder(scenario, 1, null, "accepted later");

            scenario = NewSharedScenario();
            FailureDefinitionRegistry registry = Autodesk.Revit.ApplicationServices.Application.GetFailureDefinitionRegistry();
            registry.RemoveForTests(GetFailureId("UpdateReminderId"));
            AssertReminder(scenario, 0, UndoOperation.TransactionCommitted, "not registered");
            new FrameReflowUpdater(new AddInId(Guid.NewGuid()));
            AssertReminder(scenario, 1, null, "registered later");
        }

        internal static void TestMissingLinkWithSession()
        {
            string label = "RF18 missing link with session";
            Scenario scenario = NewScenario(1, true);
            LinkFixture link = scenario.Links[0];
            Program.Assert(ManagedFrameRepository.DeleteImportLink(scenario.Document, link.LinkGuid),
                label + ": the link record was not removed");

            Exception thrown = ExecuteAndCapture(scenario);

            Program.Assert(thrown == null, label + ": the failure escaped Execute: " + thrown);
            AssertFailedJournal(link,
                "The linked RWP DOCX record no longer exists.",
                "No matching link record was found. Frame geometry restore was not attempted.",
                label);
            Program.Assert(scenario.Session.PendingCount == 0 && link.Storage.WriteCount == 0 &&
                ManagedFrameRepository.UpsertImportLinkCountForTests == 0,
                label + ": evidence stayed pending or a receipt was written");
            Program.Assert(SubTransaction.CreatedCountForTests == 0 &&
                FrameSuccessfulGeometryRepository.RestoreCountForTests == 0 &&
                scenario.Document.PostedFailuresForTests.Count == 0 && TaskDialog.ShowCountForTests == 0,
                label + ": a transaction, restore, warning, or dialog was produced");
            Program.Assert(DocxImportService.ReadPathsForTests.Count == 0 &&
                NativeLayoutRenderer.ValidateCountForTests == 0 && NativeLayoutRenderer.RenderCountForTests == 0 &&
                ManagedFrameRepository.LastFramesForLinkForTests == null,
                label + ": processing continued beyond the missing record");
            AssertReentryKeyReleased(label);
        }

        internal static void TestMissingLinkWithoutSession()
        {
            string label = "RF19 missing link without session";
            Scenario scenario = NewScenario(1, false);
            LinkFixture link = scenario.Links[0];
            Program.Assert(ManagedFrameRepository.DeleteImportLink(scenario.Document, link.LinkGuid),
                label + ": the link record was not removed");

            Exception thrown = ExecuteAndCapture(scenario);

            Program.Assert(thrown == null, label + ": the failure escaped Execute: " + thrown);
            string report = ReadFailureText(link, false);
            string[] reportLines = report.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            Program.Assert(report.Contains("The linked RWP DOCX record no longer exists.") &&
                reportLines.Any(line => String.Equals(
                    line,
                    "Result: No matching link record was found. Frame geometry restore was not attempted.",
                    StringComparison.Ordinal)) &&
                reportLines.Any(line => String.Equals(
                    line,
                    "Frame geometry restore: ",
                    StringComparison.Ordinal)) &&
                !report.Contains("RESTORED:") && !report.Contains("RESTORE INCOMPLETE:"),
                label + ": the report did not describe the missing record without a restore result");
            Program.Assert(SubTransaction.CreatedCountForTests == 0 &&
                FrameSuccessfulGeometryRepository.RestoreCountForTests == 0 &&
                scenario.Document.PostedFailuresForTests.Count == 0 && TaskDialog.ShowCountForTests == 0 &&
                NativeLayoutRenderer.RenderCountForTests == 0 && DocxImportService.ReadPathsForTests.Count == 0 &&
                ManagedFrameRepository.LastFramesForLinkForTests == null,
                label + ": work was attempted after the missing record");

            int readsBeforeRetry = ManagedFrameRepository.GetImportLinksCountForTests;
            thrown = ExecuteAndCapture(scenario);
            Program.Assert(thrown == null && ManagedFrameRepository.GetImportLinksCountForTests - readsBeforeRetry == 1,
                label + ": the same frame could not be processed again after the re-entry key was released");
            AssertReentryKeyReleased(label);
        }

        internal static void TestMissingLinkAllowsNextLink()
        {
            foreach (bool withSession in new[] { true, false })
            {
                bool observedMissingBeforeNormal = false;
                for (int missingIndex = 0; missingIndex < 2 && !observedMissingBeforeNormal; missingIndex++)
                {
                    string label = "RF20 missing link then normal " + (withSession ? "with session" : "without session");
                    Scenario scenario = NewScenario(2, withSession);
                    LinkFixture missing = scenario.Links[missingIndex];
                    LinkFixture normal = scenario.Links[1 - missingIndex];
                    Program.Assert(ManagedFrameRepository.DeleteImportLink(scenario.Document, missing.LinkGuid),
                        label + ": the selected link record was not removed");
                    int startingCount = ManagedFrameRepository.GetImportLinksCountForTests;
                    int renderReadDifference = -1;
                    NativeLayoutRenderer.RenderObserverForTests = delegate(Document observed)
                    {
                        renderReadDifference = ManagedFrameRepository.GetImportLinksCountForTests - startingCount;
                    };

                    Exception thrown;
                    try
                    {
                        thrown = ExecuteAndCapture(scenario);
                    }
                    finally
                    {
                        NativeLayoutRenderer.RenderObserverForTests = null;
                    }

                    Program.Assert(thrown == null, label + ": the failure escaped Execute: " + thrown);
                    if (renderReadDifference == 2)
                    {
                        observedMissingBeforeNormal = true;
                        Program.Assert(DocxImportService.ReadPathsForTests.Count == 1 &&
                            NativeLayoutRenderer.ValidateCountForTests == 1 &&
                            NativeLayoutRenderer.RenderCountForTests == 1 &&
                            LinkRenderStateRepository.MarkSuccessfulCountForTests == 1 &&
                            LinkRenderStateRepository.LastSuccessfulLinkForTests.LinkGuid == normal.LinkGuid,
                            label + ": the normal link did not finish its snapshot, validation, render, and baseline");
                        Program.Assert(FrameSuccessfulGeometryRepository.RestoreCountForTests == 0 &&
                            SubTransaction.CreatedCountForTests == (withSession ? 2 : 1) &&
                            scenario.Document.PostedFailuresForTests.Count == 0,
                            label + ": only the normal link may create a render subtransaction; no restore or warning is expected");
                        if (withSession)
                        {
                            AssertFailedJournal(missing,
                                "The linked RWP DOCX record no longer exists.",
                                "No matching link record was found. Frame geometry restore was not attempted.",
                                label);
                            Program.Assert(scenario.Session.PendingCount == 1 &&
                                scenario.Session.GetPendingAttempts(scenario.Document).Single().LinkGuid == normal.LinkGuid &&
                                normal.Storage.WriteCount == 1 && missing.Storage.WriteCount == 0,
                                label + ": evidence or receipt ownership did not stay with the normal link");
                        }
                        else
                        {
                            string failurePath = Phase1ArtifactWriter.GetPath("RWP_Phase4_AutoReflow.last-error.txt");
                            string successPath = Phase1ArtifactWriter.GetPath("RWP_Phase4_AutoReflow.last.txt");
                            Program.Assert(File.ReadAllText(failurePath).Contains(missing.LinkGuid.ToString("D")) &&
                                File.ReadAllText(successPath).Contains(normal.LinkGuid.ToString("D")),
                                label + ": the failure and success reports do not identify their separate links");
                        }

                        AssertReentryKeyReleased(label);
                    }
                }

                Program.Assert(observedMissingBeforeNormal,
                    "RF20 could not observe a missing link before the normal link for " +
                    (withSession ? "a session" : "no session"));
            }
        }

        internal static void TestLinkListFaultIsNotMissing()
        {
            string label = "RF21 link list fault is not missing";
            Scenario scenario = NewScenario(1, false);
            Exception listFault = new InvalidOperationException("The linked RWP DOCX record no longer exists.");
            ManagedFrameRepository.GetImportLinksFaultForTests = listFault;

            Exception thrown = ExecuteAndCapture(scenario);

            Program.Assert(thrown == null, label + ": the ordinary list fault escaped Execute: " + thrown);
            string report = ReadFailureText(scenario.Links[0], false);
            Program.Assert(FrameSuccessfulGeometryRepository.RestoreCountForTests == 1 &&
                report.Contains("Frame geometry restore:") &&
                !report.Contains("No matching link record was found. Frame geometry restore was not attempted."),
                label + ": an exception while listing links was classified as a missing record");
            AssertReentryKeyReleased(label);

            scenario = NewScenario(1, false);
            Exception fatal = NewFatal(label + " fatal");
            ManagedFrameRepository.GetImportLinksFaultForTests = fatal;
            thrown = ExecuteAndCapture(scenario);
            AssertSameException(thrown, fatal, label + ": fatal list fault");
            Program.Assert(SubTransaction.CreatedCountForTests == 0 &&
                FrameSuccessfulGeometryRepository.RestoreCountForTests == 0 &&
                scenario.Document.PostedFailuresForTests.Count == 0 && TaskDialog.ShowCountForTests == 0 &&
                DocxImportService.ReadPathsForTests.Count == 0 && NativeLayoutRenderer.RenderCountForTests == 0,
                label + ": the fatal list fault continued into processing or recovery");
            AssertNoDocumentAccessAfterFatal(scenario.Document, label + " fatal");
            AssertReentryKeyReleased(label + " fatal");
        }

        private static IList<ManagedFrameRecord> AddFramesForLink(
            Scenario scenario,
            LinkFixture link,
            int count)
        {
            IList<ManagedFrameRecord> frames = new List<ManagedFrameRecord> { link.Frame };
            for (int index = 0; index < count; index++)
            {
                int frameElementId = NextElementId();
                ManagedFrameRecord frame = new ManagedFrameRecord
                {
                    FrameGuid = Guid.NewGuid(),
                    FrameId = new ElementId(frameElementId),
                    FlowOrder = index + 1,
                    RequiredViewScale = 1
                };
                FamilyInstance frameElement = new FamilyInstance(scenario.Document, frameElementId);
                scenario.Document.AddElementForTests(frameElement);
                FrameLinkMetadata.BindForTests(frameElement, link.LinkGuid);
                ManagedFrameRepository.AddManagedFrameForTests(scenario.Document, link.LinkGuid, frame);
                frames.Add(frame);
            }

            return frames;
        }

        private static void AssertNamedWarning(
            Scenario scenario,
            IList<ManagedFrameRecord> frames,
            FrameShapeUnreadableException problem,
            bool incomplete,
            string label)
        {
            IList<FailureMessage> posted = scenario.Document.PostedFailuresForTests;
            string idField = incomplete ? "IncompleteRestoreFailureId" : "RestoredFailureId";
            Program.Assert(FrameSuccessfulGeometryRepository.LastRestoreResultForTests.FrameCount == frames.Count &&
                FrameSuccessfulGeometryRepository.LastReadBackResultForTests == FrameSuccessfulGeometryRepository.LastRestoreResultForTests,
                label + ": all frames were not restored and read back");
            Program.Assert(posted.Count == 1 && posted[0].FailureDefinitionId.Equals(GetFailureId(idField)),
                label + ": the expected warning was not posted once");
            Program.Assert(posted[0].FailingElements.Count == 1 &&
                posted[0].FailingElements[0].Value == frames[1].FrameId.Value,
                label + ": the warning did not identify only the frame that caused the failure");
            Program.Assert(posted[0].AdditionalElements.Count == 2 &&
                posted[0].AdditionalElements[0].Value == frames[0].FrameId.Value &&
                posted[0].AdditionalElements[1].Value == frames[2].FrameId.Value,
                label + ": additional frame ids were not preserved in source order");
            if (problem != null)
            {
                string evidence = ReadFailureText(scenario.Links[0], false);
                Program.Assert(evidence.Contains(problem.FrameElementId.ToString()) &&
                    evidence.Contains(problem.DraftingViewName),
                    label + ": failure evidence omitted the frame id or view name");
            }
        }

        private static void AssertAllFramesFailing(
            Scenario scenario,
            IList<ManagedFrameRecord> frames,
            string label)
        {
            IList<FailureMessage> posted = scenario.Document.PostedFailuresForTests;
            Program.Assert(posted.Count == 1 && posted[0].FailingElements.Count == frames.Count &&
                posted[0].AdditionalElements.Count == 0,
                label + ": the fallback did not attach all frames only as failing elements");
            for (int index = 0; index < frames.Count; index++)
            {
                Program.Assert(posted[0].FailingElements[index].Value == frames[index].FrameId.Value,
                    label + ": the fallback changed frame order");
            }
        }

        private static FailureDefinitionId GetFailureId(string fieldName)
        {
            FieldInfo field = typeof(FrameReflowUpdater).GetField(
                fieldName,
                BindingFlags.NonPublic | BindingFlags.Static);
            Program.Assert(field != null, "B29 test could not find updater failure id field " + fieldName);
            return (FailureDefinitionId)field.GetValue(null);
        }

        // RF01: the fatal failure comes out of Render (three call positions) or
        // out of validation, with and without an evidence session.
        internal static void TestRenderFatalReachesRevitWithoutDocumentAccess()
        {
            AssertPoisonModelRejectsAndCountsEveryAccess();

            string[] positions =
            {
                "first Regenerate call (body measurement)",
                "second Regenerate call (description label)",
                "third Regenerate call (empty paragraph measurement)"
            };
            for (int position = 0; position < positions.Length; position++)
            {
                foreach (bool withSession in new[] { true, false })
                {
                    string label = "RF01 render fatal at the " + positions[position] +
                        (withSession ? " with a session" : " without a session");
                    Scenario scenario = NewScenario(1, withSession);
                    Exception fatal = NewFatal(label);
                    NativeLayoutRenderer.RegenerateCallsInRenderForTests = position + 1;
                    Exception[] script = new Exception[position + 1];
                    script[position] = fatal;
                    scenario.Document.ScriptRegenerateForTests(script);

                    Exception thrown = ExecuteAndCapture(scenario);

                    AssertSameException(thrown, fatal, label);
                    AssertStoppedAtFatal(scenario, label);
                    Program.Assert(scenario.Document.RegenerateCallCountForTests == position + 1,
                        label + ": Regenerate was called again after the fatal failure");
                    Program.Assert(SubTransaction.CreatedCountForTests == 1 &&
                        SubTransaction.CommitCountForTests == 0,
                        label + ": a second subtransaction was opened or one was committed");
                    Program.Assert(SubTransaction.RollBackCountForTests == 1 &&
                        SubTransaction.RollBackAfterPoisonCountForTests == 1,
                        label + ": the owned render subtransaction was not abandoned exactly once");
                    Program.Assert(FrameSuccessfulGeometryRepository.RestoreCountForTests == 0,
                        label + ": ordinary geometry recovery ran after a fatal failure");
                    if (withSession)
                    {
                        Program.Assert(scenario.Session.PendingCount == 1,
                            label + ": fatal handling finalized or dropped the registered attempt");
                    }
                }
            }

            // Validation runs before the render subtransaction exists, so only
            // the outer typed catch can keep this fatal out of ordinary recovery.
            foreach (bool withSession in new[] { true, false })
            {
                string label = "RF01 validation-stage fatal" +
                    (withSession ? " with a session" : " without a session");
                Scenario scenario = NewScenario(1, withSession);
                Exception fatal = NewFatal(label);
                NativeLayoutRenderer.ValidateFaultForTests = fatal;

                Exception thrown = ExecuteAndCapture(scenario);

                AssertSameException(thrown, fatal, label);
                AssertStoppedAtFatal(scenario, label);
                Program.Assert(SubTransaction.CreatedCountForTests == 0 &&
                    SubTransaction.RollBackCountForTests == 0,
                    label + ": a subtransaction was involved before the render stage");
                Program.Assert(NativeLayoutRenderer.RenderCountForTests == 0 &&
                    FrameSuccessfulGeometryRepository.RestoreCountForTests == 0,
                    label + ": rendering or ordinary recovery ran after a fatal failure");
            }
        }

        // RF02: an ordinary render failure starts the geometry recovery, and the
        // recovery's own Regenerate fails fatally.
        internal static void TestRecoveryFatalIsNotConvertedToRestoreResult()
        {
            foreach (bool withSession in new[] { true, false })
            {
                string label = "RF02 recovery fatal" +
                    (withSession ? " with a session" : " without a session");
                Scenario scenario = NewScenario(1, withSession);
                Exception fatal = NewFatal(label);
                NativeLayoutRenderer.RenderFaultForTests = NewOrdinary(label);
                // Render makes no Regenerate call here, so the first one is the
                // recovery's.
                scenario.Document.ScriptRegenerateForTests(fatal);

                Exception thrown = ExecuteAndCapture(scenario);

                AssertSameException(thrown, fatal, label);
                AssertStoppedAtFatal(scenario, label);
                Program.Assert(FrameSuccessfulGeometryRepository.RestoreCountForTests == 1 &&
                    scenario.Document.RegenerateCallCountForTests == 1,
                    label + ": the recovery did not reach the failing Regenerate exactly once");
                Program.Assert(SubTransaction.CreatedCountForTests == 2 &&
                    SubTransaction.CommitCountForTests == 0,
                    label + ": the recovery subtransaction was committed or a third was opened");
                Program.Assert(SubTransaction.RollBackCountForTests == 2 &&
                    SubTransaction.RollBackAfterPoisonCountForTests == 1,
                    label + ": the recovery subtransaction was not abandoned exactly once");
                List<string> log = SyntheticCallLog.Snapshot();
                Program.Assert(log.Count >= 2 &&
                    log[log.Count - 2] == SyntheticCallLog.Regenerate &&
                    log[log.Count - 1] == SyntheticCallLog.SubTransactionRollBack,
                    label + ": calls followed the fatal Regenerate besides the abandoning rollback: " +
                    String.Join(" > ", log));
                if (withSession)
                {
                    Program.Assert(scenario.Session.PendingCount == 1,
                        label + ": the failure path finalized the attempt");
                }
            }
        }

        // RF03: the abandoning RollBack itself throws, either an ordinary
        // exception or another fatal one.  The original fatal exception must
        // still be the one that reaches Revit, and nothing may retry or probe.
        internal static void TestRollbackFailureKeepsOriginalFatal()
        {
            foreach (bool recoveryPath in new[] { false, true })
            {
                foreach (bool secondaryIsFatal in new[] { false, true })
                {
                    foreach (bool withSession in new[] { true, false })
                    {
                        string label = "RF03 " + (recoveryPath ? "recovery" : "render") +
                            " fatal, abandoning rollback throws " +
                            (secondaryIsFatal ? "another fatal" : "an ordinary exception") +
                            (withSession ? ", with a session" : ", without a session");
                        Scenario scenario = NewScenario(1, withSession);
                        Exception fatal = NewFatal(label);
                        Exception secondary = secondaryIsFatal ? NewFatal("secondary " + label) : NewOrdinary("secondary " + label);
                        if (recoveryPath)
                        {
                            NativeLayoutRenderer.RenderFaultForTests = NewOrdinary(label);
                            // The first rollback is the ordinary render failure's.
                            SubTransaction.ScriptRollBackFaultsForTests(null, secondary);
                        }
                        else
                        {
                            NativeLayoutRenderer.RegenerateCallsInRenderForTests = 1;
                            SubTransaction.ScriptRollBackFaultsForTests(secondary);
                        }

                        scenario.Document.ScriptRegenerateForTests(fatal);

                        Exception thrown = ExecuteAndCapture(scenario);

                        AssertSameException(thrown, fatal, label);
                        AssertStoppedAtFatal(scenario, label);
                        Program.Assert(SubTransaction.RollBackCountForTests == (recoveryPath ? 2 : 1) &&
                            SubTransaction.RollBackAfterPoisonCountForTests == 1,
                            label + ": the failing rollback was retried or followed by another one");
                        // No claim is made that the failed rollback undid anything.
                    }
                }
            }

            // The fatal failure comes out of Start itself.  That subtransaction
            // never started, so there is nothing to abandon and no rollback may
            // be attempted for it.
            foreach (bool recoveryPath in new[] { false, true })
            {
                foreach (bool withSession in new[] { true, false })
                {
                    string label = "RF03 fatal raised by Start of the " + (recoveryPath ? "recovery" : "render") +
                        " subtransaction" + (withSession ? ", with a session" : ", without a session");
                    Scenario scenario = NewScenario(1, withSession);
                    Exception fatal = NewFatal(label);
                    if (recoveryPath)
                    {
                        NativeLayoutRenderer.RenderFaultForTests = NewOrdinary(label);
                        // The render subtransaction starts normally; the recovery's Start fails.
                        SubTransaction.ScriptStartFaultsForTests(null, fatal);
                    }
                    else
                    {
                        SubTransaction.ScriptStartFaultsForTests(fatal);
                    }

                    Exception thrown = ExecuteAndCapture(scenario);

                    AssertSameException(thrown, fatal, label);
                    AssertStoppedAtFatal(scenario, label);
                    Program.Assert(SubTransaction.CreatedCountForTests == (recoveryPath ? 2 : 1) &&
                        SubTransaction.RollBackCountForTests == (recoveryPath ? 1 : 0) &&
                        SubTransaction.RollBackAfterPoisonCountForTests == 0,
                        label + ": a rollback was attempted for a subtransaction that never started");
                }
            }
        }

        // RF04: an ordinary failure's own RollBack raises the fatal failure.  It
        // must reach Revit instead of falling into ordinary recovery.  Whether
        // the native RollBack can raise it is not claimed; the stub only
        // supplies the exception.
        internal static void TestFatalFromOrdinaryRollbackPropagates()
        {
            foreach (bool withSession in new[] { true, false })
            {
                string label = "RF04 render path" + (withSession ? " with a session" : " without a session");
                Scenario scenario = NewScenario(1, withSession);
                Exception fatal = NewFatal(label);
                NativeLayoutRenderer.RenderFaultForTests = NewOrdinary(label);
                SubTransaction.ScriptRollBackFaultsForTests(fatal);

                Exception thrown = ExecuteAndCapture(scenario);

                AssertSameException(thrown, fatal, label);
                AssertStoppedAtFatal(scenario, label);
                Program.Assert(SubTransaction.CreatedCountForTests == 1 &&
                    FrameSuccessfulGeometryRepository.RestoreCountForTests == 0,
                    label + ": the fatal from the ordinary rollback was sent into ordinary recovery");
                Program.Assert(SubTransaction.RollBackCountForTests == 1 &&
                    SubTransaction.RollBackAfterPoisonCountForTests == 0,
                    label + ": unexpected rollback pattern; the fatal must come from the ordinary rollback");

                label = "RF04 recovery path" + (withSession ? " with a session" : " without a session");
                scenario = NewScenario(1, withSession);
                fatal = NewFatal(label);
                NativeLayoutRenderer.RenderFaultForTests = NewOrdinary(label);
                FrameSuccessfulGeometryRepository.FaultForTests = NewOrdinary("restore " + label);
                SubTransaction.ScriptRollBackFaultsForTests(null, fatal);

                thrown = ExecuteAndCapture(scenario);

                AssertSameException(thrown, fatal, label);
                AssertStoppedAtFatal(scenario, label);
                Program.Assert(FrameSuccessfulGeometryRepository.RestoreCountForTests == 1 &&
                    scenario.Document.RegenerateCallCountForTests == 0,
                    label + ": the recovery went further than its failing restore");
                Program.Assert(SubTransaction.CreatedCountForTests == 2 &&
                    SubTransaction.RollBackCountForTests == 2 &&
                    SubTransaction.RollBackAfterPoisonCountForTests == 0,
                    label + ": the fatal from the recovery's ordinary rollback was converted or retried");
            }
        }

        // RF05: with several links, a fatal failure on the first one processed
        // must stop the loop.  The test does not assume an enumeration order; it
        // reads which link was prepared first.
        internal static void TestFatalStopsRemainingLinks()
        {
            foreach (bool withSession in new[] { true, false })
            {
                string label = "RF05 two links" + (withSession ? " with a session" : " without a session");
                Scenario scenario = NewScenario(2, withSession);
                Exception fatal = NewFatal(label);
                NativeLayoutRenderer.RegenerateCallsInRenderForTests = 1;
                scenario.Document.ScriptRegenerateForTests(fatal);

                Exception thrown = ExecuteAndCapture(scenario);

                AssertSameException(thrown, fatal, label);
                AssertStoppedAtFatal(scenario, label);
                IList<string> prepared = DocxImportService.ReadPathsForTests;
                Program.Assert(prepared.Count == 1 &&
                    scenario.Links.Count(item => item.Link.SourcePath == prepared[0]) == 1,
                    label + ": more than one link was prepared: " + String.Join(", ", prepared));
                Program.Assert(ManagedFrameRepository.GetImportLinksCountForTests == 1 &&
                    NativeLayoutRenderer.ValidateCountForTests == 1 &&
                    NativeLayoutRenderer.RenderCountForTests == 1,
                    label + ": a later link was looked up, validated or rendered after the fatal failure");
                Program.Assert(scenario.Document.RegenerateCallCountForTests == 1,
                    label + ": a later link regenerated the document");
                if (withSession)
                {
                    Program.Assert(scenario.Session.PendingCount == 1,
                        label + ": a later link registered an attempt, or the first one was finalized");
                }
            }
        }

        // RF06: the fatal attempt was registered but never marked.  Later
        // transaction events on the same document, with or without the receipt
        // a committed run would have left, must not promote it to a commit or a
        // rollback.  The events are delivered in interval two.
        internal static void TestFatalAttemptIsNotPromotedByLaterTransactionEvents()
        {
            UndoOperation[] operations =
            {
                UndoOperation.TransactionCommitted,
                UndoOperation.TransactionRolledBack,
                UndoOperation.TransactionGroupRolledBack,
                UndoOperation.TransactionUndone,
                UndoOperation.TransactionRedone
            };
            foreach (UndoOperation operation in operations)
            {
                foreach (bool receiptAligned in new[] { false, true })
                {
                    string label = "RF06 " + operation + (receiptAligned ? " with receipt, token and storage id" : " without a receipt");
                    Scenario scenario = NewScenario(1, true);
                    OperationEvidenceSession session = scenario.Session;
                    LinkFixture link = scenario.Links[0];
                    Exception fatal = NewFatal(label);
                    NativeLayoutRenderer.RegenerateCallsInRenderForTests = 1;
                    scenario.Document.ScriptRegenerateForTests(fatal);

                    Exception thrown = ExecuteAndCapture(scenario);

                    AssertSameException(thrown, fatal, label);
                    AssertStoppedAtFatal(scenario, label);
                    Program.Assert(session.PendingCount == 1,
                        label + ": the session terminated the attempt during interval one");

                    // Interval two.
                    scenario.Document.ClearPoisonForTests();
                    OperationEvidenceAttempt attempt = session.GetPendingAttempts(scenario.Document).Single();
                    Program.Assert(!attempt.BusinessMarked && attempt.State == null,
                        label + ": the fatal attempt already carried an outcome");
                    ICollection<ElementId> modified = new List<ElementId> { link.Storage.Id };
                    if (receiptAligned)
                    {
                        // The fatal run never reached the receipt step.  Writing
                        // it here supplies the token and storage id a committed
                        // run would have had, so only the business mark is missing.
                        string receiptFailure;
                        Program.Assert(session.TryWriteReceipt(scenario.Document, attempt, out receiptFailure),
                            label + ": could not prepare the receipt: " + receiptFailure);
                        modified = new List<ElementId> { attempt.StorageElementId };
                    }

                    OperationEvidenceObservationResult result = Program.Observe(
                        session,
                        scenario.Document,
                        operation,
                        modified);

                    Program.Assert(result.PromotedCount == 0 && result.RolledBackCount == 0 &&
                        result.UnconfirmedCount == 1,
                        label + ": the fatal attempt was promoted or rolled back by a later event");
                    Program.Assert(attempt.State != null &&
                        attempt.State.TransactionOutcome == EvidenceTransactionOutcome.UNCONFIRMED &&
                        attempt.State.BusinessOutcome == EvidenceBusinessOutcome.FAILED &&
                        !attempt.State.CanPublishSuccess,
                        label + ": the fatal attempt did not end FAILED and UNCONFIRMED");
                    Program.Assert(session.PendingCount == 0,
                        label + ": the fatal attempt stayed pending after the event");
                    Program.Assert(!Program.AnyJournalForAttempt(attempt.AttemptId, "\"eventKind\":\"COMMIT_OBSERVED\"") &&
                        !Program.AnyJournalForAttempt(attempt.AttemptId, "\"eventKind\":\"ROLLED_BACK\"") &&
                        Program.AnyJournalForAttempt(attempt.AttemptId, "\"eventKind\":\"UNCONFIRMED\""),
                        label + ": the journal does not show a plain UNCONFIRMED record for the fatal attempt");
                }
            }

            // An event from another document says nothing about the fatal attempt.
            Scenario other = NewScenario(1, true);
            Exception otherFatal = NewFatal("RF06 other document");
            NativeLayoutRenderer.RegenerateCallsInRenderForTests = 1;
            other.Document.ScriptRegenerateForTests(otherFatal);
            AssertSameException(ExecuteAndCapture(other), otherFatal, "RF06 other document");
            other.Document.ClearPoisonForTests();
            OperationEvidenceAttempt kept = other.Session.GetPendingAttempts(other.Document).Single();
            Document unrelated = new Document("rf-user", "RF06 unrelated document");
            OperationEvidenceObservationResult unrelatedResult = Program.Observe(
                other.Session,
                unrelated,
                UndoOperation.TransactionCommitted,
                new List<ElementId> { other.Links[0].Storage.Id });
            Program.Assert(unrelatedResult.PromotedCount == 0 && unrelatedResult.UnconfirmedCount == 0 &&
                other.Session.PendingCount == 1 && kept.State == null,
                "RF06 an event from another document changed the fatal attempt");
        }

        // RF07: with no DocumentChanged event, only a successful close or the
        // shutdown ends the fatal attempt, and only as UNCONFIRMED.
        internal static void TestFatalAttemptIsClosedOnlyByDocumentCloseOrShutdown()
        {
            // A successful close preceded by its closing callback.
            Scenario scenario = NewFatalScenario("RF07 close succeeded");
            OperationEvidenceAttempt attempt = scenario.Session.GetPendingAttempts(scenario.Document).Single();
            scenario.Session.OnDocumentClosing(scenario.Document);
            scenario.Session.OnDocumentClosed(scenario.Document, RevitAPIEventStatus.Succeeded);
            AssertEndedUnconfirmed(scenario.Session, attempt, "RF07 close succeeded");
            Guid closedId;
            Program.Assert(!scenario.Session.TryGetDocumentSessionId(scenario.Document, out closedId),
                "RF07 close succeeded: the closed document kept its session state");

            // A cancelled or failed close keeps the attempt pending.
            foreach (RevitAPIEventStatus status in new[] { RevitAPIEventStatus.Cancelled, RevitAPIEventStatus.Failed })
            {
                string label = "RF07 close " + status;
                scenario = NewFatalScenario(label);
                attempt = scenario.Session.GetPendingAttempts(scenario.Document).Single();
                scenario.Session.OnDocumentClosing(scenario.Document);
                scenario.Session.OnDocumentClosed(scenario.Document, status);
                Program.Assert(scenario.Session.PendingCount == 1 && attempt.State == null,
                    label + ": the attempt was finalized although the close did not succeed");
            }

            // A close without a matching closing callback, or through another
            // wrapper, is not matched to the document and finalizes nothing.
            scenario = NewFatalScenario("RF07 unknown wrapper");
            attempt = scenario.Session.GetPendingAttempts(scenario.Document).Single();
            scenario.Session.OnDocumentClosed(scenario.Document, RevitAPIEventStatus.Succeeded);
            Program.Assert(scenario.Session.PendingCount == 1 && attempt.State == null,
                "RF07 close without a closing callback finalized the attempt");
            Document alias = Document.CreateManagedWrapper(scenario.Document);
            scenario.Session.OnDocumentClosing(scenario.Document);
            scenario.Session.OnDocumentClosed(alias, RevitAPIEventStatus.Succeeded);
            Program.Assert(scenario.Session.PendingCount == 1 && attempt.State == null,
                "RF07 close through an unrelated wrapper finalized the attempt");

            // Shutdown ends it as UNCONFIRMED.
            scenario = NewFatalScenario("RF07 shutdown");
            attempt = scenario.Session.GetPendingAttempts(scenario.Document).Single();
            scenario.Session.OnShutdown();
            AssertEndedUnconfirmed(scenario.Session, attempt, "RF07 shutdown");

            // A journal that cannot be written is reported as such and never
            // turns the attempt into a success.  Whether a record survives is
            // not claimed.
            scenario = NewFatalScenario("RF07 shutdown with a blocked journal");
            attempt = scenario.Session.GetPendingAttempts(scenario.Document).Single();
            string history = Program.HistoryDirectory();
            string backup = history + ".backup-" + Guid.NewGuid().ToString("N");
            Directory.Move(history, backup);
            File.WriteAllText(history, "history directory blocked");
            try
            {
                scenario.Session.OnShutdown();
            }
            finally
            {
                File.Delete(history);
                Directory.Move(backup, history);
            }

            Program.Assert(scenario.Session.PendingCount == 0 && attempt.State != null &&
                attempt.State.EvidenceDelivery == EvidenceDeliveryOutcome.IO_FAILED &&
                attempt.State.TransactionOutcome == EvidenceTransactionOutcome.UNCONFIRMED &&
                attempt.State.BusinessOutcome == EvidenceBusinessOutcome.FAILED &&
                !attempt.State.CanPublishSuccess,
                "RF07 blocked journal: the outcome was not reported as FAILED, UNCONFIRMED and IO_FAILED");
        }

        // RF08: handling the fatal failure itself changes no other evidence
        // state.  An earlier observed attempt, an earlier marked success and a
        // second document keep their state, and a failed BeginAttempt (no attempt
        // object) does not discard the document's state.
        internal static void TestFatalLeavesOtherEvidenceStateUntouched()
        {
            string label = "RF08 other state";
            Scenario scenario = NewScenario(1, true);
            OperationEvidenceSession session = scenario.Session;
            LinkFixture link = scenario.Links[0];
            Program.TestContext context = ContextFor(scenario, link);
            OperationEvidenceAttempt observedPrior = Program.BeginAndMark(session, context, "rf08-observed-prior");
            Program.Assert(Program.Observe(session, context, UndoOperation.TransactionCommitted).PromotedCount == 1,
                label + ": could not prepare the earlier observed attempt");
            OperationEvidenceAttempt pendingPrior = Program.BeginAndMark(session, context, "rf08-pending-prior");

            Document otherDocument = new Document("rf-user", "RF08 other document");
            DataStorage otherStorage = new DataStorage(NextElementId(), "rf08-other-storage");
            Guid otherLink = Guid.NewGuid();
            ManagedFrameRepository.AddImportLinkStorage(otherDocument, otherLink, otherStorage);
            OperationEvidenceAttempt otherAttempt = Program.BeginAndMark(
                session,
                new Program.TestContext { Document = otherDocument, Storage = otherStorage, Link = otherLink },
                "rf08-other-document");
            Guid sessionIdBefore;
            Program.Assert(session.TryGetDocumentSessionId(scenario.Document, out sessionIdBefore),
                label + ": no document session before the fatal run");
            EvidenceOutcomeState observedStateBefore = observedPrior.State;
            EvidenceOutcomeState pendingStateBefore = pendingPrior.State;
            EvidenceOutcomeState otherStateBefore = otherAttempt.State;

            Exception fatal = NewFatal(label);
            NativeLayoutRenderer.RegenerateCallsInRenderForTests = 1;
            scenario.Document.ScriptRegenerateForTests(fatal);
            Exception thrown = ExecuteAndCapture(scenario);

            AssertSameException(thrown, fatal, label);
            AssertNoDocumentAccessAfterFatal(scenario.Document, label);
            AssertNoSuccessBookkeeping(label);
            AssertReentryKeyReleased(label);
            Program.Assert(session.PendingCount == 3,
                label + ": fatal handling changed the number of pending attempts");

            // Interval two.
            scenario.Document.ClearPoisonForTests();
            Guid sessionIdAfter;
            Program.Assert(session.TryGetDocumentSessionId(scenario.Document, out sessionIdAfter) &&
                sessionIdAfter == sessionIdBefore,
                label + ": the document session id changed");
            OperationEvidenceAttempt fatalAttempt = session.GetPendingAttempts(scenario.Document)
                .Single(item => !Object.ReferenceEquals(item, pendingPrior));
            Program.Assert(!Program.AnyJournalForAttempt(fatalAttempt.AttemptId, "\"attemptId\""),
                label + ": the fatal attempt was journaled during interval one");
            Program.Assert(Object.ReferenceEquals(observedStateBefore, observedPrior.State) &&
                Object.ReferenceEquals(pendingStateBefore, pendingPrior.State) &&
                Object.ReferenceEquals(otherStateBefore, otherAttempt.State),
                label + ": fatal handling replaced the state of another attempt");

            OperationEvidenceObservationResult result = Program.Observe(
                session,
                context,
                UndoOperation.TransactionCommitted);
            Program.Assert(result.PromotedCount == 1 &&
                pendingPrior.State.TransactionOutcome == EvidenceTransactionOutcome.COMMIT_OBSERVED,
                label + ": the earlier marked success was not promoted by the next commit");
            Program.Assert(fatalAttempt.State.TransactionOutcome == EvidenceTransactionOutcome.UNCONFIRMED &&
                !fatalAttempt.State.CanPublishSuccess,
                label + ": the fatal attempt was promoted by the next commit");
            Program.Assert(observedPrior.State.TransactionOutcome == EvidenceTransactionOutcome.COMMIT_OBSERVED &&
                Program.CountJournalForToken(observedPrior.Token, "\"eventKind\":\"UNCONFIRMED\"") == 0,
                label + ": the next commit rewrote the earlier observed attempt");
            Program.Assert(session.GetPendingAttempts(otherDocument).Count == 1 &&
                Object.ReferenceEquals(otherStateBefore, otherAttempt.State) && otherAttempt.WindowValid,
                label + ": the other document's pending attempt changed");

            // BeginAttempt fails before it registers anything when the wrapper
            // is not valid.  The updater then runs without an attempt object, and
            // the fatal failure must not discard the document's existing state.
            label = "RF08 no attempt registered";
            scenario = NewScenario(1, true);
            session = scenario.Session;
            link = scenario.Links[0];
            context = ContextFor(scenario, link);
            pendingPrior = Program.BeginAndMark(session, context, "rf08-no-attempt-prior");
            pendingStateBefore = pendingPrior.State;
            Program.Assert(session.TryGetDocumentSessionId(scenario.Document, out sessionIdBefore),
                label + ": no document session before the fatal run");
            Document invalidWrapper = Document.CreateInvalidWrapper(scenario.Document);
            // The wrapper becomes invalid at BeginAttempt, after both updater gate checks.
            invalidWrapper.ValidityForTests.Enqueue(true);
            invalidWrapper.ValidityForTests.Enqueue(true);
            invalidWrapper.AddElementForTests(link.FrameElement);
            fatal = NewFatal(label);
            NativeLayoutRenderer.RegenerateCallsInRenderForTests = 1;
            invalidWrapper.ScriptRegenerateForTests(fatal);

            thrown = ExecuteAndCapture(scenario, invalidWrapper);

            AssertSameException(thrown, fatal, label);
            AssertNoDocumentAccessAfterFatal(invalidWrapper, label);
            AssertNoSuccessBookkeeping(label);
            AssertReentryKeyReleased(label);
            Program.Assert(session.PendingCount == 1,
                label + ": a failed BeginAttempt followed by a fatal failure changed the pending attempts");
            scenario.Document.ClearPoisonForTests();
            Program.Assert(session.TryGetDocumentSessionId(scenario.Document, out sessionIdAfter) &&
                sessionIdAfter == sessionIdBefore &&
                Object.ReferenceEquals(pendingStateBefore, pendingPrior.State),
                label + ": the document state was discarded");
            Program.Assert(Program.Observe(session, context, UndoOperation.TransactionCommitted).PromotedCount == 1 &&
                pendingPrior.State.TransactionOutcome == EvidenceTransactionOutcome.COMMIT_OBSERVED,
                label + ": the earlier marked success was lost");
        }

        // RF09: ordinary failures keep their recovery, FAILED evidence and next
        // link behavior, and are not turned into the fatal stop.
        internal static void TestOrdinaryFailureKeepsRecoveryEvidenceAndNextLink()
        {
            // One link, session, completed restore.
            string label = "RF09 ordinary render failure";
            Scenario scenario = NewScenario(1, true);
            Exception ordinary = NewOrdinary(label);
            NativeLayoutRenderer.RenderFaultForTests = ordinary;
            Exception thrown = ExecuteAndCapture(scenario);
            Program.Assert(thrown == null, label + ": an ordinary failure escaped Execute: " + thrown);
            Program.Assert(FrameSuccessfulGeometryRepository.RestoreCountForTests == 1 &&
                FrameSuccessfulGeometryRepository.LastLinkGuidForTests == scenario.Links[0].LinkGuid,
                label + ": the geometry restore did not run once for the failed link");
            Program.Assert(SubTransaction.RollBackCountForTests == 1 &&
                SubTransaction.CommitCountForTests == 1 && Document.PoisonAccessCountForTests == 0,
                label + ": the render rollback and recovery commit pattern changed");
            AssertFailedJournal(scenario.Links[0], ordinary.Message, FrameSuccessfulGeometryRepository.RestoreDetail, label);
            Program.Assert(scenario.Session.PendingCount == 0 &&
                ManagedFrameRepository.UpsertImportLinkCountForTests == 0 &&
                scenario.Links[0].Storage.WriteCount == 0,
                label + ": the failed attempt stayed pending or wrote model state");
            AssertReentryKeyReleased(label);

            // Two links, the first by path fails in the source stage; the other
            // must still be processed, in either enumeration order.
            label = "RF09 ordinary failure and next link";
            scenario = NewScenario(2, true);
            LinkFixture failing = scenario.Links[0];
            LinkFixture succeeding = scenario.Links[1];
            ordinary = NewOrdinary(label);
            DocxImportService.FaultForTests = ordinary;
            DocxImportService.FaultPathForTests = failing.Link.SourcePath;
            thrown = ExecuteAndCapture(scenario);
            Program.Assert(thrown == null, label + ": an ordinary failure escaped Execute: " + thrown);
            Program.Assert(DocxImportService.ReadPathsForTests.Count == 2,
                label + ": the next link was not processed after an ordinary failure");
            Program.Assert(FrameSuccessfulGeometryRepository.RestoreCountForTests == 1 &&
                FrameSuccessfulGeometryRepository.LastLinkGuidForTests == failing.LinkGuid,
                label + ": the geometry restore did not run for exactly the failed link");
            Program.Assert(ManagedFrameRepository.UpsertImportLinkCountForTests == 1 &&
                LinkRenderStateRepository.MarkSuccessfulCountForTests == 1 &&
                failing.Storage.WriteCount == 0 && succeeding.Storage.WriteCount == 1,
                label + ": the next link did not complete its render and receipt");
            // The failed link stops before its render subtransaction exists, so
            // its only subtransaction is the committed recovery; the other link
            // commits its nested receipt and its render subtransaction.
            Program.Assert(SubTransaction.CommitCountForTests == 3 && SubTransaction.RollBackCountForTests == 0,
                label + ": unexpected commit and rollback counts for one failed and one succeeded link");
            AssertFailedJournal(failing, ordinary.Message, FrameSuccessfulGeometryRepository.RestoreDetail, label);
            Program.Assert(scenario.Session.PendingCount == 1 &&
                scenario.Session.GetPendingAttempts(scenario.Document).Single().LinkGuid == succeeding.LinkGuid,
                label + ": the succeeded link is not the one pending attempt");
            AssertReentryKeyReleased(label);

            // The recovery itself fails by an ordinary exception: still only a
            // result, not a propagated failure.
            label = "RF09 ordinary recovery failure";
            scenario = NewScenario(2, true);
            ordinary = NewOrdinary(label);
            Exception restoreFault = NewOrdinary("restore " + label);
            DocxImportService.FaultForTests = ordinary;
            DocxImportService.FaultPathForTests = scenario.Links[0].Link.SourcePath;
            FrameSuccessfulGeometryRepository.FaultForTests = restoreFault;
            thrown = ExecuteAndCapture(scenario);
            Program.Assert(thrown == null, label + ": an ordinary recovery failure escaped Execute: " + thrown);
            Program.Assert(DocxImportService.ReadPathsForTests.Count == 2,
                label + ": the next link was not processed after an ordinary recovery failure");
            AssertFailedJournal(scenario.Links[0], restoreFault.Message, ordinary.Message, label);
            Program.Assert(SubTransaction.CommitCountForTests == 2 && SubTransaction.RollBackCountForTests == 1 &&
                Document.PoisonAccessCountForTests == 0,
                label + ": the failed recovery subtransaction was committed instead of rolled back");

            // The recovery completes only partially.
            label = "RF09 incomplete restore";
            scenario = NewScenario(1, true);
            ordinary = NewOrdinary(label);
            NativeLayoutRenderer.RenderFaultForTests = ordinary;
            FrameSuccessfulGeometryRepository.IncompleteForTests = true;
            thrown = ExecuteAndCapture(scenario);
            Program.Assert(thrown == null, label + ": an incomplete restore escaped Execute: " + thrown);
            AssertFailedJournal(scenario.Links[0], ordinary.Message, FrameSuccessfulGeometryRepository.RestoreDetail, label);

            // No session: the failure goes to the legacy latest file.
            label = "RF09 ordinary failure without a session";
            scenario = NewScenario(1, false);
            ordinary = NewOrdinary(label);
            NativeLayoutRenderer.RenderFaultForTests = ordinary;
            thrown = ExecuteAndCapture(scenario);
            Program.Assert(thrown == null, label + ": an ordinary failure escaped Execute: " + thrown);
            string latestError = File.ReadAllText(Phase1ArtifactWriter.GetPath("RWP_Phase4_AutoReflow.last-error.txt"));
            Program.Assert(latestError.Contains(scenario.Links[0].LinkGuid.ToString("D")) &&
                latestError.Contains(ordinary.Message),
                label + ": the failure report was not written for the failed link");
        }

        // RF10: a successful reflow through the real Execute and a real
        // session.  The receipt is written before the subtransaction ends, the
        // outcome is marked after the commit, and a later DocumentChanged commit
        // completes the three independent outcome axes.
        internal static void TestSuccessfulReflowKeepsReceiptCommitOrderAndOutcomeAxes()
        {
            string label = "RF10 success with a session";
            Scenario scenario = NewScenario(1, true);
            OperationEvidenceSession session = scenario.Session;
            LinkFixture link = scenario.Links[0];
            // The renderer and render-record entry each regenerate once.
            NativeLayoutRenderer.RegenerateCallsInRenderForTests = 1;

            Exception thrown = ExecuteAndCapture(scenario);

            Program.Assert(thrown == null, label + ": a successful reflow threw: " + thrown);
            Program.Assert(DocxImportService.ReadPathsForTests.Count == 1 &&
                NativeLayoutRenderer.ValidateCountForTests == 1 &&
                NativeLayoutRenderer.RenderCountForTests == 1 &&
                scenario.Document.RegenerateCallCountForTests == 2 &&
                FrameSuccessfulGeometryRepository.RestoreCountForTests == 0,
                label + ": unexpected call counts");
            Program.Assert(SubTransaction.CreatedCountForTests == 2 && SubTransaction.CommitCountForTests == 2 &&
                SubTransaction.RollBackCountForTests == 0,
                label + ": the render subtransaction and its nested receipt subtransaction were not both committed");
            List<string> log = SyntheticCallLog.Snapshot();
            int read = log.IndexOf(RwpB01EvidenceTests.StandInCall.SnapshotRead);
            int firstStart = log.IndexOf(SyntheticCallLog.SubTransactionStart);
            int render = log.IndexOf(RwpB01EvidenceTests.StandInCall.Render);
            int renderComplete = log.IndexOf(RwpB01EvidenceTests.StandInCall.RenderComplete);
            int entryRegenerate = log.IndexOf(SyntheticCallLog.Regenerate, renderComplete + 1);
            int upsert = log.IndexOf(SyntheticCallLog.LinkUpsert);
            int fingerprint = log.IndexOf(RwpB01EvidenceTests.StandInCall.Fingerprint);
            int baseline = log.IndexOf(RwpB01EvidenceTests.StandInCall.BaselineMark);
            int receipt = log.IndexOf(SyntheticCallLog.StorageWrite);
            int lastCommit = log.LastIndexOf(SyntheticCallLog.SubTransactionCommit);
            Program.Assert(read >= 0 && read < firstStart && firstStart < render && render < renderComplete &&
                renderComplete < entryRegenerate &&
                entryRegenerate < upsert &&
                upsert < fingerprint && fingerprint < baseline && baseline < receipt && receipt < lastCommit,
                label + ": call order is not snapshot, start, render, entry regenerate, record, receipt, commit: " +
                String.Join(" > ", log));
            Program.Assert(link.Link.SourceHash == DocxImportService.SourceHashFor(link.Link.SourcePath) &&
                link.Link.ParserVersion == DocxImportService.ParserVersion &&
                link.Link.LastRefreshUtcTicks > 0,
                label + ": the link record was not updated from the snapshot");

            Program.Assert(session.PendingCount == 1, label + ": the session does not hold one pending attempt");
            OperationEvidenceAttempt attempt = session.GetPendingAttempts(scenario.Document).Single();
            Program.Assert(attempt.ReceiptWritten && attempt.BusinessMarked &&
                attempt.State.BusinessOutcome == EvidenceBusinessOutcome.SUCCEEDED &&
                attempt.State.TransactionOutcome == EvidenceTransactionOutcome.UNCONFIRMED &&
                attempt.State.EvidenceDelivery == EvidenceDeliveryOutcome.WRITTEN &&
                !attempt.State.CanPublishSuccess,
                label + ": before the commit observation the outcome is not SUCCEEDED, UNCONFIRMED and WRITTEN");
            Program.Assert(Program.AnyJournalForAttempt(attempt.AttemptId, "\"eventKind\":\"ATTEMPT\""),
                label + ": the attempt record was not journaled");
            OperationEvidenceReceiptRepository.OperationEvidenceReceipt receiptRing;
            string readFailure;
            Program.Assert(OperationEvidenceReceiptRepository.TryRead(
                    scenario.Document,
                    link.LinkGuid,
                    out receiptRing,
                    out readFailure) && receiptRing.Contains(attempt.Token),
                label + ": the receipt ring does not contain the attempt token: " + readFailure);

            OperationEvidenceObservationResult observed = Program.Observe(
                session,
                ContextFor(scenario, link),
                UndoOperation.TransactionCommitted);
            Program.Assert(observed.PromotedCount == 1 &&
                attempt.State.BusinessOutcome == EvidenceBusinessOutcome.SUCCEEDED &&
                attempt.State.TransactionOutcome == EvidenceTransactionOutcome.COMMIT_OBSERVED &&
                attempt.State.EvidenceDelivery == EvidenceDeliveryOutcome.WRITTEN &&
                attempt.State.CanPublishSuccess,
                label + ": the observed commit did not complete the three outcome axes");
            AssertReentryKeyReleased(label);
            Program.Assert(Document.PoisonAccessCountForTests == 0 && TaskDialog.ShowCountForTests == 0,
                label + ": a document access was rejected or a dialog was shown");

            // Without a session the legacy latest file records the success.
            label = "RF10 success without a session";
            scenario = NewScenario(1, false);
            thrown = ExecuteAndCapture(scenario);
            Program.Assert(thrown == null, label + ": a successful reflow threw: " + thrown);
            string latest = File.ReadAllText(Phase1ArtifactWriter.GetPath("RWP_Phase4_AutoReflow.last.txt"));
            Program.Assert(latest.Contains(scenario.Links[0].LinkGuid.ToString("D")),
                label + ": the success report was not written for the link");
            AssertReentryKeyReleased(label);
        }

        // RF12: the entry regeneration fails after Render returned successfully.
        internal static void TestEntryRegenerateFatalAbandonsRender()
        {
            string label = "RF12 fatal from entry regeneration";
            Scenario scenario = NewScenario(1, true);
            Exception fatal = NewFatal(label);
            NativeLayoutRenderer.RegenerateCallsInRenderForTests = 0;
            scenario.Document.ScriptRegenerateForTests(fatal);

            Exception thrown = ExecuteAndCapture(scenario);

            AssertSameException(thrown, fatal, label);
            AssertStoppedAtFatal(scenario, label);
            List<string> log = SyntheticCallLog.Snapshot();
            int render = log.IndexOf(RwpB01EvidenceTests.StandInCall.Render);
            int regenerate = log.IndexOf(SyntheticCallLog.Regenerate);
            Program.Assert(NativeLayoutRenderer.RenderCountForTests == 1 && render >= 0 &&
                regenerate > render && scenario.Document.RegenerateCallCountForTests == 1,
                label + ": the entry Regenerate did not fail after a successful render");
            Program.Assert(SubTransaction.CreatedCountForTests == 1 &&
                SubTransaction.RollBackCountForTests == 1 &&
                SubTransaction.RollBackAfterPoisonCountForTests == 1,
                label + ": the owned render subtransaction was not abandoned exactly once");
        }

        internal static void TestReceiptFatalFailuresReachRevitWithoutFurtherAccess()
        {
            string[] origins = { "start", "set entity", "commit", "ordinary cleanup", "second rollback" };
            foreach (string origin in origins)
            {
                Scenario scenario = NewScenario(2, true);
                Exception fatal = NewFatal("RF13 " + origin);
                if (origin == "start")
                {
                    SubTransaction.ScriptStartFaultsForTests(null, fatal);
                }
                else if (origin == "set entity")
                {
                    DataStorage.ScriptFatalSetEntityOutcomesForTests(fatal);
                }
                else if (origin == "commit")
                {
                    SubTransaction.ScriptCommitFaultsForTests(fatal);
                }
                else if (origin == "ordinary cleanup")
                {
                    scenario.Links[0].Storage.ThrowOnSet = true;
                    SubTransaction.ScriptRollBackFaultsBeforeAnyChangeForTests(fatal);
                }
                else
                {
                    DataStorage.ScriptFatalSetEntityOutcomesForTests(fatal);
                    SubTransaction.ScriptRollBackFaultsBeforeAnyChangeForTests(
                        NewOrdinary("RF13 second rollback"));
                }

                Exception thrown = ExecuteAndCapture(scenario);
                AssertSameException(thrown, fatal, "RF13 " + origin);
                Program.Assert(SubTransaction.CommitCountForTests == 0,
                    "RF13 " + origin + ": the render SubTransaction was committed");
                Program.Assert(scenario.Links[1].Storage.WriteCount == 0,
                    "RF13 " + origin + ": a later link was processed");
                IList<string> accesses = Document.PoisonAccessLogForTests;
                Program.Assert(!accesses.Contains("DataStorage.UniqueId") &&
                    !accesses.Contains("DataStorage.Id") && accesses.Count == 0,
                    "RF13 " + origin + ": document or DataStorage was read after the fatal: " +
                    String.Join(", ", accesses));
            }
        }

        // RF11: the fatal failure unwinds through the finally that releases the
        // re-entry key, wherever it started.  The key set is read by reflection
        // because it is private managed state; no re-entry on a corrupted
        // document is attempted.
        internal static void TestFatalReleasesReentryKey()
        {
            string[] origins = { "render", "recovery", "ordinary rollback" };
            foreach (string origin in origins)
            {
                string label = "RF11 fatal from the " + origin;
                Scenario scenario = NewScenario(1, true);
                Exception fatal = NewFatal(label);
                int keysDuringRender = -1;
                NativeLayoutRenderer.RenderObserverForTests = delegate(Document observed)
                {
                    keysDuringRender = ActiveReflowKeyCount();
                };
                if (origin == "render")
                {
                    NativeLayoutRenderer.RegenerateCallsInRenderForTests = 1;
                    scenario.Document.ScriptRegenerateForTests(fatal);
                }
                else if (origin == "recovery")
                {
                    NativeLayoutRenderer.RenderFaultForTests = NewOrdinary(label);
                    scenario.Document.ScriptRegenerateForTests(fatal);
                }
                else
                {
                    NativeLayoutRenderer.RenderFaultForTests = NewOrdinary(label);
                    SubTransaction.ScriptRollBackFaultsForTests(fatal);
                }

                Exception thrown = ExecuteAndCapture(scenario);

                AssertSameException(thrown, fatal, label);
                Program.Assert(keysDuringRender == 1,
                    label + ": the re-entry key was not held while the link was being rendered");
                AssertReentryKeyReleased(label);
                AssertNoDocumentAccessAfterFatal(scenario.Document, label);
            }
        }

        // The Detail the updater gives a restore it did not attempt because the
        // render SubTransaction's rollback was not confirmed.  Pinned here so a
        // reworded product text fails these cases instead of passing silently.
        private const string RollbackNotConfirmedText = "rollback was not confirmed";

        // TC04: Commit of the render SubTransaction returns a status other than
        // Committed.  That is an ordinary failure, not a success: the failure
        // is recorded, and no RollBack is attempted on a SubTransaction that
        // Commit has already ended (the stub refuses one, as Revit does, so such
        // an attempt would replace the original failure).  Only RolledBack is a
        // known discard, so only then is the geometry restored; Pending and
        // Error leave the generated layout possibly in the model and no
        // recovery SubTransaction may start (TC08 and TC09 check the decision).
        internal static void TestUnconfirmedRenderCommitTakesOrdinaryFailurePath()
        {
            TransactionStatus[] statuses =
            {
                TransactionStatus.RolledBack,
                TransactionStatus.Pending,
                TransactionStatus.Error
            };
            foreach (TransactionStatus status in statuses)
            {
                foreach (bool withSession in new[] { true, false })
                {
                    string label = "TC04 render commit " + status +
                        (withSession ? " with a session" : " without a session");
                    bool discardKnown = status == TransactionStatus.RolledBack;
                    Scenario scenario = NewScenario(1, withSession);
                    LinkFixture link = scenario.Links[0];
                    // Commit calls in order: the nested receipt (only with a
                    // session), then the render itself, then the recovery.
                    TransactionStatus?[] script = withSession
                        ? new TransactionStatus?[] { null, status }
                        : new TransactionStatus?[] { status };
                    SubTransaction.ScriptCommitStatusesForTests(script);

                    Exception thrown = ExecuteAndCapture(scenario);

                    Program.Assert(thrown == null,
                        label + ": the failure escaped Execute: " + thrown);
                    Program.Assert(SubTransaction.RollBackCountForTests == 0 &&
                        Document.PoisonAccessCountForTests == 0,
                        label + ": RollBack was called on a SubTransaction that Commit had ended");
                    if (discardKnown)
                    {
                        Program.Assert(FrameSuccessfulGeometryRepository.RestoreCountForTests == 1 &&
                            FrameSuccessfulGeometryRepository.LastLinkGuidForTests == link.LinkGuid,
                            label + ": the geometry restore did not run once for the link");
                        Program.Assert(SubTransaction.CommitCountForTests == (withSession ? 2 : 1),
                            label + ": the commits that returned Committed are not the receipt and the recovery");
                    }
                    else
                    {
                        Program.Assert(FrameSuccessfulGeometryRepository.RestoreCountForTests == 0 &&
                            SubTransaction.CreatedCountForTests == (withSession ? 2 : 1),
                            label + ": geometry recovery started although the layout rollback was not confirmed");
                        Program.Assert(SubTransaction.CommitCountForTests == (withSession ? 1 : 0),
                            label + ": the only commit that returned Committed should be the receipt");
                    }

                    string restoreText = discardKnown
                        ? FrameSuccessfulGeometryRepository.RestoreDetail
                        : RollbackNotConfirmedText;
                    string notConfirmed = "did not confirm the nested change (transaction status: " + status + ")";
                    if (withSession)
                    {
                        AssertFailedJournal(link, notConfirmed, restoreText, label);
                        Program.Assert(scenario.Session.PendingCount == 0,
                            label + ": the failed attempt stayed pending");
                    }
                    else
                    {
                        string latestError = File.ReadAllText(
                            Phase1ArtifactWriter.GetPath("RWP_Phase4_AutoReflow.last-error.txt"));
                        Program.Assert(latestError.Contains(link.LinkGuid.ToString("D")) &&
                            latestError.Contains(notConfirmed) && latestError.Contains(restoreText),
                            label + ": the failure report does not carry the commit outcome");
                        string latestSuccessPath = Phase1ArtifactWriter.GetPath("RWP_Phase4_AutoReflow.last.txt");
                        Program.Assert(!File.Exists(latestSuccessPath) ||
                            !File.ReadAllText(latestSuccessPath).Contains(link.LinkGuid.ToString("D")),
                            label + ": a success report was written for the unconfirmed commit");
                    }

                    if (status == TransactionStatus.RolledBack)
                    {
                        Program.Assert(link.Storage.WriteCount == 0,
                            label + ": a receipt that Revit rolled back with the render is still stored");
                    }

                    AssertReentryKeyReleased(label);
                }
            }
        }

        // TC05: ordinary cleanup that itself fails must not replace the failure
        // being handled, and a recovery whose Commit is not confirmed is an
        // incomplete restore, not a completed one.
        internal static void TestFailingOrdinaryCleanupKeepsOriginalFailure()
        {
            // The render SubTransaction is still Started when the renderer
            // fails, so the cleanup RollBack runs, and it throws.  A RollBack
            // that threw is not a known discard (TC07 covers the case where it
            // changed nothing), so the geometry recovery does not start.
            foreach (bool withSession in new[] { true, false })
            {
                string label = "TC05 render rollback fails" + (withSession ? " with a session" : " without a session");
                Scenario scenario = NewScenario(1, withSession);
                Exception original = NewOrdinary(label);
                Exception secondary = NewOrdinary("secondary " + label);
                NativeLayoutRenderer.RenderFaultForTests = original;
                SubTransaction.ScriptRollBackFaultsForTests(secondary);

                Exception thrown = ExecuteAndCapture(scenario);

                Program.Assert(thrown == null, label + ": the failure escaped Execute: " + thrown);
                Program.Assert(SubTransaction.RollBackCountForTests == 1 &&
                    FrameSuccessfulGeometryRepository.RestoreCountForTests == 0,
                    label + ": the cleanup RollBack did not run once, or the geometry restore ran after it threw");
                if (withSession)
                {
                    AssertFailedJournal(scenario.Links[0], original.Message, RollbackNotConfirmedText, label);
                    Program.Assert(!FailedRecordText(scenario.Links[0]).Contains(secondary.Message),
                        label + ": the failing RollBack replaced the original failure in the record");
                }
                else
                {
                    string latestError = File.ReadAllText(
                        Phase1ArtifactWriter.GetPath("RWP_Phase4_AutoReflow.last-error.txt"));
                    Program.Assert(latestError.Contains(original.Message) && !latestError.Contains(secondary.Message),
                        label + ": the failing RollBack replaced the original failure in the report");
                }

                AssertReentryKeyReleased(label);
            }

            // The recovery fails ordinarily, and its own RollBack fails too.
            foreach (bool withSession in new[] { true, false })
            {
                string label = "TC05 recovery rollback fails" + (withSession ? " with a session" : " without a session");
                Scenario scenario = NewScenario(1, withSession);
                Exception original = NewOrdinary(label);
                Exception restoreFault = NewOrdinary("restore " + label);
                Exception secondary = NewOrdinary("secondary " + label);
                NativeLayoutRenderer.RenderFaultForTests = original;
                FrameSuccessfulGeometryRepository.FaultForTests = restoreFault;
                // The first RollBack is the render SubTransaction's.
                SubTransaction.ScriptRollBackFaultsForTests(null, secondary);

                Exception thrown = ExecuteAndCapture(scenario);

                Program.Assert(thrown == null, label + ": the failure escaped Execute: " + thrown);
                Program.Assert(SubTransaction.RollBackCountForTests == 2,
                    label + ": the render and the recovery were not each rolled back once");
                if (withSession)
                {
                    AssertFailedJournal(scenario.Links[0], restoreFault.Message, original.Message, label);
                    Program.Assert(!FailedRecordText(scenario.Links[0]).Contains(secondary.Message),
                        label + ": the failing RollBack replaced the recovery failure in the record");
                }
                else
                {
                    string latestError = File.ReadAllText(
                        Phase1ArtifactWriter.GetPath("RWP_Phase4_AutoReflow.last-error.txt"));
                    Program.Assert(latestError.Contains(restoreFault.Message) && !latestError.Contains(secondary.Message),
                        label + ": the failing RollBack replaced the recovery failure in the report");
                }

                AssertReentryKeyReleased(label);
            }

            // The recovery's Commit is not confirmed: nothing to roll back, and
            // the restore must not count as complete.
            foreach (bool withSession in new[] { true, false })
            {
                string label = "TC05 recovery commit not confirmed" + (withSession ? " with a session" : " without a session");
                Scenario scenario = NewScenario(1, withSession);
                Exception original = NewOrdinary(label);
                NativeLayoutRenderer.RenderFaultForTests = original;
                // The renderer fails before any receipt or render commit, so the
                // recovery's Commit is the first one.
                SubTransaction.ScriptCommitStatusesForTests(TransactionStatus.Pending);

                Exception thrown = ExecuteAndCapture(scenario);

                Program.Assert(thrown == null, label + ": the failure escaped Execute: " + thrown);
                Program.Assert(SubTransaction.RollBackCountForTests == 1 &&
                    SubTransaction.CommitCountForTests == 0,
                    label + ": expected only the render rollback and no committed SubTransaction");
                string notConfirmed = "did not confirm the nested change (transaction status: Pending)";
                if (withSession)
                {
                    AssertFailedJournal(scenario.Links[0], original.Message, notConfirmed, label);
                    Program.Assert(FailedRecordText(scenario.Links[0]).Contains("RESTORE INCOMPLETE"),
                        label + ": an unconfirmed recovery commit was reported as a complete restore");
                }
                else
                {
                    string latestError = File.ReadAllText(
                        Phase1ArtifactWriter.GetPath("RWP_Phase4_AutoReflow.last-error.txt"));
                    Program.Assert(latestError.Contains(notConfirmed) && latestError.Contains("RESTORE INCOMPLETE"),
                        label + ": an unconfirmed recovery commit was reported as a complete restore");
                }

                AssertReentryKeyReleased(label);
            }
        }

        // TC07: the render fails and the cleanup RollBack fails before it
        // changes anything, so the SubTransaction is still Started and the
        // generated layout may still be in the model.  Opening the recovery
        // SubTransaction then would nest a second change into an open scope, so
        // no recovery starts, the failure report says the restore is
        // incomplete, and the original failure is the one that is recorded.
        // (TC05 covers a RollBack that fails after it restored the state; the
        // updater cannot tell the two apart, so both end the same way.)
        internal static void TestRenderRollbackThatChangedNothingBlocksRecovery()
        {
            foreach (bool withSession in new[] { true, false })
            {
                string label = "TC07 render rollback fails before changing anything" +
                    (withSession ? " with a session" : " without a session");
                Scenario scenario = NewScenario(1, withSession);
                LinkFixture link = scenario.Links[0];
                Exception original = NewOrdinary(label);
                Exception secondary = NewOrdinary("secondary " + label);
                NativeLayoutRenderer.RenderFaultForTests = original;
                SubTransaction.ScriptRollBackFaultsBeforeAnyChangeForTests(secondary);

                Exception thrown = ExecuteAndCapture(scenario);

                Program.Assert(thrown == null, label + ": the failure escaped Execute: " + thrown);
                Program.Assert(SubTransaction.RollBackCountForTests == 1 &&
                    SubTransaction.CreatedCountForTests == 1 &&
                    SubTransaction.CommitCountForTests == 0,
                    label + ": expected one render SubTransaction, one RollBack attempt and no commit");
                Program.Assert(FrameSuccessfulGeometryRepository.RestoreCountForTests == 0,
                    label + ": geometry recovery ran while the render SubTransaction was still open");
                Program.Assert(Document.PoisonAccessCountForTests == 0 && link.Storage.WriteCount == 0,
                    label + ": the document was accessed unexpectedly or a receipt was written");
                AssertRestoreDecision(link, withSession, false, label);
                string failureText = ReadFailureText(link, withSession);
                Program.Assert(failureText.Contains(original.Message) && !failureText.Contains(secondary.Message),
                    label + ": the failing RollBack replaced the original failure");
                Program.Assert(failureText.Contains(RollbackNotConfirmedText),
                    label + ": the report does not say that the layout rollback was not confirmed");
                if (withSession)
                {
                    AssertFailedJournal(link, original.Message, RollbackNotConfirmedText, label);
                    Program.Assert(scenario.Session.PendingCount == 0,
                        label + ": the failed attempt stayed pending");
                }

                AssertReentryKeyReleased(label);
            }
        }

        // TC08: Commit of the render SubTransaction returns Pending or Error.
        // The layout may be in the model, so the restore is incomplete and no
        // recovery SubTransaction starts.
        internal static void TestUnconfirmedRenderCommitIsAnIncompleteRestore()
        {
            foreach (TransactionStatus status in new[] { TransactionStatus.Pending, TransactionStatus.Error })
            {
                foreach (bool withSession in new[] { true, false })
                {
                    string label = "TC08 render commit " + status +
                        (withSession ? " with a session" : " without a session");
                    Scenario scenario = NewScenario(1, withSession);
                    LinkFixture link = scenario.Links[0];
                    // The nested receipt commits first (only with a session).
                    SubTransaction.ScriptCommitStatusesForTests(withSession
                        ? new TransactionStatus?[] { null, status }
                        : new TransactionStatus?[] { status });

                    Exception thrown = ExecuteAndCapture(scenario);

                    Program.Assert(thrown == null, label + ": the failure escaped Execute: " + thrown);
                    Program.Assert(FrameSuccessfulGeometryRepository.RestoreCountForTests == 0 &&
                        SubTransaction.CreatedCountForTests == (withSession ? 2 : 1) &&
                        SubTransaction.RollBackCountForTests == 0,
                        label + ": a recovery SubTransaction was opened, or RollBack was called on an ended one");
                    AssertRestoreDecision(link, withSession, false, label);
                    string failureText = ReadFailureText(link, withSession);
                    Program.Assert(failureText.Contains("did not confirm the nested change (transaction status: " + status + ")") &&
                        failureText.Contains(RollbackNotConfirmedText),
                        label + ": the report does not carry the commit status and the unconfirmed rollback");
                    if (withSession)
                    {
                        AssertFailedJournal(
                            link,
                            "did not confirm the nested change (transaction status: " + status + ")",
                            RollbackNotConfirmedText,
                            label);
                    }

                    AssertReentryKeyReleased(label);
                }
            }
        }

        // TC09: Commit of the render SubTransaction returns RolledBack, which is
        // a known discard.  The recovery runs, and the restore is reported as
        // done only when it completed.
        internal static void TestRolledBackRenderCommitStillRestoresGeometry()
        {
            foreach (bool restoreIncomplete in new[] { false, true })
            {
                foreach (bool withSession in new[] { true, false })
                {
                    string label = "TC09 render commit RolledBack" +
                        (restoreIncomplete ? " with an incomplete restore" : " with a complete restore") +
                        (withSession ? " with a session" : " without a session");
                    Scenario scenario = NewScenario(1, withSession);
                    LinkFixture link = scenario.Links[0];
                    FrameSuccessfulGeometryRepository.IncompleteForTests = restoreIncomplete;
                    SubTransaction.ScriptCommitStatusesForTests(withSession
                        ? new TransactionStatus?[] { null, TransactionStatus.RolledBack }
                        : new TransactionStatus?[] { TransactionStatus.RolledBack });

                    Exception thrown = ExecuteAndCapture(scenario);

                    Program.Assert(thrown == null, label + ": the failure escaped Execute: " + thrown);
                    Program.Assert(FrameSuccessfulGeometryRepository.RestoreCountForTests == 1 &&
                        FrameSuccessfulGeometryRepository.LastLinkGuidForTests == link.LinkGuid &&
                        SubTransaction.CreatedCountForTests == (withSession ? 3 : 2) &&
                        SubTransaction.RollBackCountForTests == 0,
                        label + ": the recovery did not run once after the known discard");
                    AssertRestoreDecision(link, withSession, !restoreIncomplete, label);
                    Program.Assert(!ReadFailureText(link, withSession).Contains(RollbackNotConfirmedText),
                        label + ": the report says the layout rollback was not confirmed after a RolledBack commit");
                    AssertReentryKeyReleased(label);
                }
            }
        }

        // TC10: the failure happens before the render SubTransaction exists
        // (reading the source, validating).  There is nothing to discard, so the
        // recovery runs exactly as it did before the commit entry existed.
        internal static void TestFailureBeforeRenderStartStillRestoresGeometry()
        {
            string[] stages = { "reading the source", "validating the layout" };
            foreach (string stage in stages)
            {
                foreach (bool withSession in new[] { true, false })
                {
                    string label = "TC10 failure while " + stage +
                        (withSession ? " with a session" : " without a session");
                    Scenario scenario = NewScenario(1, withSession);
                    LinkFixture link = scenario.Links[0];
                    Exception original = NewOrdinary(label);
                    if (stage == "reading the source")
                    {
                        DocxImportService.FaultForTests = original;
                    }
                    else
                    {
                        NativeLayoutRenderer.ValidateFaultForTests = original;
                    }

                    Exception thrown = ExecuteAndCapture(scenario);

                    Program.Assert(thrown == null, label + ": the failure escaped Execute: " + thrown);
                    Program.Assert(FrameSuccessfulGeometryRepository.RestoreCountForTests == 1 &&
                        FrameSuccessfulGeometryRepository.LastLinkGuidForTests == link.LinkGuid &&
                        NativeLayoutRenderer.RenderCountForTests == 0,
                        label + ": the recovery did not run once, or the renderer ran");
                    Program.Assert(SubTransaction.CreatedCountForTests == 1 &&
                        SubTransaction.CommitCountForTests == 1 &&
                        SubTransaction.RollBackCountForTests == 0,
                        label + ": the only SubTransaction should be the committed recovery");
                    AssertRestoreDecision(link, withSession, true, label);
                    Program.Assert(ReadFailureText(link, withSession).Contains(original.Message),
                        label + ": the report does not carry the original failure");
                    if (withSession)
                    {
                        AssertFailedJournal(link, original.Message, FrameSuccessfulGeometryRepository.RestoreDetail, label);
                    }

                    AssertReentryKeyReleased(label);
                }
            }
        }

        // TC16: a RollBack that returns instead of throwing, but with a status
        // other than RolledBack (Pending while failure handling is delayed, or
        // Error).  For the render SubTransaction that is not a known discard:
        // the layout may still be in the model, so no recovery starts and the
        // restore is reported incomplete, with the original failure kept.  The
        // recovery's own RollBack answer is not needed: the restore it belongs
        // to is already reported as failed.
        internal static void TestUnconfirmedRollBackStatusKeepsRecoveryClosed()
        {
            foreach (TransactionStatus status in new[] { TransactionStatus.Pending, TransactionStatus.Error })
            {
                foreach (bool withSession in new[] { true, false })
                {
                    string label = "TC16 render rollback returns " + status +
                        (withSession ? " with a session" : " without a session");
                    Scenario scenario = NewScenario(1, withSession);
                    LinkFixture link = scenario.Links[0];
                    Exception original = NewOrdinary(label);
                    NativeLayoutRenderer.RenderFaultForTests = original;
                    SubTransaction.ScriptRollBackStatusesForTests(status);

                    Exception thrown = ExecuteAndCapture(scenario);

                    Program.Assert(thrown == null, label + ": the failure escaped Execute: " + thrown);
                    Program.Assert(SubTransaction.RollBackCountForTests == 1 &&
                        SubTransaction.CreatedCountForTests == 1 &&
                        SubTransaction.CommitCountForTests == 0,
                        label + ": expected one render SubTransaction, one RollBack and no commit");
                    Program.Assert(FrameSuccessfulGeometryRepository.RestoreCountForTests == 0,
                        label + ": geometry recovery ran although the layout rollback was not confirmed");
                    Program.Assert(Document.PoisonAccessCountForTests == 0 && link.Storage.WriteCount == 0,
                        label + ": the document was accessed unexpectedly or a receipt was written");
                    AssertRestoreDecision(link, withSession, false, label);
                    string failureText = ReadFailureText(link, withSession);
                    Program.Assert(failureText.Contains(original.Message) &&
                        failureText.Contains(RollbackNotConfirmedText),
                        label + ": the report does not carry the original failure and the unconfirmed rollback");
                    if (withSession)
                    {
                        AssertFailedJournal(link, original.Message, RollbackNotConfirmedText, label);
                        Program.Assert(scenario.Session.PendingCount == 0,
                            label + ": the failed attempt stayed pending");
                    }

                    AssertReentryKeyReleased(label);
                }
            }

            // The render rolled back normally and the recovery fails: its own
            // RollBack returns Pending.  The restore stays incomplete and the
            // failure it carries is the recovery failure, not a rollback one.
            foreach (bool withSession in new[] { true, false })
            {
                string label = "TC16 recovery rollback returns Pending" +
                    (withSession ? " with a session" : " without a session");
                Scenario scenario = NewScenario(1, withSession);
                LinkFixture link = scenario.Links[0];
                Exception original = NewOrdinary(label);
                Exception restoreFault = NewOrdinary("restore " + label);
                NativeLayoutRenderer.RenderFaultForTests = original;
                FrameSuccessfulGeometryRepository.FaultForTests = restoreFault;
                // The first RollBack is the render SubTransaction's.
                SubTransaction.ScriptRollBackStatusesForTests(null, TransactionStatus.Pending);

                Exception thrown = ExecuteAndCapture(scenario);

                Program.Assert(thrown == null, label + ": the failure escaped Execute: " + thrown);
                Program.Assert(SubTransaction.RollBackCountForTests == 2 &&
                    FrameSuccessfulGeometryRepository.RestoreCountForTests == 1,
                    label + ": the render and the recovery were not each rolled back once");
                AssertRestoreDecision(link, withSession, false, label);
                string failureText = ReadFailureText(link, withSession);
                Program.Assert(failureText.Contains(original.Message) && failureText.Contains(restoreFault.Message),
                    label + ": the report does not carry the render and the recovery failures");
                AssertReentryKeyReleased(label);
            }
        }

        // TC17: two links, and the one processed first ends with its render
        // SubTransaction not confirmed as ended (a RollBack that returns
        // Pending or Error or throws, or a Commit that returns Pending).  Its
        // changes may still be in the model, so the other link must not be
        // read, validated, rendered or recorded, and no further SubTransaction
        // may start.  The first link keeps its ordinary failure report.  The
        // enumeration order of the links is not assumed: the test reads which
        // one was prepared first.
        internal static void TestUnconfirmedRenderCleanupStopsRemainingLinks()
        {
            string[] causes =
            {
                "RollBack returns Pending",
                "RollBack returns Error",
                "RollBack throws",
                "Commit returns Pending"
            };
            foreach (string cause in causes)
            {
                foreach (bool withSession in new[] { true, false })
                {
                    string label = "TC17 render " + cause +
                        (withSession ? " with a session" : " without a session");
                    Scenario scenario = NewScenario(2, withSession);
                    Exception original = NewOrdinary(label);
                    int expectedSubTransactions = 1;
                    string firstFailureText = original.Message;
                    if (cause == "Commit returns Pending")
                    {
                        // Commit calls in order: the nested receipt (only with
                        // a session), then the render itself.
                        SubTransaction.ScriptCommitStatusesForTests(withSession
                            ? new TransactionStatus?[] { null, TransactionStatus.Pending }
                            : new TransactionStatus?[] { TransactionStatus.Pending });
                        expectedSubTransactions = withSession ? 2 : 1;
                        firstFailureText = "did not confirm the nested change (transaction status: Pending)";
                    }
                    else
                    {
                        NativeLayoutRenderer.RenderFaultForTests = original;
                        if (cause == "RollBack throws")
                        {
                            SubTransaction.ScriptRollBackFaultsForTests(NewOrdinary("secondary " + label));
                        }
                        else
                        {
                            SubTransaction.ScriptRollBackStatusesForTests(
                                cause == "RollBack returns Pending" ? TransactionStatus.Pending : TransactionStatus.Error);
                        }
                    }

                    Exception thrown = ExecuteAndCapture(scenario);

                    Program.Assert(thrown == null, label + ": the failure escaped Execute: " + thrown);
                    LinkFixture first = FirstProcessed(scenario, label);
                    LinkFixture other = OtherThan(scenario, first);
                    // A Commit that is not confirmed comes after the first link's
                    // own link and baseline bookkeeping, a failed render before it.
                    AssertRemainingLinkSkipped(
                        scenario,
                        first,
                        other,
                        expectedSubTransactions,
                        cause == "Commit returns Pending" ? 1 : 0,
                        label);
                    Program.Assert(FrameSuccessfulGeometryRepository.RestoreCountForTests == 0,
                        label + ": geometry recovery ran although the layout cleanup was not confirmed");
                    AssertRestoreDecision(first, withSession, false, label);
                    string failureText = ReadFailureText(first, withSession);
                    Program.Assert(failureText.Contains(firstFailureText) &&
                        failureText.Contains(RollbackNotConfirmedText),
                        label + ": the first link's report does not carry its failure and the unconfirmed rollback");
                    if (withSession)
                    {
                        AssertFailedJournal(first, firstFailureText, RollbackNotConfirmedText, label);
                    }
                }
            }
        }

        // TC18: two links, and the geometry recovery of the one processed first
        // fails while its own SubTransaction cannot be confirmed as ended (a
        // RollBack that returns Pending or Error or throws, or a Commit that
        // returns Pending).  The render itself was rolled back normally, so the
        // recovery did start, and the other link must still be left alone.
        internal static void TestUnconfirmedRecoveryCleanupStopsRemainingLinks()
        {
            string[] causes =
            {
                "RollBack returns Pending",
                "RollBack returns Error",
                "RollBack throws",
                "Commit returns Pending"
            };
            foreach (string cause in causes)
            {
                foreach (bool withSession in new[] { true, false })
                {
                    string label = "TC18 recovery " + cause +
                        (withSession ? " with a session" : " without a session");
                    Scenario scenario = NewScenario(2, withSession);
                    Exception original = NewOrdinary(label);
                    Exception restoreFault = NewOrdinary("restore " + label);
                    NativeLayoutRenderer.RenderFaultForTests = original;
                    int expectedRollBacks = 2;
                    string recoveryFailureText = restoreFault.Message;
                    if (cause == "Commit returns Pending")
                    {
                        // The render fails before any receipt or render commit,
                        // so the recovery's Commit is the first one.  Nothing
                        // is rolled back for it: Commit already ended it.
                        SubTransaction.ScriptCommitStatusesForTests(TransactionStatus.Pending);
                        expectedRollBacks = 1;
                        recoveryFailureText = "did not confirm the nested change (transaction status: Pending)";
                    }
                    else
                    {
                        FrameSuccessfulGeometryRepository.FaultForTests = restoreFault;
                        // The first RollBack is the render SubTransaction's and
                        // is confirmed.
                        if (cause == "RollBack throws")
                        {
                            SubTransaction.ScriptRollBackFaultsForTests(null, NewOrdinary("secondary " + label));
                        }
                        else
                        {
                            SubTransaction.ScriptRollBackStatusesForTests(
                                null,
                                cause == "RollBack returns Pending" ? TransactionStatus.Pending : TransactionStatus.Error);
                        }
                    }

                    Exception thrown = ExecuteAndCapture(scenario);

                    Program.Assert(thrown == null, label + ": the failure escaped Execute: " + thrown);
                    LinkFixture first = FirstProcessed(scenario, label);
                    LinkFixture other = OtherThan(scenario, first);
                    AssertRemainingLinkSkipped(scenario, first, other, 2, 0, label);
                    Program.Assert(SubTransaction.RollBackCountForTests == expectedRollBacks &&
                        SubTransaction.CommitCountForTests == 0 &&
                        FrameSuccessfulGeometryRepository.RestoreCountForTests == 1 &&
                        FrameSuccessfulGeometryRepository.LastLinkGuidForTests == first.LinkGuid,
                        label + ": the first link's render rollback and recovery did not run once each");
                    AssertRestoreDecision(first, withSession, false, label);
                    string failureText = ReadFailureText(first, withSession);
                    Program.Assert(failureText.Contains(original.Message) &&
                        failureText.Contains(recoveryFailureText) &&
                        !failureText.Contains(RollbackNotConfirmedText),
                        label + ": the first link's report does not carry the render and the recovery failures");
                    if (withSession)
                    {
                        AssertFailedJournal(first, original.Message, recoveryFailureText, label);
                    }
                }
            }
        }

        // TC19: the control for TC17 and TC18.  The first link's render fails
        // and the layout discard is confirmed, so its geometry is restored and
        // the next link still runs to a success.  Only the first render
        // fails; the renderer stand-in reads its call count to tell them apart.
        internal static void TestConfirmedDiscardLetsTheNextLinkRun()
        {
            foreach (bool withSession in new[] { true, false })
            {
                string label = "TC19 confirmed discard" + (withSession ? " with a session" : " without a session");
                Scenario scenario = NewScenario(2, withSession);
                Exception original = NewOrdinary(label);
                NativeLayoutRenderer.RenderFaultForTests = original;
                NativeLayoutRenderer.RenderObserverForTests = delegate(Document observed)
                {
                    if (NativeLayoutRenderer.RenderCountForTests > 1)
                    {
                        NativeLayoutRenderer.RenderFaultForTests = null;
                    }
                };

                Exception thrown = ExecuteAndCapture(scenario);

                Program.Assert(thrown == null, label + ": the failure escaped Execute: " + thrown);
                LinkFixture first = FirstProcessed(scenario, label);
                LinkFixture other = OtherThan(scenario, first);
                IList<string> prepared = DocxImportService.ReadPathsForTests;
                Program.Assert(prepared.Count == 2 &&
                    NativeLayoutRenderer.ValidateCountForTests == 2 &&
                    NativeLayoutRenderer.RenderCountForTests == 2,
                    label + ": the next link was not processed after a confirmed discard");
                Program.Assert(FrameSuccessfulGeometryRepository.RestoreCountForTests == 1 &&
                    FrameSuccessfulGeometryRepository.LastLinkGuidForTests == first.LinkGuid,
                    label + ": the geometry restore did not run for exactly the failed link");
                Program.Assert(SubTransaction.RollBackCountForTests == 1 &&
                    SubTransaction.CommitCountForTests == (withSession ? 3 : 2) &&
                    SubTransaction.CreatedCountForTests == (withSession ? 4 : 3),
                    label + ": unexpected SubTransaction counts for one failed and one succeeded link");
                Program.Assert(ManagedFrameRepository.UpsertImportLinkCountForTests == 1 &&
                    LinkRenderStateRepository.MarkSuccessfulCountForTests == 1,
                    label + ": the next link did not complete its render");
                AssertRestoreDecision(first, withSession, true, label);
                if (withSession)
                {
                    AssertFailedJournal(first, original.Message, FrameSuccessfulGeometryRepository.RestoreDetail, label);
                    Program.Assert(other.Storage.WriteCount == 1 && first.Storage.WriteCount == 0 &&
                        scenario.Session.PendingCount == 1 &&
                        scenario.Session.GetPendingAttempts(scenario.Document).Single().LinkGuid == other.LinkGuid,
                        label + ": the next link did not leave its receipt and its one pending attempt");
                }
                else
                {
                    string latest = File.ReadAllText(Phase1ArtifactWriter.GetPath("RWP_Phase4_AutoReflow.last.txt"));
                    Program.Assert(latest.Contains(other.LinkGuid.ToString("D")),
                        label + ": the success report was not written for the next link");
                }

                AssertReentryKeyReleased(label);
            }
        }

        // TC20: this control flow only proves that a completed restore releases
        // the link guard for a later Execute call. It does not prove when, or
        // whether, Revit invokes the updater again.
        internal static void TestRestoredLinkCanRenderOnLaterExecuteControlFlowOnly()
        {
            string label = "TC20 control flow only; Revit updater invocation timing is not tested";
            Scenario scenario = NewScenario(1, false);
            LinkFixture link = scenario.Links[0];
            Exception original = NewOrdinary(label);
            NativeLayoutRenderer.RenderFaultForTests = original;

            Exception thrown = ExecuteAndCapture(scenario);

            Program.Assert(thrown == null, label + ": the failed reflow escaped Execute: " + thrown);
            Program.Assert(NativeLayoutRenderer.RenderCountForTests == 1 &&
                FrameSuccessfulGeometryRepository.RestoreCountForTests == 1 &&
                FrameSuccessfulGeometryRepository.LastLinkGuidForTests == link.LinkGuid,
                label + ": the first call did not fail and complete geometry restore for the same link");
            Program.Assert(LinkRenderStateRepository.MarkSuccessfulCountForTests == 0 &&
                ManagedFrameRepository.UpsertImportLinkCountForTests == 0,
                label + ": the failed attempt was recorded as successful");
            AssertRestoreDecision(link, false, true, label);

            NativeLayoutRenderer.RenderFaultForTests = null;
            thrown = ExecuteAndCapture(scenario);

            Program.Assert(thrown == null, label + ": the later reflow escaped Execute: " + thrown);
            Program.Assert(NativeLayoutRenderer.RenderCountForTests == 2 &&
                NativeLayoutRenderer.ValidateCountForTests == 2,
                label + ": the later Execute did not render the restored link again");
            Program.Assert(LinkRenderStateRepository.MarkSuccessfulCountForTests == 1 &&
                ManagedFrameRepository.UpsertImportLinkCountForTests == 1,
                label + ": the later successful attempt was not recorded");
            AssertReentryKeyReleased(label);
        }

        internal static void TestReadBackFailureIsReportedAsIncomplete()
        {
            string label = "TC21 read-back failure reports incomplete restore";
            Scenario scenario = NewScenario(1, false);
            LinkFixture link = scenario.Links[0];
            NativeLayoutRenderer.RenderFaultForTests = NewOrdinary(label);
            FrameSuccessfulGeometryRepository.ReadBackFaultForTests =
                new InvalidOperationException("synthetic geometry read-back failure");

            Exception thrown = ExecuteAndCapture(scenario);

            Program.Assert(thrown == null, label + ": the ordinary failure escaped Execute: " + thrown);
            string report = ReadFailureText(link, false);
            Program.Assert(report.Contains("RESTORE INCOMPLETE: keep the worksharing deployment gate closed.") &&
                !report.Contains("RESTORED: no layout from the failed reflow was kept"),
                label + ": the report did not contain only RESTORE INCOMPLETE");
            Program.Assert(FrameSuccessfulGeometryRepository.ReadBackCountForTests == 1 &&
                Object.ReferenceEquals(FrameSuccessfulGeometryRepository.LastRestoreResultForTests,
                    FrameSuccessfulGeometryRepository.LastReadBackResultForTests) &&
                !FrameSuccessfulGeometryRepository.LastReadBackResultForTests.IsComplete,
                label + ": read-back did not mark the restore result used by the report incomplete");
        }

        internal static void TestReadBackRunsBetweenRecoveryRegenerateAndCommit()
        {
            string label = "TC22 read-back ordering and shared result";
            Scenario scenario = NewScenario(1, false);
            LinkFixture link = scenario.Links[0];
            NativeLayoutRenderer.RenderFaultForTests = NewOrdinary(label);

            Exception thrown = ExecuteAndCapture(scenario);

            Program.Assert(thrown == null, label + ": the ordinary failure escaped Execute: " + thrown);
            List<string> log = SyntheticCallLog.Snapshot();
            int regenerate = log.LastIndexOf(SyntheticCallLog.Regenerate);
            int readBack = log.LastIndexOf(RwpB01EvidenceTests.StandInCall.GeometryReadBack);
            int commit = log.LastIndexOf(SyntheticCallLog.SubTransactionCommit);
            Program.Assert(regenerate >= 0 && readBack > regenerate && commit > readBack,
                label + ": read-back was not between the recovery Regenerate and commit: " +
                String.Join(", ", log));
            Program.Assert(FrameSuccessfulGeometryRepository.ReadBackRegenerateCountForTests ==
                    scenario.Document.RegenerateCallCountForTests &&
                FrameSuccessfulGeometryRepository.ReadBackCommitCountForTests + 1 ==
                    SubTransaction.CommitCountForTests &&
                Object.ReferenceEquals(FrameSuccessfulGeometryRepository.LastRestoreResultForTests,
                    FrameSuccessfulGeometryRepository.LastReadBackResultForTests),
                label + ": read-back did not use the post-Regenerate, pre-commit restore result");
            AssertRestoreDecision(link, false, true, label);
        }

        // The link the updater prepared first, read from the order of the
        // source reads instead of assumed from the enumeration order.
        private static LinkFixture FirstProcessed(Scenario scenario, string label)
        {
            IList<string> prepared = DocxImportService.ReadPathsForTests;
            Program.Assert(prepared.Count > 0, label + ": no link was prepared at all");
            string firstPath = prepared[0];
            return scenario.Links.Single(item => item.Link.SourcePath == firstPath);
        }

        private static LinkFixture OtherThan(Scenario scenario, LinkFixture link)
        {
            return scenario.Links.Single(item => !Object.ReferenceEquals(item, link));
        }

        // What must hold once the loop stopped at the first link: the other
        // link was not read, looked up, validated, rendered, recorded or
        // written, and no SubTransaction beyond the first link's own started.
        // The bookkeeping count is what the first link itself leaves (one when
        // its render finished before the failing Commit, otherwise none), so a
        // second link's bookkeeping shows up as a larger number.
        private static void AssertRemainingLinkSkipped(
            Scenario scenario,
            LinkFixture first,
            LinkFixture other,
            int expectedSubTransactions,
            int expectedFirstLinkBookkeeping,
            string label)
        {
            IList<string> prepared = DocxImportService.ReadPathsForTests;
            Program.Assert(prepared.Count == 1 && prepared[0] == first.Link.SourcePath,
                label + ": the other link was prepared after the unconfirmed cleanup: " + String.Join(", ", prepared));
            Program.Assert(ManagedFrameRepository.GetImportLinksCountForTests == 1 &&
                NativeLayoutRenderer.ValidateCountForTests == 1 &&
                NativeLayoutRenderer.RenderCountForTests == 1,
                label + ": the other link was looked up, validated or rendered after the unconfirmed cleanup");
            Program.Assert(SubTransaction.CreatedCountForTests == expectedSubTransactions,
                label + ": a SubTransaction started after the unconfirmed cleanup (" +
                SubTransaction.CreatedCountForTests + " created, " + expectedSubTransactions + " expected)");
            Program.Assert(other.Storage.WriteCount == 0 &&
                ManagedFrameRepository.UpsertImportLinkCountForTests == expectedFirstLinkBookkeeping &&
                LinkRenderStateRepository.MarkSuccessfulCountForTests == expectedFirstLinkBookkeeping &&
                LayoutInputFingerprintService.ComputeCountForTests == expectedFirstLinkBookkeeping,
                label + ": link or baseline bookkeeping ran for the other link after the unconfirmed cleanup");
            Program.Assert(!Program.ReadAllGeneratedText().Contains(other.LinkGuid.ToString("D")),
                label + ": a report or evidence record was written for the other link");
            if (scenario.Session != null)
            {
                Program.Assert(scenario.Session.PendingCount == 0,
                    label + ": the failed attempt stayed pending, or the other link registered one");
            }

            AssertReentryKeyReleased(label);
        }

        // The failure report of a failed link: the FAILED journal record with a
        // session, the legacy latest-error file without one.
        private static string ReadFailureText(LinkFixture link, bool withSession)
        {
            if (withSession)
            {
                return FailedRecordText(link);
            }

            string latestError = File.ReadAllText(
                Phase1ArtifactWriter.GetPath("RWP_Phase4_AutoReflow.last-error.txt"));
            Program.Assert(latestError.Contains(link.LinkGuid.ToString("D")),
                "the failure report was not written for the link");
            return latestError;
        }

        // The failure report says RESTORED or RESTORE INCOMPLETE, never both.
        private static void AssertRestoreDecision(LinkFixture link, bool withSession, bool expectRestored, string label)
        {
            string report = ReadFailureText(link, withSession);
            bool restored = report.Contains("RESTORED: no layout from the failed reflow was kept, and the frame width and height read back as the last successful values.");
            bool incomplete = report.Contains("RESTORE INCOMPLETE: keep the worksharing deployment gate closed.");
            Program.Assert(restored == expectRestored && incomplete == !expectRestored,
                label + ": the failure report says " +
                (restored ? "RESTORED" : String.Empty) + (incomplete ? " RESTORE INCOMPLETE" : String.Empty) +
                " but " + (expectRestored ? "RESTORED" : "RESTORE INCOMPLETE") + " was expected");
        }

        private static string FailedRecordText(LinkFixture link)
        {
            return Program.JournalTextsForToken(link.LinkGuid)
                .First(text => text.Contains("\"eventKind\":\"FAILED\""));
        }

        // Self-check of the harness: "no access after the fatal failure" is only
        // evidence if every instrumented member is counted once the document is
        // poisoned, a swallowed attempt included, while the owner's RollBack is
        // counted apart and still runs.
        private static void AssertPoisonModelRejectsAndCountsEveryAccess()
        {
            ResetFixtureState();
            Document document = new Document("rf-user", "RF poison self-check");
            FamilyInstance frame = new FamilyInstance(document, NextElementId());
            SubTransaction owned = new SubTransaction(document);
            owned.Start();
            Func<object>[] reads =
            {
                () => owned.GetStatus(),
                () => document.Application,
                () => document.Title,
                () => document.PathName,
                () => document.IsValidObject,
                () => document.IsModifiable,
                () => document.IsWorkshared,
                () => document.GetElement(new ElementId(1)),
                () => document.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType),
                () => document.GetHashCode(),
                () => document.Equals(document),
                () => frame.Id,
                () => frame.Name,
                () => frame.Location,
                () => frame.Symbol,
                () => frame.GetTypeId(),
                () => frame.LookupParameter("any")
            };
            foreach (Func<object> read in reads)
            {
                read();
            }

            Program.Assert(Document.PoisonAccessCountForTests == 0,
                "harness self-check: an access to a healthy document was rejected");

            document.PoisonForTests();
            foreach (Func<object> read in reads)
            {
                // Program.Assert throws InvalidOperationException too, so a
                // failed assertion inside the try would be swallowed by the
                // catch below.  The flag is asserted after the try instead.
                bool rejected = false;
                try
                {
                    read();
                }
                catch (InvalidOperationException)
                {
                    // Rejected, and swallowed on purpose: it must still be counted.
                    rejected = true;
                }

                Program.Assert(rejected, "harness self-check: a poisoned access was not rejected");
            }

            bool regenerateRejected = false;
            try
            {
                document.Regenerate();
            }
            catch (InvalidOperationException)
            {
                regenerateRejected = true;
            }

            Program.Assert(regenerateRejected, "harness self-check: a poisoned Regenerate was not rejected");

            Program.Assert(Document.PoisonAccessCountForTests == reads.Length + 1,
                "harness self-check: swallowed accesses were not all counted: " +
                String.Join(", ", Document.PoisonAccessLogForTests));
            owned.RollBack();
            Program.Assert(SubTransaction.RollBackAfterPoisonCountForTests == 1 &&
                Document.PoisonAccessCountForTests == reads.Length + 1,
                "harness self-check: the owner's RollBack was counted as a document access");
            document.ClearPoisonForTests();
            document.GetHashCode();
            Program.Assert(Document.PoisonAccessCountForTests == reads.Length + 1,
                "harness self-check: clearing the poison did not allow access again");
        }

        private static Scenario NewFatalScenario(string label)
        {
            Scenario scenario = NewScenario(1, true);
            Exception fatal = NewFatal(label);
            NativeLayoutRenderer.RegenerateCallsInRenderForTests = 1;
            scenario.Document.ScriptRegenerateForTests(fatal);
            AssertSameException(ExecuteAndCapture(scenario), fatal, label);
            AssertStoppedAtFatal(scenario, label);
            // Interval two begins here.
            scenario.Document.ClearPoisonForTests();
            Program.Assert(scenario.Session.GetPendingAttempts(scenario.Document).Count == 1,
                label + ": the fatal run did not leave exactly one pending attempt");
            return scenario;
        }

        private static void AssertEndedUnconfirmed(
            OperationEvidenceSession session,
            OperationEvidenceAttempt attempt,
            string label)
        {
            Program.Assert(session.PendingCount == 0 && attempt.State != null &&
                attempt.State.TransactionOutcome == EvidenceTransactionOutcome.UNCONFIRMED &&
                attempt.State.BusinessOutcome == EvidenceBusinessOutcome.FAILED &&
                !attempt.State.CanPublishSuccess,
                label + ": the fatal attempt did not end FAILED and UNCONFIRMED");
            Program.Assert(Program.AnyJournalForAttempt(attempt.AttemptId, "\"eventKind\":\"UNCONFIRMED\"") &&
                !Program.AnyJournalForAttempt(attempt.AttemptId, "\"eventKind\":\"COMMIT_OBSERVED\""),
                label + ": the journal does not hold a plain UNCONFIRMED record for the fatal attempt");
        }

        // The failure record of a failed link carries FAILED and UNCONFIRMED and
        // the test-controlled texts of the failure and of the restore result.
        private static void AssertFailedJournal(LinkFixture link, string failureText, string restoreText, string label)
        {
            // The journal helper matches any GUID text; a link GUID is in every
            // record of that link.
            IList<string> records = Program.JournalTextsForToken(link.LinkGuid);
            string failed = records.FirstOrDefault(text => text.Contains("\"eventKind\":\"FAILED\""));
            Program.Assert(failed != null &&
                failed.Contains("\"businessOutcome\":\"FAILED\"") &&
                failed.Contains("\"transactionOutcome\":\"UNCONFIRMED\"") &&
                failed.Contains(failureText) && failed.Contains(restoreText),
                label + ": no FAILED and UNCONFIRMED record holds the failure and restore texts");
            Program.Assert(!records.Any(text => text.Contains("\"eventKind\":\"COMMIT_OBSERVED\"")),
                label + ": a failed link has a commit record");
        }

        private static Scenario NewScenario(int linkCount, bool withSession)
        {
            ResetFixtureState();
            Scenario scenario = new Scenario();
            scenario.Document = new Document("rf-user", "RF " + Guid.NewGuid().ToString("N"));
            scenario.Session = withSession ? new OperationEvidenceSession() : null;
            for (int index = 0; index < linkCount; index++)
            {
                scenario.Links.Add(AddLink(scenario.Document));
            }

            scenario.Updater = new FrameReflowUpdater(new AddInId(Guid.NewGuid()), scenario.Session);
            return scenario;
        }

        private static LinkFixture AddLink(Document document)
        {
            LinkFixture fixture = new LinkFixture();
            fixture.LinkGuid = Guid.NewGuid();
            int frameElementId = NextElementId();
            fixture.Storage = new DataStorage(NextElementId(), "rf-storage-" + fixture.LinkGuid.ToString("N"));
            ManagedFrameRepository.AddImportLinkStorage(document, fixture.LinkGuid, fixture.Storage);
            fixture.Link = new ImportLinkRecord
            {
                LinkGuid = fixture.LinkGuid,
                SourcePath = "rf-source-" + fixture.LinkGuid.ToString("N") + ".docx",
                SourceHash = OldSourceHash,
                SheetId = new ElementId(NextElementId()),
                ParserVersion = "test-old-parser-version",
                LastRefreshUtcTicks = 0
            };
            fixture.Frame = new ManagedFrameRecord
            {
                FrameGuid = Guid.NewGuid(),
                FrameId = new ElementId(frameElementId),
                FlowOrder = 0,
                RequiredViewScale = 1
            };
            fixture.FrameElement = new FamilyInstance(document, frameElementId);
            document.AddElementForTests(fixture.FrameElement);
            FrameLinkMetadata.BindForTests(fixture.FrameElement, fixture.LinkGuid);
            ManagedFrameRepository.AddImportLinkForTests(document, fixture.Link);
            ManagedFrameRepository.AddManagedFrameForTests(document, fixture.LinkGuid, fixture.Frame);
            return fixture;
        }

        private static Program.TestContext ContextFor(Scenario scenario, LinkFixture link)
        {
            return new Program.TestContext
            {
                Document = scenario.Document,
                Storage = link.Storage,
                Link = link.LinkGuid
            };
        }

        private static int NextElementId()
        {
            return _nextElementId++;
        }

        // Every case starts from a clean fixture.  Schema state is reset
        // because B01-S10 leaves a deliberately conflicting receipt schema
        // registered.
        private static void ResetFixtureState()
        {
            Autodesk.Revit.ApplicationServices.Application.GetFailureDefinitionRegistry().ResetForTests();
            ManagedFrameRepository.ResetForTests();
            Schema.ResetForTests();
            Document.ResetPoisonStateForTests();
            Document.ThrowOnPoisonAccessForTests = true;
            SubTransaction.ResetCountersForTests();
            TransactionGroup.ResetForTests();
            DataStorage.ResetForTests();
            SyntheticCallLog.Reset();
            TaskDialog.ResetShowCountForTests();
            NativeLayoutRenderer.ResetForTests();
            DocxImportService.ResetForTests();
            FrameSuccessfulGeometryRepository.ResetForTests();
            LinkRenderStateRepository.ResetForTests();
            LayoutInputFingerprintService.ResetForTests();
            FrameLinkMetadata.ResetForTests();
        }

        private static Exception NewOrdinary(string label)
        {
            return new InvalidOperationException("test ordinary failure: " + label);
        }

        private static Exception NewFatal(string label)
        {
            return new Autodesk.Revit.Exceptions.RegenerationFailedException(
                "test fatal regeneration failure: " + label);
        }

        private static Exception ExecuteAndCapture(Scenario scenario)
        {
            return ExecuteAndCapture(scenario, scenario.Document);
        }

        private static Exception ExecuteAndCapture(Scenario scenario, Document runDocument)
        {
            List<ElementId> changed = scenario.Links
                .Select(item => item.FrameElement.IdForTests)
                .ToList();
            try
            {
                scenario.Updater.Execute(new UpdaterData(runDocument, changed));
                return null;
            }
            catch (Exception exception)
            {
                return exception;
            }
        }

        private static void AssertSameException(Exception thrown, Exception expected, string label)
        {
            Program.Assert(thrown != null,
                label + ": Execute returned normally instead of handing the failure to Revit");
            Program.Assert(Object.ReferenceEquals(thrown, expected),
                label + ": Execute threw " + thrown.GetType().Name + " (" + thrown.Message +
                ") instead of the expected exception");
        }

        // Everything that must hold for a fresh scenario once a fatal failure
        // has reached the caller.
        private static void AssertStoppedAtFatal(Scenario scenario, string label)
        {
            AssertNoDocumentAccessAfterFatal(scenario.Document, label);
            AssertNoSuccessBookkeeping(label);
            AssertReentryKeyReleased(label);
            foreach (LinkFixture link in scenario.Links)
            {
                Program.Assert(link.Storage.WriteCount == 0, label + ": a receipt was written");
            }

            string generated = Program.ReadAllGeneratedText();
            foreach (LinkFixture link in scenario.Links)
            {
                Program.Assert(!generated.Contains(link.LinkGuid.ToString("D")),
                    label + ": a report or evidence record was written for a link");
            }
        }

        private static void AssertNoDocumentAccessAfterFatal(Document document, string label)
        {
            // Zero rejected accesses only means something if the document was
            // really poisoned, so a fixture that never raised the fatal
            // failure is caught here.
            Program.Assert(document.IsPoisonedForTests,
                label + ": the fatal failure never poisoned the document (fixture error)");
            Program.Assert(Document.PoisonAccessCountForTests == 0,
                label + ": the document or an element was accessed after the fatal failure: " +
                String.Join(", ", Document.PoisonAccessLogForTests));
            Program.Assert(TaskDialog.ShowCountForTests == 0,
                label + ": a dialog was shown after the fatal failure");
        }

        private static void AssertNoSuccessBookkeeping(string label)
        {
            Program.Assert(LinkRenderStateRepository.MarkSuccessfulCountForTests == 0 &&
                LayoutInputFingerprintService.ComputeCountForTests == 0 &&
                ManagedFrameRepository.UpsertImportLinkCountForTests == 0,
                label + ": link or baseline bookkeeping ran after the fatal failure");
        }

        private static void AssertReentryKeyReleased(string label)
        {
            Program.Assert(ActiveReflowKeyCount() == 0,
                label + ": the re-entry key was not released");
        }

        private static int ActiveReflowKeyCount()
        {
            FieldInfo field = typeof(FrameReflowUpdater).GetField(
                "ActiveLinkedReflows",
                BindingFlags.NonPublic | BindingFlags.Static);
            Program.Assert(field != null,
                "the re-entry key set was not found by name; update this reader if the field was renamed");
            ISet<string> keys = (ISet<string>)field.GetValue(null);
            lock (keys)
            {
                return keys.Count;
            }
        }
    }
}
