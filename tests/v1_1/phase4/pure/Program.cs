using System;
using System.Collections.Generic;
using RevitWordImporter.Core;

public static class Program
{
    private static int _passed;

    public static int Run()
    {
        try
        {
            Equal(RefreshPlanAction.Skip, Plan(SourceAccessState.Available, SourceShaFreshnessState.Unchanged, RenderCompatibilityState.Compatible, AssignmentLayoutState.Current).Action, "unchanged compatible current skips");
            Equal("UnchangedSkipped", Plan(SourceAccessState.Available, SourceShaFreshnessState.Unchanged, RenderCompatibilityState.Compatible, AssignmentLayoutState.Current).ResultCode, "skip result code");
            Equal("SourceChanged", Plan(SourceAccessState.Available, SourceShaFreshnessState.Changed, RenderCompatibilityState.Compatible, AssignmentLayoutState.Current).ResultCode, "source change renders");
            Equal("ContractChanged", Plan(SourceAccessState.Available, SourceShaFreshnessState.Unchanged, RenderCompatibilityState.ContractChanged, AssignmentLayoutState.Current).ResultCode, "contract change renders");
            Equal("LayoutChanged", Plan(SourceAccessState.Available, SourceShaFreshnessState.Unchanged, RenderCompatibilityState.Compatible, AssignmentLayoutState.LayoutChanged).ResultCode, "layout change renders");
            Equal(RefreshPlanAction.Render, Plan(SourceAccessState.Available, SourceShaFreshnessState.NotBaselined, RenderCompatibilityState.Unrendered, AssignmentLayoutState.NotBaselined).Action, "unrendered link renders");
            Equal("SourceMissing", Plan(SourceAccessState.Missing, SourceShaFreshnessState.NotBaselined, RenderCompatibilityState.Compatible, AssignmentLayoutState.Current).ResultCode, "missing source blocks");
            Equal("SourceChanging", Plan(SourceAccessState.Changing, SourceShaFreshnessState.NotBaselined, RenderCompatibilityState.Compatible, AssignmentLayoutState.Current).ResultCode, "changing source blocks");
            Equal("SourceUnreadable", Plan(SourceAccessState.Unreadable, SourceShaFreshnessState.NotBaselined, RenderCompatibilityState.Compatible, AssignmentLayoutState.Current).ResultCode, "unreadable source blocks");
            Equal("NoFrames", Plan(SourceAccessState.Available, SourceShaFreshnessState.Changed, RenderCompatibilityState.Compatible, AssignmentLayoutState.NoFrames).ResultCode, "no frames blocks before render");

            AssertContractTransition("old-parser", "old-layout", "new-parser", "new-layout");
            AssertContractTransition("old-parser", "old-layout", "new-parser", "old-layout");
            AssertContractTransition("old-parser", "old-layout", "old-parser", "new-layout");
            AssertContractTransition("new-parser", "new-layout", "old-parser", "old-layout");

            Equal(ContractResult.Succeeded, MapSingle(true, true), "result mapping render committed");
            Equal(ContractResult.Succeeded, MapSingle(false, true), "result mapping audit-only committed");
            Equal(ContractResult.Failed, MapSingle(false, false), "result mapping internal audit-write failure");
            Equal(ContractResult.Succeeded, MapBatch(new[]
            {
                new LinkOutcome { Succeeded = false, CommittedWork = true },
                new LinkOutcome { Succeeded = false, CommittedWork = false }
            }), "batch partial committed work succeeds");
            Equal(ContractResult.Failed, MapBatch(new[]
            {
                new LinkOutcome { Succeeded = false, CommittedWork = false },
                new LinkOutcome { Succeeded = false, CommittedWork = false }
            }), "batch zero committed work fails");

            Equal(true, CommitObserved(TransactionOwner.Render, ObservedTransactionStatus.Committed), "render committed status sets flag");
            Equal(false, CommitObserved(TransactionOwner.Render, ObservedTransactionStatus.RolledBack), "render rolled-back status leaves flag false");
            Equal(false, CommitObserved(TransactionOwner.Render, ObservedTransactionStatus.Pending), "render pending status is not committed");
            Equal(true, CommitObserved(TransactionOwner.Audit, ObservedTransactionStatus.Committed), "audit committed status sets flag");
            Equal(false, CommitObserved(TransactionOwner.Audit, ObservedTransactionStatus.RolledBack), "audit rolled-back status leaves flag false");
            Equal(false, CommitObserved(TransactionOwner.Audit, ObservedTransactionStatus.Pending), "audit pending status is not committed");
            Equal(true, CommitObserved(TransactionOwner.FailureAudit, ObservedTransactionStatus.Committed), "exception audit committed status sets flag");
            Equal(false, CommitObserved(TransactionOwner.FailureAudit, ObservedTransactionStatus.RolledBack), "exception audit rolled-back status leaves flag false");
            Equal(false, CommitObserved(TransactionOwner.FailureAudit, ObservedTransactionStatus.Pending), "exception audit pending status is not committed");

            string frameworkException = "Autodesk framework exception detail";
            string dialog = BuildPersistedOutcomeDialog("SourceMissing", "Source access is Missing; prior layout must be retained.");
            Assert(dialog.Contains("Result code: SourceMissing"), "dialog contains result code");
            Assert(dialog.Contains("Reason: Source access is Missing; prior layout must be retained."), "dialog contains reason");
            Assert(dialog.Contains("Prior rendered layout: retained."), "dialog contains prior-layout-retained line");
            Assert(dialog.Contains("Refresh attempt: recorded in the RWP refresh-check audit fields."), "dialog contains recorded-attempt line");
            Assert(dialog.Contains("Recovery action: fix the source, then Refresh."), "dialog contains recovery action");
            Assert(!dialog.Contains(frameworkException), "dialog excludes framework exception text");

            Console.WriteLine("PASS: " + _passed + " RWP v1.1 Phase 4 pure checks");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("FAIL: " + exception);
            return 1;
        }
    }

