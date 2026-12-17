using Autodesk.AutoCAD.DatabaseServices;

namespace FeatureLineSpotLabels
{
    /// <summary>
    /// Applies a resolved style and the current values to one label. Used when a label is created
    /// and on every sync, so manual formatting changes to a label are replaced by its style.
    /// Never moves the text: its location is handled by the caller.
    /// </summary>
    internal static class SpotLabelStyler
    {
        /// <param name="leader">Open for write.</param>
        /// <param name="style">Null: no style, so only the text is rewritten in the plain format.</param>
        /// <param name="hasMarker">With a marker the leader is hidden; without one it stays visible to show the point.</param>
        public static void Apply(MLeader leader, ResolvedSpotStyle? style, SpotValues values, bool hasMarker)
        {
            if (style != null)
            {
                SpotStyleDefinition d = style.Definition;

                // Set the MLeader style first; the per-label values below then match it exactly.
                leader.MLeaderStyle = style.MLeaderStyleId;
                leader.Layer = style.Layer;
                leader.TextStyleId = style.TextStyleId;
                leader.TextHeight = style.ModelTextHeight;
                leader.TextColor = d.TextColor;
                leader.EnableFrameText = d.ShowBorder;
            }

            // EDU: The MText property hands back a copy, not the text inside the MLeader.
            // Editing the copy changes nothing until it's assigned back (end of this block).
            MText text = leader.MText;
            if (style == null)
            {
                text.Contents = SpotLabelFormatter.Format(values.Elevation);
            }
            else
            {
                SpotStyleDefinition d = style.Definition;
                text.TextStyleId = style.TextStyleId;
                text.TextHeight = style.ModelTextHeight;
                text.Attachment = d.TextAttachment;
                text.Contents = d.Content.Evaluate(values, style.DrawingUnit);
                text.BackgroundFill = d.BackgroundMask;
                if (d.BackgroundMask)
                {
                    text.UseBackgroundColor = true;     // mask with the drawing background color
                    text.BackgroundScaleFactor = 1.25;
                }
            }
            leader.MText = text;

            leader.LeaderLineType = hasMarker ? LeaderType.InVisibleLeader : LeaderType.StraightLeader;
            leader.EnableLanding = !hasMarker;
            leader.EnableDogleg = !hasMarker;
            if (!hasMarker && style != null)
            {
                // Visible leader without a marker: closed filled arrow and landing sized from the text.
                leader.ArrowSymbolId = ObjectId.Null;
                leader.ArrowSize = style.ModelTextHeight;
                leader.DoglegLength = style.ModelTextHeight;
                leader.LandingGap = style.ModelTextHeight * 0.5;
            }
        }
    }
}
