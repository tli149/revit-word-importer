using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitWordImporter.Core;

namespace RevitWordImporter.Revit
{
    /// <summary>
    /// Places one managed Detail Item frame in a dedicated 1:1 Drafting View, puts
    /// that view on the active sheet, and then renders the assigned link so the
    /// frame is populated as part of a single Place action.
    ///
    /// Placement and render are two transactions inside one TransactionGroup. When
    /// Revit confirms Assimilate(), a single undo removes the frame and its text.
    /// Placement success is reported only after that confirmation.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed partial class PlaceManagedFrameCommand : IExternalCommand
    {
        private const double InitialWidthFeet = 1.0;
        private const double InitialHeightFeet = 0.5;

        /// <summary>
        /// Outline comparison epsilon in feet. Far below the drift the CR1-S spike
        /// measured at zero padding (0.009428 ft) and far above floating-point
        /// noise, so it neither misses a real move nor re-corrects for rounding.
        /// </summary>
        private const double OutlineToleranceFeet = 0.000001;

        // Extension point for QA builds; no implementation in the product, so the call is compiled away.
        static partial void OnRenderedBeforeBaseline();

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uiDocument = commandData.Application.ActiveUIDocument;
            if (uiDocument == null)
            {
                message = "Open a sheet in a project, then use Place Text Frame.";
                return Result.Failed;
            }

            Document document = uiDocument.Document;
            if (!WorksharingSafetyGate.TryAllowMutation(document, "Place Managed Frame", ref message, Mutation.Place))
            {
                return Result.Cancelled;
            }

            ViewSheet sheet = document.ActiveView as ViewSheet;
            if (sheet == null)
            {
                message = String.Empty;
                ProductDialog.Show("Word Importer - Place Text Frame", "Open a sheet first.", "Text frames are placed on a sheet. Open the sheet, then use Place Text Frame.", String.Empty);
                return Result.Failed;
            }

            ImportLinkRecord targetLink;
            string selectionFailure;
            LinkSelectionOutcome selectionOutcome = LinkSelectionService.SelectForSheet(document, sheet.Id, "Place", "placing an RWP frame", out targetLink, out selectionFailure);
            if (selectionOutcome != LinkSelectionOutcome.Selected)
            {
                if (selectionOutcome != LinkSelectionOutcome.Cancelled)
                {
                    message = String.Empty;
                    ProductDialog.Show("Word Importer - Place Text Frame", "This sheet has no linked Word files.", "Use Link Word File first, then Place Text Frame.", selectionFailure);
                    return Result.Failed;
                }

                message = String.Empty;
                return Result.Cancelled;
            }

            try
            {
                targetLink.RequireResolved();
                ManagedFrameRepository.RequireIdentifiableFrameText(document, sheet.Id,
                    ManagedFrameRepository.GetManagedFramesForLink(document, sheet.Id, targetLink.LinkGuid));
                if (ManagedFrameRepository.UsesLinkIndex(document, targetLink))
                    RwpStyleRepository.GetOrDefault(document, targetLink);
            }
            catch (FrameProblemException exception)
            {
                message = String.Empty;
                ProductDialog.Show("Word Importer - Place Text Frame", exception.UserSentence, String.Empty, LinkStateText.ExceptionText(exception));
                return Result.Failed;
            }
            catch (Exception exception)
            {
                message = String.Empty;
                ProductDialog.Show("Word Importer - Place Text Frame", LinkStateText.StyleReadFailure(System.IO.Path.GetFileName(targetLink.SourcePath)),
                    TransactionCommit.NothingWasChanged, LinkStateText.ExceptionText(exception));
                return Result.Failed;
            }

            string familyError;
            FamilySymbol symbol = FrameFamilyFactory.EnsureLoaded(document, out familyError, targetLink);
            if (symbol == null)
            {
                message = String.Empty;
                ProductDialog.Show("Word Importer - Place Text Frame", "Word Importer couldn't load its text frame family.", "Reinstall Word Importer, then try again.", LinkStateText.ExceptionText(familyError));
                return Result.Failed;
            }

            XYZ pickedPoint;
            try
            {
                pickedPoint = uiDocument.Selection.PickPoint(
                    "Click where the top-left corner of the text frame should go. Press Esc to cancel.");
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                message = String.Empty;
                return Result.Cancelled;
            }

            return Place(document, sheet, targetLink, symbol, pickedPoint, ref message);
        }

