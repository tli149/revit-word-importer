using Autodesk.Revit.UI;

namespace RevitWordImporter.Revit
{
    public sealed class V11Phase4QaApplication : IExternalApplication
    {
        public Result OnStartup(UIControlledApplication application)
        {
            // The current FrameReflowUpdater is owned by RwpApplication under
            // the product AddInId. The Phase 4 QA application must not register
            // a second geometry updater. Install-V11-Phase4-QA.ps1 points the
            // product manifest at this assembly and disables the Phase 2 QA
            // manifest before Revit starts.
            RibbonPanel panel = application.CreateRibbonPanel("RWP v1.1 Phase 4 QA [Updater r2]");
            string assemblyPath = typeof(V11Phase4QaApplication).Assembly.Location;
            panel.AddItem(new PushButtonData("RwpV11Phase4RefreshSelected", "Refresh\nSelected", assemblyPath, typeof(RefreshSelectedCommand).FullName));
            panel.AddItem(new PushButtonData("RwpV11Phase4RefreshAll", "Refresh All\nChanged", assemblyPath, typeof(RefreshAllChangedCommand).FullName));
            panel.AddItem(new PushButtonData("RwpV11Phase4Fixtures", "Run Planner\nFixtures", assemblyPath, typeof(V11Phase4RunPlannerFixturesCommand).FullName));
            panel.AddItem(new PushButtonData("RwpV11Phase4SourceFailures", "Run Source\nFailure Fixtures", assemblyPath, typeof(V11Phase4SourceFailureFixturesCommand).FullName));
            panel.AddItem(new PushButtonData("RwpV11Phase4Invalidations", "Run Invalidation\nFixtures", assemblyPath, typeof(V11Phase4InvalidationFixturesCommand).FullName));
            panel.AddItem(new PushButtonData("RwpV11Phase4EvidenceFailure", "Run Evidence\nFailure Fixture", assemblyPath, typeof(V11Phase4EvidenceFailureFixtureCommand).FullName));
            panel.AddItem(new PushButtonData("RwpV11Phase4Finalize", "Finalize\nPhase 4 QA", assemblyPath, typeof(V11Phase4FinalizeCommand).FullName));
            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication application) { return Result.Succeeded; }
    }
}
