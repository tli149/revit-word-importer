using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;

namespace RevitWordImporter.Revit
{
    internal enum GeneratedTextNoteRole
    {
        Label,
        Body
    }

    internal sealed class GeneratedTextNoteRecord
    {
        public ElementId NoteId { get; set; }
        public Guid LinkGuid { get; set; }
        public Guid FrameGuid { get; set; }
        public int ParagraphIndex { get; set; }
        public GeneratedTextNoteRole Role { get; set; }
    }

    /// <summary>
    /// Ownership marker for notes the renderer may replace. It never treats a
    /// merely similar-looking user TextNote as RWP-owned content.
    /// </summary>
    internal static class GeneratedTextNoteMetadata
    {
        private static readonly Guid SchemaGuid = new Guid("0D82F6D2-D753-46C2-98BA-47B6A947351E");
        private const string SchemaName = "RwpPhase3GeneratedTextNote";
        private const string LinkGuidField = "LinkGuid";
        private const string FrameGuidField = "FrameGuid";
        private const string ParagraphIndexField = "ParagraphIndex";
        private const string RoleField = "Role";

        public static void Attach(TextNote note, Guid linkGuid, Guid frameGuid, int paragraphIndex, GeneratedTextNoteRole role)
        {
            if (paragraphIndex < 0)
            {
                throw new ArgumentOutOfRangeException("paragraphIndex");
            }

            Write(note, linkGuid, frameGuid, paragraphIndex, role);
        }

        public static void AttachOverflowMark(TextNote note, Guid linkGuid, Guid frameGuid, int count)
        {
            if (count <= 0)
            {
                throw new ArgumentOutOfRangeException("count");
            }

            Write(note, linkGuid, frameGuid, -count, GeneratedTextNoteRole.Body);
        }

        public static bool TryGetOverflowCount(GeneratedTextNoteRecord record, out int count)
        {
            count = 0;
            if (record == null || record.Role != GeneratedTextNoteRole.Body ||
                record.ParagraphIndex >= 0 || record.ParagraphIndex == Int32.MinValue)
            {
                return false;
            }

            count = -record.ParagraphIndex;
            return true;
        }

        public static int GetOverflowParagraphCount(IEnumerable<GeneratedTextNoteRecord> notes)
        {
            if (notes == null)
            {
                return 0;
            }

            int count = 0;
            bool found = false;
            foreach (GeneratedTextNoteRecord note in notes)
            {
                int candidate;
                if (!TryGetOverflowCount(note, out candidate))
                {
                    continue;
                }

                if (found)
                {
                    return 0;
                }

                count = candidate;
                found = true;
            }

            return found ? count : 0;
        }

        private static void Write(TextNote note, Guid linkGuid, Guid frameGuid, int paragraphIndex, GeneratedTextNoteRole role)
        {
            if (note == null || linkGuid == Guid.Empty || frameGuid == Guid.Empty)
            {
                throw new ArgumentException("A generated note, link, and frame identity are required.");
            }

            Schema schema = GetOrCreateSchema();
            Entity entity = new Entity(schema);
            entity.Set<string>(schema.GetField(LinkGuidField), linkGuid.ToString("D"));
            entity.Set<string>(schema.GetField(FrameGuidField), frameGuid.ToString("D"));
            entity.Set<int>(schema.GetField(ParagraphIndexField), paragraphIndex);
            entity.Set<int>(schema.GetField(RoleField), (int)role);
            note.SetEntity(entity);
        }

        public static IList<GeneratedTextNoteRecord> GetForLink(Document document, Guid linkGuid)
        {
            return GetAll(document).Where(item => item.LinkGuid == linkGuid).ToList();
        }

        public static int CountForFrame(Document document, Guid frameGuid)
        {
            return GetAll(document).Count(item => item.FrameGuid == frameGuid);
        }

        public static bool TryGet(TextNote note, out GeneratedTextNoteRecord record)
        {
            record = null;
            if (note == null)
            {
                return false;
            }

            Schema schema = Schema.Lookup(SchemaGuid);
            if (schema == null)
            {
                return false;
            }

            Entity entity = note.GetEntity(schema);
            if (!entity.IsValid())
            {
                return false;
            }

            Guid linkGuid;
            Guid frameGuid;
            if (!Guid.TryParse(entity.Get<string>(schema.GetField(LinkGuidField)), out linkGuid) ||
                !Guid.TryParse(entity.Get<string>(schema.GetField(FrameGuidField)), out frameGuid))
            {
                return false;
            }

            int roleValue = entity.Get<int>(schema.GetField(RoleField));
            if (!Enum.IsDefined(typeof(GeneratedTextNoteRole), roleValue))
            {
                return false;
            }

            record = new GeneratedTextNoteRecord
            {
                NoteId = note.Id,
                LinkGuid = linkGuid,
                FrameGuid = frameGuid,
                ParagraphIndex = entity.Get<int>(schema.GetField(ParagraphIndexField)),
                Role = (GeneratedTextNoteRole)roleValue
            };
            return true;
        }

        private static IList<GeneratedTextNoteRecord> GetAll(Document document)
        {
            IList<GeneratedTextNoteRecord> records = new List<GeneratedTextNoteRecord>();
            if (document == null)
            {
                return records;
            }

            foreach (TextNote note in new FilteredElementCollector(document).OfClass(typeof(TextNote)).Cast<TextNote>())
            {
                GeneratedTextNoteRecord record;
                if (TryGet(note, out record))
                {
                    records.Add(record);
                }
            }

            return records;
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
            builder.SetDocumentation("RWP Phase 3 generated TextNote ownership.");
            builder.AddSimpleField(LinkGuidField, typeof(string));
            builder.AddSimpleField(FrameGuidField, typeof(string));
            builder.AddSimpleField(ParagraphIndexField, typeof(int));
            builder.AddSimpleField(RoleField, typeof(int));
            return builder.Finish();
        }
    }
}
