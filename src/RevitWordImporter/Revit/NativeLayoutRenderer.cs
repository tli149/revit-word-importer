using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using RevitWordImporter.Docx;

namespace RevitWordImporter.Revit
{
    /// <summary>
    /// Phase 3 native TextNote renderer. The caller owns one open Revit
    /// transaction; this class either returns a complete result or throws so
    /// the caller can roll back without damaging the last successful layout.
    /// </summary>
    internal sealed class NativeLayoutRenderer
    {
        private const double OverflowMarkGapMillimeters = 1.0;
        private readonly StringBuilder _diagnosticTrace = new StringBuilder();

        // A view box can disappear when the frame is hidden and can include flip controls.
        // Measure the family geometry the same way whether the frame is shown or hidden.
        // Reading the family bypasses the view, so check ownership before using its shape.
        internal static bool TryGetFrameBounds(FamilyInstance frame, View draftingView,
            out BoundingBoxXYZ bounds)
        {
            bounds = null;
            if (frame == null || draftingView == null) { return false; }

            if (frame.OwnerViewId != draftingView.Id) { return false; }

            XYZ minimum = null;
            XYZ maximum = null;
            using (Options options = new Options
            {
                ComputeReferences = false,
                IncludeNonVisibleObjects = false
            })
            {
                using (GeometryElement geometry = frame.GetOriginalGeometry(options))
                {
                    if (geometry == null) { return false; }

                    using (Transform toModel = frame.GetTransform())
                    {
                        CollectFrameExtents(geometry, toModel, ref minimum, ref maximum);
                    }
                }
            }

            if (minimum == null || maximum == null) { return false; }
            bounds = new BoundingBoxXYZ
            {
                Transform = Transform.Identity,
                Enabled = true,
                Min = minimum,
                Max = maximum
            };
            return true;
        }

        private static void CollectFrameExtents(GeometryElement geometry, Transform toModel,
            ref XYZ minimum, ref XYZ maximum)
        {
            if (geometry == null) { return; }

            foreach (GeometryObject item in geometry)
            {
                GeometryInstance instance = item as GeometryInstance;
                if (instance != null)
                {
                    using (Transform local = instance.Transform)
                    {
                        using (GeometryElement child = instance.GetSymbolGeometry(local))
                        {
                            CollectFrameExtents(child, toModel, ref minimum, ref maximum);
                        }
                    }
                    continue;
                }

                Curve curve = item as Curve;
                if (curve != null)
                {
                    if (curve.IsBound)
                    {
                        IncludeFrameSamples(curve.Tessellate(), toModel, ref minimum, ref maximum);
                    }
                    continue;
                }

                PolyLine polyLine = item as PolyLine;
                if (polyLine != null)
                {
                    IncludeFrameSamples(polyLine.GetCoordinates(), toModel, ref minimum, ref maximum);
                    continue;
                }

                Solid solid = item as Solid;
                if (solid != null)
                {
                    foreach (Edge edge in solid.Edges)
                    {
                        IncludeFrameSamples(edge.Tessellate(), toModel, ref minimum, ref maximum);
                    }
                    continue;
                }

                Autodesk.Revit.DB.Point point = item as Autodesk.Revit.DB.Point;
                if (point != null)
                {
                    IncludeFrameSamples(new XYZ[] { point.Coord }, toModel, ref minimum, ref maximum);
                    continue;
                }
            }
        }

        private static void IncludeFrameSamples(IEnumerable<XYZ> samples, Transform toModel,
            ref XYZ minimum, ref XYZ maximum)
        {
            foreach (XYZ sample in samples)
            {
                XYZ point = toModel.OfPoint(sample);
                if (minimum == null)
                {
                    minimum = point;
                    maximum = point;
                }
                else
                {
                    minimum = new XYZ(
                        Math.Min(minimum.X, point.X),
                        Math.Min(minimum.Y, point.Y),
                        Math.Min(minimum.Z, point.Z));
                    maximum = new XYZ(
                        Math.Max(maximum.X, point.X),
                        Math.Max(maximum.Y, point.Y),
                        Math.Max(maximum.Z, point.Z));
                }
            }
        }

        public string DiagnosticTrace
        {
            get { return _diagnosticTrace.ToString(); }
        }

        public void Validate(Document document, ImportLinkRecord link, IList<ManagedFrameRecord> frameRecords, DocxReadResult source, RwpStylePreset style)
        {
            BuildFrameStates(document, link, frameRecords, source, style);
        }

