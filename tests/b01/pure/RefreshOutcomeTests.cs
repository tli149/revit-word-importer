using Editing = Autodesk.Revit.DB.BuiltInFailures.EditingFailures;
using Refusals = RwpB01EvidenceTests.ChainedRenderFailurePreprocessorTests;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.Exceptions;
using Autodesk.Revit.UI;
using RevitWordImporter.Core;
using RevitWordImporter.Docx;
using RevitWordImporter.Revit;

// RS cases for the real RefreshCommands.cs: the per-link service and the
// result mapping the two Refresh commands share.  The planner and its state
// enums are the production sources.  The collaborators that need Revit are the
// same-name stand-ins below; they hold no product constants or messages and
// only report what a test scripted.  The selection stand-in supplies the only link on the sheet.

namespace RevitWordImporter.Docx
{
    internal sealed class DocxSourceChangedException : IOException
    {
        public DocxSourceChangedException(string message) : base(message)
        {
        }
    }
}

namespace RevitWordImporter.Revit
{
    internal sealed class LinkRenderPreparation
    {
        public ImportLinkRecord Link { get; set; }
        public IList<ManagedFrameRecord> Frames { get; set; }
        public RwpStylePreset Style { get; set; }
        public DocxSourceSnapshot Source { get; set; }
        public NativeLayoutRenderer Renderer { get; set; }
        public RefreshPlanDecision Decision { get; set; }
        public SourceAccessState SourceAccess { get; set; }
        public bool SourceParseFailure { get; set; }
        public CompatibilityProjection Compatibility { get; set; }
        public AssignmentProjection Assignment { get; set; }
        public string SourceAccessDetail { get; set; }
        public int OverflowParagraphCount { get; set; }
    }

    // Prepare returns the fields the real render-and-record entry requires; the
    // stand-in renderer records each render and follows the test's scripted fault.
    internal sealed partial class LinkRenderCore
    {
        internal static SourceAccessState ClassifyAccess(Exception exception) { return SourceAccessState.Unreadable; }
        internal static Func<ImportLinkRecord, Exception> RequireUnchangedFaultForTests { get; set; }
        internal static void RequireUnchanged(ImportLinkRecord link, DocxSourceSnapshot source)
        {
            if (RequireUnchangedFaultForTests != null)
            {
                Exception failure = RequireUnchangedFaultForTests(link);
                if (failure != null) throw failure;
            }
        }
        private static readonly IDictionary<Guid, RefreshPlanDecision> Decisions =
            new Dictionary<Guid, RefreshPlanDecision>();
        private static readonly IDictionary<Guid, Exception> PrepareFaults =
            new Dictionary<Guid, Exception>();
        private static readonly IDictionary<Guid, int> OverflowCounts =
            new Dictionary<Guid, int>();
        private static readonly IList<Guid> Prepared = new List<Guid>();
        internal static AssignmentLayoutState? AssignmentForTests { get; set; }

        public static IList<Guid> PreparedLinksForTests
        {
            get { return new List<Guid>(Prepared); }
        }

        public static void ResetForTests()
        {
            Decisions.Clear();
            PrepareFaults.Clear();
            OverflowCounts.Clear();
            Prepared.Clear();
            AssignmentForTests = null;
            RequireUnchangedFaultForTests = null;
        }

        public static void PlanForTests(Guid linkGuid, RefreshPlanDecision decision)
        {
            Decisions[linkGuid] = decision;
        }

        public static void FailPrepareForTests(Guid linkGuid, Exception fault)
        {
            PrepareFaults[linkGuid] = fault;
        }

        public static void SetOverflowParagraphCountForTests(Guid linkGuid, int count)
        {
            OverflowCounts[linkGuid] = count;
        }

        public LinkRenderPreparation Prepare(Document document, ImportLinkRecord link)
        {
            document.RecordNativeAccess("LinkRenderCore.Prepare");
            Prepared.Add(link.LinkGuid);
            Exception fault;
            if (PrepareFaults.TryGetValue(link.LinkGuid, out fault))
            {
                document.RaiseForTests(fault);
            }
            int overflowCount;
            OverflowCounts.TryGetValue(link.LinkGuid, out overflowCount);

            return new LinkRenderPreparation
            {
                Link = link,
                Frames = new List<ManagedFrameRecord>(),
                Style = new RwpStylePreset(),
                Source = new DocxSourceSnapshot { SourceHash = "test-source-hash", ReadResult = new DocxReadResult() },
                Renderer = new NativeLayoutRenderer(),
                Decision = Decisions[link.LinkGuid],
                SourceAccess = SourceAccessState.Available,
                // As in the product, only an unchanged link knows its count before drawing.
                OverflowParagraphCount = Decisions[link.LinkGuid].Action == RefreshPlanAction.Skip ? overflowCount : 0,
                Compatibility = new CompatibilityProjection { State = RenderCompatibilityState.Compatible },
                Assignment = new AssignmentProjection
                {
                    State = AssignmentForTests.HasValue
                        ? AssignmentForTests.Value
                        : Decisions[link.LinkGuid].Action == RefreshPlanAction.Blocked
                            ? AssignmentLayoutState.NoFrames
                            : AssignmentLayoutState.Current
                }
            };
        }
    }

    internal sealed class FrameTooSmallException : FrameProblemException
    {
        internal const string ExpectedTooSmall = "A frame is too small for this text style and indent depth. Make the frame larger, or choose a smaller text size or frame margin, then try again.";

        public FrameTooSmallException(string message) : base(message, ExpectedTooSmall)
        {
        }
    }

    internal sealed class FrameShapeUnreadableException : FrameProblemException
    {
        internal const string DiagnosticFormatTemplate = "Word Importer couldn't read an RWP frame's lines from its family. Frame ID: {0}. Drafting view: \"{1}\".";
        internal const string UserFormatTemplate = "Word Importer can't use the frame with ID {0} in drafting view \"{1}\". Open the frame's family and check that it still has its lines.";

        internal long FrameElementId { get; private set; }
        internal string DraftingViewName { get; private set; }

        internal FrameShapeUnreadableException(long frameElementId, string draftingViewName)
            : base(String.Format(System.Globalization.CultureInfo.InvariantCulture,
                    DiagnosticFormatTemplate, frameElementId, draftingViewName),
                String.Format(System.Globalization.CultureInfo.InvariantCulture,
                    UserFormatTemplate, frameElementId, draftingViewName))
        {
            FrameElementId = frameElementId;
            DraftingViewName = draftingViewName;
        }
    }

    internal sealed class LinkStateSnapshot
    {
        public string Sha256 { get; set; }
    }

    // A snapshot only has to exist: the cases do not compare snapshot hashes.
    internal static class LinkStateSnapshotService
    {
        public static int CallCountForTests { get; private set; }
        public static int FaultCallForTests { get; set; }
        public static Exception FaultForTests { get; set; }

        public static void ResetForTests()
        {
            CallCountForTests = 0;
            FaultCallForTests = 0;
            FaultForTests = null;
        }

        public static LinkStateSnapshot Capture(Document document, ImportLinkRecord link)
        {
            ThrowIfScripted(document);
            document.RecordNativeAccess("LinkStateSnapshotService.Capture");
            return new LinkStateSnapshot { Sha256 = "test-full-" + link.LinkGuid.ToString("N") };
        }

        public static LinkStateSnapshot CaptureRefreshInvariant(Document document, ImportLinkRecord link)
        {
            ThrowIfScripted(document);
            document.RecordNativeAccess("LinkStateSnapshotService.CaptureRefreshInvariant");
            return new LinkStateSnapshot { Sha256 = "test-invariant-" + link.LinkGuid.ToString("N") };
        }

        private static void ThrowIfScripted(Document document)
        {
            CallCountForTests++;
            if (CallCountForTests == FaultCallForTests && FaultForTests != null)
            {
                document.RaiseForTests(FaultForTests);
            }
        }
    }

    internal enum LinkSelectionOutcome
    {
        Selected,
        Cancelled,
        NotSelected
    }

    internal sealed class OpenFileDialog : IDisposable
    {
        public string Title, Filter;
        public bool Multiselect, CheckFileExists, CheckPathExists;
        public static int Calls;
        public string FileName { get { return "New.docx"; } }
        public System.Windows.Forms.DialogResult ShowDialog()
        {
            Calls++;
            return System.Windows.Forms.DialogResult.OK;
        }
        public void Dispose() { }
    }

    internal static class LinkSelectionService
    {
        public static LinkSelectionOutcome SelectForSheet(Document document, ElementId sheetId, out ImportLinkRecord selected, out string failure)
        {
            return SelectForSheet(document, sheetId, "Assign", "placing an RWP frame", out selected, out failure);
        }

        public static LinkSelectionOutcome SelectForSheet(
            Document document,
            ElementId sheetId,
            string actionLabel,
            string operationDescription,
            out ImportLinkRecord selected,
            out string failure)
        {
            selected = ManagedFrameRepository.GetImportLinksForSheet(document, sheetId).Single();
            failure = null;
            return LinkSelectionOutcome.Selected;
        }
    }
}

namespace RwpB01EvidenceTests
{
    internal static class RefreshOutcomeTests
    {
        private const string LocalRequired = "Word Importer can't change this model. Open your local copy of the central model, then try again.";
        private const string Cloud = "Word Importer can't change models on Revit Server or in the cloud. You can still use Frame Report and Manage Links.";
        private const string Unavailable = "Not available in workshared models.";

        private static void Matrix(Document doc, string refusal, int reads = 0)
        {
            Mutation[] manual = { Mutation.Link, Mutation.Place, Mutation.Update, Mutation.UpdateSheet, Mutation.Rebuild, Mutation.Style };
            foreach (Mutation op in manual.Concat(new[] { Mutation.Lifecycle, Mutation.Automatic, Mutation.Unknown, (Mutation)999 }))
            {
                string expected = refusal == Unavailable && manual.Contains(op) ? null : refusal;
                int before = BasicFileInfo.Reads;
                int disposed = BasicFileInfo.Disposals;
                string reason;
                bool blocked = WorksharingSafetyGate.IsMutationBlocked(doc, op, out reason);
                Program.Assert(blocked == (expected != null) && reason == expected,
                    "Gate " + op + " expected " + expected + " got " + reason);
                Program.Assert(BasicFileInfo.Reads - before == reads &&
                    (reads == 0 || (BasicFileInfo.LastPath == doc.PathName &&
                    (BasicFileInfo.Saved == null || BasicFileInfo.ThrowOnExtract || BasicFileInfo.Disposals == disposed + 1))),
                    "Unexpected extraction or disposal: " + op);
            }
            int count = BasicFileInfo.Reads;
            Program.Assert(WorksharingSafetyGate.IsMutationBlocked(doc) == (refusal != null) &&
                BasicFileInfo.Reads == count + reads, "Omitted mutation");
        }

