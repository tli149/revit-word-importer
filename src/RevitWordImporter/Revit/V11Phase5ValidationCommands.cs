using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitWordImporter.Docx;

namespace RevitWordImporter.Revit
{
    [Transaction(TransactionMode.Manual)]
    public sealed class V11Phase5PreDeleteFixturesCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            Document document = commandData.Application.ActiveUIDocument.Document;
            ViewSheet sheet = document.ActiveView as ViewSheet;
            if (sheet == null) { message = "Open the two-link QA sheet."; return Result.Failed; }
            IList<ImportLinkRecord> links = ManagedFrameRepository.GetImportLinksForSheet(document, sheet.Id);
            if (links.Count < 2) { message = "Pre-delete fixtures require two links on the active sheet."; return Result.Failed; }
            ImportLinkRecord source = links.FirstOrDefault(link => ManagedFrameRepository.GetManagedFramesForLink(document, sheet.Id, link.LinkGuid).Count > 0);
            ImportLinkRecord target = links.FirstOrDefault(link => source != null && link.LinkGuid != source.LinkGuid);
            if (source == null || target == null) { message = "Pre-delete fixtures require an assigned frame and a second link."; return Result.Failed; }
            ManagedFrameRecord frame = ManagedFrameRepository.GetManagedFramesForLink(document, sheet.Id, source.LinkGuid).First();
            LinkStateSnapshot sourceBefore = LinkStateSnapshotService.Capture(document, source);
            LinkStateSnapshot targetBefore = LinkStateSnapshotService.Capture(document, target);
            bool reassignRollbackExact = false;
            LinkLifecycleService.InjectFailureStage = "AfterReassignMutation";
            try { LinkLifecycleService.ReassignFrame(document, frame.FrameGuid, target.LinkGuid); }
            catch (InvalidOperationException exception) { reassignRollbackExact = exception.Message.IndexOf("Injected Phase 5", StringComparison.Ordinal) >= 0; }
            finally { LinkLifecycleService.InjectFailureStage = null; }
            reassignRollbackExact = reassignRollbackExact &&
                sourceBefore.Sha256 == LinkStateSnapshotService.Capture(document, source).Sha256 &&
                targetBefore.Sha256 == LinkStateSnapshotService.Capture(document, target).Sha256;

            FamilyInstance instance = document.GetElement(frame.FrameId) as FamilyInstance;
            ElementId originalPrimary = frame.TextNoteId;
            TextNote userNote = null;
            Transaction seed = new Transaction(document, "Seed contradictory primary-note fixture");
            seed.Start();
            try
            {
                View drafting = document.GetElement(frame.DraftingViewId) as View;
                TextNoteType type = new FilteredElementCollector(document).OfClass(typeof(TextNoteType)).Cast<TextNoteType>().First();
                userNote = TextNote.Create(document, drafting.Id, XYZ.Zero, "USER NOTE — MUST NEVER BE DELETED BY RWP", type.Id);
                frame.TextNoteId = userNote.Id;
                FrameMetadata.Attach(instance, userNote.Id);
                ManagedFrameRepository.RegisterManagedFrame(document, frame);
                seed.Commit();
            }
            catch { seed.RollBack(); throw; }

            bool contradictoryDeleteBlocked = false;
            bool unrelatedNotePreserved = false;
            try { LinkLifecycleService.DeleteLink(document, source.LinkGuid); }
            catch (InvalidOperationException exception)
            {
                contradictoryDeleteBlocked = exception.Message.IndexOf("ownership-validated", StringComparison.OrdinalIgnoreCase) >= 0;
                unrelatedNotePreserved = document.GetElement(userNote.Id) != null;
            }

