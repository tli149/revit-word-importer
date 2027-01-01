using System;

namespace RevitWordImporter.Docx
{
    // QA fixtures change the DOCX between the read and its re-check.
    // The callback creates that timing deterministically.
    public sealed partial class StableDocxSnapshotService
    {
        internal static Action AfterReadForTests;

        public StableDocxSnapshot Capture(string sourcePath, Action afterRead)
        {
            AfterReadForTests = afterRead;
            try
            {
                return Capture(sourcePath);
            }
            finally
            {
                AfterReadForTests = null;
            }
        }

        partial void OnSourceBytesRead()
        {
            if (AfterReadForTests != null)
            {
                AfterReadForTests();
            }
        }
    }
}
