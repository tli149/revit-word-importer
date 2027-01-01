using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using RevitWordImporter.Core;

namespace RevitWordImporter.Revit
{
    /// <summary>Durable Phase 5 style ownership, one preset per DOCX link.</summary>
    internal static class RwpStyleRepository
    {
        private static readonly Guid SchemaGuid = new Guid("D1A324A2-223F-4D4E-8733-0F4E92309F4C");
        private const string SchemaName = "RwpPhase5StylePreset";
        private const string LinkGuidField = "LinkGuid";
        private const string PresetNameField = "PresetName";
        private const string TextTypeIdField = "TextTypeId";
        private const string IndentStepField = "IndentStepFeet";
        private const string LabelGapField = "LabelGapFeet";
        private const string FramePaddingField = "FramePaddingFeet";
        private const string ParagraphSpacingField = "ParagraphSpacingFeet";
        private const string OverflowSafetyField = "OverflowSafetyFeet";

        public static RwpStylePreset GetOrDefault(Document document, Guid linkGuid)
        {
            return ReadStyle(document, linkGuid, true);
        }

        internal static RwpStylePreset GetOrDefault(Document document, ImportLinkRecord link)
        {
            link.RequireResolved();
            RwpStylePreset style = ApplyType(document, link.LinkGuid, link, ReadPreset(document, link.LinkGuid, false, null), true);
            if (ManagedFrameRepository.UsesLinkIndex(document, link)) link.EffectiveTextTypeId = style.TextTypeId;
            return style;
        }

        private static RwpStylePreset ReadStyle(Document document, Guid linkGuid, bool useDefault)
        {
            List<DataStorage> sources = null;
            ImportLinkRecord link = null;
            if (ManagedFrameRepository.MayHaveLinkIndex(document))
            {
                sources = new List<DataStorage>();
                link = ManagedFrameRepository.ReadLinks(document, sources).FirstOrDefault(item => item.LinkGuid == linkGuid);
                if (link != null && useDefault) link.RequireResolved();
            }
            RwpStylePreset preset = ReadPreset(document, linkGuid, false, sources);
            if (link != null && (link.LinkResolutionError != null || link.StyleResolutionError != null))
            {
                // Frame Report must keep the row without showing an unrelated legacy type.
                preset = preset ?? new RwpStylePreset { LinkGuid = linkGuid };
                preset.TextTypeId = ElementId.InvalidElementId;
                return preset;
            }
            return ApplyType(document, linkGuid, link, preset, useDefault);
        }

        private static RwpStylePreset ApplyType(Document document, Guid linkGuid, ImportLinkRecord link,
            RwpStylePreset preset, bool useDefault)
        {
            ElementId resolved = ManagedFrameRepository.UsesLinkIndex(document, link) ? link.EffectiveTextTypeId : null;
            bool selected = resolved != null && resolved != ElementId.InvalidElementId;
            if (preset == null && (useDefault || selected)) preset = RwpStylePreset.CreateDefault(document, linkGuid);
            if (selected) preset.TextTypeId = resolved;
            return preset;
        }

        internal static void ResolveTextType(Document document, ImportLinkRecord link, IList<GeneratedTextNoteRecord> notes, IList<DataStorage> sources)
        {
            RwpStylePreset preset = ReadPreset(document, link.LinkGuid, true, sources);
            TextNoteType type = null;
            if (link.HasLinkIndex)
            {
                if (!String.IsNullOrEmpty(link.TextTypeUniqueId))
                    type = document.GetElement(link.TextTypeUniqueId) as TextNoteType;
                else if (preset == null && notes.Count == 0) return;
            }
            else if (notes.Count > 0)
            {
                var types = LinkModelPolicies.SelectUnique(notes.Select(item => document.GetElement(item.NoteId).GetTypeId()),
                    EqualityComparer<ElementId>.Default);
                if (types.Count == 1) type = document.GetElement(types[0]) as TextNoteType;
            }
            else if (preset != null)
            {
                // Empty frames identify a sheet, but provide no evidence of a text type.
                TextNoteType legacy = document.GetElement(preset.TextTypeId) as TextNoteType;
                if (LinkModelPolicies.CanUseLegacyElementId(link.HasLinkIndex, false, notes.Count > 0, legacy != null, legacy != null))
                    type = legacy;
            }
            else return;

            if (type == null) throw new InvalidOperationException("The saved text type cannot be uniquely resolved.");
            link.EffectiveTextTypeId = type.Id;
        }

        public static RwpStylePreset Get(Document document, Guid linkGuid)
        {
            return ReadStyle(document, linkGuid, false);
        }

