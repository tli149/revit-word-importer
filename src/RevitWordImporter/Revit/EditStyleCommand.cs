using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitWordImporter.Core;
using RevitWordImporter.Docx;

namespace RevitWordImporter.Revit
{
    [Transaction(TransactionMode.Manual)]
    public sealed class EditStyleCommand : IExternalCommand
    {
        private const int MaximumBoundSetCalls = 30;
        private const int DisplayBoundConfirmationAttempts = 3;
        private const double WidthFactorDisplayStep = 0.001;
        private const double ParameterReadbackTolerance = 0.000000001;

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uiDocument = commandData.Application.ActiveUIDocument;
            Document document = uiDocument == null ? null : uiDocument.Document;
            if (document == null)
            {
                message = "Open a sheet in a project, then use Text Style.";
                return Result.Failed;
            }

            if (document != null && !WorksharingSafetyGate.TryAllowMutation(document, "Edit Style", ref message, Mutation.Style))
            {
                return Result.Cancelled;
            }

            ViewSheet sheet = document == null ? null : document.ActiveView as ViewSheet;
            if (sheet == null)
            {
                message = String.Empty;
                ProductDialog.Show("Word Importer - Text Style", "Open a sheet first.", "Open the sheet that has the linked Word file, then use Text Style.", String.Empty);
                return Result.Failed;
            }

            ImportLinkRecord link;
            string selectionFailure;
            LinkSelectionOutcome selectionOutcome = LinkSelectionService.SelectForSheet(
                document,
                sheet.Id,
                "Choose",
                "editing a linked DOCX style",
                out link,
                out selectionFailure);
            if (selectionOutcome != LinkSelectionOutcome.Selected)
            {
                message = String.Empty;
                if (selectionOutcome != LinkSelectionOutcome.Cancelled)
                {
                    ProductDialog.Show("Word Importer - Text Style", "This sheet has no linked Word files.", "Use Link Word File first.", selectionFailure);
                }
                else
                {
                    message = String.Empty;
                }
                return selectionOutcome == LinkSelectionOutcome.Cancelled
                    ? Result.Cancelled
                    : Result.Failed;
            }

            RwpStylePreset current;
            try
            {
                current = RwpStyleRepository.GetOrDefault(document, link);
                ManagedFrameRepository.RequireIdentifiableFrameText(document, sheet.Id,
                    ManagedFrameRepository.GetManagedFramesForLink(document, sheet.Id, link.LinkGuid));
            }
            catch (Exception exception)
            {
                message = String.Empty;
                FrameProblemException problem = exception as FrameProblemException;
                ProductDialog.Show("Word Importer - Text Style", problem == null
                    ? LinkStateText.StyleReadFailure(System.IO.Path.GetFileName(link.SourcePath)) : problem.UserSentence,
                    TransactionCommit.NothingWasChanged, LinkStateText.ExceptionText(exception));
                return Result.Failed;
            }

            RwpTextTypeChoice currentType;
            IList<RwpTextTypeChoice> textTypes = GetTextTypes(document, current.TextTypeId, out currentType);
            StyleApplyOutcome outcome = null;
            bool anyCommitted;
            System.Windows.Forms.DialogResult dialogResult;
            using (RwpStyleDialog dialog = new RwpStyleDialog(textTypes, currentType, current, document.GetUnits(), delegate(RwpStyleEditRequest candidate)
            {
                outcome = ApplyStyleForDialog(document, sheet, link, current, candidate);
                if (outcome.Committed)
                {
                    current = outcome.AppliedStyle;
                }
                return outcome;
            }))
            {
                dialogResult = dialog.ShowDialog();
                anyCommitted = dialog.AnyCommitted;
            }
            if (dialogResult != System.Windows.Forms.DialogResult.OK)
            {
                message = String.Empty;
                return anyCommitted ? Result.Succeeded : Result.Cancelled;
            }
            if (outcome == null)
            {
                message = String.Empty;
                return anyCommitted ? Result.Succeeded : Result.Cancelled;
            }
            return CompleteApply(outcome, anyCommitted, ref message);
        }

        internal static Result CompleteApply(StyleApplyOutcome outcome, bool anyCommitted, ref string message)
        {
            message = outcome.CommandMessage;
            if (outcome.Heading != null) ShowApplyOutcome(outcome);
            return anyCommitted ? Result.Succeeded : outcome.Result;
        }

