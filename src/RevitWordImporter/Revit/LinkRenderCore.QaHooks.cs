using System;

namespace RevitWordImporter.Revit
{
    // QA fixtures make one link's source read fail deterministically.
    // This keeps the failure scoped to the selected source.
    internal sealed partial class LinkRenderCore
    {
        internal static Action<string> SourceReadFault { get; set; }

        static partial void OnBeforeSourceRead(string sourcePath)
        {
            Action<string> fault = SourceReadFault;
            if (fault != null)
            {
                fault(sourcePath);
            }
        }
    }
}
