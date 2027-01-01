using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using RevitWordImporter.Core;

namespace RevitWordImporter.Revit
{
    /// <summary>
    /// Registration comes from the project and link indexes. Only the current
    /// frame tag determines ownership, including after detaching a model.
    /// </summary>
    internal static class ManagedFrameRepository
    {
        private static readonly Guid ProjectIndexSchemaGuid = new Guid("54B0714A-1A70-4A83-902C-652442B7D2D9");
        private static readonly Guid FrameSchemaGuid = new Guid("3B2A464D-F39B-44B4-B7B3-2D0065167A61");
        private static readonly Guid ImportLinkSchemaGuid = new Guid("793D38A2-7CCD-43B0-BB64-75D4BE90F00F");

        private const string ProjectIndexName = "RWP Project Index";
        private const string ProjectIndexSchemaName = "RwpPhase1ProjectIndex";
        private const string FrameSchemaName = "RwpPhase1ManagedFrame";
        private const string ImportLinkSchemaName = "RwpPhase1ImportLink";
        private const string SchemaVersionField = "SchemaVersion";
        private const string ManagedFrameIdsField = "ManagedFrameIds";
        private const string FrameGuidField = "FrameGuid";
        private const string TextNoteIdField = "TextNoteId";
        private const string DraftingViewIdField = "DraftingViewId";
        private const string ViewportIdField = "ViewportId";
        private const string FlowOrderField = "FlowOrder";
        private const string RequiredViewScaleField = "RequiredViewScale";
        private const string LinkGuidField = "LinkGuid";
        private const string SourcePathField = "SourcePath";
        private const string SourceHashField = "SourceHash";
        private const string SheetIdField = "SheetId";
        private const string ParserVersionField = "ParserVersion";
        private const string LastRefreshUtcTicksField = "LastRefreshUtcTicks";
        private static readonly Guid LinkIndexSchemaGuid = new Guid("957c6467-dfb7-4071-ac2e-dc774a12d7be");
        private static readonly Guid SheetLinkStampSchemaGuid = new Guid("6a5ba007-1918-4b63-8c1e-e1518c14cf1d");
        private const string LinkIndexSchemaName = "RwpLinkIndex";
        private const string SheetLinkStampSchemaName = "RwpSheetLinkStamp";
        private const string FrameUniqueIdsField = "FrameUniqueIds";
        private const string TextTypeUniqueIdField = "TextTypeUniqueId";
        private const string SheetUniqueIdField = "SheetUniqueId";
        private const int CurrentSchemaVersion = 1;

        public static void RegisterManagedFrame(Document document, ManagedFrameRecord record)
        {
            if (document == null || record == null || record.FrameId == ElementId.InvalidElementId)
            {
                throw new ArgumentException("A valid document and managed frame record are required.");
            }

            FamilyInstance frame = document.GetElement(record.FrameId) as FamilyInstance;
            if (frame == null)
            {
                throw new InvalidOperationException("The managed frame element no longer exists in this project.");
            }

            if (record.FrameGuid == Guid.Empty)
            {
                record.FrameGuid = Guid.NewGuid();
            }

            if (record.RequiredViewScale <= 0)
            {
                record.RequiredViewScale = 1;
            }

            Schema frameSchema = GetOrCreateFrameSchema();
            Entity frameEntity = new Entity(frameSchema);
            frameEntity.Set<string>(frameSchema.GetField(FrameGuidField), record.FrameGuid.ToString("D"));
            frameEntity.Set<ElementId>(frameSchema.GetField(TextNoteIdField), record.TextNoteId);
            frameEntity.Set<ElementId>(frameSchema.GetField(DraftingViewIdField), record.DraftingViewId);
            frameEntity.Set<ElementId>(frameSchema.GetField(ViewportIdField), record.ViewportId);
            frameEntity.Set<int>(frameSchema.GetField(FlowOrderField), record.FlowOrder);
            frameEntity.Set<int>(frameSchema.GetField(RequiredViewScaleField), record.RequiredViewScale);
            frame.SetEntity(frameEntity);

            MergeProjectIndex(document, record.FrameId);
        }

        public static bool TryGetManagedFrame(Document document, ElementId frameId, out ManagedFrameRecord record)
        {
            record = null;
            if (document == null || frameId == ElementId.InvalidElementId)
            {
                return false;
            }

            FamilyInstance frame = document.GetElement(frameId) as FamilyInstance;
            Schema schema = Schema.Lookup(FrameSchemaGuid);
            if (frame == null || schema == null)
            {
                return false;
            }

            Entity entity = frame.GetEntity(schema);
            if (!entity.IsValid())
            {
                return false;
            }

            Guid frameGuid;
            string frameGuidText = entity.Get<string>(schema.GetField(FrameGuidField));
            if (!Guid.TryParse(frameGuidText, out frameGuid))
            {
                return false;
            }

            record = new ManagedFrameRecord
            {
                FrameGuid = frameGuid,
                FrameId = frameId,
                TextNoteId = entity.Get<ElementId>(schema.GetField(TextNoteIdField)),
                DraftingViewId = entity.Get<ElementId>(schema.GetField(DraftingViewIdField)),
                ViewportId = entity.Get<ElementId>(schema.GetField(ViewportIdField)),
                FlowOrder = entity.Get<int>(schema.GetField(FlowOrderField)),
                RequiredViewScale = entity.Get<int>(schema.GetField(RequiredViewScaleField))
            };
            return true;
        }

