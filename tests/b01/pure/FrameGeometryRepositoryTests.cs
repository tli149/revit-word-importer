using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB.ExtensibleStorage;
using RevitWordImporter.Docx;
using Autodesk.Revit.DB;
using RevitWordImporter.Revit;

internal static class FrameGeometryRepositoryTests
{
    private sealed class Fixture
    {
        public Document Document;
        public FamilyInstance Frame;
        public ManagedFrameRecord Record;
        public Parameter Width;
        public Parameter Height;
        public Guid LinkGuid;
    }

    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main()
    {
        Run("B01-Manage-Standalone", () => ManageActions(false, false));
        Run("B01-Manage-Local", () => ManageActions(true, false));
        Run("B01-Manage-Central", () => ManageActions(true, true));
        Run("B01-Manage-Cloud", () => ManageActions(false, true));
        Run("B01-Manage-Selection", ManageSelection);
        Run("B01-FGR01", RestoreWritesAndReadsBackBothDimensions);
        Run("B01-FGR02", FalseWidthSetIsIncomplete);
        Run("B01-FGR03", FalseHeightSetIsIncomplete);
        Run("B01-FGR04", ReadBackMismatchIsIncomplete);
        Run("B01-FGR04B", BothDimensionsFailOncePerFrame);
        Run("B01-FGR05", MissingBaselineIsCountedOnce);
        Run("B01-FGR06", WithinToleranceIsNotWrittenOrReported);
        Run("B01-Index-LegacyHash", LegacyFingerprint);
        Run("B01-Index-1-StandaloneRegistration", StandaloneRegistration);
        Run("B01-Index-2-SharedWithoutProject", SharedWithoutProject);
        Run("B01-Index-3-TwoOldLinks", TwoOldLinks);
        Run("B01-Index-4-FirstPlacement", () => FirstPlacement(false, false));
        Run("B01-Index-5-FirstPlacement", () => FirstPlacement(true, false));
        Run("B01-Index-6-FirstPlacement", () => FirstPlacement(true, true));
        Run("B01-Index-7-DetachAndMove", DetachAndMove);
        Run("B01-Index-8-StableFingerprint", StableFingerprint);
        Run("B01-Index-9-BadViewport", () => BadViewport(false));
        Run("B01-Index-10-BadViewport", () => BadViewport(true));
        Run("B01-Index-11-DuplicateFrame", DuplicateFrame);
        Run("B01-Index-12-CorruptIndex", () => CorruptIndex("SheetUniqueId", ""));
        Run("B01-Index-13-CorruptIndex", () => CorruptIndex("SheetUniqueId", "uid-101"));
        Run("B01-Index-14-CorruptIndex", () => CorruptIndex(null, null));
        Run("B01-Index-15-PrimaryNote", PrimaryNote);
        Run("B01-Index-DuplicateStorage", DuplicateStorage);
        Run("B01-Index-StyleConflict", StyleConflict);
        Run("B01-Index-LegacyRecovery", LegacyRecovery);
        Run("B01-Index-DeletedStorage", DeletedStorage);
        Run("B01-Drawing-Safety-Raw-Frame-Id", RawFrameTextSafety);
        Run("B01-Drawing-Safety-Prepare-NoChange", PrepareRejectsUnidentifiedText);
        Run("B01-Drawing-Safety-Source-Recheck", SourceRecheckReachesTheFile);
        Run("B01-Index-Renumbered", Renumbered);
        Run("B01-Index-Session", StandaloneInIndexedSession);
        Run("B01-Index-NoFallback", MissingTypeUid);
        Run("B01-Index-KnownSheetRefresh", KnownSheetRefresh);
        Run("B01-Index-ConflictingSheets", ConflictingSheets);
        Run("B01-Index-DuplicateIndexedStorage", DuplicateIndexedStorage);
        Run("B01-Index-ScanCounts", ScanCounts);
        Run("B01-Index-NullProjectIds", NullProjectIds);
        Run("B01-Index-LostSheet", () => CorruptIndex("SheetUniqueId", "missing"));
        Run("B01-Index-StandaloneStyleEvidence", StandaloneStyleEvidence);
        Run("B01-Index-StandaloneStateFailure", StandaloneStateFailure);
        Run("B01-Index-RetryAfterCancel", RetryAfterCancel);
        Run("B01-Refresh-Standalone", () => SnapshotAndCatalog(false));
        Run("B01-Refresh-Shared", () => SnapshotAndCatalog(true));
        Run("B01-Refresh-RawIndex", RawSnapshotIndex);
        Run("B01-Refresh-Unavailable", MissingSnapshots);
        Run("B01-Refresh-SharedSource", () => UnreadableSource(true));
        Run("B01-Refresh-StandaloneSource", () => UnreadableSource(false));
        Run("B01-Refresh-AuditChange", AuditChangedDuringSkip);
        Console.WriteLine("RESULT passed={0} failed={1}", _passed, _failed);
        return _failed == 0 ? 0 : 1;
    }

    private static void Run(string name, Action test)
    {
        try
        {
            test();
            _passed++;
            Console.WriteLine("PASS " + name);
        }
        catch (Exception exception)
        {
            _failed++;
            Console.WriteLine("FAIL " + name + ": " + exception.Message);
        }
    }

    private static Fixture CreateFixture(Guid baselineLink)
    {
        Fixture fixture = new Fixture();
        fixture.LinkGuid = baselineLink;
        fixture.Document = new Document("pure-test", "frame-geometry-test.rvt");
        fixture.Frame = new FamilyInstance(fixture.Document, 701);
        fixture.Width = new Parameter(fixture.Frame, StorageType.Double, 4.0);
        fixture.Height = new Parameter(fixture.Frame, StorageType.Double, 5.0);
        fixture.Frame.SetParameterForTests(FrameContract.WidthParameter, fixture.Width);
        fixture.Frame.SetParameterForTests(FrameContract.HeightParameter, fixture.Height);
        fixture.Document.AddElementForTests(fixture.Frame);
        fixture.Record = new ManagedFrameRecord
        {
            FrameGuid = Guid.NewGuid(),
            FrameId = new ElementId(701)
        };
        return fixture;
    }

    private static void CaptureBaseline(Fixture fixture, Guid linkGuid)
    {
        FrameSuccessfulGeometryRepository.CaptureSuccessful(
            fixture.Document,
            linkGuid,
            new List<ManagedFrameRecord> { fixture.Record });
    }

    private static FrameGeometryRestoreResult RestoreAndReadBack(Fixture fixture, Guid linkGuid)
    {
        FrameGeometryRestoreResult result = FrameSuccessfulGeometryRepository.Restore(
            fixture.Document,
            linkGuid,
            new List<ManagedFrameRecord> { fixture.Record });
        fixture.Document.Regenerate();
        FrameSuccessfulGeometryRepository.VerifyRestoredGeometry(
            fixture.Document,
            linkGuid,
            new List<ManagedFrameRecord> { fixture.Record },
            result);
        return result;
    }

    private static void RestoreWritesAndReadsBackBothDimensions()
    {
        Fixture fixture = CreateFixture(Guid.NewGuid());
        CaptureBaseline(fixture, fixture.LinkGuid);
        fixture.Width.SetValueForTests(6.0);
        fixture.Height.SetValueForTests(7.0);

        FrameGeometryRestoreResult result = RestoreAndReadBack(fixture, fixture.LinkGuid);

        Assert(fixture.Width.ValueForTests == 4.0 && fixture.Height.ValueForTests == 5.0,
            "the changed dimensions were not restored");
        Assert(fixture.Width.SetCountForTests == 1 && fixture.Height.SetCountForTests == 1,
            "both changed dimensions were not written exactly once");
        Assert(result.RestoredCount == 1 && result.FailureCount == 0 && result.IsComplete,
            "successful restore and read-back was not complete");
    }

    private static void FalseWidthSetIsIncomplete()
    {
        Fixture fixture = CreateFixture(Guid.NewGuid());
        CaptureBaseline(fixture, fixture.LinkGuid);
        fixture.Width.SetValueForTests(6.0);
        fixture.Width.SetReturnsTrueForTests = false;

        FrameGeometryRestoreResult result = RestoreAndReadBack(fixture, fixture.LinkGuid);

        Assert(result.Detail.Contains(fixture.Record.FrameGuid.ToString("D") + ": width was not set"),
            "the width Set failure detail was absent");
        Assert(result.RestoredCount == 0 && result.FailureCount == 1 && !result.IsComplete,
            "a frame with a failed width Set was counted as restored");
    }

    private static void FalseHeightSetIsIncomplete()
    {
        Fixture fixture = CreateFixture(Guid.NewGuid());
        CaptureBaseline(fixture, fixture.LinkGuid);
        fixture.Height.SetValueForTests(7.0);
        fixture.Height.SetReturnsTrueForTests = false;

        FrameGeometryRestoreResult result = RestoreAndReadBack(fixture, fixture.LinkGuid);

        Assert(result.Detail.Contains(fixture.Record.FrameGuid.ToString("D") + ": height was not set"),
            "the height Set failure detail was absent");
        Assert(result.RestoredCount == 0 && result.FailureCount == 1 && !result.IsComplete,
            "a frame with a failed height Set was counted as restored");
    }

    private static void ReadBackMismatchIsIncomplete()
    {
        Fixture fixture = CreateFixture(Guid.NewGuid());
        CaptureBaseline(fixture, fixture.LinkGuid);
        fixture.Width.SetValueForTests(6.0);
        fixture.Width.ReadBackOverrideAfterSetForTests = 4.5;

        FrameGeometryRestoreResult result = RestoreAndReadBack(fixture, fixture.LinkGuid);

        Assert(result.Detail.Contains(fixture.Record.FrameGuid.ToString("D") +
            ": width did not match the successful baseline"), "the width read-back mismatch detail was absent");
        Assert(result.FailureCount == 1 && result.RestoredCount == 0 && !result.IsComplete,
            "the read-back mismatch counts were incorrect");
    }

