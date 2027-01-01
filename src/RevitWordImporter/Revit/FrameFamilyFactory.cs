using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using RevitWordImporter.Core;

namespace RevitWordImporter.Revit
{
    internal static class FrameFamilyFactory
    {
        private const string FrameTypeName = "RWP Phase 0";
        private const string ManualSeedRelativePath = @"tests\RWP_TextFrame_AnchorTopLeft.rfa";

        public static FamilySymbol EnsureLoaded(Document projectDocument, out string error, ImportLinkRecord selectedLink = null)
        {
            string manualSeedPath;
            try
            {
                // Workspace discovery can fail before a seed document exists.
                manualSeedPath = GetManualSeedPath();
            }
            catch (Exception exception)
            {
                WritePipelineDiagnostic("EnsureLoaded failed." + Environment.NewLine + Environment.NewLine + exception);
                error = exception.Message;
                return null;
            }

            if (projectDocument.IsWorkshared)
            {
                try
                {
                    FamilySymbol sharedReusable = FindSharedReusableFrameType(projectDocument, selectedLink, manualSeedPath, out error);
                    if (sharedReusable != null) return sharedReusable;
                    if (!String.IsNullOrEmpty(error)) return null;
                }
                catch (Exception exception)
                {
                    error = exception.Message;
                    WritePipelineDiagnostic("EnsureLoaded shared reuse failed." + Environment.NewLine + Environment.NewLine + exception);
                    return null;
                }
            }

            if (!File.Exists(manualSeedPath))
            {
                error = "The approved hand-authored Detail Item seed was not found at '" + manualSeedPath + "'.";
                WritePipelineDiagnostic(error);
                return null;
            }

            Document seedDocument = null;
            try
            {
                FamilySymbol reusable = FindReusableFrameType(projectDocument, manualSeedPath);
                if (reusable != null)
                {
                    error = null;
                    return reusable;
                }

                // Loading from a Family Document is the same public-API path that
                // previously succeeded for the generated Detail Item. The direct
                // projectDocument.LoadFamily(filePath, ...) overload can return
                // false without an exception for this replacement scenario.
                WritePipelineDiagnostic("Opening approved hand-authored Detail Item seed '" + manualSeedPath + "'.");
                seedDocument = projectDocument.Application.OpenDocumentFile(manualSeedPath);
                if (seedDocument == null || !seedDocument.IsFamilyDocument)
                {
                    error = "Revit did not open the approved hand-authored RWP_TextFrame family as a Family Document.";
                    WritePipelineDiagnostic(error);
                    return null;
                }

                Family loadedFamily;
                if (projectDocument.IsWorkshared)
                {
                    loadedFamily = seedDocument.LoadFamily(projectDocument, new PreserveExistingFamilyLoadOptions());
                }
                else
                {
                    loadedFamily = seedDocument.LoadFamily(projectDocument, new ReplaceExistingFamilyLoadOptions());
                }
                if (loadedFamily == null)
                {
                    error = "Revit did not load the approved hand-authored RWP_TextFrame family.";
                    WritePipelineDiagnostic(error);
                    return null;
                }

                FamilySymbol loaded = FindFrameType(projectDocument, loadedFamily);
                if (loaded == null)
                {
                    error = "The hand-authored RWP_TextFrame family does not expose the expected type '" + FrameTypeName + "'.";
                    WritePipelineDiagnostic(error);
                    return null;
                }

                WritePipelineDiagnostic("Hand-authored frame symbol resolved. Family='" + loaded.Family.Name + "', Symbol='" + loaded.Name + "'.");
                error = null;
                return loaded;
            }
            catch (Exception exception)
            {
                WritePipelineDiagnostic("EnsureLoaded failed." + Environment.NewLine + Environment.NewLine + exception);
                error = "Could not load " + Path.GetFileName(ManualSeedRelativePath) + ". " + exception.Message;
                return null;
            }
            finally
            {
                if (seedDocument != null && seedDocument.IsValidObject)
                {
                    try
                    {
                        seedDocument.Close(false);
                    }
                    catch
                    {
                        // The seed document is read-only input; a close failure must
                        // not hide the original loading result or affect placement.
                    }
                }
            }
        }

        private static FamilySymbol FindSharedReusableFrameType(Document document, ImportLinkRecord link, string seedPath, out string error)
        {
            error = null;
            if (link != null)
            {
                IList<ManagedFrameRecord> frames = ManagedFrameRepository.GetManagedFramesForLink(document, link.SheetId, link.LinkGuid);
                IList<ElementId> registered = LinkModelPolicies.SelectUnique(
                    frames.Select(frame => ((FamilyInstance)document.GetElement(frame.FrameId)).Symbol.Id),
                    EqualityComparer<ElementId>.Default);
                if (frames.Count > 0 && registered.Count != 1)
                {
                    error = "The selected link has registered frames with different family types.";
                    return null;
                }
                if (registered.Count == 1) return (FamilySymbol)document.GetElement(registered[0]);
            }

            string familyName = Path.GetFileNameWithoutExtension(seedPath);
            IList<Family> families = new FilteredElementCollector(document).OfClass(typeof(Family)).Cast<Family>()
                .Where(family => String.Equals(family.Name, familyName, StringComparison.Ordinal)).ToList();
            if (families.Count > 1)
            {
                error = "More than one loaded frame family has the expected name.";
                return null;
            }
            if (families.Count == 1)
            {
                IList<FamilySymbol> symbols = families[0].GetFamilySymbolIds().Select(id => document.GetElement(id) as FamilySymbol)
                    .Where(symbol => symbol != null && String.Equals(symbol.Name, FrameTypeName, StringComparison.Ordinal)).ToList();
                if (symbols.Count > 1)
                {
                    error = "More than one loaded frame type has the expected name.";
                    return null;
                }
                if (symbols.Count == 1) return symbols[0];
            }
            return null;
        }

