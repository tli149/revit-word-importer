using Autodesk.Revit.UI;

namespace RevitWordImporter.Revit
{
    public sealed class V11FinalQaApplication : IExternalApplication
    {
        public Result OnStartup(UIControlledApplication application)
        {
            RibbonPanel panel = application.CreateRibbonPanel("RWP v1.1 Final QA");
            string assemblyPath = typeof(V11FinalQaApplication).Assembly.Location;
            panel.AddItem(new PushButtonData(
                "RwpV11FinalManageLinks",
                "Open Manage\nLinks",
                assemblyPath,
                typeof(ManageLinksCommand).FullName));
            panel.AddItem(new PushButtonData(
                "RwpV11FinalBenchmark",
                "Run Layout\nBenchmark",
                assemblyPath,
                typeof(LayoutBenchmarkCommand).FullName));
            panel.AddItem(new PushButtonData(
                "RwpV11FinalAcceptance",
                "Finalize\nv1.1 QA",
                assemblyPath,
                typeof(V11FinalAcceptanceCommand).FullName));
            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            return Result.Succeeded;
        }
    }
}