        public static IList<ManagedFrameRecord> GetManagedFrames(Document document)
        {
            IList<ImportLinkRecord> links;
            return ReadFrames(document, out links);
        }

        private static IList<ManagedFrameRecord> ReadFrames(Document document, out IList<ImportLinkRecord> links)
        {
            DataStorage project;
            var sources = new List<DataStorage>();
            links = ReadIndexSources(document, out project, sources);
            return ResolveFrames(document, links, project, sources);
        }

        private static IList<ManagedFrameRecord> ResolveFrames(Document document, IList<ImportLinkRecord> links, DataStorage project, IList<DataStorage> sources)
        {
            List<ManagedFrameRecord> frames = new List<ManagedFrameRecord>();
            foreach (ElementId id in CombineFrameIds(document, ReadProjectIds(project), links, false))
            {
                ManagedFrameRecord frame;
                if (TryGetManagedFrame(document, id, out frame))
                {
                    frames.Add(frame);
                    continue;
                }
                FamilyInstance invalid = document.GetElement(id) as FamilyInstance;
                Guid owner;
                if (invalid != null && FrameLinkMetadata.TryGetLinkGuid(invalid, out owner))
                    foreach (ImportLinkRecord link in links.Where(item => item.LinkGuid == owner && UsesLinkIndex(document, item)))
                        FailResolution(link, "A registered frame has no valid frame identity.");
            }

            var indexed = links.Where(link => UsesLinkIndex(document, link) || link.LinkResolutionError != null).ToList();
            if (indexed.Count > 0)
            {
                var owners = new Dictionary<string, Guid>(StringComparer.Ordinal);
                var registered = new Dictionary<string, ManagedFrameRecord>(StringComparer.Ordinal);
                foreach (ManagedFrameRecord record in frames)
                {
                    FamilyInstance frame = (FamilyInstance)document.GetElement(record.FrameId);
                    registered[frame.UniqueId] = record;
                    Guid owner;
                    if (FrameLinkMetadata.TryGetLinkGuid(frame, out owner)) owners[frame.UniqueId] = owner;
                }
                var duplicates = new HashSet<Guid>(frames.GroupBy(frame => frame.FrameGuid)
                    .Where(group => LinkModelPolicies.HasDuplicateFrameIdentity(group.Select(item => item.FrameGuid)))
                    .Select(group => group.Key));
                var viewports = new FilteredElementCollector(document).OfClass(typeof(Viewport)).Cast<Viewport>()
                    .ToLookup(item => item.ViewId);
                ILookup<Guid, GeneratedTextNoteRecord> notesByLink;
                try
                {
                    notesByLink = ReadGeneratedNotes(document).ToLookup(note => note.LinkGuid);
                }
                catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                catch (Exception exception)
                {
                    // A failed collector cannot establish which links have complete note sets.
                    foreach (ImportLinkRecord link in indexed) FailResolution(link, exception.Message);
                    notesByLink = null;
                }
                var live = new HashSet<string>(registered.Keys, StringComparer.Ordinal);
                foreach (ImportLinkRecord link in indexed)
                {
                    IList<ManagedFrameRecord> assigned = LinkModelPolicies.ResolveIndexedFrameUids(
                        registered.Keys, link.FrameUniqueIds, live, owners, link.LinkGuid).Select(uid => registered[uid]).ToList();
                    ElementId confirmedSheet = null;
                    try
                    {
                        if (link.HasLinkIndex && (link.LinkResolutionError == null || link.SheetUniqueId != null))
                            confirmedSheet = ConfirmSavedSheet(document, link);
                        if (link.LinkResolutionError != null) throw new LinkFramesUnresolvedException(link.LinkResolutionError);
                        if (assigned.Any(item => duplicates.Contains(item.FrameGuid)))
                            throw new LinkFramesUnresolvedException("Distinct frame instances share the same frame identity.");
                        IList<GeneratedTextNoteRecord> notes = notesByLink[link.LinkGuid].ToList();
                        ResolveSheet(document, link, assigned, notes, viewports, confirmedSheet);
                        link.LinkIndexResolved = true;
                        RwpStyleRepository.ResolveTextType(document, link, notes, sources);
                    }
                    catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                    catch (Exception exception)
                    {
                        if (link.LinkIndexResolved && link.LinkResolutionError == null)
                        {
                            link.StyleResolutionError = exception.Message;
                            continue;
                        }
                        FailResolution(link, exception.Message, confirmedSheet);
                        foreach (ManagedFrameRecord frame in assigned)
                        {
                            frame.DraftingViewId = frame.ViewportId = frame.TextNoteId = ElementId.InvalidElementId;
                        }
                    }
                }
            }
            return frames.OrderBy(item => item.FlowOrder).ThenBy(item => item.FrameGuid).ToList();
        }

        private static IEnumerable<GeneratedTextNoteRecord> ReadGeneratedNotes(Document document)
        {
            foreach (TextNote note in new FilteredElementCollector(document).OfClass(typeof(TextNote)).Cast<TextNote>())
            {
                GeneratedTextNoteRecord record;
                if (GeneratedTextNoteMetadata.TryGet(note, out record)) yield return record;
            }
        }

        internal static bool IsRegistered(Document document, ElementId id)
        {
            if (!MayHaveLinkIndex(document)) return true;
            bool indexed;
            IList<ElementId> ids = GetIndexedFrameIds(document, out indexed);
            return !indexed || ids.Contains(id);
        }