    private static void BothDimensionsFailOncePerFrame()
    {
        Fixture fixture = CreateFixture(Guid.NewGuid());
        CaptureBaseline(fixture, fixture.LinkGuid);
        fixture.Width.SetValueForTests(6.0);
        fixture.Height.SetValueForTests(7.0);
        fixture.Width.SetReturnsTrueForTests = false;
        fixture.Height.SetReturnsTrueForTests = false;

        FrameGeometryRestoreResult result = RestoreAndReadBack(fixture, fixture.LinkGuid);

        Assert(result.FailureCount == 1 && result.RestoredCount == 0,
            "two failed dimensions on one frame were not counted once");
    }

    private static void MissingBaselineIsCountedOnce()
    {
        Fixture fixture = CreateFixture(Guid.NewGuid());
        Guid otherLink = Guid.NewGuid();

        FrameGeometryRestoreResult result = RestoreAndReadBack(fixture, otherLink);

        Assert(result.MissingBaselineCount == 1 && result.FailureCount == 0,
            "the missing baseline was counted more than once");
        Assert(!result.IsComplete, "a missing baseline was reported complete");
        Assert(result.RestoredCount == 0, "a missing baseline was counted as restored");
    }

    private static void WithinToleranceIsNotWrittenOrReported()
    {
        Fixture fixture = CreateFixture(Guid.NewGuid());
        CaptureBaseline(fixture, fixture.LinkGuid);
        fixture.Width.SetValueForTests(4.0 + 0.0000000005);
        fixture.Height.SetValueForTests(5.0 - 0.0000000005);

        FrameGeometryRestoreResult result = RestoreAndReadBack(fixture, fixture.LinkGuid);

        Assert(fixture.Width.SetCountForTests == 0 && fixture.Height.SetCountForTests == 0,
            "a within-tolerance dimension was written");
        Assert(result.FailureCount == 0 && result.Detail.Length == 0,
            "a within-tolerance dimension was reported as a failure");
    }

    private sealed class Model : IManageLinksSourceProbe
    {
        public SourceProbeResult Probe(string path)
        {
            return new SourceProbeResult { CanonicalPath = path, Access = RevitWordImporter.Core.SourceAccessState.Available, Sha256 = "source" };
        }

        internal readonly Document Doc = new Document("index", "links.rvt");
        internal readonly ViewSheet Sheet;
        internal readonly TextNoteType Type;
        internal readonly TextNoteType Custom;
        internal readonly ImportLinkRecord X;

        internal Model(bool shared)
        {
            Schema.ResetForTests();
            Transaction.ResetForTests();
            Doc.SharedForTests = shared;
            Doc.SetPathNameForTests(@"C:\local\Project_index.rvt");
            Sheet = Add(new ViewSheet(Doc, 100, "A"));
            Type = Add(new TextNoteType(Doc, 7001));
            Type.SetNameForTests("Normal");
            Type.SetForTests(BuiltInParameter.TEXT_SIZE, new Parameter(Type, StorageType.Double, 0.125));
            Type.SetForTests(BuiltInParameter.TEXT_FONT, new Parameter(Type, StorageType.String, 0) { StringForTests = "Arial" });
            Custom = Add(new TextNoteType(Doc, 7002));
            X = Link(1, Sheet);
        }

        internal T Add<T>(T element) where T : Element
        {
            Doc.AddElementForTests(element);
            return element;
        }

        internal ImportLinkRecord Link(int number, ViewSheet sheet)
        {
            ImportLinkRecord link = new ImportLinkRecord
            {
                LinkGuid = new Guid(number, 0, 0, new byte[8]),
                SourcePath = "file" + number + ".docx", SheetId = sheet.Id
            };
            ManagedFrameRepository.UpsertImportLink(Doc, link);
            if (Doc.IsWorkshared)
            {
                ManagedFrameRepository.StampSheetLink(Doc, sheet, link.LinkGuid);
                ManagedFrameRepository.SaveLinkIndexIfChanged(Doc, link, new ManagedFrameRecord[0], ElementId.InvalidElementId);
            }
            LinkRenderStateRepository.EnsureForImport(Doc, link.LinkGuid, true);
            return link;
        }

        internal ManagedFrameRecord MakeFrame(int id)
        {
            ViewDrafting view = Add(new ViewDrafting(Doc, id + 1, 1));
            Viewport viewport = Add(new Viewport(Doc, id + 2, Sheet.Id) { ViewId = view.Id });
            FamilyInstance frame = Add(new FamilyInstance(Doc, id) { OwnerViewId = view.Id });
            frame.SetParameterForTests(FrameContract.WidthParameter, new Parameter(frame, StorageType.Double, 4));
            frame.SetParameterForTests(FrameContract.HeightParameter, new Parameter(frame, StorageType.Double, 5));
            return new ManagedFrameRecord
            {
                FrameGuid = new Guid(id, 0, 0, new byte[8]), FrameId = frame.Id, DraftingViewId = view.Id,
                ViewportId = viewport.Id, RequiredViewScale = 1, TextNoteId = ElementId.InvalidElementId
            };
        }

        internal ManagedFrameRecord Place(ImportLinkRecord link, int id)
        {
            ManagedFrameRecord frame = MakeFrame(id);
            FrameAssignmentService.Assign(Doc, link, frame, false);
            return frame;
        }

        internal ImportLinkRecord Read(ImportLinkRecord link)
        {
            return ManagedFrameRepository.GetImportLinks(Doc).Single(item => item.LinkGuid == link.LinkGuid);
        }

        internal IList<ManagedFrameRecord> Frames(ImportLinkRecord link)
        {
            return ManagedFrameRepository.GetManagedFramesForLink(Doc, Sheet.Id, link.LinkGuid);
        }

        internal TextNote Note(ImportLinkRecord link, ManagedFrameRecord frame, int id, int paragraph, GeneratedTextNoteRole role)
        {
            TextNote note = Add(new TextNote(Doc, id) { OwnerViewId = frame.DraftingViewId });
            note.SetTypeIdForTests(Type.Id);
            if (paragraph < 0) GeneratedTextNoteMetadata.AttachOverflowMark(note, link.LinkGuid, frame.FrameGuid, -paragraph);
            else GeneratedTextNoteMetadata.Attach(note, link.LinkGuid, frame.FrameGuid, paragraph, role);
            return note;
        }

        internal string Hash(ImportLinkRecord link, IEnumerable<ManagedFrameRecord> frames)
        {
            return LayoutInputFingerprintService.Compute(Doc, link, frames, RwpStyleRepository.GetOrDefault(Doc, link.LinkGuid));
        }

        internal string Record(ImportLinkRecord link)
        {
            LinkRenderCore.RenderAndRecordInOpenTransaction(Doc, link, Frames(link), new DocxSourceSnapshot(),
                RwpStyleRepository.GetOrDefault(Doc, link.LinkGuid), new NativeLayoutRenderer(), null);
            return LinkRenderStateRepository.Get(Doc, link.LinkGuid).LastRenderedLayoutInputSha256;
        }

        internal DataStorage Project
        {
            get { return Doc.ElementsForTests.OfType<DataStorage>().SingleOrDefault(item => item.Name == "RWP Project Index"); }
        }
    }

    private static void LegacyFingerprint()
    {
        Model m = new Model(false);
        ManagedFrameRecord first = m.MakeFrame(201);
        ManagedFrameRecord second = m.MakeFrame(301);
        first.FlowOrder = 1;
        m.Note(m.X, first, 401, -3, GeneratedTextNoteRole.Body);
        string hash = m.Hash(m.X, new[] { first, second });
        Assert(hash == "428c3843a7376eadcf6a5e6528ae52f31a64bcf73655c26fa3894c1890724d33", "1.5.0 fingerprint " + hash);
    }

    private static void StandaloneRegistration()
    {
        Model m = new Model(false);
        ManagedFrameRecord a = m.Place(m.X, 201);
        Assert(m.Project != null && m.Frames(m.X).Single().FrameId == a.FrameId, "first frame missing from project index");
        ManagedFrameRecord b = m.Place(m.X, 301);
        Assert(m.Frames(m.X).Count == 2 && !m.Read(m.X).HasLinkIndex, "second frame missing or standalone link indexed");
        int count = m.Project.WriteCount;
        ManagedFrameRepository.RegisterManagedFrame(m.Doc, b);
        Assert(m.Project.WriteCount == count, "unchanged project index rewritten");
        m.Doc.Delete(a.FrameId);
        ManagedFrameRepository.RegisterManagedFrame(m.Doc, b);
        Assert(m.Project.WriteCount == ++count && m.Frames(m.X).Single().FrameId == b.FrameId, "deleted frame retained");
        Schema schema = Schema.Lookup(new Guid("54B0714A-1A70-4A83-902C-652442B7D2D9"));
        Entity entity = m.Project.GetEntity(schema);
        Field field = schema.GetField("ManagedFrameIds");
        entity.Set<IList<ElementId>>(field, new[] { b.FrameId, ElementId.InvalidElementId, b.FrameId });
        m.Project.SetEntity(entity);
        ManagedFrameRepository.RegisterManagedFrame(m.Doc, b);
        Assert(m.Project.GetEntity(schema).Get<IList<ElementId>>(field).Single() == b.FrameId, "raw duplicates or invalid ids retained");
        m.Link(2, m.Sheet);
        m.Doc.StorageScansForTests = 0;
        Assert(ManagedFrameRepository.GetImportLinks(m.Doc).Count == 2 && m.Doc.StorageScansForTests == 1, "per-link storage scan");
        SetStyle(m, m.X);
        m.Doc.Delete(m.Custom.Id);
        RwpStylePreset style = RwpStyleRepository.GetOrDefault(m.Doc, m.X.LinkGuid);
        Assert(style.TextTypeId == m.Custom.Id, "missing custom type silently replaced");
        Reject<InvalidOperationException>(m, () => style.Validate(m.Doc, m.X.LinkGuid));
    }