        internal static void TestModelGate()
        {
            Matrix(null, LocalRequired);
            var doc = Conflict(false).Document;
            doc.IsFamilyDocument = true;
            Matrix(doc, null);
            doc.IsFamilyDocument = false;
            doc.IsDetached = true;
            doc.SetPathNameForTests("");
            Matrix(doc, null);
            doc.IsModelInCloud = true;
            Matrix(doc, Cloud);
            doc.SharedForTests = true;
            Matrix(doc, Cloud);
            Program.Assert(doc.CentralReads == 0, "Read central for a cloud or standalone model");
            doc.IsModelInCloud = false;
            doc.CentralForTests.ServerPath = true;
            Matrix(doc, Cloud);
            doc.CentralForTests.ServerPath = false;
            doc.CentralForTests.CloudPath = true;
            Matrix(doc, Cloud);
            doc.CentralForTests.CloudPath = false;
            doc.IsDetached = false;
            Matrix(doc, LocalRequired);
            doc.CentralForTests = null;
            doc.SetPathNameForTests(@"C:\Project_local.rvt");
            Matrix(doc, LocalRequired);
            doc.CentralForTests = new ModelPath();
            Matrix(doc, LocalRequired);
            doc.CentralForTests.Path = @"\\server\share\";
            Matrix(doc, LocalRequired);
            doc.CentralForTests.Path = Document.CentralFile;
            doc.SetPathNameForTests(@"C:\local\");
            Matrix(doc, LocalRequired);
            doc.SetPathNameForTests("relative.rvt");
            Matrix(doc, LocalRequired);
            doc.InvalidateForTests();
            doc.SetPathNameForTests(@"C:\Project_local.rvt");
            Matrix(doc, LocalRequired);
        }

        internal static void TestLocalPaths()
        {
            var doc = Conflict().Document;
            var saved = new BasicFileInfo { IsWorkshared = true, IsCentral = true, CentralPath = Document.CentralFile };
            BasicFileInfo.Saved = saved;
            Matrix(doc, Unavailable);
            doc.IsDetached = true;
            Matrix(doc, LocalRequired);
            doc.IsDetached = false;
            doc.SetPathNameForTests(Document.CentralFile);
            Matrix(doc, LocalRequired);
            doc.SetPathNameForTests(Document.CentralFile.ToUpperInvariant());
            Matrix(doc, LocalRequired);
            doc.SetPathNameForTests(@"Z:\PROJECT.rvt");
            Matrix(doc, LocalRequired, 1);
            saved.IsLocal = true;
            Matrix(doc, LocalRequired, 1);
            saved.IsCentral = false;
            saved.IsInProgress = true;
            Matrix(doc, LocalRequired, 1);
            saved.IsInProgress = false;
            saved.IsWorkshared = false;
            Matrix(doc, LocalRequired, 1);
            saved.IsWorkshared = true;
            saved.IsLocal = false;
            Matrix(doc, LocalRequired, 1);
            saved.IsLocal = true;
            foreach (string path in new[] { null, "", @"Z:\Project.rvt", "invalid" })
            {
                saved.CentralPath = path;
                Matrix(doc, LocalRequired, 1);
            }
            saved.CentralPath = Document.CentralFile.ToUpperInvariant();
            Matrix(doc, Unavailable, 1);
            BasicFileInfo.Saved = null;
            Matrix(doc, LocalRequired, 1);
            BasicFileInfo.ThrowOnExtract = true;
            try { Matrix(doc, LocalRequired, 1); }
            finally { BasicFileInfo.ThrowOnExtract = false; }
        }

        internal static void TestGateExceptions()
        {
            var doc = Conflict().Document;
            doc.ThrowOnCentral = true;
            Matrix(doc, LocalRequired);
            doc.ThrowOnCentral = false;
            doc.CentralForTests.ThrowOnCompare = true;
            Matrix(doc, LocalRequired);
            doc.CentralForTests.ThrowOnCompare = false;
            doc.SetPathNameForTests("invalid");
            Matrix(doc, LocalRequired);
        }

        private static ExternalCommandData CommandData(RefreshFixture fixture)
        {
            return new ExternalCommandData { Application = new UIApplication { ActiveUIDocument =
                new UIDocument { Document = fixture.Document, ActiveView = fixture.Sheet } } };
        }

        private static void AssertNoWork()
        {
            Program.Assert(Transaction.StartCountForTests == 0 && TransactionGroup.Starts == 0 &&
                DocxImportService.ReadPathsForTests.Count == 0 && LinkRenderCore.PreparedLinksForTests.Count == 0 &&
                LinkRenderStateRepository.RefreshChecksForTests.Count == 0 && FrameFamilyFactory.LoadCalls == 0 && OpenFileDialog.Calls == 0,
                "A blocked operation reached the model, family, source or audit.");
        }

        private static void AssertBlock(Result result, string message, string expected)
        {
            AssertNoWork();
            Program.Assert(result == Result.Cancelled && message == "" && TaskDialog.ShowCountForTests == 1 &&
                TaskDialog.ShownDialogsForTests.Last().Title == "Word Importer" &&
                TaskDialog.LastMainInstructionForTests == expected && String.IsNullOrEmpty(TaskDialog.LastMainContentForTests) &&
                File.ReadAllText(Phase1ArtifactWriter.GetPath("RWP_WorksharingSafetyGate.last.txt")).Contains(expected),
                "Gate dialog or evidence missing: " + result + " / " + message);
        }

        internal static void TestCommandsWithoutSheet()
        {
            foreach (IExternalCommand command in new IExternalCommand[] { new ImportDocxCommand(), new PlaceManagedFrameCommand(),
                new RefreshSelectedCommand(), new RefreshAllChangedCommand(), new RenderLinkedDocxCommand(), new EditStyleCommand() })
            {
                var f = Conflict(false);
                f.Document.IsFamilyDocument = true;
                f.Document.ActiveViewForTests = null;
                f.Sheet = null;
                string message = "";
                Program.Assert(command.Execute(CommandData(f), ref message, null) == Result.Failed && message == "" &&
                    TaskDialog.ShowCountForTests == 1 && TaskDialog.LastMainInstructionForTests == "Open a sheet first.",
                    command.GetType().Name + " lost its sheet instruction: " + TaskDialog.LastMainInstructionForTests);
                AssertNoWork();
            }
        }

        internal static void TestBlockedCommands()
        {
            foreach (IExternalCommand command in new IExternalCommand[] { new ImportDocxCommand(), new PlaceManagedFrameCommand(),
                new RefreshSelectedCommand(), new RefreshAllChangedCommand(), new RenderLinkedDocxCommand(), new EditStyleCommand() })
            foreach (bool cloud in new[] { true, false })
            {
                var f = Conflict(!cloud);
                f.Document.IsModelInCloud = cloud;
                f.Document.SetPathNameForTests(Document.CentralFile);
                string message = "old";
                Result result = command.Execute(CommandData(f), ref message, null);
                AssertBlock(result, message, cloud ? Cloud : LocalRequired);
            }
            var fixture = Conflict();
            string old = "old";
            AssertBlock(WorksharingSafetyGate.TryAllowMutation(fixture.Document, "Run Layout Benchmark", ref old)
                ? Result.Succeeded : Result.Cancelled, old, Unavailable);
            fixture = Conflict();
            fixture.Document.IsDetached = true;
            var outcome = EditStyleCommand.ApplyStyleForDialog(fixture.Document, fixture.Sheet, fixture.Links[0], null, null);
            AssertBlock(EditStyleCommand.CompleteApply(outcome, false, ref old), old, LocalRequired);
            fixture = Conflict();
            fixture.Document.IsDetached = true;
            AssertBlock(Place(fixture, ref old), old, LocalRequired);
        }

        private static IEnumerable<ImportLinkRecord> ForbiddenTargets()
        {
            return Enumerable.Repeat(0, 1).Select<int, ImportLinkRecord>(i =>
            {
                throw new System.InvalidOperationException("Enumerated before permission.");
            });
        }

        internal static void TestBlockedRefresh()
        {
            foreach (Mutation op in new[] { Mutation.Update, Mutation.UpdateSheet, Mutation.Link, Mutation.Style,
                Mutation.Lifecycle, Mutation.Automatic, Mutation.Unknown, (Mutation)999 })
            {
                var f = Conflict();
                bool central = op == Mutation.Update || op == Mutation.UpdateSheet;
                if (central) f.Document.SetPathNameForTests(Document.CentralFile);
                var batch = op == Mutation.Unknown
                    ? LinkRefreshService.Execute(f.Document, null, ForbiddenTargets(), "RefreshSelected")
                    : LinkRefreshService.Execute(f.Document, null, ForbiddenTargets(), "RefreshSelected", op);
                string message = "old";
                int writes = 0;
                Phase1ArtifactWriter.WriteFault = name => writes++;
                try
                {
                    Result status = RefreshSelectedCommand.Complete(batch, ref message, op == Mutation.UpdateSheet);
                    AssertBlock(status, message, central ? LocalRequired : Unavailable);
                    Program.Assert(writes == 0 && batch.Links.Count == 0, "Refusal recorded as a refresh.");
                }
                finally { Phase1ArtifactWriter.WriteFault = null; }
            }

            foreach (bool fatal in new[] { false, true })
            {
                var f = Conflict();
                ManagedFrameRepository.GetImportLinksFaultForTests = fatal
                    ? (Exception)new Autodesk.Revit.Exceptions.RegenerationFailedException("fatal read")
                    : new System.InvalidOperationException("links unreadable");
                RefreshBatch batch = null;
                try { batch = Execute(f); }
                catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { }
                Program.Assert((batch == null) == fatal, "A fatal read was hidden, or an ordinary one escaped.");
                if (fatal) continue;
                string message = "old";
                AssertBlock(RefreshSelectedCommand.Complete(batch, ref message, true), message, LinkStateText.NoUpdate);
                Program.Assert(TaskDialog.ShownDialogsForTests.Last().ExpandedContent == "links unreadable", "The reason was lost.");
            }
        }

        internal static void TestLifecycleAndAutomatic()
        {
            foreach (bool central in new[] { false, true })
            {
                var f = Conflict();
                var doc = f.Document;
                if (central) doc.SetPathNameForTests(Document.CentralFile);
                Guid id = f.Links[0].LinkGuid;
                foreach (Action attempt in new Action[] {
                    () => LinkLifecycleService.ReassignFrame(doc, id, id),
                    () => LinkLifecycleService.AssignShell(doc, id, id, false),
                    () => LinkLifecycleService.AssignShell(doc, id, id, true),
                    () => LinkLifecycleService.CleanupLegacyToShell(doc, id),
                    () => LinkLifecycleService.DeleteLink(doc, id) })
                {
                    string reason = null;
                    try { attempt(); }
                    catch (System.InvalidOperationException error) { reason = error.Message; }
                    Program.Assert(reason == (central ? LocalRequired : Unavailable), "Lifecycle entered: " + reason);
                }
                var data = new UpdaterData(doc, new[] { f.Sheet.Id });
                new FrameReflowUpdater(new AddInId(Guid.NewGuid())).Execute(data);
                FrameReflowUpdater.ReflowAssociatedTextNote(doc, null);
                Program.Assert(data.ModifiedReads == 0 && TaskDialog.ShowCountForTests == 0 && doc.WritesForTests == 0,
                    "Shared updater touched the changes or displayed a dialog.");
                AssertNoWork();
            }
        }

        internal static void TestRibbonRefusals()
        {
            var f = Conflict();
            Refuse(Editing.OwnedByOther);
            string message = "old";
            var result = new ImportDocxCommand().Execute(CommandData(f), ref message, null);
            AssertScreen(result, Result.Failed, message, "The link to \"New.docx\" was not saved.",
                Refusals.Named.Replace("this text", "this sheet"), "RWP_Phase2_ImportPreview.last.txt", Editing.OwnedByOther);
            f = Conflict();
            Refuse(Editing.OwnedByOther);
            result = new RenderLinkedDocxCommand().Execute(CommandData(f), ref message, null);
            AssertScreen(result, Result.Failed, message, "The text of \"Spec.docx\" was not rebuilt.",
                Refusals.Named, "RWP_Phase3_Render.last-error.txt", Editing.OwnedByOther);
            f = Conflict();
            Refuse(Editing.CannotEditElements);
            result = new PlaceManagedFrameCommand().Execute(CommandData(f), ref message, null);
            AssertScreen(result, Result.Failed, message, "The text frame was not placed.",
                Refusals.Named.Replace("this text", "this sheet"), PlaceRecord, Editing.CannotEditElements);
            Program.Assert(FrameFamilyFactory.LoadCalls == 1 && TransactionGroup.Starts == 1, "Place did not reach family and group");
        }

        internal static void TestRibbonUpdates()
        {
            for (int i = 0; i < 5; i++)
            {
                var f = i == 1 ? Shared(SkipPlan()) : Conflict();
                if (i == 2) Refuse(Editing.OwnedByOther);
                if (i == 3) LinkRenderCore.RequireUnchangedFaultForTests = link => new DocxSourceChangedException("changed");
                if (i == 4) Transaction.ScriptCommitStatusesForTests(TransactionStatus.Pending);
                string message = "old";
                Result status = new RefreshSelectedCommand().Execute(CommandData(f), ref message, null);
                string heading = i == 0 ? "Updated \"Spec.docx\"." : i == 1 ? "No changes to \"rs-source-0.docx\". It is up to date."
                    : "\"Spec.docx\" was not updated.";
                Program.Assert(LinkRenderStateRepository.RefreshChecksForTests.Count == 0 &&
                    Transaction.StartCountForTests == (i == 1 ? 0 : 1) && (i == 4
                    ? status == Result.Failed && TaskDialog.ShowCountForTests == 0 && message.Contains(TransactionCommit.CheckTheModelBeforeContinuing)
                    : status == Result.Succeeded && message == "" && TaskDialog.ShowCountForTests == 1 &&
                      TaskDialog.LastMainInstructionForTests == heading &&
                      TaskDialog.LastMainContentForTests == (i == 2 ? Refusals.Named : i == 3 ? LinkStateTextTests.Changed : "")),
                    "Ribbon case " + i + " " + message + " / " + TaskDialog.LastMainInstructionForTests + " / " + TaskDialog.LastMainContentForTests);
            }
            var sheet = Shared(SkipPlan(), SkipPlan());
            string text = "old";
            Program.Assert(new RefreshAllChangedCommand().Execute(CommandData(sheet), ref text, null) == Result.Succeeded &&
                text == "" && TaskDialog.ShowCountForTests == 1 && LinkRenderStateRepository.RefreshChecksForTests.Count == 0 &&
                TaskDialog.LastMainInstructionForTests == "No changes. All 2 Word files on RS-101 are up to date.",
                "Sheet ribbon failed.");
        }

        internal static void TestBatchHeadlinesForUnupdatedFiles()
        {
            RefreshBatch oneNotUpdated = new RefreshBatch
            {
                SheetNumber = "A101",
                Links = new List<LinkRefreshResult>
                {
                    new LinkRefreshResult { Action = RefreshPlanAction.Skip, Succeeded = true },
                    new LinkRefreshResult { Action = RefreshPlanAction.Skip, Succeeded = true },
                    new LinkRefreshResult { Action = RefreshPlanAction.Blocked, Succeeded = false },
                    new LinkRefreshResult { Action = RefreshPlanAction.Skip, Succeeded = true },
                    new LinkRefreshResult { Action = RefreshPlanAction.Skip, Succeeded = true },
                    new LinkRefreshResult { Action = RefreshPlanAction.Skip, Succeeded = true }
                }
            };
            Program.Assert(RefreshSelectedCommand.BuildHeadline(oneNotUpdated, true) == "1 of 6 Word files on A101 was not updated.",
                "one unupdated file with unchanged files should have a singular heading");

            oneNotUpdated.Links[1] = new LinkRefreshResult { Action = RefreshPlanAction.Blocked, Succeeded = false };
            Program.Assert(RefreshSelectedCommand.BuildHeadline(oneNotUpdated, true) == "2 of 6 Word files on A101 were not updated.",
                "multiple unupdated files should have a plural heading");

            RefreshBatch unconfirmed = new RefreshBatch
            {
                SheetNumber = "A101",
                Links = new List<LinkRefreshResult>
                {
                    new LinkRefreshResult { Action = RefreshPlanAction.Skip, Succeeded = true },
                    new LinkRefreshResult { Action = RefreshPlanAction.Render, RenderTransactionStarted = true, Succeeded = false }
                }
            };
            Program.Assert(RefreshSelectedCommand.BuildHeadline(unconfirmed, true) == "Updated 0 of 2 Word files on A101.",
                "an unconfirmed outcome with an unchanged link should keep the existing heading");

            RefreshBatch stopped = new RefreshBatch
            {
                SheetNumber = "A101",
                Links = new List<LinkRefreshResult>
                {
                    new LinkRefreshResult { Action = RefreshPlanAction.Skip, Succeeded = true },
                    new LinkRefreshResult { Action = RefreshPlanAction.Blocked, StopsBatch = true, Succeeded = false }
                }
            };
            Program.Assert(RefreshSelectedCommand.BuildHeadline(stopped, true) == "Updated 0 of 2 Word files on A101.",
                "a stopped batch should keep the existing heading");

            RefreshBatch allUpdated = new RefreshBatch
            {
                SheetNumber = "A101",
                Links = new List<LinkRefreshResult>
                {
                    new LinkRefreshResult { Action = RefreshPlanAction.Render, Succeeded = true },
                    new LinkRefreshResult { Action = RefreshPlanAction.Render, Succeeded = true }
                }
            };
            Program.Assert(RefreshSelectedCommand.BuildHeadline(allUpdated, true) == "Updated 2 Word files on A101.",
                "all-updated heading should remain unchanged");
            RefreshBatch noChanges = new RefreshBatch
            {
                SheetNumber = "A101",
                Links = new List<LinkRefreshResult>
                {
                    new LinkRefreshResult { Action = RefreshPlanAction.Skip, Succeeded = true },
                    new LinkRefreshResult { Action = RefreshPlanAction.Skip, Succeeded = true }
                }
            };
            Program.Assert(RefreshSelectedCommand.BuildHeadline(noChanges, true) == "No changes. All 2 Word files on A101 are up to date.",
                "no-changes heading should remain unchanged");
            RefreshBatch partiallyUpdated = new RefreshBatch
            {
                SheetNumber = "A101",
                Links = new List<LinkRefreshResult>
                {
                    new LinkRefreshResult { Action = RefreshPlanAction.Render, Succeeded = true },
                    new LinkRefreshResult { Action = RefreshPlanAction.Blocked, Succeeded = false }
                }
            };
            Program.Assert(RefreshSelectedCommand.BuildHeadline(partiallyUpdated, true) == "Updated 1 of 2 Word files on A101.",
                "some-updated heading should remain unchanged");
            RefreshBatch singleFailure = new RefreshBatch
            {
                Links = new List<LinkRefreshResult>
                {
                    new LinkRefreshResult { SourcePath = "file.docx", CommittedWork = true, Succeeded = false }
                }
            };
            Program.Assert(RefreshSelectedCommand.BuildHeadline(singleFailure, false) == "\"file.docx\" was not updated.",
                "single-file heading path should remain unchanged");
        }

        internal static void TestRenderAndRecordEntryOrder()
        {
            ResetRenderEntryFixture();
            Document document = new Document("entry-user", "entry-order");
            ImportLinkRecord link = new ImportLinkRecord { LinkGuid = Guid.NewGuid(), SourcePath = "before" };
            IList<ManagedFrameRecord> frames = new List<ManagedFrameRecord>();
            DocxSourceSnapshot source = new DocxSourceSnapshot { SourceHash = "entry-hash", ReadResult = new DocxReadResult() };
            NativeLayoutRenderer renderer = new NativeLayoutRenderer();
            int callbackCount = 0;

            LinkRenderCore.RenderAndRecordInOpenTransaction(document, link, frames, source, new RwpStylePreset(), renderer, delegate
            {
                callbackCount++;
                link.SourcePath = "after-callback";
                SyntheticCallLog.Add("before.record");
            });

            List<string> calls = SyntheticCallLog.Snapshot();
            int render = calls.IndexOf(StandInCall.Render);
            int renderComplete = calls.IndexOf(StandInCall.RenderComplete);
            int regenerate = calls.IndexOf(SyntheticCallLog.Regenerate);
            int callback = calls.IndexOf("before.record");
            int linkUpsert = calls.IndexOf(SyntheticCallLog.LinkUpsert);
            int fingerprint = calls.IndexOf(StandInCall.Fingerprint);
            int baseline = calls.IndexOf(StandInCall.BaselineMark);
            Program.Assert(callbackCount == 1 && document.RegenerateCallCountForTests == 1 &&
                render >= 0 && render < renderComplete && renderComplete < regenerate &&
                regenerate < callback && callback < linkUpsert && linkUpsert < fingerprint &&
                fingerprint < baseline &&
                LayoutInputFingerprintService.LastFingerprintForTests == "after-callback",
                "B01-RO01 render, entry regeneration, callback, link record, fingerprint and baseline stay ordered: " +
                String.Join(" > ", calls));
        }

        internal static void TestRenderAndRecordEntrySkipsCallbackOnRenderFailure()
        {
            ResetRenderEntryFixture();
            Document document = new Document("entry-user", "entry-render-failure");
            Exception expected = new System.InvalidOperationException("render failure");
            NativeLayoutRenderer.RenderFaultForTests = expected;
            bool callbackCalled = false;
            Exception actual = null;
            try
            {
                LinkRenderCore.RenderAndRecordInOpenTransaction(document,
                    new ImportLinkRecord { LinkGuid = Guid.NewGuid() }, new List<ManagedFrameRecord>(),
                    new DocxSourceSnapshot { SourceHash = "hash", ReadResult = new DocxReadResult() },
                    new RwpStylePreset(), new NativeLayoutRenderer(), delegate { callbackCalled = true; });
            }
            catch (Exception exception) { actual = exception; }

            Program.Assert(Object.ReferenceEquals(actual, expected) && !callbackCalled &&
                ManagedFrameRepository.UpsertImportLinkCountForTests == 0 && LinkRenderStateRepository.MarkSuccessfulCountForTests == 0,
                "B01-RO02 render failure propagates unchanged without callback or record");
        }

        internal static void TestRenderAndRecordEntryPreservesCallbackFailure()
        {
            ResetRenderEntryFixture();
            Document document = new Document("entry-user", "entry-callback-failure");
            Exception expected = new System.InvalidOperationException("callback failure");
            Exception actual = null;
            try
            {
                LinkRenderCore.RenderAndRecordInOpenTransaction(document,
                    new ImportLinkRecord { LinkGuid = Guid.NewGuid() }, new List<ManagedFrameRecord>(),
                    new DocxSourceSnapshot { SourceHash = "hash", ReadResult = new DocxReadResult() },
                    new RwpStylePreset(), new NativeLayoutRenderer(), delegate { throw expected; });
            }
            catch (Exception exception) { actual = exception; }

            Program.Assert(Object.ReferenceEquals(actual, expected) &&
                ManagedFrameRepository.UpsertImportLinkCountForTests == 0 && LinkRenderStateRepository.MarkSuccessfulCountForTests == 0,
                "B01-RO03 callback failure propagates unchanged without record");
        }

        private static void ResetRenderEntryFixture()
        {
            ManagedFrameRepository.ResetForTests();
            LinkRenderStateRepository.ResetForTests();
            LayoutInputFingerprintService.ResetForTests();
            NativeLayoutRenderer.ResetForTests();
            LinkStateSnapshotService.ResetForTests();
            SyntheticCallLog.Reset();
        }

        private sealed class RefreshFixture
        {
            public Document Document { get; set; }
            public ViewSheet Sheet { get; set; }
            public IList<ImportLinkRecord> Links { get; set; }
        }

        private static RefreshFixture Conflict(bool shared = true, params RefreshPlanDecision[] plans)
        {
            RefreshFixture fixture = NewFixture(plans.Length == 0 ? new[] { RenderPlan() } : plans);
            DocxImportService.ResetForTests();
            FrameFamilyFactory.LoadCalls = 0;
            OpenFileDialog.Calls = 0;
            FrameAssignmentService.ResetForTests();
            TransactionGroup.ResetForTests();
            fixture.Document.SharedForTests = shared;
            fixture.Document.SetPathNameForTests(@"C:\local\Project_rs.rvt");
            fixture.Document.ActiveViewForTests = fixture.Sheet;
            if (plans.Length == 0) fixture.Links[0].SourcePath = "Spec.docx";
            fixture.Document.AddElementForTests(fixture.Sheet);
            fixture.Document.AddElementForTests(new ViewFamilyType(fixture.Document, 9100));
            WorksharingUtils.Owners[72000] = "tianhui";
            return fixture;
        }

        private static void Refuse(params FailureDefinitionId[] kinds)
        {
            Transaction.FailuresForTests.Enqueue(kinds.Select(kind =>
                ChainedRenderFailurePreprocessorTests.Error(kind, 72000)).ToArray());
        }

        private static void AssertScreen(Result actual, Result expected, string message, string heading,
            string body, string file, FailureDefinitionId id)
        {
            string shown = TaskDialog.LastMainInstructionForTests + "\n" + TaskDialog.LastMainContentForTests;
            Program.Assert(actual == expected && message == String.Empty && TaskDialog.ShowCountForTests == 1,
                "Expected one product dialog with empty message. Got " + actual + " " + message + " " + shown);
            Program.Assert(shown == heading + "\n" + body && !shown.Contains(id.Guid.ToString()) && !shown.Contains("72000"),
                "Unexpected screen: " + shown);
            string key = id.Guid + " [72000]";
            string details = TaskDialog.LastExpandedContentForTests;
            string evidence = File.ReadAllText(Phase1ArtifactWriter.GetPath(file));
            Program.Assert(details.Contains(key) && evidence.Contains(key),
                "Missing diagnostic pair: " + key + " in " + details + " or " + file);
            // Place may still close its group, which keeps the frame it had already placed.
            Program.Assert(Document.PoisonAccessLogForTests.All(item => item == "TransactionGroup.Assimilate"),
                "Document read after fatal error: " +
                String.Join(", ", Document.PoisonAccessLogForTests));
        }

        internal static void TestLinkConflict()
        {
            foreach (string owner in new[] { "tianhui", "" })
            {
                var fixture = Conflict();
                WorksharingUtils.Owners[72000] = owner;
                Refuse(Editing.OwnedByOther);
                string message = "old";
                Result result = ImportDocxCommand.Link(fixture.Document, fixture.Sheet, "New.docx", ref message);
                const string preview = "RWP_Phase2_ImportPreview.last.txt";
                AssertScreen(result, Result.Failed, message, "The link to \"New.docx\" was not saved.",
                    (owner.Length == 0 ? Refusals.Unknown : Refusals.Named).Replace("this text", "this sheet"),
                    preview, Editing.OwnedByOther);
                Program.Assert(!File.ReadAllText(Phase1ArtifactWriter.GetPath(preview)).Contains("test preview"),
                    "An uncommitted link published its success preview.");
            }
            var current = Conflict();
            Refuse(Editing.OwnedByOther);
            string commandMessage = "old";
            Result update = ImportDocxCommand.Link(current.Document, current.Sheet, "Spec.docx", ref commandMessage);
            AssertScreen(update, Result.Failed, commandMessage, "The link to \"Spec.docx\" was not saved.",
                Refusals.Named, "RWP_Phase2_ImportPreview.last.txt", Editing.OwnedByOther);
        }

        private static Result Rebuild(RefreshFixture fixture, ref string message)
        {
            return RenderLinkedDocxCommand.Rebuild(fixture.Document, fixture.Sheet, fixture.Links[0], ref message);
        }

        internal static void TestRebuildConflict()
        {
            var fixture = Conflict();
            var unlisted = new FailureDefinitionId(Guid.NewGuid());
            Refuse(unlisted);
            string message = "old";
            Result result = Rebuild(fixture, ref message);
            AssertScreen(result, Result.Failed, message, "The text of \"Spec.docx\" was not rebuilt.",
                Refusals.Named, "RWP_Phase3_Render.last-error.txt", unlisted);
            Program.Assert(WorksharingUtils.Events.SequenceEqual(new[] {
                "configured", "ProceedWithRollBack", "commit RolledBack", "checkout" }), "Premature owner query.");

            fixture = Conflict();
            Refuse(Editing.OwnedByOther);
            WorksharingUtils.Fault = new System.InvalidOperationException("no cache");
            result = Rebuild(fixture, ref message);
            AssertScreen(result, Result.Failed, message, "The text of \"Spec.docx\" was not rebuilt.",
                Refusals.Unknown, "RWP_Phase3_Render.last-error.txt", Editing.OwnedByOther);
        }

        internal static void TestContention()
        {
            var fixture = Conflict();
            Refuse(Editing.CannotBorrowBusyContention, Editing.OwnedByOther);
            string message = "old";
            Result result = Rebuild(fixture, ref message);
            AssertScreen(result, Result.Failed, message, "The text of \"Spec.docx\" was not rebuilt.",
                "Revit undid the change, so the text on the sheet was not changed. Try again.",
                "RWP_Phase3_Render.last-error.txt", Editing.CannotBorrowBusyContention);
            Program.Assert(!WorksharingUtils.Events.Contains("checkout"), "Contention queried ownership.");
        }

        internal static void TestStyleConflict()
        {
            foreach (bool shared in new[] { true, false })
            foreach (bool prior in new[] { false, true })
            {
                var fixture = Conflict(shared);
                var type = new TextNoteType(fixture.Document, 9130) { Name = "RWP - Spec" };
                type.SetForTests(BuiltInParameter.TEXT_FONT, new Parameter(type, StorageType.String, 0));
                type.SetForTests(BuiltInParameter.TEXT_SIZE, new Parameter(type, StorageType.Double, 1));
                type.SetForTests(BuiltInParameter.TEXT_WIDTH_SCALE, new Parameter(type, StorageType.Double, 1));
                fixture.Document.AddElementForTests(type);
                var current = new RwpStylePreset { TextTypeId = type.Id };
                var request = new RwpStyleEditRequest { BaseTextTypeId = type.Id, FontName = "Arial",
                    PresetName = "Spec", TextSizeFeet = 1, WidthFactor = 1 };
                bool committed = false;
                if (prior)
                {
                    var first = EditStyleCommand.ApplyStyleForDialog(fixture.Document, fixture.Sheet,
                        fixture.Links[0], current, request);
                    Program.Assert(first.Committed, "First Apply failed: " + first.Details);
                    committed = first.Committed;
                    current = first.AppliedStyle;
                }
                Refuse(Editing.OutOfDateElements);
                var outcome = EditStyleCommand.ApplyStyleForDialog(fixture.Document, fixture.Sheet,
                    fixture.Links[0], current, request);
                string message = "old";
                Result result = EditStyleCommand.CompleteApply(outcome, committed, ref message);
                if (!shared)
                {
                    Program.Assert(result == (prior ? Result.Succeeded : Result.Failed) && message == "" &&
                        TaskDialog.LastMainContentForTests == "Revit undid the change, so the style and the text on the sheet were not changed." &&
                        !TaskDialog.LastExpandedContentForTests.Contains(Editing.OutOfDateElements.Guid.ToString()) &&
                        WorksharingUtils.Events.Count(item => item == "configured") == (prior ? 2 : 1),
                        "Standalone Text Style changed.");
                    continue;
                }
                AssertScreen(result, prior ? Result.Succeeded : Result.Failed, message,
                    "The style was not applied to \"Spec.docx\".", Refusals.Stale,
                    "RWP_Phase5_Style.last-error.txt", Editing.OutOfDateElements);
                Program.Assert(!WorksharingUtils.Events.Contains("checkout"), "Stale queried ownership.");
            }
        }

        private static Result Place(RefreshFixture fixture, ref string message)
        {
            return PlaceManagedFrameCommand.Place(fixture.Document, fixture.Sheet, fixture.Links[0],
                new FamilySymbol(fixture.Document, 9120, new Family(fixture.Document, 9121)),
                new XYZ(0, 2, 0), ref message);
        }

        private const string PlaceRecord = "RWP_V11_CR001_PlaceRender.last.json";

        internal static void TestPlaceConflict()
        {
            foreach (bool second in new[] { false, true })
            {
                var fixture = Conflict();
                if (second) Transaction.FailuresForTests.Enqueue(null);
                Refuse(Editing.CannotEditElements);
                string message = "old";
                Result result = Place(fixture, ref message);
                AssertScreen(result, second ? Result.Succeeded : Result.Failed, message,
                    second ? "Placed a text frame for \"Spec.docx\", but its text is not shown yet." : "The text frame was not placed.",
                    Refusals.Named.Replace("this text", "this sheet") + (second ? " The frame stays on the sheet. Use Update Word Text to add the text. You don't need to place the frame again." : ""),
                    PlaceRecord, Editing.CannotEditElements);
                var events = WorksharingUtils.Events;
                Program.Assert(events.Count(item => item == "configured") == (second ? 2 : 1) &&
                    events.Count(item => item == "checkout") == 1 &&
                    events.IndexOf("checkout") == events.IndexOf(second ? "assimilate" : "group rollback") + 1 &&
                    TransactionGroup.DisposeCountForTests == 1, "Wrong group order: " + String.Join(", ", events));
            }
        }

        internal static void TestPlaceUnconfirmed()
        {
            foreach (bool second in new[] { false, true })
            foreach (bool pending in new[] { false, true })
            {
                var fixture = Conflict();
                if (second) Transaction.FailuresForTests.Enqueue(null);
                Refuse(Editing.CannotEditElements);
                if (pending)
                {
                    if (second) Transaction.ScriptCommitStatusesForTests(TransactionStatus.Committed);
                    Transaction.ScriptCommitStatusesForTests(TransactionStatus.Pending);
                }
                else if (second) TransactionGroup.ScriptAssimilateOutcomesForTests(TransactionStatus.RolledBack);
                else TransactionGroup.ScriptRollBackOutcomesForTests(TransactionStatus.Pending);
                string message = "old";
                Result result = Place(fixture, ref message);
                AssertScreen(result, Result.Failed, message,
                    "Revit didn't confirm whether the text frame for \"Spec.docx\" was kept.",
                    TransactionCommit.CheckTheModelBeforeContinuing, PlaceRecord, Editing.CannotEditElements);
                Program.Assert(!WorksharingUtils.Events.Contains("checkout") &&
                    TransactionGroup.AssimilateCountForTests + TransactionGroup.RollBackCountForTests == (pending ? 0 : 1),
                    "Group or checkout after an unconfirmed result.");
            }
        }

        internal static void TestUpdateConflict()
        {
            var fixture = Conflict();
            Refuse(Editing.OwnedByOther);
            var batch = Execute(fixture);
            string message = String.Empty;
            Result result = RefreshSelectedCommand.Complete(batch, ref message, false);
            AssertScreen(result, Result.Succeeded, message, "\"Spec.docx\" was not updated.",
                Refusals.Named, RefreshEvidence.BatchFileName, Editing.OwnedByOther);
            Program.Assert(!batch.Links[0].CommittedWork && !batch.Links[0].Succeeded && Transaction.StartCountForTests == 1 &&
                LinkRenderStateRepository.RefreshChecksForTests.Count == 0, "A refusal must not open an audit transaction.");
        }

        internal static void TestFailedCommitCleanup()
        {
            foreach (bool confirmed in new[] { true, false })
            {
                var fixture = Conflict();
                Refuse(Editing.OwnedByOther);
                Transaction.ScriptCommitFaultsForTests(new System.InvalidOperationException("commit failed"));
                Transaction.ScriptRollBackStatusesForTests(confirmed ? TransactionStatus.RolledBack : TransactionStatus.Pending);
                string message = "old";
                Result result = Rebuild(fixture, ref message);
                AssertScreen(result, Result.Failed, message, confirmed ? "The text of \"Spec.docx\" was not rebuilt."
                    : "Revit didn't confirm whether the text of \"Spec.docx\" was rebuilt.",
                    confirmed ? Refusals.Named : TransactionCommit.CheckTheModelBeforeContinuing,
                    "RWP_Phase3_Render.last-error.txt", Editing.OwnedByOther);
                var events = WorksharingUtils.Events;
                Program.Assert(confirmed ? events.SequenceEqual(new[] { "configured", "ProceedWithRollBack", "rollback RolledBack", "checkout" })
                    : !events.Contains("checkout"), "Owner was read without a confirmed rollback.");
            }
        }

        internal static void TestCauseSurvivesRollback()
        {
            const string undone = "Revit undid the change, so the text on the sheet was not changed. Try again.";
            const string frame = " The frame on sheet A-101 contains text that Word Importer can't identify. If you don't need that text, delete it, then try again.";
            const string file = "RWP_Phase3_Render.last-error.txt";
            foreach (bool owned in new[] { false, true })
            {
                var fixture = Conflict();
                if (!owned) WorksharingUtils.Owners.Clear();
                Refuse(Editing.CannotMoveElement);
                NativeLayoutRenderer.RenderFaultForTests = new UnidentifiedFrameTextException("A-101");
                string message = "old";
                Result result = Rebuild(fixture, ref message);
                NativeLayoutRenderer.RenderFaultForTests = null;
                AssertScreen(result, Result.Failed, message, "The text of \"Spec.docx\" was not rebuilt.",
                    owned ? Refusals.Named : undone + frame, file, Editing.CannotMoveElement);

                fixture = Conflict();
                if (!owned) WorksharingUtils.Owners.Clear();
                Refuse(Editing.OwnedByOther);
                LinkRenderCore.RequireUnchangedFaultForTests = link => new DocxSourceChangedException("changed");
                result = Rebuild(fixture, ref message);
                AssertScreen(result, Result.Failed, message, "The text of \"Spec.docx\" was not rebuilt.",
                    LinkStateTextTests.Changed, file, Editing.OwnedByOther);
            }

            var style = Conflict();
            var type = new TextNoteType(style.Document, 9130) { Name = "RWP - Spec" };
            type.SetForTests(BuiltInParameter.TEXT_FONT, new Parameter(type, StorageType.String, 0));
            type.SetForTests(BuiltInParameter.TEXT_SIZE, new Parameter(type, StorageType.Double, 1) { SetReturnsTrueForTests = false });
            style.Document.AddElementForTests(type);
            Refuse(Editing.CannotMoveElement);
            var outcome = EditStyleCommand.ApplyStyleForDialog(style.Document, style.Sheet, style.Links[0],
                new RwpStylePreset { TextTypeId = type.Id },
                new RwpStyleEditRequest { BaseTextTypeId = type.Id, FontName = "Arial", PresetName = "Spec", TextSizeFeet = 1, WidthFactor = 1 });
            Program.Assert(outcome.RejectedField == StyleParameterField.TextSize && !outcome.Committed && TaskDialog.ShowCountForTests == 0,
                "A rejected size no longer points to its field: " + outcome.Heading + " " + outcome.Details);
        }

        internal static void TestFatalConflict()
        {
            var fixture = Conflict();
            Refuse(Editing.OwnedByOther);
            Transaction.ScriptCommitFaultsForTests(new RegenerationFailedException("fatal"));
            string message = "old";
            Result result = Rebuild(fixture, ref message);
            Program.Assert(result == Result.Failed && message == "" && TaskDialog.ShowCountForTests == 1 &&
                TaskDialog.LastMainContentForTests == TransactionCommit.CheckTheModelBeforeContinuing &&
                !WorksharingUtils.Events.Contains("checkout") && Document.PoisonAccessCountForTests == 0,
                "Read after fatal regeneration or reported a refusal.");
            fixture = Conflict();
            Refuse(Editing.OwnedByOther);
            WorksharingUtils.Fault = new RegenerationFailedException("fatal advisory");
            var batch = Execute(fixture);
            Program.Assert(batch.Links[0].StopsBatch && Transaction.StartCountForTests == 1 &&
                Document.PoisonAccessCountForTests == 0, "A fatal advisory allowed later document access.");
        }

        internal static void TestStandaloneHandlers()
        {
            string message = String.Empty;
            var fixture = Conflict(false);
            Transaction.ScriptCommitStatusesForTests(TransactionStatus.RolledBack);
            Result result = ImportDocxCommand.Link(fixture.Document, fixture.Sheet, "Spec.docx", ref message);
            Program.Assert(result == Result.Failed && TaskDialog.LastMainContentForTests == TransactionCommit.RevitUndidTheChange &&
                !WorksharingUtils.Events.Contains("configured"), "Standalone Link changed.");
            fixture = Conflict(false);
            Transaction.ScriptCommitStatusesForTests(TransactionStatus.RolledBack);
            result = Rebuild(fixture, ref message);
            Program.Assert(result == Result.Failed && TaskDialog.LastMainContentForTests ==
                "Revit undid the change, so the text on the sheet was not changed. Try again." &&
                !WorksharingUtils.Events.Contains("configured"), "Standalone Rebuild changed.");
            fixture = Conflict(false);
            Transaction.ScriptCommitStatusesForTests(TransactionStatus.RolledBack);
            var batch = Execute(fixture);
            Program.Assert(batch.Links[0].CommittedWork && !WorksharingUtils.Events.Contains("configured") &&
                batch.Links[0].Reason == TransactionCommit.Describe(TransactionStatus.RolledBack), "Standalone Update changed.");
            fixture = Conflict(false);
            Transaction.FailuresForTests.Enqueue(null);
            Refuse(Editing.OwnedByOther);
            result = Place(fixture, ref message);
            Program.Assert(result == Result.Succeeded && TaskDialog.LastMainContentForTests ==
                "The text could not be drawn, so that part was undone. The frame stays on the sheet. Use Update Word Text to try again." &&
                !TaskDialog.LastExpandedContentForTests.Contains(Editing.OwnedByOther.Guid.ToString()) &&
                WorksharingUtils.Events.SequenceEqual(new[] { "commit Committed", "configured", "ProceedWithRollBack",
                "commit RolledBack", "assimilate" }), "Standalone Place changed.");
        }

        // Revit localizes its messages, so a replaced message must not take the IDs with it.
        private const string Localized = "\u5931\u6557";

        private static void AssertFailureIds(RefreshBatch batch, FailureDefinitionId id)
        {
            string message;
            Result result = Complete(batch, false, out message);
            string key = id.Guid + " [72000]";
            string details = TaskDialog.LastExpandedContentForTests;
            string shown = message + TaskDialog.LastMainContentForTests;
            string reported = RefreshSelectedCommand.RecordEvidenceAndDescribe(batch, false).Details;
            Program.Assert(reported.Contains(key) && !reported.Contains(Localized), "Manage Links lost the failure ID: " + reported);
            Program.Assert(File.ReadAllText(Phase1ArtifactWriter.GetPath(RefreshEvidence.BatchFileName)).Contains(key) &&
                !shown.Contains(id.Guid.ToString()) && !shown.Contains(Localized), "Update record or screen: " + shown);
            Program.Assert(batch.Links.Single().OutcomeNotConfirmed
                ? result == Result.Failed && details == null && TaskDialog.ShowCountForTests == 0 &&
                    message.Contains(TransactionCommit.CheckTheModelBeforeContinuing)
                : result == Result.Succeeded && message == "" && TaskDialog.ShowCountForTests == 1 &&
                    details.Contains(key) && !details.Contains(Localized) && TaskDialog.LastMainContentForTests == Refusals.Named,
                "Update lost the failure ID: " + details);
        }

        internal static void TestLocalizedFailures()
        {
            foreach (bool fatal in new[] { false, true })
            {
                Func<Exception> fault = () => fatal ? (Exception)new RegenerationFailedException(Localized)
                    : new System.InvalidOperationException(Localized);
                var fixture = Conflict();
                Refuse(Editing.OwnedByOther);
                Transaction.ScriptCommitFaultsForTests(fault());
                AssertFailureIds(Execute(fixture), Editing.OwnedByOther);

                fixture = Conflict();
                Refuse(Editing.OwnedByOther);
                Transaction.ScriptCommitFaultsForTests(fault());
                string message = "old";
                Result result = ImportDocxCommand.Link(fixture.Document, fixture.Sheet, "New.docx", ref message);
                AssertScreen(result, Result.Failed, message,
                    fatal ? "Revit didn't confirm whether the link to \"New.docx\" was saved." : "The link to \"New.docx\" was not saved.",
                    fatal ? TransactionCommit.CheckTheModelBeforeContinuing : Refusals.Named.Replace("this text", "this sheet"),
                    "RWP_Phase2_ImportPreview.last.txt", Editing.OwnedByOther);
                Program.Assert(WorksharingUtils.Events.Contains("checkout") == !fatal, "Link read the owner at the wrong time.");

                foreach (bool second in new[] { false, true })
                {
                    fixture = Conflict();
                    if (second)
                    {
                        Transaction.FailuresForTests.Enqueue(null);
                        Transaction.ScriptCommitStatusesForTests(TransactionStatus.Committed);
                    }
                    Refuse(Editing.OwnedByOther);
                    Transaction.ScriptCommitFaultsForTests(fault());
                    result = Place(fixture, ref message);
                    AssertScreen(result, second ? Result.Succeeded : Result.Failed, message,
                        second ? "Placed a text frame for \"Spec.docx\", but its text is not shown yet." : "The text frame was not placed.",
                        (fatal ? (second ? "The text could not be drawn, so that part was undone. The frame stays on the sheet. Use Update Word Text to try again."
                                : "Something went wrong while placing the frame.")
                            : Refusals.Named.Replace("this text", "this sheet") +
                                (second ? " The frame stays on the sheet. Use Update Word Text to add the text. You don't need to place the frame again." : "")),
                        PlaceRecord, Editing.OwnedByOther);
                    Program.Assert(WorksharingUtils.Events.Contains("checkout") == !fatal &&
                        !TaskDialog.LastExpandedContentForTests.Contains(Localized), "Place read the owner at the wrong time.");
                }
            }
        }

        internal static void TestUnsafeUpdate()
        {
            foreach (bool pending in new[] { true, false })
            {
                var fixture = Conflict();
                Refuse(Editing.CannotEditElements);
                if (pending) Transaction.ScriptCommitStatusesForTests(TransactionStatus.Pending);
                else
                {
                    Transaction.ScriptCommitFaultsForTests(new System.InvalidOperationException("commit failed"));
                    Transaction.ScriptRollBackStatusesForTests(TransactionStatus.Error);
                }
                var batch = Execute(fixture);
                Program.Assert(batch.Links[0].StopsBatch && Transaction.StartCountForTests == 1 &&
                    !WorksharingUtils.Events.Contains("checkout") && Document.PoisonAccessCountForTests == 0,
                    "Unconfirmed update allowed reads.");
                AssertFailureIds(batch, Editing.CannotEditElements);
            }
        }

        // RS01: Revit does not confirm the render commit (Pending or Error).
        // The transaction may still be waiting for the user, so the batch stops
        // before the next link, no failure record opens another transaction,
        // and the user is told why later links were skipped.
        internal static void TestUnconfirmedRenderCommitStopsTheBatch()
        {
            foreach (TransactionStatus status in new[] { TransactionStatus.Pending, TransactionStatus.Error })
            {
                string label = "RS01 render commit " + status;
                RefreshFixture fixture = NewFixture(RenderPlan(), RenderPlan());
                SetOverflowCountsForTests(fixture, 2, 3);
                Transaction.ScriptCommitStatusesForTests(status);

                RefreshBatch batch = Execute(fixture);

                Program.Assert(batch.Links.Count == 1, label + ": the batch went on to a second link");
                LinkRefreshResult first = batch.Links[0];
                Program.Assert(first.StopsBatch && first.ResultCode == "Failed" && !first.Succeeded &&
                    !first.CommittedWork && first.RenderTransactionStarted && first.OverflowParagraphCount == 0,
                    label + ": the link is not a failed, batch-stopping, uncommitted render");
                Program.Assert(first.Reason == TransactionCommit.Describe(status) &&
                    !first.Reason.Contains("did not modify the model"),
                    label + ": the reason is not the not-confirmed sentence: " + first.Reason);
                Program.Assert(LinkRenderCore.PreparedLinksForTests.Count == 1 &&
                    Transaction.StartCountForTests == 1 &&
                    LinkRenderStateRepository.RefreshChecksForTests.Count == 0,
                    label + ": a later link was prepared, or a transaction was opened after the unconfirmed commit");

                AssertStoppedFailureIsShown(batch, first, label);
            }
        }

        internal static void TestFatalRenderCommitStopsWithoutFurtherDocumentAccess()
        {
            RefreshFixture fixture = NewFixture(RenderPlan(), RenderPlan());
            Document.ResetPoisonStateForTests();
            Autodesk.Revit.Exceptions.RegenerationFailedException expected =
                new Autodesk.Revit.Exceptions.RegenerationFailedException("fatal render commit");
            Transaction.ScriptCommitFaultsForTests(expected);

            RefreshBatch batch = Execute(fixture);

            LinkRefreshResult result = batch.Links[0];
            Program.Assert(batch.Links.Count == 1 && result.ResultCode == "Failed" &&
                result.Reason == TransactionCommit.DescribeNotConfirmedAfterFailure(expected) &&
                result.StopsBatch && !result.Succeeded && result.Error == String.Empty,
                "RS fatal render commit returns the managed failed result");
            Program.Assert(Document.PoisonAccessCountForTests == 0 &&
                Transaction.RollBackCountForTests == 1 && Document.CleanupAccessCountForTests >= 2,
                "RS fatal render commit permits owned cleanup only");
            Program.Assert(LinkRenderCore.PreparedLinksForTests.Count == 1 &&
                String.IsNullOrEmpty(result.AfterFullSha256) &&
                String.IsNullOrEmpty(result.AfterInvariantSha256) && !result.RefreshInvariantUnchanged,
                "RS fatal render commit takes no after snapshot and prepares no later link");
            AssertFatalComplete(batch, expected, false, false, "RS fatal render commit");
        }

        internal static void TestFatalRefreshOrigins()
        {
            AssertFatalOrigin("before snapshot", delegate(RefreshFixture fixture, RegenerationFailedException fatal)
            {
                LinkStateSnapshotService.FaultCallForTests = 1;
                LinkStateSnapshotService.FaultForTests = fatal;
            }, 0);
            AssertFatalOrigin("Prepare", delegate(RefreshFixture fixture, RegenerationFailedException fatal)
            {
                LinkRenderCore.FailPrepareForTests(fixture.Links[0].LinkGuid, fatal);
            }, 0);
            AssertFatalOrigin("render", delegate(RefreshFixture fixture, RegenerationFailedException fatal)
            {
                NativeLayoutRenderer.RenderFaultForTests = fatal;
            }, 1);
            AssertFatalOrigin("entry Regenerate", delegate(RefreshFixture fixture, RegenerationFailedException fatal)
            {
                fixture.Document.ScriptRegenerateForTests(fatal);
            }, 1);
            AssertFatalOrigin("record", delegate(RefreshFixture fixture, RegenerationFailedException fatal)
            {
                LinkRenderStateRepository.MarkSuccessfulFaultForTests = fatal;
            }, 1);
            AssertFatalOrigin("skip audit commit", delegate(RefreshFixture fixture, RegenerationFailedException fatal)
            {
                LinkRenderCore.PlanForTests(fixture.Links[0].LinkGuid, SkipPlan());
                Transaction.ScriptCommitFaultsForTests(fatal);
            }, 1, SkipPlan());
            AssertFatalOrigin("block audit commit", delegate(RefreshFixture fixture, RegenerationFailedException fatal)
            {
                Transaction.ScriptCommitFaultsForTests(fatal);
            }, 1, LinkRefreshPlanner.Plan(SourceAccessState.Missing, SourceShaFreshnessState.NotBaselined,
                RenderCompatibilityState.Compatible, AssignmentLayoutState.Current));
            AssertFatalOrigin("failure-record transaction", delegate(RefreshFixture fixture, RegenerationFailedException fatal)
            {
                NativeLayoutRenderer.RenderFaultForTests = new System.InvalidOperationException("ordinary render fault");
                Transaction.ScriptCommitFaultsForTests(fatal);
            }, 1, null, "ordinary render fault", 1);
            AssertFatalDisposeKeepsOriginalFailure();
            TestFatalAfterSnapshotPreservesCommittedRender();
            TestFatalAfterSnapshotPreservesOrdinaryFailure();
        }

        internal static void TestFatalSecondLinkKeepsCommittedBatchResult()
        {
            RefreshFixture fixture = NewFixture(RenderPlan(), RenderPlan());
            SetOverflowCountsForTests(fixture, 2, 3);
            Document.ResetPoisonStateForTests();
            RegenerationFailedException expected = new RegenerationFailedException("fatal second link commit");
            Transaction.ScriptCommitStatusesForTests(TransactionStatus.Committed);
            Transaction.ScriptCommitFaultsForTests(expected);

            RefreshBatch batch = Execute(fixture);
            Program.Assert(batch.Links.Count == 2 && batch.Links[0].CommittedWork &&
                batch.Links[0].OverflowParagraphCount == 2 && batch.Links[1].OverflowParagraphCount == 0 &&
                batch.Links[1].Reason == TransactionCommit.DescribeNotConfirmedAfterFailure(expected),
                "RS fatal second link keeps first link's commit");
            AssertFatalComplete(batch, expected, true, true, "RS fatal second link");
        }

        private static void AssertFatalDisposeKeepsOriginalFailure()
        {
            RefreshFixture fixture = NewFixture(RenderPlan(), RenderPlan());
            RegenerationFailedException original = new RegenerationFailedException("original render regeneration failure");
            Transaction.ScriptDisposeFaultsForTests(new System.InvalidOperationException("secondary dispose failure"));
            NativeLayoutRenderer.RenderFaultForTests = original;

            RefreshBatch batch = Execute(fixture);
            LinkRefreshResult result = batch.Links[0];
            Program.Assert(result.Reason == TransactionCommit.DescribeNotConfirmedAfterFailure(original) &&
                result.StopsBatch && result.Error == String.Empty && Transaction.RollBackCountForTests == 1,
                "RS fatal Dispose failure did not replace the original fatal failure");
            Program.Assert(Document.PoisonAccessCountForTests == 0,
                "RS fatal Dispose case accessed the document after the fatal");
        }

        private static void TestFatalAfterSnapshotPreservesCommittedRender()
        {
            RefreshFixture fixture = NewFixture(RenderPlan(), RenderPlan());
            SetOverflowCountsForTests(fixture, 2, 3);
            RegenerationFailedException expected = new RegenerationFailedException("fatal after committed render");
            LinkStateSnapshotService.FaultCallForTests = 3;
            LinkStateSnapshotService.FaultForTests = expected;

            RefreshBatch batch = Execute(fixture);
            LinkRefreshResult result = batch.Links[0];
            Program.Assert(result.ResultCode == "Rendered" && result.Succeeded && result.CommittedWork &&
                result.StopsBatch && result.OverflowParagraphCount == 2 &&
                result.Reason == TransactionCommit.DescribeNotConfirmedAfterFailure(expected),
                "RS after-snapshot fatal did not preserve the committed render outcome");
            Program.Assert(Transaction.RollBackCountForTests == 0 && Document.PoisonAccessCountForTests == 0,
                "RS after-snapshot fatal performed cleanup for a closed transaction or accessed the document");
            string message;
            TaskDialog.ResetShowCountForTests();
            Result complete = Complete(batch, false, out message);
            string dialog = TaskDialog.LastMainInstructionForTests;
            Program.Assert(complete == Result.Succeeded && TaskDialog.ShowCountForTests == 1 &&
                TaskDialog.LastMainContentForTests.Contains("\"rs-source-0.docx\": 2 paragraphs did not fit.") &&
                TaskDialog.LastMainContentForTests.Contains("remaining files were not updated") &&
                !dialog.Contains("Prior rendered layout: retained"),
                "RS committed render dialog misstated committed work: " + dialog);
        }

        private static void TestFatalAfterSnapshotPreservesOrdinaryFailure()
        {
            RefreshFixture fixture = NewFixture(RenderPlan(), RenderPlan());
            const string ordinaryError = "ordinary render failure before snapshot";
            RegenerationFailedException expected = new RegenerationFailedException("fatal after committed failure audit");
            NativeLayoutRenderer.RenderFaultForTests = new System.InvalidOperationException(ordinaryError);
            Transaction.ScriptCommitStatusesForTests(TransactionStatus.Committed);
            LinkStateSnapshotService.FaultCallForTests = 3;
            LinkStateSnapshotService.FaultForTests = expected;

            RefreshBatch batch = Execute(fixture);
            LinkRefreshResult result = batch.Links[0];
            Program.Assert(result.ResultCode == "Failed" && !result.Succeeded && result.CommittedWork &&
                result.Error == ordinaryError && result.StopsBatch &&
                result.Reason == TransactionCommit.DescribeNotConfirmedAfterFailure(expected),
                "RS after-snapshot fatal overwrote the ordinary failure details");
            // The ordinary render failure is rolled back before the fatal snapshot failure.
            // Keep the post-fatal assertion strict: no cleanup and no document access after the fatal error.
            Program.Assert(Transaction.RollBackCountForTests == 1 && Document.PoisonAccessCountForTests == 0 &&
                Document.PostFatalCleanupAccessLogForTests.Count == 0,
                "RS after failure-audit snapshot fatal performed cleanup for a closed transaction or accessed the document");
        }

        internal static void TestPendingRenderCommitDoesNotReadAfterLink()
        {
            RefreshFixture fixture = NewFixture(RenderPlan(), RenderPlan());
            Transaction.ScriptCommitStatusesForTests(TransactionStatus.Pending);
            int readsBefore = ManagedFrameRepository.GetImportLinksCountForTests;

            RefreshBatch batch = Execute(fixture);

            Program.Assert(batch.Links.Count == 1 && ManagedFrameRepository.GetImportLinksCountForTests == readsBefore &&
                String.IsNullOrEmpty(batch.Links[0].AfterFullSha256) &&
                String.IsNullOrEmpty(batch.Links[0].AfterInvariantSha256) && !batch.Links[0].RefreshInvariantUnchanged,
                "RS B-20 pending commit takes no after snapshot and does not reread links");
        }

        internal static void TestChangedSourceDialog(bool all, bool recorded)
        {
            AssertSourceDialog(new DocxSourceChangedException("changed"), LinkStateTextTests.Changed, all, recorded);
        }

        internal static void TestSourceFailureDialogs()
        {
            AssertSourceDialog(new FileNotFoundException(), LinkStateTextTests.Missing, false, true);
            AssertSourceDialog(new DirectoryNotFoundException(), LinkStateTextTests.Missing, true, true);
            AssertSourceDialog(new IOException(), LinkStateTextTests.Unreadable, false, true);
            AssertSourceDialog(new UnauthorizedAccessException(), LinkStateTextTests.Unreadable, true, true);
        }

        private static void AssertSourceDialog(Exception fault, string expected, bool all, bool recorded)
        {
            RefreshFixture fixture = all ? NewFixture(RenderPlan(), RenderPlan()) : NewFixture(RenderPlan());
            ImportLinkRecord first = fixture.Links[0];
            first.SourcePath = LinkStateTextTests.SpecPath;
            LinkRenderCore.RequireUnchangedFaultForTests = link => link == first ? fault : null;
            if (!recorded) Transaction.ScriptCommitStatusesForTests(TransactionStatus.RolledBack, TransactionStatus.Committed);
            RefreshBatch batch = LinkRefreshService.Execute(fixture.Document, fixture.Sheet, fixture.Links,
                all ? "RefreshAllChanged" : "RefreshSelected");
            LinkRefreshResult result = batch.Links[0];
            Program.Assert(!result.Succeeded && result.RenderWasUndone && !result.StopsBatch && result.CommittedWork == recorded &&
                LinkRenderStateRepository.RefreshChecksForTests.Single().Key == first.LinkGuid &&
                (!all || batch.Links[1].Succeeded), "Source rollback lost the audit or the next link.");
            string message;
            Result status = Complete(batch, all, out message);
            string heading = all ? "Updated 1 of 2 Word files on RS-101." : "\"Spec.docx\" was not updated.";
            string body = (all ? "\"Spec.docx\" was not updated: " : "") + expected +
                (recorded && expected != LinkStateTextTests.Changed ? " The text on the sheet was not changed." : "") +
                (recorded ? " This check was recorded." : "");
            Program.Assert(status == Result.Succeeded && message == "" && TaskDialog.ShowCountForTests == 1 &&
                TaskDialog.LastMainInstructionForTests == heading && TaskDialog.LastMainContentForTests == body &&
                LinkStateText.RefreshResult(result) == "Not updated - " + expected,
                "Unexpected update dialog: " + TaskDialog.LastMainInstructionForTests + " / " + TaskDialog.LastMainContentForTests);
        }

        internal static void TestUnconfirmedSourceRollback()
        {
            RefreshFixture fixture = NewFixture(RenderPlan());
            fixture.Links[0].SourcePath = LinkStateTextTests.SpecPath;
            LinkRenderCore.RequireUnchangedFaultForTests = link => new DocxSourceChangedException("changed");
            Transaction.ScriptRollBackStatusesForTests(TransactionStatus.Pending);
            RefreshBatch batch = Execute(fixture);
            string message;
            Program.Assert(Complete(batch, false, out message) == Result.Succeeded && batch.Links[0].OutcomeNotConfirmed &&
                TaskDialog.LastMainInstructionForTests == "\"Spec.docx\" was not updated." &&
                TaskDialog.LastMainContentForTests == "The update failed. Revit didn't confirm whether the text on the sheet was changed. This check was recorded. " +
                    TransactionCommit.CheckTheModelBeforeContinuing &&
                LinkStateText.RefreshResult(batch.Links[0]) == "Not updated - " + TransactionCommit.CheckTheModelBeforeContinuing,
                "An uncertain rollback claimed that text was unchanged.");
        }

        internal static void TestSkippedRefreshDoesNotRecheckSource()
        {
            RefreshFixture fixture = NewFixture(SkipPlan());
            int checks = 0;
            LinkRenderCore.RequireUnchangedFaultForTests = link => { checks++; return null; };
            try { Execute(fixture); }
            finally { LinkRenderCore.RequireUnchangedFaultForTests = null; }
            Program.Assert(checks == 0, "unchanged refresh or confirmation record called RequireUnchanged");
        }

        internal static void TestUnidentifiedTextRecordsFailure()
        {
            RefreshFixture fixture = NewFixture(RenderPlan(), RenderPlan());
            LinkRenderCore.FailPrepareForTests(fixture.Links[0].LinkGuid, new UnidentifiedFrameTextException("A-101"));
            RefreshBatch batch = Execute(fixture);
            string message;
            Program.Assert(batch.Links[0].CommittedWork && !batch.Links[0].RenderTransactionStarted && batch.Links[1].Succeeded &&
                LinkRenderStateRepository.RefreshChecksForTests.Single().Key == fixture.Links[0].LinkGuid &&
                Complete(batch, true, out message) == Result.Succeeded &&
                TaskDialog.LastMainInstructionForTests == "Updated 1 of 2 Word files on RS-101." &&
                TaskDialog.LastMainContentForTests == "\"rs-source-0.docx\" was not updated: The frame on sheet A-101 contains text that Word Importer can't identify. If you don't need that text, delete it, then try again. The text on the sheet was not changed. This check was recorded.",
                "Unidentified text must stop drawing, record the failure and show the frame advice.");
        }

        internal static void TestOrdinaryStartFailureKeepsStartedEvidenceFlag()
        {
            RefreshFixture fixture = NewFixture(RenderPlan(), RenderPlan());
            Transaction.ScriptStartFaultsForTests(new System.InvalidOperationException("ordinary start fault"));

            RefreshBatch batch = Execute(fixture);

            Program.Assert(batch.Links[0].RenderTransactionStarted &&
                batch.Links[0].Error == "ordinary start fault" && !batch.Links[0].StopsBatch,
                "RS ordinary Start failure preserves the pre-Start evidence flag");
        }

        internal static void TestOverflowIsReportedForEachFileInBatch()
        {
            RefreshBatch batch;
            RefreshFixture fixture = NewFixture(SkipPlan());
            RefreshCompletion completion = ExecuteWithOverflowCounts(fixture, false, out batch, 3);
            Program.Assert(batch.Links[0].Succeeded && batch.Links[0].OverflowParagraphCount == 3 &&
                completion.Headline == "No changes to \"rs-source-0.docx\", but some text still does not fit." &&
                completion.Body == "\"rs-source-0.docx\": " + LinkStateText.Overflow(3),
                "RS11 single unchanged link did not report its confirmed overflow (count " +
                    batch.Links[0].OverflowParagraphCount + "; headline " + completion.Headline + "; body " + completion.Body + ")");

            fixture = NewFixture(SkipPlan());
            completion = ExecuteWithOverflowCounts(fixture, true, out batch, 3);
            Program.Assert(completion.Headline == "No changes on RS-101, but some text still does not fit." &&
                completion.Body == "\"rs-source-0.docx\": " + LinkStateText.Overflow(3),
                "RS11 one-link sheet did not use the batch no-change heading");

            fixture = NewFixture(SkipPlan(), SkipPlan());
            completion = ExecuteWithOverflowCounts(fixture, true, out batch, 2, 1);
            Program.Assert(completion.Headline == "No changes on RS-101, but some text still does not fit." &&
                completion.Body == "\"rs-source-0.docx\": " + LinkStateText.Overflow(2) + "\n" +
                    "\"rs-source-1.docx\": " + LinkStateText.Overflow(1),
                "RS11 all unchanged links with overflow did not report each file in order");

            fixture = NewFixture(SkipPlan(), SkipPlan());
            completion = ExecuteWithOverflowCounts(fixture, true, out batch, 0, 2);
            Program.Assert(completion.Headline == "No changes on RS-101, but some text still does not fit." &&
                completion.Body == "\"rs-source-1.docx\": " + LinkStateText.Overflow(2),
                "RS11 partial unchanged overflow did not omit the zero-count file");

            fixture = NewFixture(SkipPlan(), SkipPlan());
            completion = ExecuteWithOverflowCounts(fixture, true, out batch, 0, 0);
            Program.Assert(completion.Headline == "No changes. All 2 Word files on RS-101 are up to date." &&
                completion.Body == String.Empty && batch.Links.All(item => item.OverflowParagraphCount == 0),
                "RS11 zero-count unchanged links changed the existing heading or body");

            fixture = NewFixture(RenderPlan(), SkipPlan());
            completion = ExecuteWithOverflowCounts(fixture, true, out batch, 2, 0);
            Program.Assert(completion.Headline == "Updated 1 of 2 Word files on RS-101." &&
                completion.Body == "\"rs-source-0.docx\": " + LinkStateText.Overflow(2),
                "RS11 render-only overflow changed the mixed heading or file order");

            fixture = NewFixture(RenderPlan(), SkipPlan());
            completion = ExecuteWithOverflowCounts(fixture, true, out batch, 0, 2);
            Program.Assert(completion.Headline == "Updated 1 of 2 Word files on RS-101." &&
                completion.Body == "\"rs-source-1.docx\": " + LinkStateText.Overflow(2),
                "RS11 skip-only overflow changed the mixed heading or file order");

            fixture = NewFixture(RenderPlan(), SkipPlan());
            completion = ExecuteWithOverflowCounts(fixture, true, out batch, 1, 2);
            Program.Assert(completion.Headline == "Updated 1 of 2 Word files on RS-101." &&
                completion.Body == "\"rs-source-0.docx\": " + LinkStateText.Overflow(1) + "\n" +
                    "\"rs-source-1.docx\": " + LinkStateText.Overflow(2),
                "RS11 mixed render and skip overflow was not reported per file in order");

            fixture = NewFixture(RenderPlan(), MissingPlan());
            completion = ExecuteWithOverflowCounts(fixture, true, out batch, 1, 3);
            Program.Assert(completion.Headline == "Updated 1 of 2 Word files on RS-101." &&
                batch.Links[0].OverflowParagraphCount == 1 && batch.Links[1].OverflowParagraphCount == 0 &&
                completion.Body.Contains("\"rs-source-0.docx\": 1 paragraph did not fit.") &&
                !completion.Body.Contains("3 paragraphs did not fit"),
                "RS11 failure mix did not keep only the committed render count");

            fixture = NewFixture(SkipPlan(), SkipPlan());
            Transaction.ScriptCommitStatusesForTests(TransactionStatus.Committed, TransactionStatus.Pending);
            completion = ExecuteWithOverflowCounts(fixture, true, out batch, 2, 3);
            Program.Assert(batch.Links.Count == 2 && batch.Links[0].OverflowParagraphCount == 2 &&
                batch.Links[1].OverflowParagraphCount == 0 &&
                completion.Body.Contains("\"rs-source-0.docx\": 2 paragraphs did not fit.") &&
                !completion.Body.Contains("3 paragraphs did not fit"),
                "RS11 later pending audit did not preserve only the prior successful count");

            fixture = NewFixture(SkipPlan());
            RegenerationFailedException fatal = new RegenerationFailedException("fatal after skip audit");
            LinkStateSnapshotService.FaultCallForTests = 3;
            LinkStateSnapshotService.FaultForTests = fatal;
            completion = ExecuteWithOverflowCounts(fixture, true, out batch, 2);
            Program.Assert(batch.Links.Count == 1 && batch.Links[0].Succeeded && batch.Links[0].StopsBatch &&
                batch.Links[0].OverflowParagraphCount == 2 &&
                completion.Headline == "No changes on RS-101, but some text still does not fit." &&
                !completion.Headline.Contains("up to date") &&
                completion.Body.Contains("\"rs-source-0.docx\": 2 paragraphs did not fit."),
                "RS11 after-commit stop lost the confirmed count or said up to date");

            fixture = NewFixture(RenderPlan());
            Transaction.ScriptCommitStatusesForTests(TransactionStatus.Pending);
            completion = ExecuteWithOverflowCounts(fixture, false, out batch, 2);
            Program.Assert(batch.Links[0].OverflowParagraphCount == 0 &&
                !completion.Body.Contains("paragraphs did not fit"),
                "RS11 pending render commit exposed an unconfirmed overflow count");

            fixture = NewFixture(RenderPlan());
            Transaction.ScriptCommitStatusesForTests(TransactionStatus.RolledBack);
            completion = ExecuteWithOverflowCounts(fixture, false, out batch, 2);
            Program.Assert(batch.Links[0].OverflowParagraphCount == 0 &&
                !completion.Body.Contains("paragraphs did not fit"),
                "RS11 rolled-back render exposed an overflow count");

            fixture = NewFixture(RenderPlan());
            NativeLayoutRenderer.RenderFaultForTests = new System.InvalidOperationException("RS11 render failure");
            completion = ExecuteWithOverflowCounts(fixture, false, out batch, 2);
            Program.Assert(batch.Links[0].OverflowParagraphCount == 0 &&
                !completion.Body.Contains("paragraphs did not fit"),
                "RS11 render exception exposed an overflow count");

            fixture = NewFixture(SkipPlan());
            Transaction.ScriptCommitStatusesForTests(TransactionStatus.Pending);
            completion = ExecuteWithOverflowCounts(fixture, false, out batch, 2);
            Program.Assert(batch.Links[0].OverflowParagraphCount == 0 &&
                !completion.Body.Contains("paragraphs did not fit"),
                "RS11 pending refresh audit exposed an overflow count");
        }

        internal static void TestP7SourceProblemSaysTextWasNotChanged()
        {
            LinkRefreshResult item = SyntheticResult("missing.docx", RefreshPlanAction.Blocked, "SourceMissing", false, 0);
            item.SourceAccess = SourceAccessState.Missing;
            item.CommittedWork = true;
            AssertP7Text(item, "was not found", "The text on the sheet was not changed. This check was recorded.", false);
            TestContractChangedDetailsRequireSuccessfulRender();
        }

        private static void TestContractChangedDetailsRequireSuccessfulRender()
        {
            const string expected = "Updated because this version of Word Importer draws text differently.";
            LinkRefreshResult successful = SyntheticResult("success.docx", RefreshPlanAction.Render, "Rendered", true, 0);
            successful.ContractChanged = true;
            Program.Assert(LinkStateText.ContractChangedDetails(successful) == expected,
                "F contract-change details were missing after a successful render");

            LinkRefreshResult missing = SyntheticResult("missing.docx", RefreshPlanAction.Blocked, "SourceMissing", false, 0);
            missing.SourceAccess = SourceAccessState.Missing;
            missing.CommittedWork = true;
            missing.ContractChanged = true;
            Program.Assert(!missing.RenderTransactionStarted && missing.CommittedWork &&
                String.IsNullOrEmpty(LinkStateText.ContractChangedDetails(missing)),
                "F contract-change details appeared after only a missing-source check was committed");

            LinkRefreshResult undone = SyntheticResult("undone.docx", RefreshPlanAction.Render, "Failed", false, 0);
            undone.RenderTransactionStarted = true;
            undone.RenderRollbackConfirmed = true;
            undone.CommittedWork = true;
            undone.ContractChanged = true;
            Program.Assert(undone.RenderWasUndone && String.IsNullOrEmpty(LinkStateText.ContractChangedDetails(undone)),
                "F contract-change details appeared after the render was undone");

            LinkRefreshResult failedRender = SyntheticResult("failed.docx", RefreshPlanAction.Render, "Failed", false, 0);
            failedRender.ContractChanged = true;
            RefreshBatch mixedBatch = SyntheticBatch(successful, failedRender);
            Program.Assert(LinkStateText.ContractChangedDetails(mixedBatch.Links[0]) == expected &&
                String.IsNullOrEmpty(LinkStateText.ContractChangedDetails(mixedBatch.Links[1])),
                "F contract-change details were not limited to the successful link in a mixed batch");
        }

        internal static void TestP7NoFramesSaysTextWasNotChanged()
        {
            LinkRefreshResult item = SyntheticResult("empty.docx", RefreshPlanAction.Blocked, "NoFrames", false, 0);
            item.Assignment = AssignmentLayoutState.NoFrames;
            item.CommittedWork = true;
            AssertP7Text(item, "It has no text frame yet. Use Place Text Frame.", "The text on the sheet was not changed. This check was recorded.", false);
        }

        internal static void TestP7StaticCheckFailureSaysTextWasNotChanged()
        {
            LinkRefreshResult item = SyntheticResult("style.docx", RefreshPlanAction.Blocked, "Failed", false, 0);
            item.CommittedWork = true;
            AssertP7Text(item, "Its frames or text style need attention.", "The text on the sheet was not changed. This check was recorded.", false);
        }

        internal static void TestP7ConfirmedRenderRollbackSaysThatPartWasUndone()
        {
            LinkRefreshResult item = SyntheticResult("rollback.docx", RefreshPlanAction.Render, "Failed", false, 0);
            item.RenderTransactionStarted = true;
            item.RenderRollbackConfirmed = true;
            item.FrameProblemSentence = FrameTooSmallException.ExpectedTooSmall;
            item.CommittedWork = true;
            AssertP7Text(item, "The text could not be drawn, so that part was undone. Try again.", "This check was recorded.", false);
            Program.Assert(TaskDialog.LastMainContentForTests.Contains(FrameTooSmallException.ExpectedTooSmall),
                "P7 confirmed rollback omitted the too-small recovery sentence");
        }

        internal static void TestP7RenderExceptionRecordsRollbackConfirmation()
        {
            RefreshFixture fixture = NewFixture(RenderPlan());
            NativeLayoutRenderer.RenderFaultForTests = new FrameTooSmallException("synthetic too-small render");
            RefreshBatch confirmedBatch = Execute(fixture);
            LinkRefreshResult confirmed = confirmedBatch.Links[0];
            Program.Assert(confirmed.RenderTransactionStarted && confirmed.RenderRollbackConfirmed &&
                confirmed.CommittedWork && !confirmed.Succeeded,
                "ordinary render exception did not capture the confirmed rollback and audit commit");
            string message;
            Complete(confirmedBatch, false, out message);
            Program.Assert(TaskDialog.LastMainContentForTests.Contains("that part was undone") &&
                TaskDialog.LastMainContentForTests.Contains(FrameTooSmallException.ExpectedTooSmall),
                "confirmed render rollback did not use the P7 recovery wording");

            fixture = NewFixture(RenderPlan());
            NativeLayoutRenderer.RenderFaultForTests = new System.InvalidOperationException("synthetic rollback uncertainty");
            Transaction.ScriptRollBackStatusesForTests(TransactionStatus.Pending);
            RefreshBatch uncertainBatch = Execute(fixture);
            LinkRefreshResult uncertain = uncertainBatch.Links[0];
            Program.Assert(uncertain.RenderTransactionStarted && !uncertain.RenderRollbackConfirmed &&
                uncertain.CommittedWork && !uncertain.Succeeded,
                "ordinary render exception treated an unconfirmed rollback as confirmed");
            Complete(uncertainBatch, false, out message);
            Program.Assert(TaskDialog.LastMainContentForTests.Contains("Revit didn't confirm whether the text on the sheet was changed") &&
                TaskDialog.LastMainContentForTests.Contains(TransactionCommit.CheckTheModelBeforeContinuing) &&
                !TaskDialog.LastMainContentForTests.Contains("The text on the sheet was not changed."),
                "unconfirmed render rollback claimed the sheet was unchanged");
        }

        internal static void TestRecordedRollbackFrameWording()
        {
            RefreshFixture fixture = NewFixture(RenderPlan());
            fixture.Links[0].SourcePath = "Spec.docx";
            NativeLayoutRenderer.RenderFaultForTests = new FrameTooSmallException("synthetic too-small render");
            RefreshBatch confirmedBatch = Execute(fixture);
            LinkRefreshResult confirmed = confirmedBatch.Links[0];
            string message;
            Complete(confirmedBatch, false, out message);
            Program.Assert(confirmed.FrameProblemSentence == FrameTooSmallException.ExpectedTooSmall &&
                TaskDialog.LastMainInstructionForTests == "\"Spec.docx\" was not updated." &&
                TaskDialog.LastMainContentForTests == "The text could not be drawn, so that part was undone. Try again. " +
                    FrameTooSmallException.ExpectedTooSmall + " This check was recorded." &&
                TaskDialog.LastExpandedContentForTests == "\"Spec.docx\": Not updated - " + FrameTooSmallException.ExpectedTooSmall + " (Result code: Failed - " +
                    "Refresh failed; prior rendered layout was retained. - synthetic too-small render)",
                "RS26 confirmed rollback headline or frame-problem sentence differs");

            fixture = NewFixture(RenderPlan());
            fixture.Links[0].SourcePath = "Spec.docx";
            NativeLayoutRenderer.RenderFaultForTests = new System.InvalidOperationException("synthetic rollback uncertainty");
            Transaction.ScriptRollBackStatusesForTests(TransactionStatus.Pending);
            RefreshBatch uncertainBatch = Execute(fixture);
            LinkRefreshResult uncertain = uncertainBatch.Links[0];
            Complete(uncertainBatch, false, out message);
            Program.Assert(uncertain.RenderTransactionStarted && !uncertain.RenderRollbackConfirmed &&
                uncertain.FrameProblemSentence == null &&
                TaskDialog.LastMainInstructionForTests == "\"Spec.docx\" was not updated." &&
                TaskDialog.LastMainContentForTests == "The update failed. Revit didn't confirm whether the text on the sheet was changed. This check was recorded. " +
                    TransactionCommit.CheckTheModelBeforeContinuing &&
                TaskDialog.LastExpandedContentForTests == "\"Spec.docx\": Not updated - " + TransactionCommit.CheckTheModelBeforeContinuing + " (Result code: Failed - " +
                    "Refresh failed; prior rendered layout was retained. - synthetic rollback uncertainty)" &&
                !TaskDialog.LastMainContentForTests.Contains(FrameTooSmallException.ExpectedTooSmall),
                "RS26 unconfirmed rollback offered frame advice or omitted model-check guidance");
        }

        internal static void TestP7UnconfirmedRenderRollbackDoesNotClaimUnchangedText()
        {
            LinkRefreshResult item = SyntheticResult("unknown.docx", RefreshPlanAction.Render, "Failed", false, 0);
            item.RenderTransactionStarted = true;
            item.CommittedWork = true;
            AssertP7Text(item, "The update failed. Revit didn't confirm whether the text on the sheet was changed.",
                "This check was recorded.", true);
        }

        internal static void TestP8aAndP8bUseDifferentCertaintyWording()
        {
            LinkRefreshResult discarded = SyntheticResult("discarded.docx", RefreshPlanAction.Blocked, "Failed", false, 0);
            string discardedMessage;
            Result discardedResult = Complete(SyntheticBatch(discarded), false, out discardedMessage);
            LinkRefreshResult uncertain = SyntheticResult("uncertain.docx", RefreshPlanAction.Blocked, "Failed", false, 0);
            uncertain.StopsBatch = true;
            uncertain.Reason = "unconfirmed";
            string uncertainMessage;
            Result uncertainResult = Complete(SyntheticBatch(uncertain), false, out uncertainMessage);
            Program.Assert(discardedResult == Result.Failed && discardedMessage.Contains("Nothing was changed.") &&
                uncertainResult == Result.Failed && uncertainMessage.Contains("Revit didn't confirm whether") &&
                !uncertainMessage.Contains("Nothing was changed."), "P8a and P8b certainty wording differs incorrectly");

            LinkRefreshResult ordinary = SyntheticResult("first.docx", RefreshPlanAction.Blocked, "Failed", false, 0);
            LinkRefreshResult secondStopped = SyntheticResult("second.docx", RefreshPlanAction.Blocked, "Failed", false, 0);
            secondStopped.StopsBatch = true;
            secondStopped.Reason = "unconfirmed";
            string secondStopMessage;
            Result secondStopResult = Complete(SyntheticBatch(ordinary, secondStopped), false, out secondStopMessage);
            Program.Assert(secondStopResult == Result.Failed && secondStopMessage.Contains("second.docx") &&
                !secondStopMessage.Contains("Nothing was changed."), "A second-link batch stop was reported as unchanged");

            LinkRefreshResult unconfirmedRender = SyntheticResult("render.docx", RefreshPlanAction.Render, "Failed", false, 0);
            unconfirmedRender.RenderTransactionStarted = true;
            unconfirmedRender.RenderRollbackConfirmed = false;
            string unconfirmedRenderMessage;
            Result unconfirmedRenderResult = Complete(SyntheticBatch(unconfirmedRender), false, out unconfirmedRenderMessage);
            Program.Assert(unconfirmedRenderResult == Result.Failed && unconfirmedRenderMessage.Contains("Revit didn't confirm whether") &&
                !unconfirmedRenderMessage.Contains("Nothing was changed."), "An unconfirmed render rollback was reported as unchanged");
        }

        internal static void TestP7EvidenceWriteFailureKeepsAuditFacts()
        {
            LinkRefreshResult item = SyntheticResult("record.docx", RefreshPlanAction.Render, "Failed", false, 0);
            item.RenderTransactionStarted = true;
            item.RenderRollbackConfirmed = true;
            item.CommittedWork = true;
            Phase1ArtifactWriter.WriteFault = ThrowingWriter("p7 record write fault");
            try
            {
                string message;
                Result result = Complete(SyntheticBatch(item), false, out message);
                Program.Assert(result == Result.Succeeded &&
                    TaskDialog.LastMainContentForTests.Contains("The text could not be drawn, so that part was undone.") &&
                    TaskDialog.LastMainContentForTests.Contains("This check was recorded.") &&
                    TaskDialog.LastMainContentForTests.Contains("Word Importer couldn't write its record file."),
                    "P7 record-file write failure lost audit facts");
            }
            finally
            {
                Phase1ArtifactWriter.WriteFault = null;
            }
        }

        internal static void TestRefreshEvidenceJsonMatchesExistingFormat()
        {
            LinkRefreshResult item = new LinkRefreshResult
            {
                LinkGuid = new Guid("11111111-2222-3333-4444-555555555555"),
                SourcePath = "C:\\Docs\\Spec.docx",
                SheetNumber = "A101",
                Action = RefreshPlanAction.Render,
                ResultCode = "Rendered",
                Reason = "ok",
                Succeeded = true,
                RenderTransactionStarted = true,
                RefreshInvariantUnchanged = true,
                BeforeFullSha256 = "before-full",
                AfterFullSha256 = "after-full",
                BeforeInvariantSha256 = "before-invariant",
                AfterInvariantSha256 = "after-invariant",
                Error = String.Empty,
                OverflowParagraphCount = 7,
                SourceAccess = SourceAccessState.Missing,
                SourceParseFailure = true,
                ContractChanged = true,
                Assignment = AssignmentLayoutState.NoFrames,
                RenderRollbackConfirmed = true,
                FrameProblemSentence = FrameTooSmallException.ExpectedTooSmall
            };
            RefreshBatch batch = new RefreshBatch
            {
                Operation = "RefreshSelected",
                ExecutedUtc = "2026-01-02T03:04:05.0000000Z",
                SheetNumber = "A101",
                Links = new List<LinkRefreshResult> { item }
            };
            string expected = String.Join(Environment.NewLine, new[]
            {
                "{",
                "  \"contract\": \"RWP v1.1 Phase 4 Refresh Batch\",",
                "  \"executedUtc\": \"2026-01-02T03:04:05.0000000Z\",",
                "  \"operation\": \"RefreshSelected\",",
                "  \"sheetNumber\": \"A101\",",
                "  \"result\": \"SUCCEEDED\",",
                "  \"renderedCount\": 1,",
                "  \"skippedCount\": 0,",
                "  \"blockedCount\": 0,",
                "  \"failedCount\": 0,",
                "  \"links\": [",
                "    {",
                "      \"linkGuid\": \"11111111-2222-3333-4444-555555555555\",",
                "      \"sourcePath\": \"C:\\\\Docs\\\\Spec.docx\",",
                "      \"sheetNumber\": \"A101\",",
                "      \"action\": \"Render\",",
                "      \"resultCode\": \"Rendered\",",
                "      \"reason\": \"ok\",",
                "      \"succeeded\": true,",
                "      \"renderTransactionStarted\": true,",
                "      \"refreshInvariantUnchanged\": true,",
                "      \"beforeFullSha256\": \"before-full\",",
                "      \"afterFullSha256\": \"after-full\",",
                "      \"beforeInvariantSha256\": \"before-invariant\",",
                "      \"afterInvariantSha256\": \"after-invariant\",",
                "      \"error\": \"\"",
                "    }",
                "  ]",
                "}"
            }) + Environment.NewLine;
            Program.Assert(RefreshEvidence.BuildJson(batch) == expected,
                "refresh evidence JSON differs from the established serialized field order and bytes");
            item.Assignment = null;
            Program.Assert(RefreshEvidence.BuildJson(batch) == expected,
                "null assignment changed the established refresh evidence JSON");
        }

        internal static void TestUnknownAssignmentAfterPrepareFault()
        {
            RefreshFixture fixture = NewFixture(RenderPlan());
            LinkRenderCore.FailPrepareForTests(fixture.Links[0].LinkGuid,
                new System.InvalidOperationException("bad bounds"));

            RefreshBatch batch = Execute(fixture);
            LinkRefreshResult item = batch.Links[0];
            string message;
            TaskDialog.ResetShowCountForTests();
            Result completed = Complete(batch, false, out message);

            Program.Assert(item.Assignment == null && !item.RenderTransactionStarted,
                "RS22 prepare fault did not leave assignment unknown and rendering unstarted");
            Program.Assert(completed == Result.Succeeded && item.CommittedWork &&
                !TaskDialog.LastMainContentForTests.Contains("It has no text frame yet. Use Place Text Frame.") &&
                !TaskDialog.LastExpandedContentForTests.Contains("It has no text frame yet. Use Place Text Frame."),
                "RS22 prepare fault was described as a link with no frame");
            Program.Assert(TaskDialog.LastMainContentForTests.Contains("Its frames or text style need attention.") &&
                TaskDialog.LastExpandedContentForTests.Contains("bad bounds") &&
                String.IsNullOrEmpty(message) && item.ResultCode == "Failed",
                "RS22 did not keep the general sentence and expose the preparation error in details only");
        }

        internal static void TestKnownAssignmentsStayDistinct()
        {
            RefreshFixture noFramesFixture = NewFixture(LinkRefreshPlanner.Plan(
                SourceAccessState.Available, SourceShaFreshnessState.Changed,
                RenderCompatibilityState.Compatible, AssignmentLayoutState.NoFrames));
            RefreshBatch noFramesBatch = Execute(noFramesFixture);
            LinkRefreshResult noFrames = noFramesBatch.Links[0];
            noFrames.CommittedWork = true;

            RefreshFixture notBaselinedFixture = NewFixture(LinkRefreshPlanner.Plan(
                SourceAccessState.Available, SourceShaFreshnessState.Changed,
                RenderCompatibilityState.Compatible, AssignmentLayoutState.NotBaselined));
            LinkRenderCore.AssignmentForTests = AssignmentLayoutState.NotBaselined;
            RefreshBatch notBaselinedBatch = Execute(notBaselinedFixture);
            LinkRefreshResult notBaselined = notBaselinedBatch.Links[0];
            notBaselined.CommittedWork = true;

            LinkRefreshResult unknown = SyntheticResult("unknown.docx", RefreshPlanAction.Blocked, "Failed", false, 0);
            unknown.Assignment = null;
            unknown.CommittedWork = true;

            string message;
            Complete(SyntheticBatch(noFrames), false, out message);
            string noFramesBody = TaskDialog.LastMainContentForTests;
            Complete(SyntheticBatch(notBaselined), false, out message);
            string notBaselinedBody = TaskDialog.LastMainContentForTests;
            Complete(SyntheticBatch(unknown), false, out message);
            string unknownBody = TaskDialog.LastMainContentForTests;

            Program.Assert(noFrames.Assignment == AssignmentLayoutState.NoFrames &&
                notBaselined.Assignment == AssignmentLayoutState.NotBaselined && unknown.Assignment == null,
                "RS23 did not preserve the three distinct assignment states");
            Program.Assert(noFramesBody.Contains("It has no text frame yet. Use Place Text Frame.") &&
                !notBaselinedBody.Contains("It has no text frame yet. Use Place Text Frame.") &&
                !unknownBody.Contains("It has no text frame yet. Use Place Text Frame."),
                "RS23 offered Place for an assignment state other than NoFrames");

            RefreshFixture renderFixture = NewFixture(RenderPlan());
            NativeLayoutRenderer.RenderFaultForTests = new System.InvalidOperationException("render fault");
            LinkRefreshResult afterRenderFault = Execute(renderFixture).Links[0];
            Program.Assert(afterRenderFault.Assignment == AssignmentLayoutState.Current,
                "RS23 lost the prepared assignment after a render fault");
        }

        internal static void TestDetailsShowDistinctReasonAndError()
        {
            string[,] values = new string[,] { { "A", "A" }, { "A", "B" }, { "A", "a" }, { "A", "" }, { "", "B" }, { null, null } };
            IList<LinkRefreshResult> items = new List<LinkRefreshResult>();
            for (int index = 0; index < values.GetLength(0); index++)
            {
                LinkRefreshResult item = SyntheticResult("details-" + index + ".docx", RefreshPlanAction.Blocked, "Failed", false, 0);
                item.Reason = values[index, 0];
                item.Error = values[index, 1];
                item.CommittedWork = true;
                items.Add(item);
            }
            string message;
            RefreshBatch batch = SyntheticBatch(items.ToArray());
            RefreshCompletion completion = RefreshSelectedCommand.RecordEvidenceAndDescribe(batch, false);
            Complete(batch, false, out message);
            string[] details = TaskDialog.LastExpandedContentForTests.Split(new[] { "\n" }, StringSplitOptions.None);
            string[] endings = new[]
            {
                "(Result code: Failed - A)", "(Result code: Failed - A - B)",
                "(Result code: Failed - A - a)", "(Result code: Failed - A)",
                "(Result code: Failed - B)", "(Result code: Failed)"
            };
            for (int index = 0; index < endings.Length; index++)
            {
                Program.Assert(details[index].EndsWith(endings[index], StringComparison.Ordinal),
                    "RS24 details did not filter/deduplicate reason and error in order: " + details[index]);
            }
            string userText = completion.Headline + "\n" + completion.Body + "\n" + completion.FailureMessage;
            Program.Assert(!userText.Contains(" - A") && !userText.Contains(" - B") &&
                String.IsNullOrEmpty(message),
                "RS24 leaked diagnostic values outside the details");
            Program.Assert(completion.Details == TaskDialog.LastExpandedContentForTests,
                "RS24 details were not included on the committed-work path");
            Program.Assert(RefreshSelectedCommand.RecordEvidenceAndDescribe(SyntheticBatch(
                SyntheticResult("uncommitted.docx", RefreshPlanAction.Blocked, "Failed", false, 0)), false).Details == String.Empty,
                "RS24 created details when nothing had committed");
        }

        internal static void TestDetailsFilterBeforeDeduplication()
        {
            LinkRefreshResult first = SyntheticResult("filter-a.docx", RefreshPlanAction.Blocked, "Failed", false, 0);
            string localized = new String(new[] { (char)0x7406, (char)0x7531 });
            first.Reason = localized;
            first.Error = "ASCII error";
            first.CommittedWork = true;
            LinkRefreshResult second = SyntheticResult("filter-b.docx", RefreshPlanAction.Blocked, "Failed", false, 0);
            second.Reason = localized + "A";
            second.Error = localized + "B";
            second.CommittedWork = true;
            LinkRefreshResult third = SyntheticResult("filter-c.docx", RefreshPlanAction.Blocked, "Failed", false, 0);
            third.Reason = "bad\u0001value";
            third.Error = String.Empty;
            third.CommittedWork = true;
            string message;
            RefreshBatch batch = SyntheticBatch(first, second, third);
            RefreshSelectedCommand.RecordEvidenceAndDescribe(batch, false);
            Complete(batch, false, out message);
            string details = TaskDialog.LastExpandedContentForTests;
            string[] detailLines = details.Split(new[] { "\n" }, StringSplitOptions.None);
            Program.Assert(detailLines.Length == 3 &&
                detailLines[0].EndsWith("(Result code: Failed - " + LinkStateTextTests.UndisplayableError + " - ASCII error)", StringComparison.Ordinal) &&
                detailLines[1].EndsWith("(Result code: Failed - " + LinkStateTextTests.UndisplayableError + ")", StringComparison.Ordinal) &&
                detailLines[2].EndsWith("(Result code: Failed - " + LinkStateTextTests.UndisplayableError + ")", StringComparison.Ordinal) &&
                detailLines[1].IndexOf(LinkStateTextTests.UndisplayableError, detailLines[1].IndexOf(LinkStateTextTests.UndisplayableError, StringComparison.Ordinal) + LinkStateTextTests.UndisplayableError.Length, StringComparison.Ordinal) < 0 &&
                !details.Contains(localized) && !details.Contains("bad"),
                "RS25 did not filter unsupported text before comparing displayed values");
            string json = RefreshEvidence.BuildJson(batch);
            Program.Assert(json.Contains(localized) && json.Contains("bad\\u0001value"),
                "RS25 changed the original evidence error or reason values");

            LinkRefreshResult writerFailure = SyntheticResult("writer-failure.docx", RefreshPlanAction.Blocked, "Failed", false, 0);
            writerFailure.Reason = localized;
            writerFailure.Error = localized;
            writerFailure.CommittedWork = true;
            RefreshBatch writerBatch = SyntheticBatch(writerFailure);
            Phase1ArtifactWriter.WriteFault = null;
            RefreshCompletion writtenCompletion = RefreshSelectedCommand.RecordEvidenceAndDescribe(writerBatch, false);
            Phase1ArtifactWriter.WriteFault = ThrowingWriter(localized);
            try
            {
                RefreshCompletion completion = RefreshSelectedCommand.RecordEvidenceAndDescribe(writerBatch, false);
                TaskDialog.ResetShowCountForTests();
                Result result = Complete(writerBatch, false, out message);
                string evidencePath = Phase1ArtifactWriter.GetPath(RefreshEvidence.BatchFileName);
                string[] writerFailureDetails = completion.Details.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
                Program.Assert(result == Result.Succeeded && completion.AnyCommitted,
                    "RS25 the artifact write failure changed the already committed audit result");
                Program.Assert(completion.Body == writtenCompletion.Body + "\n" +
                    "Word Importer couldn't write its record file.",
                    "RS25 the body contains content beyond the existing evidence-file guidance: " + completion.Body);
                Program.Assert(writerFailureDetails.Length == 3 &&
                    writerFailureDetails[0] == "\"writer-failure.docx\": Not updated - The update failed. (Result code: Failed - " +
                        LinkStateTextTests.UndisplayableError + ")" &&
                    writerFailureDetails[1] == "Intended path: " + evidencePath &&
                    writerFailureDetails[2] == LinkStateTextTests.UndisplayableError &&
                    !completion.Details.Contains(localized),
                    "RS25 artifact details did not preserve the path and replace the error: " + completion.Details);
            }
            finally
            {
                Phase1ArtifactWriter.WriteFault = null;
            }
        }

        private static void AssertP7Text(LinkRefreshResult item, string expectedBody, string expectedEnding, bool checkModel)
        {
            string message;
            Result result = Complete(SyntheticBatch(item), false, out message);
            string body = TaskDialog.LastMainContentForTests;
            Program.Assert(result == Result.Succeeded && body.Contains(expectedBody) && body.Contains(expectedEnding) &&
                (!checkModel || body.Contains(TransactionCommit.CheckTheModelBeforeContinuing)) &&
                (checkModel || !body.Contains("Revit didn't confirm whether the text on the sheet was changed.")),
                "P7 body did not match its typed outcome: " + body);
        }

        private static RefreshBatch SyntheticBatch(params LinkRefreshResult[] links)
        {
            return new RefreshBatch { Operation = "RefreshAllChanged", ExecutedUtc = "2026-01-01T00:00:00Z", SheetNumber = "A101", Links = links };
        }

        private static LinkRefreshResult SyntheticResult(string sourcePath, RefreshPlanAction action, string code, bool succeeded, int overflow)
        {
            return new LinkRefreshResult
            {
                LinkGuid = Guid.NewGuid(), SourcePath = sourcePath, SheetNumber = "A101", Action = action,
                ResultCode = code, Reason = "typed test reason", Succeeded = succeeded,
                OverflowParagraphCount = overflow, SourceAccess = SourceAccessState.Available,
                Assignment = AssignmentLayoutState.NotBaselined, Error = String.Empty
            };
        }

        private static void AssertFatalOrigin(
            string label,
            Action<RefreshFixture, RegenerationFailedException> configure,
            int expectedRollbacks,
            RefreshPlanDecision plan = null,
            string expectedError = "",
            int expectedPreFatalRollbacks = 0)
        {
            RefreshFixture fixture = NewFixture(plan ?? RenderPlan(), RenderPlan());
            Document.ResetPoisonStateForTests();
            RegenerationFailedException expected = new RegenerationFailedException("fatal " + label);
            configure(fixture, expected);

            RefreshBatch batch = Execute(fixture);
            LinkRefreshResult result = batch.Links[0];
            Program.Assert(result.ResultCode == "Failed" && result.Reason == TransactionCommit.DescribeNotConfirmedAfterFailure(expected) &&
                result.Error == expectedError && result.StopsBatch && !result.Succeeded,
                "RS fatal " + label + " is mapped from managed values");
            Program.Assert(Document.PoisonAccessCountForTests == 0 && LinkRenderCore.PreparedLinksForTests.Count <= 1,
                "RS fatal " + label + " has no post-fatal access or later preparation: " + String.Join(",", Document.PoisonAccessLogForTests));
            // An ordinary render failure can be confirmed before a later audit transaction hits a fatal error.
            // Count that rollback separately; the post-fatal cleanup assertion below remains exact.
            Program.Assert(Transaction.RollBackCountForTests == expectedRollbacks + expectedPreFatalRollbacks &&
                Document.PostFatalCleanupAccessLogForTests.Count(item => item == "Transaction.RollBack") == expectedRollbacks &&
                Document.PostFatalCleanupAccessLogForTests.All(item => item == "Transaction.RollBack" || item == "Transaction.Dispose"),
                "RS fatal " + label + " did not use exactly the expected owned-transaction cleanup");
            AssertFatalComplete(batch, expected, false, false, "RS fatal " + label, expectedError);
        }

        private static void AssertFatalComplete(RefreshBatch batch, RegenerationFailedException expected, bool batchCommand, bool succeeds, string label, string expectedError = "")
        {
            string json = RefreshEvidence.BuildJson(batch);
            Program.Assert(json.Contains("\"reason\": \"" + TransactionCommit.DescribeNotConfirmedAfterFailure(expected)) &&
                json.Contains("\"error\": \"" + expectedError + "\""), label + ": evidence JSON did not use the managed fatal result");
            string message;
            TaskDialog.ResetShowCountForTests();
            Result commandResult = Complete(batch, batchCommand, out message);
            string shownMessage = succeeds ? TaskDialog.LastMainContentForTests : message;
            Program.Assert(commandResult == (succeeds ? Result.Succeeded : Result.Failed) &&
                shownMessage.Contains("Revit didn't confirm whether"),
                label + ": Complete did not map the fatal using managed values: " + shownMessage);
            if (succeeds)
            {
                Program.Assert(shownMessage.Contains("remaining files were not updated") && TaskDialog.ShowCountForTests == 1,
                    label + ": committed batch did not show the stopped note");
            }
        }

        // RS02: the refresh-check (audit) commit is not confirmed.  The same
        // stop applies wherever that record is written: for a skipped link, for
        // the failure record after a rolled-back render, and for the failure
        // record after an exception.  A RolledBack audit commit is not a stop.
        internal static void TestUnconfirmedAuditCommitStopsTheBatch()
        {
            foreach (TransactionStatus status in new[] { TransactionStatus.Pending, TransactionStatus.Error })
            {
                // The skip path.
                string label = "RS02 skip path, audit commit " + status;
                RefreshFixture fixture = NewFixture(SkipPlan(), SkipPlan());
                SetOverflowCountsForTests(fixture, 2, 3);
                Transaction.ScriptCommitStatusesForTests(status);

                RefreshBatch batch = Execute(fixture);

                Program.Assert(batch.Links.Count == 1, label + ": the batch went on to a second link");
                LinkRefreshResult first = batch.Links[0];
                Program.Assert(first.StopsBatch && first.ResultCode == "Failed" && !first.Succeeded &&
                    !first.CommittedWork && first.OverflowParagraphCount == 0 &&
                    first.Reason == TransactionCommit.Describe(status),
                    label + ": the skipped link is not a failed, batch-stopping, uncommitted audit");
                Program.Assert(LinkRenderCore.PreparedLinksForTests.Count == 1 &&
                    Transaction.StartCountForTests == 1,
                    label + ": a later link was prepared, or a second transaction was opened");
                AssertStoppedFailureIsShown(batch, first, label);

                // The failure record after a render that Revit rolled back.
                label = "RS02 failure record after a rolled-back render, audit commit " + status;
                fixture = NewFixture(RenderPlan(), RenderPlan());
                SetOverflowCountsForTests(fixture, 2, 3);
                Transaction.ScriptCommitStatusesForTests(TransactionStatus.RolledBack, status);

                batch = Execute(fixture);

                Program.Assert(batch.Links.Count == 1, label + ": the batch went on to a second link");
                first = batch.Links[0];
                Program.Assert(first.StopsBatch && first.ResultCode == "Failed" && !first.Succeeded &&
                    !first.CommittedWork && first.OverflowParagraphCount == 0 &&
                    first.Reason == TransactionCommit.Describe(status),
                    label + ": the link is not a failed, batch-stopping, uncommitted render");
                Program.Assert(LinkRenderCore.PreparedLinksForTests.Count == 1 &&
                    Transaction.StartCountForTests == 2 &&
                    LinkRenderStateRepository.RefreshChecksForTests.Count == 1,
                    label + ": expected the render transaction, one failure record and no later link");
                AssertStoppedFailureIsShown(batch, first, label);

                // The failure record after an exception.
                label = "RS02 failure record after an exception, audit commit " + status;
                fixture = NewFixture(RenderPlan(), RenderPlan());
                SetOverflowCountsForTests(fixture, 2, 3);
                Exception fault = new System.InvalidOperationException("rs02 prepare failure " + status);
                LinkRenderCore.FailPrepareForTests(fixture.Links[0].LinkGuid, fault);
                Transaction.ScriptCommitStatusesForTests(status);

                batch = Execute(fixture);

                Program.Assert(batch.Links.Count == 1, label + ": the batch went on to a second link");
                first = batch.Links[0];
                Program.Assert(first.StopsBatch && first.ResultCode == "Failed" && !first.Succeeded &&
                    !first.CommittedWork && first.OverflowParagraphCount == 0 &&
                    first.Reason == TransactionCommit.Describe(status) &&
                    first.Error == fault.Message,
                    label + ": the link is not a failed, batch-stopping link that keeps the original error");
                Program.Assert(LinkRenderCore.PreparedLinksForTests.Count == 1 &&
                    Transaction.StartCountForTests == 1,
                    label + ": a later link was prepared, or a second transaction was opened");
                AssertStoppedFailureIsShown(batch, first, label);
            }

            // RolledBack is a known discard: nothing is committed, the batch
            // goes on, and the next link still gets its own audit record.
            string rolledBackLabel = "RS02 skip path, audit commit RolledBack";
            RefreshFixture rolledBack = NewFixture(SkipPlan(), SkipPlan());
            SetOverflowCountsForTests(rolledBack, 2, 3);
            Transaction.ScriptCommitStatusesForTests(TransactionStatus.RolledBack);

            RefreshBatch rolledBackBatch = Execute(rolledBack);

            Program.Assert(rolledBackBatch.Links.Count == 2 &&
                !rolledBackBatch.Links[0].StopsBatch && !rolledBackBatch.Links[0].CommittedWork &&
                !rolledBackBatch.Links[0].Succeeded && rolledBackBatch.Links[0].OverflowParagraphCount == 0,
                rolledBackLabel + ": a rolled-back audit commit stopped the batch or counted as committed work");
            Program.Assert(rolledBackBatch.Links[1].CommittedWork && rolledBackBatch.Links[1].Succeeded &&
                rolledBackBatch.Links[1].OverflowParagraphCount == 3,
                rolledBackLabel + ": the next link did not complete its own audit record");
        }

        internal static void TestUnresolvedLinkHasNoAuditAndBatchContinues()
        {
            foreach (bool style in new[] { false, true })
            {
                RefreshFixture fixture = NewFixture(RenderPlan(), RenderPlan());
                ImportLinkRecord bad = fixture.Links[0];
                if (style) bad.StyleResolutionError = "unavailable type";
                else LinkRenderCore.FailPrepareForTests(bad.LinkGuid, new LinkFramesUnresolvedException("no viewport"));

                RefreshBatch batch = Execute(fixture);
                Program.Assert(batch.Links.Count == 2 && !batch.Links[0].Succeeded && !batch.Links[0].StopsBatch &&
                    !batch.Links[0].RenderTransactionStarted && !batch.Links[0].CommittedWork &&
                    !String.IsNullOrEmpty(batch.Links[0].FrameProblemSentence) &&
                    batch.Links[1].LinkGuid == fixture.Links[1].LinkGuid && batch.Links[1].Succeeded &&
                    batch.Links[1].RenderTransactionStarted && Transaction.StartCountForTests == 1 &&
                    LinkRenderStateRepository.RefreshChecksForTests.Count == 0,
                    "unresolved link opened a transaction, wrote an audit, or stopped the batch");
            }
        }

        // RS03: Revit rolled the render back.  That is an ordinary failed
        // refresh: the failure is recorded and the next link runs.
        internal static void TestRolledBackRenderIsRecordedAndTheBatchContinues()
        {
            string label = "RS03 render commit RolledBack";
            RefreshFixture fixture = NewFixture(RenderPlan(), RenderPlan());
            // The first link's render is rolled back; its failure record and
            // the second link's render commit as usual.
            Transaction.ScriptCommitStatusesForTests(TransactionStatus.RolledBack);

            RefreshBatch batch = Execute(fixture);

            Program.Assert(batch.Links.Count == 2, label + ": the batch did not reach the second link");
            LinkRefreshResult first = batch.Links[0];
            LinkRefreshResult second = batch.Links[1];
            Program.Assert(!first.StopsBatch && first.ResultCode == "Failed" && !first.Succeeded &&
                first.Reason == TransactionCommit.Describe(TransactionStatus.RolledBack),
                label + ": the first link is not an ordinary rolled-back failure: " + first.Reason);
            Program.Assert(first.CommittedWork,
                label + ": the failure record of the first link was not committed");
            // The failure record is model metadata that the same refresh
            // committed, so the reason must not say the operation did not
            // modify the model; it may only speak for the rolled-back render.
            Program.Assert(!first.Reason.Contains("did not modify the model") &&
                !first.Reason.Contains("this operation") && first.Reason.Contains("this transaction"),
                label + ": the reason claims the refresh changed nothing although its failure record was committed: " +
                first.Reason);
            IList<KeyValuePair<Guid, string>> checks = LinkRenderStateRepository.RefreshChecksForTests;
            Program.Assert(checks.Count == 1 && checks[0].Key == first.LinkGuid &&
                checks[0].Value == "Failed: " + first.Reason,
                label + ": the failure was not recorded once for the first link");
            Program.Assert(second.ResultCode == "Rendered" && second.Succeeded && second.CommittedWork &&
                !second.StopsBatch,
                label + ": the second link did not render");
            Program.Assert(LinkRenderCore.PreparedLinksForTests.Count == 2 && Transaction.StartCountForTests == 3,
                label + ": expected a render, a failure record and a second render");

            foreach (bool batchCommand in new[] { true, false })
            {
                string message;
                Result result = Complete(batch, batchCommand, out message);
                Program.Assert(result == Result.Succeeded,
                    label + ": committed work did not give a succeeded result (batch command " + batchCommand + ")");
            }
        }

        // RS04: the evidence file cannot be written.  With committed work the
        // text and result stay as they were: the work is kept and the missing
        // file is reported next to it.  Without committed work no commit may be
        // claimed: the result is the failure the written-evidence case would
        // have returned, and the message only adds the missing file.
        internal static void TestEvidenceWriteFailureDoesNotClaimACommit()
        {
            string path = Phase1ArtifactWriter.GetPath(RefreshEvidence.BatchFileName);
            const string writeError = "rs04 evidence write blocked";
            try
            {
                // Nothing committed: the render and its failure record are rolled back.
                string label = "RS04 nothing committed";
                RefreshFixture fixture = NewFixture(RenderPlan());
                Transaction.ScriptCommitStatusesForTests(TransactionStatus.RolledBack, TransactionStatus.RolledBack);
                RefreshBatch batch = Execute(fixture);
                Program.Assert(!batch.Links[0].CommittedWork && !batch.Links[0].StopsBatch,
                    label + ": fixture error, the link committed work or stopped the batch");
                AssertEvidenceFailureAddsOnlyTheMissingFile(batch, path, writeError, label);

                // Nothing committed and the batch stopped on an unconfirmed commit.
                label = "RS04 stopped batch";
                fixture = NewFixture(RenderPlan(), RenderPlan());
                Transaction.ScriptCommitStatusesForTests(TransactionStatus.Pending);
                batch = Execute(fixture);
                Program.Assert(batch.Links[0].StopsBatch,
                    label + ": fixture error, the batch did not stop");
                AssertEvidenceFailureAddsOnlyTheMissingFile(batch, path, writeError, label);

                // Committed work: the render committed.
                foreach (bool batchCommand in new[] { true, false })
                {
                    label = "RS04 committed render, batch command " + batchCommand;
                    fixture = NewFixture(RenderPlan());
                    batch = Execute(fixture);
                    Program.Assert(batch.Links[0].CommittedWork,
                        label + ": fixture error, the render did not commit");
                    AssertCommittedWorkIsRetained(batch, batchCommand, path, writeError, label);
                }

                // Committed work: only the failure record committed.  The record
                // is committed model work too, so the same text and result apply.
                label = "RS04 committed failure record";
                fixture = NewFixture(RenderPlan());
                Transaction.ScriptCommitStatusesForTests(TransactionStatus.RolledBack);
                batch = Execute(fixture);
                Program.Assert(batch.Links[0].CommittedWork && !batch.Links[0].Succeeded,
                    label + ": fixture error, expected a committed failure record only");
                AssertCommittedWorkIsRetained(batch, false, path, writeError, label);
            }
            finally
            {
                Phase1ArtifactWriter.WriteFault = null;
            }
        }

        // RS05: a JSON failure must retain the resolved path so the committed
        // evidence description can still identify the intended file.
        internal static void TestJsonFailureKeepsResolvedIntendedPath()
        {
            string path = Phase1ArtifactWriter.GetPath(RefreshEvidence.BatchFileName);
            RefreshFixture fixture = NewFixture(RenderPlan());
            RefreshBatch batch = Execute(fixture);
            Program.Assert(batch.Links[0].CommittedWork,
                "RS05: fixture error, the link did not commit");
            batch.Links.Add(null);

            ArtifactWriteResult evidence = RefreshEvidence.TryWrite(batch);

            Program.Assert(!evidence.Written && evidence.FilePath == path &&
                !String.IsNullOrEmpty(evidence.Error),
                "RS05: JSON failure did not retain the intended path and error");
            string description = evidence.DescribeAfterCommit("Evidence");
            Program.Assert(description.Contains("Intended path: " + path),
                "RS05: the committed evidence description lost its intended path: " + description);
        }

        // With the evidence written, then with the write failing, for the same
        // batch with no committed work: the failing case returns the same
        // result and starts with the same message.
        private static void AssertEvidenceFailureAddsOnlyTheMissingFile(
            RefreshBatch batch,
            string path,
            string writeError,
            string label)
        {
            foreach (bool batchCommand in new[] { true, false })
            {
                string caseLabel = label + ", batch command " + batchCommand;
                Phase1ArtifactWriter.WriteFault = null;
                string writtenMessage;
                Result written = Complete(batch, batchCommand, out writtenMessage);

                Phase1ArtifactWriter.WriteFault = ThrowingWriter(writeError);
                TaskDialog.ResetShowCountForTests();
                string failedMessage;
                Result failed = Complete(batch, batchCommand, out failedMessage);

                Program.Assert(written == Result.Failed && failed == written,
                    caseLabel + ": the result changed because the evidence could not be written");
                Program.Assert(failedMessage.StartsWith(writtenMessage, StringComparison.Ordinal) &&
                    failedMessage.Length > writtenMessage.Length,
                    caseLabel + ": the message is not the written-evidence message plus a note: " + failedMessage);
                Program.Assert(failedMessage.Contains("Word Importer also couldn't write its record file."),
                    caseLabel + ": the message does not mention the record-file write failure: " + failedMessage);
                Program.Assert(!failedMessage.Contains("The model change was committed"),
                    caseLabel + ": the message claims committed work although nothing was committed: " + failedMessage);
                Program.Assert(!batch.Links.Any(item => item.StopsBatch) || failedMessage.Contains("remaining files were not updated"),
                    caseLabel + ": the stopped-batch note is missing when the evidence write also failed");
                Program.Assert(TaskDialog.ShowCountForTests == 0,
                    caseLabel + ": a dialog reported success although nothing was committed");
            }
        }

        private static void AssertCommittedWorkIsRetained(
            RefreshBatch batch,
            bool batchCommand,
            string path,
            string writeError,
            string label)
        {
            Phase1ArtifactWriter.WriteFault = ThrowingWriter(writeError);
            TaskDialog.ResetShowCountForTests();
            string message;
            Result result = Complete(batch, batchCommand, out message);
            bool hasAuditOnlyOutcome = batch.Links.Any(item => item.CommittedWork && !item.Succeeded);
            bool expectedHeadline = batchCommand || !hasAuditOnlyOutcome
                ? TaskDialog.LastMainInstructionForTests.StartsWith("Updated ", StringComparison.Ordinal)
                : TaskDialog.LastMainInstructionForTests == LinkStateText.QuotedFileName(Path.GetFileName(batch.Links[0].SourcePath)) + " was not updated.";

            Program.Assert(result == Result.Succeeded,
                label + ": committed work did not keep the succeeded result");
            Program.Assert(TaskDialog.LastMainContentForTests.Contains("Word Importer couldn't write its record file.") &&
                TaskDialog.LastExpandedContentForTests.Contains("Intended path: " + path) &&
                TaskDialog.LastExpandedContentForTests.Contains(writeError),
                label + ": the retained-work text changed: " + TaskDialog.LastMainContentForTests);
            Program.Assert(TaskDialog.ShowCountForTests == 1 && expectedHeadline,
                label + ": the user was not shown the retained-work message");
        }

        // The stopped link is a failure with the not-confirmed sentence, and
        // both result mappings show why later links were skipped.
        private static void AssertStoppedFailureIsShown(
            RefreshBatch batch,
            LinkRefreshResult stopping,
            string label)
        {
            foreach (bool batchCommand in new[] { true, false })
            {
                string message;
                TaskDialog.ResetShowCountForTests();
                Result result = Complete(batch, batchCommand, out message);
                string caseLabel = label + ", batch command " + batchCommand;
                Program.Assert(result == Result.Failed && TaskDialog.ShowCountForTests == 0,
                    caseLabel + ": the stopped refresh was not reported as a failure");
                Program.Assert(message.Contains("Revit didn't confirm whether") &&
                    message.Contains("remaining files were not updated") &&
                    message.Contains(TransactionCommit.CheckTheModelBeforeContinuing) &&
                    !message.Contains("Nothing was changed."),
                    caseLabel + ": the message does not state the unconfirmed outcome and stop: " + message);
            }
        }

        internal static void TestOrdinaryFailurePrecedence()
        {
            string frame = FrameTooSmallException.ExpectedTooSmall;
            LinkRefreshResult result = SyntheticResult("ordinary.docx", RefreshPlanAction.Blocked, "Failed", false, 0);
            result.Assignment = AssignmentLayoutState.NoFrames;
            result.FrameProblemSentence = frame;
            foreach (SourceAccessState sourceAccess in new[]
            {
                SourceAccessState.Missing, SourceAccessState.Changing, SourceAccessState.Unreadable
            })
            {
                result.SourceAccess = sourceAccess;
                string source = LinkStateText.SourceProblem(result.SourceAccess, false, result.SourcePath);
                Program.Assert(LinkStateText.OrdinaryRefreshFailureReason(result) == source,
                    "RS27 source problem did not precede frame and no-frame reasons: " + sourceAccess);
            }
            result.SourceAccess = SourceAccessState.Available;
            result.SourceParseFailure = true;
            Program.Assert(LinkStateText.OrdinaryRefreshFailureReason(result) ==
                LinkStateText.SourceProblem(SourceAccessState.Available, true, result.SourcePath),
                "RS27 parse failure did not precede frame and no-frame reasons");
            result.SourceParseFailure = false;
            Program.Assert(LinkStateText.OrdinaryRefreshFailureReason(result) == frame,
                "RS27 frame problem did not precede no-frames");
            result.FrameProblemSentence = null;
            Program.Assert(LinkStateText.OrdinaryRefreshFailureReason(result) == "It has no text frame yet. Use Place Text Frame.",
                "RS27 no-frames reason was not selected");
            result.Assignment = AssignmentLayoutState.NotBaselined;
            Program.Assert(LinkStateText.OrdinaryRefreshFailureReason(result) == String.Empty &&
                LinkStateText.OrdinaryRefreshFailureReason(null) == LinkStateText.UpdateFailed,
                "RS27 ordinary fallback or null reason differed");

            result.Assignment = AssignmentLayoutState.NoFrames;
            RefreshBatch batch = SyntheticBatch(result);
            result.CommittedWork = true;
            string message;
            Complete(batch, false, out message);
            Program.Assert(TaskDialog.LastMainContentForTests ==
                "It has no text frame yet. Use Place Text Frame. The text on the sheet was not changed. This check was recorded.",
                "RS27 recorded ordinary sentence differs");
            Program.Assert(TaskDialog.LastExpandedContentForTests.Contains("Not updated - It has no text frame yet. Use Place Text Frame."),
                "RS27 details did not use the common no-frames reason");
            result.CommittedWork = false;
            Complete(batch, false, out message);
            Program.Assert(message.Contains("was not updated: It has no text frame yet. Use Place Text Frame. Nothing was changed."),
                "RS27 unrecorded sentence differs");
            result.Assignment = AssignmentLayoutState.NotBaselined;
            Complete(batch, false, out message);
            Program.Assert(message.Contains("was not updated: " + LinkStateText.UpdateFailed + " Nothing was changed.") &&
                LinkStateText.RefreshResult(result).Contains("Not updated - " + LinkStateText.UpdateFailed),
                "RS27 empty ordinary reason did not use T2 at the callers");
        }

        internal static void TestPreparationFrameAuditMatrix()
        {
            foreach (TransactionStatus status in new[] { TransactionStatus.Committed, TransactionStatus.RolledBack, TransactionStatus.Pending })
            {
                RefreshFixture fixture = NewFixture(RenderPlan());
                fixture.Links[0].SourcePath = "frame-audit.docx";
                LinkRenderCore.FailPrepareForTests(fixture.Links[0].LinkGuid,
                    new FrameShapeUnreadableException(4294967297L, "日本語ビュー"));
                Transaction.ScriptCommitStatusesForTests(status);
                RefreshBatch batch = Execute(fixture);
                LinkRefreshResult result = batch.Links[0];
                RefreshCompletion manageLinks = RefreshSelectedCommand.RecordEvidenceAndDescribe(batch, false);
                string message;
                Result completed = Complete(batch, false, out message);
                string japaneseUserSentence = String.Format(System.Globalization.CultureInfo.InvariantCulture,
                    FrameShapeUnreadableException.UserFormatTemplate, 4294967297L, "日本語ビュー");
                string template = FrameShapeUnreadableException.DiagnosticFormatTemplate;
                int firstPeriod = template.IndexOf('.');
                Program.Assert(firstPeriod > 0 && firstPeriod < template.IndexOf("{0}", StringComparison.Ordinal),
                    "RS28 needs a nonempty diagnostic sentence before the frame ID.");
                string diagnosticPrefix = template.Substring(0, firstPeriod + 1);
                if (status == TransactionStatus.Committed)
                {
                    Program.Assert(completed == Result.Succeeded && result.CommittedWork && !result.StopsBatch &&
                        TaskDialog.LastMainContentForTests.Contains(japaneseUserSentence) &&
                        TaskDialog.LastExpandedContentForTests.Contains("Not updated - " + japaneseUserSentence) &&
                        TaskDialog.LastExpandedContentForTests.Contains(LinkStateTextTests.UndisplayableError) &&
                        !TaskDialog.LastMainContentForTests.Contains(diagnosticPrefix) &&
                        !TaskDialog.LastExpandedContentForTests.Contains(diagnosticPrefix),
                        "RS28 committed preparation frame issue did not reach recorded body and details");
                    Program.Assert(manageLinks.AnyCommitted && !manageLinks.NotConfirmed &&
                        manageLinks.Body.Contains(japaneseUserSentence) &&
                        manageLinks.Details.Contains("Not updated - " + japaneseUserSentence) &&
                        manageLinks.Details.Contains(LinkStateTextTests.UndisplayableError) &&
                        !manageLinks.Body.Contains(diagnosticPrefix) &&
                        !manageLinks.Details.Contains(diagnosticPrefix),
                        "RS28 Manage Links did not expose the recorded frame failure in its completion properties");

                    RefreshFixture asciiFixture = NewFixture(RenderPlan());
                    LinkRenderCore.FailPrepareForTests(asciiFixture.Links[0].LinkGuid,
                        new FrameShapeUnreadableException(4294967297L, "Drafting 1"));
                    Transaction.ScriptCommitStatusesForTests(TransactionStatus.Committed);
                    RefreshBatch asciiBatch = Execute(asciiFixture);
                    RefreshCompletion asciiManageLinks = RefreshSelectedCommand.RecordEvidenceAndDescribe(asciiBatch, false);
                    Complete(asciiBatch, false, out message);
                    string diagnostic = String.Format(System.Globalization.CultureInfo.InvariantCulture,
                        template, 4294967297L, "Drafting 1");
                    string asciiUserSentence = String.Format(System.Globalization.CultureInfo.InvariantCulture,
                        FrameShapeUnreadableException.UserFormatTemplate, 4294967297L, "Drafting 1");
                    Program.Assert(TaskDialog.LastMainContentForTests.Contains(asciiUserSentence) &&
                        !TaskDialog.LastMainContentForTests.Contains(diagnosticPrefix) &&
                        asciiManageLinks.Body.Contains(asciiUserSentence) &&
                        !asciiManageLinks.Body.Contains(diagnosticPrefix) &&
                        TaskDialog.LastExpandedContentForTests.Contains(diagnostic) &&
                        !TaskDialog.LastExpandedContentForTests.Contains(LinkStateTextTests.UndisplayableError) &&
                        asciiManageLinks.Details.Contains(diagnostic) &&
                        !asciiManageLinks.Details.Contains(LinkStateTextTests.UndisplayableError),
                        "RS28 ASCII view name did not preserve the diagnostic in dialog and Manage Links details");
                }
                else if (status == TransactionStatus.RolledBack)
                {
                    Program.Assert(completed == Result.Failed && !result.CommittedWork && !result.StopsBatch &&
                        message.Contains("frame-audit.docx") && message.Contains("ID 4294967297") &&
                        !message.Contains("This check was recorded") && TaskDialog.ShowCountForTests == 0,
                        "RS28 rolled-back preparation audit was presented as recorded or opened a dialog");
                    Program.Assert(!manageLinks.AnyCommitted && !manageLinks.NotConfirmed &&
                        manageLinks.FailureMessage.Contains("ID 4294967297") && String.IsNullOrEmpty(manageLinks.Details),
                        "RS28 Manage Links did not expose the unrecorded frame failure only in its failure property");
                }
                else
                {
                    Program.Assert(completed == Result.Failed && result.StopsBatch && result.OutcomeNotConfirmed &&
                        message.Contains(TransactionCommit.CheckTheModelBeforeContinuing) &&
                        !message.Contains("ID 4294967297") && !message.Contains("Nothing was changed.") &&
                        TaskDialog.ShowCountForTests == 0,
                        "RS28 pending preparation audit did not preempt recovery wording");
                    Program.Assert(!manageLinks.AnyCommitted && manageLinks.NotConfirmed &&
                        manageLinks.FailureMessage.Contains(TransactionCommit.CheckTheModelBeforeContinuing) &&
                        !manageLinks.FailureMessage.Contains("ID 4294967297"),
                        "RS28 Manage Links did not prioritize its unconfirmed completion property");
                }
            }
        }

        internal static void TestUnconfirmedPreemptsRecovery()
        {
            LinkRefreshResult stopped = SyntheticResult("uncertain.docx", RefreshPlanAction.Blocked, "Failed", false, 0);
            stopped.SourceAccess = SourceAccessState.Missing;
            stopped.FrameProblemSentence = FrameTooSmallException.ExpectedTooSmall;
            stopped.Assignment = AssignmentLayoutState.NoFrames;
            stopped.StopsBatch = true;
            RefreshBatch batch = SyntheticBatch(stopped);
            string message;
            Complete(batch, false, out message);
            Program.Assert(message.Contains(TransactionCommit.CheckTheModelBeforeContinuing) &&
                !message.Contains(FrameTooSmallException.ExpectedTooSmall) && !message.Contains("Nothing was changed.") &&
                !message.Contains("not updated: " + LinkStateText.SourceProblem(SourceAccessState.Missing, false, stopped.SourcePath)),
                "RS29 stopped outcome did not preempt ordinary recovery text");

            stopped.StopsBatch = false;
            stopped.RenderTransactionStarted = true;
            stopped.RenderRollbackConfirmed = false;
            Complete(batch, false, out message);
            Program.Assert(message.Contains(TransactionCommit.CheckTheModelBeforeContinuing) &&
                !message.Contains(FrameTooSmallException.ExpectedTooSmall) && !message.Contains("Nothing was changed."),
                "RS29 unconfirmed render did not preempt ordinary recovery text");
        }

        internal static void TestUnrecordedBatchFrameRepresentative()
        {
            LinkRefreshResult first = SyntheticResult("first-general.docx", RefreshPlanAction.Blocked, "Failed", false, 0);
            LinkRefreshResult frame = SyntheticResult("second-frame.docx", RefreshPlanAction.Blocked, "Failed", false, 0);
            frame.FrameProblemSentence = FrameTooSmallException.ExpectedTooSmall;
            LinkRefreshResult later = SyntheticResult("third-frame.docx", RefreshPlanAction.Blocked, "Failed", false, 0);
            later.FrameProblemSentence = FrameShapeUnreadableException.UserFormatTemplate;
            RefreshBatch batch = SyntheticBatch(first, frame, later);
            string message;
            Phase1ArtifactWriter.WriteFault = ThrowingWriter("record-file unavailable");
            try
            {
                Complete(batch, true, out message);
                int evidenceNoteIndex = message.IndexOf("Word Importer also couldn't write its record file.", StringComparison.Ordinal);
                Program.Assert(message.Contains("\"second-frame.docx\" was not updated: " + FrameTooSmallException.ExpectedTooSmall) &&
                    !message.Contains("third-frame.docx") && !message.Contains("first-general.docx") &&
                    evidenceNoteIndex >= 0 && evidenceNoteIndex ==
                    message.LastIndexOf("Word Importer also couldn't write its record file.", StringComparison.Ordinal),
                    "RS30 did not select the first frame issue and append the evidence failure once");
            }
            finally
            {
                Phase1ArtifactWriter.WriteFault = null;
            }

            first.FrameProblemSentence = null;
            frame.StopsBatch = true;
            Complete(batch, true, out message);
            Program.Assert(message.Contains("Revit didn't confirm") && !message.Contains(FrameTooSmallException.ExpectedTooSmall),
                "RS30 allowed an ordinary frame representative to override a stop");
            frame.StopsBatch = false;
            frame.FrameProblemSentence = null;
            later.FrameProblemSentence = null;
            Complete(batch, true, out message);
            Program.Assert(message.Contains("\"first-general.docx\" was not updated:") && !message.Contains("second-frame.docx"),
                "RS30 changed the original first representative when no frame issue existed");
        }

        internal static void TestConfirmedRollbackWithoutAudit()
        {
            foreach (FrameProblemException fault in new FrameProblemException[]
            {
                new FrameShapeUnreadableException(4294967297L, "Drafting 1"),
                new FrameTooSmallException("rollback frame failure")
            })
            {
                RefreshFixture fixture = NewFixture(RenderPlan());
                fixture.Links[0].SourcePath = "rollback-frame.docx";
                NativeLayoutRenderer.RenderFaultForTests = fault;
                Transaction.ScriptCommitStatusesForTests(TransactionStatus.RolledBack);
                RefreshBatch batch = Execute(fixture);
                LinkRefreshResult result = batch.Links[0];
                string message;
                Result completed = Complete(batch, false, out message);
                Program.Assert(result.RenderWasUndone && !result.CommittedWork && !result.StopsBatch && completed == Result.Failed &&
                    message == "\"rollback-frame.docx\" was not updated: " + fault.UserSentence + " Nothing was changed." &&
                    !message.Contains("This check was recorded") &&
                    TaskDialog.ShowCountForTests == 0,
                    "RS31 confirmed rollback without audit was not described with its frame reason");
            }

            LinkRefreshResult success = SyntheticResult("successful.docx", RefreshPlanAction.Render, "Updated", true, 0);
            success.CommittedWork = true;
            LinkRefreshResult failed = SyntheticResult("rollback-frame.docx", RefreshPlanAction.Blocked, "Failed", false, 0);
            failed.RenderTransactionStarted = true;
            failed.RenderRollbackConfirmed = true;
            failed.FrameProblemSentence = FrameTooSmallException.ExpectedTooSmall;
            failed.CommittedWork = true;
            RefreshBatch recordedBatch = SyntheticBatch(success, failed);
            string recordedMessage;
            Complete(recordedBatch, true, out recordedMessage);
            Program.Assert(TaskDialog.LastMainContentForTests.Contains("\"rollback-frame.docx\" was not updated:") &&
                TaskDialog.LastMainContentForTests.Contains(FrameTooSmallException.ExpectedTooSmall) &&
                TaskDialog.LastExpandedContentForTests.Contains("\"rollback-frame.docx\": Not updated - " + FrameTooSmallException.ExpectedTooSmall),
                "RS31 did not keep the recorded confirmed-rollback reason in the target row and details");
        }

        private static Result Complete(RefreshBatch batch, bool batchCommand, out string message)
        {
            message = String.Empty;
            return RefreshSelectedCommand.Complete(batch, ref message, batchCommand);
        }

        private static Action<string> ThrowingWriter(string error)
        {
            return delegate(string fileName)
            {
                if (fileName == RefreshEvidence.BatchFileName)
                {
                    throw new IOException(error);
                }
            };
        }

        private static RefreshFixture Shared(params RefreshPlanDecision[] plans)
        {
            return Conflict(true, plans);
        }

        private static void AssertShared(RefreshBatch batch, string heading, string body, string outcome,
            int rendered, int skipped, int blocked, int failed, bool all = false, bool writeFails = false)
        {
            Program.Assert(batch.IsWorkshared && LinkRenderStateRepository.RefreshChecksForTests.Count == 0,
                "Shared update reached the audit repository.");
            bool committed = rendered > 0;
            bool stopped = batch.Links.Any(item => item.StopsBatch);
            var completion = RefreshSelectedCommand.RecordEvidenceAndDescribe(batch, all);
            Program.Assert(completion.AnyCommitted == committed && completion.NotConfirmed == stopped &&
                completion.ShowResult == (heading != null) && batch.Links.All(item => completion.Details.Contains(Path.GetFileName(item.SourcePath))),
                "Manage Links completion disagrees with the batch.");
            string message = "old";
            Result status = RefreshSelectedCommand.Complete(batch, ref message, all);
            if (heading == null)
            {
                Program.Assert(status == Result.Failed && message == body && TaskDialog.ShowCountForTests == 0,
                    "Expected only the failure message: " + status + " / " + message);
            }
            else
            {
                Program.Assert(status == Result.Succeeded && message == "" && TaskDialog.ShowCountForTests == 1 &&
                    TaskDialog.LastMainInstructionForTests == heading && TaskDialog.LastMainContentForTests == body &&
                    TaskDialog.LastExpandedContentForTests == completion.Details &&
                    !TaskDialog.LastExpandedContentForTests.Contains("This check was recorded"),
                    "Unexpected result: " + status + " / " + message + " / " + TaskDialog.LastMainInstructionForTests +
                    " / " + TaskDialog.LastMainContentForTests);
            }
            Program.Assert(Document.PoisonAccessCountForTests == 0,
                "Read after stop: " + String.Join(", ", Document.PoisonAccessLogForTests));
            string json = RefreshEvidence.BuildJson(batch);
            if (!writeFails)
                Program.Assert(File.ReadAllText(Phase1ArtifactWriter.GetPath(RefreshEvidence.BatchFileName)) == json,
                    "Written refresh evidence differs.");
            Program.Assert(json.Contains("\"result\": \"" + outcome + "\"") &&
                json.Contains("\"renderedCount\": " + rendered + ",") && json.Contains("\"skippedCount\": " + skipped + ",") &&
                json.Contains("\"blockedCount\": " + blocked + ",") && json.Contains("\"failedCount\": " + failed + ",") &&
                batch.Links.Count == rendered + skipped + blocked + failed, "Wrong summary: " + json);
            string[] rows = json.Split(new[] { "\"linkGuid\": " }, StringSplitOptions.None);
            Program.Assert(rows.Length == batch.Links.Count + 1, "Wrong evidence row count.");
            for (int i = 0; i < batch.Links.Count; ++i)
            {
                var item = batch.Links[i];
                string row = rows[i + 1];
                Program.Assert(row.Contains(item.LinkGuid.ToString("D")) &&
                    row.Contains("\"committedWork\": " + (item.CommittedWork ? "true" : "false")) &&
                    row.Contains("\"outcomeNotConfirmed\": " + (item.OutcomeNotConfirmed ? "true" : "false")) &&
                    row.Contains("\"succeeded\": " + (item.Succeeded ? "true" : "false")), "Wrong evidence flags: " + row);
            }
        }

        internal static void TestSharedRender()
        {
            var batch = Execute(Conflict());
            var link = batch.Links.Single();
            Program.Assert(link.CommittedWork && link.Succeeded && !link.StopsBatch && Transaction.StartCountForTests == 1,
                "Render must commit exactly once.");
            AssertShared(batch, "Updated \"Spec.docx\".", "", "SUCCEEDED", 1, 0, 0, 0);
        }

        internal static void TestSharedSkip()
        {
            var fixture = Shared(SkipPlan());
            var batch = Execute(fixture);
            var link = batch.Links.Single();
            Program.Assert(!link.CommittedWork && link.Succeeded && !link.StopsBatch && Transaction.StartCountForTests == 0,
                "Skip opened a transaction or failed.");
            AssertShared(batch, "No changes to \"rs-source-0.docx\". It is up to date.", "", "SUCCEEDED", 0, 1, 0, 0);
            fixture = Shared(SkipPlan(), SkipPlan());
            AssertShared(Execute(fixture), "No changes. All 2 Word files on RS-101 are up to date.", "",
                "SUCCEEDED", 0, 2, 0, 0, true);
            fixture = Shared(SkipPlan(), SkipPlan());
            SetOverflowCountsForTests(fixture, 0, 2);
            AssertShared(Execute(fixture), "No changes on RS-101, but some text still does not fit.",
                "\"rs-source-1.docx\": " + LinkStateText.Overflow(2), "SUCCEEDED", 0, 2, 0, 0, true);
        }

        internal static void TestSharedRefusals()
        {
            var fixture = Shared(RenderPlan(), RenderPlan());
            Refuse(Editing.OwnedByOther);
            Refuse(Editing.OwnedByOther);
            var batch = Execute(fixture);
            Program.Assert(batch.Links.All(x => !x.Succeeded && !x.CommittedWork && x.RenderWasUndone && !x.StopsBatch)
                && Transaction.StartCountForTests == 2, "Refusals are ordinary failures.");
            string second = "\"rs-source-1.docx\" was not updated: " + Refusals.Named;
            AssertShared(batch, "2 of 2 Word files on RS-101 were not updated.",
                "\"rs-source-0.docx\" was not updated: " + Refusals.Named + "\n" + second, "FAILED", 0, 0, 0, 2, true);
            fixture = Shared(RenderPlan(), RenderPlan(), RenderPlan());
            Transaction.FailuresForTests.Enqueue(null);
            Refuse(Editing.OwnedByOther);
            batch = Execute(fixture);
            Program.Assert(batch.Links.Select(x => x.CommittedWork).SequenceEqual(new[] { true, false, true }) &&
                batch.Links.Select(x => x.Succeeded).SequenceEqual(new[] { true, false, true }) &&
                Transaction.StartCountForTests == 3, "Mixed batch lost a render or committed a refusal.");
            AssertShared(batch, "Updated 2 of 3 Word files on RS-101.", second, "MIXED", 2, 0, 0, 1, true);
        }

        private static string StopNote(int index)
        {
            return "Revit didn't confirm whether \"rs-source-" + index + ".docx\" was updated, so the remaining files were not updated. " +
                TransactionCommit.CheckTheModelBeforeContinuing;
        }

        internal static void TestSharedStop(bool priorRender, bool priorSkip)
        {
            var fixture = priorRender || priorSkip
                ? Shared(priorRender ? RenderPlan() : SkipPlan(), RenderPlan(), RenderPlan())
                : Shared(RenderPlan(), RenderPlan());
            if (priorRender)
            {
                SetOverflowCountsForTests(fixture, 2, 0, 0);
                Transaction.ScriptCommitStatusesForTests(TransactionStatus.Committed);
            }
            Transaction.ScriptCommitStatusesForTests(TransactionStatus.Pending);
            var batch = Execute(fixture);
            int index = priorRender || priorSkip ? 1 : 0;
            var last = batch.Links.Last();
            Program.Assert(batch.Links.Count == index + 1 && last.StopsBatch && !last.Succeeded && !last.CommittedWork &&
                last.OutcomeNotConfirmed && Document.PoisonAccessCountForTests == 0 && LinkRenderCore.PreparedLinksForTests.Count == index + 1 &&
                Transaction.StartCountForTests == (priorRender ? 2 : 1) && ManagedFrameRepository.GetImportLinksCountForTests == 1 + index &&
                String.IsNullOrEmpty(last.AfterFullSha256), "A pending link continued, was counted, or reread the model.");
            AssertShared(batch, priorRender ? "Updated 1 of 2 Word files on RS-101." : null,
                StopNote(index) + (priorRender ? "\n\"rs-source-0.docx\": " + LinkStateText.Overflow(2) : ""),
                index == 0 ? "FAILED" : "MIXED", priorRender ? 1 : 0, priorSkip ? 1 : 0, 0, 1, index > 0);
        }

        internal static void TestSharedReadFailure()
        {
            var fixture = Shared(RenderPlan());
            fixture.Links[0].SourcePath = LinkStateTextTests.SpecPath;
            LinkRenderCore.FailPrepareForTests(fixture.Links[0].LinkGuid, new IOException("read failure"));
            var batch = Execute(fixture);
            Program.Assert(Transaction.StartCountForTests == 0 && !batch.Links[0].OutcomeNotConfirmed, "Read failure opened a transaction.");
            AssertShared(batch, "\"Spec.docx\" was not updated.", LinkStateTextTests.Unreadable, "FAILED", 0, 0, 0, 1);
            fixture = Shared(LinkRefreshPlanner.Plan(SourceAccessState.Available, SourceShaFreshnessState.Changed,
                RenderCompatibilityState.Compatible, AssignmentLayoutState.NoFrames));
            AssertShared(Execute(fixture), "\"rs-source-0.docx\" was not updated.", "It has no text frame yet. Use Place Text Frame.",
                "FAILED", 0, 0, 1, 0);
        }

        internal static void TestSharedRecheck()
        {
            var fixture = Conflict();
            LinkRenderCore.RequireUnchangedFaultForTests = link => new DocxSourceChangedException("changed");
            var batch = Execute(fixture);
            Program.Assert(batch.Links.Single().RenderWasUndone && !batch.Links[0].CommittedWork &&
                Transaction.StartCountForTests == 1, "Final recheck did not roll back.");
            AssertShared(batch, "\"Spec.docx\" was not updated.", LinkStateTextTests.Changed, "FAILED", 0, 0, 0, 1);
            fixture = Shared(RenderPlan(), RenderPlan());
            LinkRenderCore.RequireUnchangedFaultForTests = link => new DocxSourceChangedException("changed");
            Transaction.ScriptRollBackStatusesForTests(TransactionStatus.Pending);
            batch = Execute(fixture);
            Program.Assert(batch.Links.Single().StopsBatch && ManagedFrameRepository.GetImportLinksCountForTests == 1 &&
                Transaction.StartCountForTests == 1, "Unconfirmed rollback did not stop.");
            AssertShared(batch, null, StopNote(0), "FAILED", 0, 0, 0, 1);
            fixture = Shared(RenderPlan(), RenderPlan());
            LinkRenderCore.RequireUnchangedFaultForTests = link =>
                link.LinkGuid == fixture.Links[1].LinkGuid ? new DocxSourceChangedException("changed") : null;
            AssertShared(Execute(fixture), "Updated 1 of 2 Word files on RS-101.",
                "\"rs-source-1.docx\" was not updated: " + LinkStateTextTests.Changed.Replace("Spec.docx", "rs-source-1.docx"),
                "MIXED", 1, 0, 0, 1, true);
        }

        // A saved update stays reported as saved whatever fails afterwards.
        internal static void TestFailureAfterCommit()
        {
            foreach (bool shared in new[] { true, false })
            {
                foreach (bool reload in new[] { true, false })
                {
                    var fixture = Conflict(shared, RenderPlan(), RenderPlan());
                    if (reload) LinkRenderCore.RequireUnchangedFaultForTests = link =>
                    {
                        ManagedFrameRepository.GetImportLinksFaultForTests = new System.InvalidOperationException("reload failed");
                        return null;
                    };
                    else Transaction.ScriptDisposeFaultsForTests(new System.InvalidOperationException("cleanup failed"));
                    var batch = Execute(fixture);
                    var first = batch.Links[0];
                    Program.Assert(batch.Links.Count == 2 && batch.Links.All(item => item.Succeeded && item.CommittedWork && !item.StopsBatch) &&
                        LinkRenderStateRepository.RefreshChecksForTests.Count == 0 && first.AfterFullSha256 == "" &&
                        !first.RefreshInvariantUnchanged, "A later failure hid a saved update.");
                    string message = "old";
                    Result result = RefreshSelectedCommand.Complete(batch, ref message, true);
                    Program.Assert(result == Result.Succeeded && message == "" &&
                        TaskDialog.LastMainInstructionForTests == "Updated 2 Word files on RS-101.",
                        "Unexpected screen: " + TaskDialog.LastMainInstructionForTests);
                }
            }
        }

        internal static void TestSharedWriterFailure()
        {
            var fixture = Shared(RenderPlan());
            Transaction.ScriptCommitStatusesForTests(TransactionStatus.Pending);
            var unconfirmed = Execute(fixture);
            fixture = Conflict();
            Refuse(Editing.OwnedByOther);
            var batch = Execute(fixture);
            const string writeError = "record unavailable";
            Phase1ArtifactWriter.WriteFault = ThrowingWriter(writeError);
            try
            {
                Program.Assert(RefreshSelectedCommand.RecordEvidenceAndDescribe(unconfirmed, false).Details.Contains(writeError),
                    "An unconfirmed update lost the write error.");
                AssertShared(batch, "\"Spec.docx\" was not updated.", Refusals.Named +
                    "\nWord Importer couldn't write its record file.", "FAILED", 0, 0, 0, 1, false, true);
                string details = TaskDialog.LastExpandedContentForTests;
                Program.Assert(details.Contains(writeError) && details.Contains(Phase1ArtifactWriter.GetPath(RefreshEvidence.BatchFileName))
                    && details.Contains(Editing.OwnedByOther.Guid + " [72000]"), "Missing write error or refusal: " + details);
            }
            finally { Phase1ArtifactWriter.WriteFault = null; }
        }

        internal static void TestSharedStartAndCleanup()
        {
            var fixture = Conflict();
            Transaction.ScriptStartFaultsForTests(new System.InvalidOperationException("start failed"));
            var batch = Execute(fixture);
            Program.Assert(!batch.Links.Single().RenderTransactionStarted && !batch.Links[0].OutcomeNotConfirmed &&
                !batch.Links[0].RenderWasUndone, "Start failure was reported as a rollback.");
            AssertShared(batch, "\"Spec.docx\" was not updated.", LinkStateText.UpdateFailed, "FAILED", 0, 0, 0, 1);
            fixture = Shared(RenderPlan(), RenderPlan());
            Transaction.ScriptDisposeFaultsForTests(new RegenerationFailedException("fatal cleanup"));
            batch = Execute(fixture);
            var link = batch.Links.Single();
            Program.Assert(link.StopsBatch && link.Succeeded && link.CommittedWork && link.ResultCode == "Rendered" &&
                ManagedFrameRepository.GetImportLinksCountForTests == 1, "Fatal cleanup erased a commit or continued.");
            AssertShared(batch, "Updated 1 Word file on RS-101.", StopNote(0), "SUCCEEDED", 1, 0, 0, 0, true);
        }

        private static RefreshBatch Execute(RefreshFixture fixture)
        {
            return LinkRefreshService.Execute(fixture.Document, fixture.Sheet, fixture.Links, "RefreshAllChanged", Mutation.UpdateSheet);
        }

        private static RefreshCompletion ExecuteWithOverflowCounts(
            RefreshFixture fixture,
            bool batchCommand,
            out RefreshBatch batch,
            params int[] counts)
        {
            SetOverflowCountsForTests(fixture, counts);

            batch = Execute(fixture);
            return RefreshSelectedCommand.RecordEvidenceAndDescribe(batch, batchCommand);
        }

        private static void SetOverflowCountsForTests(RefreshFixture fixture, params int[] counts)
        {
            IDictionary<Guid, int> overflowCounts = new Dictionary<Guid, int>();
            for (int index = 0; index < fixture.Links.Count; index++)
            {
                Guid linkGuid = fixture.Links[index].LinkGuid;
                int count = counts[index];
                overflowCounts[linkGuid] = count;
                LinkRenderCore.SetOverflowParagraphCountForTests(linkGuid, count);
            }
            NativeLayoutRenderer.OverflowForTests = delegate(Guid linkGuid)
            {
                int count;
                return overflowCounts.TryGetValue(linkGuid, out count) ? count : 0;
            };
        }

        // Plans come from the production planner, so no result code is copied here.
        private static RefreshPlanDecision RenderPlan()
        {
            return LinkRefreshPlanner.Plan(
                SourceAccessState.Available,
                SourceShaFreshnessState.Changed,
                RenderCompatibilityState.Compatible,
                AssignmentLayoutState.Current);
        }

        private static RefreshPlanDecision SkipPlan()
        {
            return LinkRefreshPlanner.Plan(
                SourceAccessState.Available,
                SourceShaFreshnessState.Unchanged,
                RenderCompatibilityState.Compatible,
                AssignmentLayoutState.Current);
        }

        private static RefreshPlanDecision MissingPlan()
        {
            return LinkRefreshPlanner.Plan(
                SourceAccessState.Missing,
                SourceShaFreshnessState.NotBaselined,
                RenderCompatibilityState.Compatible,
                AssignmentLayoutState.Current);
        }

        // One link per plan.  The source paths sort in creation order, which is
        // the order the service processes them in.
        private static RefreshFixture NewFixture(params RefreshPlanDecision[] plans)
        {
            Document.ResetPoisonStateForTests();
            ManagedFrameRepository.ResetForTests();
            Transaction.ResetForTests();
            LinkRenderStateRepository.ResetForTests();
            LinkStateSnapshotService.ResetForTests();
            LinkRenderCore.ResetForTests();
            NativeLayoutRenderer.ResetForTests();
            TaskDialog.ResetShowCountForTests();
            Phase1ArtifactWriter.WriteFault = null;

            RefreshFixture fixture = new RefreshFixture();
            fixture.Document = new Document("rs-user", "RS " + Guid.NewGuid().ToString("N"));
            fixture.Sheet = new ViewSheet(fixture.Document, 72000, "RS-101");
            fixture.Links = new List<ImportLinkRecord>();
            for (int index = 0; index < plans.Length; index++)
            {
                ImportLinkRecord link = new ImportLinkRecord
                {
                    LinkGuid = Guid.NewGuid(),
                    SourcePath = "rs-source-" + index.ToString() + ".docx",
                    SheetId = fixture.Sheet.Id
                };
                ManagedFrameRepository.AddImportLinkForTests(fixture.Document, link);
                LinkRenderCore.PlanForTests(link.LinkGuid, plans[index]);
                fixture.Links.Add(link);
            }

            return fixture;
        }
    }
}
