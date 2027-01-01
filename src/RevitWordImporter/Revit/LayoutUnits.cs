namespace RevitWordImporter.Revit
{
    /// <summary>Word stores paragraph indents in twips; Revit's API uses feet.</summary>
    internal static class LayoutUnits
    {
        private const double TwipsPerFoot = 17280.0;

        public static double TwipsToFeet(int twips)
        {
            return twips / TwipsPerFoot;
        }
    }
}
