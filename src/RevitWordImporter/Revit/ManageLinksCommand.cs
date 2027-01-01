using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitWordImporter.Core;

namespace RevitWordImporter.Revit
{
    internal sealed class ManageLinksRequest
    {
        public ManageLinksOperation Operation { get; set; }
        public Guid LinkGuid { get; set; }
        public Guid TargetLinkGuid { get; set; }
        public Guid FrameGuid { get; set; }
        public long SheetId { get; set; }
        public string SourcePath { get; set; }
        public string TargetPath { get; set; }
    }

    internal static class ManageLinksText
    {
        internal static string Completed(ManageLinksRequest request)
        {
            string sentence;
            switch (request.Operation)
            {
                case ManageLinksOperation.MoveFrame:
                    sentence = "Moved the frame to \"" + System.IO.Path.GetFileName(request.TargetPath) + "\".";
                    break;
                case ManageLinksOperation.DeleteLink:
                    sentence = "Deleted the link to \"" + System.IO.Path.GetFileName(request.SourcePath) + "\" and the text Word Importer placed for it. Its frames stay on the sheet and can be used for another Word file.";
                    break;
                case ManageLinksOperation.UseEmptyFrame:
                    sentence = "Added the empty frame to \"" + System.IO.Path.GetFileName(request.SourcePath) + "\".";
                    break;
                case ManageLinksOperation.UseOldFrame:
                    sentence = "Converted the old frame and added it to \"" + System.IO.Path.GetFileName(request.SourcePath) + "\".";
                    break;
                default:
                    sentence = "Converted the old frame. It can now be used for a Word file.";
                    break;
            }
            return sentence;
        }

        internal static string NotDone(ManageLinksOperation operation, bool discarded)
        {
            string sentence = operation == ManageLinksOperation.MoveFrame ? "The frame was not moved." :
                operation == ManageLinksOperation.DeleteLink ? "The link was not deleted." :
                operation == ManageLinksOperation.UseEmptyFrame ? "The empty frame was not used." :
                operation == ManageLinksOperation.UseOldFrame ? "The old frame was not used." : "The old frame was not converted.";
            return sentence + (discarded ? " Revit undid the change, so the model was not changed." : " Nothing was changed.");
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class ManageLinksCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uiDocument = commandData == null ? null : commandData.Application.ActiveUIDocument;
            Document document = uiDocument == null ? null : uiDocument.Document;
            if (document == null)
            {
                message = "Open a project, then use Manage Links.";
                return Result.Failed;
            }

            bool anyCommitted = false;
            try
            {
                // Return and reload behavior follows Design_r2 section 5.1.
                while (true)
                {
                    ManageLinksCatalog catalog;
                    string evidencePath;
                    try
                    {
                        catalog = ManageLinksCatalogService.Build(document);
                        evidencePath = ManageLinksCatalogService.Export(catalog);
                    }
                    catch (Exception exception)
                    {
                        return HandleReloadFailure(exception, anyCommitted, ref message);
                    }
                    ManageLinksRequest request;
                    using (ManageLinksDialog dialog = new ManageLinksDialog(document, catalog, evidencePath))
                    {
                        dialog.ShowDialog();
                        request = dialog.PendingRequest;
                    }
                    if (request == null)
                    {
                        return Result.Succeeded;
                    }

                    try
                    {
                        if (request.Operation == ManageLinksOperation.Update || request.Operation == ManageLinksOperation.UpdateChangedOnSheet)
                        {
                            RefreshBatch batch = Update(document, request, ref message);
                            if (batch == null) continue;
                            RefreshCompletion completion = RefreshSelectedCommand.RecordEvidenceAndDescribe(batch, request.Operation == ManageLinksOperation.UpdateChangedOnSheet);
                            if (completion.AnyCommitted)
                            {
                                anyCommitted = true;
                            }
                            if (completion.NotConfirmed)
                            {
                                return ShowNotConfirmedAndClose(completion.Details, ref message);
                            }
                            if (completion.ShowResult)
                            {
                                completion.Show();
                            }
                            else
                            {
                                ProductDialog.Show("Word Importer - Update", completion.FailureMessage, String.Empty, completion.Details);
                            }
                        }
                        else
                        {
                            if (!WorksharingSafetyGate.TryAllowMutation(document, request.Operation.ToString(), ref message, Mutation.Lifecycle, true))
                                continue;
                            if (request.LinkGuid != Guid.Empty && FindLink(document, request.LinkGuid) == null)
                            {
                                ShowMissingLink(request.SourcePath);
                                continue;
                            }
                            if (request.TargetLinkGuid != Guid.Empty && FindLink(document, request.TargetLinkGuid) == null)
                            {
                                ShowMissingLink(request.TargetPath);
                                continue;
                            }
                            if (request.FrameGuid != Guid.Empty &&
                                !ManagedFrameRepository.GetFrameAssetsForSheet(document, new ElementId(request.SheetId))
                                    .Any(item => item.Frame.FrameGuid == request.FrameGuid))
                            {
                                ShowMissingFrame(request.SourcePath);
                                continue;
                            }
                            LinkLifecycleResult result = ExecuteLifecycle(document, request);
                            anyCommitted = true;
                            ArtifactWriteResult evidence = LinkLifecycleEvidence.TryWrite(result);
                            ProductDialog.Show("Word Importer - Manage Links",
                                ManageLinksText.Completed(request), evidence.AfterCommitUserSentence, evidence.UserDetails);
                        }
                    }
                    catch (TransactionNotCommittedException exception)
                    {
                        if (request.Operation == ManageLinksOperation.Update ||
                            request.Operation == ManageLinksOperation.UpdateChangedOnSheet ||
                            !exception.ChangesDiscarded)
                        {
                            return ShowNotConfirmedAndClose(LinkStateText.ExceptionText(exception), ref message);
                        }
                        ProductDialog.Show("Word Importer - Manage Links", ManageLinksText.NotDone(request.Operation, true), String.Empty, LinkStateText.ExceptionText(exception));
                    }
                    catch (Autodesk.Revit.Exceptions.RegenerationFailedException exception)
                    {
                        return ShowNotConfirmedAndClose(
                            LinkStateText.ExceptionText(TransactionCommit.DescribeNotConfirmedAfterFailure(exception), exception),
                            ref message);
                    }
                    catch (Exception exception)
                    {
                        if (request.Operation == ManageLinksOperation.Update || request.Operation == ManageLinksOperation.UpdateChangedOnSheet)
                        {
                            return ShowNotConfirmedAndClose(LinkStateText.ExceptionText(exception), ref message);
                        }

                        // Lifecycle services return only after commit and use TransactionNotCommittedException when rollback is unconfirmed.
                        FrameProblemException problem = exception is LinkFramesUnresolvedException || exception is UnidentifiedFrameTextException
                            ? (FrameProblemException)exception : null;
                        ProductDialog.Show("Word Importer - Manage Links", ManageLinksText.NotDone(request.Operation, false),
                            problem == null ? String.Empty : problem.UserSentence, LinkStateText.ExceptionText(exception));
                    }
                }
            }
            catch (Exception exception)
            {
                return HandleReloadFailure(exception, anyCommitted, ref message);
            }
        }

