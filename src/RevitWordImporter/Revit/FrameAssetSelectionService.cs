using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Autodesk.Revit.DB;

namespace RevitWordImporter.Revit
{
    internal static class FrameAssetSelectionService
    {
        public static bool TrySelect(
            Document document,
            ElementId sheetId,
            IEnumerable<ManagedFrameAssetRecord> candidates,
            string title,
            string actionLabel,
            out ManagedFrameAssetRecord selected)
        {
            selected = null;
            IList<ManagedFrameAssetRecord> items = (candidates ?? Enumerable.Empty<ManagedFrameAssetRecord>())
                .OrderBy(item => item.Frame.FlowOrder).ThenBy(item => item.Frame.FrameGuid).ToList();
            if (items.Count == 0)
            {
                MessageBox.Show("There are no frames on this sheet that can be used for this.", title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }
            if (items.Count == 1)
            {
                selected = items[0];
                return true;
            }

            using (System.Windows.Forms.Form form = new System.Windows.Forms.Form())
            using (ListBox list = new ListBox())
            using (Button ok = new Button())
            using (Button cancel = new Button())
            {
                form.Text = title;
                form.StartPosition = FormStartPosition.CenterParent;
                form.FormBorderStyle = FormBorderStyle.FixedDialog;
                form.MinimizeBox = false;
                form.MaximizeBox = false;
                form.ClientSize = new Size(680, 340);
                list.Location = new System.Drawing.Point(12, 12);
                list.Size = new Size(656, 278);
                for (int index = 0; index < items.Count; index++)
                {
                    list.Items.Add(new AssetChoice(document, sheetId, items[index], index + 1));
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
                    return false;
                }
                AssetChoice choice = list.SelectedItem as AssetChoice;
                selected = choice == null ? null : choice.Asset;
                return selected != null;
            }
        }

        private sealed class AssetChoice
        {
            public AssetChoice(Document document, ElementId sheetId, ManagedFrameAssetRecord asset, int frameNumber)
            {
                Asset = asset;
                Autodesk.Revit.DB.View drafting = document.GetElement(asset.Frame.DraftingViewId) as Autodesk.Revit.DB.View;
                string sourceFileName = String.Empty;
                if (asset.Kind == ManagedFrameAssignmentKind.Assigned)
                {
                    ImportLinkRecord link = ManagedFrameRepository.GetImportLinksForSheet(document, sheetId)
                        .FirstOrDefault(item => item.LinkGuid == asset.LinkGuid);
                    sourceFileName = link == null ? String.Empty : System.IO.Path.GetFileName(link.SourcePath);
                }
                Display = LinkStateText.FrameSelectionEntry(drafting == null ? "missing view" : drafting.Name, asset.Kind, frameNumber, sourceFileName);
            }
            public ManagedFrameAssetRecord Asset { get; private set; }
            public string Display { get; private set; }
            public override string ToString() { return Display; }
        }
    }
}
