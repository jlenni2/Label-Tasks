using System;
using System.Globalization;

namespace FeatureLineSpotLabels
{
    /// <summary>Turns an elevation into label text. No drawing access, so it's easy to change and test.</summary>
    internal static class SpotLabelFormatter
    {
        public static string Format(double elevation)
        {
            // EDU: Math.Round defaults to "banker's rounding" (2.125 -> 2.12). AwayFromZero gives the
            // rounding engineers expect (2.125 -> 2.13), which is also Civil 3D's default "round normal".
            double rounded = Math.Round(elevation, SpotLabelSettings.Precision, MidpointRounding.AwayFromZero);

            // EDU: InvariantCulture forces "." as the decimal separator no matter the Windows region setting.
            string number = rounded.ToString("F" + SpotLabelSettings.Precision, CultureInfo.InvariantCulture);

            return SpotLabelSettings.Prefix + number + SpotLabelSettings.Suffix;
        }
    }
}
