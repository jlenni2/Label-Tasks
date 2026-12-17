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
        /// How far (plan distance, drawing units) Sync looks for a feature line when a label
        /// should be linked to a different one, e.g. a copy placed near another feature line.
        /// </summary>
        public const double SearchRadius = 5.0;

        /// <summary>
        /// Another feature line must be closer than the linked one by more than this before Sync relinks.
        /// Keeps a label on its own line when two lines touch (e.g. where a TC line meets an FL line).
        /// </summary>
        public const double RelinkTolerance = 0.01;
    }
}
