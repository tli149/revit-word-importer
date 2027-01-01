using System;
using Autodesk.Revit.UI;

namespace RevitWordImporter.Revit
{
    /// <summary>
    /// Shows the product's Revit dialogs. Revit prefixes the add-in name to a TaskDialog title by default,
    /// and the product titles already carry the full approved text, so the automatic prefix is turned off here.
    /// </summary>
    internal static class ProductDialog
    {
        internal static void Show(string title, string mainInstruction)
        {
            TaskDialog dialog = new TaskDialog(title);
            dialog.MainInstruction = mainInstruction;
            dialog.TitleAutoPrefix = false;
            dialog.Show();
        }

        internal static void Show(string title, string result, string nextStep, string details)
        {
            TaskDialog dialog = new TaskDialog(title);
            dialog.MainInstruction = result;
            dialog.MainContent = String.IsNullOrEmpty(nextStep) ? String.Empty : nextStep;
            dialog.ExpandedContent = String.IsNullOrEmpty(details) ? String.Empty : details;
            dialog.TitleAutoPrefix = false;
            dialog.Show();
        }
    }
}
