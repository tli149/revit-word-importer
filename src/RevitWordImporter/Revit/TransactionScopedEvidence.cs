using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace RevitWordImporter.Revit
{
    /// <summary>
    /// Automatic reflow evidence is written from inside a Revit updater, which
    /// runs within the user's transaction.  File writes do not participate in
    /// that transaction, so a record could survive a transaction that Revit
    /// later rolled back — for example when worksharing rejects an edit to an
    /// element owned by another user.  The 2026-08-17 pair run produced exactly
    /// such a record and the artifact read as the opposite of what happened.
    ///
    /// Records are therefore archived with a PENDING marker and promoted to
    /// COMMITTED only from <see cref="Autodesk.Revit.ApplicationServices.ControlledApplication.DocumentChanged"/>,
    /// which fires after the enclosing transaction has committed.  A rolled-back
    /// operation never raises that event, so its archive stays PENDING and the
    /// reader can see that the work did not survive.
    /// </summary>
    internal static class TransactionScopedEvidence
    {
        internal const string PendingMarker = ".PENDING";

        internal const string PendingLine =
            "Transaction outcome: PENDING - written inside the updater transaction; not yet confirmed committed.";

        internal const string CommittedLine =
            "Transaction outcome: COMMITTED - confirmed by DocumentChanged after the enclosing transaction committed.";

        private static readonly List<string> Pending = new List<string>();

        public static void RegisterPending(string archivePath)
        {
            if (String.IsNullOrWhiteSpace(archivePath))
            {
                return;
            }

            lock (Pending)
            {
                Pending.Add(archivePath);
            }
        }

        /// <summary>
        /// Promotes every archive queued by the transaction that just committed.
        /// </summary>
        public static void ConfirmPending()
        {
            IList<string> due;
            lock (Pending)
            {
                if (Pending.Count == 0)
                {
                    return;
                }

                due = new List<string>(Pending);
                Pending.Clear();
            }

            foreach (string pendingPath in due)
            {
                TryPromote(pendingPath);
            }
        }

        /// <summary>
        /// Drops the queue without promoting anything.  Used when a document
        /// closes so that records from an abandoned session are not promoted by
        /// an unrelated later transaction.
        /// </summary>
        public static void DiscardPending()
        {
            lock (Pending)
            {
                Pending.Clear();
            }
        }

        private static void TryPromote(string pendingPath)
        {
            try
            {
                if (!File.Exists(pendingPath))
                {
                    return;
                }

                string contents = File.ReadAllText(pendingPath, Encoding.UTF8);
                contents = contents.Replace(PendingLine, CommittedLine);

                string confirmedPath = BuildConfirmedPath(pendingPath);
                File.WriteAllText(confirmedPath, contents, new UTF8Encoding(false));
                File.Delete(pendingPath);
            }
            catch
            {
                // Evidence promotion must never disturb the user's session.  A
                // record left as PENDING is the safe reading anyway.
            }
        }

        private static string BuildConfirmedPath(string pendingPath)
        {
            string directory = Path.GetDirectoryName(pendingPath);
            string name = Path.GetFileName(pendingPath);
            int marker = name.LastIndexOf(PendingMarker, StringComparison.Ordinal);
            if (marker >= 0)
            {
                name = name.Remove(marker, PendingMarker.Length);
            }

            string candidate = directory == null ? name : Path.Combine(directory, name);
            if (!File.Exists(candidate))
            {
                return candidate;
            }

            string stem = Path.GetFileNameWithoutExtension(name);
            string extension = Path.GetExtension(name);
            string unique = stem + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + extension;
            return directory == null ? unique : Path.Combine(directory, unique);
        }
    }
}