    private static void SharedWithoutProject()
    {
        Model m = new Model(true);
        ManagedFrameRecord a = m.Place(m.X, 201);
        Assert(m.Project == null && ManagedFrameRepository.GetManagedFrames(m.Doc).Single().FrameId == a.FrameId &&
            ManagedFrameRepository.GetFrameAssetsForSheet(m.Doc, m.Sheet.Id).Single().LinkGuid == m.X.LinkGuid &&
            ManagedFrameRepository.GetUnindexedLinkedFrames(m.Doc).Count == 0, "shared frame invisible without project index");
        TextNote body = m.Note(m.X, a, 401, 0, GeneratedTextNoteRole.Body);
        string hash = m.Record(m.X);
        ImportLinkRecord link = m.Read(m.X);
        int before = m.Doc.WritesForTests;
        Assert(link.SheetId == m.Sheet.Id && link.SheetUniqueId == m.Sheet.UniqueId && link.TextTypeUniqueId == m.Type.UniqueId &&
            link.FrameUniqueIds.Single() == m.Doc.GetElement(a.FrameId).UniqueId &&
            m.Frames(link).Single().TextNoteId == body.Id && m.Hash(link, m.Frames(link)) == hash, "shared round trip failed");
        Assert(!ManagedFrameRepository.SaveLinkIndexIfChanged(m.Doc, link, m.Frames(link), m.Type.Id) &&
            m.Doc.WritesForTests == before && m.Project == null, "unchanged shared index rewritten");
    }

    private static void SetStyle(Model m, ImportLinkRecord link)
    {
        RwpStylePreset style = RwpStylePreset.CreateDefault(m.Doc, link.LinkGuid);
        style.TextTypeId = m.Custom.Id;
        style.LabelGapFeet = 0.18;
        RwpStyleRepository.Upsert(m.Doc, style);
    }

    private static void TwoOldLinks()
    {
        Model m = new Model(false);
        ImportLinkRecord y = m.Link(2, m.Sheet);
        ManagedFrameRecord second = m.Place(y, 301);
        ManagedFrameRecord copy = m.MakeFrame(501);
        FamilyInstance instance = (FamilyInstance)m.Doc.GetElement(copy.FrameId);
        FrameLinkMetadata.Attach(instance, y.LinkGuid);
        Schema tag = Schema.Lookup(new Guid("3B2A464D-F39B-44B4-B7B3-2D0065167A61"));
        instance.SetEntity(m.Doc.GetElement(second.FrameId).GetEntity(tag));
        m.Doc.Delete(copy.ViewportId);
        m.Note(y, second, 601, 0, GeneratedTextNoteRole.Body).SetTypeIdForTests(m.Custom.Id);
        y.SheetId = m.Add(new ViewSheet(m.Doc, 999, "B")).Id;
        ManagedFrameRepository.UpsertImportLink(m.Doc, y);
        m.Place(m.X, 201);
        int writes = m.Project.WriteCount;
        m.Doc.SharedForTests = true;
        m.Record(m.Read(m.X));
        ImportLinkRecord old = m.Read(y);
        Assert(!old.HasLinkIndex && old.SheetId == m.Sheet.Id && old.LinkIndexResolved &&
            m.Frames(old).Single().FrameId == second.FrameId && RwpStyleRepository.GetOrDefault(m.Doc, y.LinkGuid).TextTypeId == m.Custom.Id,
            "schema loaded by first link bypassed resolution of second");
        Assert(m.Project.WriteCount == writes && ManagedFrameRepository.GetUnindexedLinkedFrames(m.Doc).Single().Key == instance,
            "unregistered copy counted or shared project changed");
    }

    private static void FirstPlacement(bool styled, bool emptyFrame)
    {
        Model m = new Model(false);
        if (styled) SetStyle(m, m.X);
        if (emptyFrame) m.Place(m.X, 201);
        m.Doc.SharedForTests = true;
        int before = m.Doc.WritesForTests;
        ImportLinkRecord link = m.Read(m.X);
        TextNoteType expected = styled ? m.Custom : m.Type;
        Assert(!link.HasLinkIndex && link.SheetId == m.Sheet.Id && m.Doc.WritesForTests == before, "legacy read changed the model");
        ManagedFrameRecord placed = m.Place(link, 301);
        ImportLinkRecord stageOne = m.Read(link);
        Assert(stageOne.HasLinkIndex && stageOne.TextTypeUniqueId == expected.UniqueId &&
            stageOne.SheetUniqueId == m.Sheet.UniqueId && stageOne.FrameUniqueIds.Count == (emptyFrame ? 2 : 1),
            "first stage lost resolved type, sheet or frames");
        m.Note(link, placed, 401, 0, GeneratedTextNoteRole.Body).SetTypeIdForTests(expected.Id);
        string hash = m.Record(stageOne);
        Assert(m.Hash(m.Read(link), m.Frames(link)) == hash && (!styled || RwpStyleRepository.GetOrDefault(m.Doc, link.LinkGuid).LabelGapFeet == 0.18),
            "second stage did not retain type and dimensions");
    }

    private static void DetachAndMove()
    {
        Model m = new Model(false);
        ImportLinkRecord y = m.Link(2, m.Sheet);
        m.Doc.SharedForTests = true;
        ImportLinkRecord x = m.Read(m.X);
        ManagedFrameRecord a = m.Place(x, 201);
        string shared = m.Record(x);
        m.Doc.SharedForTests = false;
        Assert(m.Project == null && m.Hash(m.Read(x), m.Frames(x)) == shared && m.Project == null, "detach changed hash or wrote on read");
        LinkLifecycleResult move = LinkLifecycleService.ReassignFrame(m.Doc, a.FrameGuid, y.LinkGuid);
        Assert(move.SourceFrameCount == 0 && move.TargetFrameCount == 1 && m.Project != null && m.Read(x).FrameUniqueIds.Count == 0 &&
            m.Frames(y).Single().FrameId == a.FrameId && !m.Read(y).HasLinkIndex &&
            LinkRenderStateRepository.Get(m.Doc, x.LinkGuid).RenderBaselineKind == RenderBaselineKind.InvalidatedNoFrames, "last frame move to legacy failed");
        LinkLifecycleService.ReassignFrame(m.Doc, a.FrameGuid, x.LinkGuid);
        Assert(m.Frames(y).Count == 0 && m.Read(x).FrameUniqueIds.Single() == m.Doc.GetElement(a.FrameId).UniqueId &&
            m.Hash(m.Read(x), m.Frames(x)) == shared, "reverse move lost membership or changed hash");
        LinkLifecycleService.ReassignFrame(m.Doc, a.FrameGuid, y.LinkGuid);
        LinkLifecycleService.DeleteLink(m.Doc, y.LinkGuid);
        Assert(ManagedFrameRepository.GetFrameAssetsForSheet(m.Doc, m.Sheet.Id).Single().Kind == ManagedFrameAssignmentKind.UnassignedShell,
            "delete did not leave one shell");
        LinkLifecycleService.AssignShell(m.Doc, a.FrameGuid, x.LinkGuid, false);
        m.Place(m.Read(x), 301);
        string detached = m.Record(m.Read(x));
        int writes = m.Project.WriteCount;
        m.Doc.SharedForTests = true;
        Assert(m.Read(x).FrameUniqueIds.SequenceEqual(new[] { "uid-201", "uid-301" }) && m.Frames(x).Count == 2 &&
            m.Hash(m.Read(x), m.Frames(x)) == detached && detached != shared && m.Project.WriteCount == writes, "re-sharing lost frames or changed fingerprint");
    }

    private static void Reject<T>(Model model, Action operation) where T : Exception
    {
        int before = model.Doc.WritesForTests;
        try { operation(); }
        catch (T)
        {
            Assert(model.Doc.WritesForTests == before && Transaction.StartCountForTests == 0,
                "failed resolution wrote model data or opened a transaction");
            return;
        }
        throw new Exception("expected " + typeof(T).Name);
    }

    private static string Fingerprint(int offset, bool rename, bool changeUid, bool wide, bool large, int marks, bool reverseMarks)
    {
        Model m = new Model(true);
        ManagedFrameRecord first = m.MakeFrame(201 + offset);
        ManagedFrameRecord second = m.MakeFrame(301 + offset);
        first.FlowOrder = 1;
        second.FlowOrder = 1;
        if (offset != 0)
        {
            ViewSheet sheet = m.Add(new ViewSheet(m.Doc, 100 + offset, "B"));
            m.Sheet.UniqueId = "old-sheet";
            sheet.UniqueId = "uid-100";
            m.X.SheetId = sheet.Id;
            foreach (ManagedFrameRecord frame in new[] { first, second })
            {
                m.Doc.Delete(frame.ViewportId);
                m.Add(new Viewport(m.Doc, frame.ViewportId.IntegerValue, sheet.Id) { ViewId = frame.DraftingViewId });
            }
        }
        foreach (ManagedFrameRecord frame in new[] { first, second })
        {
            frame.FrameGuid = new Guid(frame.FrameId.IntegerValue - offset, 0, 0, new byte[8]);
            foreach (ElementId id in new[] { frame.FrameId, frame.DraftingViewId, frame.ViewportId })
                m.Doc.GetElement(id).UniqueId = "uid-" + (id.IntegerValue - offset);
        }
        FamilyInstance instance = (FamilyInstance)m.Doc.GetElement(first.FrameId);
        instance.UniqueId = changeUid ? "replacement" : "z";
        if (rename) m.Type.SetNameForTests("Renamed");
        if (wide) instance.LookupParameter(FrameContract.WidthParameter).Set(6);
        if (large) m.Type.get_Parameter(BuiltInParameter.TEXT_SIZE).Set(0.25);
        for (int i = 0; i < marks; i++)
            m.Note(m.X, first, 401 + offset + (reverseMarks ? 1 - i : i), -1 - i, GeneratedTextNoteRole.Body).UniqueId = "mark-" + i;
        return LayoutInputFingerprintService.Compute(m.Doc, m.X, new[] { second, first }, RwpStylePreset.CreateDefault(m.Doc, m.X.LinkGuid));
    }

