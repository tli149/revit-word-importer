using System;
using RevitWordImporter.Docx;
using RevitWordImporter.Revit;

internal static class Program
{
    private static int Main()
    {
        AssertEqual("1", ListMarkerFormatter.Format(1, "decimal"));
        AssertEqual("07", ListMarkerFormatter.Format(7, "decimalZero"));
        AssertEqual("a", ListMarkerFormatter.Format(1, "lowerLetter"));
        AssertEqual("aa", ListMarkerFormatter.Format(27, "lowerLetter"));
        AssertEqual("AA", ListMarkerFormatter.Format(27, "upperLetter"));
        AssertEqual("iv", ListMarkerFormatter.Format(4, "lowerRoman"));
        AssertEqual("XIV", ListMarkerFormatter.Format(14, "upperRoman"));
        AssertNear(0.5 / 12.0, LayoutUnits.TwipsToFeet(720), "720 twips converts to 0.5 inch in Revit feet");
        AssertNear(-1.0 / 12.0, LayoutUnits.TwipsToFeet(-1440), "negative twips preserve direction");
        Console.WriteLine("ListMarkerFormatter and layout-unit smoke test passed.");
        return 0;
    }

    private static void AssertEqual(string expected, string actual)
    {
        if (!String.Equals(expected, actual, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(String.Format("Expected '{0}', got '{1}'.", expected, actual));
        }
    }

    private static void AssertNear(double expected, double actual, string label)
    {
        if (Math.Abs(expected - actual) > 0.0000001)
        {
            throw new InvalidOperationException(label + ": expected '" + expected + "', got '" + actual + "'.");
        }
    }
}