            Transaction restore = new Transaction(document, "Restore contradictory primary-note fixture");
            restore.Start();
            frame.TextNoteId = originalPrimary;
            FrameMetadata.Attach(instance, originalPrimary);
            ManagedFrameRepository.RegisterManagedFrame(document, frame);
            if (document.GetElement(userNote.Id) != null) { document.Delete(userNote.Id); }
            restore.Commit();
            bool restoredExact = sourceBefore.Sha256 == LinkStateSnapshotService.Capture(document, source).Sha256;
            bool pass = reassignRollbackExact && contradictoryDeleteBlocked && unrelatedNotePreserved && restoredExact;
            string json = "{\n  \"contract\": \"RWP v1.1 Phase 5 Pre-Delete Fixtures\",\n  \"executedUtc\": \"" + DateTime.UtcNow.ToString("o") + "\",\n  \"result\": \"" + (pass ? "PASS" : "FAIL") + "\",\n  \"reassignRollbackExact\": " + reassignRollbackExact.ToString().ToLowerInvariant() + ",\n  \"contradictoryDeleteBlocked\": " + contradictoryDeleteBlocked.ToString().ToLowerInvariant() + ",\n  \"unrelatedNotePreserved\": " + unrelatedNotePreserved.ToString().ToLowerInvariant() + ",\n  \"restoredExact\": " + restoredExact.ToString().ToLowerInvariant() + "\n}\n";
            string path = Phase1ArtifactWriter.Write("RWP_V11_Phase5_PreDeleteFixtures.last.json", json);
            TaskDialog.Show("RWP v1.1 Phase 5 QA", (pass ? "PASS" : "FAIL") + "\n\n" + path);
            return pass ? Result.Succeeded : Result.Failed;
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class V11Phase5ShellSafetyFixturesCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            Document document = commandData.Application.ActiveUIDocument.Document;
            ViewSheet sheet = document.ActiveView as ViewSheet;
            if (sheet == null) { message = "Open the Phase 5 QA sheet."; return Result.Failed; }
            ManagedFrameAssetRecord shell = ManagedFrameRepository.GetFrameAssetsForSheet(document, sheet.Id)
                .FirstOrDefault(item => item.Kind == ManagedFrameAssignmentKind.UnassignedShell);
            if (shell == null) { message = "Delete a link first so at least one reusable shell exists."; return Result.Failed; }
            ImportLinkRecord target = ManagedFrameRepository.GetImportLinksForSheet(document, sheet.Id).FirstOrDefault();
            if (target == null) { message = "A surviving target link is required."; return Result.Failed; }
            LinkStateSnapshot targetBefore = LinkStateSnapshotService.Capture(document, target);
            bool missingSourceRollbackExact = false;
            bool changingSourceRollbackExact = false;
            try
            {
                LinkLifecycleService.SourceReadFault = delegate(string sourcePath) { throw new FileNotFoundException("Injected missing source.", sourcePath); };
                try { LinkLifecycleService.AssignShell(document, shell.Frame.FrameGuid, target.LinkGuid, false); }
                catch (FileNotFoundException) { missingSourceRollbackExact = true; }
                LinkLifecycleService.SourceReadFault = delegate(string sourcePath) { throw new DocxSourceChangedException("The DOCX changed while RWP was reading the file."); };
                try { LinkLifecycleService.AssignShell(document, shell.Frame.FrameGuid, target.LinkGuid, false); }
                catch (IOException) { changingSourceRollbackExact = true; }
            }
            finally { LinkLifecycleService.SourceReadFault = null; }
            ManagedFrameAssetRecord shellAfterFailures = ManagedFrameRepository.GetFrameAssetsForSheet(document, sheet.Id).FirstOrDefault(item => item.Frame.FrameGuid == shell.Frame.FrameGuid);
            missingSourceRollbackExact = missingSourceRollbackExact && shellAfterFailures != null && shellAfterFailures.Kind == ManagedFrameAssignmentKind.UnassignedShell && targetBefore.Sha256 == LinkStateSnapshotService.Capture(document, target).Sha256;
            changingSourceRollbackExact = changingSourceRollbackExact && shellAfterFailures != null && shellAfterFailures.Kind == ManagedFrameAssignmentKind.UnassignedShell && targetBefore.Sha256 == LinkStateSnapshotService.Capture(document, target).Sha256;
            FamilyInstance frame = document.GetElement(shell.Frame.FrameId) as FamilyInstance;
            TextNote legacy = null;
            TextNote unrelated = null;
            Transaction seed = new Transaction(document, "Seed Phase 5 legacy fixture");
            seed.Start();
            try
            {
                View drafting = document.GetElement(shell.Frame.DraftingViewId) as View;
                TextNoteType type = new FilteredElementCollector(document).OfClass(typeof(TextNoteType)).Cast<TextNoteType>().First();
                legacy = TextNote.Create(document, drafting.Id, XYZ.Zero, "Phase 0 managed paragraph. Frame width: 1.000 ft; frame height: 1.000 ft. Phase 5 QA fixture.", type.Id);
                unrelated = TextNote.Create(document, drafting.Id, new XYZ(0.0, 0.2, 0.0), "USER NOTE — PHASE 5 PRESERVATION WITNESS", type.Id);
                shell.Frame.TextNoteId = legacy.Id;
                FrameMetadata.Attach(frame, legacy.Id);
                ManagedFrameRepository.RegisterManagedFrame(document, shell.Frame);
                seed.Commit();
            }
            catch { seed.RollBack(); throw; }

