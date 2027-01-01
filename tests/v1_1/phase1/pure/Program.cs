using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RevitWordImporter.Core;
using RevitWordImporter.Docx;

public static class Program
{
    private static int _passed;

    public static int Run()
    {
        string root = Path.Combine(Path.GetTempPath(), "RwpV11Phase1Pure-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            Equal(LinkModelPolicies.PathSheetKey(Path.Combine(root, ".", "A.docx"), 42), LinkModelPolicies.PathSheetKey(Path.Combine(root, "A.docx"), 42), "path x sheet idempotency");
            Assert(!String.Equals(LinkModelPolicies.PathSheetKey(Path.Combine(root, "A.docx"), 42), LinkModelPolicies.PathSheetKey(Path.Combine(root, "A.docx"), 43), StringComparison.Ordinal), "same path on different sheets remains distinct");
            Equal(LinkSelectionKind.None, LinkModelPolicies.ClassifySelectionCount(0), "zero-link selection");
            Equal(LinkSelectionKind.Automatic, LinkModelPolicies.ClassifySelectionCount(1), "one-link selection");
            Equal(LinkSelectionKind.Required, LinkModelPolicies.ClassifySelectionCount(2), "many-link selection");
            Equal(LinkSelectionKind.Required, LinkModelPolicies.ClassifySelectionCount(1000), "selection has no hard cap");
            Equal(0, LinkModelPolicies.NextLinkLocalFlowOrder(new int[0]), "first link-local flow order");
            Equal(8, LinkModelPolicies.NextLinkLocalFlowOrder(new[] { 2, 7, 4 }), "next link-local flow order");

            IList<string> merged = LinkModelPolicies.MergeDistinct(new[] { "frame-a", "frame-b" }, new[] { "frame-b", "frame-c" }, StringComparer.Ordinal);
            Assert(merged.SequenceEqual(new[] { "frame-a", "frame-b", "frame-c" }), "link index union keeps old and new once");
            IList<string> selected = LinkModelPolicies.SelectUnique(new[] { "sheet-a", "sheet-a" }, StringComparer.Ordinal);
            Assert(selected.SequenceEqual(new[] { "sheet-a" }), "duplicate candidates for one identity are unique");
            Assert(LinkModelPolicies.SelectUnique(new[] { "sheet-a", "sheet-b" }, StringComparer.Ordinal).Count == 0, "candidate collision is unresolved");
            Assert(LinkModelPolicies.CanUseLegacyElementId(false, false, false, true, true), "K1 accepts a valid legacy id only with no index, frame, or note");
            Assert(!LinkModelPolicies.CanUseLegacyElementId(true, false, false, true, true), "K1 rejects any existing index including an empty index");
            Assert(!LinkModelPolicies.CanUseLegacyElementId(false, true, false, true, true), "K1 rejects when managed frames exist");
            Assert(!LinkModelPolicies.CanUseLegacyElementId(false, false, true, true, true), "K1 rejects when generated notes exist");
            Assert(!LinkModelPolicies.CanUseLegacyElementId(false, false, false, false, true), "K1 rejects a missing or wrong-kind legacy target");
            Assert(!LinkModelPolicies.CanUseLegacyElementId(false, false, false, true, false), "K1 rejects a legacy candidate collision");
            Assert(LinkModelPolicies.CanReuseTextType(false, true), "standalone style keeps its existing type behavior");
            Assert(LinkModelPolicies.CanReuseTextType(true, false), "shared style reuses a type used only by this link");
            Assert(!LinkModelPolicies.CanReuseTextType(true, true), "shared style duplicates a type used by other or unidentified text");
            Guid ownerA = Guid.NewGuid();
            IDictionary<string, Guid> owners = new Dictionary<string, Guid> { { "uid-a", ownerA }, { "uid-b", Guid.NewGuid() } };
            IList<string> resolvedUids = LinkModelPolicies.ResolveIndexedFrameUids(new[] { "uid-a", "uid-deleted", "uid-b" }, new[] { "uid-a", "uid-c" }, new HashSet<string> { "uid-a", "uid-b", "uid-c" }, owners, ownerA);
            Assert(resolvedUids.SequenceEqual(new[] { "uid-a" }), "index union skips deleted and wrong-owner frames while keeping one identity");
            Guid ownerB = owners["uid-b"];
            var live = new HashSet<string>(new[] { "a", "b" });
            var membership = new Dictionary<string, Guid> { { "a", ownerA } };
            string[] empty = new string[0];
            string[] index = new[] { "a" };
            Assert(LinkModelPolicies.ResolveIndexedFrameUids(index, empty, live, membership, ownerA).Single() == "a", "old alone");
            Assert(LinkModelPolicies.ResolveIndexedFrameUids(empty, index, live, membership, ownerA).Single() == "a", "shared alone");
            IList<string> project = LinkModelPolicies.MergeDistinct(empty, index, StringComparer.Ordinal);
            membership["a"] = ownerB;
            Assert(LinkModelPolicies.ResolveIndexedFrameUids(project, index, live, membership, ownerA).Count == 0 &&
                LinkModelPolicies.ResolveIndexedFrameUids(project, empty, live, membership, ownerB).Count == 1, "detach and move the last frame");
            membership.Remove("a");
            Assert(LinkModelPolicies.ResolveIndexedFrameUids(project, index, live, membership, ownerA).Count == 0 &&
                LinkModelPolicies.ResolveIndexedFrameUids(project, empty, live, membership, ownerB).Count == 0, "deleted link leaves an unassigned shell");
            membership["a"] = ownerA;
            membership["b"] = ownerA;
            project.Add("b");
            Assert(LinkModelPolicies.ResolveIndexedFrameUids(project, new[] { "b", "a" }, live, membership, ownerA)
                .SequenceEqual(new[] { "a", "b" }), "reassign shell and add frame before re-sharing");
            Assert(LinkModelPolicies.HasDuplicateFrameIdentity(new[] { Guid.Parse("00000000-0000-0000-0000-000000000001"), Guid.Parse("00000000-0000-0000-0000-000000000001") }), "distinct frame instances with one frame identity are detected");
            Assert(LinkModelPolicies.LinkIndexMatches(new[] { "uid-a", "uid-b" }, new[] { "uid-b", "uid-a" }, "type-a", "type-a", "sheet-a", "sheet-a"), "index order differences do not cause a write");
            Assert(!LinkModelPolicies.LinkIndexMatches(new[] { "uid-a" }, new[] { "uid-a", "uid-b" }, "type-a", "type-a", "sheet-a", "sheet-a"), "membership differences cause an index write");
            Assert(!LinkModelPolicies.LinkIndexMatches(new[] { "uid-a" }, new[] { "uid-a" }, "type-b", "type-a", "sheet-a", "sheet-a"), "effective type changes cause an index write");
            Assert(!LinkModelPolicies.LinkIndexMatches(new[] { "uid-a" }, new[] { "uid-a" }, "type-a", "type-a", "sheet-b", "sheet-a"), "sheet changes cause an index write");
            Assert(LinkModelPolicies.SortOrdinal(new[] { "uid-z", "uid-a", "uid-m" }).SequenceEqual(new[] { "uid-a", "uid-m", "uid-z" }), "UID ordering is ordinal and independent of element number");
            Assert(!LinkModelPolicies.HasExactlyOneCandidate(0), "zero viewport candidates are unresolved");
            Assert(LinkModelPolicies.HasExactlyOneCandidate(1), "one viewport candidate is unique");
            Assert(!LinkModelPolicies.HasExactlyOneCandidate(2), "multiple viewport candidates are unresolved");

            string fingerprintA = LinkModelPolicies.ComputeLayoutInputSha256(new[] { "frame-a", "0", "1.0", "0.5" });
            string fingerprintB = LinkModelPolicies.ComputeLayoutInputSha256(new[] { "frame-a", "0", "1.1", "0.5" });
            Assert(!String.Equals(fingerprintA, fingerprintB, StringComparison.Ordinal), "layout-input fingerprint changes");

            string source = Path.Combine(root, "stable.docx");
            byte[] expected = Enumerable.Range(0, 4096).Select(item => (byte)(item % 251)).ToArray();
            File.WriteAllBytes(source, expected);
            StableDocxSnapshot stable = new StableDocxSnapshotService().Capture(source);
            byte[] actual;
            using (Stream stream = stable.OpenRead())
            using (MemoryStream copy = new MemoryStream())
            {
                stream.CopyTo(copy);
                actual = copy.ToArray();
            }
            Assert(expected.SequenceEqual(actual), "parser stream uses captured bytes");
            Equal(StableDocxSnapshotService.ComputeSha256(actual), stable.Sha256, "hash uses captured bytes");

            bool changingRejected = false;
            bool changingExceptionIsIOException = false;
            try
            {
                new StableDocxSnapshotService().Capture(source, delegate { File.AppendAllText(source, "changed"); });
            }
            catch (DocxSourceChangedException exception)
            {
                changingRejected = true;
                changingExceptionIsIOException = exception is IOException;
            }
            Assert(changingRejected, "changing-during-read rejection");
            Assert(changingExceptionIsIOException, "changing-source exception remains an IOException");

            bool missingRejected = false;
            try
            {
                new StableDocxSnapshotService().Capture(Path.Combine(root, "missing.docx"));
            }
            catch (FileNotFoundException)
            {
                missingRejected = true;
            }
            Assert(missingRejected, "missing source remains a FileNotFoundException");

            Console.WriteLine("PASS: " + _passed + " RWP v1.1 Phase 1 pure C# checks");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("FAIL: " + exception);
            return 1;
        }
    }

    private static void Assert(bool condition, string name)
    {
        if (!condition)
        {
            throw new InvalidOperationException(name);
        }
        _passed++;
        Console.WriteLine("PASS: " + name);
    }

    private static void Equal<T>(T expected, T actual, string name)
    {
        Assert(EqualityComparer<T>.Default.Equals(expected, actual), name + " expected=" + expected + " actual=" + actual);
    }
}
