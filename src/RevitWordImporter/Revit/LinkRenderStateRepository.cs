using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;

namespace RevitWordImporter.Revit
{
    internal static class LinkRenderStateRepository
    {
        private static readonly Guid SchemaGuid = new Guid("C9E6F1A2-598F-4E97-8D73-1A06CF0BD104");
        private const int CurrentStateVersion = 1;
        internal const string CurrentLayoutContractVersion = "rwp-layout-1.6";

        public static LinkRenderStateRecord Get(Document document, Guid linkGuid)
        {
            DataStorage storage = ManagedFrameRepository.FindImportLinkStorage(document, linkGuid);
            if (storage == null)
            {
                return null;
            }

            Schema schema = Schema.Lookup(SchemaGuid);
            if (schema == null)
            {
                return CreateDefault(RenderBaselineKind.LegacyUnknown);
            }

            Entity entity = storage.GetEntity(schema);
            if (!entity.IsValid())
            {
                return CreateDefault(RenderBaselineKind.LegacyUnknown);
            }

            return new LinkRenderStateRecord
            {
                StateVersion = entity.Get<int>(schema.GetField("StateVersion")),
                RenderBaselineKind = (RenderBaselineKind)entity.Get<int>(schema.GetField("RenderBaselineKind")),
                LastRenderedSourceSha256 = entity.Get<string>(schema.GetField("LastRenderedSourceSha256")),
                LastRenderedParserVersion = entity.Get<string>(schema.GetField("LastRenderedParserVersion")),
                LastRenderedLayoutContractVersion = entity.Get<string>(schema.GetField("LastRenderedLayoutContractVersion")),
                LastRenderedLayoutInputSha256 = entity.Get<string>(schema.GetField("LastRenderedLayoutInputSha256")),
                LastSuccessfulRenderUtcTicks = entity.Get<long>(schema.GetField("LastSuccessfulRenderUtcTicks")),
                LastRefreshCheckUtcTicks = entity.Get<long>(schema.GetField("LastRefreshCheckUtcTicks")),
                LastRefreshResultCode = entity.Get<string>(schema.GetField("LastRefreshResultCode"))
            };
        }

        public static void EnsureForImport(Document document, Guid linkGuid, bool isNew)
        {
            DataStorage storage = ManagedFrameRepository.FindImportLinkStorage(document, linkGuid);
            if (storage == null)
            {
                throw new InvalidOperationException("The import link must be saved before its render state.");
            }

            Schema schema = GetOrCreateSchema();
            if (!storage.GetEntity(schema).IsValid())
            {
                Upsert(document, linkGuid, CreateDefault(isNew ? RenderBaselineKind.NewUnrendered : RenderBaselineKind.LegacyUnknown));
            }
        }

        public static void MarkSuccessful(Document document, ImportLinkRecord link, string layoutInputSha256)
        {
            LinkRenderStateRecord state = Get(document, link.LinkGuid) ?? CreateDefault(RenderBaselineKind.LegacyUnknown);
            state.RenderBaselineKind = RenderBaselineKind.Successful;
            state.LastRenderedSourceSha256 = link.SourceHash ?? String.Empty;
            state.LastRenderedParserVersion = link.ParserVersion ?? String.Empty;
            state.LastRenderedLayoutContractVersion = CurrentLayoutContractVersion;
            state.LastRenderedLayoutInputSha256 = layoutInputSha256 ?? String.Empty;
            state.LastSuccessfulRenderUtcTicks = DateTime.UtcNow.Ticks;
            state.LastRefreshCheckUtcTicks = state.LastSuccessfulRenderUtcTicks;
            state.LastRefreshResultCode = "Rendered";
            Upsert(document, link.LinkGuid, state);
            IList<ManagedFrameRecord> frames = ManagedFrameRepository.GetManagedFramesForLink(
                document,
                link.SheetId,
                link.LinkGuid);
            FrameSuccessfulGeometryRepository.CaptureSuccessful(document, link.LinkGuid, frames);
        }