        internal static RefreshBatch Update(Document document, ManageLinksRequest request, ref string message)
        {
            bool single = request.Operation == ManageLinksOperation.Update;
            Mutation mutation = single ? Mutation.Update : request.Operation == ManageLinksOperation.UpdateChangedOnSheet
                ? Mutation.UpdateSheet : Mutation.Unknown;
            string operation = single ? "RefreshSelected" : "RefreshAllChanged";
            if (!WorksharingSafetyGate.TryAllowMutation(document, operation, ref message, mutation, true)) return null;
            if (mutation == Mutation.Unknown) return null;

            ViewSheet sheet;
            IList<ImportLinkRecord> links;
            bool shared = document.IsWorkshared;
            try
            {
                var current = ManagedFrameRepository.GetImportLinks(document);
                ImportLinkRecord selected = current.FirstOrDefault(item => item.LinkGuid == request.LinkGuid);
                if (selected == null)
                {
                    if (shared) message = String.Empty;
                    ShowMissingLink(request.SourcePath);
                    return null;
                }
                if (shared && (selected.SheetId == null || selected.SheetId.Value != request.SheetId ||
                    !String.Equals(LinkModelPolicies.CanonicalSourcePath(selected.SourcePath), request.SourcePath, StringComparison.OrdinalIgnoreCase)))
                {
                    WorksharingSafetyGate.ShowBlock(LinkStateText.NoUpdate, ref message,
                        "Link " + request.LinkGuid.ToString("D") + " changed while Manage Links was open.");
                    return null;
                }
                ElementId sheetId = shared ? selected.SheetId : new ElementId(request.SheetId);
                sheet = document.GetElement(sheetId) as ViewSheet;
                links = single ? new List<ImportLinkRecord> { selected }
                    : (shared ? current : ManagedFrameRepository.GetImportLinks(document))
                        .Where(item => item.SheetId.Value == sheetId.Value).ToList();
            }
            catch (Exception exception)
            {
                // Preserve the command's standalone and fatal close paths.
                if (!shared || exception is Autodesk.Revit.Exceptions.RegenerationFailedException) throw;
                WorksharingSafetyGate.ShowBlock(LinkStateText.NoUpdate, ref message, LinkStateText.ExceptionText(exception));
                return null;
            }
            RefreshBatch batch = LinkRefreshService.Execute(document, sheet, links, operation, mutation);
            if (batch.BlockReason == null) return batch;
            WorksharingSafetyGate.ShowBlock(batch.BlockReason, ref message, batch.BlockDetails);
            return null;
        }

        private static ImportLinkRecord FindLink(Document document, Guid linkGuid)
        {
            return ManagedFrameRepository.GetImportLinks(document).FirstOrDefault(item => item.LinkGuid == linkGuid);
        }

        private static Result HandleReloadFailure(Exception exception, bool anyCommitted, ref string message)
        {
            // Design_r2 section 5.1 preserves earlier commits when a catalog reload fails.
            if (anyCommitted)
            {
                ProductDialog.Show("Word Importer - Manage Links", "Manage Links couldn't reload the links. Your earlier changes were kept.", String.Empty, LinkStateText.ExceptionText(exception));
                message = String.Empty;
                return Result.Succeeded;
            }

            message = "Manage Links couldn't read the links in this project. " + LinkStateText.ExceptionText(exception);
            return Result.Failed;
        }

