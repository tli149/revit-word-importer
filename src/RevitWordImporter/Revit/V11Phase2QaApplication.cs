using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace RevitWordImporter.Revit
{
    public sealed class V11Phase2QaApplication : IExternalApplication
    {
        private FrameReflowUpdater _updater;

        public Result OnStartup(UIControlledApplication application)
        {
            _updater = new FrameReflowUpdater(application.ActiveAddInId);
            if (!UpdaterRegistry.IsUpdaterRegistered(_updater.GetUpdaterId()))
            {
                UpdaterRegistry.RegisterUpdater(_updater, true);
                UpdaterRegistry.AddTrigger(
                    _updater.GetUpdaterId(),
                    new ElementClassFilter(typeof(FamilyInstance)),
                    Element.GetChangeTypeGeometry());
            }

            RibbonPanel panel = application.CreateRibbonPanel("RWP v1.1 Phase 2 QA");
            string assemblyPath = typeof(V11Phase2QaApplication).Assembly.Location;
            panel.AddItem(new PushButtonData("RwpV11Phase2Render", "P2 Render\nLinked DOCX", assemblyPath, typeof(RenderLinkedDocxCommand).FullName));
            panel.AddItem(new PushButtonData("RwpV11Phase2EditStyle", "P2 Edit\nStyle", assemblyPath, typeof(EditStyleCommand).FullName));
            panel.AddSeparator();
            panel.AddItem(new PushButtonData("RwpV11Phase2CaptureB", "Capture B\nBaseline", assemblyPath, typeof(V11Phase2CaptureBaselineCommand).FullName));
            panel.AddItem(new PushButtonData("RwpV11Phase2VerifyB", "Verify B\nUnchanged", assemblyPath, typeof(V11Phase2VerifyIsolationCommand).FullName));
            panel.AddItem(new PushButtonData("RwpV11Phase2ChangingGuard", "Changing\nSource Guard", assemblyPath, typeof(V11Phase2ChangingSourceGuardCommand).FullName));
            panel.AddItem(new PushButtonData("RwpV11Phase2Finalize", "Finalize\nPhase 2 QA", assemblyPath, typeof(V11Phase2FinalizeIsolationCommand).FullName));
            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            if (_updater != null && UpdaterRegistry.IsUpdaterRegistered(_updater.GetUpdaterId()))
            {
                UpdaterRegistry.UnregisterUpdater(_updater.GetUpdaterId());
            }
            return Result.Succeeded;
        }
    }
}