        internal static Result Place(Document document, ViewSheet sheet, ImportLinkRecord targetLink,
            FamilySymbol symbol, XYZ pickedPoint, ref string message)
        {
            string nextStep;
            string details;
            string headline;
            string resultText;
            string reason;
            PlacementOutcome outcome = new PlacementOutcome { PickedPoint = pickedPoint };
            Result result = RunPlaceWithChainedRender(document, sheet, targetLink, symbol, outcome, ref message, Mutation.Place);
            if (result == Result.Cancelled) return result;
            PlaceRenderEvidence.TryWrite(targetLink, outcome);
            if (result != Result.Succeeded)
            {
                if (outcome.HasErrors || !outcome.PlacementDiscardConfirmed || !String.IsNullOrEmpty(message))
                {
                    reason = message;
                    message = String.Empty;
                    if (outcome.PlacementCommitted && !outcome.PlacementDiscardConfirmed)
                    {
                        reason = null;
                    }

                    headline = outcome.BuildFailureDialog(targetLink, reason, out nextStep, out details);
                    ProductDialog.Show("Word Importer - Place Text Frame", headline, nextStep, details);
                }
                return result;
            }

            if (outcome.HasErrors) message = String.Empty;
            resultText = outcome.BuildReport(targetLink, out nextStep, out details);
            ProductDialog.Show("Word Importer - Place Text Frame", resultText, nextStep, details);
            return Result.Succeeded;
        }

