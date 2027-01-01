using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;

namespace RevitWordImporter.Revit
{
    /// <summary>
    /// Durable identity and ownership data for one RWP frame. All ElementIds
    /// belong to the same Revit project document.
    /// </summary>
    internal sealed class ManagedFrameRecord
    {
        public Guid FrameGuid { get; set; }
        public ElementId FrameId { get; set; }
        public ElementId TextNoteId { get; set; }
        public ElementId DraftingViewId { get; set; }
        public ElementId ViewportId { get; set; }
        public int FlowOrder { get; set; }
        public int RequiredViewScale { get; set; }
        internal ElementId StoredTextNoteId { get; set; }
        internal bool PrimaryAmbiguous { get; set; }
    }

    internal abstract class FrameProblemException : InvalidOperationException
    {
        protected FrameProblemException(string message, string userSentence) : base(message)
        {
            UserSentence = userSentence;
        }

        internal string UserSentence { get; private set; }
    }

    internal sealed class UnidentifiedFrameTextException : FrameProblemException
    {
        internal UnidentifiedFrameTextException(string sheetNumber)
            : base("The registered frame contains an existing TextNote without generated-note metadata.",
                LinkStateText.UnidentifiedFrameText(sheetNumber))
        {
        }
    }

    internal sealed class ImportLinkRecord
    {
        internal const string DuplicateLink = "More than one storage element has the same RWP link identity.";
        public Guid LinkGuid { get; set; }
        public string SourcePath { get; set; }
        public string SourceHash { get; set; }
        public ElementId SheetId { get; set; }
        public string ParserVersion { get; set; }
        public long LastRefreshUtcTicks { get; set; }
        public bool HasLinkIndex { get; set; }
        public bool LinkIndexResolved { get; set; }
        public string LinkResolutionError { get; set; }
        public IList<string> FrameUniqueIds { get; set; }
        public string TextTypeUniqueId { get; set; }
        public string SheetUniqueId { get; set; }
        internal bool WasLoaded { get; set; }
        internal string StyleResolutionError { get; set; }
        internal ElementId EffectiveTextTypeId { get; set; }

        internal void RequireResolved()
        {
            if (LinkResolutionError != null || (HasLinkIndex && !LinkIndexResolved))
                throw new LinkFramesUnresolvedException(LinkResolutionError);
            if (StyleResolutionError != null) throw new InvalidOperationException(StyleResolutionError);
        }
    }

    internal enum ManagedFrameAssignmentKind
    {
        Assigned = 0,
        UnassignedShell = 1,
        LegacyProbePresent = 2
    }

    internal sealed class ManagedFrameAssetRecord
    {
        public ManagedFrameRecord Frame { get; set; }
        public ManagedFrameAssignmentKind Kind { get; set; }
        public Guid LinkGuid { get; set; }
    }

    internal enum RenderBaselineKind
    {
        NewUnrendered = 0,
        LegacyUnknown = 1,
        Successful = 2,
        InvalidatedNoFrames = 3
    }

    internal sealed class LinkRenderStateRecord
    {
        public int StateVersion { get; set; }
        public RenderBaselineKind RenderBaselineKind { get; set; }
        public string LastRenderedSourceSha256 { get; set; }
        public string LastRenderedParserVersion { get; set; }
        public string LastRenderedLayoutContractVersion { get; set; }
        public string LastRenderedLayoutInputSha256 { get; set; }
        public long LastSuccessfulRenderUtcTicks { get; set; }
        public long LastRefreshCheckUtcTicks { get; set; }
        public string LastRefreshResultCode { get; set; }
    }
}
