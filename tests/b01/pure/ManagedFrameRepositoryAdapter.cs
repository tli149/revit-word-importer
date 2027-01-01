using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace RevitWordImporter.Revit
{
    // Test-only adapter: production receipt code still calls the production
    // repository seam, while this harness supplies only the Revit storage lookup.
    // The reflow tests add the link and frame queries the updater uses.  Each
    // of them stands for a native read, so each records an access on the
    // document first and a poisoned document rejects it.
    internal static class ManagedFrameRepository
    {
        private static readonly IDictionary<Document, IDictionary<Guid, DataStorage>> Links =
            new Dictionary<Document, IDictionary<Guid, DataStorage>>();

        // Link and frame records are keyed by native document identity, not
        // by Document.Equals: a test may hand the updater an invalid wrapper,
        // and Equals rejects those.
        private static readonly IDictionary<Guid, IList<ImportLinkRecord>> ImportLinks =
            new Dictionary<Guid, IList<ImportLinkRecord>>();
        private static readonly IDictionary<Guid, IDictionary<Guid, IList<ManagedFrameRecord>>> Frames =
            new Dictionary<Guid, IDictionary<Guid, IList<ManagedFrameRecord>>>();

        internal static int GetImportLinksCountForTests { get; private set; }

        internal static int UpsertImportLinkCountForTests { get; private set; }

        internal static Document LastUpsertDocumentForTests { get; private set; }

        internal static ImportLinkRecord LastUpsertedLinkForTests { get; private set; }

        internal static IList<ManagedFrameRecord> LastFramesForLinkForTests { get; private set; }

        // Thrown by RegisterManagedFrame when set, as a failure in the middle
        // of a lifecycle mutation would be.
        internal static Exception RegisterManagedFrameFaultForTests { get; set; }

        internal static Exception GetImportLinksFaultForTests { get; set; }

        internal static int ProjectIndexMergeCountForTests { get; private set; }

        internal static int LinkIndexSaveCountForTests { get; private set; }

        internal static IList<ManagedFrameRecord> LastIndexSaveFramesForTests { get; private set; }

        internal static void ResetForTests()
        {
            Links.Clear();
            ImportLinks.Clear();
            Frames.Clear();
            CopiesForTests.Clear();
            GetImportLinksCountForTests = 0;
            UpsertImportLinkCountForTests = 0;
            LastUpsertDocumentForTests = null;
            LastUpsertedLinkForTests = null;
            LastFramesForLinkForTests = null;
            RegisterManagedFrameFaultForTests = null;
            GetImportLinksFaultForTests = null;
            ProjectIndexMergeCountForTests = 0;
            LinkIndexSaveCountForTests = 0;
            LastIndexSaveFramesForTests = null;
        }

        internal static void AddImportLinkStorage(Document document, Guid linkGuid, DataStorage storage)
        {
            IDictionary<Guid, DataStorage> links;
            if (!Links.TryGetValue(document, out links))
            {
                links = new Dictionary<Guid, DataStorage>();
                Links[document] = links;
            }

            links[linkGuid] = storage;
        }

        internal static DataStorage FindImportLinkStorage(Document document, Guid linkGuid)
        {
            IDictionary<Guid, DataStorage> links;
            DataStorage storage;
            return document != null && Links.TryGetValue(document, out links) &&
                links.TryGetValue(linkGuid, out storage)
                ? storage
                : null;
        }

        internal static void AddImportLinkForTests(Document document, ImportLinkRecord link)
        {
            GetOrAdd(ImportLinks, document.NativeDocumentIdForTests).Add(link);
        }

        internal static void AddManagedFrameForTests(
            Document document,
            Guid linkGuid,
            ManagedFrameRecord frame)
        {
            IDictionary<Guid, IList<ManagedFrameRecord>> byLink;
            if (!Frames.TryGetValue(document.NativeDocumentIdForTests, out byLink))
            {
                byLink = new Dictionary<Guid, IList<ManagedFrameRecord>>();
                Frames[document.NativeDocumentIdForTests] = byLink;
            }

            IList<ManagedFrameRecord> frames;
            if (!byLink.TryGetValue(linkGuid, out frames))
            {
                frames = new List<ManagedFrameRecord>();
                byLink[linkGuid] = frames;
            }

            frames.Add(frame);
        }

        internal static IList<ImportLinkRecord> GetImportLinks(Document document)
        {
            document.RecordNativeAccess("ManagedFrameRepository.GetImportLinks");
            GetImportLinksCountForTests++;
            if (GetImportLinksFaultForTests != null)
            {
                document.RaiseForTests(GetImportLinksFaultForTests);
            }

            return new List<ImportLinkRecord>(GetOrAdd(ImportLinks, document.NativeDocumentIdForTests));
        }

        internal static IList<ImportLinkRecord> GetImportLinksForSheet(Document document, ElementId sheetId)
        {
            return GetImportLinks(document)
                .Where(link => link.SheetId == sheetId)
                .ToList();
        }

        // Every frame of the document, whichever link it is filed under; a
        // shell that belongs to no link is filed under Guid.Empty.
        internal static IList<ManagedFrameRecord> GetManagedFrames(Document document)
        {
            document.RecordNativeAccess("ManagedFrameRepository.GetManagedFrames");
            IDictionary<Guid, IList<ManagedFrameRecord>> byLink;
            return Frames.TryGetValue(document.NativeDocumentIdForTests, out byLink)
                ? byLink.Values.SelectMany(frames => frames).ToList()
                : new List<ManagedFrameRecord>();
        }

        // Records are held by reference, so a caller's change to a record is
        // already stored; this only stands for the native write.
        internal static void RegisterManagedFrame(Document document, ManagedFrameRecord record)
        {
            document.RecordNativeAccess("ManagedFrameRepository.RegisterManagedFrame");
            if (RegisterManagedFrameFaultForTests != null)
            {
                throw RegisterManagedFrameFaultForTests;
            }
        }

        // A copied frame keeps its tag but is not in the link's list.
        internal static readonly ISet<ElementId> CopiesForTests = new HashSet<ElementId>();

        internal static bool IsRegistered(Document document, ElementId id)
        {
            return !CopiesForTests.Contains(id) && GetManagedFrames(document).Any(item => item.FrameId == id);
        }

        internal static bool UsesLinkIndex(Document document, ImportLinkRecord link)
        {
            document.RecordNativeAccess("ManagedFrameRepository.UsesLinkIndex");
            return document.IsWorkshared || (link != null && link.HasLinkIndex);
        }

        internal static void MergeProjectIndex(Document document, ElementId added = null)
        {
            document.RecordNativeAccess("ManagedFrameRepository.MergeProjectIndex");
            ProjectIndexMergeCountForTests++;
            SyntheticCallLog.Add(SyntheticCallLog.ProjectMerge);
        }

        internal static bool SaveLinkIndexIfChanged(Document document, ImportLinkRecord link, IEnumerable<ManagedFrameRecord> frames, ElementId effectiveTextTypeId)
        {
            document.RecordNativeAccess("ManagedFrameRepository.SaveLinkIndexIfChanged");
            LinkIndexSaveCountForTests++;
            SyntheticCallLog.Add(SyntheticCallLog.LinkIndexSave);
            LastIndexSaveFramesForTests = frames as IList<ManagedFrameRecord> ?? (frames ?? Enumerable.Empty<ManagedFrameRecord>()).ToList();
            return false;
        }

        internal static bool DeleteImportLink(Document document, Guid linkGuid)
        {
            document.RecordNativeAccess("ManagedFrameRepository.DeleteImportLink");
            IList<ImportLinkRecord> links = GetOrAdd(ImportLinks, document.NativeDocumentIdForTests);
            ImportLinkRecord existing = links.FirstOrDefault(item => item.LinkGuid == linkGuid);
            return existing != null && links.Remove(existing);
        }

        internal static IList<ManagedFrameRecord> GetManagedFramesForLink(
            Document document,
            ElementId sheetId,
            Guid linkGuid)
        {
            document.RecordNativeAccess("ManagedFrameRepository.GetManagedFramesForLink");
            IDictionary<Guid, IList<ManagedFrameRecord>> byLink;
            IList<ManagedFrameRecord> frames;
            IList<ManagedFrameRecord> result = Frames.TryGetValue(document.NativeDocumentIdForTests, out byLink) &&
                byLink.TryGetValue(linkGuid, out frames)
                ? new List<ManagedFrameRecord>(frames)
                : new List<ManagedFrameRecord>();
            LastFramesForLinkForTests = result;
            return result;
        }

        internal static bool TryGetManagedFrame(
            Document document,
            ElementId frameId,
            out ManagedFrameRecord record)
        {
            document.RecordNativeAccess("ManagedFrameRepository.TryGetManagedFrame");
            record = null;
            IDictionary<Guid, IList<ManagedFrameRecord>> byLink;
            if (frameId == null || !Frames.TryGetValue(document.NativeDocumentIdForTests, out byLink))
            {
                return false;
            }

            record = byLink.Values
                .SelectMany(frames => frames)
                .FirstOrDefault(frame => frame.FrameId == frameId);
            return record != null;
        }

        internal static ImportLinkRecord FindImportLink(Document document, string path, ElementId sheetId)
        {
            return GetImportLinks(document).FirstOrDefault(item => item.SourcePath == path && item.SheetId == sheetId);
        }

        internal static void ValidateIndexWrite(Document document, ImportLinkRecord link, bool created)
        {
            document.RecordNativeAccess("ValidateIndexWrite");
        }

        internal static void StampSheetLink(Document document, ViewSheet sheet, Guid guid)
        {
            document.RecordNativeAccess("StampSheetLink");
        }

        internal static void RequireIdentifiableFrameText(Document document, ElementId sheetId, IList<ManagedFrameRecord> frames)
        {
            document.RecordNativeAccess("RequireIdentifiableFrameText");
        }

        internal static DataStorage UpsertImportLink(Document document, ImportLinkRecord record)
        {
            document.RecordNativeAccess("ManagedFrameRepository.UpsertImportLink");
            UpsertImportLinkCountForTests++;
            LastUpsertDocumentForTests = document;
            LastUpsertedLinkForTests = record;
            SyntheticCallLog.Add(SyntheticCallLog.LinkUpsert);
            IList<ImportLinkRecord> links = GetOrAdd(ImportLinks, document.NativeDocumentIdForTests);
            ImportLinkRecord existing = links.FirstOrDefault(item => item.LinkGuid == record.LinkGuid);
            if (existing == null)
            {
                links.Add(record);
            }
            else if (!Object.ReferenceEquals(existing, record))
            {
                links[links.IndexOf(existing)] = record;
            }

            return FindImportLinkStorage(document, record.LinkGuid);
        }

        private static IList<ImportLinkRecord> GetOrAdd(
            IDictionary<Guid, IList<ImportLinkRecord>> map,
            Guid key)
        {
            IList<ImportLinkRecord> list;
            if (!map.TryGetValue(key, out list))
            {
                list = new List<ImportLinkRecord>();
                map[key] = list;
            }

            return list;
        }
    }
}