        /// <summary>
        /// The whole place-and-render sequence with no UI. The command supplies the
        /// picked point; QA fixtures supply a synthetic one so the (e2) failure
        /// shape can be driven repeatedly through this exact path rather than a
        /// prototype of it.
        /// </summary>
        internal static Result RunPlaceWithChainedRender(
            Document document,
            ViewSheet sheet,
            ImportLinkRecord targetLink,
            FamilySymbol symbol,
            PlacementOutcome outcome,
            ref string message,
            Mutation mutation = Mutation.Unknown)
        {
            if (!WorksharingSafetyGate.TryAllowMutation(document, "Place Managed Frame", ref message,
                mutation == Mutation.Place ? mutation : Mutation.Unknown)) return Result.Cancelled;
            TransactionGroup group = new TransactionGroup(document, "Word Importer: Place text frame");
            bool groupStarted = false;
            bool groupCloseCalled = false;
            bool fatal = false;
            try
            {
                group.Start();
                groupStarted = true;
                outcome.TransactionGroupStarted = true;

                string placementFailure;
                if (!TryRunPlacement(document, sheet, targetLink, symbol, outcome, out placementFailure))
                {
                    if (outcome.MayRollbackGroup)
                    {
                        CloseGroup(group, GroupClosureOperation.RollBack, outcome, ref groupCloseCalled, ref fatal);
                    }

                    message = outcome.PlacementDiscardConfirmed
                        ? placementFailure
                        : TransactionCommit.DescribeNotConfirmedAfterFailureMessage(placementFailure);
                    return Result.Failed;
                }

                // Assimilation preserves the placement only after render is known to
                // have ended; an unconfirmed group closure is reported as a failure.
                try
                {
                    RunChainedRender(document, targetLink, outcome);
                }
                catch (Autodesk.Revit.Exceptions.RegenerationFailedException)
                {
                    bool fatalWasRecorded = outcome.RenderFatalRegeneration;
                    fatal = true;
                    outcome.RenderFatalRegeneration = true;
                    if (!fatalWasRecorded || !outcome.RenderRollbackConfirmed)
                    {
                        outcome.FatalAfterLastConfirmedAbandon = true;
                    }
                    throw;
                }
                catch (Exception renderException)
                {
                    FrameProblemException problem = renderException as FrameProblemException;
                    outcome.FrameProblemSentence = problem == null ? null : problem.UserSentence;
                    outcome.HandledFailure = renderException.Message;
                }

                if (outcome.MayAssimilateGroup)
                {
                    CloseGroup(group, GroupClosureOperation.Assimilate, outcome, ref groupCloseCalled, ref fatal);
                }
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException fatalException)
            {
                fatal = true;
                if (!outcome.PlacementCommitted &&
                    (!outcome.PlacementFatalRegeneration || !outcome.PlacementRollbackConfirmed))
                {
                    outcome.FatalAfterLastConfirmedAbandon = true;
                }
                if (String.IsNullOrEmpty(outcome.HandledFailure))
                {
                    outcome.HandledFailure = fatalException.Message;
                }
                if (!groupCloseCalled && groupStarted && outcome.MayAssimilateGroup)
                {
                    CloseGroup(group, GroupClosureOperation.Assimilate, outcome, ref groupCloseCalled, ref fatal);
                }
                else if (!groupCloseCalled && groupStarted && outcome.MayRollbackGroup)
                {
                    CloseGroup(group, GroupClosureOperation.RollBack, outcome, ref groupCloseCalled, ref fatal);
                }

                if (!outcome.PlacementCommitted)
                {
                    WritePlacementFailure(outcome, fatalException, ref message);
                    return Result.Failed;
                }

                if (!outcome.PlacementKeptConfirmed && !outcome.GroupRollbackConfirmed)
                {
                    message = TransactionCommit.DescribeNotConfirmedAfterFailure(fatalException);
                }
                return outcome.PlacementKeptConfirmed ? Result.Succeeded : Result.Failed;
            }
            catch (Exception unexpected)
            {
                outcome.HandledFailure = unexpected.Message;
                if (!outcome.PlacementCommitted)
                {
                    if (!groupCloseCalled && groupStarted && outcome.MayRollbackGroup)
                    {
                        CloseGroup(group, GroupClosureOperation.RollBack, outcome, ref groupCloseCalled, ref fatal);
                    }
                    WritePlacementFailure(outcome, unexpected, ref message);
                    return Result.Failed;
                }
                if (!groupCloseCalled && groupStarted && outcome.MayAssimilateGroup)
                {
                    CloseGroup(group, GroupClosureOperation.Assimilate, outcome, ref groupCloseCalled, ref fatal);
                }
                if (!outcome.PlacementKeptConfirmed)
                {
                    message = unexpected.Message;
                    return Result.Failed;
                }
            }
            finally
            {
                Exception disposeFailure = TransactionCommit.DisposeOwned(group);
                if (disposeFailure != null)
                {
                    if (disposeFailure is Autodesk.Revit.Exceptions.RegenerationFailedException)
                    {
                        fatal = true;
                        outcome.FatalAfterLastConfirmedAbandon = true;
                    }

                    if (String.IsNullOrEmpty(outcome.HandledFailure))
                    {
                        outcome.HandledFailure = disposeFailure.Message;
                    }
                }
                outcome.FinishFailures(document, targetLink.SheetId, !fatal && disposeFailure == null);
            }

            // The outline as Revit reports it once the group has closed. Recorded
            // next to the in-transaction reading so the two can be compared.
            if (!fatal && !outcome.FatalAfterLastConfirmedAbandon && outcome.PlacementKeptConfirmed)
            {
                try
                {
                    outcome.OutlineTopLeftAfterCommit = TryReadOutline(document, outcome.ViewportId);
                }
                catch (Autodesk.Revit.Exceptions.RegenerationFailedException)
                {
                    fatal = true;
                    outcome.FatalAfterLastConfirmedAbandon = true;
                    // A fatal outline read ends document access, but does not undo a confirmed group closure.
                }
                catch (Exception)
                {
                    // The outline is diagnostic evidence; a read failure must not replace the confirmed placement result.
                }
            }

            if (!outcome.PlacementKeptConfirmed && String.IsNullOrEmpty(message) &&
                !String.IsNullOrEmpty(outcome.HandledFailure))
            {
                message = outcome.HandledFailure;
            }

            return outcome.PlacementKeptConfirmed ? Result.Succeeded : Result.Failed;
        }

