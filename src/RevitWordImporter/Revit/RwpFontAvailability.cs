using System;
using System.Collections.Generic;
using System.Drawing.Text;
using System.Linq;

namespace RevitWordImporter.Revit
{
    internal static class RwpFontAvailability
    {
        public static IList<string> GetInstalledFonts(out bool succeeded)
        {
            try
            {
                InstalledFontCollection fonts = new InstalledFontCollection();
                succeeded = true;
                return fonts.Families.Select(item => item.Name).OrderBy(item => item, StringComparer.OrdinalIgnoreCase).ToList();
            }
            catch
            {
                // Windows may fail to enumerate fonts; the caller then falls back to Revit's own validation.
                succeeded = false;
                return new List<string>();
            }
        }

        /// <summary>
        /// A missing typeface changes wrapping, so do not silently accept a
        /// Revit substitution when saving a reusable RWP preset.
        /// </summary>
        public static bool IsInstalled(string fontName)
        {
            if (String.IsNullOrWhiteSpace(fontName))
            {
                return false;
            }

            bool succeeded;
            IList<string> fonts = GetInstalledFonts(out succeeded);
            // Revit remains the final validator when Windows cannot enumerate fonts.
            return !succeeded || fonts.Any(item => String.Equals(item, fontName.Trim(), StringComparison.OrdinalIgnoreCase));
        }
    }
}