        private static Result ShowNotConfirmedAndClose(string details, ref string message)
        {
            ProductDialog.Show("Word Importer - Manage Links",
                "Revit didn't confirm whether this change was saved. " + TransactionCommit.CheckTheModelBeforeContinuing,
                String.Empty,
                details);
            message = String.Empty;
            return Result.Succeeded;
        }

        private static void ShowMissingLink(string sourcePath)
        {
            ProductDialog.Show("Word Importer - Manage Links",
                "The link to \"" + System.IO.Path.GetFileName(sourcePath) + "\" no longer exists. Nothing was changed.",
                String.Empty,
                String.Empty);
        }

        private static void ShowMissingFrame(string sourcePath)
        {
            ProductDialog.Show("Word Importer - Manage Links",
                "The frame for \"" + System.IO.Path.GetFileName(sourcePath) + "\" no longer exists. Nothing was changed.",
                String.Empty,
                String.Empty);
        }

        private static LinkLifecycleResult ExecuteLifecycle(Document document, ManageLinksRequest request)
        {
            switch (request.Operation)
            {
                case ManageLinksOperation.MoveFrame: return LinkLifecycleService.ReassignFrame(document, request.FrameGuid, request.TargetLinkGuid);
                case ManageLinksOperation.DeleteLink: return LinkLifecycleService.DeleteLink(document, request.LinkGuid);
                case ManageLinksOperation.UseEmptyFrame: return LinkLifecycleService.AssignShell(document, request.FrameGuid, request.LinkGuid, false);
                case ManageLinksOperation.UseOldFrame: return LinkLifecycleService.AssignShell(document, request.FrameGuid, request.LinkGuid, true);
                case ManageLinksOperation.ConvertOldFrame: return LinkLifecycleService.CleanupLegacyToShell(document, request.FrameGuid);
                default: throw new InvalidOperationException("Unsupported Manage Links request.");
            }
        }
    }

    internal sealed class ManageLinksDialog : System.Windows.Forms.Form
    {
        private readonly Document _document;
        private readonly ManageLinksCatalog _catalog;
        private readonly string _evidencePath;
        private readonly System.Windows.Forms.ComboBox _sheetSelector;
        private readonly System.Windows.Forms.ComboBox _sourceSelector;
        private readonly DataGridView _sheetGrid;
        private readonly DataGridView _sourceGrid;
        private readonly TreeView _details;
        private readonly Label _sheetAssets;
        private readonly Label _status;
        private readonly TabControl _tabs;
        private readonly ToolTip _actionToolTip;
        private readonly Button _reassignButton;
        private readonly Button _assignButton;
        private readonly Button _cleanupButton;
        private readonly Button _assignLegacyButton;
        private readonly Button _deleteButton;
        private readonly Button _refreshSelectedButton;
        private readonly Button _refreshSheetButton;
        internal ManageLinksRequest PendingRequest { get; private set; }

        public ManageLinksDialog(Document document, ManageLinksCatalog catalog, string evidencePath)
        {
            _document = document;
            _catalog = catalog;
            _evidencePath = evidencePath;
            _actionToolTip = new ToolTip
            {
                ShowAlways = true,
                InitialDelay = 300,
                AutoPopDelay = 10000,
                ReshowDelay = 100
            };
            Text = "Word Importer - Manage Links";
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(1120, 680);
            Size = new Size(1320, 790);
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimizeBox = true;
            MaximizeBox = true;

            _status = new Label
            {
                AutoSize = false,
                Location = new System.Drawing.Point(12, 10),
                Size = new Size(1280, 28),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                Text = catalog.Banner,
                Visible = !catalog.MutationActionsEnabled,
                ForeColor = !catalog.MutationActionsEnabled ? System.Drawing.Color.DarkRed : System.Drawing.Color.DarkBlue
            };

            _tabs = new TabControl
            {
                Location = new System.Drawing.Point(12, !catalog.MutationActionsEnabled ? 42 : 10),
                Size = new Size(1280, 450),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            TabPage sheetTab = new TabPage("By Sheet");
            TabPage sourceTab = new TabPage("By Word File");
            _tabs.TabPages.Add(sheetTab);
            _tabs.TabPages.Add(sourceTab);
            _tabs.SelectedIndexChanged += delegate { ShowActiveTabDetails(); UpdateActionAvailability(); };

            Label sheetLabel = new Label { Text = "Sheet:", AutoSize = true, Anchor = AnchorStyles.Left };
            _sheetSelector = new System.Windows.Forms.ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Size = new Size(530, 24),
                Anchor = AnchorStyles.Left
            };
            _sheetSelector.SelectedIndexChanged += delegate { PopulateSheetAxis(); UpdateActionAvailability(); };
            _sheetAssets = new Label
            {
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Text = "Empty frames on this sheet: 0"
            };
            _sheetGrid = CreateLinkGrid(false);
            _sheetGrid.Dock = DockStyle.Fill;
            _sheetGrid.SelectionChanged += delegate { if (_tabs.SelectedIndex == 0) { ShowSelectedDetails(_sheetGrid); } UpdateActionAvailability(); };
            TableLayoutPanel sheetHeader = new TableLayoutPanel { Dock = DockStyle.Top, Height = 44, ColumnCount = 3, RowCount = 1, Padding = new Padding(8) };
            sheetHeader.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            sheetHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 540));
            sheetHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            sheetHeader.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            _sheetSelector.Width = 530;
            sheetHeader.Controls.Add(sheetLabel, 0, 0);
            sheetHeader.Controls.Add(_sheetSelector, 1, 0);
            sheetHeader.Controls.Add(_sheetAssets, 2, 0);
            sheetTab.Controls.Add(_sheetGrid);
            sheetTab.Controls.Add(sheetHeader);