        private static void CloseGroup(
            TransactionGroup group,
            GroupClosureOperation operation,
            PlacementOutcome outcome,
            ref bool closeCalled,
            ref bool fatal)
        {
            if (closeCalled)
            {
                return;
            }

            closeCalled = true;
            outcome.Closure = TransactionCommit.CloseGroup(group, operation);
            if (outcome.Closure.FatalRegeneration)
            {
                fatal = true;
                outcome.FatalAfterLastConfirmedAbandon = true;
                if (String.IsNullOrEmpty(outcome.HandledFailure))
                {
                    outcome.HandledFailure = outcome.Closure.Failure.Message;
                }
            }

        }

        private static void WritePlacementFailure(PlacementOutcome outcome, Exception failure, ref string message)
        {
            if (String.IsNullOrEmpty(outcome.PlacementFailureSentence))
            {
                outcome.PlacementFailureSentence = "Something went wrong while placing the frame.";
            }
            message = outcome.PlacementDiscardConfirmed
                ? "Drafting View frame creation failed. " + failure.Message
                : TransactionCommit.DescribeNotConfirmedAfterFailure(failure);
            FrameFamilyFactory.WritePlacementDiagnostic(
                "Place Managed Frame failed before the placement committed." + Environment.NewLine + Environment.NewLine + failure);
        }

