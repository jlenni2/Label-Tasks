using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace FeatureLineSpotLabels
{
    /// <summary>Creates a new spot label: a marker on the spot and an MText at the style's offset.</summary>
    internal static class SpotLabelFactory
    {
        /// <param name="spot">On the feature line in plan (WCS). The marker's insertion point.</param>
        /// <param name="values">Elevation, northing and easting at the spot.</param>
        /// <param name="featureLineHandle">Feature line the label is linked to.</param>
        public static void Create(Database db, Transaction tr, Point3d spot, SpotValues values, Handle featureLineHandle,
                                  ResolvedSpotStyle style, ResolvedMarker marker)
        {
            DrawingSetup.EnsureLayer(db, tr, style.Layer);
            DrawingSetup.EnsureRegApp(db, tr, LabelLink.AppName);
            double scale = LabelScale.ModelPerPaper(db);

            BlockReference markerRef = MarkerBuilder.Create(db, tr, spot, marker, style.Layer);
            MText text = SpotTextBuilder.Create(db, tr, markerRef, style, values, scale, spot + style.DefaultOffset(scale));

            (int numberIndex, int numberCount) = SpotTextBuilder.LocateElevation(style, values);
            var link = new LabelLink(featureLineHandle,
                                     style.IsPlain ? null : style.Definition.CivilStyleName,
                                     marker.Definition.CivilStyleName,
                                     scale,
                                     text.Handle,
                                     numberIndex,
                                     numberCount);
            link.Write(markerRef);
        }
    }
}
