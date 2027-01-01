using System;
using System.IO;
using System.Text;

namespace RevitWordImporter.Revit
{
    /// <summary>
    /// What a non-throwing artifact write did.  An evidence file is a separate
    /// outcome from the model change it describes: a caller that already
    /// committed a change reports this result next to it instead of letting a
    /// failed write turn the committed change into a failure.
    /// </summary>
    internal sealed class ArtifactWriteResult
    {
        internal ArtifactWriteResult(bool written, string filePath, string error)
        {
            Written = written;
            FilePath = filePath ?? String.Empty;
            Error = error ?? String.Empty;
        }

        public bool Written { get; private set; }

        /// <summary>The written file, or the file that was meant to be written.</summary>
        public string FilePath { get; private set; }

        public string Error { get; private set; }

        public string AfterCommitUserSentence
        {
            get { return Written ? String.Empty : "The change was saved, but Word Importer couldn't write its record file."; }
        }

        public string UserSentence
        {
            get { return Written ? String.Empty : "Word Importer couldn't write its record file."; }
        }

        public string UserDetails
        {
            get
            {
                if (Written)
                {
                    return String.Empty;
                }

                string details = FilePath.Length > 0 ? "Intended path: " + FilePath : String.Empty;
                string displayError = LinkStateText.ExceptionText(Error);
                if (displayError.Length > 0)
                {
                    details = details.Length > 0 ? details + Environment.NewLine + displayError : displayError;
                }

                return details;
            }
        }

        /// <summary>
        /// The line a caller shows after its model change was committed:
        /// "label: path" when the file was written, otherwise the one sentence
        /// that says the change is committed and the evidence is missing.
        /// </summary>
        public string DescribeAfterCommit(string label)
        {
            if (Written)
            {
                return label + ": " + FilePath;
            }

            string text = "The model change was committed, but its evidence file could not be written.";
            if (FilePath.Length > 0)
            {
                text += " Intended path: " + FilePath + ".";
            }

            return Error.Length > 0 ? text + " " + Error : text;
        }
    }

    internal static partial class Phase1ArtifactWriter
    {
        // Extension point for QA builds; no implementation in the product, so the call is compiled away.
        static partial void OnBeforeWrite(string fileName);

        public static string Write(string fileName, string contents)
        {
            OnBeforeWrite(fileName);
            string path = GetPath(fileName);
            File.WriteAllText(path, contents, new UTF8Encoding(false));
            return path;
        }

        /// <summary>
        /// Write for a caller whose model change is already committed.  Any
        /// failure is returned, never thrown, so it cannot be mistaken for a
        /// failure of the change.
        /// </summary>
        public static ArtifactWriteResult TryWrite(string fileName, string contents)
        {
            string path = String.Empty;
            try
            {
                // The path is resolved first only so that a failure of the
                // write itself can still name the file; Write owns how the
                // file is written.
                path = GetPath(fileName);
                return new ArtifactWriteResult(true, Write(fileName, contents), String.Empty);
            }
            catch (Exception exception)
            {
                // Deliberately a result and not a rethrow: the file system is
                // not part of the committed change, and every cause (permission,
                // lock, missing workspace) leaves the same decision to the caller.
                return new ArtifactWriteResult(false, path, exception.Message);
            }
        }

        /// <summary>
        /// Replaces a latest/alias artifact only after the caller has finished
        /// constructing its complete contents.  This is used by the product
        /// outcome journal; the Pair QA pending writer below is unchanged.
        /// </summary>
        internal static string WriteLatestAtomically(string fileName, string contents)
        {
            string path = GetPath(fileName);
            WriteAtomically(path, contents);
            return path;
        }

        public static string WriteWithArchive(
            string latestFileName,
            string actor,
            string contents,
            out string archivePath)
        {
#if RWP_WORKSHARING_PAIR_QA
            return WriteWithArchive(latestFileName, actor, contents, false, out archivePath);
#else
            return WriteWithArchiveCore(latestFileName, actor, contents, String.Empty, out archivePath);
#endif
        }

        /// <summary>
        /// Product-only adapter for the first-stage outcome publication.  The
        /// archive is closed before either latest file is replaced, so a reader
        /// cannot observe a latest record whose complete archive is missing.
        /// </summary>
        internal static string WriteWithArchiveAfterArchive(
            string latestFileName,
            string actor,
            string contents,
            out string archivePath)
        {
            string directory = Path.Combine(GetWorkspaceRoot(), "deployment", "generated", "worksharing-history");
            Directory.CreateDirectory(directory);

            string extension = Path.GetExtension(latestFileName);
            string stem = Path.GetFileNameWithoutExtension(latestFileName);
            string timestamp = DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffZ");
            string safeActor = SanitizeFilePart(actor);
            string archiveName = stem + "." + timestamp + "." + safeActor + extension;
            archivePath = Path.Combine(directory, archiveName);
            if (File.Exists(archivePath))
            {
                archivePath = Path.Combine(
                    directory,
                    stem + "." + timestamp + "." + safeActor + "." +
                    Guid.NewGuid().ToString("N").Substring(0, 8) + extension);
            }

            WriteArchiveAtomically(archivePath, contents);
            return WriteLatestAtomically(latestFileName, contents);
        }

#if RWP_WORKSHARING_PAIR_QA
        /// <summary>
        /// When <paramref name="pendingTransaction"/> is set the archive is
        /// written with a PENDING marker and queued for promotion once the
        /// enclosing Revit transaction commits.  Callers that run inside an
        /// updater must use this, because a rolled-back transaction would
        /// otherwise leave an archive claiming work that never happened.
        /// </summary>
        public static string WriteWithArchive(
            string latestFileName,
            string actor,
            string contents,
            bool pendingTransaction,
            out string archivePath)
        {
            string archivedContents = pendingTransaction
                ? TransactionScopedEvidence.PendingLine + Environment.NewLine + contents
                : contents;

            return WriteWithArchiveCore(
                latestFileName,
                actor,
                archivedContents,
                pendingTransaction ? TransactionScopedEvidence.PendingMarker : String.Empty,
                out archivePath);
        }
#endif