        private const string RolledBackPrefix =
            "RWP style application failed and was rolled back. The prior style and rendered text were left unchanged. ";

        internal static StyleApplyOutcome ApplyStyleForDialog(
            Document document,
            ViewSheet sheet,
            ImportLinkRecord link,
            RwpStylePreset current,
            RwpStyleEditRequest request)
        {
            try
            {
                return ApplyStyle(document, sheet, link, current, request);
            }
            catch (Exception exception)
            {
                // Keep an escaped apply failure out of WinForms; fatal failures are reported from captured text only.
                string fileName = String.Empty;
                try
                {
                    fileName = System.IO.Path.GetFileName(link.SourcePath);
                }
                catch (Exception)
                {
                    // An unreadable stored path uses the generic heading.
                }

                return new StyleApplyOutcome
                {
                    Result = Result.Failed,
                    CommandMessage = String.Empty,
                    Heading = String.IsNullOrEmpty(fileName)
                        ? "Revit didn't confirm whether the text style was applied."
                        : "Revit didn't confirm whether the style of \"" + fileName + "\" was applied.",
                    NextStep = TransactionCommit.CheckTheModelBeforeContinuing,
                    Details = LinkStateText.ExceptionText(exception)
                };
            }
        }

        private static StyleApplyOutcome ApplyStyle(
            Document document,
            ViewSheet sheet,
            ImportLinkRecord link,
            RwpStylePreset current,
            RwpStyleEditRequest request)
        {
            string message = String.Empty;
            if (!WorksharingSafetyGate.TryAllowMutation(document, "Edit Style", ref message, Mutation.Style))
                return new StyleApplyOutcome { Result = Result.Cancelled, CommandMessage = message };

            StyleApplyOutcome outcome;
            string file = System.IO.Path.GetFileName(link.SourcePath);
            if (!RwpFontAvailability.IsInstalled(request.FontName))
            {
                return new StyleApplyOutcome
                {
                    Result = Result.Cancelled,
                    CommandMessage = String.Empty,
                    Heading = "The font \"" + request.FontName + "\" is not installed on this computer.",
                    NextStep = "Choose an installed font. Word Importer doesn't let Revit replace a missing font, because that would change how the text wraps.",
                    Details = String.Empty
                };
            }

            DocxSourceSnapshot snapshot;
            try
            {
                snapshot = new DocxImportService().ReadSnapshot(link.SourcePath);
            }
            catch (Exception exception)
            {
                SourceAccessState access = LinkRenderCore.ClassifyAccess(exception);
                return new StyleApplyOutcome
                {
                    Result = Result.Failed,
                    CommandMessage = String.Empty,
                    Heading = "The style was not applied to \"" + file + "\".",
                    NextStep = LinkStateText.SourceProblem(access, exception is InvalidDataException, link.SourcePath) + LinkStateText.StyleAndTextUnchanged,
                    Details = LinkStateText.ExceptionText(exception)
                };
            }

            NativeLayoutRenderer renderer = new NativeLayoutRenderer();
            string targetSheet = sheet.SheetNumber + " - " + sheet.Name;
            NativeLayoutResult layout;
            RwpStylePreset applied = null;
            string appliedTextTypeName = String.Empty;
            string settingsDetails = String.Empty;
            bool rollbackConfirmedAfterFailure = false;
            bool transactionCommitted = false;
            ChainedRenderFailurePreprocessor failures = null;
            try
            {
                IList<ManagedFrameRecord> frames = ManagedFrameRepository.GetManagedFramesForLink(document, sheet.Id, link.LinkGuid);
                Units projectUnits = document.GetUnits();
                Transaction transaction = new Transaction(document, "Word Importer: Text style");
                bool started = false;
                bool fatal = false;
                try
                {
                    TransactionCommit.Start(transaction);
                    started = true;
                    ManagedFrameRepository.MergeProjectIndex(document);
                    var configured = TransactionCommit.Configure(transaction, false);
                    if (document.IsWorkshared) failures = configured;
                    applied = CreateOrUpdatePreset(document, link.LinkGuid, current, request, projectUnits);
                    appliedTextTypeName = (document.GetElement(applied.TextTypeId) as TextNoteType).Name;
                    settingsDetails = StyleParameterText.Name(StyleParameterField.Font) + ": " + request.FontName + Environment.NewLine +
                        StyleParameterText.Name(StyleParameterField.TextSize) + ": " + RwpStyleDialog.FormatSheetLength(projectUnits, request.TextSizeFeet) + Environment.NewLine +
                        StyleParameterText.Name(StyleParameterField.WidthFactor) + ": " + request.WidthFactor.ToString("0.###", CultureInfo.InvariantCulture) + Environment.NewLine +
                        "Indent per level: " + RwpStyleDialog.FormatSheetLength(projectUnits, applied.IndentStepFeet) + Environment.NewLine +
                        "Gap after bullet or number: " + RwpStyleDialog.FormatSheetLength(projectUnits, applied.LabelGapFeet) + Environment.NewLine +
                        "Frame margin: " + RwpStyleDialog.FormatSheetLength(projectUnits, applied.FramePaddingFeet) + Environment.NewLine +
                        "Space between paragraphs: " + RwpStyleDialog.FormatSheetLength(projectUnits, applied.ParagraphSpacingFeet) + Environment.NewLine +
                        "Bottom safety margin: " + RwpStyleDialog.FormatSheetLength(projectUnits, applied.OverflowSafetyFeet);
                    renderer.Validate(document, link, frames, snapshot.ReadResult, applied);
                    layout = LinkRenderCore.RenderAndRecordInOpenTransaction(
                        document,
                        link,
                        frames,
                        snapshot,
                        applied,
                        renderer,
                        delegate { RwpStyleRepository.Upsert(document, applied); });
                    LinkRenderCore.RequireUnchanged(link, snapshot);
                    TransactionCommit.Require(transaction);
                    transactionCommitted = true;
                }
                catch (Autodesk.Revit.Exceptions.RegenerationFailedException)
                {
                    fatal = true;
                    TransactionCommit.AbandonAfterFatalRegeneration(transaction, started);
                    throw;
                }
                catch (TransactionNotCommittedException)
                {
                    throw;
                }
                catch (Exception)
                {
                    rollbackConfirmedAfterFailure = TransactionCommit.RollBackIfStillStarted(transaction);
                    throw;
                }
                finally
                {
                    TransactionCommit.DisposeOwned(transaction, fatal);
                }
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException exception)
            {
                Exception diagnostic = TransactionCommit.WithFailures(exception, failures, document, false);
                return ReportApplyFailure(
                    diagnostic,
                    TransactionCommit.DescribeNotConfirmedAfterFailure(exception),
                    link,
                    targetSheet,
                    renderer,
                    false,
                    transactionCommitted,
                    transactionCommitted ? applied : null);
            }
            catch (TransactionNotCommittedException exception)
            {
                exception = (TransactionNotCommittedException)TransactionCommit.WithFailures(
                    exception, failures, document, exception.ChangesDiscarded);
                return ReportApplyFailure(
                    exception,
                    (exception.ChangesDiscarded ? RolledBackPrefix : String.Empty) + exception.Message,
                    link,
                    targetSheet,
                    renderer,
                    false,
                    transactionCommitted,
                    transactionCommitted ? applied : null);
            }
            catch (Exception exception)
            {
                exception = TransactionCommit.WithFailures(exception, failures, document, rollbackConfirmedAfterFailure);
                return ReportApplyFailure(exception,
                    rollbackConfirmedAfterFailure ? exception.Message : TransactionCommit.DescribeNotConfirmedAfterFailure(exception),
                    link, targetSheet, renderer, rollbackConfirmedAfterFailure, transactionCommitted, transactionCommitted ? applied : null);
            }

            ArtifactWriteResult artifact;
            try
            {
                string report = "RWP Phase 5 style applied\n" +
                    "Preset: " + applied.PresetName + "\n" +
                    "Text type: " + appliedTextTypeName + "\n" +
                    "Font: " + request.FontName + "; printed size: " + (request.TextSizeFeet * 12.0).ToString("0.###", CultureInfo.InvariantCulture) + " in; width factor: " + request.WidthFactor.ToString("0.###", CultureInfo.InvariantCulture) + "\n" +
                    "Indent step: " + (applied.IndentStepFeet * 12.0).ToString("0.###", CultureInfo.InvariantCulture) + " in; label gap: " + (applied.LabelGapFeet * 12.0).ToString("0.###", CultureInfo.InvariantCulture) + " in\n" +
                    "Frame padding: " + (applied.FramePaddingFeet * 12.0).ToString("0.###", CultureInfo.InvariantCulture) + " in; paragraph spacing: " + (applied.ParagraphSpacingFeet * 12.0).ToString("0.###", CultureInfo.InvariantCulture) + " in\n\n" +
                    layout.BuildReport();
                artifact = Phase1ArtifactWriter.TryWrite("RWP_Phase5_Style.last.txt", report);
            }
            catch (Exception exception)
            {
                artifact = new ArtifactWriteResult(false, "RWP_Phase5_Style.last.txt", exception.ToString());
            }
            outcome = new StyleApplyOutcome
            {
                Result = Result.Succeeded,
                Committed = true,
                AppliedStyle = applied,
                CommandMessage = String.Empty,
                Heading = "Applied the text style \"" + applied.PresetName + "\" to \"" + file + "\".",
                NextStep = LinkStateText.Overflow(layout.OverflowParagraphCount) + (artifact.Written ? String.Empty : Environment.NewLine + artifact.AfterCommitUserSentence),
                Details = settingsDetails + Environment.NewLine + "Revit text type: " + appliedTextTypeName + (artifact.Written ? String.Empty : Environment.NewLine + artifact.UserDetails)
            };
            outcome.StatusLine = (outcome.Heading + (String.IsNullOrEmpty(outcome.NextStep) ? String.Empty : " " + outcome.NextStep))
                .Replace(Environment.NewLine, " ");
            return outcome;
        }

