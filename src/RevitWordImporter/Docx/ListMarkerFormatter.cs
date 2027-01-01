using System;
using System.Text;

namespace RevitWordImporter.Docx
{
    internal static class ListMarkerFormatter
    {
        public static string Format(int value, string numberingFormat)
        {
            switch (numberingFormat)
            {
                case "decimalZero":
                    return value.ToString("D2");
                case "lowerLetter":
                    return ToLetters(value, false);
                case "upperLetter":
                    return ToLetters(value, true);
                case "lowerRoman":
                    return ToRoman(value).ToLowerInvariant();
                case "upperRoman":
                    return ToRoman(value);
                default:
                    return value.ToString();
            }
        }

        private static string ToLetters(int value, bool upperCase)
        {
            if (value <= 0)
            {
                return value.ToString();
            }

            StringBuilder output = new StringBuilder();
            int remaining = value;
            while (remaining > 0)
            {
                remaining--;
                output.Insert(0, (char)('A' + (remaining % 26)));
                remaining /= 26;
            }

            return upperCase ? output.ToString() : output.ToString().ToLowerInvariant();
        }

        private static string ToRoman(int value)
        {
            if (value <= 0 || value > 3999)
            {
                return value.ToString();
            }

            int[] values = { 1000, 900, 500, 400, 100, 90, 50, 40, 10, 9, 5, 4, 1 };
            string[] symbols = { "M", "CM", "D", "CD", "C", "XC", "L", "XL", "X", "IX", "V", "IV", "I" };
            StringBuilder output = new StringBuilder();
            int remaining = value;
            for (int i = 0; i < values.Length; i++)
            {
                while (remaining >= values[i])
                {
                    output.Append(symbols[i]);
                    remaining -= values[i];
                }
            }

            return output.ToString();
        }
    }
}