        private static RwpStylePreset ReadPreset(Document document, Guid linkGuid, bool requireUnique, IEnumerable<DataStorage> sources)
        {
            if (document == null || linkGuid == Guid.Empty)
            {
                return null;
            }

            Schema schema = Schema.Lookup(SchemaGuid);
            if (schema == null)
            {
                return null;
            }

            RwpStylePreset result = null;
            foreach (DataStorage storage in sources ?? new FilteredElementCollector(document).OfClass(typeof(DataStorage)).Cast<DataStorage>())
            {
                Entity entity = storage.GetEntity(schema);
                if (!entity.IsValid())
                {
                    continue;
                }

                Guid storedLinkGuid;
                if (!Guid.TryParse(entity.Get<string>(schema.GetField(LinkGuidField)), out storedLinkGuid) || storedLinkGuid != linkGuid)
                {
                    continue;
                }

                if (result != null) throw new InvalidOperationException("More than one style is assigned to this link.");
                result = new RwpStylePreset
                {
                    LinkGuid = storedLinkGuid,
                    PresetName = entity.Get<string>(schema.GetField(PresetNameField)),
                    TextTypeId = entity.Get<ElementId>(schema.GetField(TextTypeIdField)),
                    IndentStepFeet = entity.Get<double>(schema.GetField(IndentStepField), UnitTypeId.Feet),
                    LabelGapFeet = entity.Get<double>(schema.GetField(LabelGapField), UnitTypeId.Feet),
                    FramePaddingFeet = entity.Get<double>(schema.GetField(FramePaddingField), UnitTypeId.Feet),
                    ParagraphSpacingFeet = entity.Get<double>(schema.GetField(ParagraphSpacingField), UnitTypeId.Feet),
                    OverflowSafetyFeet = entity.Get<double>(schema.GetField(OverflowSafetyField), UnitTypeId.Feet)
                };
                if (!requireUnique) break;
            }
            return result;
        }

        public static void Upsert(Document document, RwpStylePreset preset)
        {
            if (document == null || preset == null || preset.LinkGuid == Guid.Empty)
            {
                throw new ArgumentException("A document and complete RWP style preset are required.");
            }

            preset.Validate(document, preset.LinkGuid);
            Schema schema = GetOrCreateSchema();
            DataStorage storage = FindStorage(document, preset.LinkGuid, schema);
            if (storage == null)
            {
                storage = DataStorage.Create(document);
                storage.Name = "RWP Style " + preset.LinkGuid.ToString("D");
            }

            Entity entity = new Entity(schema);
            entity.Set<string>(schema.GetField(LinkGuidField), preset.LinkGuid.ToString("D"));
            entity.Set<string>(schema.GetField(PresetNameField), preset.PresetName ?? "RWP Style");
            entity.Set<ElementId>(schema.GetField(TextTypeIdField), preset.TextTypeId);
            entity.Set<double>(schema.GetField(IndentStepField), preset.IndentStepFeet, UnitTypeId.Feet);
            entity.Set<double>(schema.GetField(LabelGapField), preset.LabelGapFeet, UnitTypeId.Feet);
            entity.Set<double>(schema.GetField(FramePaddingField), preset.FramePaddingFeet, UnitTypeId.Feet);
            entity.Set<double>(schema.GetField(ParagraphSpacingField), preset.ParagraphSpacingFeet, UnitTypeId.Feet);
            entity.Set<double>(schema.GetField(OverflowSafetyField), preset.OverflowSafetyFeet, UnitTypeId.Feet);
            storage.SetEntity(entity);
        }

        public static bool Delete(Document document, Guid linkGuid)
        {
            Schema schema = Schema.Lookup(SchemaGuid);
            if (document == null || schema == null || linkGuid == Guid.Empty)
            {
                return false;
            }

            DataStorage storage = FindStorage(document, linkGuid, schema);
            if (storage == null)
            {
                return false;
            }

            document.Delete(storage.Id);
            return true;
        }
        private static DataStorage FindStorage(Document document, Guid linkGuid, Schema schema)
        {
            foreach (DataStorage storage in new FilteredElementCollector(document).OfClass(typeof(DataStorage)).Cast<DataStorage>())
            {
                Entity entity = storage.GetEntity(schema);
                if (!entity.IsValid())
                {
                    continue;
                }

                Guid stored;
                if (Guid.TryParse(entity.Get<string>(schema.GetField(LinkGuidField)), out stored) && stored == linkGuid)
                {
                    return storage;
                }
            }

            return null;
        }

        private static Schema GetOrCreateSchema()
        {
            Schema schema = Schema.Lookup(SchemaGuid);
            if (schema != null)
            {
                return schema;
            }

            SchemaBuilder builder = new SchemaBuilder(SchemaGuid);
            builder.SetSchemaName(SchemaName);
            builder.SetReadAccessLevel(AccessLevel.Public);
            builder.SetWriteAccessLevel(AccessLevel.Public);
            builder.SetDocumentation("RWP Phase 5 per-link Revit presentation style.");
            builder.AddSimpleField(LinkGuidField, typeof(string));
            builder.AddSimpleField(PresetNameField, typeof(string));
            builder.AddSimpleField(TextTypeIdField, typeof(ElementId));
            AddLengthField(builder, IndentStepField);
            AddLengthField(builder, LabelGapField);
            AddLengthField(builder, FramePaddingField);
            AddLengthField(builder, ParagraphSpacingField);
            AddLengthField(builder, OverflowSafetyField);
            return builder.Finish();
        }

        private static void AddLengthField(SchemaBuilder builder, string name)
        {
            builder.AddSimpleField(name, typeof(double)).SetSpec(SpecTypeId.Length);
        }
    }
}
