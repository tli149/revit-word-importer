using System;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;

namespace RevitWordImporter.Revit
{
    /// <summary>
    /// Stores the TextNote linked to a Phase 0b FilledRegion directly on the
    /// view-specific annotation element.  This intentionally does not depend
    /// on a loadable family or a project parameter.
    /// </summary>
    internal static class FilledRegionFrameMetadata
    {
        private static readonly Guid SchemaGuid = new Guid("17A3C59B-9B3B-4CD3-A811-8E06538CE2A8");
        private const string SchemaName = "RwpPhase0bFilledRegionMetadata";
        private const string AssociatedTextNoteField = "AssociatedTextNoteId";

        public static void Attach(FilledRegion frame, ElementId textNoteId)
        {
            Schema schema = GetOrCreateSchema();
            Entity entity = new Entity(schema);
            entity.Set<ElementId>(schema.GetField(AssociatedTextNoteField), textNoteId);
            frame.SetEntity(entity);
        }

        public static bool TryGetAssociatedTextNoteId(FilledRegion frame, out ElementId textNoteId)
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