        private static void ShowApplyOutcome(StyleApplyOutcome outcome)
        {
            ProductDialog.Show("Word Importer - Text Style", outcome.Heading, outcome.NextStep, outcome.Details);
        }

        // Writes a diagnostic file only; nothing here touches the document, so
        // it is safe even when Revit has not confirmed the commit.
        private static StyleApplyOutcome ReportApplyFailure(
            Exception exception,
            string messageText,
            ImportLinkRecord link,
            string targetSheet,
            NativeLayoutRenderer renderer,
            bool rollbackConfirmedAfterFailure,
            bool committed,
            RwpStylePreset appliedStyle)
        {
            string diagnosticPath = TryWriteFailureDiagnostic(exception, link, targetSheet, renderer.DiagnosticTrace);

            bool rolledBack = exception is TransactionNotCommittedException
                ? ((TransactionNotCommittedException)exception).ChangesDiscarded
                : rollbackConfirmedAfterFailure;
            StyleParameterRejectedException rejected = TransactionCommit.Cause(exception) as StyleParameterRejectedException;
            if (rolledBack && rejected != null)
            {
                return new StyleApplyOutcome
                {
                    Result = Result.Failed,
                    RejectedField = rejected.Field,
                    BoundDirection = rejected.BoundDirection,
                    BoundText = rejected.BoundText
                };
            }
            string nextStep;
            string heading = LinkStateText.StyleFailureText(link.SourcePath, rolledBack, exception, out nextStep);
            string shownMessage = LinkStateText.ExceptionText(messageText, exception);
            return new StyleApplyOutcome
            {
                Result = Result.Failed,
                Committed = committed,
                AppliedStyle = appliedStyle,
                CommandMessage = String.Empty,
                Heading = heading,
                NextStep = nextStep,
                Details = shownMessage + (String.IsNullOrEmpty(diagnosticPath) ? String.Empty : Environment.NewLine + "Diagnostic: " + diagnosticPath)
            };
        }

