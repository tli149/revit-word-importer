using Autodesk.Revit.UI;

namespace RevitWordImporter.Revit
{
    public sealed class V11Phase5QaApplication : IExternalApplication
    {
        public Result OnStartup(UIControlledApplication application)
        {
            RibbonPanel panel = application.CreateRibbonPanel("RWP v1.1 Phase 5 QA [Lifecycle r4]");
            string assemblyPath = typeof(V11Phase5QaApplication).Assembly.Location;
            panel.AddItem(new PushButtonData("RwpV11Phase5Manage", "Open Manage\nLinks", assemblyPath, typeof(ManageLinksCommand).FullName));
            panel.AddItem(new PushButtonData("RwpV11Phase5PreDelete", "Run Pre-Delete\nSafety Fixtures", assemblyPath, typeof(V11Phase5PreDeleteFixturesCommand).FullName));
            panel.AddItem(new PushButtonData("RwpV11Phase5ShellSafety", "Run Shell\nSafety Fixtures", assemblyPath, typeof(V11Phase5ShellSafetyFixturesCommand).FullName));
            panel.AddItem(new PushButtonData("RwpV11Phase5Finalize", "Finalize\nPhase 5 QA", assemblyPath, typeof(V11Phase5FinalizeCommand).FullName));
            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication application) { return Result.Succeeded; }
    }
}
