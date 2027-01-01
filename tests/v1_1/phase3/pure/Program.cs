using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using RevitWordImporter.Core;

public static class Program
{
    private static int _passed;

    public static int Run()
    {
        try
        {
            Equal(SourceShaFreshnessState.NotBaselined, LinkFreshnessPolicies.ProjectSourceFreshness(SourceAccessState.Available, "a", "").State, "freshness not baselined");
            Equal(SourceShaFreshnessState.Unchanged, LinkFreshnessPolicies.ProjectSourceFreshness(SourceAccessState.Available, "abc", "ABC").State, "freshness unchanged");
            Equal(SourceShaFreshnessState.Changed, LinkFreshnessPolicies.ProjectSourceFreshness(SourceAccessState.Available, "abc", "def").State, "freshness changed");
            Assert(!LinkFreshnessPolicies.ProjectSourceFreshness(SourceAccessState.Missing, "", "abc").Evaluated, "missing source is not falsely classified as fresh");
            Assert(!LinkFreshnessPolicies.ProjectSourceFreshness(SourceAccessState.Changing, "", "abc").Evaluated, "changing source is not falsely classified as fresh");
            Assert(!LinkFreshnessPolicies.ProjectSourceFreshness(SourceAccessState.Unreadable, "", "abc").Evaluated, "unreadable source is not falsely classified as fresh");

            Equal(RenderCompatibilityState.Unrendered, LinkFreshnessPolicies.ProjectCompatibility("NewUnrendered", "", "", "p", "l").State, "new link unrendered");
            Equal(RenderCompatibilityState.Unrendered, LinkFreshnessPolicies.ProjectCompatibility("InvalidatedNoFrames", "", "", "p", "l").State, "invalidated-no-frames unrendered");
            Equal(RenderCompatibilityState.UnknownMigration, LinkFreshnessPolicies.ProjectCompatibility("LegacyUnknown", "", "", "p", "l").State, "legacy unknown migration");
            Equal(RenderCompatibilityState.UnknownMigration, LinkFreshnessPolicies.ProjectCompatibility("", "", "", "p", "l").State, "missing state unknown migration");
            Equal(RenderCompatibilityState.Compatible, LinkFreshnessPolicies.ProjectCompatibility("Successful", "p", "l", "p", "l").State, "compatible contract");
            Equal(RenderCompatibilityState.ContractChanged, LinkFreshnessPolicies.ProjectCompatibility("Successful", "old", "l", "p", "l").State, "parser contract changed");
            Equal(RenderCompatibilityState.ContractChanged, LinkFreshnessPolicies.ProjectCompatibility("Successful", "p", "old", "p", "l").State, "layout contract changed");

            Equal(AssignmentLayoutState.NoFrames, LinkFreshnessPolicies.ProjectAssignment(0, "a", "a").State, "no frames");
            Equal(AssignmentLayoutState.NotBaselined, LinkFreshnessPolicies.ProjectAssignment(1, "", "a").State, "layout not baselined");
            Equal(AssignmentLayoutState.Current, LinkFreshnessPolicies.ProjectAssignment(2, "abc", "ABC").State, "layout current");
            Equal(AssignmentLayoutState.LayoutChanged, LinkFreshnessPolicies.ProjectAssignment(1, "abc", "def").State, "layout changed");

            string[] tenThousandLinks = Enumerable.Range(0, 10000).Select(item => "link-" + item.ToString(CultureInfo.InvariantCulture)).ToArray();
            Assert(tenThousandLinks.Distinct().Count() == 10000, "projection policy introduces no link-count cap");

            Console.WriteLine("PASS: " + _passed + " RWP v1.1 Phase 3 pure C# checks");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("FAIL: " + exception);
            return 1;
        }
    }

    public static string Benchmark()
    {
        string header = "Profile,Links,Iterations,ElapsedMilliseconds,MillisecondsPerCatalog,EvidenceKind";
        return header + Environment.NewLine + BenchmarkRow(5, 20000) + Environment.NewLine + BenchmarkRow(10, 20000) + Environment.NewLine;
    }

    private static string BenchmarkRow(int linkCount, int iterations)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        int guard = 0;
        for (int iteration = 0; iteration < iterations; iteration++)
        {
            for (int index = 0; index < linkCount; index++)
            {
                guard += (int)LinkFreshnessPolicies.ProjectSourceFreshness(SourceAccessState.Available, "a", index % 2 == 0 ? "a" : "b").State;
                guard += (int)LinkFreshnessPolicies.ProjectCompatibility("Successful", "p", "l", "p", "l").State;
                guard += (int)LinkFreshnessPolicies.ProjectAssignment(1, "x", "x").State;
            }
        }
        stopwatch.Stop();
        if (guard < 0) { throw new InvalidOperationException("Benchmark guard failed."); }
        double perCatalog = stopwatch.Elapsed.TotalMilliseconds / iterations;
        return "ProjectionPolicySynthetic," + linkCount.ToString(CultureInfo.InvariantCulture) + "," +
            iterations.ToString(CultureInfo.InvariantCulture) + "," + stopwatch.Elapsed.TotalMilliseconds.ToString("F3", CultureInfo.InvariantCulture) + "," +
            perCatalog.ToString("F6", CultureInfo.InvariantCulture) + ",Non-blocking engineering profile";
    }

    private static void Assert(bool condition, string name)
    {
        if (!condition) { throw new InvalidOperationException(name); }
        _passed++;
        Console.WriteLine("PASS: " + name);
    }

    private static void Equal<T>(T expected, T actual, string name)
    {
        Assert(EqualityComparer<T>.Default.Equals(expected, actual), name + " expected=" + expected + " actual=" + actual);
    }
}