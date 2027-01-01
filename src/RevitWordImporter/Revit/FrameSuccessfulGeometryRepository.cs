using System;
using System.Collections.Generic;
using System.Globalization;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;

namespace RevitWordImporter.Revit
{
    internal sealed class FrameGeometryRestoreResult
    {
        private readonly HashSet<Guid> _changedFrames = new HashSet<Guid>();
        private readonly HashSet<Guid> _failedFrames = new HashSet<Guid>();
        private readonly HashSet<Guid> _verifiedFrames = new HashSet<Guid>();

        public int FrameCount { get; set; }
        public int RestoredCount { get; set; }
        public int MissingBaselineCount { get; set; }
        public int FailureCount { get; set; }
        public string Detail { get; set; }

        internal void MarkChanged(Guid frameGuid)
        {
            _changedFrames.Add(frameGuid);
        }

        internal void MarkFailure(Guid frameGuid)
        {
            if (_failedFrames.Add(frameGuid))
            {
                FailureCount++;
            }
        }

        internal void MarkVerified(Guid frameGuid)
        {
            if (_changedFrames.Contains(frameGuid) && !_failedFrames.Contains(frameGuid) &&
                _verifiedFrames.Add(frameGuid))
            {
                RestoredCount++;
            }
        }

        public bool IsComplete
        {
            get { return FrameCount > 0 && MissingBaselineCount == 0 && FailureCount == 0; }
        }

        public string BuildSummary()
        {
            return String.Format(
                CultureInfo.InvariantCulture,
                "frames={0}; restored={1}; missing-baseline={2}; failures={3}; detail={4}",
                FrameCount,
                RestoredCount,
                MissingBaselineCount,
                FailureCount,
                String.IsNullOrWhiteSpace(Detail) ? "none" : Detail);
        }
    }

    /// <summary>
    /// Stores the last successfully rendered width and height on each managed
    /// frame. A failed automatic reflow can then restore the user's resize
    /// inside the same enclosing Revit transaction instead of leaving stale
    /// text in changed frame geometry.
    /// </summary>
    internal static class FrameSuccessfulGeometryRepository
    {
        private static readonly Guid SchemaGuid = new Guid("AF9A853A-9498-4EE6-B2DC-B6252155B414");
        private const string LinkGuidField = "LinkGuid";
        private const string WidthFeetField = "WidthFeet";
        private const string HeightFeetField = "HeightFeet";
        private const string CapturedUtcTicksField = "CapturedUtcTicks";
        private const double DimensionToleranceFeet = 0.000000001;

        public static void CaptureSuccessful(
            Document document,
            Guid linkGuid,
            IList<ManagedFrameRecord> frames)
        {
            if (document == null || linkGuid == Guid.Empty || frames == null)
            {
                throw new ArgumentException("A document, link, and frame collection are required.");
            }

            Schema schema = GetOrCreateSchema();
            foreach (ManagedFrameRecord record in frames)
            {
                FamilyInstance frame = document.GetElement(record.FrameId) as FamilyInstance;
                double width;
                double height;
                if (!TryReadCurrentDimensions(frame, out width, out height))
                {
                    throw new InvalidOperationException(
                        "Managed frame '" + record.FrameGuid.ToString("D") +
                        "' does not expose writable RWP width and height parameters.");
                }

                Entity entity = new Entity(schema);
                entity.Set<string>(schema.GetField(LinkGuidField), linkGuid.ToString("D"));
                entity.Set<double>(schema.GetField(WidthFeetField), width, UnitTypeId.Feet);
                entity.Set<double>(schema.GetField(HeightFeetField), height, UnitTypeId.Feet);
                entity.Set<long>(schema.GetField(CapturedUtcTicksField), DateTime.UtcNow.Ticks);
                frame.SetEntity(entity);
            }
        }

        public static bool HasBaseline(FamilyInstance frame, Guid linkGuid)
        {
            double width;
            double height;
            return TryReadBaseline(frame, linkGuid, out width, out height);
        }

        public static FrameGeometryRestoreResult Restore(
            Document document,
            Guid linkGuid,
            IList<ManagedFrameRecord> frames)
        {
            FrameGeometryRestoreResult result = new FrameGeometryRestoreResult
            {
                Detail = String.Empty
            };
            if (document == null || linkGuid == Guid.Empty || frames == null)
            {
                result.FailureCount = 1;
                result.Detail = "Document, link, or frame collection was unavailable.";
                return result;
            }

            result.FrameCount = frames.Count;
            IList<string> details = new List<string>();
            foreach (ManagedFrameRecord record in frames)
            {
                FamilyInstance frame = document.GetElement(record.FrameId) as FamilyInstance;
                double baselineWidth;
                double baselineHeight;
                if (!TryReadBaseline(frame, linkGuid, out baselineWidth, out baselineHeight))
                {
                    result.MissingBaselineCount++;
                    details.Add(record.FrameGuid.ToString("D") + ": missing successful geometry baseline");
                    continue;
                }

                Parameter width = frame.LookupParameter(FrameContract.WidthParameter);
                Parameter height = frame.LookupParameter(FrameContract.HeightParameter);
                if (width == null || height == null || width.IsReadOnly || height.IsReadOnly ||
                    width.StorageType != StorageType.Double || height.StorageType != StorageType.Double)
                {
                    result.MarkFailure(record.FrameGuid);
                    details.Add(record.FrameGuid.ToString("D") + ": width or height is not writable");
                    continue;
                }

                try
                {
                    bool changed = false;
                    if (Math.Abs(width.AsDouble() - baselineWidth) > DimensionToleranceFeet)
                    {
                        if (!width.Set(baselineWidth))
                        {
                            result.MarkFailure(record.FrameGuid);
                            details.Add(record.FrameGuid.ToString("D") + ": width was not set");
                        }
                        changed = true;
                    }
                    if (Math.Abs(height.AsDouble() - baselineHeight) > DimensionToleranceFeet)
                    {
                        if (!height.Set(baselineHeight))
                        {
                            result.MarkFailure(record.FrameGuid);
                            details.Add(record.FrameGuid.ToString("D") + ": height was not set");
                        }
                        changed = true;
                    }
                    if (changed)
                    {
                        result.MarkChanged(record.FrameGuid);
                    }
                }
                catch (Exception exception)
                {
                    result.MarkFailure(record.FrameGuid);
                    details.Add(record.FrameGuid.ToString("D") + ": " + exception.Message);
                }
            }

            result.Detail = String.Join(" | ", details);
            return result;
        }

