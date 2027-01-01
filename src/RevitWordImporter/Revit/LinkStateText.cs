using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using RevitWordImporter.Core;
using RevitWordImporter.Docx;

namespace RevitWordImporter.Revit
{
    internal enum ManageLinksOperation
    {
        Update,
        UpdateChangedOnSheet,
        MoveFrame,
        DeleteLink,
        UseEmptyFrame,
        UseOldFrame,
        ConvertOldFrame
    }

    internal static class LinkStateText
    {
        private const string UndisplayableError = "This error message isn't shown because it contains characters Word Importer doesn't display.";
        internal const string LocalCopyRequired = "Word Importer can't change this model. Open your local copy of the central model, then try again.";
        internal const string ServerOrCloud = "Word Importer can't change models on Revit Server or in the cloud. You can still use Frame Report and Manage Links.";
        internal const string WorksharedUnavailable = "Not available in workshared models.";
        internal const string WorksharedUpdates = "This project is workshared. You can update text here. Other changes aren't available.";
        internal const string NoUpdate = "No Word file was updated. Nothing was changed.";
        internal const string UpdateFailed = "The update failed.";

        internal static string UnidentifiedFrameText(string sheetNumber)
        {
            return "The frame on sheet " + sheetNumber + " contains text that Word Importer can't identify. If you don't need that text, delete it, then try again.";
        }

        internal static string SourceChanged(string sourcePath)
        {
            return "\"" + Path.GetFileName(sourcePath ?? String.Empty) + "\" changed during the update. The text on the sheet was not changed. Try again.";
        }

        private static string RefusalText(Exception failure)
        {
            var commit = failure as TransactionNotCommittedException;
            return commit == null || !commit.ChangesDiscarded ? null : RefusalText(commit.Failures);
        }

        internal static string RefusalText(ChainedRenderFailurePreprocessor failures)
        {
            if (failures == null || failures.Refusal == EditRefusal.None) return null;
            if (failures.Refusal == EditRefusal.Stale)
                return "Your local model is out of date. Use Reload Latest, then try again.";
            string target = failures.SheetOnly ? "this sheet" : "this text";
            if (failures.Refusal == EditRefusal.Owned)
                return failures.Owner + " is working on " + target + ". Ask them to synchronize and relinquish it. Then use Reload Latest and try again.";
            return "Someone else may be working on " + target + ", or your local model may be out of date. Use Reload Latest, then try again.";
        }

        internal static string SourceRecheckProblem(Exception problem, string sourcePath, string unchanged = "")
        {
            problem = TransactionCommit.Cause(problem);
            if (problem is DocxSourceChangedException) return SourceChanged(sourcePath);
            if (!(problem is IOException) && !(problem is UnauthorizedAccessException)) return null;
            SourceAccessState access = problem is FileNotFoundException || problem is DirectoryNotFoundException
                ? SourceAccessState.Missing : SourceAccessState.Unreadable;
            return SourceProblem(access, false, sourcePath) + unchanged;
        }

        private static string FrameReason(Exception problem)
        {
            FrameProblemException frameProblem = TransactionCommit.Cause(problem) as FrameProblemException;
            return frameProblem == null ? String.Empty : " " + frameProblem.UserSentence;
        }

        internal static string LinkFailureText(string sourcePath, bool rolledBack, Exception problem, out string nextStep)
        {
            string file = Path.GetFileName(sourcePath);
            nextStep = rolledBack
                ? SourceRecheckProblem(problem, sourcePath) ?? RefusalText(problem) ?? TransactionCommit.RevitUndidTheChange + FrameReason(problem)
                : TransactionCommit.CheckTheModelBeforeContinuing;
            return rolledBack ? "The link to \"" + file + "\" was not saved."
                : "Revit didn't confirm whether the link to \"" + file + "\" was saved.";
        }

        internal const string StyleAndTextUnchanged = " The style and the text on the sheet were not changed.";
        internal const string TextUnchanged = " The text on the sheet was not changed.";

        internal static string StyleReadFailure(string file)
        {
            return "Word Importer couldn't read the text style of \"" + file + "\".";
        }

        internal static string StyleFailureText(string sourcePath, bool rolledBack,
            Exception problem, out string nextStep)
        {
            string file = Path.GetFileName(sourcePath);
            nextStep = rolledBack
                ? SourceRecheckProblem(problem, sourcePath, StyleAndTextUnchanged) ?? RefusalText(problem) ?? "Revit undid the change, so the style and the text on the sheet were not changed." + FrameReason(problem)
                : TransactionCommit.CheckTheModelBeforeContinuing;
            return rolledBack ? "The style was not applied to \"" + file + "\"." : "Revit didn't confirm whether the style of \"" + file + "\" was applied.";
        }

