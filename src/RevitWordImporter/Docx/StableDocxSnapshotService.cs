using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace RevitWordImporter.Docx
{
    internal sealed class DocxSourceChangedException : IOException
    {
        public DocxSourceChangedException(string message)
            : base(message)
        {
        }
    }

    /// <summary>
    /// Captures one immutable byte image of a DOCX. Parsing and hashing must
    /// consume these bytes rather than reopening a mutable source path.
    /// </summary>
    public sealed partial class StableDocxSnapshotService
    {
        // Extension point for QA builds; no implementation in the product, so the call is compiled away.
        partial void OnSourceBytesRead();

        public StableDocxSnapshot Capture(string sourcePath)
        {
            return CaptureCore(sourcePath);
        }

        private StableDocxSnapshot CaptureCore(string sourcePath)
        {
            if (String.IsNullOrWhiteSpace(sourcePath))
            {
                throw new ArgumentException("A DOCX source path is required.", "sourcePath");
            }

            string fullPath = Path.GetFullPath(sourcePath);
            FileInfo before = new FileInfo(fullPath);
            if (!before.Exists)
            {
                throw new FileNotFoundException("The selected DOCX file no longer exists.", fullPath);
            }

            byte[] bytes;
            using (FileStream stream = new FileStream(
                fullPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete))
            {
                if (stream.Length > Int32.MaxValue)
                {
                    throw new IOException("The DOCX is too large to capture as one stable snapshot.");
                }

                bytes = new byte[(int)stream.Length];
                int offset = 0;
                while (offset < bytes.Length)
                {
                    int count = stream.Read(bytes, offset, bytes.Length - offset);
                    if (count == 0)
                    {
                        throw new EndOfStreamException("The DOCX ended while RWP was capturing it.");
                    }

                    offset += count;
                }
            }

            OnSourceBytesRead();
            FileInfo after = new FileInfo(fullPath);
            if (!after.Exists || before.Length != after.Length || before.LastWriteTimeUtc != after.LastWriteTimeUtc)
            {
                throw new DocxSourceChangedException("The DOCX changed while RWP was reading it. Save the document, then import it again.");
            }

            return new StableDocxSnapshot(fullPath, bytes, after.LastWriteTimeUtc, ComputeSha256(bytes));
        }

        public static string ComputeSha256(byte[] bytes)
        {
            if (bytes == null)
            {
                throw new ArgumentNullException("bytes");
            }

            using (SHA256 algorithm = SHA256.Create())
            {
                byte[] hash = algorithm.ComputeHash(bytes);
                StringBuilder text = new StringBuilder(hash.Length * 2);
                foreach (byte item in hash)
                {
                    text.Append(item.ToString("x2", CultureInfo.InvariantCulture));
                }

                return text.ToString();
            }
        }
    }

    public sealed class StableDocxSnapshot
    {
        private readonly byte[] _bytes;

        internal StableDocxSnapshot(string sourcePath, byte[] bytes, DateTime lastWriteTimeUtc, string sha256)
        {
            SourcePath = sourcePath;
            _bytes = bytes;
            LastWriteTimeUtc = lastWriteTimeUtc;
            Sha256 = sha256;
        }

        public string SourcePath { get; private set; }
        public long Length { get { return _bytes.LongLength; } }
        public DateTime LastWriteTimeUtc { get; private set; }
        public string Sha256 { get; private set; }

        public Stream OpenRead()
        {
            return new MemoryStream(_bytes, false);
        }
    }
}
