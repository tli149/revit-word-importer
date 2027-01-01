using System;
using System.Collections.Generic;
using Autodesk.Revit.UI;
using RevitWordImporter.Core;
using RevitWordImporter.Docx;
using RevitWordImporter.Revit;

namespace RwpB01EvidenceTests
{
    internal static class LinkStateTextTests
    {
        internal const string UndisplayableError = "This error message isn't shown because it contains characters Word Importer doesn't display.";

        internal const string SpecPath = @"C:\Projects\Notes\Spec.docx";
        internal const string Changed = "\"Spec.docx\" changed during the update. The text on the sheet was not changed. Try again.";
        internal const string Missing = "\"Spec.docx\" was not found in C:\\Projects\\Notes. Put it back there with the same name, then update again.";
        internal const string Unreadable = "\"Spec.docx\" can't be read. Close it in Word if it is open, check that it is a .docx file, then try again.";

        internal static void SourceRecheckDialogs()
        {
            AssertRecheck(new DocxSourceChangedException("changed"), Changed, true);
            AssertRecheck(new System.IO.FileNotFoundException(), Missing, false);
            AssertRecheck(new System.IO.DirectoryNotFoundException(), Missing, false);
            AssertRecheck(new UnauthorizedAccessException(), Unreadable, false);
            AssertRecheck(new System.IO.IOException(), Unreadable, false);
            string body;
            string heading = LinkStateText.LinkFailureText(SpecPath, true, new InvalidOperationException(), out body);
            Assert(heading == "The link to \"Spec.docx\" was not saved." && body == TransactionCommit.RevitUndidTheChange,
                "An unrelated exception was reported as a Word failure.");
            LinkStateText.LinkFailureText(SpecPath, true, new UnidentifiedFrameTextException("A-101"), out body);
            Assert(body == TransactionCommit.RevitUndidTheChange + " The frame on sheet A-101 contains text that Word Importer can't identify. " +
                "If you don't need that text, delete it, then try again.", "Link must keep the frame advice.");
        }

        private static void AssertRecheck(Exception fault, string reason, bool changed)
        {
            string body;
            string heading = LinkStateText.LinkFailureText(SpecPath, true, fault, out body);
            Assert(heading == "The link to \"Spec.docx\" was not saved." && body == reason, "Link rollback wording");
            heading = LinkStateText.RebuildFailureText(SpecPath, false, true, fault, out body);
            Assert(heading == "The text of \"Spec.docx\" was not rebuilt." &&
                body == reason + (changed ? "" : " The text on the sheet was not changed."), "Rebuild rollback wording");
            heading = LinkStateText.StyleFailureText(SpecPath, true, fault, out body);
            Assert(heading == "The style was not applied to \"Spec.docx\"." &&
                body == reason + (changed ? "" : " The style and the text on the sheet were not changed."), "Style rollback wording");

            heading = LinkStateText.LinkFailureText(SpecPath, false, fault, out body);
            Assert(heading == "Revit didn't confirm whether the link to \"Spec.docx\" was saved." &&
                body == TransactionCommit.CheckTheModelBeforeContinuing, "Unconfirmed link wording");
            heading = LinkStateText.RebuildFailureText(SpecPath, false, false, fault, out body);
            Assert(heading == "Revit didn't confirm whether the text of \"Spec.docx\" was rebuilt." &&
                body == TransactionCommit.CheckTheModelBeforeContinuing, "Unconfirmed rebuild wording");
            heading = LinkStateText.StyleFailureText(SpecPath, false, fault, out body);
            Assert(heading == "Revit didn't confirm whether the style of \"Spec.docx\" was applied." &&
                body == TransactionCommit.CheckTheModelBeforeContinuing, "Unconfirmed style wording");
        }