            LinkLifecycleService.InjectFailureStage = "AfterCleanupMutation";
            bool cleanupRollbackExact = false;
            try { LinkLifecycleService.CleanupLegacyToShell(document, shell.Frame.FrameGuid); }
            catch (InvalidOperationException exception) { cleanupRollbackExact = exception.Message.IndexOf("Injected Phase 5", StringComparison.Ordinal) >= 0; }
            finally { LinkLifecycleService.InjectFailureStage = null; }
            ManagedFrameRecord restored;
            cleanupRollbackExact = cleanupRollbackExact && document.GetElement(legacy.Id) != null && document.GetElement(unrelated.Id) != null &&
                ManagedFrameRepository.TryGetManagedFrame(document, shell.Frame.FrameId, out restored) && restored.TextNoteId == legacy.Id;
            bool pass = cleanupRollbackExact && missingSourceRollbackExact && changingSourceRollbackExact;
            string json = "{\n  \"contract\": \"RWP v1.1 Phase 5 Shell Safety Fixtures\",\n  \"executedUtc\": \"" + DateTime.UtcNow.ToString("o") + "\",\n  \"result\": \"" + (pass ? "PASS" : "FAIL") + "\",\n  \"cleanupRollbackExact\": " + cleanupRollbackExact.ToString().ToLowerInvariant() + ",\n  \"missingSourceRollbackExact\": " + missingSourceRollbackExact.ToString().ToLowerInvariant() + ",\n  \"changingSourceRollbackExact\": " + changingSourceRollbackExact.ToString().ToLowerInvariant() + ",\n  \"legacyFrameGuid\": \"" + shell.Frame.FrameGuid.ToString("D") + "\",\n  \"legacyNoteId\": " + legacy.Id.Value + ",\n  \"unrelatedNoteId\": " + unrelated.Id.Value + "\n}\n";
            string path = Phase1ArtifactWriter.Write("RWP_V11_Phase5_ShellSafetyFixtures.last.json", json);
            TaskDialog.Show("RWP v1.1 Phase 5 QA", (pass ? "PASS" : "FAIL") + "\n\nThe legacy fixture remains for Cleanup Legacy or Assign Legacy.\n" + path);
            return pass ? Result.Succeeded : Result.Failed;
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class V11Phase5FinalizeCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            string[] required =
            {
                "RWP_V11_Phase5_Reassign.last.json",
                "RWP_V11_Phase5_Delete.last.json",
                "RWP_V11_Phase5_AssignShell.last.json",
                "RWP_V11_Phase5_CleanupToShell.last.json",
                "RWP_V11_Phase5_AssignLegacyFrame.last.json",
                "RWP_V11_Phase5_PreDeleteFixtures.last.json",
                "RWP_V11_Phase5_ShellSafetyFixtures.last.json"
            };
            IList<string> failures = new List<string>();
            foreach (string file in required)
            {
                string path = Phase1ArtifactWriter.GetPath(file);
                string expectedResult = file == "RWP_V11_Phase5_Reassign.last.json" ||
                    file == "RWP_V11_Phase5_Delete.last.json" ||
                    file == "RWP_V11_Phase5_AssignShell.last.json" ||
                    file == "RWP_V11_Phase5_CleanupToShell.last.json" ||
                    file == "RWP_V11_Phase5_AssignLegacyFrame.last.json" ? "COMMITTED" : "PASS";
                string expectedText = "\"result\": \"" + expectedResult + "\"";
                if (!File.Exists(path) || File.ReadAllText(path).IndexOf(expectedText, StringComparison.Ordinal) < 0)
                {
                    failures.Add(file + " is missing or not " + expectedResult + ".");
                }
            }
            string shellFixture = Phase1ArtifactWriter.GetPath("RWP_V11_Phase5_ShellSafetyFixtures.last.json");
            if (File.Exists(shellFixture))
            {
                Match match = Regex.Match(File.ReadAllText(shellFixture), "\\\"unrelatedNoteId\\\"\\s*:\\s*(\\d+)");
                long id;
                if (!match.Success || !Int64.TryParse(match.Groups[1].Value, out id) || commandData.Application.ActiveUIDocument.Document.GetElement(new ElementId(id)) == null)
                {
                    failures.Add("The unrelated preservation-witness TextNote does not survive.");
                }
            }
            bool pass = failures.Count == 0;
            string json = "{\n  \"contract\": \"RWP v1.1 Phase 5 Acceptance Summary\",\n  \"executedUtc\": \"" + DateTime.UtcNow.ToString("o") + "\",\n  \"result\": \"" + (pass ? "PASS" : "INCOMPLETE") + "\",\n  \"failures\": [" + String.Join(", ", failures.Select(item => "\"" + item.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"")) + "]\n}\n";
            string resultPath = Phase1ArtifactWriter.Write("RWP_V11_Phase5_Acceptance.last.json", json);
            TaskDialog.Show("RWP v1.1 Phase 5 QA", (pass ? "PASS" : "INCOMPLETE") + "\n\n" + String.Join("\n", failures) + "\n\n" + resultPath);
            return pass ? Result.Succeeded : Result.Failed;
        }
    }
}