        public NativeLayoutResult Render(Document document, ImportLinkRecord link, IList<ManagedFrameRecord> frameRecords, DocxReadResult source, RwpStylePreset style)
        {
            _diagnosticTrace.Length = 0;
            ManagedFrameRepository.RequireIdentifiableFrameText(document, link.SheetId, frameRecords);
            if (style == null)
            {
                style = RwpStylePreset.CreateDefault(document, link.LinkGuid);
            }

            IList<FrameLayoutState> frames = BuildFrameStates(document, link, frameRecords, source, style);
            NativeLayoutResult result = new NativeLayoutResult
            {
                FrameCount = frames.Count,
                StylePresetName = style.PresetName,
                StyleTextTypeName = (document.GetElement(style.TextTypeId) as TextNoteType).Name
            };

            // Do not delete a pre-existing probe/generated note before the
            // replacement notes have been measured. Revit 2024 can invalidate
            // a newly-created view-specific TextNote when an unrelated note in
            // that view is deleted earlier in the same transaction.
            ISet<ElementId> oldNoteIds = GetPreviouslyOwnedNoteIds(document, link.LinkGuid);

            int frameIndex = 0;
            foreach (DocxParagraphNode paragraph in source.Paragraphs)
            {
                bool placed = false;
                bool useEmphasis = paragraph.BodyEmphasis.Count != 0 || paragraph.LabelEmphasis != null;
                while (frameIndex < frames.Count)
                {
                    FrameLayoutState frame = frames[frameIndex];
                    if (ParagraphPlacementCounts.IsBlankBodyParagraph(paragraph))
                    {
                        double structuralAnchorX = GetStructuralAnchorX(frame, paragraph);
                        double blankConsumedHeight = MeasureBlankParagraphHeight(document, frame, structuralAnchorX) + frame.ParagraphSpacingFeet;
                        if (frame.CursorTop - blankConsumedHeight >= frame.ContentBottom + frame.OverflowSafetyFeet)
                        {
                            frame.CursorTop -= blankConsumedHeight;
                            result.RecordParagraphAnchor(
                                frame.Record.FrameGuid,
                                paragraph,
                                structuralAnchorX,
                                structuralAnchorX);
                            placed = true;
                            Trace("paragraph " + paragraph.SourceIndex + " blank spacing retained");
                            break;
                        }

                        frameIndex++;
                        continue;
                    }

                    // Keep the freshly created TextNote objects through the
                    // first Regenerate. This is the same creation/measurement
                    // path proven by the Phase 1 benchmark. Revit may not yet
                    // resolve a just-created ElementId back through GetElement
                    // within this transaction.
                    IList<TextNote> tentative = new List<TextNote>();
                    GeneratedTextNoteRole failedRole;
                    if (!TryCreateTentativeParagraph(document, frame, paragraph, useEmphasis, tentative, out failedRole))
                    {
                        Trace(String.Format(
                            CultureInfo.InvariantCulture,
                            "paragraph {0} ({1}): emphasis skipped after text/range mismatch",
                            paragraph.SourceIndex,
                            failedRole));
                        document.Regenerate();

                        List<ElementId> tentativeIds = new List<ElementId>();
                        foreach (TextNote note in tentative)
                        {
                            if (note == null || note.Id == ElementId.InvalidElementId || document.GetElement(note.Id) == null)
                            {
                                throw new InvalidOperationException("A tentative RWP text note disappeared after an emphasis mismatch.");
                            }

                            tentativeIds.Add(note.Id);
                        }

                        DeleteNotes(document, tentativeIds);
                        foreach (ElementId noteId in tentativeIds)
                        {
                            if (document.GetElement(noteId) != null)
                            {
                                throw new InvalidOperationException("A tentative RWP text note remained after an emphasis mismatch.");
                            }
                        }

                        useEmphasis = false;
                        continue;
                    }

                    Trace("paragraph " + paragraph.SourceIndex + " created: " + DescribeNotes(tentative));
                    document.Regenerate();
                    Trace("paragraph " + paragraph.SourceIndex + " after regenerate: " + DescribeNotes(tentative));
                    double consumedHeight = tentative.Max(note => note.Height) + frame.ParagraphSpacingFeet;

                    if (frame.CursorTop - consumedHeight >= frame.ContentBottom + frame.OverflowSafetyFeet)
                    {
                        foreach (TextNote note in tentative)
                        {
                            GeneratedTextNoteRole role = note == tentative[0] && frame.LastParagraphHasLabel
                                ? GeneratedTextNoteRole.Label
                                : GeneratedTextNoteRole.Body;
                            GeneratedTextNoteMetadata.Attach(note, link.LinkGuid, frame.Record.FrameGuid, paragraph.SourceIndex, role);
                            result.GeneratedTextNoteCount++;
                            if (frame.FirstGeneratedNoteId == ElementId.InvalidElementId)
                            {
                                frame.FirstGeneratedNoteId = note.Id;
                            }
                        }

                        frame.CursorTop -= consumedHeight;
                        result.RecordParagraphAnchor(
                            frame.Record.FrameGuid,
                            paragraph,
                            frame.LastParagraphAnchorX,
                            frame.LastParagraphBodyX);
                        placed = true;
                        break;
                    }

                    DeleteNotes(document, tentative.Select(note => note.Id));
                    frameIndex++;
                }

                if (!placed)
                {
                    break;
                }
            }

            result.AssertHierarchyAnchorMonotonic();

            ParagraphPlacementCounts placementCounts = ParagraphPlacementCounts.Count(
                source.Paragraphs,
                result.ParagraphAnchors.Count);
            result.SourceParagraphCount = placementCounts.SourceParagraphCount;
            result.PlacedParagraphCount = placementCounts.PlacedParagraphCount;
            result.OverflowParagraphCount = placementCounts.OverflowParagraphCount;
            result.FirstOverflowParagraphIndex = placementCounts.FirstOverflowParagraphIndex;

            ElementId overflowMarkId = ElementId.InvalidElementId;
            if (placementCounts.OverflowParagraphCount > 0)
            {
                FrameLayoutState lastFrame = frames[frames.Count - 1];
                overflowMarkId = CreateOverflowMark(
                    document,
                    link.LinkGuid,
                    lastFrame,
                    placementCounts.OverflowParagraphCount);
                result.GeneratedTextNoteCount++;
            }

            DeleteNotes(document, oldNoteIds, checkExistingText: true);
            if (overflowMarkId != ElementId.InvalidElementId)
            {
                TextNote overflowMark = document.GetElement(overflowMarkId) as TextNote;
                GeneratedTextNoteRecord overflowRecord;
                int storedOverflowCount;
                if (overflowMark == null ||
                    !GeneratedTextNoteMetadata.TryGet(overflowMark, out overflowRecord) ||
                    !GeneratedTextNoteMetadata.TryGetOverflowCount(overflowRecord, out storedOverflowCount) ||
                    storedOverflowCount != placementCounts.OverflowParagraphCount)
                {
                    throw new InvalidOperationException("The generated overflow mark could not be verified after replacing the previous text.");
                }
            }

            foreach (FrameLayoutState frame in frames)
            {
                // Re-acquire the frame after deleting old notes. Revit can
                // invalidate cached Element wrappers after a document change.
                FamilyInstance currentFrame = document.GetElement(frame.Record.FrameId) as FamilyInstance;
                if (currentFrame == null)
                {
                    throw new InvalidOperationException("A managed RWP frame disappeared during rendering.");
                }

                FrameMetadata.Attach(currentFrame, frame.FirstGeneratedNoteId);
                frame.Record.TextNoteId = frame.FirstGeneratedNoteId;
                ManagedFrameRepository.RegisterManagedFrame(document, frame.Record);
            }

            return result;
        }