            Label sourceLabel = new Label { Text = "Word file:", AutoSize = true, Anchor = AnchorStyles.Left };
            _sourceSelector = new System.Windows.Forms.ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Size = new Size(930, 24),
                Anchor = AnchorStyles.Left | AnchorStyles.Right
            };
            _sourceSelector.SelectedIndexChanged += delegate { PopulateSourceAxis(); UpdateActionAvailability(); };
            _sourceGrid = CreateLinkGrid(true);
            _sourceGrid.Dock = DockStyle.Fill;
            _sourceGrid.SelectionChanged += delegate { if (_tabs.SelectedIndex == 1) { ShowSelectedDetails(_sourceGrid); } UpdateActionAvailability(); };
            TableLayoutPanel sourceHeader = new TableLayoutPanel { Dock = DockStyle.Top, Height = 44, ColumnCount = 2, RowCount = 1, Padding = new Padding(8) };
            sourceHeader.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            sourceHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            sourceHeader.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            sourceHeader.Controls.Add(sourceLabel, 0, 0);
            sourceHeader.Controls.Add(_sourceSelector, 1, 0);
            sourceTab.Controls.Add(_sourceGrid);
            sourceTab.Controls.Add(sourceHeader);

            Label detailLabel = new Label
            {
                Text = "Details of the selected link:",
                AutoSize = true,
                Location = new System.Drawing.Point(12, 503),
                Anchor = AnchorStyles.Left | AnchorStyles.Top
            };
            _details = new TreeView
            {
                Location = new System.Drawing.Point(12, 526),
                Size = new Size(1280, 120),
                Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top | AnchorStyles.Bottom
            };

            FlowLayoutPanel actionBar = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                AutoScroll = false,
                Padding = new Padding(0),
                Margin = new Padding(0)
            };
            _refreshSelectedButton = ActionButton("Update", 80, QueueSelectedUpdate);
            _refreshSheetButton = ActionButton("Update Changed on Sheet", 165, QueueSheetUpdate);
            _reassignButton = ActionButton("Move Frame to Another Link", 205, ReassignSelectedFrame);
            _deleteButton = ActionButton("Delete Link", 100, DeleteSelectedLink);
            _assignButton = ActionButton("Use Empty Frame", 140, AssignShellToSelectedLink);
            _cleanupButton = ActionButton("Convert Old Frame", 140, CleanupSelectedLegacy);
            _assignLegacyButton = ActionButton("Use Old Frame", 120, AssignLegacyToSelectedLink);
            _cleanupButton.Visible = false;
            _assignLegacyButton.Visible = false;
            _actionToolTip.SetToolTip(_refreshSelectedButton, "Update the selected Word file if the file or its frames have changed.");
            _actionToolTip.SetToolTip(_refreshSheetButton, "Update every Word file on this sheet whose file or frames have changed.");
            _actionToolTip.SetToolTip(_reassignButton, "Move a frame of the selected link to another Word file on the same sheet. The text in the frame changes to the other file.");
            _actionToolTip.SetToolTip(_deleteButton, "Remove the selected link and the text Word Importer placed for it. Its frames stay on the sheet and can be used for another Word file.");
            _actionToolTip.SetToolTip(_assignButton, "Add an empty frame on this sheet to the selected link and fill it with text.");
            _actionToolTip.SetToolTip(_cleanupButton, "Turn a frame from Word Importer 1.0 into an empty frame without adding it to a link.");
            _actionToolTip.SetToolTip(_assignLegacyButton, "Turn a frame from Word Importer 1.0 into a frame of the selected link and fill it with text.");
            actionBar.Controls.Add(_refreshSelectedButton);
            actionBar.Controls.Add(_refreshSheetButton);
            actionBar.Controls.Add(_reassignButton);
            actionBar.Controls.Add(_assignButton);
            actionBar.Controls.Add(_deleteButton);
            actionBar.Controls.Add(_cleanupButton);
            actionBar.Controls.Add(_assignLegacyButton);
            if (!catalog.MutationActionsEnabled)
            {
                foreach (Button button in actionBar.Controls.OfType<Button>())
                    if (!catalog.UpdateActionsEnabled || (button != _refreshSelectedButton && button != _refreshSheetButton))
                        _actionToolTip.SetToolTip(button, catalog.IsWorkshared ? LinkStateText.WorksharedUnavailable : catalog.Banner);
            }
            Label frameActionHint = new Label
            {
                AutoSize = true,
                Text = !catalog.MutationActionsEnabled && catalog.IsWorkshared ? LinkStateText.WorksharedUnavailable :
                    "Moving frames and using empty or old frames are on the By Sheet tab.",
                Visible = !catalog.MutationActionsEnabled && catalog.IsWorkshared,
                Margin = new Padding(8, 9, 3, 3)
            };
            actionBar.Controls.Add(frameActionHint);
            Button export = new Button
            {
                Text = "Export Report",
                Size = new Size(125, 30),
                Anchor = AnchorStyles.Right | AnchorStyles.Bottom
            };
            export.Click += delegate
            {
                ManageLinksCatalogService.Export(_catalog);
                MessageBox.Show(this, "Saved the report to:\n" + _evidencePath, "Word Importer - Manage Links", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            _actionToolTip.SetToolTip(export, "Save a report of all links and frames to a file, for troubleshooting.");
            Button close = new Button
            {
                Text = "Close",
                DialogResult = DialogResult.OK,
                Size = new Size(90, 30),
                Anchor = AnchorStyles.Right | AnchorStyles.Bottom
            };

            FlowLayoutPanel rightButtons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, AutoSize = true, Padding = new Padding(4) };
            rightButtons.Controls.Add(close);
            rightButtons.Controls.Add(export);
            TableLayoutPanel bottom = new TableLayoutPanel { Location = new System.Drawing.Point(9, 654), Size = new Size(1280, 70), ColumnCount = 2, RowCount = 1 };
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bottom.Controls.Add(actionBar, 0, 0);
            bottom.Controls.Add(rightButtons, 1, 0);
            _cleanupButton.VisibleChanged += delegate { LayoutBottomArea(actionBar, bottom, rightButtons); };
            _assignLegacyButton.VisibleChanged += delegate { LayoutBottomArea(actionBar, bottom, rightButtons); };

            Controls.Add(_status);
            Controls.Add(_tabs);
            Controls.Add(detailLabel);
            Controls.Add(_details);
            Controls.Add(bottom);
            _tabs.SelectedIndexChanged += delegate
            {
                frameActionHint.Visible = !catalog.MutationActionsEnabled ? catalog.IsWorkshared : _tabs.SelectedIndex == 1;
                LayoutBottomArea(actionBar, bottom, rightButtons);
            };
            Resize += delegate { LayoutBottomArea(actionBar, bottom, rightButtons); };
            LayoutBottomArea(actionBar, bottom, rightButtons);
            AcceptButton = close;
            CancelButton = close;
            Shown += delegate { BeginInvoke(new MethodInvoker(ShowActiveTabDetails)); };

            foreach (ManageLinksSheetGroup sheet in catalog.Sheets)
            {
                _sheetSelector.Items.Add(new SheetChoice(sheet));
            }
            foreach (ManageLinksSourceGroup source in catalog.Sources)
            {
                _sourceSelector.Items.Add(new SourceChoice(source));
            }

            int activeIndex = catalog.Sheets.ToList().FindIndex(item => item.SheetId == catalog.ActiveSheetId);
            if (_sheetSelector.Items.Count > 0)
            {
                _sheetSelector.SelectedIndex = activeIndex >= 0 ? activeIndex : 0;
            }
            if (_sourceSelector.Items.Count > 0)
            {
                _sourceSelector.SelectedIndex = 0;
            }
            UpdateActionAvailability();
        }

        private Button ActionButton(string text, int width, MethodInvoker action)
        {
            Button button = new Button
            {
                Text = text,
                Enabled = false,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                MinimumSize = new Size(width, 30),
                Padding = new Padding(8, 0, 8, 0),
                Margin = new Padding(3)
            };
            _actionToolTip.SetToolTip(button, text);
            button.Click += delegate { action(); };
            return button;
        }

        private ManageLinksCatalogEntry SelectedLink()
        {
            DataGridView grid = _tabs.SelectedIndex == 0 ? _sheetGrid : _sourceGrid;
            DataGridViewRow row = grid.SelectedRows.Count > 0 ? grid.SelectedRows[0] : null;
            return row == null ? null : row.Tag as ManageLinksCatalogEntry;
        }

        private void UpdateActionAvailability()
        {
            ManageLinksCatalogEntry selected = SelectedLink();
            bool canUpdate = _catalog.UpdateActionsEnabled && selected != null &&
                (!selected.ResolutionUnavailable || selected.SheetId != ElementId.InvalidElementId.Value);
            bool enabled = _catalog.MutationActionsEnabled && canUpdate && !selected.ResolutionUnavailable;
            bool sheetTab = _tabs.SelectedIndex == 0;
            _refreshSelectedButton.Enabled = canUpdate;
            _refreshSheetButton.Enabled = canUpdate;
            _deleteButton.Enabled = enabled;
            ManageLinksSheetGroup sheet = selected == null ? null : _catalog.Sheets.FirstOrDefault(item => item.SheetId == selected.SheetId);
            bool frameActionsEnabled = enabled && sheetTab && sheet != null;
            _reassignButton.Enabled = frameActionsEnabled && selected.FrameCount > 0 && sheet.Links.Count > 1;
            _assignButton.Enabled = frameActionsEnabled && sheet.UnassignedShellCount > 0;
            _cleanupButton.Visible = sheetTab && sheet != null && sheet.LegacyCleanupRequiredCount > 0;
            _assignLegacyButton.Visible = _cleanupButton.Visible;
            _cleanupButton.Enabled = frameActionsEnabled && sheet.LegacyCleanupRequiredCount > 0;
            _assignLegacyButton.Enabled = frameActionsEnabled && sheet.LegacyCleanupRequiredCount > 0;
        }

        private void QueueSelectedUpdate()
        {
            ManageLinksCatalogEntry entry = SelectedLink();
            if (entry != null)
            {
                Queue(new ManageLinksRequest { Operation = ManageLinksOperation.Update, LinkGuid = entry.LinkGuid, SheetId = entry.SheetId, SourcePath = entry.SourcePath });
            }
        }

        private void QueueSheetUpdate()
        {
            ManageLinksCatalogEntry entry = SelectedLink();
            if (entry != null)
            {
                Queue(new ManageLinksRequest { Operation = ManageLinksOperation.UpdateChangedOnSheet, LinkGuid = entry.LinkGuid, SheetId = entry.SheetId, SourcePath = entry.SourcePath });
            }
        }

        private void Queue(ManageLinksRequest request)
        {
            PendingRequest = request;
            DialogResult = DialogResult.Retry;
            Close();
        }

        private void ReassignSelectedFrame()
        {
            ManageLinksCatalogEntry sourceEntry = SelectedLink();
            if (sourceEntry == null)
            {
                return;
            }
            IList<ManagedFrameAssetRecord> assets = ManagedFrameRepository.GetFrameAssetsForSheet(_document, new ElementId(sourceEntry.SheetId))
                .Where(item => item.Kind == ManagedFrameAssignmentKind.Assigned && item.LinkGuid == sourceEntry.LinkGuid).ToList();
            ManagedFrameAssetRecord asset;
            if (!FrameAssetSelectionService.TrySelect(_document, new ElementId(sourceEntry.SheetId), assets, "Word Importer - Choose a Frame to Move", "Move", out asset))
            {
                return;
            }
            ImportLinkRecord target;
            string failure;
            LinkSelectionOutcome selectionOutcome = LinkSelectionService.SelectForSheet(_document, new ElementId(sourceEntry.SheetId), "Move", "reassigning the selected frame", out target, out failure);
            if (selectionOutcome != LinkSelectionOutcome.Selected)
            {
                return;
            }
            if (target.LinkGuid == sourceEntry.LinkGuid)
            {
                MessageBox.Show(this, "Choose a different Word file. The frame already shows \"" + System.IO.Path.GetFileName(sourceEntry.SourcePath) + "\".", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            Queue(new ManageLinksRequest { Operation = ManageLinksOperation.MoveFrame, LinkGuid = sourceEntry.LinkGuid, TargetLinkGuid = target.LinkGuid, FrameGuid = asset.Frame.FrameGuid, SheetId = sourceEntry.SheetId, SourcePath = sourceEntry.SourcePath, TargetPath = target.SourcePath });
        }

        private void DeleteSelectedLink()
        {
            ManageLinksCatalogEntry link = SelectedLink();
            if (link == null)
            {
                return;
            }
            if (MessageBox.Show(this, "Delete the link to \"" + System.IO.Path.GetFileName(link.SourcePath) + "\" on sheet " + link.SheetNumber + "?\n\n" + LinkStateText.DeleteConfirmationText(link.GeneratedNoteCount, link.FrameCount) + " Other notes on the sheet are not changed.\n\n" + link.SourcePath, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            {
                return;
            }
            Queue(new ManageLinksRequest { Operation = ManageLinksOperation.DeleteLink, LinkGuid = link.LinkGuid, SheetId = link.SheetId, SourcePath = link.SourcePath });
        }

        private void AssignShellToSelectedLink()
        {
            ManageLinksCatalogEntry target = SelectedLink();
            if (target == null)
            {
                return;
            }
            IList<ManagedFrameAssetRecord> assets = ManagedFrameRepository.GetFrameAssetsForSheet(_document, new ElementId(target.SheetId))
                .Where(item => item.Kind == ManagedFrameAssignmentKind.UnassignedShell).ToList();
            ManagedFrameAssetRecord asset;
            if (!FrameAssetSelectionService.TrySelect(_document, new ElementId(target.SheetId), assets, "Word Importer - Choose an Empty Frame", "Use", out asset))
            {
                return;
            }
            Queue(new ManageLinksRequest { Operation = ManageLinksOperation.UseEmptyFrame, LinkGuid = target.LinkGuid, FrameGuid = asset.Frame.FrameGuid, SheetId = target.SheetId, SourcePath = target.SourcePath });
        }

        private void AssignLegacyToSelectedLink()
        {
            ManageLinksCatalogEntry target = SelectedLink();
            if (target == null)
            {
                return;
            }
            IList<ManagedFrameAssetRecord> assets = ManagedFrameRepository.GetFrameAssetsForSheet(_document, new ElementId(target.SheetId))
                .Where(item => item.Kind == ManagedFrameAssignmentKind.LegacyProbePresent).ToList();
            ManagedFrameAssetRecord asset;
            if (!FrameAssetSelectionService.TrySelect(_document, new ElementId(target.SheetId), assets, "Word Importer - Choose an Old Frame", "Use", out asset))
            {
                return;
            }
            Queue(new ManageLinksRequest { Operation = ManageLinksOperation.UseOldFrame, LinkGuid = target.LinkGuid, FrameGuid = asset.Frame.FrameGuid, SheetId = target.SheetId, SourcePath = target.SourcePath });
        }
        private void CleanupSelectedLegacy()
        {
            ManageLinksCatalogEntry entry = SelectedLink();
            if (entry == null)
            {
                return;
            }
            IList<ManagedFrameAssetRecord> assets = ManagedFrameRepository.GetFrameAssetsForSheet(_document, new ElementId(entry.SheetId))
                .Where(item => item.Kind == ManagedFrameAssignmentKind.LegacyProbePresent).ToList();
            ManagedFrameAssetRecord asset;
            if (!FrameAssetSelectionService.TrySelect(_document, new ElementId(entry.SheetId), assets, "Word Importer - Choose an Old Frame", "Convert", out asset))
            {
                return;
            }
            Queue(new ManageLinksRequest { Operation = ManageLinksOperation.ConvertOldFrame, LinkGuid = entry.LinkGuid, FrameGuid = asset.Frame.FrameGuid, SheetId = entry.SheetId, SourcePath = entry.SourcePath });
        }

        private void LayoutBottomArea(FlowLayoutPanel actionBar, TableLayoutPanel bottom, FlowLayoutPanel rightButtons)
        {
            bottom.Width = Math.Max(0, ClientSize.Width - 18);
            bottom.PerformLayout();
            int rightWidth = rightButtons.GetPreferredSize(Size.Empty).Width;
            int leftWidth = Math.Max(100, bottom.ClientSize.Width - rightWidth - 8);
            actionBar.Width = leftWidth;
            int actionHeight = actionBar.GetPreferredSize(new Size(leftWidth, 0)).Height;
            bottom.Height = Math.Max(38, actionHeight + 8);
            bottom.Location = new System.Drawing.Point(9, ClientSize.Height - bottom.Height - 10);
            _details.Height = Math.Max(0, bottom.Top - _details.Top - 8);
            bottom.PerformLayout();
        }

        private static string DisplayPresetName(ManageLinksCatalogEntry link)
        {
            if (link.PresetReadError == null)
            {
                return link.PresetName;
            }
            string error = LinkStateText.ExceptionText(link.PresetReadError);
            return String.IsNullOrEmpty(error) ? "Unavailable" : "Unavailable - " + error;
        }

        private static DataGridView CreateLinkGrid(bool byWordFile)
        {
            DataGridView grid = new DataGridView
            {
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToOrderColumns = true,
                MultiSelect = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoGenerateColumns = false,
                RowHeadersVisible = false,
                AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize
            };
            AddColumn(grid, byWordFile ? "Sheet" : "File", byWordFile ? 100 : 255);
            AddColumn(grid, "Status", 260);
            AddColumn(grid, "Frames", 70).AutoSizeMode = DataGridViewAutoSizeColumnMode.ColumnHeader;
            AddColumn(grid, "Style", 110);
            AddColumn(grid, "Last updated", 110);
            return grid;
        }

        private static DataGridViewTextBoxColumn AddColumn(DataGridView grid, string name, int width)
        {
            DataGridViewTextBoxColumn column = new DataGridViewTextBoxColumn { HeaderText = name, Width = width, SortMode = DataGridViewColumnSortMode.Automatic };
            grid.Columns.Add(column);
            return column;
        }

        private void PopulateSheetAxis()
        {
            SheetChoice choice = _sheetSelector.SelectedItem as SheetChoice;
            if (choice == null)
            {
                return;
            }
            PopulateGrid(_sheetGrid, choice.Group.Links);
            _sheetAssets.Text = "Empty frames on this sheet: " + choice.Group.UnassignedShellCount +
                (choice.Group.LegacyCleanupRequiredCount > 0 ? "; old version 1.0 frames: " + choice.Group.LegacyCleanupRequiredCount : String.Empty);
            if (_tabs.SelectedIndex == 0)
            {
                ShowSelectedDetails(_sheetGrid);
            }
        }

        private void PopulateSourceAxis()
        {
            SourceChoice choice = _sourceSelector.SelectedItem as SourceChoice;
            if (choice == null)
            {
                return;
            }
            PopulateGrid(_sourceGrid, choice.Group.Links);
            if (_tabs.SelectedIndex == 1)
            {
                ShowSelectedDetails(_sourceGrid);
            }
        }

        private static void PopulateGrid(DataGridView grid, IEnumerable<ManageLinksCatalogEntry> links)
        {
            grid.Rows.Clear();
            foreach (ManageLinksCatalogEntry link in links)
            {
                bool byWordFile = grid.Columns[0].HeaderText == "Sheet";
                int index = grid.Rows.Add(
                    byWordFile ? link.SheetNumber : Path.GetFileName(link.SourcePath),
                    link.ResolutionUnavailable ? "Unavailable" : LinkStateText.Status(link.SourceAccess, link.SourceFreshness.State, link.Compatibility.State, link.Assignment.State, link.OverflowParagraphCount),
                    link.ResolutionUnavailable ? "Unavailable" : (object)link.FrameCount,
                    link.ResolutionUnavailable ? "Unavailable" : DisplayPresetName(link),
                    LinkStateText.ManageLinksLastUpdated(link.LastSuccessfulRenderUtc, DateTime.Now));
                grid.Rows[index].Tag = link;
                grid.Rows[index].Cells[0].ToolTipText = link.SourcePath;
            }
            if (grid.Rows.Count > 0)
            {
                grid.Rows[0].Selected = true;
            }
        }

        private void ShowSelectedDetails(DataGridView grid)
        {
            DataGridViewRow selectedRow = grid.SelectedRows.Count > 0
                ? grid.SelectedRows[0]
                : (grid.Rows.Count > 0 ? grid.Rows[0] : null);
            if (selectedRow == null)
            {
                _details.Nodes.Clear();
                return;
            }
            ManageLinksCatalogEntry link = selectedRow.Tag as ManageLinksCatalogEntry;
            if (link == null)
            {
                _details.Nodes.Clear();
                return;
            }

            _details.Nodes.Clear();
            TreeNode root = new TreeNode(Path.GetFileName(link.SourcePath));
            if (!String.IsNullOrEmpty(link.FrameProblemSentence)) root.Nodes.Add(link.FrameProblemSentence);
            if (link.OverflowParagraphCount > 0)
            {
                root.Nodes.Add(LinkStateText.Overflow(link.OverflowParagraphCount));
            }
            root.Nodes.Add("Word file: " + link.SourcePath);
            string accessDetail = LinkStateText.ExceptionText(link.SourceAccessDetail);
            root.Nodes.Add("File access: " + link.SourceAccess + (String.IsNullOrEmpty(accessDetail) ? String.Empty : " - " + accessDetail));
            root.Nodes.Add("Changes since the last update (SHA-256): " + link.SourceFreshness.DisplayName + " - " + link.SourceFreshness.Reason);
            root.Nodes.Add("Drawing rules: " + link.Compatibility.State + " - " + link.Compatibility.Reason);
            string assignmentReason = LinkStateText.ExceptionText(link.Assignment.Reason);
            root.Nodes.Add("Frames and layout: " + (link.ResolutionUnavailable ? "Unavailable" : link.Assignment.State.ToString()) + (String.IsNullOrEmpty(assignmentReason) ? String.Empty : " - " + assignmentReason));
            if (!_catalog.IsWorkshared)
            {
                string lastRefreshResult = LinkStateText.ExceptionText(link.LastRefreshResult);
                string lastRefreshCheck = link.LastRefreshCheckUtc;
                if (!String.IsNullOrEmpty(lastRefreshResult))
                {
                    lastRefreshCheck += (String.IsNullOrEmpty(lastRefreshCheck) ? String.Empty : " / ") + lastRefreshResult;
                }
                root.Nodes.Add("Last update check: " + lastRefreshCheck);
            }
            root.Nodes.Add("Last successful update: " + link.LastSuccessfulRenderUtc);
            root.Nodes.Add("Style: " + DisplayPresetName(link));
            root.Nodes.Add("Frames: " + (link.ResolutionUnavailable ? "Unavailable" : link.FrameCount.ToString()));
            root.Nodes.Add("Word Importer text notes: " + link.GeneratedNoteCount);
            root.Nodes.Add("Link ID: " + link.LinkGuid.ToString("D"));
            int frameCount = link.Frames.Count;
            int frameNumber = 0;
            foreach (ManageLinksFrameEntry frame in link.Frames.OrderBy(item => item.FlowOrder).ThenBy(item => item.FrameGuid))
            {
                frameNumber++;
                TreeNode frameNode = new TreeNode(frame.DraftingViewName + " (frame " + frameNumber + " of " + frameCount + ")");
                frameNode.Nodes.Add("Frame ID: " + frame.FrameGuid.ToString("D"));
                frameNode.Nodes.Add("Order: " + frame.FlowOrder);
                frameNode.Nodes.Add("Bounds: " + frame.Bounds);
                frameNode.Nodes.Add("Text notes: " + frame.GeneratedNoteCount);
                root.Nodes.Add(frameNode);
            }
            _details.Nodes.Add(root);
            root.Expand();
        }

        private void ShowActiveTabDetails()
        {
            ShowSelectedDetails(_tabs.SelectedIndex == 1 ? _sourceGrid : _sheetGrid);
        }

        private sealed class SheetChoice
        {
            public SheetChoice(ManageLinksSheetGroup group) { Group = group; }
            public ManageLinksSheetGroup Group { get; private set; }
            public override string ToString() { return LinkStateText.SheetChoiceEntry(Group.SheetNumber, Group.SheetName, Group.Links.Count); }
        }

        private sealed class SourceChoice
        {
            public SourceChoice(ManageLinksSourceGroup group) { Group = group; }
            public ManageLinksSourceGroup Group { get; private set; }
            public override string ToString() { return LinkStateText.SourceChoiceEntry(Group.SourcePath, Group.SheetCount); }
        }
    }
}