        private static bool TryRunPlacement(
            Document document,
            ViewSheet sheet,
            ImportLinkRecord targetLink,
            FamilySymbol symbol,
            PlacementOutcome outcome,
            out string failure)
        {
            failure = String.Empty;
            Transaction transaction = new Transaction(document, "Word Importer: Create text frame");
            bool started = false;
            bool fatal = false;
            try
            {
                TransactionCommit.Start(transaction);
                started = true;
                outcome.PlacementTransactionOpened = true;
                try
                {
                    if (document.IsWorkshared) outcome.Failures = TransactionCommit.Configure(transaction, false);
                    ManagedFrameRepository.MergeProjectIndex(document);
                    ViewFamilyType draftingViewType = FindDraftingViewType(document);
                    if (draftingViewType == null)
                    {
                        failure = "This project has no Drafting View type.";
                        outcome.PlacementFailureSentence = "This project has no Drafting View type. Create one in Revit, then try again.";
                        outcome.PlacementRollbackAttempted = true;
                        outcome.PlacementRollbackConfirmed = transaction.RollBack() == TransactionStatus.RolledBack;
                        return false;
                    }

                    ViewDrafting draftingView = ViewDrafting.Create(document, draftingViewType.Id);
                    ISet<string> viewNames = new HashSet<string>(
                        new FilteredElementCollector(document).OfClass(typeof(View)).Cast<View>().Select(view => view.Name),
                        StringComparer.OrdinalIgnoreCase);
                    draftingView.Name = LinkStateText.FrameViewName(targetLink.SourcePath, viewNames, NamingUtils.IsValidName);
                    draftingView.Scale = 1;
                    if (draftingView.Scale != 1)
                    {
                        failure = "Revit did not retain the required 1:1 Drafting View scale.";
                        outcome.PlacementFailureSentence = "Revit didn't keep the 1:1 scale the frame needs. Try again.";
                        outcome.PlacementRollbackAttempted = true;
                        outcome.PlacementRollbackConfirmed = transaction.RollBack() == TransactionStatus.RolledBack;
                        return false;
                    }

                    if (!symbol.IsActive)
                    {
                        symbol.Activate();
                        document.Regenerate();
                    }

                    XYZ frameTopLeft = XYZ.Zero;
                    FamilyInstance frame = document.Create.NewFamilyInstance(frameTopLeft, symbol, draftingView);
                    Parameter widthParameter = frame.LookupParameter(FrameContract.WidthParameter);
                    Parameter heightParameter = frame.LookupParameter(FrameContract.HeightParameter);
                    bool missingSize = widthParameter == null || heightParameter == null;
                    if (missingSize || widthParameter.StorageType != StorageType.Double || heightParameter.StorageType != StorageType.Double ||
                        widthParameter.Definition.GetDataType() != SpecTypeId.Length || heightParameter.Definition.GetDataType() != SpecTypeId.Length)
                    {
                        failure = missingSize
                            ? "The loaded Detail Item is missing the required RWP_Width or RWP_Height parameter."
                            : "The loaded Detail Item has an incompatible RWP_Width or RWP_Height parameter.";
                        outcome.PlacementFailureSentence = "The text frame family in this project is missing a parameter Word Importer needs. Reinstall Word Importer, then try again.";
                        outcome.PlacementRollbackAttempted = true;
                        outcome.PlacementRollbackConfirmed = transaction.RollBack() == TransactionStatus.RolledBack;
                        return false;
                    }

                    widthParameter.Set(InitialWidthFeet);
                    heightParameter.Set(InitialHeightFeet);

                    FrameMetadata.Attach(frame, ElementId.InvalidElementId);
                    document.Regenerate();

                    if (!Viewport.CanAddViewToSheet(document, sheet.Id, draftingView.Id))
                    {
                        failure = "Revit cannot add the new 1:1 Drafting View to the active sheet as a viewport.";
                        outcome.PlacementFailureSentence = "Revit can't add the frame to this sheet.";
                        outcome.PlacementRollbackAttempted = true;
                        outcome.PlacementRollbackConfirmed = transaction.RollBack() == TransactionStatus.RolledBack;
                        return false;
                    }

                    Viewport viewport = Viewport.Create(document, sheet.Id, draftingView.Id, outcome.PickedPoint);
                    document.Regenerate();
                    outcome.OutlineTopLeftBeforeCorrection = ReadOutlineTopLeft(viewport);
                    AlignOutlineTopLeft(document, viewport, outcome.PickedPoint);
                    outcome.OutlineTopLeftAfterCorrection = ReadOutlineTopLeft(viewport);
                    outcome.ViewportId = viewport.Id;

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
                    outcome.DraftingViewName = draftingView.Name;

                    TransactionStatus status = TransactionCommit.Observe(transaction);
                    outcome.PlacementObservedStatus = status;
                    outcome.PlacementStatus = status.ToString();
                    outcome.PlacementCommitted = status == TransactionStatus.Committed;
                    if (!outcome.PlacementCommitted)
                    {
                        outcome.PlacementRollbackConfirmed = TransactionCommit.IsDiscarded(status);
                        failure = "The placement transaction did not commit. Status: " + status + ".";
                        outcome.PlacementFailureSentence = "Something went wrong while placing the frame.";
                        return false;
                    }

                    return true;
                }
                catch (Autodesk.Revit.Exceptions.RegenerationFailedException)
                {
                    fatal = true;
                    outcome.PlacementFatalRegeneration = true;
                    outcome.PlacementRollbackConfirmed = !outcome.PlacementRollbackAttempted &&
                        TransactionCommit.AbandonAfterFatalRegeneration(transaction, started);
                    throw;
                }
                catch (Exception)
                {
                    outcome.PlacementRollbackAttempted = true;
                    outcome.PlacementRollbackConfirmed = TransactionCommit.RollBackIfStillStarted(transaction);
                    throw;
                }
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException)
            {
                if (!fatal)
                {
                    fatal = true;
                    outcome.PlacementFatalRegeneration = true;
                    outcome.PlacementRollbackConfirmed = false;
                }
                throw;
            }
            finally
            {
                try
                {
                    Exception disposeFailure = TransactionCommit.DisposeOwnedReporting(transaction, fatal);
                    if (disposeFailure is Autodesk.Revit.Exceptions.RegenerationFailedException)
                    {
                        outcome.FatalAfterLastConfirmedAbandon = true;
                    }
                }
                catch (Autodesk.Revit.Exceptions.RegenerationFailedException)
                {
                    outcome.PlacementFatalRegeneration = true;
                    outcome.FatalAfterLastConfirmedAbandon = true;
                    throw;
                }
            }
        }