        private static IList<ElementId> GetIndexedFrameIds(Document document)
        {
            bool indexed;
            return GetIndexedFrameIds(document, out indexed);
        }

        private static IList<ElementId> GetIndexedFrameIds(Document document, out bool indexed)
        {
            DataStorage project;
            IList<ImportLinkRecord> links = ReadIndexSources(document, out project);
            indexed = document.IsWorkshared || HasStoredIndex(links);
            return CombineFrameIds(document, ReadProjectIds(project), links, false);
        }

        private static bool HasStoredIndex(IEnumerable<ImportLinkRecord> links)
        {
            return links.Any(link => link.HasLinkIndex || link.LinkResolutionError != null);
        }

        private static IList<ImportLinkRecord> ReadIndexSources(Document document, out DataStorage project, IList<DataStorage> sources = null)
        {
            if (MayHaveLinkIndex(document))
                return GetRawImportLinks(document, out project, sources);
            project = FindProjectIndex(document);
            return new List<ImportLinkRecord>();
        }

        private static IList<ElementId> ReadProjectIds(DataStorage project)
        {
            Schema schema = Schema.Lookup(ProjectIndexSchemaGuid);
            if (project == null || schema == null) return new List<ElementId>();
            Entity entity = project.GetEntity(schema);
            IList<ElementId> ids = entity.IsValid() ? entity.Get<IList<ElementId>>(schema.GetField(ManagedFrameIdsField)) : null;
            return ids ?? new List<ElementId>();
        }

        private static IList<ElementId> CombineFrameIds(Document document, IList<ElementId> stored,
            IList<ImportLinkRecord> links, bool writing)
        {
            var additional = new List<ElementId>();
            foreach (ImportLinkRecord link in links)
            {
                if (link.FrameUniqueIds == null)
                {
                    if (writing && link.LinkResolutionError != null) throw new LinkFramesUnresolvedException(link.LinkResolutionError);
                    continue;
                }
                try
                {
                    foreach (string uid in link.FrameUniqueIds)
                    {
                        if (String.IsNullOrWhiteSpace(uid)) throw new LinkFramesUnresolvedException("A frame UID is empty.");
                        Element element = document.GetElement(uid);
                        if (element == null) continue;
                        ManagedFrameRecord frame;
                        if (!TryGetManagedFrame(document, element.Id, out frame))
                            throw new LinkFramesUnresolvedException("A listed element is not a managed frame.");
                        additional.Add(element.Id);
                    }
                }
                catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                catch (Exception exception)
                {
                    if (writing) throw new LinkFramesUnresolvedException(exception.Message);
                    FailResolution(link, exception.Message);
                }
            }
            return LinkModelPolicies.MergeDistinct(stored, additional, EqualityComparer<ElementId>.Default);
        }

        internal static bool UsesLinkIndex(Document document, ImportLinkRecord link)
        {
            return document != null && link != null && (document.IsWorkshared || link.HasLinkIndex);
        }

        internal static void MergeProjectIndex(Document document, ElementId added = null)
        {
            if (document == null || document.IsWorkshared) return;
            if (added == null && Schema.Lookup(LinkIndexSchemaGuid) == null) return;
            DataStorage project;
            IList<ImportLinkRecord> links = ReadIndexSources(document, out project);
            if (added == null && !HasStoredIndex(links)) return;

            IList<ElementId> stored = ReadProjectIds(project);
            IList<ElementId> ids = CombineFrameIds(document, stored, links, true);
            if (added != null && !ids.Contains(added)) ids.Add(added);
            IList<ElementId> live = ids.Where(id => id != null && id != ElementId.InvalidElementId && document.GetElement(id) != null).ToList();
            if (stored.SequenceEqual(live)) return;
            DataStorage storage = GetOrCreateProjectIndex(document, project);
            Schema schema = GetOrCreateProjectIndexSchema();
            Entity entity = new Entity(schema);
            entity.Set<int>(schema.GetField(SchemaVersionField), CurrentSchemaVersion);
            entity.Set<IList<ElementId>>(schema.GetField(ManagedFrameIdsField), live);
            storage.SetEntity(entity);
        }