        private static IList<RwpTextTypeChoice> GetTextTypes(Document document, ElementId currentTypeId, out RwpTextTypeChoice currentType)
        {
            IList<RwpTextTypeChoice> choices = new List<RwpTextTypeChoice>();
            currentType = null;
            foreach (TextNoteType type in new FilteredElementCollector(document).OfClass(typeof(TextNoteType)).Cast<TextNoteType>())
            {
                RwpTextTypeChoice choice = new RwpTextTypeChoice
                {
                    Id = type.Id,
                    Name = type.Name,
                    FontName = GetString(type, BuiltInParameter.TEXT_FONT, "Arial"),
                    TextSizeFeet = GetDouble(type, BuiltInParameter.TEXT_SIZE, 1.0 / 96.0),
                    WidthFactor = GetDouble(type, BuiltInParameter.TEXT_WIDTH_SCALE, 1.0)
                };
                if (choice.Id == currentTypeId)
                {
                    currentType = choice;
                }
                if (!choice.Name.StartsWith("RWP - ", StringComparison.Ordinal))
                {
                    choices.Add(choice);
                }
            }

            if (choices.Count == 0 && currentType == null)
            {
                throw new InvalidOperationException("This project has no Text Note types.");
            }
            if (currentType == null)
            {
                currentType = choices[0];
            }

            return choices;
        }

