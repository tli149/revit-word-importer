using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;

namespace RevitWordImporter.Revit
{
    public sealed class RwpApplication : IExternalApplication
    {
        private FrameReflowUpdater _detailItemUpdater;
        private OperationEvidenceSession _operationEvidenceSession;
        private readonly IDictionary<int, Document> _documentsClosing =
            new Dictionary<int, Document>();
        private bool _eventsSubscribed;
        private bool _updaterOwned;

        public Result OnStartup(UIControlledApplication application)
        {
            if (WorksharingBuildInfo.PairQaMutationsEnabled)
            {
                ProductDialog.Show(
                    "Word Importer",
                    "This Word Importer installation contains a test build and can't be loaded. Reinstall Word Importer.");
                return Result.Failed;
            }

            try
            {
                _operationEvidenceSession = new OperationEvidenceSession();
                _eventsSubscribed = true;
                application.ControlledApplication.DocumentChanged += OnDocumentChanged;
                application.ControlledApplication.DocumentClosing += OnDocumentClosing;
                application.ControlledApplication.DocumentClosed += OnDocumentClosed;
                application.ControlledApplication.DocumentReloadingLatest += OnCentralUpdateStarted;
                application.ControlledApplication.DocumentReloadedLatest += OnCentralUpdateEnded;
                application.ControlledApplication.DocumentSynchronizingWithCentral += OnCentralUpdateStarted;
                application.ControlledApplication.DocumentSynchronizedWithCentral += OnCentralUpdateEnded;

                _detailItemUpdater = new FrameReflowUpdater(
                    application.ActiveAddInId,
                    _operationEvidenceSession);
                if (!UpdaterRegistry.IsUpdaterRegistered(_detailItemUpdater.GetUpdaterId()))
                {
                    UpdaterRegistry.RegisterUpdater(_detailItemUpdater, true);
                    _updaterOwned = true;
                    UpdaterRegistry.AddTrigger(
                        _detailItemUpdater.GetUpdaterId(),
                        new ElementClassFilter(typeof(FamilyInstance)),
                        Element.GetChangeTypeGeometry());
                }

                string assemblyPath = typeof(RwpApplication).Assembly.Location;
                PushButtonData[] placeButtons = new PushButtonData[]
                {
                    new PushButtonData("RwpImportDocx", "Link\nWord File", assemblyPath, typeof(ImportDocxCommand).FullName)
                    {
                        ToolTip = "Link a Word file (.docx) to the active sheet. Nothing is placed yet. Use Place Text Frame next.",
                        LongDescription = "The link remembers the Word file and the sheet. Update the sheet later when the Word file changes."
                    },
                    new PushButtonData("RwpPlaceDraftingViewFrame", "Place\nText Frame", assemblyPath, typeof(PlaceManagedFrameCommand).FullName)
                    {
                        ToolTip = "Place a text frame on the active sheet and fill it with the text of a linked Word file.",
                        LongDescription = "If the text does not fit, place another frame. The text continues into it."
                    }
                };
                PushButtonData[] updateButtons = new PushButtonData[]
                {
                    new PushButtonData("RwpRefreshSelected", "Update\nWord Text", assemblyPath, typeof(RefreshSelectedCommand).FullName)
                    {
                        ToolTip = "Choose one linked Word file on the active sheet and update its text if the file or its frames have changed.",
                        LongDescription = "Nothing is redrawn when nothing has changed. If the text on the sheet still looks wrong, use Rebuild Word Text."
                    },
                    new PushButtonData("RwpRefreshAllChanged", "Update Changed\non Sheet", assemblyPath, typeof(RefreshAllChangedCommand).FullName)
                    {
                        ToolTip = "Update every linked Word file on the active sheet whose file or frames have changed.",
                        LongDescription = "Nothing is redrawn when nothing has changed. If the text on the sheet still looks wrong, use Rebuild Word Text."
                    }
                };
                PushButtonData[] updateSlideOut = new PushButtonData[]
                {
                    new PushButtonData("RwpRenderLinkedDocx", "Rebuild\nWord Text", assemblyPath, typeof(RenderLinkedDocxCommand).FullName)
                    {
                        ToolTip = "Redraw the text of one linked Word file even if nothing has changed.",
                        LongDescription = "Use this when the text on the sheet looks wrong but Update says nothing has changed, for example after the text was edited or deleted by hand, or on a computer with different fonts."
                    }
                };
                PushButtonData[] manageButtons = new PushButtonData[]
                {
                    new PushButtonData("RwpEditStyle", "Text\nStyle", assemblyPath, typeof(EditStyleCommand).FullName)
                    {
                        ToolTip = "Change the font, size and spacing used for one linked Word file, then redraw its text."
                    },
                    new PushButtonData("RwpManageLinks", "Manage\nLinks", assemblyPath, typeof(ManageLinksCommand).FullName)
                    {
                        ToolTip = "See every linked Word file, its status and its frames. Update, move frames or delete links."
                    }
                };
                PushButtonData[] manageSlideOut = new PushButtonData[]
                {
                    new PushButtonData("RwpManageFrames", "Frame\nReport", assemblyPath, typeof(ManageFramesCommand).FullName)
                    {
                        ToolTip = "Show a technical report of all text frames, for troubleshooting. Changes nothing.",
                        LongDescription = "Also available in workshared projects."
                    }
                };

                string tabName = "Word Importer";
                bool useFallback = false;
                try
                {
                    application.CreateRibbonTab(tabName);
                }
                catch (Autodesk.Revit.Exceptions.ArgumentException)
                {
                    // Revit throws when another add-in has already created this tab.
                }
                catch (Autodesk.Revit.Exceptions.InvalidOperationException)
                {
                    // Revit allows only 20 custom tabs, so use the Add-Ins tab as the fallback.
                    useFallback = true;
                }

                if (useFallback)
                {
                    RibbonPanel panel = application.CreateRibbonPanel("Word Importer");
                    for (int i = 0; i < placeButtons.Length; i++)
                    {
                        panel.AddItem(placeButtons[i]);
                    }
                    panel.AddSeparator();
                    for (int i = 0; i < updateButtons.Length; i++)
                    {
                        panel.AddItem(updateButtons[i]);
                    }
                    panel.AddSeparator();
                    for (int i = 0; i < manageButtons.Length; i++)
                    {
                        panel.AddItem(manageButtons[i]);
                    }
                    panel.AddSlideOut();
                    for (int i = 0; i < updateSlideOut.Length; i++)
                    {
                        panel.AddItem(updateSlideOut[i]);
                    }
                    for (int i = 0; i < manageSlideOut.Length; i++)
                    {
                        panel.AddItem(manageSlideOut[i]);
                    }
                }
                else
                {
                    RibbonPanel placePanel = application.CreateRibbonPanel(tabName, "Place");
                    for (int i = 0; i < placeButtons.Length; i++)
                    {
                        placePanel.AddItem(placeButtons[i]);
                    }

                    RibbonPanel updatePanel = application.CreateRibbonPanel(tabName, "Update");
                    for (int i = 0; i < updateButtons.Length; i++)
                    {
                        updatePanel.AddItem(updateButtons[i]);
                    }
                    updatePanel.AddSlideOut();
                    for (int i = 0; i < updateSlideOut.Length; i++)
                    {
                        updatePanel.AddItem(updateSlideOut[i]);
                    }

                    RibbonPanel managePanel = application.CreateRibbonPanel(tabName, "Manage");
                    for (int i = 0; i < manageButtons.Length; i++)
                    {
                        managePanel.AddItem(manageButtons[i]);
                    }
                    managePanel.AddSlideOut();
                    for (int i = 0; i < manageSlideOut.Length; i++)
                    {
                        managePanel.AddItem(manageSlideOut[i]);
                    }
                }
                return Result.Succeeded;
            }
            catch
            {
                UnsubscribeEvents(application);
                ShutdownEvidenceSession();
                UnregisterOwnedUpdater();
                return Result.Failed;
            }
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            UnsubscribeEvents(application);
            ShutdownEvidenceSession();
            UnregisterOwnedUpdater();
            return Result.Succeeded;
        }

