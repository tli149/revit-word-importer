using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using RevitWordImporter.Core;
using RevitWordImporter.Docx;

namespace RevitWordImporter.Revit
{
    internal sealed partial class LinkRenderCore
    {
        // Settle geometry once after every render so the fingerprint describes what Revit
        // commits; without this, a layout change can leave the viewport outline unsettled and
        // make the next Refresh render once with LayoutChanged. The callback runs afterward.
        internal static NativeLayoutResult RenderAndRecordInOpenTransaction(
            Document document,
            ImportLinkRecord link,
            IList<ManagedFrameRecord> frames,
            DocxSourceSnapshot source,
            RwpStylePreset style,
            NativeLayoutRenderer renderer,
            Action beforeRecord)
        {
            NativeLayoutResult layout = renderer.Render(document, link, frames, source.ReadResult, style);
            document.Regenerate();
            if (beforeRecord != null)
            {
                beforeRecord();
            }
            RecordSuccessfulRender(document, link, frames, style, source.SourceHash);
            return layout;
        }

        public NativeLayoutResult RenderAndRecordInOpenTransaction(
            Document document,
            LinkRenderPreparation preparation,
            Action beforeRecord)
        {
            if (document == null || preparation == null || preparation.Decision == null || preparation.Decision.Action != RefreshPlanAction.Render)
            {
                throw new ArgumentException("A render preparation is required.");
            }
            if (!document.IsModifiable)
            {
                throw new InvalidOperationException("LinkRenderCore requires the external-command wrapper to open the Revit transaction.");
            }
            if (preparation.Source == null)
            {
                throw new ArgumentException("A render preparation is required.");
            }

            return RenderAndRecordInOpenTransaction(
                document,
                preparation.Link,
                preparation.Frames,
                preparation.Source,
                preparation.Style,
                preparation.Renderer,
                beforeRecord);
        }

        // Keep successful-render bookkeeping in one owner; this separate part lets
        // the pure harness compile the real entry while callers choose its transaction boundary.
        private static void RecordSuccessfulRender(
            Document document,
            ImportLinkRecord link,
            IList<ManagedFrameRecord> frames,
            RwpStylePreset style,
            string sourceHash)
        {
            link.SourceHash = sourceHash;
            link.ParserVersion = DocxImportService.ParserVersion;
            link.LastRefreshUtcTicks = DateTime.UtcNow.Ticks;
            ManagedFrameRepository.UpsertImportLink(document, link);
            ManagedFrameRepository.SaveLinkIndexIfChanged(document, link, frames, style == null ? ElementId.InvalidElementId : style.TextTypeId);
            LinkRenderStateRepository.MarkSuccessful(
                document,
                link,
                LayoutInputFingerprintService.Compute(document, link, frames, style));
        }
    }
}