        private static RwpStylePreset CreateOrUpdatePreset(Document document, Guid linkGuid, RwpStylePreset current, RwpStyleEditRequest request, Units projectUnits)
        {
            TextNoteType baseType = document.GetElement(request.BaseTextTypeId) as TextNoteType;
            if (baseType == null)
            {
                throw new InvalidOperationException("The selected base Text Note type no longer exists.");
            }

            TextNoteType target = document.GetElement(current.TextTypeId) as TextNoteType;
            bool foreignTextUsesType = document.IsWorkshared && target != null && HasForeignTextUsingType(document, target.Id, linkGuid);
            if (target == null || !target.Name.StartsWith("RWP - ", StringComparison.Ordinal) ||
                !LinkModelPolicies.CanReuseTextType(document.IsWorkshared, foreignTextUsesType))
            {
                target = baseType.Duplicate(GetUniqueTypeName(document, "RWP - " + SanitizeTypeName(request.PresetName))) as TextNoteType;
            }

            if (target == null)
            {
                throw new InvalidOperationException("RWP could not create a dedicated Text Note type for this style.");
            }

            SetString(target, BuiltInParameter.TEXT_FONT, request.FontName, "Font", StyleParameterField.Font);
            SetDouble(projectUnits, target, BuiltInParameter.TEXT_SIZE, request.TextSizeFeet, "Text Size", StyleParameterField.TextSize);
            SetDouble(projectUnits, target, BuiltInParameter.TEXT_WIDTH_SCALE, request.WidthFactor, "Width Factor", StyleParameterField.WidthFactor);
            return new RwpStylePreset
            {
                LinkGuid = linkGuid,
                PresetName = request.PresetName,
                TextTypeId = target.Id,
                IndentStepFeet = request.IndentStepFeet,
                LabelGapFeet = request.LabelGapFeet,
                FramePaddingFeet = request.FramePaddingFeet,
                ParagraphSpacingFeet = request.ParagraphSpacingFeet,
                OverflowSafetyFeet = request.OverflowSafetyFeet
            };
        }

        private static bool HasForeignTextUsingType(Document document, ElementId typeId, Guid linkGuid)
        {
            foreach (TextNote note in new FilteredElementCollector(document).OfClass(typeof(TextNote)).Cast<TextNote>())
            {
                if (note.GetTypeId() != typeId) continue;
                GeneratedTextNoteRecord generated;
                if (!GeneratedTextNoteMetadata.TryGet(note, out generated) || generated.LinkGuid != linkGuid) return true;
            }
            return false;
        }

        private static string GetUniqueTypeName(Document document, string proposed)
        {
            ISet<string> existing = new HashSet<string>(
                new FilteredElementCollector(document).OfClass(typeof(TextNoteType)).Cast<TextNoteType>().Select(item => item.Name),
                StringComparer.OrdinalIgnoreCase);
            if (!existing.Contains(proposed))
            {
                return proposed;
            }

            for (int index = 2; ; index++)
            {
                string candidate = proposed + " " + index.ToString(CultureInfo.InvariantCulture);
                if (!existing.Contains(candidate))
                {
                    return candidate;
                }
            }
        }

        private static string SanitizeTypeName(string value)
        {
            const string invalid = "{}[]|;<>?`~";
            string sanitized = new String((value ?? "Style").Select(character => invalid.IndexOf(character) >= 0 ? '-' : character).ToArray()).Trim();
            return String.IsNullOrWhiteSpace(sanitized) ? "Style" : sanitized;
        }

