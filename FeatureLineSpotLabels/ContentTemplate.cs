using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace FeatureLineSpotLabels
{
    /// <summary>The values a spot label can show.</summary>
    internal readonly record struct SpotValues(double Elevation, double Northing, double Easting);

    internal enum SpotProperty { Unsupported, Elevation, Northing, Easting }
    internal enum RoundingMode { Normal, Up, Truncate }

    /// <summary>How one field is formatted, parsed from the flags in a Civil 3D field code.</summary>
    internal sealed record FieldFormat(int Precision, RoundingMode Rounding, char DecimalSeparator, LinearUnit? Unit);

    /// <summary>
    /// A label style's text contents, parsed once into literal text and fields, then filled in per label.
    /// </summary>
    /// <remarks>
    /// Civil 3D contents look like:  EL=&lt;[Surface Elevation(Uft|P2|RN|AP|GC|UN|SN|OF)]&gt;
    /// Supported flags: U (unit: ft or m), P (precision), R (rounding: N normal, U up, T truncate),
    /// A (decimal character: P period, C comma). Other flags (digit grouping, sign, output) are ignored.
    /// VERIFY the flag meanings against a real style; they're from memory of the format, not documentation.
    /// </remarks>
    internal sealed class ContentTemplate
    {
        // EDU: A regex (regular expression) describes a text pattern. This one matches <[Name(flags)]>,
        // capturing the name and the flags as named groups so the code can read them by name.
        private static readonly Regex FieldPattern =
            new(@"<\[(?<name>[^\(\]]+?)(\((?<flags>[^\)]*)\))?\]>", RegexOptions.Compiled);

        // EDU: A Dictionary maps keys to values with fast lookup. The comparer makes the keys case-insensitive.
        private static readonly Dictionary<string, SpotProperty> KnownFields = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Surface Elevation"] = SpotProperty.Elevation,
            ["Elevation"] = SpotProperty.Elevation,
            ["Northing"] = SpotProperty.Northing,
            ["Easting"] = SpotProperty.Easting,
        };

        // EDU: "abstract record" + derived records is a simple way to say "a part is either literal text
        // or a field". Evaluate uses a type switch to handle each kind.
        private abstract record Part;
        private sealed record LiteralPart(string Text) : Part;
        private sealed record FieldPart(SpotProperty Property, string Name, FieldFormat Format) : Part;

        private readonly List<Part> _parts;

        /// <summary>Field names in the template this tool can't fill in. They show as "?Name?" in the label.</summary>
        public IReadOnlyList<string> UnsupportedFields { get; }

        private ContentTemplate(List<Part> parts, List<string> unsupported)
        {
            _parts = parts;
            UnsupportedFields = unsupported;
        }

        /// <summary>Template used when a style has no visible text: just the elevation, 2 decimals.</summary>
        public static ContentTemplate Default => Parse("<[Surface Elevation(P2|RN|AP)]>");

        public static ContentTemplate Parse(string raw)
        {
            var parts = new List<Part>();
            var unsupported = new List<string>();
            int position = 0;

            foreach (Match match in FieldPattern.Matches(raw))
            {
                if (match.Index > position)
                    parts.Add(new LiteralPart(raw.Substring(position, match.Index - position)));

                string name = match.Groups["name"].Value.Trim();
                // EDU: TryGetValue returns false instead of throwing when the key is missing.
                if (!KnownFields.TryGetValue(name, out SpotProperty property))
                {
                    property = SpotProperty.Unsupported;
                    unsupported.Add(name);
                }
                parts.Add(new FieldPart(property, name, ParseFlags(match.Groups["flags"].Value)));
                position = match.Index + match.Length;
            }

            if (position < raw.Length)
                parts.Add(new LiteralPart(raw.Substring(position)));

            return new ContentTemplate(parts, unsupported);
        }

        public string Evaluate(SpotValues values, LinearUnit drawingUnit)
        {
            // EDU: StringBuilder appends without creating a new string each time, unlike "+" in a loop.
            var text = new StringBuilder();
            foreach (Part part in _parts)
            {
                switch (part)
                {
                    case LiteralPart literal:
                        text.Append(literal.Text);
                        break;
                    case FieldPart { Property: SpotProperty.Unsupported } field:
                        text.Append('?').Append(field.Name).Append('?');
                        break;
                    case FieldPart field:
                        double value = field.Property switch
                        {
                            SpotProperty.Elevation => values.Elevation,
                            SpotProperty.Northing => values.Northing,
                            _ => values.Easting
                        };
                        text.Append(FormatNumber(ConvertUnit(value, drawingUnit, field.Format.Unit), field.Format));
                        break;
                }
            }
            return text.ToString();
        }

        private static FieldFormat ParseFlags(string flags)
        {
            int precision = 2;
            var rounding = RoundingMode.Normal;
            char separator = '.';
            LinearUnit? unit = null;

            foreach (string flag in flags.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                switch (flag[0])
                {
                    case 'P' when int.TryParse(flag.AsSpan(1), out int p):
                        precision = Math.Clamp(p, 0, 8);
                        break;
                    case 'R':
                        rounding = flag == "RU" ? RoundingMode.Up : flag == "RT" ? RoundingMode.Truncate : RoundingMode.Normal;
                        break;
                    case 'A':
                        separator = flag == "AC" ? ',' : '.';
                        break;
                    case 'U' when flag.Length > 1:
                        string u = flag.Substring(1).ToLowerInvariant();
                        unit = u is "ft" or "foot" or "feet" ? LinearUnit.Feet
                             : u is "m" or "meter" or "meters" ? LinearUnit.Meters
                             : null;   // other units: no conversion
                        break;
                }
            }
            return new FieldFormat(precision, rounding, separator, unit);
        }

        private static double ConvertUnit(double value, LinearUnit drawingUnit, LinearUnit? labelUnit)
        {
            const double MetersPerFoot = 0.3048;
            if (labelUnit == LinearUnit.Meters && drawingUnit == LinearUnit.Feet) return value * MetersPerFoot;
            if (labelUnit == LinearUnit.Feet && drawingUnit == LinearUnit.Meters) return value / MetersPerFoot;
            return value;
        }

        private static string FormatNumber(double value, FieldFormat format)
        {
            double factor = Math.Pow(10, format.Precision);
            double rounded = format.Rounding switch
            {
                RoundingMode.Up => Math.Ceiling(value * factor) / factor,
                RoundingMode.Truncate => Math.Truncate(value * factor) / factor,
                _ => Math.Round(value, format.Precision, MidpointRounding.AwayFromZero)
            };

            string text = rounded.ToString("F" + format.Precision, CultureInfo.InvariantCulture);
            return format.DecimalSeparator == '.' ? text : text.Replace('.', format.DecimalSeparator);
        }
    }
}
