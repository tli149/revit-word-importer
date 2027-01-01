using System;
using System.Linq;
using Editing = Autodesk.Revit.DB.BuiltInFailures.EditingFailures;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using RevitWordImporter.Revit;

namespace RwpB01EvidenceTests
{
    internal static class ChainedRenderFailurePreprocessorTests
    {
        internal static void TestPlaceDeletesWarning()
        {
            AssertPreprocessor(true, new FailureSeverity[] { FailureSeverity.Warning },
                FailureProcessingResult.Continue, 1, "Warning for Place.");
        }

        internal static void TestTextStyleKeepsWarning()
        {
            AssertPreprocessor(false, new FailureSeverity[] { FailureSeverity.Warning },
                FailureProcessingResult.Continue, 0, null);
        }

        internal static void TestPlaceRollsBackForError()
        {
            AssertPreprocessor(true, new FailureSeverity[] { FailureSeverity.Warning, FailureSeverity.Error },
                FailureProcessingResult.ProceedWithRollBack, 1, "Warning for Place.");
        }

        internal static void TestTextStyleRollsBackForError()
        {
            AssertPreprocessor(false, new FailureSeverity[] { FailureSeverity.Warning, FailureSeverity.Error },
                FailureProcessingResult.ProceedWithRollBack, 0, null);
        }

        internal static void TestPlaceDefersDocumentCorruption()
        {
            AssertPreprocessor(true, new FailureSeverity[] { FailureSeverity.Warning, FailureSeverity.DocumentCorruption },
                FailureProcessingResult.Continue, 1, "Warning for Place.");
        }

        internal static void TestTextStyleDefersDocumentCorruption()
        {
            AssertPreprocessor(false, new FailureSeverity[] { FailureSeverity.Warning, FailureSeverity.DocumentCorruption },
                FailureProcessingResult.Continue, 0, null);
        }

        internal const string Named = "tianhui is working on this text. Ask them to synchronize and relinquish it. Then use Reload Latest and try again.";
        internal const string Stale = "Your local model is out of date. Use Reload Latest, then try again.";
        internal const string Unknown = "Someone else may be working on this text, or your local model may be out of date. Use Reload Latest, then try again.";

        internal static FailureMessageAccessor Error(FailureDefinitionId id, params int[] targets)
        {
            return new FailureMessageAccessor(FailureSeverity.Error, id, targets);
        }

        private static void Verify(string expected, int reads, string first, string second, params FailureMessageAccessor[] messages)
        {
            Transaction.ResetForTests();
            Document document = new Document("self", "test") { SharedForTests = true };
            document.AddElementForTests(new ViewSheet(document, 11, "S"));
            document.AddElementForTests(new ViewSheet(document, 12, "B"));
            if (first != null) WorksharingUtils.Owners.Add(11, first);
            if (second != null) WorksharingUtils.Owners.Add(12, second);
            var failures = new ChainedRenderFailurePreprocessor(false);
            var accessor = new FailuresAccessor(messages);
            failures.PreprocessFailures(accessor);
            failures.PreprocessFailures(accessor);
            failures.AfterRollback(document, new ElementId(11));
            Program.Assert(LinkStateText.RefusalText(failures) == expected,
                "Wrong refusal: " + LinkStateText.RefusalText(failures) + " (" + failures.WithDiagnostics("") + ")");
            Program.Assert(WorksharingUtils.Events.Count == reads, "Unexpected checkout count.");
        }

        internal static void TestKnownRefusals()
        {
            foreach (var kind in new[] { Editing.OwnedByOther, Editing.CannotEditElements,
                Editing.ElementNotEditable, Editing.HaveNoPermissionToEdit, Editing.CannotCheckoutWorksets })
            {
                Verify(Named, 1, null, "tianhui", Error(kind, 12));
                Verify(Unknown, 1, null, null, Error(kind, 12));
                Verify(Unknown, 0, null, null, Error(kind));
            }
            foreach (var kind in new[] { Editing.OwnElementsOutOfDate, Editing.OutOfDateElements,
                Editing.ReloadBeforeMakeEditable, Editing.CannotEditDeletedElements })
                Verify(Stale, 0, "tianhui", null, Error(kind, 11));
            Verify(Stale, 0, null, null, Error(Editing.OutOfDateElements), Error(Editing.ReloadBeforeMakeEditable));
            Verify(Unknown, 0, "tianhui", "tianhui", Error(Editing.OwnedByOther, 11), Error(Editing.OutOfDateElements, 12));
            Verify(Named, 2, "tianhui", "tianhui", Error(Editing.CannotEditElements, 11), Error(Editing.OwnedByOther, 12));
        }