        private void OnDocumentChanged(object sender, DocumentChangedEventArgs args)
        {
            try
            {
                if (_operationEvidenceSession != null)
                {
                    _operationEvidenceSession.OnDocumentChanged(args);
                }
            }
            catch
            {
                InvalidateEvidenceWindows("DOCUMENT_CHANGED_CALLBACK_FAILURE");
            }
        }

        private void OnDocumentClosing(object sender, DocumentClosingEventArgs args)
        {
            try
            {
                if (_operationEvidenceSession != null && args != null)
                {
                    Document closingDocument = args.Document;
                    _documentsClosing[args.DocumentId] = closingDocument;
                    _operationEvidenceSession.OnDocumentClosing(closingDocument);
                }
            }
            catch
            {
                InvalidateEvidenceWindows("DOCUMENT_CLOSING_CALLBACK_FAILURE");
            }
        }

        private void OnDocumentClosed(object sender, DocumentClosedEventArgs args)
        {
            try
            {
                if (_operationEvidenceSession != null && args != null)
                {
                    Document document;
                    if (_documentsClosing.TryGetValue(args.DocumentId, out document))
                    {
                        _documentsClosing.Remove(args.DocumentId);
                        _operationEvidenceSession.OnDocumentClosed(document, args.Status);
                    }
                }
            }
            catch
            {
                InvalidateEvidenceWindows("DOCUMENT_CLOSED_CALLBACK_FAILURE");
            }
        }

