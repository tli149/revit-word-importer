using System;

namespace RevitWordImporter.Revit
{
    internal static partial class LinkLifecycleService
    {
        internal static string InjectFailureStage { get; set; }
        internal static Action<string> SourceReadFault { get; set; }

        // QA fixtures prove that lifecycle operations roll back atomically.
        static partial void OnMutationApplied(string stage)
        {
            if (String.Equals(InjectFailureStage, stage, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Injected Phase 5 lifecycle failure at " + stage + ".");
            }
        }

        // QA fixtures prove that missing or changing sources stop an operation before its transaction.
        static partial void OnBeforeSourceRead(string sourcePath)
        {
            if (SourceReadFault != null)
            {
                SourceReadFault(sourcePath);
            }
        }
    }
}
