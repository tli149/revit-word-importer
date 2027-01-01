#if RWP_CR001_QA
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitWordImporter.Docx;

namespace RevitWordImporter.Revit
{
    /// <summary>
    /// AC-25: re-covers the (e2) failure shape in the product path. The CR1-S spike
    /// proved it once, on a prototype, with n=1. This drives the shipped
    /// place-and-render sequence repeatedly with a render failure injected after
    /// tx2 opened, and asserts the placement-preservation invariant every time.
    /// QA only: excluded from any build without RWP_CR001_QA.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class Cr001E2FixtureCommand : IExternalCommand
    {
        private const int RequiredRuns = 5;

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uiDocument = commandData == null ? null : commandData.Application.ActiveUIDocument;
            Document document = uiDocument == null ? null : uiDocument.Document;
            if (document == null)
            {
                message = "Open the disposable CR1 QA model before running the (e2) fixture.";
                return Result.Failed;
            }
            if (document.IsWorkshared)
            {
                message = "The (e2) fixture is blocked in workshared documents. Use a copied, disposable, non-workshared model.";
                TaskDialog.Show("RWP v1.1 CR1 QA", message);
                return Result.Cancelled;
            }

            ViewSheet sheet = document.ActiveView as ViewSheet;
            if (sheet == null)
            {
                message = "Open the CR1 QA sheet before running the (e2) fixture.";
                return Result.Failed;
            }

            ImportLinkRecord link;
            string selectionFailure;
            LinkSelectionOutcome selectionOutcome = LinkSelectionService.SelectForSheet(document, sheet.Id, "CR1 (e2) Fixture", "driving the injected render failure", out link, out selectionFailure);
            if (selectionOutcome != LinkSelectionOutcome.Selected)
            {
                message = selectionFailure;
                return selectionOutcome == LinkSelectionOutcome.Cancelled
                    ? Result.Cancelled
                    : Result.Failed;
            }

            string familyError;
            FamilySymbol symbol = FrameFamilyFactory.EnsureLoaded(document, out familyError);
            if (symbol == null)
            {
                message = familyError;
                return Result.Failed;
            }

            TaskDialogResult confirmation = TaskDialog.Show(
                "RWP v1.1 CR1 QA",
                "This places " + RequiredRuns + " frames, forcing a render failure inside the render transaction each time. " +
                "Every placement should survive with an empty frame. Use only a disposable model. Continue?",
                TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No);
            if (confirmation != TaskDialogResult.Yes)
            {
                return Result.Cancelled;
            }

            IList<string> failures = new List<string>();
            IList<PlacementOutcome> outcomes = new List<PlacementOutcome>();
            LinkRenderStateRecord before = LinkRenderStateRepository.Get(document, link.LinkGuid);
            string beforeFingerprint = before == null ? String.Empty : before.LastRenderedLayoutInputSha256;
            int beforeFrames = ManagedFrameRepository.GetManagedFramesForLink(document, link.SheetId, link.LinkGuid).Count;

            try
            {
                PlaceManagedFrameCommand.RenderFailureInjectionHook = delegate
                {
                    throw new InvalidOperationException("Injected CR1 (e2) render failure inside the render transaction.");
                };

                for (int index = 0; index < RequiredRuns; index++)
                {
                    PlacementOutcome outcome = new PlacementOutcome
                    {
                        PickedPoint = new XYZ(1.0 + (index * 0.75), 1.0, 0.0)
                    };
                    string runMessage = String.Empty;
                    Result result = PlaceManagedFrameCommand.RunPlaceWithChainedRender(
                        document, sheet, link, symbol, outcome, ref runMessage);
                    outcomes.Add(outcome);

                    string label = "run " + (index + 1);
                    if (result != Result.Succeeded) { failures.Add(label + ": command result was " + result + ", expected Succeeded"); }
                    if (!outcome.PlacementCommitted) { failures.Add(label + ": the placement transaction did not commit"); }
                    if (!outcome.RenderTransactionOpened) { failures.Add(label + ": the render transaction never opened, so this is not the (e2) shape"); }
                    if (!String.IsNullOrEmpty(outcome.RenderStatus)) { failures.Add(label + ": render status was " + outcome.RenderStatus + ", expected empty because Commit was not reached"); }
                    if (!outcome.RenderRollbackConfirmed) { failures.Add(label + ": render rollback was not confirmed"); }
                    if (!String.Equals(outcome.GroupClosure, "Assimilate", StringComparison.Ordinal)) { failures.Add(label + ": group closure was " + outcome.GroupClosure + ", expected Assimilate"); }
                    if (!String.Equals(outcome.GroupClosureStatus, "Committed", StringComparison.Ordinal)) { failures.Add(label + ": group closure status was " + outcome.GroupClosureStatus + ", expected Committed"); }
                    if (outcome.Rendered) { failures.Add(label + ": the render reported success despite the injected failure"); }
                    if (outcome.HandledFailure == null || outcome.HandledFailure.IndexOf("Injected", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        failures.Add(label + ": the handled failure was not the seeded one: " + outcome.HandledFailure);
                    }
                }
            }
            finally
            {
                PlaceManagedFrameCommand.RenderFailureInjectionHook = null;
            }

            int afterFrames = ManagedFrameRepository.GetManagedFramesForLink(document, link.SheetId, link.LinkGuid).Count;
            if (afterFrames != beforeFrames + RequiredRuns)
            {
                failures.Add("expected " + (beforeFrames + RequiredRuns) + " frames after the run, found " + afterFrames);
            }

            LinkRenderStateRecord after = LinkRenderStateRepository.Get(document, link.LinkGuid);
            string afterFingerprint = after == null ? String.Empty : after.LastRenderedLayoutInputSha256;
            if (!String.Equals(beforeFingerprint, afterFingerprint, StringComparison.OrdinalIgnoreCase))
            {
                failures.Add("an authoritative layout fingerprint was written despite every render failing");
            }

            bool pass = failures.Count == 0;
            StringBuilder json = new StringBuilder();
            json.AppendLine("{");
            json.AppendLine("  \"contract\": \"RWP v1.1 CR-001 (e2) product-path fixture\",");
            json.AppendLine("  \"executedUtc\": \"" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + "\",");
            json.AppendLine("  \"result\": \"" + (pass ? "PASS" : "FAIL") + "\",");
            json.AppendLine("  \"runCount\": " + RequiredRuns + ",");
            json.AppendLine("  \"framesBefore\": " + beforeFrames + ",");
            json.AppendLine("  \"framesAfter\": " + afterFrames + ",");
            json.AppendLine("  \"layoutFingerprintUnchanged\": " + String.Equals(beforeFingerprint, afterFingerprint, StringComparison.OrdinalIgnoreCase).ToString().ToLowerInvariant() + ",");
            json.AppendLine("  \"runs\": [");
            for (int index = 0; index < outcomes.Count; index++)
            {
                PlacementOutcome outcome = outcomes[index];
                json.AppendLine("    {\"placementCommitted\": " + outcome.PlacementCommitted.ToString().ToLowerInvariant() +
                    ", \"renderTransactionOpened\": " + outcome.RenderTransactionOpened.ToString().ToLowerInvariant() +
                    ", \"renderStatus\": \"" + Escape(outcome.RenderStatus) + "\"" +
                    ", \"groupClosure\": \"" + Escape(outcome.GroupClosure) + "\"" +
                    ", \"handledFailure\": \"" + Escape(outcome.HandledFailure) + "\"}" +
                    (index == outcomes.Count - 1 ? String.Empty : ","));
            }

            json.AppendLine("  ],");
            json.AppendLine("  \"failures\": [");
            for (int index = 0; index < failures.Count; index++)
            {
                json.AppendLine("    \"" + Escape(failures[index]) + "\"" + (index == failures.Count - 1 ? String.Empty : ","));
            }

            json.AppendLine("  ]");
            json.AppendLine("}");

            string path = Phase1ArtifactWriter.Write("RWP_V11_CR001_E2Fixture.last.json", json.ToString());
            TaskDialog.Show(
                "RWP v1.1 CR1 QA",
                (pass ? "PASS" : "FAIL") + " - (e2) product-path re-coverage over " + RequiredRuns + " runs\n\n" +
                "Frames " + beforeFrames + " -> " + afterFrames + "; layout fingerprint unchanged: " +
                String.Equals(beforeFingerprint, afterFingerprint, StringComparison.OrdinalIgnoreCase) + "\n\n" +
                (pass ? "Now undo the placements one at a time and confirm each takes a single undo." : String.Join("\n", new List<string>(failures).ToArray())) +
                "\n\nEvidence: " + path);
            if (!pass)
            {
                message = "CR1 (e2) product-path fixture failed.";
                return Result.Failed;
            }

            return Result.Succeeded;
        }

        private static string Escape(string value)
        {
            return (value ?? String.Empty)
                .Replace("\\", "\\\\")
                .Replace("\"", "\\\"")
                .Replace("\r", "\\r")
                .Replace("\n", "\\n");
        }
    }