        internal static bool SaveLinkIndexIfChanged(Document document, ImportLinkRecord link, IEnumerable<ManagedFrameRecord> frames, ElementId effectiveTextTypeId)
        {
            if (!UsesLinkIndex(document, link)) return false;
            link.RequireResolved();
            DataStorage storage = FindImportLinkStorage(document, link.LinkGuid);
            if (storage == null) throw new LinkFramesUnresolvedException("The import link storage could not be resolved.");
            ViewSheet sheet = document.GetElement(link.SheetId) as ViewSheet;
            if (sheet == null || (link.HasLinkIndex && sheet.UniqueId != link.SheetUniqueId))
                throw new LinkFramesUnresolvedException("The saved sheet UID cannot be resolved.");
            string textUid = String.Empty;
            if (effectiveTextTypeId != null && effectiveTextTypeId != ElementId.InvalidElementId)
            {
                TextNoteType type = document.GetElement(effectiveTextTypeId) as TextNoteType;
                if (type == null) throw new InvalidOperationException("The saved text type UID cannot be resolved.");
                textUid = type.UniqueId;
            }
            else if (!String.IsNullOrEmpty(link.TextTypeUniqueId))
                throw new InvalidOperationException("The effective text type is missing.");

            IList<string> frameIds = LinkModelPolicies.SortOrdinal(frames.Select(item =>
            {
                FamilyInstance frame = document.GetElement(item.FrameId) as FamilyInstance;
                Guid owner;
                if (frame == null || !FrameLinkMetadata.TryGetLinkGuid(frame, out owner) || owner != link.LinkGuid)
                    throw new LinkFramesUnresolvedException("The frame is not assigned to this link.");
                return frame.UniqueId;
            }).Distinct(StringComparer.Ordinal));
            string sheetUid = sheet.UniqueId;
            // A cancelled transaction leaves this record ahead of the model, so compare with the stored index.
            var saved = new ImportLinkRecord();
            ReadLinkIndex(storage, Schema.Lookup(LinkIndexSchemaGuid), saved);
            if (saved.LinkResolutionError != null) throw new LinkFramesUnresolvedException(saved.LinkResolutionError);
            if (saved.HasLinkIndex && LinkModelPolicies.LinkIndexMatches(frameIds, saved.FrameUniqueIds,
                textUid, saved.TextTypeUniqueId, sheetUid, saved.SheetUniqueId)) return false;
            Schema schema = GetOrCreateLinkIndexSchema();
            Entity entity = new Entity(schema);
            entity.Set<IList<string>>(schema.GetField(FrameUniqueIdsField), frameIds);
            entity.Set<string>(schema.GetField(TextTypeUniqueIdField), textUid);
            entity.Set<string>(schema.GetField(SheetUniqueIdField), sheetUid);
            storage.SetEntity(entity);
            link.HasLinkIndex = true;
            link.LinkIndexResolved = true;
            link.LinkResolutionError = null;
            link.FrameUniqueIds = frameIds;
            link.TextTypeUniqueId = textUid;
            link.SheetUniqueId = sheetUid;
            link.EffectiveTextTypeId = effectiveTextTypeId;
            return true;
        }

        internal static IList<KeyValuePair<FamilyInstance, Guid>> GetUnindexedLinkedFrames(Document document)
        {
            IList<KeyValuePair<FamilyInstance, Guid>> frames = new List<KeyValuePair<FamilyInstance, Guid>>();
            if (document == null)
            {
                return frames;
            }

            HashSet<long> indexedIds = new HashSet<long>();
            foreach (ElementId frameId in GetIndexedFrameIds(document))
            {
                if (frameId != null && frameId != ElementId.InvalidElementId)
                {
                    indexedIds.Add(frameId.Value);
                }
            }

            foreach (FamilyInstance frame in new FilteredElementCollector(document).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>())
            {
                if (indexedIds.Contains(frame.Id.Value))
                {
                    continue;
                }

                Guid linkGuid;
                if (FrameLinkMetadata.TryGetLinkGuid(frame, out linkGuid) && linkGuid != Guid.Empty)
                {
                    frames.Add(new KeyValuePair<FamilyInstance, Guid>(frame, linkGuid));
                }
            }

            return frames.OrderBy(item => item.Key.Id.Value).ToList();
        }

        public static IList<ManagedFrameRecord> GetManagedFramesForSheet(Document document, ElementId sheetId)
        {
            if (sheetId == ElementId.InvalidElementId)
            {
                return new List<ManagedFrameRecord>();
            }

            return FramesOnSheet(document, GetManagedFrames(document), sheetId).ToList();
        }

        private static IEnumerable<ManagedFrameRecord> FramesOnSheet(Document document, IEnumerable<ManagedFrameRecord> frames, ElementId sheetId)
        {
            return frames
                .Where(item =>
                {
                    Viewport viewport = document.GetElement(item.ViewportId) as Viewport;
                    return viewport != null && viewport.SheetId == sheetId;
                });
        }

        public static IList<ManagedFrameRecord> GetManagedFramesForLink(Document document, ElementId sheetId, Guid linkGuid)
        {
            if (linkGuid == Guid.Empty)
            {
                return new List<ManagedFrameRecord>();
            }

            IList<ImportLinkRecord> links;
            IList<ManagedFrameRecord> frames = ReadFrames(document, out links);
            ImportLinkRecord link = links.FirstOrDefault(item => item.LinkGuid == linkGuid);
            if (link != null && (link.LinkResolutionError != null || UsesLinkIndex(document, link)))
            {
                link.RequireResolved();
                if (link.SheetId != sheetId) throw new LinkFramesUnresolvedException("The link belongs to another sheet.");
            }
            return FramesOnSheet(document, frames, sheetId)
                .Where(item =>
                {
                    Guid assigned;
                    return FrameLinkMetadata.TryGetLinkGuid(document.GetElement(item.FrameId) as FamilyInstance, out assigned) &&
                        assigned == linkGuid;
                })
                .ToList();
        }

        public static void RequireIdentifiableFrameText(Document document, ElementId sheetId, IList<ManagedFrameRecord> frames)
        {
            foreach (ManagedFrameRecord frame in frames ?? new List<ManagedFrameRecord>())
            {
                FamilyInstance instance = document.GetElement(frame.FrameId) as FamilyInstance;
                ElementId metadataId = ElementId.InvalidElementId;
                bool hasMetadataId = instance != null && FrameMetadata.TryGetAssociatedTextNoteId(instance, out metadataId);
                // Without a link index, TextNoteId is still the saved value.
                ElementId recordId = frame.StoredTextNoteId ?? frame.TextNoteId;
                ElementId[] storedIds = hasMetadataId ? new[] { recordId, metadataId } : new[] { recordId };
                foreach (ElementId storedId in storedIds.Distinct())
                {
                    if (storedId == null || storedId == ElementId.InvalidElementId) continue;
                    TextNote note = document.GetElement(storedId) as TextNote;
                    if (note == null || note.OwnerViewId != frame.DraftingViewId) continue;
                    GeneratedTextNoteRecord generated;
                    if (GeneratedTextNoteMetadata.TryGet(note, out generated)) continue;
                    ViewSheet sheet = document.GetElement(sheetId) as ViewSheet;
                    throw new UnidentifiedFrameTextException(sheet == null ? String.Empty : sheet.SheetNumber);
                }
            }
        }