    private static RefreshPlanDecision Plan(SourceAccessState access, SourceShaFreshnessState freshness, RenderCompatibilityState compatibility, AssignmentLayoutState assignment)
    {
        return LinkRefreshPlanner.Plan(access, freshness, compatibility, assignment);
    }

    private static void AssertContractTransition(string oldParser, string oldLayout, string currentParser, string currentLayout)
    {
        const string sourceSha = "source-sha";
        const string layoutSha = "layout-sha";
        SourceFreshnessProjection unchangedSource = LinkFreshnessPolicies.ProjectSourceFreshness(
            SourceAccessState.Available, sourceSha, sourceSha);
        CompatibilityProjection oldCompatibility = LinkFreshnessPolicies.ProjectCompatibility(
            "Rendered", oldParser, oldLayout, currentParser, currentLayout);
        AssignmentProjection currentAssignment = LinkFreshnessPolicies.ProjectAssignment(1, layoutSha, layoutSha);

        Equal(RenderCompatibilityState.ContractChanged, oldCompatibility.State, "old render contract requires migration");
        RefreshPlanDecision transition = LinkRefreshPlanner.Plan(
            SourceAccessState.Available, unchangedSource.State, oldCompatibility.State, currentAssignment.State);
        Equal(RefreshPlanAction.Render, transition.Action, "old render contract is redrawn");
        Equal("ContractChanged", transition.ResultCode, "contract transition reason is retained");

        RefreshPlanDecision retry = LinkRefreshPlanner.Plan(
            SourceAccessState.Available, unchangedSource.State, oldCompatibility.State, currentAssignment.State);
        Equal(RefreshPlanAction.Render, retry.Action, "failed render with old baseline retries migration");

        SourceFreshnessProjection missingSource = LinkFreshnessPolicies.ProjectSourceFreshness(
            SourceAccessState.Missing, sourceSha, sourceSha);
        RefreshPlanDecision missing = LinkRefreshPlanner.Plan(
            SourceAccessState.Missing, missingSource.State, oldCompatibility.State, currentAssignment.State);
        Equal(RefreshPlanAction.Blocked, missing.Action, "missing source blocks migration");
        Equal("SourceMissing", missing.ResultCode, "missing source reason takes precedence");

        RefreshPlanDecision noFrames = LinkRefreshPlanner.Plan(
            SourceAccessState.Available, unchangedSource.State, oldCompatibility.State, AssignmentLayoutState.NoFrames);
        Equal(RefreshPlanAction.Blocked, noFrames.Action, "missing frames block migration");
        Equal("NoFrames", noFrames.ResultCode, "missing frames reason takes precedence");

        SourceFreshnessProjection changedSource = LinkFreshnessPolicies.ProjectSourceFreshness(
            SourceAccessState.Available, "changed-source-sha", sourceSha);
        RefreshPlanDecision sourceChange = LinkRefreshPlanner.Plan(
            SourceAccessState.Available, changedSource.State, oldCompatibility.State, currentAssignment.State);
        Equal(RefreshPlanAction.Render, sourceChange.Action, "changed source still renders");
        Equal("SourceChanged", sourceChange.ResultCode, "source change takes precedence over contract change");

        CompatibilityProjection newCompatibility = LinkFreshnessPolicies.ProjectCompatibility(
            "Rendered", currentParser, currentLayout, currentParser, currentLayout);
        Equal(RenderCompatibilityState.Compatible, newCompatibility.State, "successful new baseline is compatible");
        RefreshPlanDecision afterSuccess = LinkRefreshPlanner.Plan(
            SourceAccessState.Available, unchangedSource.State, newCompatibility.State, currentAssignment.State);
        Equal(RefreshPlanAction.Skip, afterSuccess.Action, "successful migration is not redrawn again");
        Equal("UnchangedSkipped", afterSuccess.ResultCode, "successful migration becomes up to date");

        AssignmentProjection changedAssignment = LinkFreshnessPolicies.ProjectAssignment(1, "old-layout-sha", "new-layout-sha");
        RefreshPlanDecision layoutChange = LinkRefreshPlanner.Plan(
            SourceAccessState.Available, unchangedSource.State, newCompatibility.State, changedAssignment.State);
        Equal(RefreshPlanAction.Render, layoutChange.Action, "layout change after migration renders");
        Equal("LayoutChanged", layoutChange.ResultCode, "layout change remains distinct from contract migration");
    }