    /// <summary>
    /// AC-18: co-resident links must be byte-identical across the whole
    /// Place-with-auto-render operation, including its failure paths. It applies
    /// the accepted Phase 2 discipline — canonical snapshot, byte comparison — but
    /// writes its own artifact, so the accepted Phase 2 evidence files are never
    /// rewritten by a CR1 run.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class Cr001IsolationFixtureCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uiDocument = commandData == null ? null : commandData.Application.ActiveUIDocument;
            Document document = uiDocument == null ? null : uiDocument.Document;
            if (document == null)
            {
                message = "Open the disposable CR1 QA model before running the isolation fixture.";
                return Result.Failed;
            }
            if (document.IsWorkshared)
            {
                message = "The isolation fixture is blocked in workshared documents. Use a copied, disposable, non-workshared model.";
                TaskDialog.Show("RWP v1.1 CR1 QA", message);
                return Result.Cancelled;
            }

            ViewSheet sheet = document.ActiveView as ViewSheet;
            if (sheet == null)
            {
                message = "Open the CR1 QA sheet before running the isolation fixture.";
                return Result.Failed;
            }

            IList<ImportLinkRecord> links = ManagedFrameRepository.GetImportLinksForSheet(document, sheet.Id);
            if (links.Count < 2)
            {
                message = "AC-18 needs at least two links on the sheet: one to place into and one to protect.";
                TaskDialog.Show("RWP v1.1 CR1 QA", message);
                return Result.Failed;
            }