        private void OnCentralUpdateStarted(object sender, RevitAPIPreDocEventArgs args)
        {
            if (_operationEvidenceSession != null) _operationEvidenceSession.CentralUpdateStarted();
        }

        private void OnCentralUpdateEnded(object sender, RevitAPIPostDocEventArgs args)
        {
            if (_operationEvidenceSession != null) _operationEvidenceSession.CentralUpdateEnded();
        }

        private void InvalidateEvidenceWindows(string reason)
        {
            try
            {
                if (_operationEvidenceSession != null)
                {
                    _operationEvidenceSession.InvalidateAllWindows(reason);
                }
            }
            catch
            {
                // Evidence callback failure is itself fail-closed and must not
                // escape into Revit's event dispatcher.
            }
        }

        private void UnsubscribeEvents(UIControlledApplication application)
        {
            if (!_eventsSubscribed || application == null)
            {
                return;
            }

            try { application.ControlledApplication.DocumentChanged -= OnDocumentChanged; }
            catch { }
            try { application.ControlledApplication.DocumentClosing -= OnDocumentClosing; }
            catch { }
            try { application.ControlledApplication.DocumentClosed -= OnDocumentClosed; }
            catch { }
            try { application.ControlledApplication.DocumentReloadingLatest -= OnCentralUpdateStarted; }
            catch { }
            try { application.ControlledApplication.DocumentReloadedLatest -= OnCentralUpdateEnded; }
            catch { }
            try { application.ControlledApplication.DocumentSynchronizingWithCentral -= OnCentralUpdateStarted; }
            catch { }
            try { application.ControlledApplication.DocumentSynchronizedWithCentral -= OnCentralUpdateEnded; }
            catch { }
            _eventsSubscribed = false;
            _documentsClosing.Clear();
        }

        private void ShutdownEvidenceSession()
        {
            if (_operationEvidenceSession == null)
            {
                return;
            }

            try
            {
                _operationEvidenceSession.OnShutdown();
            }
            catch
            {
                // Shutdown evidence is best effort and must not block Revit.
            }
            finally
            {
                _operationEvidenceSession = null;
            }
        }

        private void UnregisterOwnedUpdater()
        {
            if (!_updaterOwned || _detailItemUpdater == null)
            {
                return;
            }

            try
            {
                if (UpdaterRegistry.IsUpdaterRegistered(_detailItemUpdater.GetUpdaterId()))
                {
                    UpdaterRegistry.UnregisterUpdater(_detailItemUpdater.GetUpdaterId());
                }
            }
            catch
            {
                // Startup/shutdown cleanup must not escape the Revit host.
            }
            finally
            {
                _updaterOwned = false;
                _detailItemUpdater = null;
            }
        }
    }
}