        internal static string RebuildFailureText(string sourcePath, bool beforeRender, bool rolledBack,
            Exception problem, out string nextStep)
        {
            string file = Path.GetFileName(sourcePath);
            if (beforeRender)
            {
                FrameProblemException beforeProblem = problem as FrameProblemException;
                nextStep = beforeProblem == null ? "The frames on the sheet can't hold this text. The text on the sheet was not changed." : beforeProblem.UserSentence;
                return "The text of \"" + file + "\" was not rebuilt.";
            }

            string result = rolledBack ? "The text of \"" + file + "\" was not rebuilt." : "Revit didn't confirm whether the text of \"" + file + "\" was rebuilt.";
            nextStep = rolledBack
                ? SourceRecheckProblem(problem, sourcePath, TextUnchanged) ?? RefusalText(problem) ?? "Revit undid the change, so the text on the sheet was not changed. Try again." + FrameReason(problem)
                : TransactionCommit.CheckTheModelBeforeContinuing;
            return result;
        }

        // Windows and Revit localize exception messages; product text is English only (AC-12). Full text stays in evidence and diagnostic files.
        internal static string ExceptionText(Exception exception)
        {
            if (exception == null)
            {
                return String.Empty;
            }
            var commit = exception as TransactionNotCommittedException;
            if (commit != null && commit.Failures != null)
                return commit.Failures.WithDiagnostics(ExceptionText(commit.InnerException));
            string message = exception.Message;
            if (String.IsNullOrEmpty(message))
            {
                string typeName = exception.GetType().Name;
                return IsDisplayable(typeName) ? typeName : typeof(Exception).Name;
            }
            if (IsDisplayable(message))
            {
                return message;
            }
            string exceptionTypeName = exception.GetType().Name;
            if (!IsDisplayable(exceptionTypeName))
            {
                exceptionTypeName = typeof(Exception).Name;
            }
            return exceptionTypeName + ": " + UndisplayableError;
        }

        internal static string ExceptionText(string text)
        {
            if (String.IsNullOrEmpty(text))
            {
                return String.Empty;
            }
            return IsDisplayable(text) ? text : UndisplayableError;
        }

        private static bool IsDisplayable(string text)
        {
            for (int index = 0; index < text.Length; index++)
            {
                char character = text[index];
                if ((character < 0x20 && character != '\r' && character != '\n' && character != '\t') || character > 0x7e)
                {
                    return false;
                }
            }
            return true;
        }

        internal static string ExceptionText(string text, Exception exception)
        {
            var commit = exception as TransactionNotCommittedException;
            if (commit != null && commit.Failures != null)
                return commit.Failures.WithDiagnostics(ExceptionText(text, commit.InnerException));
            if (String.IsNullOrEmpty(text))
            {
                return ExceptionText(exception);
            }
            if (IsDisplayable(text))
            {
                return text;
            }
            return exception == null ? UndisplayableError : ExceptionText(exception);
        }

        internal static string DeleteConfirmationText(int noteCount, int frameCount)
        {
            string notes = noteCount == 0 ? "Word Importer hasn't placed any text for this file." :
                "Word Importer will remove the " + noteCount.ToString(CultureInfo.InvariantCulture) + " text note" + (noteCount == 1 ? String.Empty : "s") + " it placed for this file.";
            string frames = frameCount == 0 ? "It has no frames on the sheet." : frameCount == 1 ?
                "Its frame stays on the sheet and can be used for another Word file." :
                "Its " + frameCount.ToString(CultureInfo.InvariantCulture) + " frames stay on the sheet and can be used for another Word file.";
            return notes + " " + frames;
        }

        internal static string SourceProblem(SourceAccessState access, bool openedButNotReadableWordDocument, string sourcePath)
        {
            string name = Path.GetFileName(sourcePath ?? String.Empty);
            string folder = Path.GetDirectoryName(sourcePath ?? String.Empty) ?? String.Empty;
            if (openedButNotReadableWordDocument)
            {
                return "\"" + name + "\" is not a Word document that Word Importer can read. Open it in Word, save it as .docx, then try again.";
            }

            if (access == SourceAccessState.Missing)
            {
                return "\"" + name + "\" was not found in " + folder + ". Put it back there with the same name, then update again.";
            }

            if (access == SourceAccessState.Changing)
            {
                return "\"" + name + "\" changed while Word Importer was reading it. Wait until Word has finished saving, then try again.";
            }

            if (access == SourceAccessState.Unreadable)
            {
                return "\"" + name + "\" can't be read. Close it in Word if it is open, check that it is a .docx file, then try again.";
            }

            return String.Empty;
        }

