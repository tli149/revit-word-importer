#if RWP_B04_PROBE
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace RevitWordImporter.Revit
{
    /// <summary>
    /// B-04 reproduction probe. READ-ONLY: it opens no transaction and mutates
    /// nothing. It exists to answer one question — does the refresh-check audit
    /// record written by a Blocked Refresh Selected survive the command's
    /// Result.Failed return? No product code is modified for this investigation;
    /// the whole file is excluded from any build without RWP_B04_PROBE.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class B04ProbeCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uiDocument = commandData == null ? null : commandData.Application.ActiveUIDocument;
            Document document = uiDocument == null ? null : uiDocument.Document;
            if (document == null)
            {
                message = "Open the disposable B-04 model before probing.";
                return Result.Failed;
            }
            if (document.IsWorkshared)
            {
                message = "The B-04 probe is blocked in workshared documents. Use a copied, disposable, non-workshared model.";
                TaskDialog.Show("RWP B-04 Probe", message);
                return Result.Cancelled;
            }

            ViewSheet sheet = document.ActiveView as ViewSheet;
            if (sheet == null)
            {
                message = "Open the sheet that carries the link under investigation.";
                return Result.Failed;
            }

            ImportLinkRecord link;
            string selectionFailure;
            LinkSelectionOutcome selectionOutcome = LinkSelectionService.SelectForSheet(document, sheet.Id, "B-04 Probe", "probing refresh audit state", out link, out selectionFailure);
            if (selectionOutcome != LinkSelectionOutcome.Selected)
            {
                message = selectionFailure;
                return selectionOutcome == LinkSelectionOutcome.Cancelled
                    ? Result.Cancelled
                    : Result.Failed;
            }

            string step;
            if (!TrySelectStep(out step))
            {
                return Result.Cancelled;
            }

            LinkRenderStateRecord state = LinkRenderStateRepository.Get(document, link.LinkGuid);
            int frames = ManagedFrameRepository.GetManagedFramesForLink(document, link.SheetId, link.LinkGuid).Count;
            int notes = GeneratedTextNoteMetadata.GetForLink(document, link.LinkGuid).Count;

            // Internal-read witness: the product command writes this batch file
            // itself, and file I/O is not transactional, so it survives whatever
            // Revit does to the model. It proves the command classified the link
            // and therefore reached RecordRefreshCheck.
            string batchPath = Phase1ArtifactWriter.GetPath("RWP_V11_Phase4_RefreshBatch.last.json");
            string batchStamp = "(absent)";
            string batchResultCode = "(absent)";
            if (File.Exists(batchPath))
            {
                batchStamp = File.GetLastWriteTimeUtc(batchPath).ToString("o", CultureInfo.InvariantCulture);
                batchResultCode = ExtractFirst(File.ReadAllText(batchPath), "\"resultCode\": \"");
            }

            string auditTicks = state == null ? "(no state)" : state.LastRefreshCheckUtcTicks.ToString(CultureInfo.InvariantCulture);
            string auditUtc = "(none)";
            if (state != null && state.LastRefreshCheckUtcTicks > 0L)
            {
                auditUtc = new DateTime(state.LastRefreshCheckUtcTicks, DateTimeKind.Utc).ToString("o", CultureInfo.InvariantCulture);
            }

            StringBuilder json = new StringBuilder();
            json.AppendLine("{");
            json.AppendLine("  \"contract\": \"RWP v1.1 B-04 refresh-audit reproduction probe\",");
            json.AppendLine("  \"executedUtc\": \"" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + "\",");
            json.AppendLine("  \"result\": \"RECORDED\",");
            json.AppendLine("  \"step\": \"" + Escape(step) + "\",");
            json.AppendLine("  \"linkGuid\": \"" + link.LinkGuid.ToString("D") + "\",");
            json.AppendLine("  \"sourcePath\": \"" + Escape(link.SourcePath) + "\",");
            json.AppendLine("  \"sourceExistsNow\": " + File.Exists(link.SourcePath).ToString().ToLowerInvariant() + ",");
            json.AppendLine("  \"auditLastRefreshCheckUtcTicks\": \"" + Escape(auditTicks) + "\",");
            json.AppendLine("  \"auditLastRefreshCheckUtc\": \"" + Escape(auditUtc) + "\",");
            json.AppendLine("  \"auditLastRefreshResultCode\": \"" + Escape(state == null ? "(no state)" : state.LastRefreshResultCode) + "\",");
            json.AppendLine("  \"renderBaselineKind\": \"" + Escape(state == null ? "(no state)" : state.RenderBaselineKind.ToString()) + "\",");
            json.AppendLine("  \"lastRenderedSourceSha256\": \"" + Escape(state == null ? String.Empty : state.LastRenderedSourceSha256) + "\",");
            json.AppendLine("  \"lastRenderedLayoutInputSha256\": \"" + Escape(state == null ? String.Empty : state.LastRenderedLayoutInputSha256) + "\",");
            json.AppendLine("  \"lastSuccessfulRenderUtcTicks\": \"" + Escape(state == null ? "0" : state.LastSuccessfulRenderUtcTicks.ToString(CultureInfo.InvariantCulture)) + "\",");
            json.AppendLine("  \"framesForLink\": " + frames + ",");
            json.AppendLine("  \"generatedNotesForLink\": " + notes + ",");
            json.AppendLine("  \"refreshBatchFileUtc\": \"" + Escape(batchStamp) + "\",");
            json.AppendLine("  \"refreshBatchResultCode\": \"" + Escape(batchResultCode) + "\"");
            json.AppendLine("}");

            string path = Phase1ArtifactWriter.Write("RWP_V11_B04_Probe.last.json", json.ToString());
            AppendLog(
                "{\"kind\":\"probe\"" +
                ",\"utc\":\"" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + "\"" +
                ",\"step\":\"" + Escape(step) + "\"" +
                ",\"linkGuid\":\"" + link.LinkGuid.ToString("D") + "\"" +
                ",\"sourceExistsNow\":" + File.Exists(link.SourcePath).ToString().ToLowerInvariant() +
                ",\"auditLastRefreshCheckUtcTicks\":\"" + Escape(auditTicks) + "\"" +
                ",\"auditLastRefreshCheckUtc\":\"" + Escape(auditUtc) + "\"" +
                ",\"auditLastRefreshResultCode\":\"" + Escape(state == null ? "(no state)" : state.LastRefreshResultCode) + "\"" +
                ",\"renderBaselineKind\":\"" + Escape(state == null ? "(no state)" : state.RenderBaselineKind.ToString()) + "\"" +
                ",\"lastRenderedLayoutInputSha256\":\"" + Escape(state == null ? String.Empty : state.LastRenderedLayoutInputSha256) + "\"" +
                ",\"framesForLink\":" + frames +
                ",\"generatedNotesForLink\":" + notes +
                ",\"refreshBatchFileUtc\":\"" + Escape(batchStamp) + "\"" +
                ",\"refreshBatchResultCode\":\"" + Escape(batchResultCode) + "\"" +
                "}");

            TaskDialog.Show(
                "RWP B-04 Probe",
                "Step: " + step +
                "\n\nAudit result code: " + (state == null ? "(no state)" : state.LastRefreshResultCode) +
                "\nAudit check timestamp: " + auditUtc +
                "\n\nBaseline kind: " + (state == null ? "(no state)" : state.RenderBaselineKind.ToString()) +
                "\nFrames: " + frames + "; generated notes: " + notes +
                "\n\nRefresh batch file written: " + batchStamp +
                "\nRefresh batch result code: " + batchResultCode +
                "\n\nEvidence: " + path);
            return Result.Succeeded;
        }

        private static bool TrySelectStep(out string step)
        {
            step = String.Empty;
            TaskDialog dialog = new TaskDialog("RWP B-04 Probe");
            dialog.MainInstruction = "Which point in the B-04 procedure is this reading?";
            dialog.MainContent = "The probe is read-only. It opens no transaction and changes nothing in the model.";
            dialog.AllowCancellation = true;
            dialog.CommonButtons = TaskDialogCommonButtons.Cancel;
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Baseline", "Source intact, before anything is broken.");
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "After breaking the source", "Source made Missing; Refresh not yet run.");
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink3, "After Refresh Selected returned Failed", "The deciding reading.");
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink4, "After recovering the source", "Source restored; optional closing reading.");
            TaskDialogResult choice = dialog.Show();
            switch (choice)
            {
                case TaskDialogResult.CommandLink1: step = "Baseline"; return true;
                case TaskDialogResult.CommandLink2: step = "AfterBreakingSource"; return true;
                case TaskDialogResult.CommandLink3: step = "AfterRefreshFailed"; return true;
                case TaskDialogResult.CommandLink4: step = "AfterRecovery"; return true;
                default: return false;
            }
        }

        private static string ExtractFirst(string content, string marker)
        {
            int start = content.IndexOf(marker, StringComparison.Ordinal);
            if (start < 0)
            {
                return "(not found)";
            }

            start += marker.Length;
            int end = content.IndexOf('"', start);
            return end < 0 ? "(not found)" : content.Substring(start, end - start);
        }

        private static void AppendLog(string compactJsonLine)
        {
            string path = Phase1ArtifactWriter.GetPath("RWP_V11_B04_Probe.log.jsonl");
            File.AppendAllText(path, compactJsonLine + Environment.NewLine, new UTF8Encoding(false));
        }

        private static string Escape(string value)
        {
            return (value ?? String.Empty)
                .Replace("\\", "\\\\")
                .Replace("\"", "\\\"")
                .Replace("\r", "\\r")
                .Replace("\n", "\\n");
        }
    }

    /// <summary>
    /// Probe ribbon host. Registers no updater: the installer points the product
    /// manifest at this same assembly, so RwpApplication owns the single geometry
    /// trigger and Refresh Selected under test is the shipped product command.
    /// </summary>
    public sealed class B04ProbeQaApplication : IExternalApplication
    {
        public Result OnStartup(UIControlledApplication application)
        {
            RibbonPanel panel = application.CreateRibbonPanel("RWP B-04 Probe [read-only]");
            string assemblyPath = typeof(B04ProbeQaApplication).Assembly.Location;
            panel.AddItem(new PushButtonData(
                "RwpB04Probe",
                "B-04\nProbe",
                assemblyPath,
                typeof(B04ProbeCommand).FullName));
            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            return Result.Succeeded;
        }
    }
}
#endif
