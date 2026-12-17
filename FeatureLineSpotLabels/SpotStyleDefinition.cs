using System.Collections.Generic;
using Autodesk.AutoCAD.Colors;

namespace FeatureLineSpotLabels
{
    /// <summary>
    /// A Civil 3D spot elevation label style, translated into what an MLeader can show.
    /// Plain data: filled by LabelStyleReader, used by MLeaderStyleBuilder and SpotLabelStyler.
    /// Sizes are paper sizes (inches or mm); LabelScale converts them to model sizes.
    /// </summary>
    internal sealed class SpotStyleDefinition
    {
        public string CivilStyleName { get; set; } = "";

        // Text
        public ContentTemplate Content { get; set; } = ContentTemplate.Default;
        public string TextStyleName { get; set; } = "Standard";
        public double TextHeightPaper { get; set; } = 0.1;
        public Color TextColor { get; set; } = Color.FromColorIndex(ColorMethod.ByLayer, 256);
        public bool ShowBorder { get; set; }
        public bool BackgroundMask { get; set; }

        // Leader
        /// <summary>Civil 3D arrowhead name, e.g. "Closed Filled" or "Dot".</summary>
        public string ArrowHeadName { get; set; } = "";
        public double ArrowSizePaper { get; set; } = 0.1;
        public Color LeaderColor { get; set; } = Color.FromColorIndex(ColorMethod.ByLayer, 256);
        public bool SplineLeader { get; set; }

        /// <summary>Layer set in the style, or null to use SpotLabelSettings.LabelLayer.</summary>
        public string? Layer { get; set; }

        /// <summary>What didn't carry over, shown to the user once per command.</summary>
        public List<string> Warnings { get; } = new();
    }
}
