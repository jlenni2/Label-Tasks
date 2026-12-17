using System.Collections.Generic;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace FeatureLineSpotLabels
{
    /// <summary>One text component of a label style: one line of the label's MText.</summary>
    internal sealed record TextLine(ContentTemplate Content, double HeightPaper, Color Color);

    /// <summary>
    /// A Civil 3D spot elevation label style, translated into what an MText can show.
    /// Plain data: filled by LabelStyleReader, used by SpotTextBuilder.
    /// Sizes are paper sizes (inches or mm); LabelScale converts them to model sizes.
    /// </summary>
    internal sealed class SpotStyleDefinition
    {
        public string CivilStyleName { get; set; } = "";

        /// <summary>Text components top to bottom. The first sets the MText's own height and color.</summary>
        public List<TextLine> Lines { get; } = new();

        public string TextStyleName { get; set; } = "Standard";
        public bool ShowBorder { get; set; }
        public bool BackgroundMask { get; set; }

        /// <summary>Which point of the text sits at its location (e.g. bottom left), from the top text component.</summary>
        public AttachmentPoint TextAttachment { get; set; } = AttachmentPoint.BottomLeft;

        /// <summary>Where the text goes relative to the marker when a label is placed (paper units).</summary>
        public Vector2d DefaultOffsetPaper { get; set; }

        /// <summary>Layer set in the style, or null to use SpotLabelSettings.LabelLayer.</summary>
        public string? Layer { get; set; }

        /// <summary>What didn't carry over, shown to the user once per command.</summary>
        public List<string> Warnings { get; } = new();
    }
}