        private sealed class PreserveExistingFamilyLoadOptions : IFamilyLoadOptions
        {
            public bool OnFamilyFound(bool familyInUse, out bool overwriteParameterValues)
            {
                overwriteParameterValues = false;
                return false;
            }

            public bool OnSharedFamilyFound(Family sharedFamily, bool familyInUse, out FamilySource source, out bool overwriteParameterValues)
            {
                source = FamilySource.Project;
                overwriteParameterValues = false;
                return false;
            }
        }

        private static FamilySymbol FindReusableFrameType(Document projectDocument, string manualSeedPath)
        {
            string familyName = Path.GetFileNameWithoutExtension(manualSeedPath);
            foreach (Family family in new FilteredElementCollector(projectDocument).OfClass(typeof(Family)))
            {
                if (!String.Equals(family.Name, familyName, StringComparison.Ordinal))
                {
                    continue;
                }

                FamilySymbol symbol = FindFrameType(projectDocument, family);
                if (symbol == null)
                {
                    continue;
                }

                FamilyInstanceFilter filter = new FamilyInstanceFilter(projectDocument, symbol.Id);
                foreach (FamilyInstance instance in new FilteredElementCollector(projectDocument).WherePasses(filter))
                {
                    Parameter width = instance.LookupParameter(FrameContract.WidthParameter);
                    Parameter height = instance.LookupParameter(FrameContract.HeightParameter);
                    if (width != null && height != null &&
                        width.StorageType == StorageType.Double && height.StorageType == StorageType.Double)
                    {
                        return symbol;
                    }
                }
            }

            return null;
        }

        private static FamilySymbol FindFrameType(Document projectDocument, Family family)
        {
            foreach (ElementId id in family.GetFamilySymbolIds())
            {
                FamilySymbol candidate = projectDocument.GetElement(id) as FamilySymbol;
                if (candidate != null && String.Equals(candidate.Name, FrameTypeName, StringComparison.Ordinal))
                {
                    return candidate;
                }
            }

            return null;
        }

        internal static void WritePlacementDiagnostic(string message)
        {
            try
            {
                string generatedDirectory = Path.GetDirectoryName(GetGeneratedPath());
                if (!Directory.Exists(generatedDirectory))
                {
                    Directory.CreateDirectory(generatedDirectory);
                }

                File.WriteAllText(
                    Path.Combine(generatedDirectory, "RWP_Placement.last-status.txt"),
                    message,
                    System.Text.Encoding.UTF8);
            }
            catch
            {
                // Diagnostics must never change placement behavior.
            }
        }

        private static void WritePipelineDiagnostic(string message)
        {
            try
            {
                string generatedDirectory = Path.GetDirectoryName(GetGeneratedPath());
                if (!Directory.Exists(generatedDirectory))
                {
                    Directory.CreateDirectory(generatedDirectory);
                }

                File.WriteAllText(
                    Path.Combine(generatedDirectory, "RWP_FamilyLoad.last-status.txt"),
                    message,
                    System.Text.Encoding.UTF8);
            }
            catch
            {
                // Diagnostics must never change approved family loading or placement behavior.
            }
        }

        private static string GetGeneratedPath()
        {
            return Path.Combine(GetWorkspaceRoot(), "deployment", "generated", FrameContract.FamilyName + ".rfa");
        }

        private static string GetManualSeedPath()
        {
            return Path.Combine(GetWorkspaceRoot(), ManualSeedRelativePath);
        }

        private static string GetWorkspaceRoot()
        {
            DirectoryInfo directory = new FileInfo(typeof(FrameFamilyFactory).Assembly.Location).Directory;
            while (directory != null)
            {
                string seed = Path.Combine(directory.FullName, ManualSeedRelativePath);
                string deployment = Path.Combine(directory.FullName, "deployment");
                if (File.Exists(seed) && Directory.Exists(deployment))
                {
                    return directory.FullName;
                }

                directory = directory.Parent;
            }

            throw new InvalidOperationException(
                "Could not locate the RWP workspace containing '" + ManualSeedRelativePath +
                "' from add-in assembly '" + typeof(FrameFamilyFactory).Assembly.Location + "'.");
        }

        private sealed class ReplaceExistingFamilyLoadOptions : IFamilyLoadOptions
        {
            public bool OnFamilyFound(bool familyInUse, out bool overwriteParameterValues)
            {
                overwriteParameterValues = true;
                return true;
            }

            public bool OnSharedFamilyFound(
                Family sharedFamily,
                bool familyInUse,
                out FamilySource source,
                out bool overwriteParameterValues)
            {
                source = FamilySource.Family;
                overwriteParameterValues = true;
                return true;
            }
        }
    }
}
