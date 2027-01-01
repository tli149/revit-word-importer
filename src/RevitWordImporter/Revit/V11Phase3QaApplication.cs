using Autodesk.Revit.UI;

namespace RevitWordImporter.Revit
{
    public sealed class V11Phase3QaApplication : IExternalApplication
    {
        public Result OnStartup(UIControlledApplication application)
        {
            RibbonPanel panel = application.CreateRibbonPanel("RWP v1.1 Phase 3 QA");
            string assemblyPath = typeof(V11Phase3QaApplication).Assembly.Location;
            panel.AddItem(new PushButtonData("RwpV11Phase3ManageLinks", "Manage\nLinks", assemblyPath, typeof(ManageLinksCommand).FullName));
            panel.AddItem(new PushButtonData("RwpV11Phase3Fixtures", "Run State\nFixtures", assemblyPath, typeof(V11Phase3RunStateFixturesCommand).FullName));
            panel.AddItem(new PushButtonData("RwpV11Phase3Finalize", "Finalize\nPhase 3 QA", assemblyPath, typeof(V11Phase3FinalizeCommand).FullName));
            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            return Result.Succeeded;
        }
    }
}