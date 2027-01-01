using System;

namespace RevitWordImporter.Revit
{
    // QA fixtures make a named evidence file fail after the model change commits.
    // This verifies that the reported outcome preserves that committed change.
    internal static partial class Phase1ArtifactWriter
    {
        internal static Action<string> WriteFault { get; set; }

        static partial void OnBeforeWrite(string fileName)
        {
            if (WriteFault != null)
            {
                WriteFault(fileName);
            }
        }
    }
}
