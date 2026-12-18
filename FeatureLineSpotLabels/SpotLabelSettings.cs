namespace FeatureLineSpotLabels
{
    // EDU: A static class holds shared values and can't be instantiated (no "new SpotLabelSettings()").
    // Phase 2 replaces the text-related values here with ones translated from a Civil 3D label style.
    internal static class SpotLabelSettings
    {
        /// <summary>Layer new labels are placed on. Created if missing.</summary>
        public const string LabelLayer = "C-ANNO-FLSPOT";

        /// <summary>Decimal places shown in the label.</summary>
        public const int Precision = 2;

        public const string Prefix = "";
        public const string Suffix = "";

        /// <summary>Plotted text height (inches or mm) for labels without a label style.</summary>
        public const double PlainTextHeightPaper = 0.08;

        /// <summary>
        /// Two feature lines closer to a label than this to each other (plan distance, drawing units) count as
        /// a tie, and the label stays on the line it was on. Matters where lines touch, e.g. a TC line meeting an FL line.
        /// </summary>
        public const double TieTolerance = 0.01;
    }
}