    private static void StableFingerprint()
    {
        string hash = Fingerprint(0, false, false, false, false, 2, false);
        Assert(hash == Fingerprint(1000, false, false, false, false, 2, false), "element number leaked into fingerprint");
        Assert(hash == Fingerprint(0, true, false, false, false, 2, false), "text name leaked into fingerprint");
        Assert(hash == Fingerprint(0, false, false, false, false, 2, true), "mark order depends on element number");
        Assert(hash != Fingerprint(0, false, true, false, false, 2, false), "UID ignored");
        Assert(hash != Fingerprint(0, false, false, true, false, 2, false), "width ignored");
        Assert(hash != Fingerprint(0, false, false, false, true, 2, false), "size ignored");
        Assert(hash != Fingerprint(0, false, false, false, false, 1, false), "mark count ignored");
    }

    private static void KnownSheetRefresh()
    {
        Model m = new Model(true);
        ManagedFrameRecord broken = m.Place(m.X, 201);
        m.Doc.Delete(broken.ViewportId);
        m.Doc.SharedForTests = false;
        ImportLinkRecord selected;
        string failure;
        Assert(LinkSelectionService.SelectForSheet(m.Doc, m.Sheet.Id, out selected, out failure) == LinkSelectionOutcome.Selected &&
            selected.LinkGuid == m.X.LinkGuid && selected.LinkResolutionError != null, "unresolved sheet link disappeared from selection");
        Reject<LinkFramesUnresolvedException>(m, () => selected.RequireResolved());
        Reject<LinkFramesUnresolvedException>(m, () => LinkLifecycleService.DeleteLink(m.Doc, selected.LinkGuid));
        Reject<LinkFramesUnresolvedException>(m, () => RwpStyleRepository.GetOrDefault(m.Doc, selected));
        Reject<LinkFramesUnresolvedException>(m, () => ManagedFrameRepository.FindImportLink(m.Doc, selected.SourcePath, m.Sheet.Id).RequireResolved());
        string sentence = new LinkFramesUnresolvedException("test").UserSentence;
        ManageLinksCatalogEntry row = ManageLinksCatalogService.Build(m.Doc, m).Links.Single();
        Assert(row.ResolutionUnavailable && row.SheetId == m.Sheet.Id.Value && row.FrameProblemSentence == sentence &&
            row.PresetName == "Unavailable", "known sheet lost the unavailable status or frame message");
        int writes = m.Doc.WritesForTests;
        RefreshBatch one = LinkRefreshService.Execute(m.Doc, m.Sheet, new[] { selected }, "RefreshSelected", Mutation.Update);
        Assert(one.Links.Single().FrameProblemSentence == sentence && LinkStateText.OrdinaryRefreshFailureReason(one.Links[0]) == sentence &&
            !one.Links[0].Succeeded && !one.Links[0].CommittedWork && !one.Links[0].StopsBatch &&
            Transaction.StartCountForTests == 0 && writes == m.Doc.WritesForTests, "unresolved update wrote or lost the frame message");

        ImportLinkRecord good = m.Link(2, m.Sheet);
        ManagedFrameRecord movable = m.Place(good, 301);
        Reject<LinkFramesUnresolvedException>(m, () => LinkLifecycleService.ReassignFrame(m.Doc, movable.FrameGuid, selected.LinkGuid));
        ManagedFrameRecord shell = m.MakeFrame(601);
        ManagedFrameRepository.RegisterManagedFrame(m.Doc, shell);
        Reject<LinkFramesUnresolvedException>(m, () => LinkLifecycleService.AssignShell(m.Doc, shell.FrameGuid, selected.LinkGuid, false));
        Reject<LinkFramesUnresolvedException>(m, () => LinkLifecycleService.AssignShell(m.Doc, shell.FrameGuid, selected.LinkGuid, true));
        IList<ImportLinkRecord> links = ManagedFrameRepository.GetImportLinksForSheet(m.Doc, m.Sheet.Id);
        RefreshBatch batch = LinkRefreshService.Execute(m.Doc, m.Sheet, links, "RefreshAllChanged", Mutation.UpdateSheet);
        Assert(batch.Links.Count == 2 && batch.Links[0].LinkGuid == selected.LinkGuid && !batch.Links[0].RenderTransactionStarted &&
            !batch.Links[0].CommittedWork && !batch.Links[0].StopsBatch && batch.Links[0].FrameProblemSentence == sentence &&
            batch.Links[1].LinkGuid == good.LinkGuid && batch.Links[1].Succeeded && batch.Links[1].RenderTransactionStarted &&
            Transaction.StartCountForTests == 1 && LinkRenderStateRepository.Get(m.Doc, selected.LinkGuid).LastRefreshCheckUtcTicks == 0,
            "sheet refresh hid a failure, wrote its audit or skipped the next link");
        // Exercise the text displayed by both commands without writing an evidence file.
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        string single = (string)typeof(RefreshSelectedCommand).GetMethod("BuildFailureMessage", flags)
            .Invoke(null, new object[] { one, one.Links[0], String.Empty, new ArtifactWriteResult(true, String.Empty, String.Empty) });
        string body = (string)typeof(RefreshSelectedCommand).GetMethod("BuildCompletionBody", flags)
            .Invoke(null, new object[] { batch, true });
        Assert(single.Contains(sentence) && body.Contains(sentence) && !body.Contains("This check was recorded."),
            "refresh message omitted the failure or claimed an audit");
    }

    private static void ConflictingSheets()
    {
        Model m = new Model(true);
        ManagedFrameRecord first = m.Place(m.X, 201);
        ManagedFrameRecord other = m.Place(m.X, 301);
        m.Doc.Delete(first.ViewportId);
        m.Doc.Delete(other.ViewportId);
        ViewSheet second = m.Add(new ViewSheet(m.Doc, 101, "B"));
        m.Add(new Viewport(m.Doc, 304, second.Id) { ViewId = other.DraftingViewId });
        ImportLinkRecord moved = ManagedFrameRepository.GetImportLinksForSheet(m.Doc, m.Sheet.Id).Single();
        Assert(moved.LinkGuid == m.X.LinkGuid && moved.LinkResolutionError != null &&
            ManagedFrameRepository.GetImportLinksForSheet(m.Doc, second.Id).Count == 0, "a moved frame hid the link from its own sheet");
        Reject<LinkFramesUnresolvedException>(m, moved.RequireResolved);
        m.Add(new Viewport(m.Doc, 204, m.Sheet.Id) { ViewId = first.DraftingViewId });
        moved = ManagedFrameRepository.GetImportLinksForSheet(m.Doc, m.Sheet.Id).Single();
        Assert(moved.LinkResolutionError != null, "frames on two sheets were accepted");
        Reject<LinkFramesUnresolvedException>(m, () => ManagedFrameRepository.FindImportLink(m.Doc, m.X.SourcePath, second.Id));
        ImportLinkRecord healthy = new ImportLinkRecord { LinkGuid = new Guid(9, 0, 0, new byte[8]), SourcePath = m.X.SourcePath, SheetId = second.Id };
        ManagedFrameRepository.UpsertImportLink(m.Doc, healthy);
        ManagedFrameRepository.SaveLinkIndexIfChanged(m.Doc, healthy, new ManagedFrameRecord[0], ElementId.InvalidElementId);
        Assert(ManagedFrameRepository.FindImportLink(m.Doc, m.X.SourcePath, second.Id).LinkGuid == healthy.LinkGuid,
            "an unresolved link on another sheet blocked a healthy one");
        Model old = new Model(false);
        ManagedFrameRecord legacy = old.Place(old.X, 201);
        old.Doc.Delete(legacy.ViewportId);
        old.Doc.SharedForTests = true;
        Assert(old.Read(old.X).SheetId == ElementId.InvalidElementId, "invalid legacy frame used old sheet number");
    }

    private static void DuplicateIndexedStorage()
    {
        Model m = new Model(true);
        DataStorage original = ManagedFrameRepository.FindImportLinkStorage(m.Doc, m.X.LinkGuid);
        DataStorage duplicate = DataStorage.Create(m.Doc);
        foreach (Guid guid in new[] { new Guid("793D38A2-7CCD-43B0-BB64-75D4BE90F00F"), new Guid("957c6467-dfb7-4071-ac2e-dc774a12d7be") })
            duplicate.SetEntity(original.GetEntity(Schema.Lookup(guid)));
        IList<ImportLinkRecord> links = ManagedFrameRepository.GetImportLinksForSheet(m.Doc, m.Sheet.Id);
        Assert(links.Count == 2 && links.All(item => item.LinkResolutionError != null), "duplicate storage hid a known sheet");
        foreach (ImportLinkRecord link in links) Reject<LinkFramesUnresolvedException>(m, link.RequireResolved);
    }

