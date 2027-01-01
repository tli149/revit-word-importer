using System;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;

namespace RevitWordImporter.Revit
{
    /// <summary>
    /// A separate Phase 3 entity keeps the Phase 1 frame schema immutable.
    /// Extensible Storage schemas cannot safely gain fields after deployment.
    /// </summary>
    internal static class FrameLinkMetadata
    {
        private static readonly Guid SchemaGuid = new Guid("651D264B-DC4E-4490-9E60-DB66D23DF813");
        private const string SchemaName = "RwpPhase3FrameLink";
        private const string LinkGuidField = "LinkGuid";

        public static void Attach(FamilyInstance frame, Guid linkGuid)
        {
            if (frame == null || linkGuid == Guid.Empty)
            {
                throw new ArgumentException("A managed frame and import link are required.");
            }

            Schema schema = GetOrCreateSchema();
            Entity entity = new Entity(schema);
            entity.Set<string>(schema.GetField(LinkGuidField), linkGuid.ToString("D"));
            frame.SetEntity(entity);
        }

        public static void Clear(FamilyInstance frame)
        {
            if (frame == null)
            {
                throw new ArgumentNullException("frame");
            }

            Schema schema = Schema.Lookup(SchemaGuid);
            if (schema != null && frame.GetEntity(schema).IsValid())
            {
                frame.DeleteEntity(schema);
            }
        }
        public static bool TryGetLinkGuid(FamilyInstance frame, out Guid linkGuid)
        {
            linkGuid = Guid.Empty;
            if (frame == null)
            {
                return false;
            }

            Schema schema = Schema.Lookup(SchemaGuid);
            if (schema == null)
            {
                return false;
            }

            Entity entity = frame.GetEntity(schema);
            return entity.IsValid() && Guid.TryParse(entity.Get<string>(schema.GetField(LinkGuidField)), out linkGuid);
        }

        private static Schema GetOrCreateSchema()
        {
            Schema existing = Schema.Lookup(SchemaGuid);
            if (existing != null)
            {
                return existing;
            }

            SchemaBuilder builder = new SchemaBuilder(SchemaGuid);
            builder.SetSchemaName(SchemaName);
            builder.SetReadAccessLevel(AccessLevel.Public);
            builder.SetWriteAccessLevel(AccessLevel.Public);
            builder.SetDocumentation("RWP Phase 3 frame-to-source-link association.");
            builder.AddSimpleField(LinkGuidField, typeof(string));
            return builder.Finish();
        }
    }
}
