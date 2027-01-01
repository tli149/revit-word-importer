using System;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;

namespace RevitWordImporter.Revit
{
    internal static class FrameMetadata
    {
        private static readonly Guid SchemaGuid = new Guid("E26C886D-6091-4903-943F-0433E0D8A678");
        private const string SchemaName = "RwpPhase0FrameMetadata";
        private const string AssociatedTextNoteField = "AssociatedTextNoteId";

        public static void Attach(FamilyInstance frame, ElementId textNoteId)
        {
            Schema schema = GetOrCreateSchema();
            Entity entity = new Entity(schema);
            entity.Set<ElementId>(schema.GetField(AssociatedTextNoteField), textNoteId);
            frame.SetEntity(entity);
        }

        public static bool TryGetAssociatedTextNoteId(FamilyInstance frame, out ElementId textNoteId)
        {
            textNoteId = ElementId.InvalidElementId;
            Schema schema = Schema.Lookup(SchemaGuid);
            if (schema == null)
            {
                return false;
            }

            Entity entity = frame.GetEntity(schema);
            if (!entity.IsValid())
            {
                return false;
            }

            textNoteId = entity.Get<ElementId>(schema.GetField(AssociatedTextNoteField));
            return textNoteId != ElementId.InvalidElementId;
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
            builder.AddSimpleField(AssociatedTextNoteField, typeof(ElementId));
            return builder.Finish();
        }
    }
}
