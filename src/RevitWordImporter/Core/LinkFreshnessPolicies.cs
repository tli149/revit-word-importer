using System;

namespace RevitWordImporter.Core
{
    internal enum SourceAccessState
    {
        Available,
        Missing,
        Changing,
        Unreadable
    }

    internal enum SourceShaFreshnessState
    {
        NotBaselined,
        Unchanged,
        Changed
    }

    internal enum RenderCompatibilityState
    {
        Unrendered,
        UnknownMigration,
        Compatible,
        ContractChanged
    }

    internal enum AssignmentLayoutState
    {
        NoFrames,
        NotBaselined,
        Current,
        LayoutChanged
    }

    internal sealed class SourceFreshnessProjection
    {
        public bool Evaluated { get; set; }
        public SourceShaFreshnessState State { get; set; }
        public string DisplayName { get; set; }
        public string Reason { get; set; }
    }

    internal sealed class CompatibilityProjection
    {
        public RenderCompatibilityState State { get; set; }
        public string Reason { get; set; }
    }

    internal sealed class AssignmentProjection
    {
        public AssignmentLayoutState State { get; set; }
        public string Reason { get; set; }
    }

    internal static class LinkFreshnessPolicies
    {
        public static SourceFreshnessProjection ProjectSourceFreshness(
            SourceAccessState access,
            string currentSha256,
            string lastRenderedSha256)
        {
            if (String.IsNullOrWhiteSpace(lastRenderedSha256))
            {
                return new SourceFreshnessProjection
                {
                    Evaluated = true,
                    State = SourceShaFreshnessState.NotBaselined,
                    DisplayName = SourceShaFreshnessState.NotBaselined.ToString(),
                    Reason = "No authoritative last-rendered source SHA exists."
                };
            }

            if (access != SourceAccessState.Available || String.IsNullOrWhiteSpace(currentSha256))
            {
                return new SourceFreshnessProjection
                {
                    Evaluated = false,
                    State = SourceShaFreshnessState.NotBaselined,
                    DisplayName = "NotEvaluated",
                    Reason = "Source access is " + access + "; current bytes cannot be compared with the render baseline."
                };
            }

            bool unchanged = String.Equals(currentSha256, lastRenderedSha256, StringComparison.OrdinalIgnoreCase);
            SourceShaFreshnessState state = unchanged ? SourceShaFreshnessState.Unchanged : SourceShaFreshnessState.Changed;
            return new SourceFreshnessProjection
            {
                Evaluated = true,
                State = state,
                DisplayName = state.ToString(),
                Reason = unchanged
                    ? "Current source bytes match the last successful render."
                    : "Current source bytes differ from the last successful render."
            };
        }

        public static CompatibilityProjection ProjectCompatibility(
            string baselineKind,
            string lastRenderedParserVersion,
            string lastRenderedLayoutContractVersion,
            string currentParserVersion,
            string currentLayoutContractVersion)
        {
            if (String.Equals(baselineKind, "NewUnrendered", StringComparison.Ordinal) ||
                String.Equals(baselineKind, "InvalidatedNoFrames", StringComparison.Ordinal))
            {
                return new CompatibilityProjection
                {
                    State = RenderCompatibilityState.Unrendered,
                    Reason = "The link has no authoritative successful-render baseline."
                };
            }

            if (String.IsNullOrWhiteSpace(baselineKind) ||
                String.Equals(baselineKind, "LegacyUnknown", StringComparison.Ordinal))
            {
                return new CompatibilityProjection
                {
                    State = RenderCompatibilityState.UnknownMigration,
                    Reason = "No v1.1 successful-render contract is available for this migrated link."
                };
            }

            bool parserMatches = String.Equals(
                lastRenderedParserVersion ?? String.Empty,
                currentParserVersion ?? String.Empty,
                StringComparison.Ordinal);
            bool layoutMatches = String.Equals(
                lastRenderedLayoutContractVersion ?? String.Empty,
                currentLayoutContractVersion ?? String.Empty,
                StringComparison.Ordinal);
            if (parserMatches && layoutMatches)
            {
                return new CompatibilityProjection
                {
                    State = RenderCompatibilityState.Compatible,
                    Reason = "Parser and layout-contract versions match the last successful render."
                };
            }

            return new CompatibilityProjection
            {
                State = RenderCompatibilityState.ContractChanged,
                Reason = "Parser or layout-contract version differs from the last successful render."
            };
        }

        public static AssignmentProjection ProjectAssignment(
            int frameCount,
            string lastRenderedLayoutInputSha256,
            string currentLayoutInputSha256)
        {
            if (frameCount <= 0)
            {
                return new AssignmentProjection
                {
                    State = AssignmentLayoutState.NoFrames,
                    Reason = "No managed frames are assigned to this link."
                };
            }

            if (String.IsNullOrWhiteSpace(lastRenderedLayoutInputSha256))
            {
                return new AssignmentProjection
                {
                    State = AssignmentLayoutState.NotBaselined,
                    Reason = "Assigned frames exist, but no authoritative layout-input fingerprint exists."
                };
            }

            bool current = String.Equals(
                lastRenderedLayoutInputSha256,
                currentLayoutInputSha256,
                StringComparison.OrdinalIgnoreCase);
            return new AssignmentProjection
            {
                State = current ? AssignmentLayoutState.Current : AssignmentLayoutState.LayoutChanged,
                Reason = current
                    ? "Current frame, view, viewport, style, and TextNote-type inputs match the render baseline."
                    : "Frame, view, viewport, style, or TextNote-type inputs differ from the render baseline."
            };
        }
    }
}