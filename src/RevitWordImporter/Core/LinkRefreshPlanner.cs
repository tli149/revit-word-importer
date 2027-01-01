using System;

namespace RevitWordImporter.Core
{
    internal enum RefreshPlanAction
    {
        Skip,
        Render,
        Blocked
    }

    internal sealed class RefreshPlanDecision
    {
        public RefreshPlanAction Action { get; set; }
        public string ResultCode { get; set; }
        public string Reason { get; set; }
    }

    internal static class LinkRefreshPlanner
    {
        public static RefreshPlanDecision Plan(
            SourceAccessState access,
            SourceShaFreshnessState freshness,
            RenderCompatibilityState compatibility,
            AssignmentLayoutState assignment)
        {
            if (access != SourceAccessState.Available)
            {
                return Decision(RefreshPlanAction.Blocked, "Source" + access, "Source access is " + access + "; prior layout must be retained.");
            }

            if (assignment == AssignmentLayoutState.NoFrames)
            {
                return Decision(RefreshPlanAction.Blocked, "NoFrames", "No managed frames are assigned to this link.");
            }

            if (freshness == SourceShaFreshnessState.Unchanged &&
                compatibility == RenderCompatibilityState.Compatible &&
                assignment == AssignmentLayoutState.Current)
            {
                return Decision(RefreshPlanAction.Skip, "UnchangedSkipped", "Source, render contract, and layout inputs match the successful-render baseline.");
            }

            string reason;
            if (freshness == SourceShaFreshnessState.Changed)
            {
                reason = "SourceChanged";
            }
            else if (compatibility == RenderCompatibilityState.ContractChanged)
            {
                reason = "ContractChanged";
            }
            else if (assignment == AssignmentLayoutState.LayoutChanged)
            {
                reason = "LayoutChanged";
            }
            else if (compatibility == RenderCompatibilityState.Unrendered)
            {
                reason = "Unrendered";
            }
            else if (compatibility == RenderCompatibilityState.UnknownMigration)
            {
                reason = "UnknownMigration";
            }
            else
            {
                reason = "NotBaselined";
            }

            return Decision(RefreshPlanAction.Render, reason, "A successful render baseline is stale or incomplete: " + reason + ".");
        }

        private static RefreshPlanDecision Decision(RefreshPlanAction action, string code, string reason)
        {
            return new RefreshPlanDecision { Action = action, ResultCode = code, Reason = reason };
        }
    }
}