        private static void RunChainedRender(Document document, ImportLinkRecord targetLink, PlacementOutcome outcome)
        {
            LinkRenderCore core = new LinkRenderCore();
            LinkRenderPreparation preparation;
            try
            {
                preparation = core.Prepare(document, targetLink);
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException)
            {
                throw;
            }
            catch (Exception)
            {
                outcome.RenderPreparationFailed = true;
                throw;
            }

            outcome.SourceAccess = preparation.SourceAccess.ToString();
            outcome.SourceAccessClassification = preparation.SourceAccess;
            outcome.SourceParseFailure = preparation.SourceParseFailure;
            outcome.SourceDetail = preparation.SourceAccessDetail;
            outcome.PlanAction = preparation.Decision.Action.ToString();
            outcome.PlanResultCode = preparation.Decision.ResultCode;
            if (preparation.Decision.Action != RefreshPlanAction.Render)
            {
                // Blocked or nothing to do: the frame stays placed and empty and the
                // report explains why. No authoritative fingerprint is written.
                return;
            }

            Transaction transaction = new Transaction(document, "Word Importer: Draw text");
            bool started = false;
            bool fatal = false;
            ChainedRenderFailurePreprocessor preprocessor = null;
            try
            {
                TransactionCommit.Start(transaction);
                started = true;
                outcome.RenderTransactionOpened = true;
                try
                {
                    ManagedFrameRepository.MergeProjectIndex(document);
                    preprocessor = TransactionCommit.Configure(transaction, true);
                    if (document.IsWorkshared) outcome.Failures = preprocessor;
                    NativeLayoutResult layout = core.RenderAndRecordInOpenTransaction(
                        document,
                        preparation,
                        delegate
                        {
                            OnRenderedBeforeBaseline();
                            // The outline is read after the entry's post-render regeneration.
                            outcome.OutlineTopLeftAfterRender = TryReadOutline(document, outcome.ViewportId);
                            outcome.ReCorrectionApplied = TryReCorrect(document, outcome);
                        });

                    outcome.RenderReport = layout.BuildReport();
                    outcome.PlacedParagraphCount = layout.PlacedParagraphCount;
                    outcome.OverflowParagraphCount = layout.OverflowParagraphCount;
                    outcome.RenderedFrameCount = layout.FrameCount;
                    outcome.StylePresetName = layout.StylePresetName;
                    LinkRenderCore.RequireUnchanged(targetLink, preparation.Source);
                    TransactionStatus status = TransactionCommit.Observe(transaction);
                    outcome.RenderStatus = status.ToString();
                    outcome.Rendered = status == TransactionStatus.Committed;
                    outcome.RenderRollbackConfirmed = TransactionCommit.IsDiscarded(status);
                    if (status != TransactionStatus.Committed)
                    {
                        outcome.RenderCommitSentence = TransactionCommit.Describe(status);
                    }
                }
                catch (Autodesk.Revit.Exceptions.RegenerationFailedException)
                {
                    fatal = true;
                    outcome.RenderFatalRegeneration = true;
                    outcome.RenderRollbackConfirmed = TransactionCommit.AbandonAfterFatalRegeneration(transaction, started);
                    throw;
                }
                catch (Exception exception)
                {
                    FrameProblemException problem = exception as FrameProblemException;
                    outcome.FrameProblemSentence = problem == null ? null : problem.UserSentence;
                    outcome.RenderFailure = exception;
                    outcome.RenderRollbackConfirmed = TransactionCommit.RollBackIfStillStarted(transaction);
                    throw;
                }
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException)
            {
                fatal = true;
                outcome.RenderFatalRegeneration = true;
                throw;
            }
            finally
            {
                if (preprocessor != null) outcome.SuppressedWarnings = preprocessor.DeletedWarnings;
                try
                {
                    Exception disposeFailure = TransactionCommit.DisposeOwnedReporting(transaction, fatal);
                    if (disposeFailure is Autodesk.Revit.Exceptions.RegenerationFailedException)
                    {
                        outcome.FatalAfterLastConfirmedAbandon = true;
                    }
                }
                catch (Autodesk.Revit.Exceptions.RegenerationFailedException)
                {
                    outcome.RenderFatalRegeneration = true;
                    outcome.FatalAfterLastConfirmedAbandon = true;
                    throw;
                }
            }
        }