        private static string GetString(TextNoteType type, BuiltInParameter parameter, string fallback)
        {
            Parameter value = type.get_Parameter(parameter);
            return value == null || String.IsNullOrWhiteSpace(value.AsString()) ? fallback : value.AsString();
        }

        private static double GetDouble(TextNoteType type, BuiltInParameter parameter, double fallback)
        {
            Parameter value = type.get_Parameter(parameter);
            return value == null || value.StorageType != StorageType.Double ? fallback : value.AsDouble();
        }

        private static void SetString(TextNoteType type, BuiltInParameter parameter, string value, string label, StyleParameterField field)
        {
            Parameter target = type.get_Parameter(parameter);
            if (target == null || target.IsReadOnly || target.StorageType != StorageType.String)
            {
                throw new InvalidOperationException("The dedicated Text Note type does not allow RWP to set " + label + ".");
            }
            if (!target.Set(value))
            {
                throw new StyleParameterRejectedException(label, field);
            }
        }

        private static void SetDouble(Units units, TextNoteType type, BuiltInParameter parameter, double value, string label, StyleParameterField field)
        {
            Parameter target = type.get_Parameter(parameter);
            if (target == null || target.IsReadOnly || target.StorageType != StorageType.Double)
            {
                throw new InvalidOperationException("The dedicated Text Note type does not allow RWP to set " + label + ".");
            }
            double anchor = 0.0;
            bool anchorRead = false;
            try
            {
                anchor = target.AsDouble();
                anchorRead = true;
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException)
            {
                throw;
            }
            catch (Exception)
            {
                // An unreadable anchor cannot supply a bound; the requested Set still determines the rejection.
            }
            if (!target.Set(value))
            {
                StyleParameterBoundDirection direction = StyleParameterBoundDirection.None;
                string boundText = null;
                if (anchorRead && field != StyleParameterField.Font)
                {
                    try
                    {
                        FindAcceptedSideBound(units, target, value, anchor, field, out direction, out boundText);
                    }
                    catch (Autodesk.Revit.Exceptions.RegenerationFailedException)
                    {
                        throw;
                    }
                    catch (Exception)
                    {
                        // A failed bound search must not replace Revit's original parameter rejection.
                        direction = StyleParameterBoundDirection.None;
                        boundText = null;
                    }
                }
                throw new StyleParameterRejectedException(label, field, direction, boundText);
            }
        }