        private static IList<FrameLayoutState> BuildFrameStates(
            Document document,
            ImportLinkRecord link,
            IList<ManagedFrameRecord> frameRecords,
            DocxReadResult source,
            RwpStylePreset style)
        {
            if (document == null || link == null || link.LinkGuid == Guid.Empty || source == null)
            {
                throw new ArgumentException("A document, import link, and parsed source are required for rendering.");
            }

            if (frameRecords == null || frameRecords.Count == 0)
            {
                throw new InvalidOperationException("Place at least one managed RWP frame on this sheet before rendering the linked DOCX.");
            }

            if (style == null)
            {
                style = RwpStylePreset.CreateDefault(document, link.LinkGuid);
            }

            style.Validate(document, link.LinkGuid);
            ElementId textTypeId = style.TextTypeId;

            double minimumTextWidth = TextNote.GetMinimumAllowedWidth(document, textTypeId);
            int deepestEffectiveLevel = source.Paragraphs
                .Select(item => Math.Max(0, item.HierarchyLevel))
                .DefaultIfEmpty(0)
                .Max();

            IList<FrameLayoutState> states = new List<FrameLayoutState>();
            foreach (ManagedFrameRecord record in frameRecords.OrderBy(item => item.FlowOrder).ThenBy(item => item.FrameGuid))
            {
                FamilyInstance frame = document.GetElement(record.FrameId) as FamilyInstance;
                ViewDrafting draftingView = document.GetElement(record.DraftingViewId) as ViewDrafting;
                if (frame == null || draftingView == null || draftingView.Scale != 1 || record.RequiredViewScale != 1)
                {
                    throw new InvalidOperationException("Every RWP frame must exist in its dedicated 1:1 Drafting View before rendering.");
                }

                Guid existingLink;
                if (!FrameLinkMetadata.TryGetLinkGuid(frame, out existingLink) || existingLink != link.LinkGuid)
                {
                    throw new InvalidOperationException("Every rendered frame must already be explicitly assigned to the selected RWP DOCX link.");
                }

                Parameter widthParameter = frame.LookupParameter(FrameContract.WidthParameter);
                Parameter heightParameter = frame.LookupParameter(FrameContract.HeightParameter);
                LocationPoint location = frame.Location as LocationPoint;
                if (widthParameter == null || heightParameter == null || location == null ||
                    widthParameter.StorageType != StorageType.Double || heightParameter.StorageType != StorageType.Double)
                {
                    throw new InvalidOperationException("An RWP frame is missing its required size parameters or anchor location.");
                }

                // Measured in Revit: the view box top can stay at the family
                // origin above the drawn top edge. Seed-oriented frames still
                // use the lower left and size parameters; rotated or mirrored
                // frames use the measured width and height.
                BoundingBoxXYZ frameBounds;
                if (!TryGetFrameBounds(frame, draftingView, out frameBounds))
                {
                    throw new FrameShapeUnreadableException(frame.Id.Value, draftingView.Name);
                }

                double frameWidth = widthParameter.AsDouble();
                double frameHeight = heightParameter.AsDouble();
                double boundsWidth = frameBounds.Max.X - frameBounds.Min.X;
                double boundsHeight = frameBounds.Max.Y - frameBounds.Min.Y;
                if (boundsWidth <= 0.0 || boundsHeight <= 0.0 || frameWidth <= 0.0 || frameHeight <= 0.0)
                {
                    throw new InvalidOperationException("An RWP frame's width or height is zero or less in its Drafting View.");
                }

                Transform frameTransform = frame.GetTransform();
                bool isSeedOrientation = !frame.Mirrored &&
                    frameTransform.BasisX.IsAlmostEqualTo(draftingView.RightDirection) &&
                    frameTransform.BasisY.IsAlmostEqualTo(draftingView.UpDirection);
                double contentWidth = (isSeedOrientation ? frameWidth : boundsWidth) - (2.0 * style.FramePaddingFeet);
                double bodyWidth = contentWidth - (deepestEffectiveLevel * style.IndentStepFeet);
                if ((!isSeedOrientation && boundsHeight <= (2.0 * style.FramePaddingFeet)) ||
                    contentWidth < minimumTextWidth ||
                    bodyWidth < minimumTextWidth)
                {
                    throw new FrameTooSmallException("An RWP frame is too small for the selected Revit Text Note type and the source's deepest indent level.");
                }

                states.Add(new FrameLayoutState
                {
                    Record = record,
                    Frame = frame,
                    TextTypeId = textTypeId,
                    DraftingViewId = draftingView.Id,
                    MinimumTextWidth = minimumTextWidth,
                    IndentStepFeet = style.IndentStepFeet,
                    LabelGapFeet = style.LabelGapFeet,
                    ParagraphSpacingFeet = style.ParagraphSpacingFeet,
                    OverflowSafetyFeet = style.OverflowSafetyFeet,
                    ContentLeft = frameBounds.Min.X + style.FramePaddingFeet,
                    ContentRight = frameBounds.Min.X + (isSeedOrientation ? frameWidth : boundsWidth) - style.FramePaddingFeet,
                    CursorTop = frameBounds.Min.Y + (isSeedOrientation ? frameHeight : boundsHeight) - style.FramePaddingFeet,
                    ContentBottom = frameBounds.Min.Y + style.FramePaddingFeet,
                    FrameBottom = frameBounds.Min.Y,
                    Z = (frameBounds.Min.Z + frameBounds.Max.Z) / 2.0,
                    FirstGeneratedNoteId = ElementId.InvalidElementId
                });
            }

            return states;
        }