            ImportLinkRecord target;
            string selectionFailure;
            LinkSelectionOutcome selectionOutcome = LinkSelectionService.SelectForSheet(document, sheet.Id, "CR1 Isolation Fixture", "choosing the link to place into", out target, out selectionFailure);
            if (selectionOutcome != LinkSelectionOutcome.Selected)
            {
                message = selectionFailure;
                return selectionOutcome == LinkSelectionOutcome.Cancelled
                    ? Result.Cancelled
                    : Result.Failed;
            }

            string familyError;
            FamilySymbol symbol = FrameFamilyFactory.EnsureLoaded(document, out familyError);
            if (symbol == null)
            {
                message = familyError;
                return Result.Failed;
            }

            // Every link that is not the placement target is protected.
            IList<ImportLinkRecord> protectedLinks = new List<ImportLinkRecord>();
            foreach (ImportLinkRecord link in links)
            {
                if (link.LinkGuid != target.LinkGuid) { protectedLinks.Add(link); }
            }

            TaskDialogResult confirmation = TaskDialog.Show(
                "RWP v1.1 CR1 QA",
                "This places three frames into the selected link — one succeeding, one with a blocked source, one with an injected render failure — " +
                "and checks that the other " + protectedLinks.Count + " link(s) stay byte-identical throughout. Disposable model only. Continue?",
                TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No);
            if (confirmation != TaskDialogResult.Yes)
            {
                return Result.Cancelled;
            }

            IDictionary<Guid, string> baselines = new Dictionary<Guid, string>();
            foreach (ImportLinkRecord link in protectedLinks)
            {
                baselines[link.LinkGuid] = LinkStateSnapshotService.Capture(document, link).CanonicalText;
            }

            IList<string> failures = new List<string>();
            IList<string> scenarioRows = new List<string>();
            double offset = 1.0;
            foreach (string scenario in new[] { "PlaceWithSuccessfulRender", "PlaceWithBlockedSource", "PlaceWithInjectedRenderFailure" })
            {
                RunScenario(document, sheet, target, symbol, scenario, offset);
                offset += 0.75;
                foreach (ImportLinkRecord link in protectedLinks)
                {
                    LinkStateSnapshot after = LinkStateSnapshotService.Capture(document, link);
                    bool identical = String.Equals(baselines[link.LinkGuid], after.CanonicalText, StringComparison.Ordinal);
                    scenarioRows.Add("    {\"scenario\": \"" + Escape(scenario) + "\", \"protectedLink\": \"" +
                        link.LinkGuid.ToString("D") + "\", \"byteIdentical\": " + identical.ToString().ToLowerInvariant() +
                        ", \"afterSha256\": \"" + Escape(after.Sha256) + "\"}");
                    if (!identical)
                    {
                        failures.Add(scenario + " changed protected link " + link.LinkGuid.ToString("D"));
                        Phase1ArtifactWriter.Write("RWP_V11_CR001_Isolation." + scenario + ".before.txt", baselines[link.LinkGuid]);
                        Phase1ArtifactWriter.Write("RWP_V11_CR001_Isolation." + scenario + ".after.txt", after.CanonicalText);
                    }
                }
            }

