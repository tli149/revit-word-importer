using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;

namespace RevitWordImporter.Revit
{
    /// <summary>
    /// Narrow QA surface for the Phase 1 two-user ownership-conflict test.
    /// This application refuses to start unless the assembly was compiled
    /// with RWP_WORKSHARING_PAIR_QA.
    /// </summary>
    public sealed class WorksharingPairQaApplication : IExternalApplication
    {
        private FrameReflowUpdater _detailItemUpdater;

        public Result OnStartup(UIControlledApplication application)
        {
            if (!WorksharingBuildInfo.PairQaMutationsEnabled)
            {
                TaskDialog.Show(
                    "RWP Worksharing Pair QA",
                    "This manifest points to a production RWP assembly. The worksharing QA ribbon was not loaded.");
                return Result.Failed;
            }

            TaskDialog.Show(
                "RWP v1.1 Worksharing Pair QA",
                WorksharingBuildInfo.PairQaWarning + "\n\n" +
                "Before touching a frame, both testers must run Preflight. " +
                "SETUP tells Tester A exactly how to create the first recovery baseline. " +
                "Continue with the conflict test only when both dialogs begin with READY. " +
                "STOP means do not resize anything.\n\n" +
                "The production worksharing lock is bypassed only in this separately identified QA assembly.");

            // DocumentChanged fires only after a transaction has committed, so it
            // is the point at which updater-written evidence can be promoted from
            // PENDING to COMMITTED.  A rolled-back edit never reaches here.
            application.ControlledApplication.DocumentChanged += OnDocumentChanged;
            application.ControlledApplication.DocumentClosing += OnDocumentClosing;

            _detailItemUpdater = new FrameReflowUpdater(application.ActiveAddInId);
            if (!UpdaterRegistry.IsUpdaterRegistered(_detailItemUpdater.GetUpdaterId()))
            {
                UpdaterRegistry.RegisterUpdater(_detailItemUpdater, true);
                UpdaterRegistry.AddTrigger(
                    _detailItemUpdater.GetUpdaterId(),
                    new ElementClassFilter(typeof(FamilyInstance)),
                    Element.GetChangeTypeGeometry());
            }

            RibbonPanel panel = application.CreateRibbonPanel("RWP v1.1 WS Pair QA");
            string assemblyPath = typeof(WorksharingPairQaApplication).Assembly.Location;
            panel.AddItem(new PushButtonData(
                "RwpWsQaImportDocx",
                "Import\nDOCX",
                assemblyPath,
                typeof(ImportDocxCommand).FullName));
            panel.AddItem(new PushButtonData(
                "RwpWsQaPlaceFrame",
                "Place\nManaged Frame",
                assemblyPath,
                typeof(PlaceManagedFrameCommand).FullName));
            panel.AddItem(new PushButtonData(
                "RwpWsQaRender",
                "Render\nLinked DOCX",
                assemblyPath,
                typeof(RenderLinkedDocxCommand).FullName));
            panel.AddItem(new PushButtonData(
                "RwpWsQaManageFrames",
                "Manage\nFrames",
                assemblyPath,
                typeof(ManageFramesCommand).FullName));
            panel.AddItem(new PushButtonData(
                "RwpWsQaPreflight",
                "SETUP / READY\nPreflight",
                assemblyPath,
                typeof(WorksharingPreflightCommand).FullName));
            return Result.Succeeded;
        }

        private static void OnDocumentChanged(object sender, DocumentChangedEventArgs e)
        {
            // Revit raises this event for rollbacks too, so the operation must be
            // inspected.  Promoting unconditionally is what made the 2026-08-17
            // 20:47 record read as COMMITTED even though worksharing had rejected
            // the edit — the rollback event itself performed the promotion.
            if (e.Operation == UndoOperation.TransactionCommitted)
            {
                TransactionScopedEvidence.ConfirmPending();
                return;
            }

            // TransactionRolledBack, TransactionGroupRolledBack, TransactionUndone
            // and TransactionRedone all mean the updater's work did not survive as
            // written.  The PENDING archive stays on disk exactly as it is.
            TransactionScopedEvidence.DiscardPending();
        }

        private static void OnDocumentClosing(object sender, DocumentClosingEventArgs e)
        {
            // Anything still queued belongs to work that never committed.  Drop it
            // so a later, unrelated transaction cannot promote it.
            TransactionScopedEvidence.DiscardPending();
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            application.ControlledApplication.DocumentChanged -= OnDocumentChanged;
            application.ControlledApplication.DocumentClosing -= OnDocumentClosing;
            TransactionScopedEvidence.DiscardPending();

            if (_detailItemUpdater != null && UpdaterRegistry.IsUpdaterRegistered(_detailItemUpdater.GetUpdaterId()))
            {
                UpdaterRegistry.UnregisterUpdater(_detailItemUpdater.GetUpdaterId());
            }

            return Result.Succeeded;
        }
    }
}