    private static void ScanCounts()
    {
        foreach (bool shared in new[] { false, true })
        {
            Model m = new Model(shared);
            for (int i = 1; i <= 8; i++)
            {
                ImportLinkRecord link = i == 1 ? m.X : m.Link(i, m.Sheet);
                ManagedFrameRecord frame = m.Place(link, 200 + i * 10);
                m.Note(link, frame, 500 + i, 0, GeneratedTextNoteRole.Body);
                if (i != 1 && i != 8) continue;
                AssertScans(m, () => Assert(ManagedFrameRepository.GetImportLinks(m.Doc).Count == i, "missing links"));
                AssertScans(m, () => Assert(m.Frames(link).Single().FrameId == frame.FrameId, "missing frame"));
                if (shared) AssertScans(m, () => RwpStyleRepository.GetOrDefault(m.Doc, link.LinkGuid));
            }
        }
    }

    private static void AssertScans(Model m, Action read)
    {
        m.Doc.StorageScansForTests = m.Doc.TextScansForTests = m.Doc.ViewportScansForTests = 0;
        read();
        int expected = m.Doc.IsWorkshared ? 1 : 0;
        Assert(m.Doc.StorageScansForTests == 1 && m.Doc.TextScansForTests == expected && m.Doc.ViewportScansForTests == expected,
            "storage/text/viewport scans: " + m.Doc.StorageScansForTests + "/" + m.Doc.TextScansForTests + "/" + m.Doc.ViewportScansForTests);
    }

    private static void StandaloneStyleEvidence()
    {
        Model m = new Model(false);
        SetStyle(m, m.X);
        Schema schema = Schema.Lookup(new Guid("D1A324A2-223F-4D4E-8733-0F4E92309F4C"));
        DataStorage storage = m.Doc.ElementsForTests.OfType<DataStorage>().Single(item => item.GetEntity(schema).IsValid());
        Entity incomplete = new Entity(schema);
        incomplete.Set<string>(schema.GetField("LinkGuid"), m.X.LinkGuid.ToString("D"));
        storage.SetEntity(incomplete);
        ManageLinksCatalog catalog = ManageLinksCatalogService.Build(m.Doc, m);
        ManageLinksCatalogEntry row = catalog.Links.Single();
        Assert(!row.ResolutionUnavailable && !String.IsNullOrEmpty(row.PresetReadError) &&
            row.PresetName == "Unavailable: " + row.PresetReadError &&
            ManageLinksCatalogService.ToJson(catalog).Contains("\"presetName\": \"" + row.PresetName + "\""),
            "standalone preset evidence lost the error detail");
    }

    private static void UnreadableSource(bool shared)
    {
        Model m = new Model(shared);
        m.Place(m.X, 201);
        m.Record(m.X);
        Autodesk.Revit.UI.TaskDialog.ResetShowCountForTests();
        DocxImportService.BeforeRead = () => { throw new System.IO.IOException("read blocked"); };
        RefreshBatch batch;
        try { batch = LinkRefreshService.Execute(m.Doc, m.Sheet, new[] { m.Read(m.X) }, "RefreshSelected", Mutation.Update); }
        finally { DocxImportService.BeforeRead = null; }
        var row = batch.Links.Single();
        Assert(!row.Succeeded && !row.StopsBatch && row.CommittedWork == !shared &&
            row.Action == RevitWordImporter.Core.RefreshPlanAction.Blocked &&
            row.SourceAccess == RevitWordImporter.Core.SourceAccessState.Unreadable && row.RefreshInvariantUnchanged &&
            Transaction.StartCountForTests == (shared ? 0 : 1), "The Word read failure bypassed the planner or changed the model.");
        string message = "old";
        var status = RefreshSelectedCommand.Complete(batch, ref message, false);
        string reason = LinkStateText.SourceProblem(row.SourceAccess, false, row.SourcePath);
        Assert(status == Autodesk.Revit.UI.Result.Succeeded && message == "" && Autodesk.Revit.UI.TaskDialog.ShowCountForTests == 1 &&
            Autodesk.Revit.UI.TaskDialog.LastMainInstructionForTests == "\"file1.docx\" was not updated." &&
            Autodesk.Revit.UI.TaskDialog.LastMainContentForTests == reason +
                (shared ? "" : " The text on the sheet was not changed. This check was recorded.") &&
            Autodesk.Revit.UI.TaskDialog.LastExpandedContentForTests.Contains("Not updated - " + reason),
            "The actual read failure did not reach the correct dialog.");
        string json = System.IO.File.ReadAllText(Phase1ArtifactWriter.GetPath(RefreshEvidence.BatchFileName));
        Assert(json.Contains("\"blockedCount\": 1,") && json.Contains("\"failedCount\": 0,") &&
            json.Contains("\"result\": \"FAILED\"") && json.Contains("\"committedWork\"") == shared &&
            json.Contains("\"outcomeNotConfirmed\"") == shared, "Wrong evidence for an unreadable Word file.");
    }

    private static void AuditChangedDuringSkip()
    {
        Model m = new Model(true);
        m.Place(m.X, 201);
        m.Record(m.X);
        DocxImportService.BeforeRead = () => LinkRenderStateRepository.RecordRefreshCheck(m.Doc, m.X.LinkGuid, "external");
        try
        {
            var row = LinkRefreshService.Execute(m.Doc, m.Sheet, new[] { m.Read(m.X) }, "RefreshSelected", Mutation.Update).Links.Single();
            Assert(row.Succeeded && !row.CommittedWork && !row.RefreshInvariantUnchanged &&
                !String.IsNullOrEmpty(row.BeforeFullSha256) && !String.IsNullOrEmpty(row.AfterFullSha256) &&
                row.BeforeFullSha256 != row.AfterFullSha256, "Shared skip ignored an audit change.");
        }
        finally { DocxImportService.BeforeRead = null; }
    }

