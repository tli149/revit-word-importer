#if RWP_CR001_SPIKE
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using RevitWordImporter.Core;

namespace RevitWordImporter.Revit
{
    /// <summary>
    /// Phase CR1-S spike harness for CR-V11-001 and B-02. Throwaway: the whole
    /// file is excluded from every build that does not define RWP_CR001_SPIKE,
    /// so the shipped product assembly never contains it. It measures the
    /// TransactionGroup/Assimilate undo shape and the viewport outline drift;
    /// it is not the product implementation and merges no product code.
    /// </summary>
    internal enum Cr001SpikeMode
    {
        Normal,
        BlockedSource,
        RenderFailureAfterTx2,
        PostPlacementException,
        WrongFailedResult
    }

    internal sealed class Cr001SpikeMeasurement
    {
        public string Mode { get; set; }
        public string ExecutedUtc { get; set; }
        public bool Tx1Committed { get; set; }
        public string Tx1Status { get; set; }
        public bool Tx2Opened { get; set; }
        public string Tx2Status { get; set; }
        public string GroupClosure { get; set; }
        public string CommandResult { get; set; }
        public string PlanAction { get; set; }
        public string PlanResultCode { get; set; }
        public string SourceAccess { get; set; }
        public XYZ PickedPoint { get; set; }
        public XYZ OutlineTopLeftBeforeCorrection { get; set; }
        public XYZ OutlineTopLeftAfterCorrection { get; set; }
        public XYZ OutlineTopLeftAfterRender { get; set; }
        public int FramesForLinkAfter { get; set; }
        public int GeneratedNotesAfter { get; set; }
        public string RenderReport { get; set; }
        public string FailureDetail { get; set; }
        public Guid LinkGuid { get; set; }
        public string DraftingViewName { get; set; }
    }

    /// <summary>
    /// Session-scoped spike state. A static holder is acceptable here because
    /// the spike assembly is never loaded by the product manifest.
    /// </summary>
    internal static class Cr001SpikeSession
    {
        private static readonly IList<string> TraceLines = new List<string>();

        public static Cr001SpikeMeasurement LastRun { get; set; }

        public static void Trace(string line)
        {
            TraceLines.Add(DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + " " + line);
        }

        public static IList<string> GetTrace()
        {
            return new List<string>(TraceLines);
        }

