namespace RevitWordImporter.Revit
{
    /// <summary>
    /// Compile-time identity for the product and disposable two-user worksharing builds.
    /// Product mutations pass through WorksharingSafetyGate, which permits six manual operations
    /// on a confirmed local workshared copy and blocks operations it cannot confirm.
    /// </summary>
    internal static class WorksharingBuildInfo
    {
#if RWP_WORKSHARING_PAIR_QA
        public static readonly bool PairQaMutationsEnabled = true;
        public const string Mode = "WORKSHARING PAIR QA";

        /// <summary>
        /// Only the QA application subscribes to DocumentChanged, so only the QA
        /// build may archive updater evidence as PENDING.  Enabling this in a
        /// build without a promoter would leave every production record
        /// permanently marked unconfirmed.
        /// </summary>
        public static readonly bool TransactionOutcomeEvidenceEnabled = true;
#else
        public static readonly bool PairQaMutationsEnabled = false;
        public const string Mode = "PRODUCTION";
        public static readonly bool TransactionOutcomeEvidenceEnabled = false;
#endif

        public const string PairQaWarning =
            "Disposable two-user central-model testing only. Do not use this build with a business model.";
    }
}
