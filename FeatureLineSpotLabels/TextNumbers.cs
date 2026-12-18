using System;
using System.Collections.Generic;
using System.Globalization;

namespace FeatureLineSpotLabels
{
    /// <summary>One number found in an MText's contents: where it is in the raw contents string, and its text.</summary>
    internal readonly record struct TextNumber(int Start, int Length, string Text)
    {
        /// <summary>Digits after the decimal point; a replacement keeps the same precision.</summary>
        public int Decimals => Text.Contains('.') ? Text.Length - Text.IndexOf('.') - 1 : 0;
    }

    /// <summary>
    /// Finds the numbers a reader would see in MText contents, and replaces one of them. Everything else in
    /// the contents (formatting codes, other text, line breaks) is left exactly as it was.
    /// </summary>
    /// <remarks>
    /// MText contents mix visible text with formatting codes, e.g. {\H1.6;\C1;EL=101.25}\PTC.
    /// The 1.6 and 1 there are code arguments, not numbers on the label, so codes are skipped while scanning.
    /// A number is digits with an optional decimal point and digits, and a "-" right before it.
    /// Comma decimals (101,25) aren't recognized: "101" and "25" would be found as two numbers.
    /// </remarks>
    internal static class TextNumbers
    {
        public static List<TextNumber> Find(string contents)
        {
            var numbers = new List<TextNumber>();
            int i = 0;
            while (i < contents.Length)
            {
                char c = contents[i];

                if (c == '\\' && i + 1 < contents.Length)
                {
                    i += CodeLength(contents, i);   // a formatting code or an escaped character: not part of a number
                    continue;
                }
                if (c == '{' || c == '}')
                {
                    i++;
                    continue;
                }
                if (c == '%' && i + 2 < contents.Length && contents[i + 1] == '%')
                {
                    // %%d (degree), %%c, %%p, or %%nnn (character by number): symbols, not numbers.
                    i += char.IsDigit(contents[i + 2]) ? Math.Min(5, contents.Length - i) : 3;
                    continue;
                }

                bool negative = c == '-' && i + 1 < contents.Length && char.IsDigit(contents[i + 1])
                                && (i == 0 || !char.IsLetterOrDigit(contents[i - 1]));
                if (char.IsDigit(c) || negative)
                {
                    int start = i;
                    i++;
                    while (i < contents.Length && char.IsDigit(contents[i]))
                        i++;
                    if (i + 1 < contents.Length && contents[i] == '.' && char.IsDigit(contents[i + 1]))
                    {
                        i++;
                        while (i < contents.Length && char.IsDigit(contents[i]))
                            i++;
                    }
                    numbers.Add(new TextNumber(start, i - start, contents.Substring(start, i - start)));
                    continue;
                }
                i++;
            }
            return numbers;
        }

        /// <summary>Contents with one number replaced by the elevation, at that number's precision.</summary>
        public static string Replace(string contents, TextNumber number, double elevation)
        {
            int decimals = number.Decimals;
            // EDU: AwayFromZero rounds 0.125 to 0.13, the way people round by hand. .NET's default
            // ("banker's rounding") would give 0.12. InvariantCulture always writes "." as the decimal point.
            string value = Math.Round(elevation, decimals, MidpointRounding.AwayFromZero)
                               .ToString("F" + decimals, CultureInfo.InvariantCulture);
            // EDU: Strings can't be changed in place in C#; Substring and "+" build a new string.
            return contents.Substring(0, number.Start) + value + contents.Substring(number.Start + number.Length);
        }

        /// <summary>How many characters the code starting at a backslash takes up.</summary>
        private static int CodeLength(string contents, int at)
        {
            char code = contents[at + 1];
            switch (code)
            {
                // \\ \{ \} are escaped literal characters; \P new paragraph, \N column break, \~ non-breaking space;
                // \L \l \O \o \K \k turn underline, overline and strike-through on and off.
                case '\\': case '{': case '}': case 'P': case 'N': case '~':
                case 'L': case 'l': case 'O': case 'o': case 'K': case 'k':
                    return 2;
                case 'U' when at + 2 < contents.Length && contents[at + 2] == '+':
                    return Math.Min(7, contents.Length - at);   // \U+00B0: a character by its Unicode number
                default:
                    // \H1.6; \C1; \fArial|b0; \S1/2; and the rest take arguments up to a ";".
                    int end = contents.IndexOf(';', at);
                    return end < 0 ? contents.Length - at : end - at + 1;
            }
        }
    }
}