        internal static string OrdinaryRefreshFailureReason(LinkRefreshResult result)
        {
            if (result == null)
            {
                return UpdateFailed;
            }
            if (result.SourceParseFailure || result.SourceAccess != SourceAccessState.Available)
            {
                string sourceProblem = SourceProblem(result.SourceAccess, result.SourceParseFailure, result.SourcePath);
                return String.IsNullOrEmpty(sourceProblem) ? UpdateFailed : sourceProblem;
            }
            if (!String.IsNullOrEmpty(result.FrameProblemSentence))
            {
                return result.FrameProblemSentence;
            }
            if (result.Assignment == AssignmentLayoutState.NoFrames)
            {
                return "It has no text frame yet. Use Place Text Frame.";
            }
            return String.Empty;
        }

        internal static string UndoneRefreshReason(LinkRefreshResult result, bool recorded = false)
        {
            if (result == null) return UpdateFailed;
            if (result.SourceAccess == SourceAccessState.Changing) return SourceChanged(result.SourcePath);
            string source = SourceProblem(result.SourceAccess, result.SourceParseFailure, result.SourcePath);
            if (!String.IsNullOrEmpty(source)) return recorded ? source + TextUnchanged : source;
            string refusal = RefusalText(result.Failures);
            if (refusal != null) return refusal;
            if (recorded)
            {
                return "The text could not be drawn, so that part was undone. Try again." +
                    (String.IsNullOrEmpty(result.FrameProblemSentence) ? String.Empty : " " + result.FrameProblemSentence);
            }
            return String.IsNullOrEmpty(result.FrameProblemSentence) ? UpdateFailed : result.FrameProblemSentence;
        }

        internal static string Status(
            SourceAccessState access,
            SourceShaFreshnessState freshness,
            RenderCompatibilityState compatibility,
            AssignmentLayoutState assignment,
            int markedCount)
        {
            RefreshPlanDecision decision = LinkRefreshPlanner.Plan(access, freshness, compatibility, assignment);
            if (access == SourceAccessState.Missing)
            {
                return "Word file not found";
            }

            if (access == SourceAccessState.Changing)
            {
                return "Word file is changing - try again";
            }

            if (access == SourceAccessState.Unreadable)
            {
                return "Word file can't be read";
            }

            if (decision.Action == RefreshPlanAction.Blocked && assignment == AssignmentLayoutState.NoFrames)
            {
                return "No frame yet - place a frame";
            }

            if (decision.Action == RefreshPlanAction.Skip)
            {
                return markedCount > 0 ? OverflowSummary(markedCount) : "Up to date";
            }

            if (decision.Action == RefreshPlanAction.Render && freshness == SourceShaFreshnessState.Changed)
            {
                return "Word file changed - update needed";
            }

            if (decision.Action == RefreshPlanAction.Render && compatibility == RenderCompatibilityState.Unrendered)
            {
                return "Not drawn yet - update needed";
            }

            return "Update needed";
        }

        internal static string OverflowSummary(int count)
        {
            if (count <= 0)
            {
                return String.Empty;
            }

            string countText = count.ToString(CultureInfo.InvariantCulture);
            return countText + (count == 1 ? " paragraph did not fit" : " paragraphs did not fit");
        }

        internal static string OverflowMark(int count)
        {
            string summary = OverflowSummary(count);
            return String.IsNullOrEmpty(summary) ? String.Empty : "TEXT INCOMPLETE - " + summary;
        }

        internal static string Overflow(int paragraphCount)
        {
            string summary = OverflowSummary(paragraphCount);
            return String.IsNullOrEmpty(summary)
                ? String.Empty
                : summary + ". Enlarge the frame or place another frame.";
        }

        internal static string RefreshResult(LinkRefreshResult result)
        {
            if (result == null) { return UpdateFailed; }
            if (result.Action == RefreshPlanAction.Render && result.Succeeded) { return "Updated"; }
            if (result.Action == RefreshPlanAction.Skip && result.Succeeded) { return "No changes"; }
            if (result.OutcomeNotConfirmed)
            {
                return "Not updated - " + TransactionCommit.CheckTheModelBeforeContinuing;
            }
            if (result.RenderWasUndone)
            {
                return "Not updated - " + UndoneRefreshReason(result);
            }
            string failureReason = OrdinaryRefreshFailureReason(result);
            return "Not updated - " + (String.IsNullOrEmpty(failureReason) ? UpdateFailed : failureReason);
        }