        private static bool TryCreateTentativeParagraph(
            Document document,
            FrameLayoutState frame,
            DocxParagraphNode paragraph,
            bool useEmphasis,
            IList<TextNote> notes,
            out GeneratedTextNoteRole failedRole)
        {
            failedRole = GeneratedTextNoteRole.Body;
            bool hasLabel = !String.IsNullOrWhiteSpace(paragraph.DisplayLabel);
            bool hasBodyText = !String.IsNullOrWhiteSpace(paragraph.PlainText);
            frame.LastParagraphHasLabel = hasLabel;
            double bodyLeft = GetStructuralAnchorX(frame, paragraph);
            frame.LastParagraphAnchorX = bodyLeft;
            frame.LastParagraphBodyX = bodyLeft;
            double bodyWidth = frame.ContentRight - bodyLeft;

            if (hasLabel)
            {
                bool fixedColumn = ListLabelLayoutPolicy.UsesFixedBodyColumn(paragraph);
                TextNote label;
                if (fixedColumn)
                {
                    // Revit interprets a right-aligned TextNote coordinate as
                    // its right edge. Align compact ordinal labels to one
                    // hanging-indent edge and start every body at the same tab
                    // column, so "10." cannot push its body beyond "1.".
                    double labelRight = bodyLeft + frame.IndentStepFeet;
                    label = CreateUnwrappedTextNote(
                        document,
                        frame.TextTypeId,
                        frame.DraftingViewId,
                        new XYZ(labelRight, frame.CursorTop, frame.Z),
                        paragraph.DisplayLabel,
                        HorizontalTextAlignment.Right);
                }
                else
                {
                    // Descriptive labels such as "PART 1 -" are not compact
                    // list ordinals. Preserve their natural measured width.
                    label = CreateUnwrappedTextNote(
                        document,
                        frame.TextTypeId,
                        frame.DraftingViewId,
                        new XYZ(bodyLeft, frame.CursorTop, frame.Z),
                        paragraph.DisplayLabel,
                        HorizontalTextAlignment.Left);
                }

                notes.Add(label);
                failedRole = GeneratedTextNoteRole.Label;
                if (!TryApplyEmphasis(label, paragraph, failedRole, useEmphasis))
                {
                    return false;
                }

                if (fixedColumn)
                {
                    bodyLeft += ListLabelLayoutPolicy.GetFixedBodyOffsetFeet(
                        frame.IndentStepFeet,
                        frame.LabelGapFeet);
                }
                else
                {
                    document.Regenerate();
                    bodyLeft = GetVisibleTextRight(label, document.GetElement(frame.DraftingViewId) as View) + frame.LabelGapFeet;
                }
                frame.LastParagraphBodyX = bodyLeft;
                bodyWidth = frame.ContentRight - bodyLeft;
                if (hasBodyText && bodyWidth < frame.MinimumTextWidth)
                {
                    throw new InvalidOperationException(
                        "A list label leaves too little width for its body in an RWP frame. Widen the frame or shorten the label.");
                }
            }

            if (hasBodyText)
            {
                TextNote body = CreateTextNote(
                    document,
                    frame.TextTypeId,
                    frame.DraftingViewId,
                    new XYZ(bodyLeft, frame.CursorTop, frame.Z),
                    bodyWidth,
                    paragraph.PlainText,
                    HorizontalTextAlignment.Left);
                notes.Add(body);
                failedRole = GeneratedTextNoteRole.Body;
                if (!TryApplyEmphasis(body, paragraph, failedRole, useEmphasis))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool TryApplyEmphasis(
            TextNote note,
            DocxParagraphNode paragraph,
            GeneratedTextNoteRole role,
            bool useEmphasis)
        {
            if (!useEmphasis)
            {
                return true;
            }

            string sourceText;
            IList<DocxEmphasisRange> sourceRanges;
            if (role == GeneratedTextNoteRole.Label)
            {
                sourceText = paragraph.DisplayLabel;
                sourceRanges = new List<DocxEmphasisRange>();
                if (paragraph.LabelEmphasis != null)
                {
                    sourceRanges.Add(paragraph.LabelEmphasis);
                }
            }
            else
            {
                sourceText = paragraph.PlainText;
                sourceRanges = paragraph.BodyEmphasis;
            }

            using (FormattedText formatted = note.GetFormattedText())
            {
                string actualText = formatted.GetPlainText();
                if (sourceText != null)
                {
                    for (int index = 0; index < sourceText.Length; index++)
                    {
                        if (Char.IsSurrogate(sourceText[index]))
                        {
                            using (TextRange entireText = formatted.AsTextRange())
                            {
                                if (entireText.Length != actualText.Length)
                                {
                                    return false;
                                }
                            }

                            break;
                        }
                    }
                }

                IList<DocxEmphasisRange> mappedRanges;
                if (!DocxEmphasisRange.TryMapToNote(sourceText, actualText, sourceRanges, out mappedRanges))
                {
                    return false;
                }

                bool hasChanges = false;
                foreach (DocxEmphasisRange range in mappedRanges)
                {
                    using (TextRange textRange = new TextRange(range.Start, range.Length))
                    {
                        if (range.Bold)
                        {
                            formatted.SetBoldStatus(textRange, true);
                            hasChanges = true;
                        }

                        if (range.Italic)
                        {
                            formatted.SetItalicStatus(textRange, true);
                            hasChanges = true;
                        }

                        if (range.Underline)
                        {
                            formatted.SetUnderlineStatus(textRange, true);
                            hasChanges = true;
                        }
                    }
                }

                if (hasChanges)
                {
                    note.SetFormattedText(formatted);
                }
            }

            return true;
        }

        private static double GetStructuralAnchorX(FrameLayoutState frame, DocxParagraphNode paragraph)
        {
            return frame.ContentLeft + (Math.Max(0, paragraph.HierarchyLevel) * frame.IndentStepFeet);
        }

        private static double MeasureBlankParagraphHeight(Document document, FrameLayoutState frame, double anchorX)
        {
            TextNote measurement = CreateTextNote(
                document,
                frame.TextTypeId,
                frame.DraftingViewId,
                new XYZ(anchorX, frame.CursorTop, frame.Z),
                frame.ContentRight - anchorX,
                "x",
                HorizontalTextAlignment.Left);
            document.Regenerate();
            double height = measurement.Height;
            document.Delete(measurement.Id);
            return height;
        }

        private static TextNote CreateTextNote(
            Document document,
            ElementId textTypeId,
            ElementId draftingViewId,
            XYZ coordinate,
            double width,
            string text,
            HorizontalTextAlignment alignment)
        {
            using (TextNoteOptions options = new TextNoteOptions(textTypeId))
            {
                options.HorizontalAlignment = alignment;
                options.VerticalAlignment = VerticalTextAlignment.Top;
                return TextNote.Create(document, draftingViewId, coordinate, width, text, options);
            }
        }

        private static ElementId CreateOverflowMark(
            Document document,
            Guid linkGuid,
            FrameLayoutState frame,
            int count)
        {
            double gap = UnitUtils.ConvertToInternalUnits(OverflowMarkGapMillimeters, UnitTypeId.Millimeters);
            XYZ upperRight = new XYZ(frame.ContentRight, frame.FrameBottom - gap, frame.Z);
            // Text beside a label is narrower than the frame, so a frame that is wide enough to draw
            // can still be wider than Revit allows for one text note.
            double width = Math.Min(
                frame.ContentRight - frame.ContentLeft,
                TextNote.GetMaximumAllowedWidth(document, frame.TextTypeId));
            TextNote note = CreateTextNote(
                document,
                frame.TextTypeId,
                frame.DraftingViewId,
                upperRight,
                width,
                LinkStateText.OverflowMark(count),
                HorizontalTextAlignment.Right);
            document.Regenerate();
            GeneratedTextNoteMetadata.AttachOverflowMark(note, linkGuid, frame.Record.FrameGuid, count);

            View ownerView = document.GetElement(note.OwnerViewId) as View;
            if (ownerView == null)
            {
                throw new InvalidOperationException("The generated overflow mark has no owner view.");
            }

            TryColorOverflowMark(ownerView, note.Id);
            return note.Id;
        }

        private static void TryColorOverflowMark(View view, ElementId noteId)
        {
            if (!view.AreGraphicsOverridesAllowed())
            {
                return;
            }

            OverrideGraphicSettings settings = new OverrideGraphicSettings();
            settings.SetProjectionLineColor(new Autodesk.Revit.DB.Color(255, 0, 0));
            view.SetElementOverrides(noteId, settings);
        }

        private static TextNote CreateUnwrappedTextNote(
            Document document,
            ElementId textTypeId,
            ElementId draftingViewId,
            XYZ coordinate,
            string text,
            HorizontalTextAlignment alignment)
        {
            using (TextNoteOptions options = new TextNoteOptions(textTypeId))
            {
                options.HorizontalAlignment = alignment;
                options.VerticalAlignment = VerticalTextAlignment.Top;
                return TextNote.Create(document, draftingViewId, coordinate, text, options);
            }
        }

        private static double GetVisibleTextRight(TextNote note, View view)
        {
            BoundingBoxXYZ bounds = note == null || view == null ? null : note.get_BoundingBox(view);
            if (bounds == null || bounds.Max == null)
            {
                throw new InvalidOperationException("A generated RWP list label has no visible bounds in its Drafting View.");
            }

            return bounds.Max.X;
        }

        private static ISet<ElementId> GetPreviouslyOwnedNoteIds(Document document, Guid linkGuid)
        {
            return new HashSet<ElementId>(GeneratedTextNoteMetadata.GetForLink(document, linkGuid)
                .Select(item => item.NoteId));
        }

        private static void DeleteNotes(Document document, IEnumerable<ElementId> ids, bool checkExistingText = false)
        {
            ISet<ElementId> protectedNotes = null;
            if (checkExistingText)
            {
                protectedNotes = new HashSet<ElementId>(
                    new FilteredElementCollector(document).OfClass(typeof(TextNote)).ToElementIds());
                protectedNotes.ExceptWith(ids);
            }

            foreach (ElementId id in ids.Distinct().ToList())
            {
                if (id != ElementId.InvalidElementId && document.GetElement(id) != null)
                {
                    ICollection<ElementId> deleted = document.Delete(id);
                    if (protectedNotes != null && protectedNotes.Overlaps(deleted))
                        throw new InvalidOperationException("Revit attempted to delete an existing text note outside the generated-note set.");
                }
            }
        }

        private void Trace(string line)
        {
            if (_diagnosticTrace.Length < 4000)
            {
                _diagnosticTrace.AppendLine(line);
            }
        }

        private static string DescribeNotes(IEnumerable<TextNote> notes)
        {
            return String.Join(", ", notes.Select(note =>
            {
                if (note == null)
                {
                    return "note=null";
                }

                try
                {
                    return "id=" + note.Id.Value.ToString(CultureInfo.InvariantCulture) +
                        "; valid=" + note.IsValidObject;
                }
                catch
                {
                    return "note=invalid";
                }
            }).ToArray());
        }

        private sealed class FrameLayoutState
        {
            public ManagedFrameRecord Record { get; set; }
            public FamilyInstance Frame { get; set; }
            public ElementId TextTypeId { get; set; }
            public ElementId DraftingViewId { get; set; }
            public double ContentLeft { get; set; }
            public double ContentRight { get; set; }
            public double CursorTop { get; set; }
            public double ContentBottom { get; set; }
            public double FrameBottom { get; set; }
            public double MinimumTextWidth { get; set; }
            public double IndentStepFeet { get; set; }
            public double LabelGapFeet { get; set; }
            public double ParagraphSpacingFeet { get; set; }
            public double OverflowSafetyFeet { get; set; }
            public double Z { get; set; }
            public bool LastParagraphHasLabel { get; set; }
            public double LastParagraphAnchorX { get; set; }
            public double LastParagraphBodyX { get; set; }
            public ElementId FirstGeneratedNoteId { get; set; }
        }
    }

    internal sealed class NativeLayoutResult
    {
        public int FrameCount { get; set; }
        public int SourceParagraphCount { get; set; }
        public int PlacedParagraphCount { get; set; }
        public int GeneratedTextNoteCount { get; set; }
        public int FirstOverflowParagraphIndex { get; set; }
        public int OverflowParagraphCount { get; set; }
        public string StylePresetName { get; set; }
        public string StyleTextTypeName { get; set; }
        public bool HierarchyAnchorMonotonic { get; private set; }
        public IList<ParagraphAnchorEvidence> ParagraphAnchors { get; private set; }

        public NativeLayoutResult()
        {
            FirstOverflowParagraphIndex = -1;
            ParagraphAnchors = new List<ParagraphAnchorEvidence>();
        }

        public void RecordParagraphAnchor(
            Guid frameGuid,
            DocxParagraphNode paragraph,
            double anchorXFeet,
            double bodyStartXFeet)
        {
            ParagraphAnchors.Add(new ParagraphAnchorEvidence
            {
                FrameGuid = frameGuid,
                SourceIndex = paragraph.SourceIndex,
                EffectiveHierarchyLevel = paragraph.HierarchyLevel,
                EffectiveLeftIndentTwips = paragraph.EffectiveLeftIndentTwips,
                AnchorXFeet = anchorXFeet,
                BodyStartXFeet = bodyStartXFeet
            });
        }

        public void AssertHierarchyAnchorMonotonic()
        {
            const double tolerance = 0.000001;
            foreach (IGrouping<Guid, ParagraphAnchorEvidence> frame in ParagraphAnchors.GroupBy(item => item.FrameGuid))
            {
                double previousX = Double.NegativeInfinity;
                foreach (IGrouping<int, ParagraphAnchorEvidence> level in frame.GroupBy(item => item.EffectiveHierarchyLevel).OrderBy(item => item.Key))
                {
                    double minimum = level.Min(item => item.AnchorXFeet);
                    double maximum = level.Max(item => item.AnchorXFeet);
                    if (maximum - minimum > tolerance || minimum + tolerance < previousX)
                    {
                        throw new InvalidOperationException("Rendered paragraph structural-anchor X coordinates are not monotonic by effective hierarchy level.");
                    }

                    previousX = minimum;
                }
            }

            HierarchyAnchorMonotonic = true;
        }

        public string BuildAnchorCsv()
        {
            StringBuilder csv = new StringBuilder();
            csv.AppendLine("frame_guid,source_index,effective_hierarchy_level,effective_left_indent_twips,structural_anchor_x_feet,body_start_x_feet");
            foreach (ParagraphAnchorEvidence item in ParagraphAnchors.OrderBy(item => item.FrameGuid).ThenBy(item => item.SourceIndex))
            {
                csv.AppendFormat(
                    CultureInfo.InvariantCulture,
                    "{0},{1},{2},{3},{4:F6},{5:F6}\n",
                    item.FrameGuid.ToString("D"),
                    item.SourceIndex,
                    item.EffectiveHierarchyLevel,
                    item.EffectiveLeftIndentTwips,
                    item.AnchorXFeet,
                    item.BodyStartXFeet);
            }

            return csv.ToString();
        }

        public string BuildReport()
        {
            StringBuilder report = new StringBuilder();
            report.AppendLine("RWP Phase 3 native layout result");
            report.AppendLine("Frames: " + FrameCount.ToString(CultureInfo.InvariantCulture));
            report.AppendLine("Source paragraphs: " + SourceParagraphCount.ToString(CultureInfo.InvariantCulture));
            report.AppendLine("Placed paragraphs: " + PlacedParagraphCount.ToString(CultureInfo.InvariantCulture));
            report.AppendLine("Generated TextNotes: " + GeneratedTextNoteCount.ToString(CultureInfo.InvariantCulture));
            report.AppendLine("Style preset: " + (StylePresetName ?? "RWP Default"));
            report.AppendLine("Text type: " + (StyleTextTypeName ?? "default"));
            report.AppendLine("Hierarchy anchor X monotonicity: " + (HierarchyAnchorMonotonic ? "PASS" : "NOT CHECKED"));
            if (OverflowParagraphCount > 0)
            {
                report.AppendLine("Overflow: " + OverflowParagraphCount.ToString(CultureInfo.InvariantCulture) +
                    " paragraph(s), starting at source index " + FirstOverflowParagraphIndex.ToString(CultureInfo.InvariantCulture) + ".");
            }
            else
            {
                report.AppendLine("Overflow: none.");
            }

            return report.ToString();
        }
    }

    internal sealed class FrameTooSmallException : FrameProblemException
    {
        public FrameTooSmallException(string message)
            : base(message, "A frame is too small for this text style and indent depth. Make the frame larger, or choose a smaller text size or frame margin, then try again.")
        {
        }
    }

    internal sealed class LinkFramesUnresolvedException : FrameProblemException
    {
        internal LinkFramesUnresolvedException(string detail)
            : base(detail, "Word Importer can't tell which frames on the sheet belong to this file. Check the frames in Frame Report, then try again.")
        {
        }
    }

    internal sealed class FrameShapeUnreadableException : FrameProblemException
    {
        private const string DiagnosticFormat = "Word Importer couldn't read an RWP frame's lines from its family. Frame ID: {0}. Drafting view: \"{1}\".";
        private const string UserFormat = "Word Importer can't use the frame with ID {0} in drafting view \"{1}\". Open the frame's family and check that it still has its lines.";

        internal long FrameElementId { get; private set; }
        internal string DraftingViewName { get; private set; }

        internal FrameShapeUnreadableException(long frameElementId, string draftingViewName)
            : base(String.Format(CultureInfo.InvariantCulture, DiagnosticFormat,
                    frameElementId, draftingViewName),
                String.Format(CultureInfo.InvariantCulture, UserFormat,
                    frameElementId, draftingViewName))
        {
            FrameElementId = frameElementId;
            DraftingViewName = draftingViewName;
        }
    }

    internal sealed class ParagraphAnchorEvidence
    {
        public Guid FrameGuid { get; set; }
        public int SourceIndex { get; set; }
        public int EffectiveHierarchyLevel { get; set; }
        public int EffectiveLeftIndentTwips { get; set; }
        public double AnchorXFeet { get; set; }
        public double BodyStartXFeet { get; set; }
    }
}