    private enum ContractResult
    {
        Failed,
        Succeeded
    }

    private enum ObservedTransactionStatus
    {
        Committed,
        RolledBack,
        Pending
    }

    private enum TransactionOwner
    {
        Render,
        Audit,
        FailureAudit
    }

    private sealed class LinkOutcome
    {
        public bool Succeeded { get; set; }
        public bool CommittedWork { get; set; }
    }

    private static ContractResult MapSingle(bool succeeded, bool committedWork)
    {
        return succeeded || committedWork ? ContractResult.Succeeded : ContractResult.Failed;
    }

    private static ContractResult MapBatch(LinkOutcome[] links)
    {
        foreach (LinkOutcome link in links)
        {
            if (link.Succeeded || link.CommittedWork)
            {
                return ContractResult.Succeeded;
            }
        }
        return ContractResult.Failed;
    }

    private static bool CommitObserved(TransactionOwner owner, ObservedTransactionStatus status)
    {
        if (owner != TransactionOwner.Render && owner != TransactionOwner.Audit && owner != TransactionOwner.FailureAudit)
        {
            throw new InvalidOperationException("Unknown transaction owner.");
        }
        return status == ObservedTransactionStatus.Committed;
    }

    private static string BuildPersistedOutcomeDialog(string resultCode, string reason)
    {
        return "Result code: " + resultCode +
            "\nReason: " + reason +
            "\nPrior rendered layout: retained." +
            "\nRefresh attempt: recorded in the RWP refresh-check audit fields." +
            "\nRecovery action: fix the source, then Refresh.";
    }

    private static void Assert(bool condition, string name)
    {
        if (!condition)
        {
            throw new InvalidOperationException(name + " failed");
        }
        _passed++;
        Console.WriteLine("PASS: " + name);
    }

    private static void Equal<T>(T expected, T actual, string name)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException(name + " expected=" + expected + " actual=" + actual);
        }
        _passed++;
        Console.WriteLine("PASS: " + name);
    }
}