        public static IList<ManagedFrameAssetRecord> GetFrameAssetsForSheet(Document document, ElementId sheetId)
        {
            IList<ManagedFrameAssetRecord> assets = new List<ManagedFrameAssetRecord>();
            foreach (ManagedFrameRecord frame in GetManagedFramesForSheet(document, sheetId))
            {
                FamilyInstance instance = document.GetElement(frame.FrameId) as FamilyInstance;
                Guid linkGuid;
                if (FrameLinkMetadata.TryGetLinkGuid(instance, out linkGuid))
                {
                    assets.Add(new ManagedFrameAssetRecord { Frame = frame, Kind = ManagedFrameAssignmentKind.Assigned, LinkGuid = linkGuid });
                }
                else
                {
                    bool legacyProbe = frame.TextNoteId != ElementId.InvalidElementId && document.GetElement(frame.TextNoteId) != null;
                    assets.Add(new ManagedFrameAssetRecord
                    {
                        Frame = frame,
                        Kind = legacyProbe ? ManagedFrameAssignmentKind.LegacyProbePresent : ManagedFrameAssignmentKind.UnassignedShell,
                        LinkGuid = Guid.Empty
                    });
                }
            }

            return assets;
        }

        public static DataStorage CreateImportLink(Document document, ImportLinkRecord record)
        {
            return UpsertImportLink(document, record);
        }

        public static DataStorage UpsertImportLink(Document document, ImportLinkRecord record)
        {
            if (document == null || record == null || String.IsNullOrWhiteSpace(record.SourcePath))
            {
                throw new ArgumentException("A source path and project document are required for an import link.");
            }

            if (record.LinkGuid == Guid.Empty)
            {
                record.LinkGuid = Guid.NewGuid();
            }

            record.RequireResolved();
            Schema schema = GetOrCreateImportLinkSchema();
            DataStorage storage = FindImportLinkStorage(document, record.LinkGuid);
            if (storage == null)
            {
                if (record.WasLoaded || record.HasLinkIndex)
                    throw new LinkFramesUnresolvedException("The import link storage could not be resolved.");
                storage = DataStorage.Create(document);
            }

            storage.Name = "RWP Import Link " + record.LinkGuid.ToString("D");
            Entity entity = new Entity(schema);
            entity.Set<string>(schema.GetField(LinkGuidField), record.LinkGuid.ToString("D"));
            record.SourcePath = LinkModelPolicies.CanonicalSourcePath(record.SourcePath);
            entity.Set<string>(schema.GetField(SourcePathField), record.SourcePath);
            entity.Set<string>(schema.GetField(SourceHashField), record.SourceHash ?? String.Empty);
            entity.Set<ElementId>(schema.GetField(SheetIdField), record.SheetId);
            entity.Set<string>(schema.GetField(ParserVersionField), record.ParserVersion ?? String.Empty);
            entity.Set<long>(schema.GetField(LastRefreshUtcTicksField), record.LastRefreshUtcTicks);
            storage.SetEntity(entity);
            record.WasLoaded = true;
            return storage;
        }

        public static ImportLinkRecord FindImportLink(Document document, string sourcePath, ElementId sheetId)
        {
            if (document == null || String.IsNullOrWhiteSpace(sourcePath) || sheetId == ElementId.InvalidElementId)
            {
                return null;
            }

            string fullPath = LinkModelPolicies.CanonicalSourcePath(sourcePath);
            IList<ImportLinkRecord> candidates = GetImportLinks(document)
                .Where(item => String.Equals(item.SourcePath, fullPath, StringComparison.OrdinalIgnoreCase)).ToList();
            ImportLinkRecord unknown = candidates.FirstOrDefault(item => item.SheetId == ElementId.InvalidElementId &&
                (UsesLinkIndex(document, item) || item.LinkResolutionError != null));
            if (unknown != null) unknown.RequireResolved();
            var matches = candidates.Where(item => item.SheetId == sheetId).ToList();
            if (matches.Count == 0)
            {
                // Frames of an unresolved link may already be on this sheet, so do not add a second link beside them.
                ImportLinkRecord unresolved = candidates.FirstOrDefault(item => item.LinkResolutionError != null);
                if (unresolved != null) unresolved.RequireResolved();
            }
            if (matches.Count > 1 && matches.Any(item => UsesLinkIndex(document, item)))
                throw new LinkFramesUnresolvedException("More than one RWP DOCX link matches this file and sheet.");
            return matches.FirstOrDefault();
        }

        public static IList<ImportLinkRecord> GetImportLinks(Document document)
        {
            return ReadLinks(document, new List<DataStorage>());
        }