        internal static void TestAdvisory()
        {
            var unlisted = new FailureDefinitionId(Guid.NewGuid());
            foreach (var kind in new[] { Editing.OwnedByOther, unlisted, Editing.CannotMoveElement })
            {
                Verify(Named.Replace("this text", "this sheet"), 1, "tianhui", null, Error(kind, 11));
                Verify(Unknown.Replace("this text", "this sheet"), 1, "", null, Error(kind, 11));
                Verify(Unknown, 1, null, " SELF ", Error(kind, 12));
                Verify(Unknown, 2, "tianhui", "other", Error(kind, 11, 12));
                Verify(Named, 2, "tianhui", "tianhui", Error(kind, 11, 12));
            }
            Verify(null, 0, "tianhui", null, Error(unlisted));
            Verify(null, 0, null, null, Error(unlisted, 13));
            Verify(null, 1, null, null, Error(unlisted, 12));
            Verify(null, 2, "tianhui", null, Error(unlisted, 11, 12));
            Verify(null, 2, "tianhui", null, Error(Editing.OwnedByOther, 11), Error(Editing.CannotMoveElement, 12));
            Verify(Unknown, 0, null, null, Error(Editing.CannotEditElements, 13));
        }

        internal static void TestVeto()
        {
            foreach (var kind in new[] { Editing.ReloadNoGood, Editing.CannotBorrowBusyContention,
                Editing.CannotEditEditingElements, Editing.BorrowElementsAtRisk })
            {
                Verify(null, 0, null, "tianhui", Error(kind, 12));
                Verify(null, 0, null, "tianhui", Error(Editing.OwnedByOther, 12), Error(kind, 12));
            }
            Verify(null, 0, null, "tianhui", Error(Editing.OwnedByOther, 12),
                new FailureMessageAccessor(FailureSeverity.DocumentCorruption, Editing.OwnedByOther, 12));
        }

        internal static void TestRepeatedFailures()
        {
            var failures = new ChainedRenderFailurePreprocessor(false);
            var messages = new FailuresAccessor(new[] {
                new FailureMessageAccessor(FailureSeverity.Warning, Editing.ReloadNoGood, 11),
                Error(Editing.OwnedByOther, 12, 12), Error(Editing.OwnedByOther, 12) });
            for (int pass = 0; pass < 2; pass++)
                Program.Assert(failures.PreprocessFailures(messages) == FailureProcessingResult.ProceedWithRollBack,
                    "Mixed failures did not request rollback.");
            Program.Assert(failures.WithDiagnostics("") == Environment.NewLine + Editing.OwnedByOther.Guid + " [12]",
                "Repeated failing pair or warning leaked into the error list.");
            Verify(Named, 1, null, "tianhui", messages.GetFailureMessages().ToArray());
            var critical = new FailuresAccessor(new[] { Error(Editing.OwnedByOther, 12),
                new FailureMessageAccessor(FailureSeverity.DocumentCorruption, "critical") });
            Program.Assert(failures.PreprocessFailures(critical) == FailureProcessingResult.Continue,
                "Corruption must take precedence over ordinary errors.");
        }

        private static void AssertPreprocessor(
            bool deleteWarnings,
            IEnumerable<FailureSeverity> severities,
            FailureProcessingResult expectedResult,
            int expectedDeleteCount,
            string expectedDeletedWarning)
        {
            IList<FailureMessageAccessor> messages = new List<FailureMessageAccessor>();
            foreach (FailureSeverity severity in severities)
            {
                messages.Add(new FailureMessageAccessor(severity,
                    severity == FailureSeverity.Warning ? expectedDeletedWarning ?? "Warning for Text Style." : "Error message."));
            }

            FailuresAccessor accessor = new FailuresAccessor(messages);
            ChainedRenderFailurePreprocessor preprocessor = new ChainedRenderFailurePreprocessor(deleteWarnings);
            FailureProcessingResult result = preprocessor.PreprocessFailures(accessor);
            Program.Assert(result == expectedResult,
                "Unexpected failure processing result for deleteWarnings=" + deleteWarnings + ".");
            Program.Assert(accessor.DeleteWarningCallCountForTests == expectedDeleteCount,
                "Unexpected DeleteWarning call count.");
            Program.Assert(preprocessor.DeletedWarnings.Count == expectedDeleteCount,
                "Unexpected deleted warning record count.");
            Program.Assert(accessor.DeletedWarningsForTests.Count == expectedDeleteCount,
                "The accessor did not record the expected deleted warnings.");
            if (expectedDeleteCount > 0)
            {
                Program.Assert(preprocessor.DeletedWarnings[0] == expectedDeletedWarning,
                    "Deleted warning description was not recorded.");
            }
            Program.Assert(accessor.GetFailureMessagesCallCountForTests == 1,
                "Failure messages must be enumerated once per preprocessor call.");
        }
    }
}
