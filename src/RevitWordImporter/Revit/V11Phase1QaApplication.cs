using Autodesk.Revit.UI;

namespace RevitWordImporter.Revit
{
    /// <summary>
    /// Dedicated QA surface. This intentionally coexists with the v1 product
    /// ribbon and does not register product updaters or replace product UI.
    /// </summary>
    public sealed class V11Phase1QaApplication : IExternalApplication
    {
        public Result OnStartup(UIControlledApplication application)
        {
            RibbonPanel panel = application.CreateRibbonPanel("RWP v1.1 Phase 1 QA");
            string assemblyPath = typeof(V11Phase1QaApplication).Assembly.Location;
            panel.AddItem(new PushButtonData(
                "RwpV11Phase1QaImport",
                "QA Import\nDOCX",
                assemblyPath,
                typeof(ImportDocxCommand).FullName));
            panel.AddItem(new PushButtonData(
                "RwpV11Phase1QaPlaceFrame",
                "QA Place\nFrame",
                assemblyPath,
                typeof(PlaceManagedFrameCommand).FullName));
            panel.AddSeparator();
            panel.AddItem(new PushButtonData(
                "RwpV11Phase1LinkModelQa",
                "Run Link\nModel QA",
                assemblyPath,
                typeof(V11Phase1ValidationCommand).FullName));
            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            return Result.Succeeded;
        }
    }
}