    private static T ControlField<T>(ManageLinksDialog form, string field)
    {
        return (T)typeof(ManageLinksDialog).GetField(field,
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(form);
    }

    private static void ManageActions(bool shared, bool blocked)
    {
        Model m = new Model(shared);
        m.Place(m.X, 201);
        m.Link(2, m.Sheet);
        if (shared && blocked) m.Doc.SetPathNameForTests(Document.CentralFile);
        m.Doc.IsModelInCloud = blocked && !shared;
        var catalog = ManageLinksCatalogService.Build(m.Doc, m);
        string json = ManageLinksCatalogService.ToJson(catalog);
        bool all = !shared && !blocked;
        Assert(catalog.IsWorkshared == shared && catalog.MutationActionsEnabled == all &&
            catalog.UpdateActionsEnabled == !blocked &&
            json.Contains("\"mutationActionsEnabled\": " + all.ToString().ToLowerInvariant()) &&
            json.Contains("\"updateActionsEnabled\": " + (!blocked).ToString().ToLowerInvariant()), "Catalog permissions");
        string banner = blocked ? (shared
            ? "Word Importer can't change this model. Open your local copy of the central model, then try again."
            : "Word Importer can't change models on Revit Server or in the cloud. You can still use Frame Report and Manage Links.")
            : shared ? "This project is workshared. You can update text here. Other changes aren't available." : "";
        catalog.Sheets.Single().LegacyCleanupRequiredCount = 1;
        catalog.Sheets.Single().UnassignedShellCount = 1;
        using (var form = new ManageLinksDialog(m.Doc, catalog, ""))
        {
            Assert(ControlField<System.Windows.Forms.Label>(form, "_status").Text == banner, "Wrong banner");
            var update = ControlField<System.Windows.Forms.Button>(form, "_refreshSelectedButton");
            var sheet = ControlField<System.Windows.Forms.Button>(form, "_refreshSheetButton");
            var delete = ControlField<System.Windows.Forms.Button>(form, "_deleteButton");
            var tabs = ControlField<System.Windows.Forms.TabControl>(form, "_tabs");
            var tips = ControlField<System.Windows.Forms.ToolTip>(form, "_actionToolTip");
            foreach (int index in new[] { 0, 1, 0 })
            {
                tabs.SelectedIndex = index;
                var grid = ControlField<System.Windows.Forms.DataGridView>(form, index == 0 ? "_sheetGrid" : "_sourceGrid");
                grid.ClearSelection();
                Assert(!update.Enabled && !sheet.Enabled && !delete.Enabled, "Empty selection");
                grid.Rows[0].Selected = true;
                Assert(update.Enabled == !blocked && sheet.Enabled == !blocked && delete.Enabled == all, "Update or delete");
                foreach (string field in new[] { "_reassignButton", "_assignButton", "_cleanupButton", "_assignLegacyButton" })
                {
                    var button = ControlField<System.Windows.Forms.Button>(form, field);
                    Assert(button.Enabled == (all && index == 0), "Frame action " + field + " tab " + index);
                    if (shared) Assert(tips.GetToolTip(button) == "Not available in workshared models.", field);
                }
                if (shared) Assert(tips.GetToolTip(delete) == "Not available in workshared models." &&
                    update.Parent.Controls.OfType<System.Windows.Forms.Label>().Single().Text == "Not available in workshared models.",
                    "Disabled action hint");
            }
        }
    }

    private static void ManageSelection()
    {
        var m = new Model(true);
        m.Place(m.X, 201);
        m.Record(m.X);
        var other = m.Add(new ViewSheet(m.Doc, 101, "B"));
        var wrong = m.Link(2, other);
        int reads = 0;
        DocxImportService.BeforeRead = () => reads++;
        try
        {
            foreach (var op in new[] { ManageLinksOperation.Update, ManageLinksOperation.UpdateChangedOnSheet })
            {
                string message = "old";
                var request = new ManageLinksRequest { Operation = op, LinkGuid = m.X.LinkGuid,
                    SheetId = m.Sheet.Id.Value, SourcePath = m.X.SourcePath };
                m.Doc.IsDetached = true;
                Autodesk.Revit.UI.TaskDialog.ResetShowCountForTests();
                Assert(ManageLinksCommand.Update(m.Doc, request, ref message) == null &&
                    Autodesk.Revit.UI.TaskDialog.ShowCountForTests == 1 && message == "" &&
                    Autodesk.Revit.UI.TaskDialog.LastMainInstructionForTests == LinkStateText.LocalCopyRequired, "No recheck after close");
                m.Doc.IsDetached = false;
                request.SheetId = other.Id.Value;
                message = "old";
                Assert(ManageLinksCommand.Update(m.Doc, request, ref message) == null &&
                    Autodesk.Revit.UI.TaskDialog.ShowCountForTests == 2 && message == "" &&
                    Autodesk.Revit.UI.TaskDialog.LastMainInstructionForTests == LinkStateText.NoUpdate, "Used request sheet alone");
                request.SheetId = m.Sheet.Id.Value;
                request.LinkGuid = Guid.NewGuid();
                message = "old";
                Assert(ManageLinksCommand.Update(m.Doc, request, ref message) == null &&
                    Autodesk.Revit.UI.TaskDialog.ShowCountForTests == 3 && message == "", "Missing link replaced");
                request.LinkGuid = m.X.LinkGuid;
                var targets = new[] { m.Read(m.X), m.Read(wrong) };
                var batch = LinkRefreshService.Execute(m.Doc, m.Sheet, targets, "RefreshAllChanged", Mutation.UpdateSheet);
                Assert(batch.BlockReason != null && reads == 0 && Transaction.StartCountForTests == 0, "Partial cross-sheet update");
                targets[1].SheetId = m.Sheet.Id;
                batch = LinkRefreshService.Execute(m.Doc, m.Sheet, targets, "RefreshAllChanged", Mutation.UpdateSheet);
                Assert(batch.BlockReason != null && reads == 0 && Transaction.StartCountForTests == 0, "Trusted stale sheet membership");
                batch = ManageLinksCommand.Update(m.Doc, request, ref message);
                Assert(batch.Links.Single().LinkGuid == m.X.LinkGuid && batch.Links.Single().Succeeded &&
                    reads == 1 && Transaction.StartCountForTests == 0, "Manage did not update the selected sheet");
                reads = 0;
            }

            // The catalog shows a normalized path even when the stored one is not.
            Schema schema = Schema.Lookup(new Guid("793D38A2-7CCD-43B0-BB64-75D4BE90F00F"));
            DataStorage storage = ManagedFrameRepository.FindImportLinkStorage(m.Doc, m.X.LinkGuid);
            Entity stored = storage.GetEntity(schema);
            stored.Set<string>(schema.GetField("SourcePath"), System.IO.Path.GetDirectoryName(m.X.SourcePath) + @"\.\file1.docx");
            storage.SetEntity(stored);
            var entry = ManageLinksCatalogService.Build(m.Doc, m).Links.Single(item => item.LinkGuid == m.X.LinkGuid);
            string text = "";
            Assert(entry.SourcePath != m.Read(m.X).SourcePath && ManageLinksCommand.Update(m.Doc, new ManageLinksRequest {
                Operation = ManageLinksOperation.Update, LinkGuid = entry.LinkGuid, SheetId = entry.SheetId, SourcePath = entry.SourcePath },
                ref text) != null, "Refused an update because the stored path is written differently");
        }
        finally { DocxImportService.BeforeRead = null; }
    }

    private static void SnapshotAndCatalog(bool shared)
    {
        Model m = new Model(shared);
        m.Place(m.X, 201);
        m.Record(m.X);
        ImportLinkRecord link = m.Read(m.X);
        string before = LinkStateSnapshotService.CaptureRefreshInvariant(m.Doc, link).Sha256;
        int writes = m.Doc.WritesForTests;
        var result = LinkRefreshService.Execute(m.Doc, m.Sheet, new[] { link }, "RefreshSelected", Mutation.Update).Links.Single();
        Assert(result.Succeeded && result.CommittedWork == !shared && result.RefreshInvariantUnchanged &&
            result.BeforeInvariantSha256 == before && !String.IsNullOrEmpty(before) &&
            (result.BeforeFullSha256 == result.AfterFullSha256) == shared &&
            Transaction.StartCountForTests == (shared ? 0 : 1) && (m.Doc.WritesForTests == writes) == shared,
            "Skip changed the wrong fields, or opened the wrong number of transactions.");
        LinkRenderStateRepository.RecordRefreshCheck(m.Doc, link.LinkGuid, "audit-only");
        Assert((before != LinkStateSnapshotService.CaptureRefreshInvariant(m.Doc, m.Read(link)).Sha256) == shared,
            "Audit must be in the shared invariant only.");
        var catalog = ManageLinksCatalogService.Build(m.Doc, m);
        var row = catalog.Links.Single();
        string json = ManageLinksCatalogService.ToJson(catalog);
        Assert(!String.IsNullOrEmpty(row.LastSuccessfulRenderUtc) && row.SourceFreshness.Evaluated &&
            json.Contains("\"lastSuccessfulRenderUtc\": \"" + row.LastSuccessfulRenderUtc + "\"") &&
            json.Contains("\"sourceShaFreshness\": \"" + row.SourceFreshness.DisplayName + "\"") &&
            json.Contains("\"lastRefreshCheckUtc\"") == !shared && json.Contains("\"lastRefreshResult\"") == !shared &&
            json.Contains("audit-only") == !shared && (shared ? row.LastRefreshResult == null && row.LastRefreshCheckUtc == null
                : row.LastRefreshResult == "audit-only" && !String.IsNullOrEmpty(row.LastRefreshCheckUtc)),
            "Catalog lost freshness or exposed the wrong audit fields.");
    }

    private static void RawSnapshotIndex()
    {
        Model m = new Model(true);
        m.Place(m.X, 201);
        m.Place(m.X, 301);
        foreach (bool shared in new[] { true, false })
        {
            m.Doc.SharedForTests = shared;
            ImportLinkRecord link = m.Read(m.X);
            string before = LinkStateSnapshotService.CaptureRefreshInvariant(m.Doc, link).Sha256;
            link.FrameUniqueIds = link.FrameUniqueIds.Reverse().ToList();
            Assert(before != LinkStateSnapshotService.CaptureRefreshInvariant(m.Doc, link).Sha256, "Raw UID order lost.");
            link = m.Read(m.X);
            link.TextTypeUniqueId = m.Custom.UniqueId;
            Assert(before != LinkStateSnapshotService.CaptureRefreshInvariant(m.Doc, link).Sha256, "Raw type UID lost.");
            link = m.Read(m.X);
            link.SheetUniqueId = m.Custom.UniqueId;
            Assert(before != LinkStateSnapshotService.CaptureRefreshInvariant(m.Doc, link).Sha256, "Raw sheet UID lost.");
        }
    }

    private static void MissingSnapshots()
    {
        Model m = new Model(true);
        m.Doc.Delete(m.Place(m.X, 201).ViewportId);
        var result = LinkRefreshService.Execute(m.Doc, m.Sheet, new[] { m.Read(m.X) }, "RefreshSelected", Mutation.Update).Links.Single();
        Assert(!result.RefreshInvariantUnchanged && String.IsNullOrEmpty(result.BeforeFullSha256) &&
            String.IsNullOrEmpty(result.AfterFullSha256) && !result.Succeeded && Transaction.StartCountForTests == 0,
            "Two unreadable states are not evidence of equality.");
    }

    private static void StandaloneStateFailure()
    {
        Model m = new Model(false);
        m.Place(m.X, 201);
        Schema schema = Schema.Lookup(new Guid("C9E6F1A2-598F-4E97-8D73-1A06CF0BD104"));
        Entity incomplete = new Entity(schema);
        incomplete.Set<int>(schema.GetField("StateVersion"), 1);
        ManagedFrameRepository.FindImportLinkStorage(m.Doc, m.X.LinkGuid).SetEntity(incomplete);
        bool failed = false;
        try { ManageLinksCatalogService.Build(m.Doc, m); }
        catch (Exception) { failed = true; }
        Assert(failed, "a standalone link with an unreadable state was listed as a link without frames");
        m.Doc.SharedForTests = true;
        Assert(ManageLinksCatalogService.Build(m.Doc, m).Links.Single().ResolutionUnavailable, "a shared read failure hid the other links");
    }

    private static void RetryAfterCancel()
    {
        Model m = new Model(false);
        m.Place(m.X, 201);
        m.Doc.SharedForTests = true;
        ImportLinkRecord link = m.Read(m.X);
        m.Record(link);
        Assert(m.Read(m.X).HasLinkIndex, "the first render did not save the link index");
        ManagedFrameRepository.FindImportLinkStorage(m.Doc, link.LinkGuid)
            .SetEntity(new Entity(Schema.Lookup(new Guid("957c6467-dfb7-4071-ac2e-dc774a12d7be"))));
        Assert(link.HasLinkIndex && !m.Read(m.X).HasLinkIndex, "the cancelled write was not reproduced");
        m.Record(link);
        Assert(m.Read(m.X).HasLinkIndex, "a retry after a cancelled transaction did not save the link index");
    }

    private static void NullProjectIds()
    {
        Model m = new Model(false);
        ManagedFrameRecord frame = m.Place(m.X, 201);
        Schema schema = Schema.Lookup(new Guid("54B0714A-1A70-4A83-902C-652442B7D2D9"));
        Entity entity = m.Project.GetEntity(schema);
        entity.Set<IList<ElementId>>(schema.GetField("ManagedFrameIds"), null);
        m.Project.SetEntity(entity);
        Assert(m.Frames(m.X).Count == 0, "null project ids did not read as empty");
        ManagedFrameRepository.MergeProjectIndex(m.Doc, frame.FrameId);
        Assert(m.Frames(m.X).Single().FrameId == frame.FrameId, "merge failed with null project ids");
    }

    private static void BadViewport(bool multiple)
    {
        Model m = new Model(true);
        ManagedFrameRecord a = m.Place(m.X, 201);
        if (multiple) m.Add(new Viewport(m.Doc, 204, m.Sheet.Id) { ViewId = a.DraftingViewId });
        else m.Doc.Delete(a.ViewportId);
        Reject<LinkFramesUnresolvedException>(m, () => m.Frames(m.X));
        Assert(ManagedFrameRepository.GetImportLinksForSheet(m.Doc, m.Sheet.Id).Single().LinkResolutionError != null &&
            ManagedFrameRepository.GetManagedFrames(m.Doc).Single().ViewportId == ElementId.InvalidElementId,
            "bad viewport hid a known sheet or kept a stale viewport");
    }

    private static void DuplicateFrame()
    {
        Model m = new Model(true);
        ManagedFrameRecord first = m.Place(m.X, 201);
        ManagedFrameRecord other = m.Place(m.X, 301);
        other.FrameGuid = first.FrameGuid;
        ManagedFrameRepository.RegisterManagedFrame(m.Doc, other);
        Reject<LinkFramesUnresolvedException>(m, () => m.Frames(m.X));
        Assert(ManagedFrameRepository.GetImportLinksForSheet(m.Doc, m.Sheet.Id).Single().LinkResolutionError != null,
            "duplicate frame hid a known sheet");
    }

    private static void CorruptIndex(string field, string value)
    {
        Model m = new Model(true);
        m.Place(m.X, 201);
        Schema schema = Schema.Lookup(new Guid("957c6467-dfb7-4071-ac2e-dc774a12d7be"));
        DataStorage storage = ManagedFrameRepository.FindImportLinkStorage(m.Doc, m.X.LinkGuid);
        if (field == null)
        {
            SchemaBuilder builder = new SchemaBuilder(schema.GUID);
            builder.SetSchemaName("Other");
            builder.Finish();
        }
        else
        {
            m.Add(new ViewSheet(m.Doc, 101, "B"));
            Entity entity = storage.GetEntity(schema);
            entity.Set<string>(schema.GetField(field), value);
            storage.SetEntity(entity);
        }
        int before = m.Doc.WritesForTests;
        ImportLinkRecord bad = m.Read(m.X);
        ManageLinksCatalogEntry row = ManageLinksCatalogService.Build(m.Doc, m).Links.Single();
        Assert(row.ResolutionUnavailable && !String.IsNullOrEmpty(row.PresetReadError) && row.PresetName == "Unavailable",
            "catalog dropped or misreported unresolved link");
        ViewSheet saved = m.Doc.GetElement(value ?? String.Empty) as ViewSheet;
        Assert(bad.LinkResolutionError != null && bad.SheetId == (saved == null ? ElementId.InvalidElementId : saved.Id) && m.Doc.WritesForTests == before,
            "bad index did not leave an unavailable row");
        Reject<LinkFramesUnresolvedException>(m, () => m.Frames(m.X));
        Reject<LinkFramesUnresolvedException>(m, () => ManagedFrameRepository.FindImportLink(m.Doc, m.X.SourcePath, m.Sheet.Id));
        m.Doc.SharedForTests = false;
        if (field == null)
        {
            Reject<LinkFramesUnresolvedException>(m, () => ManagedFrameRepository.MergeProjectIndex(m.Doc));
            Reject<LinkFramesUnresolvedException>(m, () => LinkLifecycleService.DeleteLink(m.Doc, m.X.LinkGuid));
        }
        else
        {
            ManagedFrameRepository.MergeProjectIndex(m.Doc);
            Assert(m.Project != null && ManagedFrameRepository.GetManagedFrames(m.Doc).Count == 1, "sheet failure discarded readable frame UIDs");
        }
    }

    private static void Renumbered()
    {
        Model m = new Model(true);
        ManagedFrameRecord old = m.Place(m.X, 201);
        TextNote text = m.Note(m.X, old, 401, 0, GeneratedTextNoteRole.Body);
        string baseline = m.Record(m.X);
        m.Doc.Delete(old.ViewportId);
        m.Doc.Delete(old.DraftingViewId);
        m.Doc.Delete(m.Sheet.Id);
        m.Doc.Delete(m.Type.Id);
        ViewSheet sheet = m.Add(new ViewSheet(m.Doc, 1100, "other") { UniqueId = m.Sheet.UniqueId });
        ViewDrafting view = m.Add(new ViewDrafting(m.Doc, 1202, 1) { UniqueId = "uid-202" });
        Viewport viewport = m.Add(new Viewport(m.Doc, 1203, sheet.Id) { ViewId = view.Id, UniqueId = "uid-203" });
        m.Doc.GetElement(old.FrameId).OwnerViewId = view.Id;
        text.OwnerViewId = view.Id;
        TextNoteType type = m.Add(new TextNoteType(m.Doc, 17001) { UniqueId = m.Type.UniqueId });
        foreach (BuiltInParameter key in new[] { BuiltInParameter.TEXT_SIZE, BuiltInParameter.TEXT_FONT })
            type.SetForTests(key, m.Type.get_Parameter(key));
        text.SetTypeIdForTests(type.Id);
        int writes = m.Doc.WritesForTests;
        ImportLinkRecord link = m.Read(m.X);
        ManagedFrameRecord frame = ManagedFrameRepository.GetManagedFramesForLink(m.Doc, sheet.Id, link.LinkGuid).Single();
        Assert(link.SheetId == sheet.Id && frame.ViewportId == viewport.Id && frame.DraftingViewId == view.Id &&
            frame.TextNoteId == text.Id && RwpStyleRepository.GetOrDefault(m.Doc, link.LinkGuid).TextTypeId == type.Id &&
            m.Hash(link, new[] { frame }) == baseline && writes == m.Doc.WritesForTests, "renumbered references did not round trip");
    }

    private static void StandaloneInIndexedSession()
    {
        Model m = new Model(true);
        ManagedFrameRepository.DeleteImportLink(m.Doc, m.X.LinkGuid);
        m.Doc.SharedForTests = false;
        ImportLinkRecord legacy = m.Link(2, m.Sheet);
        m.Link(3, m.Sheet);
        SetStyle(m, legacy);
        m.Doc.StorageScansForTests = 0;
        Assert(ManagedFrameRepository.GetImportLinks(m.Doc).Count == 2 && m.Doc.StorageScansForTests == 1,
            "loaded schema caused a storage scan per link");
        m.Place(legacy, 201);
        Assert(m.Project != null && !m.Read(legacy).HasLinkIndex, "loaded schema changed standalone registration");
        ManagedFrameRecord copy = m.MakeFrame(301);
        FrameLinkMetadata.Attach((FamilyInstance)m.Doc.GetElement(copy.FrameId), legacy.LinkGuid);
        Assert(ManagedFrameRepository.IsRegistered(m.Doc, copy.FrameId), "a session schema changed the standalone updater");
        m.Doc.SharedForTests = true;
        Assert(!ManagedFrameRepository.IsRegistered(m.Doc, copy.FrameId), "shared updater accepted a copy");
        m.Record(m.Read(legacy));
        m.Doc.SharedForTests = false;
        Assert(!ManagedFrameRepository.IsRegistered(m.Doc, copy.FrameId), "detached updater accepted a copy");
    }

    private static void MissingTypeUid()
    {
        Model m = new Model(true);
        SetStyle(m, m.X);
        Reject<InvalidOperationException>(m, () => RwpStyleRepository.GetOrDefault(m.Doc, m.X.LinkGuid));
        m.Doc.SharedForTests = false;
        Reject<InvalidOperationException>(m, () => LinkLifecycleService.DeleteLink(m.Doc, m.X.LinkGuid));
        Assert(Transaction.StartCountForTests == 0, "unresolved style opened a transaction");
    }

    private static void DuplicateStorage()
    {
        Model m = new Model(false);
        DataStorage original = ManagedFrameRepository.FindImportLinkStorage(m.Doc, m.X.LinkGuid);
        Schema schema = Schema.Lookup(new Guid("793D38A2-7CCD-43B0-BB64-75D4BE90F00F"));
        DataStorage.Create(m.Doc).SetEntity(original.GetEntity(schema));
        Assert(ManagedFrameRepository.FindImportLink(m.Doc, m.X.SourcePath, m.Sheet.Id).LinkGuid == m.X.LinkGuid &&
            ManagedFrameRepository.FindImportLinkStorage(m.Doc, m.X.LinkGuid) == original, "standalone first-match behavior changed");
        m.Doc.SharedForTests = true;
        Reject<LinkFramesUnresolvedException>(m, () => ManagedFrameRepository.SaveLinkIndexIfChanged(m.Doc, m.X, new ManagedFrameRecord[0], m.Type.Id));
        Reject<LinkFramesUnresolvedException>(m, () => ManagedFrameRepository.FindImportLink(m.Doc, m.X.SourcePath, m.Sheet.Id));
        Assert(ManageLinksCatalogService.Build(m.Doc, m).Links.Count(item => item.ResolutionUnavailable) == 2, "duplicate links not isolated");
    }

    private static void StyleConflict()
    {
        Model m = new Model(false);
        ManagedFrameRecord a = m.Place(m.X, 201);
        m.Note(m.X, a, 401, 0, GeneratedTextNoteRole.Body);
        m.Note(m.X, a, 402, 1, GeneratedTextNoteRole.Body).SetTypeIdForTests(m.Custom.Id);
        m.Doc.SharedForTests = true;
        Reject<InvalidOperationException>(m, () => RwpStyleRepository.GetOrDefault(m.Doc, m.X.LinkGuid));
        Assert(ManageLinksCatalogService.Build(m.Doc, m).Links.Single().ResolutionUnavailable, "ambiguous text type reported as usable");
    }

    private static void LegacyRecovery()
    {
        Model m = new Model(false);
        ImportLinkRecord y = m.Link(2, m.Sheet);
        SetStyle(m, y);
        m.Doc.SharedForTests = true;
        m.Place(m.Read(m.X), 201);
        ImportLinkRecord second = m.Read(y);
        Assert(second.LinkIndexResolved && !second.HasLinkIndex && second.EffectiveTextTypeId == m.Custom.Id, "second legacy type not recovered");
        m.Doc.Delete(m.Custom.Id);
        Reject<InvalidOperationException>(m, () => m.Read(y).RequireResolved());
        Assert(m.Read(m.X).LinkIndexResolved, "unrelated resolution failure leaked");
    }

    private static void DeletedStorage()
    {
        Model m = new Model(true);
        ImportLinkRecord saved = m.Read(m.X);
        ManagedFrameRepository.DeleteImportLink(m.Doc, saved.LinkGuid);
        Reject<LinkFramesUnresolvedException>(m, () => ManagedFrameRepository.UpsertImportLink(m.Doc, saved));
    }

    private static void RawFrameTextSafety()
    {
        RawFrameTextSafety(true);
        RawFrameTextSafety(false);
    }

    private static void RawFrameTextSafety(bool shared)
    {
        Model sameView = new Model(shared);
        ManagedFrameRecord frame = sameView.Place(sameView.X, 201);
        TextNote note = sameView.Add(new TextNote(sameView.Doc, 901) { OwnerViewId = frame.DraftingViewId });
        frame.TextNoteId = note.Id;
        ManagedFrameRepository.RegisterManagedFrame(sameView.Doc, frame);
        IList<ManagedFrameRecord> frames = sameView.Frames(sameView.X);
        int writes = sameView.Doc.WritesForTests;
        Reject<UnidentifiedFrameTextException>(sameView, () => ManagedFrameRepository.RequireIdentifiableFrameText(sameView.Doc, sameView.Sheet.Id, frames));
        Assert(sameView.Doc.WritesForTests == writes, "unidentified registered-view text check wrote to the model");

        Model secondSlot = new Model(shared);
        frame = secondSlot.Place(secondSlot.X, 201);
        note = secondSlot.Add(new TextNote(secondSlot.Doc, 902) { OwnerViewId = frame.DraftingViewId });
        FamilyInstance instance = secondSlot.Doc.GetElement(frame.FrameId) as FamilyInstance;
        FrameMetadata.Attach(instance, note.Id);
        Reject<UnidentifiedFrameTextException>(secondSlot, () => ManagedFrameRepository.RequireIdentifiableFrameText(secondSlot.Doc, secondSlot.Sheet.Id, secondSlot.Frames(secondSlot.X)));

        Model otherView = new Model(shared);
        frame = otherView.Place(otherView.X, 201);
        ViewDrafting unrelated = otherView.Add(new ViewDrafting(otherView.Doc, 777, 1));
        frame.TextNoteId = otherView.Add(new TextNote(otherView.Doc, 903) { OwnerViewId = unrelated.Id }).Id;
        ManagedFrameRepository.RegisterManagedFrame(otherView.Doc, frame);
        ManagedFrameRepository.RequireIdentifiableFrameText(otherView.Doc, otherView.Sheet.Id, otherView.Frames(otherView.X));

        Model otherLink = new Model(shared);
        frame = otherLink.Place(otherLink.X, 201);
        ImportLinkRecord foreign = otherLink.Link(2, otherLink.Sheet);
        TextNote foreignNote = otherLink.Add(new TextNote(otherLink.Doc, 904) { OwnerViewId = frame.DraftingViewId });
        GeneratedTextNoteMetadata.Attach(foreignNote, foreign.LinkGuid, frame.FrameGuid, 0, GeneratedTextNoteRole.Body);
        frame.TextNoteId = foreignNote.Id;
        ManagedFrameRepository.RegisterManagedFrame(otherLink.Doc, frame);
        ManagedFrameRepository.RequireIdentifiableFrameText(otherLink.Doc, otherLink.Sheet.Id, otherLink.Frames(otherLink.X));

        Model owned = new Model(shared);
        frame = owned.Place(owned.X, 201);
        frame.TextNoteId = owned.Note(owned.X, frame, 907, 0, GeneratedTextNoteRole.Body).Id;
        ManagedFrameRepository.RegisterManagedFrame(owned.Doc, frame);
        ManagedFrameRepository.RequireIdentifiableFrameText(owned.Doc, owned.Sheet.Id, owned.Frames(owned.X));

        Model deleted = new Model(shared);
        frame = deleted.Place(deleted.X, 201);
        frame.TextNoteId = new ElementId(905);
        ManagedFrameRepository.RegisterManagedFrame(deleted.Doc, frame);
        ManagedFrameRepository.RequireIdentifiableFrameText(deleted.Doc, deleted.Sheet.Id, deleted.Frames(deleted.X));
    }

    private static void PrepareRejectsUnidentifiedText()
    {
        PrepareRejectsUnidentifiedText(true);
        PrepareRejectsUnidentifiedText(false);
    }

    private static void PrepareRejectsUnidentifiedText(bool shared)
    {
        Model m = new Model(shared);
        ManagedFrameRecord frame = m.Place(m.X, 201);
        m.Record(m.X);
        Assert(new LinkRenderCore().Prepare(m.Doc, m.Read(m.X)).Decision.Action == RevitWordImporter.Core.RefreshPlanAction.Skip,
            "The unchanged fixture must skip before an unmarked note is registered.");
        TextNote note = m.Add(new TextNote(m.Doc, 906) { OwnerViewId = frame.DraftingViewId });
        frame.TextNoteId = note.Id;
        ManagedFrameRepository.RegisterManagedFrame(m.Doc, frame);
        int writes = m.Doc.WritesForTests;
        Reject<UnidentifiedFrameTextException>(m, () => new LinkRenderCore().Prepare(m.Doc, m.Read(m.X)));
        Assert(m.Doc.WritesForTests == writes && Transaction.StartCountForTests == 0, "no-change Prepare did not stop before writes and transactions");
    }

    private static void SourceRecheckReachesTheFile()
    {
        Model m = new Model(true);
        DocxSourceSnapshot source = new DocxSourceSnapshot { SourcePath = m.X.SourcePath };
        LinkRenderCore.RequireUnchanged(m.X, source);
        source.SourceHash = "stale";
        Reject<DocxSourceChangedException>(m, () => LinkRenderCore.RequireUnchanged(m.X, source));
        Reject<DocxSourceChangedException>(m, () => LinkRenderCore.RequireUnchanged(m.X, new DocxSourceSnapshot { SourcePath = "other.docx" }));
    }

    private static void PrimaryNote()
    {
        Model m = new Model(true);
        ManagedFrameRecord a = m.Place(m.X, 201);
        m.Note(m.X, a, 401, -2, GeneratedTextNoteRole.Body);
        Assert(m.Frames(m.X).Single().TextNoteId == ElementId.InvalidElementId, "mark became primary");
        m.Note(m.X, a, 402, 1, GeneratedTextNoteRole.Body);
        m.Note(m.X, a, 403, 0, GeneratedTextNoteRole.Body);
        TextNote label = m.Note(m.X, a, 404, 0, GeneratedTextNoteRole.Label);
        Assert(m.Frames(m.X).Single().TextNoteId == label.Id, "label was not first");
        m.Note(m.X, a, 405, 0, GeneratedTextNoteRole.Label);
        ManagedFrameRecord ambiguous = m.Frames(m.X).Single();
        Assert(ambiguous.PrimaryAmbiguous && ambiguous.TextNoteId == ElementId.InvalidElementId, "ambiguous primary chosen");
        m.Doc.SharedForTests = false;
        Reject<LinkFramesUnresolvedException>(m, () => LinkLifecycleService.DeleteLink(m.Doc, m.X.LinkGuid));
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}

namespace RevitWordImporter.Docx
{
    internal sealed class DocxSourceSnapshot
    {
        public string SourcePath = "source.docx";
        public string SourceHash = "source";
        public object ReadResult = new object();
    }

    internal sealed class DocxImportService
    {
        public const string ParserVersion = "parser";
        internal static Action BeforeRead;
        public DocxSourceSnapshot ReadSnapshot(string path)
        {
            if (BeforeRead != null) BeforeRead();
            return new DocxSourceSnapshot { SourcePath = path };
        }
        public void RequireUnchanged(DocxSourceSnapshot source)
        {
            if (source.SourceHash != "source") throw new DocxSourceChangedException("changed");
        }
    }
}

namespace RevitWordImporter.Revit
{
    internal sealed class NativeLayoutResult
    {
        public int OverflowParagraphCount { get; set; }
    }

    internal sealed class NativeLayoutRenderer
    {
        public static bool TryGetFrameBounds(FamilyInstance frame, View view, out BoundingBoxXYZ bounds)
        {
            bounds = new BoundingBoxXYZ { Min = new XYZ(0, 0, 0), Max = new XYZ(4, 5, 0) };
            return true;
        }

        public void Validate(Document document, ImportLinkRecord link, IList<ManagedFrameRecord> frames, object read, RwpStylePreset style) { }

        public NativeLayoutResult Render(Document document, ImportLinkRecord link, IList<ManagedFrameRecord> frames, object read, RwpStylePreset style)
        {
            return new NativeLayoutResult();
        }
    }
}