        public static void ClearTrace()
        {
            TraceLines.Clear();
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class Cr001SpikePlaceCommand : IExternalCommand
    {
        private const double InitialWidthFeet = 1.0;
        private const double InitialHeightFeet = 0.5;

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            Cr001SpikeMode mode;
            if (!TrySelectMode(out mode))
            {
                return Result.Cancelled;
            }

            return Run(commandData, ref message, mode);
        }

        internal static Result Run(ExternalCommandData commandData, ref string message, Cr001SpikeMode mode)
        {
            UIDocument uiDocument = commandData == null ? null : commandData.Application.ActiveUIDocument;
            Document document = uiDocument == null ? null : uiDocument.Document;
            if (document == null)
            {
                message = "Open the disposable spike model before running the CR-001 spike.";
                return Result.Failed;
            }
            if (!Cr001SpikeGuard.TryAllowDisposableSpike(document, ref message))
            {
                return Result.Cancelled;
            }
            if (!WorksharingSafetyGate.TryAllowMutation(document, "CR-001 Spike Place", ref message))
            {
                return Result.Cancelled;
            }

            ViewSheet sheet = document.ActiveView as ViewSheet;
            if (sheet == null)
            {
                message = "Open the spike drawing sheet before running the CR-001 spike.";
                return Result.Failed;
            }

            ImportLinkRecord targetLink;
            string selectionFailure;
            LinkSelectionOutcome selectionOutcome = LinkSelectionService.SelectForSheet(document, sheet.Id, out targetLink, out selectionFailure);
            if (selectionOutcome != LinkSelectionOutcome.Selected)
            {
                message = selectionFailure;
                return selectionOutcome == LinkSelectionOutcome.Cancelled
                    ? Result.Cancelled
                    : Result.Failed;
            }

            string familyError;
            FamilySymbol symbol = FrameFamilyFactory.EnsureLoaded(document, out familyError);
            if (symbol == null)
            {
                message = familyError;
                return Result.Failed;
            }

            XYZ pickedPoint;
            try
            {
                pickedPoint = uiDocument.Selection.PickPoint(
                    "CR-001 spike: pick the intended TOP-LEFT corner of the new viewport.");
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                return Result.Cancelled;
            }

            Cr001SpikeMeasurement measurement = new Cr001SpikeMeasurement
            {
                Mode = mode.ToString(),
                ExecutedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                PickedPoint = pickedPoint,
                LinkGuid = targetLink.LinkGuid,
                Tx1Status = "NotStarted",
                Tx2Status = "NotOpened",
                GroupClosure = "NotClosed",
                PlanAction = "NotPlanned",
                PlanResultCode = String.Empty,
                SourceAccess = String.Empty,
                RenderReport = String.Empty,
                FailureDetail = String.Empty
            };

            Cr001SpikeSession.ClearTrace();
            Cr001SpikeSession.Trace("Spike run started in mode " + measurement.Mode + ".");

            Result commandResult = RunSpike(document, sheet, targetLink, symbol, pickedPoint, mode, measurement, ref message);

            measurement.FramesForLinkAfter = ManagedFrameRepository
                .GetManagedFramesForLink(document, targetLink.SheetId, targetLink.LinkGuid).Count;
            measurement.GeneratedNotesAfter = GeneratedTextNoteMetadata
                .GetForLink(document, targetLink.LinkGuid).Count;
            measurement.CommandResult = commandResult.ToString();
            Cr001SpikeSession.LastRun = measurement;

            string evidencePath = Cr001SpikeEvidence.Write(measurement);
            TaskDialog.Show(
                "RWP CR-001 Spike",
                BuildSummary(measurement) + "\n\nEvidence: " + evidencePath +
                "\n\nNow exercise undo/redo and run 'CR-001 Spike Probe' after each step.");
            return commandResult;
        }

        private static Result RunSpike(
            Document document,
            ViewSheet sheet,
            ImportLinkRecord targetLink,
            FamilySymbol symbol,
            XYZ pickedPoint,
            Cr001SpikeMode mode,
            Cr001SpikeMeasurement measurement,
            ref string message)
        {
            TransactionGroup group = new TransactionGroup(document, "RWP CR-001 Place with chained render");
            try
            {
                group.Start();

                string tx1Failure;
                bool tx1Committed = TryRunPlacement(
                    document, sheet, targetLink, symbol, pickedPoint, measurement, out tx1Failure);
                if (!tx1Committed)
                {
                    // tx1 never committed: nothing to preserve, the whole group is discarded.
                    measurement.GroupClosure = "RollBack";
                    group.RollBack();
                    message = tx1Failure;
                    Cr001SpikeSession.Trace("tx1 did not commit. Group rolled back. " + tx1Failure);
                    return Result.Failed;
                }

                // ---- Placement-preservation invariant applies from here on. ----
                try
                {
                    RunPostPlacement(document, targetLink, mode, measurement);
                }
                catch (Exception postPlacementException)
                {
                    measurement.FailureDetail = postPlacementException.Message;
                    Cr001SpikeSession.Trace("Post-placement failure handled: " + postPlacementException.Message);
                }

                measurement.GroupClosure = "Assimilate";
                group.Assimilate();
                Cr001SpikeSession.Trace("Group assimilated.");

                if (mode == Cr001SpikeMode.WrongFailedResult)
                {
                    // SP-1(g) control measurement ONLY. This deliberately violates the
                    // contracted result semantics to observe what Revit does to the
                    // committed placement. Never a product code path.
                    message = "SP-1(g) control: deliberately returning Result.Failed after a committed placement.";
                    Cr001SpikeSession.Trace("Returning Result.Failed as the SP-1(g) control measurement.");
                    return Result.Failed;
                }

                return Result.Succeeded;
            }
            catch (Exception unexpected)
            {
                measurement.FailureDetail = unexpected.Message;
                Cr001SpikeSession.Trace("Unexpected spike failure: " + unexpected.Message);
                if (group.GetStatus() == TransactionStatus.Started)
                {
                    if (measurement.Tx1Committed)
                    {
                        measurement.GroupClosure = "Assimilate";
                        group.Assimilate();
                    }
                    else
                    {
                        measurement.GroupClosure = "RollBack";
                        group.RollBack();
                    }
                }

                message = "CR-001 spike failed: " + unexpected.Message;
                return measurement.Tx1Committed ? Result.Succeeded : Result.Failed;
            }
            finally
            {
                group.Dispose();
            }
        }

        private static bool TryRunPlacement(
            Document document,
            ViewSheet sheet,
            ImportLinkRecord targetLink,
            FamilySymbol symbol,
            XYZ pickedPoint,
            Cr001SpikeMeasurement measurement,
            out string failure)
        {
            failure = String.Empty;
            using (Transaction transaction = new Transaction(document, "Create RWP managed Drafting View frame"))
            {
                transaction.Start();

                ViewFamilyType draftingViewType = FindDraftingViewType(document);
                if (draftingViewType == null)
                {
                    failure = "This project has no Drafting View type.";
                    transaction.RollBack();
                    measurement.Tx1Status = "RolledBack";
                    return false;
                }

                ViewDrafting draftingView = ViewDrafting.Create(document, draftingViewType.Id);
                draftingView.Name = "RWP CR001 Spike " + DateTime.Now.ToString("yyyyMMdd-HHmmssfff");
                draftingView.Scale = 1;
                if (draftingView.Scale != 1)
                {
                    failure = "Revit did not retain the required 1:1 Drafting View scale.";
                    transaction.RollBack();
                    measurement.Tx1Status = "RolledBack";
                    return false;
                }

                if (!symbol.IsActive)
                {
                    symbol.Activate();
                    document.Regenerate();
                }

                FamilyInstance frame = document.Create.NewFamilyInstance(XYZ.Zero, symbol, draftingView);
                Parameter widthParameter = frame.LookupParameter(FrameContract.WidthParameter);
                Parameter heightParameter = frame.LookupParameter(FrameContract.HeightParameter);
                if (widthParameter == null || heightParameter == null)
                {
                    failure = "The loaded Detail Item is missing the required RWP_Width or RWP_Height parameter.";
                    transaction.RollBack();
                    measurement.Tx1Status = "RolledBack";
                    return false;
                }

                widthParameter.Set(InitialWidthFeet);
                heightParameter.Set(InitialHeightFeet);
                FrameMetadata.Attach(frame, ElementId.InvalidElementId);
                document.Regenerate();

                if (!Viewport.CanAddViewToSheet(document, sheet.Id, draftingView.Id))
                {
                    failure = "Revit cannot add the new 1:1 Drafting View to the active sheet as a viewport.";
                    transaction.RollBack();
                    measurement.Tx1Status = "RolledBack";
                    return false;
                }

                // B-02 (D-07): create at the picked point, then re-center so the
                // outline top-left, excluding the label, lands on the picked point.
                Viewport viewport = Viewport.Create(document, sheet.Id, draftingView.Id, pickedPoint);
                document.Regenerate();
                measurement.OutlineTopLeftBeforeCorrection = ReadOutlineTopLeft(viewport);

                XYZ boxCenter = viewport.GetBoxCenter();
                XYZ outlineTopLeft = measurement.OutlineTopLeftBeforeCorrection;
                XYZ correctedCenter = new XYZ(
                    pickedPoint.X + (boxCenter.X - outlineTopLeft.X),
                    pickedPoint.Y + (boxCenter.Y - outlineTopLeft.Y),
                    boxCenter.Z);
                viewport.SetBoxCenter(correctedCenter);
                document.Regenerate();
                measurement.OutlineTopLeftAfterCorrection = ReadOutlineTopLeft(viewport);

                ManagedFrameRecord record = new ManagedFrameRecord
                {
                    FrameId = frame.Id,
                    TextNoteId = ElementId.InvalidElementId,
                    DraftingViewId = draftingView.Id,
                    ViewportId = viewport.Id,
                    FlowOrder = 0,
                    RequiredViewScale = 1
                };
                FrameAssignmentService.Assign(document, targetLink, record, false);
                measurement.DraftingViewName = draftingView.Name;

                TransactionStatus status = transaction.Commit();
                measurement.Tx1Status = status.ToString();
                measurement.Tx1Committed = status == TransactionStatus.Committed;
                Cr001SpikeSession.Trace("tx1 closed with status " + status + ".");
                if (!measurement.Tx1Committed)
                {
                    failure = "The placement transaction did not commit. Status: " + status + ".";
                    return false;
                }

                return true;
            }
        }

        private static void RunPostPlacement(
            Document document,
            ImportLinkRecord targetLink,
            Cr001SpikeMode mode,
            Cr001SpikeMeasurement measurement)
        {
            if (mode == Cr001SpikeMode.PostPlacementException)
            {
                // SP-1(e3): unexpected exception on the post-placement path,
                // standing in for a Prepare exception.
                throw new InvalidOperationException("Injected CR-001 spike post-placement exception.");
            }

            if (mode == Cr001SpikeMode.BlockedSource)
            {
                LinkRenderCore.SourceReadFault = delegate(string path)
                {
                    throw new FileNotFoundException("Injected CR-001 spike missing source.", path);
                };
            }

            try
            {
                LinkRenderCore core = new LinkRenderCore();
                LinkRenderPreparation preparation = core.Prepare(document, targetLink);
                measurement.SourceAccess = preparation.SourceAccess.ToString();
                measurement.PlanAction = preparation.Decision.Action.ToString();
                measurement.PlanResultCode = preparation.Decision.ResultCode;
                Cr001SpikeSession.Trace(
                    "Plan: " + measurement.PlanAction + " (" + measurement.PlanResultCode + "), source " + measurement.SourceAccess + ".");

                if (preparation.Decision.Action != RefreshPlanAction.Render)
                {
                    // SP-1(e1): tx2 is never opened; the frame stays placed and empty.
                    measurement.Tx2Status = "NotOpened";
                    return;
                }

                using (Transaction tx2 = new Transaction(document, "Render RWP linked DOCX"))
                {
                    tx2.Start();
                    measurement.Tx2Opened = true;
                    try
                    {
                        // Kept equivalent to the behaviour that produced the accepted
                        // CR1-S evidence, when render and baseline were one call.
                        NativeLayoutResult layout = core.RenderAndRecordInOpenTransaction(document, preparation, null);
                        if (mode == Cr001SpikeMode.RenderFailureAfterTx2)
                        {
                            // SP-1(e2): tx2 did real work, then fails.
                            throw new InvalidOperationException("Injected CR-001 spike render failure inside tx2.");
                        }

                        measurement.RenderReport = layout.BuildReport();
                        TransactionStatus status = tx2.Commit();
                        measurement.Tx2Status = status.ToString();
                        Cr001SpikeSession.Trace("tx2 closed with status " + status + ".");
                    }
                    catch (Exception)
                    {
                        if (tx2.GetStatus() == TransactionStatus.Started)
                        {
                            tx2.RollBack();
                        }

                        measurement.Tx2Status = "RolledBack";
                        Cr001SpikeSession.Trace("tx2 rolled back after an injected failure.");
                        throw;
                    }
                }
            }
            finally
            {
                LinkRenderCore.SourceReadFault = null;
                if (measurement.Tx2Opened && measurement.Tx2Status == "Committed")
                {
                    Viewport viewport = FindSpikeViewport(document, targetLink);
                    if (viewport != null)
                    {
                        measurement.OutlineTopLeftAfterRender = ReadOutlineTopLeft(viewport);
                    }
                }
            }
        }

        private static Viewport FindSpikeViewport(Document document, ImportLinkRecord targetLink)
        {
            IList<ManagedFrameRecord> frames = ManagedFrameRepository
                .GetManagedFramesForLink(document, targetLink.SheetId, targetLink.LinkGuid);
            ManagedFrameRecord last = frames.OrderBy(item => item.FlowOrder).LastOrDefault();
            if (last == null || last.ViewportId == ElementId.InvalidElementId)
            {
                return null;
            }

            return document.GetElement(last.ViewportId) as Viewport;
        }

        private static XYZ ReadOutlineTopLeft(Viewport viewport)
        {
            Outline outline = viewport.GetBoxOutline();
            return new XYZ(outline.MinimumPoint.X, outline.MaximumPoint.Y, 0.0);
        }

        private static bool TrySelectMode(out Cr001SpikeMode mode)
        {
            mode = Cr001SpikeMode.Normal;
            TaskDialog dialog = new TaskDialog("RWP CR-001 Spike");
            dialog.MainInstruction = "Select the CR-001 spike case to run.";
            dialog.MainContent =
                "Use only a disposable, non-workshared model. Each case places one frame and " +
                "chains a link-scoped render inside a TransactionGroup.";
            dialog.AllowCancellation = true;
            dialog.CommonButtons = TaskDialogCommonButtons.Cancel;
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "SP-1(a)-(d) Normal", "Place, chain the render, assimilate.");
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "SP-1(e1) Blocked source", "Source forced Missing; tx2 never opens.");
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink3, "SP-1(e2) tx2 failure", "tx2 renders, then fails and rolls back.");
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink4, "SP-1(e3) Post-placement exception", "Failure before tx2 opens.");
            TaskDialogResult choice = dialog.Show();
            switch (choice)
            {
                case TaskDialogResult.CommandLink1: mode = Cr001SpikeMode.Normal; return true;
                case TaskDialogResult.CommandLink2: mode = Cr001SpikeMode.BlockedSource; return true;
                case TaskDialogResult.CommandLink3: mode = Cr001SpikeMode.RenderFailureAfterTx2; return true;
                case TaskDialogResult.CommandLink4: mode = Cr001SpikeMode.PostPlacementException; return true;
                default: return false;
            }
        }

        private static string BuildSummary(Cr001SpikeMeasurement measurement)
        {
            StringBuilder builder = new StringBuilder();
            builder.AppendLine("Mode: " + measurement.Mode);
            builder.AppendLine("tx1: " + measurement.Tx1Status + "; tx2: " + measurement.Tx2Status + "; group: " + measurement.GroupClosure);
            builder.AppendLine("Plan: " + measurement.PlanAction + " " + measurement.PlanResultCode);
            builder.AppendLine("Frames for link: " + measurement.FramesForLinkAfter + "; generated notes: " + measurement.GeneratedNotesAfter);
            builder.AppendLine("Outline top-left after correction: " + Cr001SpikeEvidence.Format(measurement.OutlineTopLeftAfterCorrection));
            builder.AppendLine("Outline top-left after render: " + Cr001SpikeEvidence.Format(measurement.OutlineTopLeftAfterRender));
            builder.AppendLine("Picked point: " + Cr001SpikeEvidence.Format(measurement.PickedPoint));
            if (!String.IsNullOrEmpty(measurement.FailureDetail))
            {
                builder.AppendLine("Handled failure: " + measurement.FailureDetail);
            }

            return builder.ToString();
        }

        private static ViewFamilyType FindDraftingViewType(Document document)
        {
            FilteredElementCollector collector = new FilteredElementCollector(document).OfClass(typeof(ViewFamilyType));
            foreach (Element element in collector)
            {
                ViewFamilyType viewFamilyType = element as ViewFamilyType;
                if (viewFamilyType != null && viewFamilyType.ViewFamily == ViewFamily.Drafting)
                {
                    return viewFamilyType;
                }
            }

            return null;
        }
    }

    /// <summary>
    /// SP-1(g) control measurement, deliberately isolated on its own button so it
    /// can never be picked by accident. It runs a normal place-with-chained-render
    /// and then returns Result.Failed although the placement committed, to observe
    /// whether Revit discards the committed placement. This is the measurement the
    /// R1 contract rule rests on; it is never a product code path.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class Cr001SpikeControlCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            TaskDialogResult confirmation = TaskDialog.Show(
                "RWP CR-001 Spike",
                "SP-1(g) CONTROL MEASUREMENT.\n\nThis places a frame, renders it, and then deliberately returns " +
                "Result.Failed even though the placement committed. It exists to measure whether Revit discards " +
                "committed work on a non-Succeeded result. Expect to lose the placement. Continue?",
                TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No);
            if (confirmation != TaskDialogResult.Yes)
            {
                return Result.Cancelled;
            }

            return Cr001SpikePlaceCommand.Run(commandData, ref message, Cr001SpikeMode.WrongFailedResult);
        }
    }

    /// <summary>
    /// Read-only state probe. The operator runs it after each Ctrl+Z / Ctrl+Y so
    /// undo granularity is proven from recorded state rather than recollection.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class Cr001SpikeProbeCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uiDocument = commandData == null ? null : commandData.Application.ActiveUIDocument;
            Document document = uiDocument == null ? null : uiDocument.Document;
            if (document == null)
            {
                message = "Open the disposable spike model before probing.";
                return Result.Failed;
            }

            Cr001SpikeMeasurement lastRun = Cr001SpikeSession.LastRun;
            if (lastRun == null)
            {
                message = "Run 'CR-001 Spike Place' before probing.";
                return Result.Failed;
            }

            string step;
            if (!TrySelectStep(out step))
            {
                return Result.Cancelled;
            }

            int frames = ManagedFrameRepository
                .GetManagedFramesForLink(document, GetSheetId(document, lastRun), lastRun.LinkGuid).Count;
            int notes = GeneratedTextNoteMetadata.GetForLink(document, lastRun.LinkGuid).Count;
            LinkRenderStateRecord state = LinkRenderStateRepository.Get(document, lastRun.LinkGuid);

            StringBuilder json = new StringBuilder();
            json.AppendLine("{");
            json.AppendLine("  \"contract\": \"RWP v1.1 CR-001 Spike Probe\",");
            json.AppendLine("  \"executedUtc\": \"" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + "\",");
            json.AppendLine("  \"result\": \"RECORDED\",");
            json.AppendLine("  \"step\": \"" + Cr001SpikeEvidence.Escape(step) + "\",");
            json.AppendLine("  \"lastRunMode\": \"" + Cr001SpikeEvidence.Escape(lastRun.Mode) + "\",");
            json.AppendLine("  \"framesForLink\": " + frames + ",");
            json.AppendLine("  \"generatedNotesForLink\": " + notes + ",");
            json.AppendLine("  \"lastRefreshResultCode\": \"" +
                Cr001SpikeEvidence.Escape(state == null ? String.Empty : state.LastRefreshResultCode) + "\",");
            json.AppendLine("  \"renderBaselineKind\": \"" +
                Cr001SpikeEvidence.Escape(state == null ? String.Empty : state.RenderBaselineKind.ToString()) + "\",");
            json.AppendLine("  \"documentChangedTrace\": [");
            IList<string> trace = Cr001SpikeSession.GetTrace();
            for (int index = 0; index < trace.Count; index++)
            {
                json.AppendLine("    \"" + Cr001SpikeEvidence.Escape(trace[index]) + "\"" + (index == trace.Count - 1 ? String.Empty : ","));
            }

            json.AppendLine("  ]");
            json.AppendLine("}");

            string path = Phase1ArtifactWriter.Write("RWP_V11_CR001_SpikeProbe.last.json", json.ToString());
            Cr001SpikeEvidence.AppendLog(
                "{\"kind\":\"probe\"" +
                ",\"utc\":\"" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + "\"" +
                ",\"step\":\"" + Cr001SpikeEvidence.Escape(step) + "\"" +
                ",\"lastRunMode\":\"" + Cr001SpikeEvidence.Escape(lastRun.Mode) + "\"" +
                ",\"framesForLink\":" + frames +
                ",\"generatedNotesForLink\":" + notes +
                ",\"lastRefreshResultCode\":\"" +
                    Cr001SpikeEvidence.Escape(state == null ? String.Empty : state.LastRefreshResultCode) + "\"" +
                ",\"renderBaselineKind\":\"" +
                    Cr001SpikeEvidence.Escape(state == null ? String.Empty : state.RenderBaselineKind.ToString()) + "\"" +
                ",\"trace\":" + Cr001SpikeEvidence.TraceArray() +
                "}");
            TaskDialog.Show(
                "RWP CR-001 Spike",
                "Step: " + step + "\nFrames for link: " + frames + "\nGenerated notes for link: " + notes +
                "\n\nBoth zero after ONE undo means the group assimilated to a single undo item." +
                "\n\nEvidence: " + path);
            return Result.Succeeded;
        }

        private static bool TrySelectStep(out string step)
        {
            step = String.Empty;
            TaskDialog dialog = new TaskDialog("RWP CR-001 Spike");
            dialog.MainInstruction = "Which point in the procedure is this reading?";
            dialog.MainContent = "The label is stored with the reading so the record generator can place it in the right row.";
            dialog.AllowCancellation = true;
            dialog.CommonButtons = TaskDialogCommonButtons.Cancel;
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Baseline", "Immediately after the spike run, before any undo.");
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "After 1 undo", "One Ctrl+Z pressed.");
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink3, "After 2 undos", "A second Ctrl+Z pressed.");
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink4, "After redo", "Ctrl+Y pressed.");
            TaskDialogResult choice = dialog.Show();
            switch (choice)
            {
                case TaskDialogResult.CommandLink1: step = "Baseline"; return true;
                case TaskDialogResult.CommandLink2: step = "AfterOneUndo"; return true;
                case TaskDialogResult.CommandLink3: step = "AfterTwoUndos"; return true;
                case TaskDialogResult.CommandLink4: step = "AfterRedo"; return true;
                default: return false;
            }
        }

        private static ElementId GetSheetId(Document document, Cr001SpikeMeasurement lastRun)
        {
            ViewSheet sheet = document.ActiveView as ViewSheet;
            return sheet == null ? ElementId.InvalidElementId : sheet.Id;
        }
    }

    internal static class Cr001SpikeGuard
    {
        public static bool TryAllowDisposableSpike(Document document, ref string message)
        {
            if (document.IsFamilyDocument)
            {
                message = "The CR-001 spike requires a project document, not a family document.";
                TaskDialog.Show("RWP CR-001 Spike", message);
                return false;
            }

            if (document.IsWorkshared)
            {
                message = "The CR-001 spike is blocked in workshared documents. Use a copied, disposable, non-workshared model.";
                TaskDialog.Show("RWP CR-001 Spike", message);
                return false;
            }

            TaskDialogResult confirmation = TaskDialog.Show(
                "RWP CR-001 Spike",
                "This is a throwaway Phase CR1-S spike. It creates frames, renders text, and deliberately " +
                "injects failures. Use only a copied, disposable model that you are willing to lose. Continue?",
                TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No);
            if (confirmation != TaskDialogResult.Yes)
            {
                message = "The operator declined the disposable-model confirmation.";
                return false;
            }

            return true;
        }
    }

    internal static class Cr001SpikeEvidence
    {
        public static string Write(Cr001SpikeMeasurement measurement)
        {
            StringBuilder json = new StringBuilder();
            json.AppendLine("{");
            json.AppendLine("  \"contract\": \"RWP v1.1 CR-001 Phase CR1-S Spike\",");
            json.AppendLine("  \"executedUtc\": \"" + Escape(measurement.ExecutedUtc) + "\",");
            json.AppendLine("  \"result\": \"RECORDED\",");
            json.AppendLine("  \"mode\": \"" + Escape(measurement.Mode) + "\",");
            json.AppendLine("  \"tx1Status\": \"" + Escape(measurement.Tx1Status) + "\",");
            json.AppendLine("  \"tx1Committed\": " + measurement.Tx1Committed.ToString().ToLowerInvariant() + ",");
            json.AppendLine("  \"tx2Opened\": " + measurement.Tx2Opened.ToString().ToLowerInvariant() + ",");
            json.AppendLine("  \"tx2Status\": \"" + Escape(measurement.Tx2Status) + "\",");
            json.AppendLine("  \"groupClosure\": \"" + Escape(measurement.GroupClosure) + "\",");
            json.AppendLine("  \"commandResult\": \"" + Escape(measurement.CommandResult) + "\",");
            json.AppendLine("  \"planAction\": \"" + Escape(measurement.PlanAction) + "\",");
            json.AppendLine("  \"planResultCode\": \"" + Escape(measurement.PlanResultCode) + "\",");
            json.AppendLine("  \"sourceAccess\": \"" + Escape(measurement.SourceAccess) + "\",");
            json.AppendLine("  \"pickedPoint\": \"" + Format(measurement.PickedPoint) + "\",");
            json.AppendLine("  \"outlineTopLeftBeforeCorrection\": \"" + Format(measurement.OutlineTopLeftBeforeCorrection) + "\",");
            json.AppendLine("  \"outlineTopLeftAfterCorrection\": \"" + Format(measurement.OutlineTopLeftAfterCorrection) + "\",");
            json.AppendLine("  \"outlineTopLeftAfterRender\": \"" + Format(measurement.OutlineTopLeftAfterRender) + "\",");
            json.AppendLine("  \"correctionResidualFeet\": \"" + Distance(measurement.PickedPoint, measurement.OutlineTopLeftAfterCorrection) + "\",");
            json.AppendLine("  \"postRenderDriftFeet\": \"" + Distance(measurement.OutlineTopLeftAfterCorrection, measurement.OutlineTopLeftAfterRender) + "\",");
            json.AppendLine("  \"framesForLinkAfter\": " + measurement.FramesForLinkAfter + ",");
            json.AppendLine("  \"generatedNotesAfter\": " + measurement.GeneratedNotesAfter + ",");
            json.AppendLine("  \"draftingViewName\": \"" + Escape(measurement.DraftingViewName) + "\",");
            json.AppendLine("  \"renderReport\": \"" + Escape(measurement.RenderReport) + "\",");
            json.AppendLine("  \"handledFailure\": \"" + Escape(measurement.FailureDetail) + "\",");
            json.AppendLine("  \"trace\": [");
            IList<string> trace = Cr001SpikeSession.GetTrace();
            for (int index = 0; index < trace.Count; index++)
            {
                json.AppendLine("    \"" + Escape(trace[index]) + "\"" + (index == trace.Count - 1 ? String.Empty : ","));
            }

            json.AppendLine("  ]");
            json.AppendLine("}");
            AppendLog(
                "{\"kind\":\"run\"" +
                ",\"utc\":\"" + Escape(measurement.ExecutedUtc) + "\"" +
                ",\"mode\":\"" + Escape(measurement.Mode) + "\"" +
                ",\"tx1Status\":\"" + Escape(measurement.Tx1Status) + "\"" +
                ",\"tx2Opened\":" + measurement.Tx2Opened.ToString().ToLowerInvariant() +
                ",\"tx2Status\":\"" + Escape(measurement.Tx2Status) + "\"" +
                ",\"groupClosure\":\"" + Escape(measurement.GroupClosure) + "\"" +
                ",\"commandResult\":\"" + Escape(measurement.CommandResult) + "\"" +
                ",\"planAction\":\"" + Escape(measurement.PlanAction) + "\"" +
                ",\"planResultCode\":\"" + Escape(measurement.PlanResultCode) + "\"" +
                ",\"sourceAccess\":\"" + Escape(measurement.SourceAccess) + "\"" +
                ",\"pickedPoint\":\"" + Format(measurement.PickedPoint) + "\"" +
                ",\"outlineTopLeftBeforeCorrection\":\"" + Format(measurement.OutlineTopLeftBeforeCorrection) + "\"" +
                ",\"outlineTopLeftAfterCorrection\":\"" + Format(measurement.OutlineTopLeftAfterCorrection) + "\"" +
                ",\"outlineTopLeftAfterRender\":\"" + Format(measurement.OutlineTopLeftAfterRender) + "\"" +
                ",\"correctionResidualFeet\":\"" + Distance(measurement.PickedPoint, measurement.OutlineTopLeftAfterCorrection) + "\"" +
                ",\"postRenderDriftFeet\":\"" + Distance(measurement.OutlineTopLeftAfterCorrection, measurement.OutlineTopLeftAfterRender) + "\"" +
                ",\"framesForLinkAfter\":" + measurement.FramesForLinkAfter +
                ",\"generatedNotesAfter\":" + measurement.GeneratedNotesAfter +
                ",\"renderReport\":\"" + Escape(measurement.RenderReport) + "\"" +
                ",\"handledFailure\":\"" + Escape(measurement.FailureDetail) + "\"" +
                ",\"trace\":" + TraceArray() +
                "}");
            return Phase1ArtifactWriter.Write("RWP_V11_CR001_Spike.last.json", json.ToString());
        }

        /// <summary>
        /// Append-only run log. The overwritten *.last.json files follow repo
        /// convention but cannot survive a multi-case session, so every run and
        /// probe reading is also appended here for the record generator.
        /// </summary>
        public static void AppendLog(string compactJsonLine)
        {
            string path = Phase1ArtifactWriter.GetPath("RWP_V11_CR001_Spike.log.jsonl");
            File.AppendAllText(path, compactJsonLine + Environment.NewLine, new UTF8Encoding(false));
        }

        /// <summary>
        /// The updater runs inside the caller's transaction, so its presence
        /// cannot be inferred from a transaction name. SP-1(d) is therefore
        /// answered by reading this trace, not by an automated boolean.
        /// </summary>
        public static string TraceArray()
        {
            IList<string> trace = Cr001SpikeSession.GetTrace();
            StringBuilder builder = new StringBuilder("[");
            for (int index = 0; index < trace.Count; index++)
            {
                builder.Append("\"").Append(Escape(trace[index])).Append("\"");
                if (index != trace.Count - 1)
                {
                    builder.Append(",");
                }
            }

            return builder.Append("]").ToString();
        }

        public static string Format(XYZ point)
        {
            if (point == null)
            {
                return String.Empty;
            }

            return point.X.ToString("F9", CultureInfo.InvariantCulture) + "," +
                point.Y.ToString("F9", CultureInfo.InvariantCulture);
        }

        private static string Distance(XYZ first, XYZ second)
        {
            if (first == null || second == null)
            {
                return String.Empty;
            }

            double deltaX = second.X - first.X;
            double deltaY = second.Y - first.Y;
            return Math.Sqrt((deltaX * deltaX) + (deltaY * deltaY)).ToString("F9", CultureInfo.InvariantCulture);
        }

        public static string Escape(string value)
        {
            return (value ?? String.Empty)
                .Replace("\\", "\\\\")
                .Replace("\"", "\\\"")
                .Replace("\r", "\\r")
                .Replace("\n", "\\n");
        }
    }

    /// <summary>
    /// Spike ribbon host. It deliberately registers no updater: the installer
    /// points the product manifest at this same assembly, so RwpApplication owns
    /// the single geometry trigger and SP-1(d) observes production updater
    /// behaviour. Registering a second updater here would double every reflow.
    /// </summary>
    public sealed class Cr001SpikeQaApplication : IExternalApplication
    {
        public Result OnStartup(UIControlledApplication application)
        {
            application.ControlledApplication.DocumentChanged += OnDocumentChanged;

            RibbonPanel panel = application.CreateRibbonPanel("RWP CR-001 Spike [CR1-S]");
            string assemblyPath = typeof(Cr001SpikeQaApplication).Assembly.Location;
            panel.AddItem(new PushButtonData(
                "RwpCr001SpikePlace",
                "CR-001 Spike\nPlace",
                assemblyPath,
                typeof(Cr001SpikePlaceCommand).FullName));
            panel.AddItem(new PushButtonData(
                "RwpCr001SpikeProbe",
                "CR-001 Spike\nProbe",
                assemblyPath,
                typeof(Cr001SpikeProbeCommand).FullName));
            panel.AddSeparator();
            panel.AddItem(new PushButtonData(
                "RwpCr001SpikeControl",
                "SP-1(g)\nControl",
                assemblyPath,
                typeof(Cr001SpikeControlCommand).FullName));
            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            application.ControlledApplication.DocumentChanged -= OnDocumentChanged;
            return Result.Succeeded;
        }

        private static void OnDocumentChanged(object sender, DocumentChangedEventArgs args)
        {
            Cr001SpikeSession.Trace(
                "DocumentChanged operation=" + args.Operation +
                " transactions=[" + String.Join("|", args.GetTransactionNames().ToArray()) + "]" +
                " added=" + args.GetAddedElementIds().Count +
                " deleted=" + args.GetDeletedElementIds().Count +
                " modified=" + args.GetModifiedElementIds().Count);
        }
    }
}
#endif
