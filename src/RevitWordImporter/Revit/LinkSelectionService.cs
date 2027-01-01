using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Autodesk.Revit.DB;
using RevitWordImporter.Core;

namespace RevitWordImporter.Revit
{
    internal enum LinkSelectionOutcome
    {
        Selected,
        Cancelled,
        // NotSelected covers both no link on the sheet and OK pressed with nothing selected.
        NotSelected
    }

    internal static class LinkSelectionService
    {
        public static LinkSelectionOutcome SelectForSheet(Document document, ElementId sheetId, out ImportLinkRecord selected, out string failure)
        {
            return SelectForSheet(document, sheetId, "Place", "placing an RWP frame", out selected, out failure);
        }

        public static LinkSelectionOutcome SelectForSheet(
            Document document,
            ElementId sheetId,
            string actionLabel,
            string operationDescription,
            out ImportLinkRecord selected,
            out string failure)
        {
            selected = null;
            failure = String.Empty;
            IList<ImportLinkRecord> links = ManagedFrameRepository.GetImportLinksForSheet(document, sheetId);
            LinkSelectionKind kind = LinkModelPolicies.ClassifySelectionCount(links.Count);
            if (kind == LinkSelectionKind.None)
            {
                failure = "Import at least one DOCX link on the active sheet before " + operationDescription + ".";
                return LinkSelectionOutcome.NotSelected;
            }

            if (kind == LinkSelectionKind.Automatic)
            {
                selected = links[0];
                return LinkSelectionOutcome.Selected;
            }

            using (System.Windows.Forms.Form form = new System.Windows.Forms.Form())
            using (ListBox list = new ListBox())
            using (Button ok = new Button())
            using (Button cancel = new Button())
            {
                form.Text = "Word Importer - Choose a Linked Word File";
                form.StartPosition = FormStartPosition.CenterParent;
                form.MinimizeBox = false;
                form.MaximizeBox = false;
                form.FormBorderStyle = FormBorderStyle.FixedDialog;
                form.ClientSize = new Size(680, 340);
                list.Location = new System.Drawing.Point(12, 12);
                list.Size = new Size(656, 278);
                list.DisplayMember = "Display";
                foreach (ImportLinkRecord link in links.OrderBy(item => item.SourcePath, StringComparer.OrdinalIgnoreCase))
                {
                    list.Items.Add(new LinkChoice(link));
                }

                list.SelectedIndex = 0;
                ok.Text = actionLabel;
                ok.Location = new System.Drawing.Point(496, 302);
                ok.DialogResult = DialogResult.OK;
                cancel.Text = "Cancel";
                cancel.Location = new System.Drawing.Point(590, 302);
                cancel.DialogResult = DialogResult.Cancel;
                form.Controls.Add(list);
                form.Controls.Add(ok);
                form.Controls.Add(cancel);
                form.AcceptButton = ok;
                form.CancelButton = cancel;
                if (form.ShowDialog() != DialogResult.OK)
                {
                    failure = "Link selection was cancelled.";
                    return LinkSelectionOutcome.Cancelled;
                }

                LinkChoice choice = list.SelectedItem as LinkChoice;
                selected = choice == null ? null : choice.Link;
                return selected == null ? LinkSelectionOutcome.NotSelected : LinkSelectionOutcome.Selected;
            }
        }

        private sealed class LinkChoice
        {
            public LinkChoice(ImportLinkRecord link)
            {
                Link = link;
                Display = LinkStateText.FileListEntry(System.IO.Path.GetFileName(link.SourcePath), link.SourcePath);
            }

            public ImportLinkRecord Link { get; private set; }
            public string Display { get; private set; }
        }
    }
}