        internal static string ContractChangedDetails(LinkRefreshResult result)
        {
            return result != null && result.Action == RefreshPlanAction.Render && result.Succeeded && result.ContractChanged
                ? "Updated because this version of Word Importer draws text differently."
                : String.Empty;
        }

        internal static string PlacedSummary(int placed, int source, int frames)
        {
            return placed.ToString(CultureInfo.InvariantCulture) + " of " +
                source.ToString(CultureInfo.InvariantCulture) + " paragraphs placed in " +
                frames.ToString(CultureInfo.InvariantCulture) + (frames == 1 ? " frame." : " frames.");
        }

        internal static string QuotedFileName(string fileName)
        {
            return "\"" + (fileName ?? String.Empty) + "\"";
        }

        internal static string FileListEntry(string fileName, string sourcePath)
        {
            return (fileName ?? String.Empty) + "  (" + (Path.GetDirectoryName(sourcePath ?? String.Empty) ?? String.Empty) + ")";
        }

        internal static string ManageLinksLastUpdated(string utcValue, DateTime localNow)
        {
            DateTime utc;
            if (String.IsNullOrEmpty(utcValue) || !DateTime.TryParse(utcValue, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out utc))
            {
                return String.Empty;
            }

            DateTime local = utc.ToLocalTime();
            return local.Year == localNow.Year
                ? local.ToString("MM/dd HH:mm", CultureInfo.InvariantCulture)
                : local.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);
        }

        internal static string SheetChoiceEntry(string sheetNumber, string sheetName, int wordFileCount)
        {
            return (sheetNumber ?? String.Empty) + " - " + (sheetName ?? String.Empty) + " (" +
                wordFileCount.ToString(CultureInfo.InvariantCulture) + (wordFileCount == 1 ? " Word file)" : " Word files)");
        }

        internal static string SourceChoiceEntry(string sourcePath, int sheetCount)
        {
            return Path.GetFileName(sourcePath ?? String.Empty) + " (" + (Path.GetDirectoryName(sourcePath ?? String.Empty) ?? String.Empty) + ") - on " +
                sheetCount.ToString(CultureInfo.InvariantCulture) + (sheetCount == 1 ? " sheet" : " sheets");
        }

        internal static string FrameSelectionEntry(string viewName, ManagedFrameAssignmentKind kind, int frameNumber, string sourceFileName)
        {
            if (kind == ManagedFrameAssignmentKind.UnassignedShell)
            {
                return (viewName ?? String.Empty) + "  (empty frame)";
            }
            if (kind == ManagedFrameAssignmentKind.LegacyProbePresent)
            {
                return (viewName ?? String.Empty) + "  (old version 1.0 frame)";
            }
            return (viewName ?? String.Empty) + "  (frame " + frameNumber.ToString(CultureInfo.InvariantCulture) + " of \"" +
                (sourceFileName ?? String.Empty) + "\")";
        }

        internal static string FrameViewName(string sourcePath, ISet<string> existingViewNames, Func<string, bool> isValidName)
        {
            if (existingViewNames == null)
            {
                throw new ArgumentNullException("existingViewNames");
            }
            if (isValidName == null)
            {
                throw new ArgumentNullException("isValidName");
            }

            string namePart = Path.GetFileNameWithoutExtension(sourcePath ?? String.Empty) ?? String.Empty;
            const string invalid = "\\:{}[]|;<>?`~";
            namePart = new String(namePart.Select(character => invalid.IndexOf(character) >= 0 ? '-' : character).ToArray()).Trim();
            if (namePart.Length == 0)
            {
                namePart = "Word Text";
            }
            if (namePart.Length > 60)
            {
                namePart = namePart.Substring(0, 60);
            }

            HashSet<string> names = new HashSet<string>(existingViewNames, StringComparer.OrdinalIgnoreCase);
            for (int index = 1; ; index++)
            {
                string candidate = namePart + " " + index.ToString(CultureInfo.InvariantCulture);
                if (names.Contains(candidate))
                {
                    continue;
                }
                if (isValidName(candidate))
                {
                    return candidate;
                }
                break;
            }

            for (int index = 1; ; index++)
            {
                string candidate = "Word Text " + index.ToString(CultureInfo.InvariantCulture);
                if (!names.Contains(candidate) && isValidName(candidate))
                {
                    return candidate;
                }
            }
        }
    }
}
