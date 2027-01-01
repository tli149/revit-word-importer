namespace RevitWordImporter.Revit
{
    internal static class FrameContract
    {
        public const string FamilyName = "RWP_TextFrame";
        public const string WidthParameter = "RWP_Width";
        public const string HeightParameter = "RWP_Height";
        public const string FlowOrderParameter = "RWP_FlowOrder";
        public const string LinkIdParameter = "RWP_LinkId";
        public const string FactoryVersionParameter = "RWP_FrameFactoryVersion";
        public const string FactoryVersion = "Phase0c-AnchorTopLeft-2";
        public const double FramePaddingFeet = 1.0 / 96.0; // 1/8 in in paper-space feet.
    }
}