        private static void FindAcceptedSideBound(
            Units units,
            Parameter target,
            double rejectedValue,
            double anchor,
            StyleParameterField field,
            out StyleParameterBoundDirection direction,
            out string boundText)
        {
            direction = StyleParameterBoundDirection.None;
            boundText = null;
            if (rejectedValue == anchor)
            {
                return;
            }

            direction = rejectedValue < anchor
                ? StyleParameterBoundDirection.Minimum
                : StyleParameterBoundDirection.Maximum;
            int setCalls = 1;
            if (!SetDoubleValueAccepted(target, anchor))
            {
                direction = StyleParameterBoundDirection.None;
                return;
            }
            setCalls++;

            double accuracyDisplay;
            ForgeTypeId displayUnit = null;
            if (field == StyleParameterField.TextSize)
            {
                FormatOptions options = units.GetFormatOptions(SpecTypeId.SheetLength);
                accuracyDisplay = options.Accuracy;
                displayUnit = options.GetUnitTypeId();
                if (accuracyDisplay <= 0.0)
                {
                    direction = StyleParameterBoundDirection.None;
                    return;
                }
                accuracyDisplay = UnitUtils.ConvertToInternalUnits(accuracyDisplay, displayUnit);
            }
            else
            {
                accuracyDisplay = WidthFactorDisplayStep;
            }
            double stopWidth = accuracyDisplay / 2.0;
            double accepted = anchor;
            double rejected = rejectedValue;
            // Reserve calls to verify the rounded display value within the same hard limit.
            while (setCalls < MaximumBoundSetCalls - DisplayBoundConfirmationAttempts && Math.Abs(accepted - rejected) >= stopWidth)
            {
                double candidate = accepted + (rejected - accepted) / 2.0;
                bool acceptedCandidate = SetDoubleValueAccepted(target, candidate);
                setCalls++;
                if (acceptedCandidate)
                {
                    accepted = candidate;
                }
                else
                {
                    rejected = candidate;
                }
            }

            double step = field == StyleParameterField.TextSize
                ? units.GetFormatOptions(SpecTypeId.SheetLength).Accuracy
                : WidthFactorDisplayStep;
            double acceptedDisplay = field == StyleParameterField.TextSize
                ? UnitUtils.ConvertFromInternalUnits(accepted, displayUnit)
                : accepted;
            double anchorDisplay = field == StyleParameterField.TextSize
                ? UnitUtils.ConvertFromInternalUnits(anchor, displayUnit)
                : anchor;
            double displayCandidate = direction == StyleParameterBoundDirection.Minimum
                ? Math.Ceiling(acceptedDisplay / step) * step
                : Math.Floor(acceptedDisplay / step) * step;
            if ((direction == StyleParameterBoundDirection.Minimum && displayCandidate > anchorDisplay) ||
                (direction == StyleParameterBoundDirection.Maximum && displayCandidate < anchorDisplay))
            {
                direction = StyleParameterBoundDirection.None;
                return;
            }

            for (int attempt = 0; attempt < DisplayBoundConfirmationAttempts && setCalls < MaximumBoundSetCalls; attempt++)
            {
                string candidateText;
                double candidateValue;
                if (field == StyleParameterField.TextSize)
                {
                    candidateValue = UnitUtils.ConvertToInternalUnits(displayCandidate, displayUnit);
                    candidateText = RwpStyleDialog.FormatSheetLength(units, candidateValue);
                    if (!UnitFormatUtils.TryParse(units, SpecTypeId.SheetLength, candidateText, out candidateValue))
                    {
                        direction = StyleParameterBoundDirection.None;
                        return;
                    }
                }
                else
                {
                    candidateText = displayCandidate.ToString("0.###", CultureInfo.CurrentCulture);
                    if (!Double.TryParse(candidateText, NumberStyles.Float, CultureInfo.CurrentCulture, out candidateValue) &&
                        !Double.TryParse(candidateText, NumberStyles.Float, CultureInfo.InvariantCulture, out candidateValue))
                    {
                        direction = StyleParameterBoundDirection.None;
                        return;
                    }
                }

                bool displayAccepted = SetDoubleValueAccepted(target, candidateValue);
                setCalls++;
                if (displayAccepted)
                {
                    boundText = candidateText;
                    return;
                }
                displayCandidate += direction == StyleParameterBoundDirection.Minimum ? step : -step;
                if ((direction == StyleParameterBoundDirection.Minimum && displayCandidate > anchorDisplay) ||
                    (direction == StyleParameterBoundDirection.Maximum && displayCandidate < anchorDisplay))
                {
                    direction = StyleParameterBoundDirection.None;
                    return;
                }
            }
            direction = StyleParameterBoundDirection.None;
            boundText = null;
        }

        private static bool SetDoubleValueAccepted(Parameter target, double value)
        {
            if (target.Set(value))
            {
                return true;
            }

            double actual = target.AsDouble();
            return Math.Abs(actual - value) <= ParameterReadbackTolerance;
        }

        internal sealed class StyleParameterRejectedException : InvalidOperationException
        {
            internal StyleParameterField Field { get; private set; }
            internal StyleParameterBoundDirection BoundDirection { get; private set; }
            internal string BoundText { get; private set; }
            internal StyleParameterRejectedException(string label, StyleParameterField field)
                : this(label, field, StyleParameterBoundDirection.None, null)
            {
            }

            internal StyleParameterRejectedException(
                string label,
                StyleParameterField field,
                StyleParameterBoundDirection boundDirection,
                string boundText)
                : base("The dedicated Text Note type does not allow RWP to set " + label + ".")
            {
                Field = field;
                BoundDirection = boundDirection;
                BoundText = boundText;
            }
        }

        private static string TryWriteFailureDiagnostic(Exception exception, ImportLinkRecord link, string targetSheet, string trace)
        {
            try
            {
                return Phase1ArtifactWriter.Write(
                    "RWP_Phase5_Style.last-error.txt",
                    "RWP Phase 5 style failure\n" +
                    "Link ID: " + link.LinkGuid.ToString("D") + "\n" +
                    "Target sheet: " + targetSheet + "\n\n" +
                    "Renderer trace:\n" + trace + "\n" +
                    exception);
            }
            catch
            {
                return String.Empty;
            }
        }
    }
}
