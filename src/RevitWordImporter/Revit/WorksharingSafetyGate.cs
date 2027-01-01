using System;
using Autodesk.Revit.DB;

namespace RevitWordImporter.Revit
{
    internal enum Mutation
    {
        Unknown = 0, Link, Place, Update, UpdateSheet, Rebuild, Style, Lifecycle, Automatic
    }

    /// <summary>
    /// The only place that decides whether Word Importer may change a model.
    /// In a workshared model it allows the six manual operations on a local copy
    /// and refuses everything it cannot confirm.
    /// </summary>
    internal static class WorksharingSafetyGate
    {
        private static readonly Mutation[] ManualOperations =
        {
            Mutation.Link, Mutation.Place, Mutation.Update, Mutation.UpdateSheet, Mutation.Rebuild, Mutation.Style
        };

        public static bool IsMutationBlocked(Document document, Mutation mutation = Mutation.Unknown)
        {
            string reason;
            return IsMutationBlocked(document, mutation, out reason);
        }

        internal static bool IsMutationBlocked(Document document, Mutation mutation, out string reason)
        {
            bool shared;
            return IsMutationBlocked(document, mutation, out reason, out shared);
        }

        internal static bool IsMutationBlocked(Document document, Mutation mutation, out string reason, out bool shared,
            bool manageLinks = false)
        {
            shared = false;
            reason = LinkStateText.LocalCopyRequired;
            try
            {
                if (document == null || !document.IsValidObject) return true;
                if (!WorksharingBuildInfo.PairQaMutationsEnabled && document.IsModelInCloud)
                {
                    reason = LinkStateText.ServerOrCloud;
                    return true;
                }
                shared = document.IsWorkshared;
                if (shared && WorksharingBuildInfo.PairQaMutationsEnabled)
                {
                    // Manage Links has always been read-only in the pair harness.
                    reason = manageLinks ? LinkStateText.WorksharedUnavailable : null;
                    return manageLinks;
                }
                if (shared)
                {
                    using (ModelPath central = document.GetWorksharingCentralModelPath())
                    {
                        if (central == null) return true;
                        if (central.ServerPath || central.CloudPath)
                        {
                            reason = LinkStateText.ServerOrCloud;
                            return true;
                        }
                        if (central.Empty || document.IsDetached || !IsLocalCopy(document.PathName, central)) return true;
                    }
                    if (Array.IndexOf(ManualOperations, mutation) < 0)
                    {
                        reason = LinkStateText.WorksharedUnavailable;
                        return true;
                    }
                }
                reason = null;
                return false;
            }
            catch (Exception)
            {
                // Missing or contradictory model information cannot establish a local copy.
                reason = LinkStateText.LocalCopyRequired;
                return true;
            }
        }

        private static bool IsLocalCopy(string path, ModelPath central)
        {
            if (String.IsNullOrWhiteSpace(path)) return false;
            using (ModelPath local = ModelPathUtils.ConvertUserVisiblePathToModelPath(path))
            {
                if (!IsFile(local) || local.Compare(central) == 0) return false;
            }
            string centralPath = ModelPathUtils.ConvertModelPathToUserVisiblePath(central);
            if (!System.IO.Path.IsPathRooted(path) || !System.IO.Path.IsPathRooted(centralPath)) return false;
            string name = System.IO.Path.GetFileName(path);
            string centralName = System.IO.Path.GetFileName(centralPath);
            if (String.IsNullOrWhiteSpace(name) || String.IsNullOrWhiteSpace(centralName)) return false;
            // A new local may still carry the central file's flags until its first save.
            if (!String.Equals(name, centralName, StringComparison.OrdinalIgnoreCase)) return true;

            // A mapped drive can disguise a direct open of the same central file.
            using (BasicFileInfo info = BasicFileInfo.Extract(path))
            {
                if (info == null || !info.IsWorkshared || !info.IsLocal || info.IsCentral || info.IsInProgress ||
                    String.IsNullOrWhiteSpace(info.CentralPath)) return false;
                using (ModelPath recorded = ModelPathUtils.ConvertUserVisiblePathToModelPath(info.CentralPath))
                {
                    return IsFile(recorded) && recorded.Compare(central) == 0;
                }
            }
        }

        private static bool IsFile(ModelPath path)
        {
            return path != null && !path.Empty && !path.ServerPath && !path.CloudPath;
        }

        public static bool TryAllowMutation(Document document, string operation, ref string message,
            Mutation mutation = Mutation.Unknown, bool manageLinks = false)
        {
            string reason;
            bool shared;
            if (!IsMutationBlocked(document, mutation, out reason, out shared, manageLinks)) return true;
            TryWriteEvidence(document, operation, reason);
            ShowBlock(reason, ref message);
            return false;
        }

        internal static void ShowBlock(string reason, ref string message, string details = "")
        {
            message = String.Empty;
            ProductDialog.Show("Word Importer", reason, String.Empty, details);
        }

        internal static string ManageLinksPermissions(Document document, out bool mutations, out bool updates)
        {
            string reason;
            bool shared;
            updates = !IsMutationBlocked(document, Mutation.Update, out reason, out shared, true);
            mutations = updates && !shared;
            if (shared && WorksharingBuildInfo.PairQaMutationsEnabled)
                return "This project is workshared. Word Importer can show links here but can't change them.";
            return reason ?? (shared ? LinkStateText.WorksharedUpdates : String.Empty);
        }

        public static string DescribeMutationState(Document document)
        {
            string reason;
            bool shared;
            if (IsMutationBlocked(document, Mutation.Update, out reason, out shared)) return reason;
            if (!shared) return "ALLOWED: single-user verification scope.";
            if (WorksharingBuildInfo.PairQaMutationsEnabled)
            {
                return "PAIR-QA ALLOWED: disposable two-user central-model test scope only.";
            }
            return "ALLOWED: local copy of a workshared model.";
        }

        internal static void TryWriteEvidence(Document document, string operation, string message)
        {
            string title = String.Empty;
            string workshared = String.Empty;
            try
            {
                if (document != null && document.IsValidObject)
                {
                    title = document.Title;
                    workshared = document.IsWorkshared.ToString();
                }
            }
            catch (Exception)
            {
                // Still record the refusal if the document itself is unavailable.
            }
            try
            {
                Phase1ArtifactWriter.Write(
                    "RWP_WorksharingSafetyGate.last.txt",
                    "RWP Worksharing Safety Gate\n" +
                    "Document: " + title + "\n" +
                    "Operation: " + operation + "\n" +
                    "Document is workshared: " + workshared + "\n" +
                    "Result: BLOCKED before transaction\n\n" +
                    message + "\n");
            }
            catch
            {
                // A safety block must still succeed even if its optional local
                // evidence file cannot be written.
            }
        }
    }
}