        public static void VerifyRestoredGeometry(
            Document document,
            Guid linkGuid,
            IList<ManagedFrameRecord> frames,
            FrameGeometryRestoreResult result)
        {
            if (document == null || linkGuid == Guid.Empty || frames == null || result == null)
            {
                if (result != null)
                {
                    result.FailureCount++;
                    result.Detail = String.IsNullOrEmpty(result.Detail)
                        ? "Document, link, frame collection, or restore result was unavailable."
                        : result.Detail + " | Document, link, frame collection, or restore result was unavailable.";
                }
                return;
            }

            IList<string> details = new List<string>();
            if (!String.IsNullOrEmpty(result.Detail))
            {
                details.Add(result.Detail);
            }

            foreach (ManagedFrameRecord record in frames)
            {
                FamilyInstance frame = document.GetElement(record.FrameId) as FamilyInstance;
                double baselineWidth;
                double baselineHeight;
                if (!TryReadBaseline(frame, linkGuid, out baselineWidth, out baselineHeight))
                {
                    continue;
                }

                double currentWidth;
                double currentHeight;
                if (!TryReadCurrentDimensions(frame, out currentWidth, out currentHeight))
                {
                    result.MarkFailure(record.FrameGuid);
                    details.Add(record.FrameGuid.ToString("D") + ": width or height could not be read back");
                    continue;
                }

                bool matchesBaseline = true;
                if (Math.Abs(currentWidth - baselineWidth) > DimensionToleranceFeet)
                {
                    result.MarkFailure(record.FrameGuid);
                    matchesBaseline = false;
                    details.Add(record.FrameGuid.ToString("D") + ": width did not match the successful baseline");
                }
                if (Math.Abs(currentHeight - baselineHeight) > DimensionToleranceFeet)
                {
                    result.MarkFailure(record.FrameGuid);
                    matchesBaseline = false;
                    details.Add(record.FrameGuid.ToString("D") + ": height did not match the successful baseline");
                }
                if (matchesBaseline)
                {
                    result.MarkVerified(record.FrameGuid);
                }
            }

            result.Detail = String.Join(" | ", details);
        }

        private static bool TryReadCurrentDimensions(
            FamilyInstance frame,
            out double width,
            out double height)
        {
            width = 0.0;
            height = 0.0;
            if (frame == null)
            {
                return false;
            }

            Parameter widthParameter = frame.LookupParameter(FrameContract.WidthParameter);
            Parameter heightParameter = frame.LookupParameter(FrameContract.HeightParameter);
            if (widthParameter == null || heightParameter == null ||
                widthParameter.StorageType != StorageType.Double ||
                heightParameter.StorageType != StorageType.Double)
            {
                return false;
            }

            width = widthParameter.AsDouble();
            height = heightParameter.AsDouble();
            return width > 0.0 && height > 0.0;
        }

        private static bool TryReadBaseline(
            FamilyInstance frame,
            Guid linkGuid,
            out double width,
            out double height)
        {
            width = 0.0;
            height = 0.0;
            Schema schema = Schema.Lookup(SchemaGuid);
            if (frame == null || schema == null || linkGuid == Guid.Empty)
            {
                return false;
            }

            Entity entity = frame.GetEntity(schema);
            if (!entity.IsValid())
            {
                return false;
            }

            Guid storedLink;
            if (!Guid.TryParse(entity.Get<string>(schema.GetField(LinkGuidField)), out storedLink) ||
                storedLink != linkGuid)
            {
                return false;
            }

            width = entity.Get<double>(schema.GetField(WidthFeetField), UnitTypeId.Feet);
            height = entity.Get<double>(schema.GetField(HeightFeetField), UnitTypeId.Feet);
            return width > 0.0 && height > 0.0;
        }

        private static Schema GetOrCreateSchema()
        {
            Schema existing = Schema.Lookup(SchemaGuid);
            if (existing != null)
            {
                return existing;
            }

            SchemaBuilder builder = new SchemaBuilder(SchemaGuid);
            builder.SetSchemaName("RwpSuccessfulFrameGeometry");
            builder.SetReadAccessLevel(AccessLevel.Public);
            builder.SetWriteAccessLevel(AccessLevel.Public);
            builder.SetDocumentation("Last successfully rendered RWP frame width and height.");
            builder.AddSimpleField(LinkGuidField, typeof(string));
            builder.AddSimpleField(WidthFeetField, typeof(double)).SetSpec(SpecTypeId.Length);
            builder.AddSimpleField(HeightFeetField, typeof(double)).SetSpec(SpecTypeId.Length);
            builder.AddSimpleField(CapturedUtcTicksField, typeof(long));
            return builder.Finish();
        }
    }
}
