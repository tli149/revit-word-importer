using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace RevitWordImporter.Revit
{
    [Transaction(TransactionMode.Manual)]
    public sealed class V11Phase2CaptureBaselineCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uiDocument = commandData.Application.ActiveUIDocument;
            Document document = uiDocument == null ? null : uiDocument.Document;
            ViewSheet sheet = document == null ? null : document.ActiveView as ViewSheet;
            if (sheet == null)
            {
                message = "Open the two-link Phase 2 QA sheet before capturing the protected baseline.";
                return Result.Failed;
            }

            if (ManagedFrameRepository.GetImportLinksForSheet(document, sheet.Id).Count < 2)
            {
                message = "Phase 2 isolation validation requires at least two links on the active sheet.";
                return Result.Failed;
            }

            ImportLinkRecord protectedLink;
            string failure;
            LinkSelectionOutcome selectionOutcome = LinkSelectionService.SelectForSheet(document, sheet.Id, "Protect B", "capturing the protected link baseline", out protectedLink, out failure);
            if (selectionOutcome != LinkSelectionOutcome.Selected)
            {
                message = failure;
                return selectionOutcome == LinkSelectionOutcome.Cancelled ? Result.Cancelled : Result.Failed;
            }

            try
            {
                string path = Phase2IsolationEvidenceService.CaptureBaseline(document, protectedLink);
                TaskDialog.Show(
                    "RWP v1.1 Phase 2 QA",
                    "Protected baseline captured for '" + System.IO.Path.GetFileName(protectedLink.SourcePath) + "'.\n\nEvidence: " + path);
                return Result.Succeeded;
            }
            catch (Exception exception)
            {
                message = "Could not capture the Phase 2 isolation baseline. " + exception.Message;
                return Result.Failed;
            }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class V11Phase2VerifyIsolationCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uiDocument = commandData.Application.ActiveUIDocument;
            Document document = uiDocument == null ? null : uiDocument.Document;
            if (document == null)
            {
                message = "Open the Phase 2 QA project before verifying isolation.";
                return Result.Failed;
            }

            string operation;
            using (Phase2OperationDialog dialog = new Phase2OperationDialog())
            {
                if (dialog.ShowDialog() != DialogResult.OK)
                {
                    return Result.Cancelled;
                }
                operation = dialog.Operation;
            }

            try
            {
                Phase2IsolationCheck check = Phase2IsolationEvidenceService.Verify(document, operation);
                bool pass = check.ByteIdentical && check.SourceStateConsistent;
                TaskDialog.Show(
                    "RWP v1.1 Phase 2 QA",
                    (pass ? "PASS" : "FAIL") + " — " + operation + "\n" +
                    "Protected B byte-identical: " + check.ByteIdentical + "\n" +
                    "Protected B source state consistent: " + check.SourceStateConsistent + "\n" +
                    "Before SHA-256: " + check.BeforeSha256 + "\n" +
                    "After SHA-256: " + check.AfterSha256);
                if (!pass)
                {
                    message = "The protected link changed or its persisted source state is inconsistent after " + operation + ".";
                    return Result.Failed;
                }
                return Result.Succeeded;
            }
            catch (Exception exception)
            {
                message = "Could not verify Phase 2 isolation. " + exception.Message;
                return Result.Failed;
            }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class V11Phase2FinalizeIsolationCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uiDocument = commandData.Application.ActiveUIDocument;
            Document document = uiDocument == null ? null : uiDocument.Document;
            ViewSheet sheet = document == null ? null : document.ActiveView as ViewSheet;
            if (sheet == null)
            {
                message = "Open the Phase 2 QA sheet before finalizing isolation evidence.";
                return Result.Failed;
            }

            try
            {
                string json = Phase2IsolationEvidenceService.Finalize(document, sheet.Id);
                bool pass = json.Contains("\"result\": \"PASS\"");
                string path = Phase1ArtifactWriter.GetPath("RWP_V11_Phase2_LinkIsolation.last.json");
                TaskDialog.Show("RWP v1.1 Phase 2 QA", (pass ? "PASS" : "FAIL") + "\n\nEvidence: " + path);
                if (!pass)
                {
                    message = "One or more required Phase 2 isolation checks are missing or failed. See " + path;
                    return Result.Failed;
                }
                return Result.Succeeded;
            }
            catch (Exception exception)
            {
                message = "Could not finalize Phase 2 isolation evidence. " + exception.Message;
                return Result.Failed;
            }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class V11Phase2ChangingSourceGuardCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uiDocument = commandData.Application.ActiveUIDocument;
            Document document = uiDocument == null ? null : uiDocument.Document;
            ViewSheet sheet = document == null ? null : document.ActiveView as ViewSheet;
            if (sheet == null)
            {
                message = "Open the Phase 2 QA sheet before running the changing-source guard.";
                return Result.Failed;
            }

            ImportLinkRecord link;
            string failure;
            LinkSelectionOutcome selectionOutcome = LinkSelectionService.SelectForSheet(document, sheet.Id, "Guard A", "testing changing-source rejection", out link, out failure);
            if (selectionOutcome != LinkSelectionOutcome.Selected)
            {
                message = failure;
                return selectionOutcome == LinkSelectionOutcome.Cancelled ? Result.Cancelled : Result.Failed;
            }

            try
            {
                string json = Phase2IsolationEvidenceService.RunChangingSourceGuard(document, link);
                bool pass = json.Contains("\"result\": \"PASS\"");
                TaskDialog.Show("RWP v1.1 Phase 2 QA", (pass ? "PASS" : "FAIL") + " — changing-during-read no-commit guard");
                if (!pass)
                {
                    message = "The changing-source guard did not reject the read or authoritative link state changed.";
                    return Result.Failed;
                }
                return Result.Succeeded;
            }
            catch (Exception exception)
            {
                message = "Could not run the Phase 2 changing-source guard. " + exception.Message;
                return Result.Failed;
            }
        }
    }

    internal sealed class Phase2OperationDialog : System.Windows.Forms.Form
    {
        private readonly System.Windows.Forms.ComboBox _operations;

        public Phase2OperationDialog()
        {
            Text = "Record Protected-Link Isolation";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = false;
            MaximizeBox = false;
            ClientSize = new System.Drawing.Size(420, 125);

            System.Windows.Forms.Label label = new System.Windows.Forms.Label { Text = "Operation completed on Link A:", Location = new System.Drawing.Point(12, 14), AutoSize = true };
            _operations = new System.Windows.Forms.ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new System.Drawing.Point(12, 38),
                Size = new System.Drawing.Size(396, 24)
            };
            _operations.Items.AddRange(new object[] { "Render A", "Edit Style A", "Drag A", "Undo A", "Redo A" });
            _operations.SelectedIndex = 0;
            System.Windows.Forms.Button record = new System.Windows.Forms.Button { Text = "Verify", Location = new System.Drawing.Point(252, 82), DialogResult = DialogResult.OK };
            System.Windows.Forms.Button cancel = new System.Windows.Forms.Button { Text = "Cancel", Location = new System.Drawing.Point(333, 82), DialogResult = DialogResult.Cancel };
            Controls.Add(label);
            Controls.Add(_operations);
            Controls.Add(record);
            Controls.Add(cancel);
            AcceptButton = record;
            CancelButton = cancel;
        }

        public string Operation { get { return _operations.SelectedItem as string; } }
    }
}