        internal static void StatusUsesPlannerPrecedence()
        {
            AssertStatus("Word file not found", SourceAccessState.Missing, SourceShaFreshnessState.Changed,
                RenderCompatibilityState.Unrendered, AssignmentLayoutState.NoFrames);
            AssertStatus("Word file is changing - try again", SourceAccessState.Changing, SourceShaFreshnessState.Changed,
                RenderCompatibilityState.Compatible, AssignmentLayoutState.Current);
            AssertStatus("Word file can't be read", SourceAccessState.Unreadable, SourceShaFreshnessState.Unchanged,
                RenderCompatibilityState.Compatible, AssignmentLayoutState.Current);
            AssertStatus("No frame yet - place a frame", SourceAccessState.Available, SourceShaFreshnessState.Changed,
                RenderCompatibilityState.Unrendered, AssignmentLayoutState.NoFrames);
            AssertStatus("Up to date", SourceAccessState.Available, SourceShaFreshnessState.Unchanged,
                RenderCompatibilityState.Compatible, AssignmentLayoutState.Current);
            AssertStatus("Word file changed - update needed", SourceAccessState.Available, SourceShaFreshnessState.Changed,
                RenderCompatibilityState.Compatible, AssignmentLayoutState.Current);
            AssertStatus("Not drawn yet - update needed", SourceAccessState.Available, SourceShaFreshnessState.NotBaselined,
                RenderCompatibilityState.Unrendered, AssignmentLayoutState.Current);
            AssertStatus("Update needed", SourceAccessState.Available, SourceShaFreshnessState.NotBaselined,
                RenderCompatibilityState.ContractChanged, AssignmentLayoutState.Current);
            AssertStatus("Update needed", SourceAccessState.Available, SourceShaFreshnessState.NotBaselined,
                RenderCompatibilityState.UnknownMigration, AssignmentLayoutState.Current);
            AssertStatus("Update needed", SourceAccessState.Available, SourceShaFreshnessState.NotBaselined,
                RenderCompatibilityState.Compatible, AssignmentLayoutState.LayoutChanged);
            AssertStatus("Update needed", SourceAccessState.Available, SourceShaFreshnessState.NotBaselined,
                RenderCompatibilityState.Compatible, AssignmentLayoutState.NotBaselined);
        }