        private static string WriteWithArchiveCore(
            string latestFileName,
            string actor,
            string archivedContents,
            string marker,
            out string archivePath)
        {
            string latestPath = Write(latestFileName, archivedContents);
            string directory = Path.Combine(GetWorkspaceRoot(), "deployment", "generated", "worksharing-history");
            Directory.CreateDirectory(directory);

            string extension = Path.GetExtension(latestFileName);
            string stem = Path.GetFileNameWithoutExtension(latestFileName);
            string timestamp = DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffZ");
            string safeActor = SanitizeFilePart(actor);
            string archiveName = stem + "." + timestamp + "." + safeActor + marker + extension;
            archivePath = Path.Combine(directory, archiveName);
            if (File.Exists(archivePath))
            {
                archivePath = Path.Combine(
                    directory,
                    stem + "." + timestamp + "." + safeActor + "." +
                    Guid.NewGuid().ToString("N").Substring(0, 8) + marker + extension);
            }

            File.WriteAllText(archivePath, archivedContents, new UTF8Encoding(false));
#if RWP_WORKSHARING_PAIR_QA
            if (!String.IsNullOrEmpty(marker))
            {
                TransactionScopedEvidence.RegisterPending(archivePath);
            }
#endif

            return latestPath;
        }

        public static string GetPath(string fileName)
        {
            if (String.IsNullOrWhiteSpace(fileName) || Path.GetFileName(fileName) != fileName)
            {
                throw new ArgumentException("An artifact file name without directory components is required.", "fileName");
            }

            string directory = Path.Combine(GetWorkspaceRoot(), "deployment", "generated");
            Directory.CreateDirectory(directory);
            return Path.Combine(directory, fileName);
        }

        private static string GetWorkspaceRoot()
        {
            DirectoryInfo directory = new FileInfo(typeof(Phase1ArtifactWriter).Assembly.Location).Directory;
            while (directory != null)
            {
                string deployment = Path.Combine(directory.FullName, "deployment");
                string seed = Path.Combine(directory.FullName, "tests", "RWP_TextFrame_AnchorTopLeft.rfa");
                if (Directory.Exists(deployment) && File.Exists(seed))
                {
                    return directory.FullName;
                }

                directory = directory.Parent;
            }

            throw new InvalidOperationException(
                "Could not locate the RWP workspace from add-in assembly '" +
                typeof(Phase1ArtifactWriter).Assembly.Location + "'.");
        }

        private static string SanitizeFilePart(string value)
        {
            if (String.IsNullOrWhiteSpace(value))
            {
                return "unknown-user";
            }

            StringBuilder safe = new StringBuilder();
            foreach (char character in value.Trim())
            {
                if ((character >= 'a' && character <= 'z') ||
                    (character >= 'A' && character <= 'Z') ||
                    (character >= '0' && character <= '9') ||
                    character == '-' ||
                    character == '_')
                {
                    safe.Append(character);
                }
                else
                {
                    safe.Append('_');
                }

                if (safe.Length >= 48)
                {
                    break;
                }
            }

            return safe.Length == 0 ? "unknown-user" : safe.ToString();
        }

        private static void WriteAtomically(string path, string contents)
        {
            string directory = Path.GetDirectoryName(path);
            string temporary = Path.Combine(
                directory,
                "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllText(temporary, contents, new UTF8Encoding(false));
                if (File.Exists(path))
                {
                    File.Replace(temporary, path, null);
                }
                else
                {
                    File.Move(temporary, path);
                }
            }
            catch
            {
                if (File.Exists(temporary))
                {
                    File.Delete(temporary);
                }

                throw;
            }
        }

        private static void WriteArchiveAtomically(string path, string contents)
        {
            string directory = Path.GetDirectoryName(path);
            string temporary = Path.Combine(
                directory,
                "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (FileStream stream = new FileStream(
                    temporary,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.Read))
                using (StreamWriter writer = new StreamWriter(stream, new UTF8Encoding(false)))
                {
                    writer.Write(contents);
                    writer.Flush();
                    stream.Flush(true);
                }

                // The new product archive is create-only and becomes visible
                // only after its complete UTF-8 payload is closed.  The old
                // Pair QA archive writer above intentionally remains intact.
                File.Move(temporary, path);
            }
            catch
            {
                if (File.Exists(temporary))
                {
                    File.Delete(temporary);
                }

                throw;
            }
        }
    }
}
