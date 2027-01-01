using System;
using System.Collections.Generic;
using System.IO;
using Autodesk.Revit.DB;
using RevitWordImporter.Core;
using RevitWordImporter.Docx;

namespace RevitWordImporter.Revit
{
    internal sealed class LinkRenderPreparation
    {
        public ImportLinkRecord Link { get; set; }
        public IList<ManagedFrameRecord> Frames { get; set; }
        public RwpStylePreset Style { get; set; }
        public DocxSourceSnapshot Source { get; set; }
        public SourceAccessState SourceAccess { get; set; }
        public string SourceAccessDetail { get; set; }

        /// <summary>
        /// True when the source could be opened but not parsed. The access-state
        /// enum has no parse category, so an unparseable DOCX classifies as
        /// Unreadable; this flag carries the distinction for user-facing wording
        /// only. It is set from the exception type, never from message text.
        /// </summary>
        public bool SourceParseFailure { get; set; }
        public SourceFreshnessProjection Freshness { get; set; }
        public CompatibilityProjection Compatibility { get; set; }
        public AssignmentProjection Assignment { get; set; }
        public RefreshPlanDecision Decision { get; set; }
        public string LayoutInputSha256 { get; set; }
        public int OverflowParagraphCount { get; set; }
        public NativeLayoutRenderer Renderer { get; set; }
    }

    /// <summary>
    /// Computes refresh state without opening a Revit transaction. The caller
    /// owns every transaction and invokes the render-and-record entry only after a
    /// complete source snapshot and renderer validation have succeeded. Rendering
    /// and successful-render recording are owned by the entry in the baseline part.
    /// </summary>
    internal sealed partial class LinkRenderCore
    {
        // Extension point for QA builds; without an implementation, the call is compiled away.
        static partial void OnBeforeSourceRead(string sourcePath);

        internal static void RequireUnchanged(ImportLinkRecord link, DocxSourceSnapshot source)
        {
            if (!String.Equals(LinkModelPolicies.CanonicalSourcePath(link.SourcePath),
                LinkModelPolicies.CanonicalSourcePath(source.SourcePath), StringComparison.OrdinalIgnoreCase))
                throw new DocxSourceChangedException("The DOCX source changed during the update: " + source.SourcePath);
            new DocxImportService().RequireUnchanged(source);
        }

        public LinkRenderPreparation Prepare(Document document, ImportLinkRecord link)
        {
            if (document == null || link == null || link.LinkGuid == Guid.Empty)
            {
                throw new ArgumentException("A Revit document and saved RWP link are required.");
            }

            link.RequireResolved();
            IList<ManagedFrameRecord> frames = ManagedFrameRepository.GetManagedFramesForLink(document, link.SheetId, link.LinkGuid);
            ManagedFrameRepository.RequireIdentifiableFrameText(document, link.SheetId, frames);
            RwpStylePreset style = RwpStyleRepository.GetOrDefault(document, link);
            LinkRenderStateRecord state = LinkRenderStateRepository.Get(document, link.LinkGuid);
            DocxSourceSnapshot source;
            SourceAccessState access = SourceAccessState.Available;
            string accessDetail = "Stable source snapshot captured.";
            try
            {
                OnBeforeSourceRead(link.SourcePath);
                source = new DocxImportService().ReadSnapshot(link.SourcePath);
            }
            catch (Exception exception)
            {
                access = ClassifyAccess(exception);
                return new LinkRenderPreparation
                {
                    Link = link,
                    Frames = frames,
                    Style = style,
                    SourceAccess = access,
                    SourceAccessDetail = exception.Message,
                    SourceParseFailure = exception is InvalidDataException,
                    Freshness = LinkFreshnessPolicies.ProjectSourceFreshness(access, String.Empty, state == null ? String.Empty : state.LastRenderedSourceSha256),
                    Compatibility = ProjectCompatibility(state),
                    Assignment = LinkFreshnessPolicies.ProjectAssignment(frames.Count, state == null ? String.Empty : state.LastRenderedLayoutInputSha256, String.Empty),
                    Decision = LinkRefreshPlanner.Plan(access, SourceShaFreshnessState.NotBaselined, ProjectCompatibility(state).State, frames.Count == 0 ? AssignmentLayoutState.NoFrames : AssignmentLayoutState.NotBaselined),
                    LayoutInputSha256 = String.Empty
                };
            }

            IList<GeneratedTextNoteRecord> owned = frames.Count == 0
                ? null
                : GeneratedTextNoteMetadata.GetForLink(document, link.LinkGuid);
            string layoutInput = frames.Count == 0
                ? String.Empty
                : LayoutInputFingerprintService.Compute(document, link, frames, style, owned);
            SourceFreshnessProjection freshness = LinkFreshnessPolicies.ProjectSourceFreshness(
                access,
                source.SourceHash,
                state == null ? String.Empty : state.LastRenderedSourceSha256);
            CompatibilityProjection compatibility = ProjectCompatibility(state);
            AssignmentProjection assignment = LinkFreshnessPolicies.ProjectAssignment(
                frames.Count,
                state == null ? String.Empty : state.LastRenderedLayoutInputSha256,
                layoutInput);
            RefreshPlanDecision decision = LinkRefreshPlanner.Plan(access, freshness.State, compatibility.State, assignment.State);
            int overflowParagraphCount = decision.Action == RefreshPlanAction.Skip
                ? GeneratedTextNoteMetadata.GetOverflowParagraphCount(owned)
                : 0;
            NativeLayoutRenderer renderer = null;
            if (decision.Action == RefreshPlanAction.Render)
            {
                renderer = new NativeLayoutRenderer();
                renderer.Validate(document, link, frames, source.ReadResult, style);
            }

            return new LinkRenderPreparation
            {
                Link = link,
                Frames = frames,
                Style = style,
                Source = source,
                SourceAccess = access,
                SourceAccessDetail = accessDetail,
                Freshness = freshness,
                Compatibility = compatibility,
                Assignment = assignment,
                Decision = decision,
                LayoutInputSha256 = layoutInput,
                OverflowParagraphCount = overflowParagraphCount,
                Renderer = renderer
            };
        }

        /// <summary>
        private static CompatibilityProjection ProjectCompatibility(LinkRenderStateRecord state)
        {
            return LinkFreshnessPolicies.ProjectCompatibility(
                state == null ? String.Empty : state.RenderBaselineKind.ToString(),
                state == null ? String.Empty : state.LastRenderedParserVersion,
                state == null ? String.Empty : state.LastRenderedLayoutContractVersion,
                DocxImportService.ParserVersion,
                LinkRenderStateRepository.CurrentLayoutContractVersion);
        }

        internal static SourceAccessState ClassifyAccess(Exception exception)
        {
            if (exception is FileNotFoundException || exception is DirectoryNotFoundException)
            {
                return SourceAccessState.Missing;
            }
            if (exception is UnauthorizedAccessException)
            {
                return SourceAccessState.Unreadable;
            }
            if (exception is DocxSourceChangedException)
            {
                return SourceAccessState.Changing;
            }
            return SourceAccessState.Unreadable;
        }
    }
}