        internal static IList<ImportLinkRecord> ReadLinks(Document document, IList<DataStorage> sources)
        {
            DataStorage project;
            IList<ImportLinkRecord> records = GetRawImportLinks(document, out project, sources);
            if (records.Any(item => UsesLinkIndex(document, item))) ResolveFrames(document, records, project, sources);
            return records.OrderBy(item => item.SheetId.Value)
                .ThenBy(item => item.SourcePath, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static IList<ImportLinkRecord> GetRawImportLinks(Document document, out DataStorage project, IList<DataStorage> sources)
        {
            project = null;
            var records = new List<ImportLinkRecord>();
            if (document == null) return records;
            Schema schema = Schema.Lookup(ImportLinkSchemaGuid);
            Schema indexSchema = Schema.Lookup(LinkIndexSchemaGuid);
            if (schema == null && !MayHaveLinkIndex(document)) return records;
            foreach (DataStorage storage in new FilteredElementCollector(document).OfClass(typeof(DataStorage)).Cast<DataStorage>())
            {
                if (sources != null) sources.Add(storage);
                if (project == null && storage.Name == ProjectIndexName) project = storage;
                ImportLinkRecord record;
                if (schema == null || !TryGetImportLink(storage, schema, out record)) continue;
                ReadLinkIndex(storage, indexSchema, record);
                records.Add(record);
            }
            foreach (var group in records.GroupBy(item => item.LinkGuid))
            {
                if (group.Count() > 1 && group.Any(item => UsesLinkIndex(document, item)))
                    foreach (ImportLinkRecord link in group) FailResolution(link, ImportLinkRecord.DuplicateLink);
            }
            return records;
        }

        private static void FailResolution(ImportLinkRecord link, string detail, ElementId confirmedSheet = null)
        {
            link.LinkResolutionError = detail;
            link.LinkIndexResolved = false;
            link.SheetId = confirmedSheet ?? ElementId.InvalidElementId;
        }

        private static void ReadLinkIndex(DataStorage storage, Schema schema, ImportLinkRecord link)
        {
            if (schema == null) return;
            try
            {
                RequireLinkIndexSchema(schema, false);
                Entity entity = storage.GetEntity(schema);
                if (!entity.IsValid()) return;
                link.HasLinkIndex = true;
                link.FrameUniqueIds = entity.Get<IList<string>>(schema.GetField(FrameUniqueIdsField));
                if (link.FrameUniqueIds == null) throw new LinkFramesUnresolvedException("The frame UID list is missing.");
                link.TextTypeUniqueId = entity.Get<string>(schema.GetField(TextTypeUniqueIdField));
                link.SheetUniqueId = entity.Get<string>(schema.GetField(SheetUniqueIdField));
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
            catch (Exception exception) { FailResolution(link, exception.Message); }
        }

        private static ElementId ConfirmSavedSheet(Document document, ImportLinkRecord link)
        {
            if (String.IsNullOrWhiteSpace(link.SheetUniqueId))
                throw new LinkFramesUnresolvedException("The saved sheet UID is missing.");
            ViewSheet sheet = document.GetElement(link.SheetUniqueId) as ViewSheet;
            if (sheet == null) throw new LinkFramesUnresolvedException("The saved sheet UID cannot be resolved.");
            return sheet.Id;
        }

        private static void ResolveSheet(Document document, ImportLinkRecord link, IList<ManagedFrameRecord> frames,
            IList<GeneratedTextNoteRecord> notes, ILookup<ElementId, Viewport> viewports, ElementId confirmedSheet)
        {
            var sheets = new List<ElementId>();
            if (confirmedSheet != null) sheets.Add(confirmedSheet);
            foreach (ManagedFrameRecord record in frames)
            {
                Element frame = document.GetElement(record.FrameId);
                Viewport viewport = ResolveViewport(document, frame.OwnerViewId, viewports);
                sheets.Add(viewport.SheetId);
                record.DraftingViewId = frame.OwnerViewId;
                record.ViewportId = viewport.Id;
                ResolvePrimary(document, record, notes);
            }
            if (!link.HasLinkIndex && frames.Count == 0)
            {
                foreach (GeneratedTextNoteRecord note in notes)
                    sheets.Add(ResolveViewport(document, document.GetElement(note.NoteId).OwnerViewId, viewports).SheetId);
                if (notes.Count == 0)
                {
                    ViewSheet legacy = document.GetElement(link.SheetId) as ViewSheet;
                    if (LinkModelPolicies.CanUseLegacyElementId(link.HasLinkIndex, false, false, legacy != null, legacy != null))
                        sheets.Add(legacy.Id);
                }
            }
            var unique = LinkModelPolicies.SelectUnique(sheets, EqualityComparer<ElementId>.Default);
            if (unique.Count == 0) throw new LinkFramesUnresolvedException("The link does not resolve to one sheet.");
            link.SheetId = unique[0];
        }

        private static Viewport ResolveViewport(Document document, ElementId owner, ILookup<ElementId, Viewport> viewports)
        {
            ViewDrafting view = document.GetElement(owner) as ViewDrafting;
            if (view == null || view.Scale != 1 || !LinkModelPolicies.HasExactlyOneCandidate(viewports[owner].Count()))
                throw new LinkFramesUnresolvedException("A 1:1 drafting view with exactly one viewport is required.");
            Viewport viewport = viewports[owner].Single();
            if (!(document.GetElement(viewport.SheetId) is ViewSheet))
                throw new LinkFramesUnresolvedException("The frame viewport has no sheet.");
            return viewport;
        }

        private static void ResolvePrimary(Document document, ManagedFrameRecord frame, IList<GeneratedTextNoteRecord> notes)
        {
            frame.StoredTextNoteId = frame.TextNoteId;
            var first = notes.Where(note => note.FrameGuid == frame.FrameGuid && note.ParagraphIndex >= 0 &&
                    document.GetElement(note.NoteId).OwnerViewId == frame.DraftingViewId)
                .OrderBy(note => note.ParagraphIndex).ThenBy(note => note.Role == GeneratedTextNoteRole.Label ? 0 : 1)
                .Take(2).ToList();
            frame.PrimaryAmbiguous = first.Count > 1 && first[0].ParagraphIndex == first[1].ParagraphIndex && first[0].Role == first[1].Role;
            frame.TextNoteId = first.Count == 0 || frame.PrimaryAmbiguous ? ElementId.InvalidElementId : first[0].NoteId;
        }

        public static IList<ImportLinkRecord> GetImportLinksForSheet(Document document, ElementId sheetId)
        {
            return GetImportLinks(document).Where(item => item.SheetId == sheetId).ToList();
        }

        public static IList<ImportLinkRecord> GetImportLinksForSource(Document document, string sourcePath)
        {
            string canonical = LinkModelPolicies.CanonicalSourcePath(sourcePath);
            return GetImportLinks(document)
                .Where(item => String.Equals(LinkModelPolicies.CanonicalSourcePath(item.SourcePath), canonical, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        public static bool DeleteImportLink(Document document, Guid linkGuid)
        {
            DataStorage storage = FindImportLinkStorage(document, linkGuid);
            if (storage == null)
            {
                return false;
            }

            document.Delete(storage.Id);
            return true;
        }
        private static DataStorage GetOrCreateProjectIndex(Document document, DataStorage existing)
        {
            if (existing != null) return existing;
            DataStorage created = DataStorage.Create(document);
            created.Name = ProjectIndexName;
            return created;
        }

        private static DataStorage FindProjectIndex(Document document)
        {
            if (document == null)
            {
                return null;
            }

            return new FilteredElementCollector(document)
                .OfClass(typeof(DataStorage))
                .Cast<DataStorage>()
                .FirstOrDefault(item => String.Equals(item.Name, ProjectIndexName, StringComparison.Ordinal));
        }

        internal static DataStorage FindImportLinkStorage(Document document, Guid linkGuid)
        {
            Schema schema = Schema.Lookup(ImportLinkSchemaGuid);
            if (schema == null)
            {
                return null;
            }

            IList<DataStorage> matches = new List<DataStorage>();
            foreach (DataStorage storage in new FilteredElementCollector(document).OfClass(typeof(DataStorage)).Cast<DataStorage>())
            {
                Entity entity = storage.GetEntity(schema);
                if (!entity.IsValid())
                {
                    continue;
                }

                Guid existing;
                if (Guid.TryParse(entity.Get<string>(schema.GetField(LinkGuidField)), out existing) && existing == linkGuid)
                {
                    if (!MayHaveLinkIndex(document)) return storage;
                    matches.Add(storage);
                }
            }

            if (matches.Count > 1 && (document.IsWorkshared || matches.Any(HasIndexEntity)))
                throw new LinkFramesUnresolvedException(ImportLinkRecord.DuplicateLink);
            return matches.FirstOrDefault();
        }

        private static bool HasIndexEntity(DataStorage storage)
        {
            Schema schema = Schema.Lookup(LinkIndexSchemaGuid);
            if (schema == null) return false;
            RequireLinkIndexSchema(schema, false);
            return storage.GetEntity(schema).IsValid();
        }

        private static bool TryGetImportLink(DataStorage storage, Schema schema, out ImportLinkRecord record)
        {
            record = null;
            Entity entity = storage.GetEntity(schema);
            if (!entity.IsValid())
            {
                return false;
            }

            Guid linkGuid;
            if (!Guid.TryParse(entity.Get<string>(schema.GetField(LinkGuidField)), out linkGuid))
            {
                return false;
            }

            string sourcePath = entity.Get<string>(schema.GetField(SourcePathField));
            if (String.IsNullOrWhiteSpace(sourcePath))
            {
                return false;
            }

            record = new ImportLinkRecord
            {
                WasLoaded = true,
                LinkGuid = linkGuid,
                SourcePath = sourcePath,
                SourceHash = entity.Get<string>(schema.GetField(SourceHashField)),
                SheetId = entity.Get<ElementId>(schema.GetField(SheetIdField)),
                ParserVersion = entity.Get<string>(schema.GetField(ParserVersionField)),
                LastRefreshUtcTicks = entity.Get<long>(schema.GetField(LastRefreshUtcTicksField))
            };
            return true;
        }

        private static Schema GetOrCreateProjectIndexSchema()
        {
            Schema existing = Schema.Lookup(ProjectIndexSchemaGuid);
            if (existing != null)
            {
                return existing;
            }

            SchemaBuilder builder = NewSchemaBuilder(ProjectIndexSchemaGuid, ProjectIndexSchemaName);
            builder.AddSimpleField(SchemaVersionField, typeof(int));
            builder.AddArrayField(ManagedFrameIdsField, typeof(ElementId));
            return builder.Finish();
        }

        private static Schema GetOrCreateFrameSchema()
        {
            Schema existing = Schema.Lookup(FrameSchemaGuid);
            if (existing != null)
            {
                return existing;
            }

            SchemaBuilder builder = NewSchemaBuilder(FrameSchemaGuid, FrameSchemaName);
            builder.AddSimpleField(FrameGuidField, typeof(string));
            builder.AddSimpleField(TextNoteIdField, typeof(ElementId));
            builder.AddSimpleField(DraftingViewIdField, typeof(ElementId));
            builder.AddSimpleField(ViewportIdField, typeof(ElementId));
            builder.AddSimpleField(FlowOrderField, typeof(int));
            builder.AddSimpleField(RequiredViewScaleField, typeof(int));
            return builder.Finish();
        }

        private static Schema GetOrCreateImportLinkSchema()
        {
            Schema existing = Schema.Lookup(ImportLinkSchemaGuid);
            if (existing != null)
            {
                return existing;
            }

            SchemaBuilder builder = NewSchemaBuilder(ImportLinkSchemaGuid, ImportLinkSchemaName);
            builder.AddSimpleField(LinkGuidField, typeof(string));
            builder.AddSimpleField(SourcePathField, typeof(string));
            builder.AddSimpleField(SourceHashField, typeof(string));
            builder.AddSimpleField(SheetIdField, typeof(ElementId));
            builder.AddSimpleField(ParserVersionField, typeof(string));
            builder.AddSimpleField(LastRefreshUtcTicksField, typeof(long));
            return builder.Finish();
        }

        private static Schema GetOrCreateLinkIndexSchema()
        {
            Schema existing = Schema.Lookup(LinkIndexSchemaGuid);
            if (existing != null)
            {
                RequireLinkIndexSchema(existing, true);
                return existing;
            }
            SchemaBuilder builder = NewSchemaBuilder(LinkIndexSchemaGuid, LinkIndexSchemaName);
            builder.AddArrayField(FrameUniqueIdsField, typeof(string));
            builder.AddSimpleField(TextTypeUniqueIdField, typeof(string));
            builder.AddSimpleField(SheetUniqueIdField, typeof(string));
            return builder.Finish();
        }

        private static void RequireLinkIndexSchema(Schema schema, bool writing)
        {
            RequireSchema(schema, LinkIndexSchemaName, new Dictionary<string, ContainerType>
            {
                { FrameUniqueIdsField, ContainerType.Array },
                { TextTypeUniqueIdField, ContainerType.Simple },
                { SheetUniqueIdField, ContainerType.Simple }
            }, writing);
        }

        internal static bool MayHaveLinkIndex(Document document)
        {
            return document != null && (document.IsWorkshared || Schema.Lookup(LinkIndexSchemaGuid) != null);
        }

        internal static void ValidateIndexWrite(Document document, ImportLinkRecord link, bool creating)
        {
            if (!UsesLinkIndex(document, link)) return;
            Schema index = Schema.Lookup(LinkIndexSchemaGuid);
            if (index != null) RequireLinkIndexSchema(index, true);
            Schema stamp = creating && document.IsWorkshared ? Schema.Lookup(SheetLinkStampSchemaGuid) : null;
            if (stamp != null) RequireStampSchema(stamp);
        }

        private static void RequireStampSchema(Schema schema)
        {
            RequireSchema(schema, SheetLinkStampSchemaName, new Dictionary<string, ContainerType> { { LinkGuidField, ContainerType.Simple } });
        }

        internal static void StampSheetLink(Document document, ViewSheet sheet, Guid linkGuid)
        {
            if (document == null || sheet == null || linkGuid == Guid.Empty) throw new ArgumentException("A sheet and link identity are required.");
            Schema schema = Schema.Lookup(SheetLinkStampSchemaGuid);
            if (schema == null)
            {
                SchemaBuilder builder = NewSchemaBuilder(SheetLinkStampSchemaGuid, SheetLinkStampSchemaName);
                builder.AddSimpleField(LinkGuidField, typeof(string));
                schema = builder.Finish();
            }
            RequireStampSchema(schema);
            Entity entity = new Entity(schema);
            entity.Set<string>(schema.GetField(LinkGuidField), linkGuid.ToString("D"));
            sheet.SetEntity(entity);
        }

        private static void RequireSchema(Schema schema, string expectedName, IDictionary<string, ContainerType> expectedFields, bool writing = true)
        {
            if (schema == null || !String.Equals(schema.SchemaName, expectedName, StringComparison.Ordinal) ||
                schema.ReadAccessLevel != AccessLevel.Public || schema.WriteAccessLevel != AccessLevel.Public ||
                !schema.ReadAccessGranted() || (writing && !schema.WriteAccessGranted()))
                throw new LinkFramesUnresolvedException("An RWP extensible-storage schema has an unexpected name or access level.");
            IList<Field> fields = schema.ListFields();
            if (fields.Count != expectedFields.Count) throw new LinkFramesUnresolvedException("An RWP extensible-storage schema has an unexpected field count.");
            foreach (KeyValuePair<string, ContainerType> expected in expectedFields)
            {
                Field field = fields.FirstOrDefault(item => String.Equals(item.FieldName, expected.Key, StringComparison.Ordinal));
                if (field == null || field.ValueType != typeof(string) || field.ContainerType != expected.Value)
                    throw new LinkFramesUnresolvedException("An RWP extensible-storage field has an unexpected name, type, or container.");
            }
        }

        private static SchemaBuilder NewSchemaBuilder(Guid guid, string name)
        {
            SchemaBuilder builder = new SchemaBuilder(guid);
            builder.SetSchemaName(name);
            builder.SetReadAccessLevel(AccessLevel.Public);
            builder.SetWriteAccessLevel(AccessLevel.Public);
            builder.SetDocumentation("RWP project persistence.");
            return builder;
        }
    }
}