            bool pass = failures.Count == 0;
            StringBuilder json = new StringBuilder();
            json.AppendLine("{");
            json.AppendLine("  \"contract\": \"RWP v1.1 CR-001 co-resident link isolation across place-with-auto-render\",");
            json.AppendLine("  \"executedUtc\": \"" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + "\",");
            json.AppendLine("  \"result\": \"" + (pass ? "PASS" : "FAIL") + "\",");
            json.AppendLine("  \"targetLink\": \"" + target.LinkGuid.ToString("D") + "\",");
            json.AppendLine("  \"protectedLinkCount\": " + protectedLinks.Count + ",");
            json.AppendLine("  \"checks\": [");
            for (int index = 0; index < scenarioRows.Count; index++)
            {
                json.AppendLine(scenarioRows[index] + (index == scenarioRows.Count - 1 ? String.Empty : ","));
            }

            json.AppendLine("  ],");
            json.AppendLine("  \"failures\": [");
            for (int index = 0; index < failures.Count; index++)
            {
                json.AppendLine("    \"" + Escape(failures[index]) + "\"" + (index == failures.Count - 1 ? String.Empty : ","));
            }

            json.AppendLine("  ]");
            json.AppendLine("}");

            string path = Phase1ArtifactWriter.Write("RWP_V11_CR001_Isolation.last.json", json.ToString());
            TaskDialog.Show(
                "RWP v1.1 CR1 QA",
                (pass ? "PASS" : "FAIL") + " - co-resident isolation across place-with-auto-render\n\n" +
                protectedLinks.Count + " protected link(s) checked after each of three scenarios.\n\nEvidence: " + path);
            if (!pass)
            {
                message = "CR1 co-resident isolation failed.";
                return Result.Failed;
            }

            return Result.Succeeded;
        }

        private static void RunScenario(
            Document document,
            ViewSheet sheet,
            ImportLinkRecord target,
            FamilySymbol symbol,
            string scenario,
            double offset)
        {
            string targetPath = target.SourcePath;
            try
            {
                if (String.Equals(scenario, "PlaceWithBlockedSource", StringComparison.Ordinal))
                {
                    LinkRenderCore.SourceReadFault = delegate(string path)
                    {
                        if (String.Equals(path, targetPath, StringComparison.OrdinalIgnoreCase))
                        {
                            throw new System.IO.FileNotFoundException("Injected CR1 isolation missing source.", path);
                        }
                    };
                }

                if (String.Equals(scenario, "PlaceWithInjectedRenderFailure", StringComparison.Ordinal))
                {
                    PlaceManagedFrameCommand.RenderFailureInjectionHook = delegate
                    {
                        throw new InvalidOperationException("Injected CR1 isolation render failure inside the render transaction.");
                    };
                }

                PlacementOutcome outcome = new PlacementOutcome { PickedPoint = new XYZ(offset, 1.0, 0.0) };
                string runMessage = String.Empty;
                PlaceManagedFrameCommand.RunPlaceWithChainedRender(document, sheet, target, symbol, outcome, ref runMessage);
            }
            finally
            {
                LinkRenderCore.SourceReadFault = null;
                PlaceManagedFrameCommand.RenderFailureInjectionHook = null;
            }
        }

        private static string Escape(string value)
        {
            return (value ?? String.Empty)
                .Replace("\\", "\\\\")
                .Replace("\"", "\\\"")
                .Replace("\r", "\\r")
                .Replace("\n", "\\n");
        }
    }

    /// <summary>
    /// CR1 QA ribbon host. Registers no updater: the installer points the product
    /// manifest at this same assembly, so RwpApplication owns the geometry trigger
    /// and the commands under test are the shipped ones.
    /// </summary>
    public sealed class Cr001QaApplication : IExternalApplication
    {
        public Result OnStartup(UIControlledApplication application)
        {
            RibbonPanel panel = application.CreateRibbonPanel("RWP v1.1 CR1 QA");
            string assemblyPath = typeof(Cr001QaApplication).Assembly.Location;
            panel.AddItem(new PushButtonData(
                "RwpCr001E2Fixture",
                "Run (e2)\nFixture",
                assemblyPath,
                typeof(Cr001E2FixtureCommand).FullName));
            panel.AddItem(new PushButtonData(
                "RwpCr001Isolation",
                "Run Isolation\nFixture",
                assemblyPath,
                typeof(Cr001IsolationFixtureCommand).FullName));
            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            return Result.Succeeded;
        }
    }
}
#endif
