using Autodesk.AutoCAD.DatabaseServices;

namespace FeatureLineSpotLabels
{
    /// <summary>
    /// Applies a resolved style and the current values to one label. Used when a label is created
    /// and on every sync, so manual formatting changes to a label are replaced by its style.
    /// </summary>
    internal static class SpotLabelStyler
    {
        /// <param name="leader">Open for write.</param>
        /// <param name="style">Null: no style, so only the text is rewritten in the plain format.</param>
        public static void Apply(MLeader leader, ResolvedSpotStyle? style, SpotValues values)
        {
            if (style == null)
            {
                MText plain = leader.MText;
                plain.Contents = SpotLabelFormatter.Format(values.Elevation);
                leader.MText = plain;
                return;
            }

            SpotStyleDefinition d = style.Definition;

            // Set the MLeader style first; the per-label values below then match it exactly.
            leader.MLeaderStyle = style.MLeaderStyleId;
            leader.Layer = style.Layer;

            leader.ArrowSymbolId = style.ArrowId;
            leader.ArrowSize = style.ModelArrowSize;
            leader.LeaderLineColor = d.LeaderColor;
            leader.LeaderLineType = d.SplineLeader ? LeaderType.SplineLeader : LeaderType.StraightLeader;
            leader.DoglegLength = style.ModelTextHeight;
            leader.LandingGap = style.ModelTextHeight * 0.5;

            leader.TextStyleId = style.TextStyleId;
            leader.TextHeight = style.ModelTextHeight;
            leader.TextColor = d.TextColor;
            leader.EnableFrameText = d.ShowBorder;

            // EDU: The MText property hands back a copy, not the text inside the MLeader.
            // Editing the copy changes nothing until it's assigned back (last line below).
            MText text = leader.MText;
            text.TextStyleId = style.TextStyleId;
            text.TextHeight = style.ModelTextHeight;
            text.Contents = d.Content.Evaluate(values, style.DrawingUnit);
            text.BackgroundFill = d.BackgroundMask;
            if (d.BackgroundMask)
            {
                text.UseBackgroundColor = true;     // mask with the drawing background color
                text.BackgroundScaleFactor = 1.25;
            }
            leader.MText = text;
        }
    }
}