        internal static void SourceProblemsUseTypedStates()
        {
            const string path = @"C:\Projects\Notes\Spec.docx";
            Assert(LinkStateText.SourceProblem(SourceAccessState.Missing, false, path) ==
                @"""Spec.docx"" was not found in C:\Projects\Notes. Put it back there with the same name, then update again.", "Missing source text differs.");
            Assert(LinkStateText.SourceProblem(SourceAccessState.Changing, false, path) ==
                "\"Spec.docx\" changed while Word Importer was reading it. Wait until Word has finished saving, then try again.", "Changing source text differs.");
            Assert(LinkStateText.SourceProblem(SourceAccessState.Unreadable, false, path) ==
                "\"Spec.docx\" can't be read. Close it in Word if it is open, check that it is a .docx file, then try again.", "Unreadable source text differs.");
            Assert(LinkStateText.SourceProblem(SourceAccessState.Available, true, path) ==
                "\"Spec.docx\" is not a Word document that Word Importer can read. Open it in Word, save it as .docx, then try again.", "Parse failure text differs.");
        }

        internal static void ExceptionTextIsEnglishOnly()
        {
            Assert(LinkStateText.ExceptionText("ASCII message.") == "ASCII message.", "ASCII text was not preserved.");
            Assert(LinkStateText.ExceptionText("Line one.\r\nLine two.\tEnd.") == "Line one.\r\nLine two.\tEnd.", "Allowed line controls were not preserved.");
            Assert(LinkStateText.ExceptionText("bad\u007fvalue") == UndisplayableError, "DEL did not use the display fallback.");
            Assert(LinkStateText.ExceptionText("bad\u0000value") == UndisplayableError, "NUL did not use the display fallback.");
            string localized = new String(new[] { (char)0x65e5, (char)0x672c, (char)0x8a9e });
            string localizedPath = @"C:\records\" + localized + ".docx";
            string pathText = "Could not read " + localizedPath + ".";
            string viewText = "The view " + localized + " could not be opened.";
            Assert(LinkStateText.ExceptionText(pathText) == UndisplayableError, "An English sentence containing a non-ASCII path was not replaced.");
            Assert(LinkStateText.ExceptionText(viewText) == UndisplayableError, "An English sentence containing a non-ASCII view name was not replaced.");
            Assert(LinkStateText.ExceptionText((string)null) == String.Empty, "Null text was not empty.");
            Assert(LinkStateText.ExceptionText(String.Empty) == String.Empty, "Empty text was not empty.");
            Assert(LinkStateText.ExceptionText("   ") == "   ", "Whitespace-only text was changed.");
            Assert(LinkStateText.ExceptionText((Exception)null) == String.Empty, "Null exception was not empty.");
            Assert(LinkStateText.ExceptionText(new InvalidOperationException(String.Empty)) == "InvalidOperationException", "An empty message did not use the type name.");
            Assert(LinkStateText.ExceptionText(new InvalidOperationException("ASCII message.\nNext line.")) == "ASCII message.\nNext line.", "ASCII exception text was not preserved.");
            Assert(LinkStateText.ExceptionText(new InvalidOperationException(pathText)) == "InvalidOperationException: " + UndisplayableError, "Undisplayable exception text did not include the type and fallback.");
            Assert(LinkStateText.ExceptionText("Kept sentence.", new InvalidOperationException(pathText)) == "Kept sentence.", "Displayable combined text did not take precedence.");
            Assert(LinkStateText.ExceptionText(pathText, new InvalidOperationException("Exception text.")) == "Exception text.", "Undisplayable combined text did not fall back to a displayable exception.");
            Assert(LinkStateText.ExceptionText(pathText, new InvalidOperationException(pathText)) == "InvalidOperationException: " + UndisplayableError, "Two undisplayable combined values did not use one type and fallback.");
            Assert(LinkStateText.ExceptionText((string)null, new InvalidOperationException("Exception text.")) == "Exception text.", "Null combined text did not use the exception.");
            Assert(LinkStateText.ExceptionText("Kept sentence.", (Exception)null) == "Kept sentence.", "Null combined exception did not preserve displayable text.");
            Assert(LinkStateText.ExceptionText(String.Empty, (Exception)null) == String.Empty, "Two null combined values were not empty.");
            Assert(LinkStateText.ExceptionText(pathText, (Exception)null) == UndisplayableError, "Undisplayable text without an exception did not use the fallback.");
            Assert(LinkStateText.ExceptionText("Kept sentence.", new InvalidOperationException(localized)) == "Kept sentence.", "ASCII combined text was not preserved.");
        }

        internal static void ArtifactErrorUsesDisplayFallback()
        {
            string localized = new String(new[] { (char)0x65e5, (char)0x672c, (char)0x8a9e });
            string path = @"C:\records\" + localized + ".txt";
            ArtifactWriteResult failed = new ArtifactWriteResult(false, path, localized);
            Assert(failed.UserDetails == "Intended path: " + path + Environment.NewLine + UndisplayableError,
                "Artifact details did not preserve the intended path and replace the error.");
            ArtifactWriteResult withoutPath = new ArtifactWriteResult(false, String.Empty, localized);
            Assert(withoutPath.UserDetails == UndisplayableError,
                "Artifact details without a path did not contain only the fallback.");
            ArtifactWriteResult written = new ArtifactWriteResult(true, path, localized);
            Assert(written.UserDetails == String.Empty, "Written artifact details were not empty.");
        }

        internal static void DeleteConfirmationUsesCounts()
        {
            Assert(LinkStateText.DeleteConfirmationText(0, 0) == "Word Importer hasn't placed any text for this file. It has no frames on the sheet.", "Empty delete counts differ.");
            Assert(LinkStateText.DeleteConfirmationText(1, 1) == "Word Importer will remove the 1 text note it placed for this file. Its frame stays on the sheet and can be used for another Word file.", "Singular delete counts differ.");
            Assert(LinkStateText.DeleteConfirmationText(28, 2) == "Word Importer will remove the 28 text notes it placed for this file. Its 2 frames stay on the sheet and can be used for another Word file.", "Plural delete counts differ.");
        }

        internal static void OverflowAndPlacementTextUseCounts()
        {
            Assert(LinkStateText.OverflowSummary(0) == String.Empty, "Zero overflow summary should be empty.");
            Assert(LinkStateText.OverflowSummary(1) == "1 paragraph did not fit", "One overflow summary differs.");
            Assert(LinkStateText.OverflowSummary(3) == "3 paragraphs did not fit", "Multiple overflow summary differs.");
            Assert(LinkStateText.OverflowMark(0) == String.Empty, "Zero overflow mark should be empty.");
            Assert(LinkStateText.OverflowMark(1) == "TEXT INCOMPLETE - 1 paragraph did not fit", "One overflow mark differs.");
            Assert(LinkStateText.OverflowMark(3) == "TEXT INCOMPLETE - 3 paragraphs did not fit", "Multiple overflow mark differs.");
            Assert(LinkStateText.Overflow(0) == String.Empty, "Zero overflow should be empty.");
            Assert(LinkStateText.Overflow(1) == "1 paragraph did not fit. Enlarge the frame or place another frame.", "One overflow paragraph differs.");
            Assert(LinkStateText.Overflow(3) == "3 paragraphs did not fit. Enlarge the frame or place another frame.", "Multiple overflow paragraphs differ.");
            Assert(LinkStateText.PlacedSummary(7, 9, 1) == "7 of 9 paragraphs placed in 1 frame.", "Singular frame summary differs.");
            Assert(LinkStateText.PlacedSummary(7, 9, 2) == "7 of 9 paragraphs placed in 2 frames.", "Plural frame summary differs.");

            IList<DocxParagraphNode> paragraphs = new List<DocxParagraphNode>
            {
                Paragraph(2, String.Empty, "First"),
                Paragraph(5, " \t", "  "),
                Paragraph(9, String.Empty, "\r\n"),
                Paragraph(12, String.Empty, "Second"),
                Paragraph(18, String.Empty, " ")
            };
            ParagraphPlacementCounts counts = ParagraphPlacementCounts.Count(paragraphs, 1);
            AssertParagraphCounts(counts, 2, 1, 1, 12);
            Assert(LinkStateText.PlacedSummary(counts.PlacedParagraphCount, counts.SourceParagraphCount, 1) ==
                "1 of 2 paragraphs placed in 1 frame.", "Counted placement summary differs.");

            counts = ParagraphPlacementCounts.Count(paragraphs, 3);
            AssertParagraphCounts(counts, 2, 1, 1, 12);
            counts = ParagraphPlacementCounts.Count(paragraphs, 4);
            AssertParagraphCounts(counts, 2, 2, 0, -1);

            counts = ParagraphPlacementCounts.Count(new List<DocxParagraphNode>(), 0);
            AssertParagraphCounts(counts, 0, 0, 0, -1);
            counts = ParagraphPlacementCounts.Count(new List<DocxParagraphNode>
            {
                Paragraph(31, " ", "\t"),
                Paragraph(44, String.Empty, "\r\n")
            }, 2);
            AssertParagraphCounts(counts, 0, 0, 0, -1);

            counts = ParagraphPlacementCounts.Count(new List<DocxParagraphNode>
            {
                Paragraph(41, "7.", "  ")
            }, 0);
            AssertParagraphCounts(counts, 1, 0, 1, 41);

            bool rejected = false;
            try
            {
                ParagraphPlacementCounts.Count(paragraphs, -1);
            }
            catch (ArgumentOutOfRangeException)
            {
                rejected = true;
            }
            Assert(rejected, "A negative accepted paragraph prefix should be rejected.");

            rejected = false;
            try
            {
                ParagraphPlacementCounts.Count(paragraphs, paragraphs.Count + 1);
            }
            catch (ArgumentOutOfRangeException)
            {
                rejected = true;
            }
            Assert(rejected, "An accepted paragraph prefix past the list should be rejected.");

            bool nullRejected = false;
            try
            {
                ParagraphPlacementCounts.Count(null, 0);
            }
            catch (ArgumentNullException)
            {
                nullRejected = true;
            }
            Assert(nullRejected, "A null paragraph list should be rejected.");
        }

        private static DocxParagraphNode Paragraph(int sourceIndex, string displayLabel, string plainText)
        {
            return new DocxParagraphNode
            {
                SourceIndex = sourceIndex,
                DisplayLabel = displayLabel,
                PlainText = plainText
            };
        }

        private static void AssertParagraphCounts(
            ParagraphPlacementCounts counts,
            int source,
            int placed,
            int overflow,
            int firstOverflowIndex)
        {
            Assert(counts.SourceParagraphCount == source &&
                counts.PlacedParagraphCount == placed &&
                counts.OverflowParagraphCount == overflow &&
                counts.FirstOverflowParagraphIndex == firstOverflowIndex,
                "Paragraph placement count values differ.");
        }

        internal static void StyleFrameFailureWording()
        {
            FrameProblemException problem = new FrameTooSmallException("style diagnostic");
            string nextStep;
            string heading = LinkStateText.StyleFailureText("Spec.docx", true, problem, out nextStep);
            Assert(heading == "The style was not applied to \"Spec.docx\"." &&
                nextStep == "Revit undid the change, so the style and the text on the sheet were not changed. " + FrameTooSmallException.ExpectedTooSmall,
                "Confirmed style rollback frame wording differs.");

            heading = LinkStateText.StyleFailureText("Spec.docx", true, null, out nextStep);
            Assert(heading == "The style was not applied to \"Spec.docx\"." &&
                nextStep == "Revit undid the change, so the style and the text on the sheet were not changed.",
                "Confirmed style rollback without a frame problem differs.");

            heading = LinkStateText.StyleFailureText("Spec.docx", false, problem, out nextStep);
            Assert(heading == "Revit didn't confirm whether the style of \"Spec.docx\" was applied." &&
                nextStep == TransactionCommit.CheckTheModelBeforeContinuing && !nextStep.Contains(FrameTooSmallException.ExpectedTooSmall),
                "Unconfirmed style outcome offered frame advice.");

            heading = LinkStateText.StyleFailureText("Spec.docx", false, null, out nextStep);
            Assert(heading == "Revit didn't confirm whether the style of \"Spec.docx\" was applied." &&
                nextStep == TransactionCommit.CheckTheModelBeforeContinuing,
                "Unconfirmed style outcome without a frame problem differs.");
        }

        internal static void RebuildFrameFailureWording()
        {
            FrameProblemException problem = new FrameTooSmallException("rebuild diagnostic");
            string nextStep;
            string heading = LinkStateText.RebuildFailureText("Spec.docx", true, false, problem, out nextStep);
            Assert(heading == "The text of \"Spec.docx\" was not rebuilt." &&
                nextStep == FrameTooSmallException.ExpectedTooSmall,
                "Rebuild pre-check frame wording differs.");

            heading = LinkStateText.RebuildFailureText("Spec.docx", true, false, null, out nextStep);
            Assert(heading == "The text of \"Spec.docx\" was not rebuilt." &&
                nextStep == "The frames on the sheet can't hold this text. The text on the sheet was not changed.",
                "Rebuild pre-check without a frame problem differs.");

            heading = LinkStateText.RebuildFailureText("Spec.docx", false, true, problem, out nextStep);
            Assert(heading == "The text of \"Spec.docx\" was not rebuilt." &&
                nextStep == "Revit undid the change, so the text on the sheet was not changed. Try again. " + FrameTooSmallException.ExpectedTooSmall,
                "Confirmed rebuild rollback frame wording differs.");

            heading = LinkStateText.RebuildFailureText("Spec.docx", false, true, null, out nextStep);
            Assert(heading == "The text of \"Spec.docx\" was not rebuilt." &&
                nextStep == "Revit undid the change, so the text on the sheet was not changed. Try again.",
                "Confirmed rebuild rollback without a frame problem differs.");

            heading = LinkStateText.RebuildFailureText("Spec.docx", false, false, problem, out nextStep);
            Assert(heading == "Revit didn't confirm whether the text of \"Spec.docx\" was rebuilt." &&
                nextStep == TransactionCommit.CheckTheModelBeforeContinuing && !nextStep.Contains(FrameTooSmallException.ExpectedTooSmall),
                "Unconfirmed rebuild outcome offered frame advice.");

            heading = LinkStateText.RebuildFailureText("Spec.docx", false, false, null, out nextStep);
            Assert(heading == "Revit didn't confirm whether the text of \"Spec.docx\" was rebuilt." &&
                nextStep == TransactionCommit.CheckTheModelBeforeContinuing,
                "Unconfirmed rebuild outcome without a frame problem differs.");
        }

        internal static void FrameIdentityAndAdvice()
        {
            long frameId = 4294967297L;
            string viewName = "Notes 2";
            FrameShapeUnreadableException problem = new FrameShapeUnreadableException(frameId, viewName);
            string expectedUserSentence = String.Format(System.Globalization.CultureInfo.InvariantCulture,
                FrameShapeUnreadableException.UserFormatTemplate, frameId, viewName);
            string expectedDiagnostic = String.Format(System.Globalization.CultureInfo.InvariantCulture,
                FrameShapeUnreadableException.DiagnosticFormatTemplate, frameId, viewName);
            Assert(problem.FrameElementId == frameId && problem.DraftingViewName == viewName,
                "Frame identity snapshot differs.");
            Assert(problem.Message == expectedDiagnostic && problem.UserSentence == expectedUserSentence,
                "Frame diagnostic and user sentence are not kept separate.");
            string japaneseViewName = "注記 2";
            problem = new FrameShapeUnreadableException(frameId, japaneseViewName);
            string japaneseUserSentence = String.Format(System.Globalization.CultureInfo.InvariantCulture,
                FrameShapeUnreadableException.UserFormatTemplate, frameId, japaneseViewName);
            string japaneseDiagnostic = String.Format(System.Globalization.CultureInfo.InvariantCulture,
                FrameShapeUnreadableException.DiagnosticFormatTemplate, frameId, japaneseViewName);
            Assert(problem.DraftingViewName == japaneseViewName && problem.UserSentence == japaneseUserSentence &&
                problem.Message == japaneseDiagnostic,
                "Japanese drafting view did not preserve the complete T1' user sentence and diagnostic.");

            string nextStep;
            LinkStateText.StyleFailureText("Spec.docx", true, problem, out nextStep);
            Assert(nextStep.EndsWith(" " + problem.UserSentence, StringComparison.Ordinal),
                "Confirmed style rollback omitted T1'.");
            LinkStateText.StyleFailureText("Spec.docx", false, problem, out nextStep);
            Assert(nextStep == TransactionCommit.CheckTheModelBeforeContinuing && !nextStep.Contains(problem.UserSentence),
                "Unconfirmed style outcome offered frame advice.");

            LinkStateText.RebuildFailureText("Spec.docx", true, false, problem, out nextStep);
            Assert(nextStep == problem.UserSentence, "Pre-render rebuild failure omitted T1'.");
            LinkStateText.RebuildFailureText("Spec.docx", false, true, problem, out nextStep);
            Assert(nextStep.EndsWith(" " + problem.UserSentence, StringComparison.Ordinal),
                "Confirmed rebuild rollback omitted T1'.");
            LinkStateText.RebuildFailureText("Spec.docx", false, false, problem, out nextStep);
            Assert(nextStep == TransactionCommit.CheckTheModelBeforeContinuing && !nextStep.Contains(problem.UserSentence),
                "Unconfirmed rebuild outcome offered frame advice.");
        }

        internal static void FileDisplayUsesApprovedForms()
        {
            Assert(LinkStateText.QuotedFileName("Spec.docx") == "\"Spec.docx\"", "Quoted file name differs.");
            Assert(LinkStateText.FileListEntry("Spec.docx", @"C:\Projects\Notes\Spec.docx") ==
                @"Spec.docx  (C:\Projects\Notes)", "File list entry differs.");
        }

        internal static void ManageLinksDisplayUsesApprovedFormats()
        {
            DateTime local = new DateTime(DateTime.Now.Year, 6, 7, 14, 5, 0, DateTimeKind.Local);
            string thisYearUtc = local.ToUniversalTime().ToString("o", System.Globalization.CultureInfo.InvariantCulture);
            Assert(LinkStateText.ManageLinksLastUpdated(thisYearUtc, local) == "06/07 14:05", "This-year render time differs.");
            DateTime priorLocal = new DateTime(DateTime.Now.Year - 1, 6, 7, 14, 5, 0, DateTimeKind.Local);
            Assert(LinkStateText.ManageLinksLastUpdated(priorLocal.ToUniversalTime().ToString("o", System.Globalization.CultureInfo.InvariantCulture), local) ==
                priorLocal.ToString("yyyy/MM/dd", System.Globalization.CultureInfo.InvariantCulture), "Prior-year render date differs.");
            Assert(LinkStateText.ManageLinksLastUpdated(String.Empty, local) == String.Empty, "Missing render time should be empty.");
            Assert(LinkStateText.SheetChoiceEntry("A101", "Floor Plan", 1) == "A101 - Floor Plan (1 Word file)", "Singular sheet selector differs.");
            Assert(LinkStateText.SheetChoiceEntry("A101", "Floor Plan", 2) == "A101 - Floor Plan (2 Word files)", "Plural sheet selector differs.");
            Assert(LinkStateText.SourceChoiceEntry(@"C:\Projects\Notes\Spec.docx", 1) == @"Spec.docx (C:\Projects\Notes) - on 1 sheet", "Singular file selector differs.");
            Assert(LinkStateText.SourceChoiceEntry(@"C:\Projects\Notes\Spec.docx", 2) == @"Spec.docx (C:\Projects\Notes) - on 2 sheets", "Plural file selector differs.");
            Assert(LinkStateText.FrameSelectionEntry("Frame View", ManagedFrameAssignmentKind.UnassignedShell, 1, String.Empty) == "Frame View  (empty frame)", "Empty frame choice differs.");
            Assert(LinkStateText.FrameSelectionEntry("Frame View", ManagedFrameAssignmentKind.Assigned, 2, "Spec.docx") == "Frame View  (frame 2 of \"Spec.docx\")", "Assigned frame choice differs.");
            Assert(LinkStateText.FrameSelectionEntry("Frame View", ManagedFrameAssignmentKind.LegacyProbePresent, 1, String.Empty) == "Frame View  (old version 1.0 frame)", "Old frame choice differs.");
        }

        internal static void FrameViewNamesFollowProjectRules()
        {
            Assert(LinkStateText.FrameViewName(@"C:\Notes\name{all}[x];y`t~u.docx", new HashSet<string>(), AlwaysValid) ==
                "name-all--x--y-t-u 1", "Forbidden view-name characters were not replaced.");
            Assert(LinkStateText.FrameViewName(String.Empty, new HashSet<string>(), AlwaysValid) == "Word Text 1", "Empty view name did not use its fallback part.");
            Assert(LinkStateText.FrameViewName("   .docx", new HashSet<string>(), AlwaysValid) == "Word Text 1", "Whitespace view name did not use its fallback part.");
            string longName = new String('A', 61);
            Assert(LinkStateText.FrameViewName(longName + ".docx", new HashSet<string>(), AlwaysValid) == new String('A', 60) + " 1",
                "Long view name part was not cut at 60 characters.");

            HashSet<string> caseCollision = new HashSet<string>(StringComparer.Ordinal);
            caseCollision.Add("sPeC 1");
            Assert(LinkStateText.FrameViewName("Spec.docx", caseCollision, AlwaysValid) == "Spec 2",
                "View-name collision comparison was not case-insensitive.");

            Assert(LinkStateText.FrameViewName("Other.docx", new HashSet<string>(), IsWordTextName) == "Word Text 1",
                "Invalid proposed name did not fall back to Word Text.");
        }

        private static bool AlwaysValid(string value)
        {
            return true;
        }

        private static bool IsWordTextName(string value)
        {
            return value.StartsWith("Word Text ", StringComparison.Ordinal);
        }

        internal static void ProductDialogOverloadSeparatesContent()
        {
            TaskDialog.ResetShowCountForTests();
            ProductDialog.Show("Title", "Result.", "Next step.", "Details.");
            Assert(TaskDialog.LastMainInstructionForTests == "Result.", "Result was not assigned to MainInstruction.");
            Assert(TaskDialog.LastMainContentForTests == "Next step.", "Next step was not assigned to MainContent.");
            Assert(TaskDialog.LastExpandedContentForTests == "Details.", "Details were not assigned to ExpandedContent.");
            ProductDialog.Show("Title", "Result.", String.Empty, String.Empty);
            Assert(TaskDialog.LastMainContentForTests == String.Empty, "Empty next step was not kept empty.");
            Assert(TaskDialog.LastExpandedContentForTests == String.Empty, "Empty details were not kept empty.");
        }

        internal static void ArtifactWriteUserTextTracksWriteOutcome()
        {
            ArtifactWriteResult written = new ArtifactWriteResult(true, @"C:\record.txt", String.Empty);
            Assert(written.AfterCommitUserSentence == String.Empty && written.UserSentence == String.Empty && written.UserDetails == String.Empty,
                "Written artifacts should have no user warning text.");
            ArtifactWriteResult failed = new ArtifactWriteResult(false, @"C:\record.txt", "Access denied.");
            Assert(failed.AfterCommitUserSentence == "The change was saved, but Word Importer couldn't write its record file.", "After-commit text differs.");
            Assert(failed.UserSentence == "Word Importer couldn't write its record file.", "Short artifact warning differs.");
            Assert(failed.UserDetails.Contains(@"C:\record.txt") && failed.UserDetails.Contains("Access denied."), "Artifact details omit path or error.");
        }

        private static void AssertStatus(
            string expected,
            SourceAccessState access,
            SourceShaFreshnessState freshness,
            RenderCompatibilityState compatibility,
            AssignmentLayoutState assignment)
        {
            RefreshPlanDecision decision = LinkRefreshPlanner.Plan(access, freshness, compatibility, assignment);
            string positiveExpected = decision.Action == RefreshPlanAction.Skip
                ? "3 paragraphs did not fit"
                : expected;
            Assert(LinkStateText.Status(access, freshness, compatibility, assignment, 0) == expected,
                "Status with no overflow did not match planner state: " + expected);
            Assert(LinkStateText.Status(access, freshness, compatibility, assignment, 3) == positiveExpected,
                "Status with overflow did not match planner state: " + positiveExpected);
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }
    }
}