        /// <summary>
        /// Re-applies the top-left alignment when the render moved the outline, then
        /// records the settled reading. Returns true when a correction was needed.
        /// </summary>
        private static bool TryReCorrect(Document document, PlacementOutcome outcome)
        {
            Viewport viewport = document.GetElement(outcome.ViewportId) as Viewport;
            if (viewport == null || outcome.OutlineTopLeftAfterRender == null)
            {
                return false;
            }

            if (IsSamePoint(outcome.OutlineTopLeftAfterRender, outcome.PickedPoint))
            {
                outcome.OutlineTopLeftAfterReCorrection = outcome.OutlineTopLeftAfterRender;
                return false;
            }

            AlignOutlineTopLeft(document, viewport, outcome.PickedPoint);
            outcome.OutlineTopLeftAfterReCorrection = ReadOutlineTopLeft(viewport);
            return true;
        }

        private static void AlignOutlineTopLeft(Document document, Viewport viewport, XYZ pickedPoint)
        {
            XYZ outlineTopLeft = ReadOutlineTopLeft(viewport);
            XYZ boxCenter = viewport.GetBoxCenter();
            viewport.SetBoxCenter(new XYZ(
                pickedPoint.X + (boxCenter.X - outlineTopLeft.X),
                pickedPoint.Y + (boxCenter.Y - outlineTopLeft.Y),
                boxCenter.Z));
            document.Regenerate();
        }

        /// <summary>
        /// Top-left of the viewport box outline. GetBoxOutline excludes the viewport
        /// label, which is the corner the contract names (D-07).
        /// </summary>
        private static XYZ ReadOutlineTopLeft(Viewport viewport)
        {
            Outline outline = viewport.GetBoxOutline();
            return new XYZ(outline.MinimumPoint.X, outline.MaximumPoint.Y, 0.0);
        }

        private static XYZ TryReadOutline(Document document, ElementId viewportId)
        {
            if (viewportId == null || viewportId == ElementId.InvalidElementId)
            {
                return null;
            }

            Viewport viewport = document.GetElement(viewportId) as Viewport;
            return viewport == null ? null : ReadOutlineTopLeft(viewport);
        }

        private static bool IsSamePoint(XYZ first, XYZ second)
        {
            if (first == null || second == null)
            {
                return false;
            }

            return Math.Abs(first.X - second.X) < OutlineToleranceFeet &&
                Math.Abs(first.Y - second.Y) < OutlineToleranceFeet;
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

}