        public static void MarkNoFrames(Document document, Guid linkGuid)
        {
            LinkRenderStateRecord state = Get(document, linkGuid) ?? CreateDefault(RenderBaselineKind.LegacyUnknown);
            state.RenderBaselineKind = RenderBaselineKind.InvalidatedNoFrames;
            state.LastRenderedLayoutInputSha256 = String.Empty;
            state.LastRefreshCheckUtcTicks = DateTime.UtcNow.Ticks;
            state.LastRefreshResultCode = "NoFrames";
            Upsert(document, linkGuid, state);
        }
        public static void RecordRefreshCheck(Document document, Guid linkGuid, string resultCode)
        {
            LinkRenderStateRecord state = Get(document, linkGuid) ?? CreateDefault(RenderBaselineKind.LegacyUnknown);
            state.LastRefreshCheckUtcTicks = DateTime.UtcNow.Ticks;
            state.LastRefreshResultCode = resultCode ?? String.Empty;
            Upsert(document, linkGuid, state);
        }

        public static void Upsert(Document document, Guid linkGuid, LinkRenderStateRecord state)
        {
            DataStorage storage = ManagedFrameRepository.FindImportLinkStorage(document, linkGuid);
            if (storage == null || state == null)
            {
                throw new ArgumentException("A saved import link and render state are required.");
            }

            Schema schema = GetOrCreateSchema();
            Entity entity = new Entity(schema);
            entity.Set<int>(schema.GetField("StateVersion"), CurrentStateVersion);
            entity.Set<int>(schema.GetField("RenderBaselineKind"), (int)state.RenderBaselineKind);
            entity.Set<string>(schema.GetField("LastRenderedSourceSha256"), state.LastRenderedSourceSha256 ?? String.Empty);
            entity.Set<string>(schema.GetField("LastRenderedParserVersion"), state.LastRenderedParserVersion ?? String.Empty);
            entity.Set<string>(schema.GetField("LastRenderedLayoutContractVersion"), state.LastRenderedLayoutContractVersion ?? String.Empty);
            entity.Set<string>(schema.GetField("LastRenderedLayoutInputSha256"), state.LastRenderedLayoutInputSha256 ?? String.Empty);
            entity.Set<long>(schema.GetField("LastSuccessfulRenderUtcTicks"), state.LastSuccessfulRenderUtcTicks);
            entity.Set<long>(schema.GetField("LastRefreshCheckUtcTicks"), state.LastRefreshCheckUtcTicks);
            entity.Set<string>(schema.GetField("LastRefreshResultCode"), state.LastRefreshResultCode ?? String.Empty);
            storage.SetEntity(entity);
        }

        private static LinkRenderStateRecord CreateDefault(RenderBaselineKind kind)
        {
            return new LinkRenderStateRecord
            {
                StateVersion = CurrentStateVersion,
                RenderBaselineKind = kind,
                LastRenderedSourceSha256 = String.Empty,
                LastRenderedParserVersion = String.Empty,
                LastRenderedLayoutContractVersion = String.Empty,
                LastRenderedLayoutInputSha256 = String.Empty,
                LastRefreshResultCode = String.Empty
            };
        }

        private static Schema GetOrCreateSchema()
        {
            Schema existing = Schema.Lookup(SchemaGuid);
            if (existing != null)
            {
                return existing;
            }

            SchemaBuilder builder = new SchemaBuilder(SchemaGuid);
            builder.SetSchemaName("RwpV11LinkRenderState");
            builder.SetReadAccessLevel(AccessLevel.Public);
            builder.SetWriteAccessLevel(AccessLevel.Public);
            builder.SetDocumentation("RWP v1.1 link-scoped render and refresh state.");
            builder.AddSimpleField("StateVersion", typeof(int));
            builder.AddSimpleField("RenderBaselineKind", typeof(int));
            builder.AddSimpleField("LastRenderedSourceSha256", typeof(string));
            builder.AddSimpleField("LastRenderedParserVersion", typeof(string));
            builder.AddSimpleField("LastRenderedLayoutContractVersion", typeof(string));
            builder.AddSimpleField("LastRenderedLayoutInputSha256", typeof(string));
            builder.AddSimpleField("LastSuccessfulRenderUtcTicks", typeof(long));
            builder.AddSimpleField("LastRefreshCheckUtcTicks", typeof(long));
            builder.AddSimpleField("LastRefreshResultCode", typeof(string));
            return builder.Finish();
        }
    }
}
