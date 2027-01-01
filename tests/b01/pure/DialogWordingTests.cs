using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Autodesk.Revit.UI;

namespace RwpB01EvidenceTests
{
    internal static class DialogWordingTests
    {
        private const string MainTextForbiddenPattern =
            @"[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}|[0-9A-Fa-f]{64}|Phase|RWP|PASS|\bQA\b|P5-UI|\.last\.";

        private const string DetailVerdictPattern = @"\b(?:PASS|FAIL)\b";

        public static void AllRecordedDialogsFollowR3()
        {
            IList<TaskDialogRecord> dialogs = TaskDialog.ShownDialogsForTests;
            Program.Assert(dialogs.Count > 0, "No TaskDialog was recorded during the pure test run.");

            int checkedDialogs = 0;
            List<string> failures = new List<string>();
            foreach (TaskDialogRecord dialog in dialogs)
            {
                // CR-V11-008 D11 freezes the worksharing gate text until WPE.
                if (dialog.Title == "Word Importer - Worksharing Safety Gate")
                {
                    continue;
                }

                checkedDialogs++;
                CheckField(failures, dialog.Title, "Title", dialog.Title, MainTextForbiddenPattern);
                CheckField(failures, dialog.Title, "MainInstruction", dialog.MainInstruction, MainTextForbiddenPattern);
                CheckField(failures, dialog.Title, "MainContent", dialog.MainContent, MainTextForbiddenPattern);
                CheckField(failures, dialog.Title, "ExpandedContent", dialog.ExpandedContent, DetailVerdictPattern);
            }

            Console.WriteLine("DIALOGS checked={0}", checkedDialogs);
            Program.Assert(checkedDialogs > 0, "No product dialog remained after skipping the safety gate dialogs.");
            Program.Assert(failures.Count == 0, String.Join(Environment.NewLine, failures.ToArray()));
        }

        private static void CheckField(
            IList<string> failures,
            string title,
            string fieldName,
            string text,
            string forbiddenPattern)
        {
            if (String.IsNullOrEmpty(text))
            {
                return;
            }

            Match match = Regex.Match(text, forbiddenPattern);
            if (match.Success)
            {
                failures.Add(String.Format(
                    "Dialog '{0}' has forbidden text in {1}: '{2}'",
                    title,
                    fieldName,
                    match.Value));
            }
        }
    }
}
