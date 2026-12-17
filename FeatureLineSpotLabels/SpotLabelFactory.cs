using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace FeatureLineSpotLabels
{
    /// <summary>Creates new spot label MLeaders.</summary>
    internal static class SpotLabelFactory
    {
        /// <param name="arrowPoint">Arrowhead location, already on the feature line in plan (WCS).</param>
        /// <param name="textLocation">Where the text goes (WCS).</param>
        /// <param name="values">Elevation, northing and easting at the spot.</param>
        /// <param name="featureLineHandle">Feature line the label is linked to.</param>
        /// <param name="style">Translated label style, or null for the plain format and current MLeader style.</param>
        public static ObjectId Create(Database db, Transaction tr, Point3d arrowPoint, Point3d textLocation,
                                      SpotValues values, Handle featureLineHandle, ResolvedSpotStyle? style)
        {
            DrawingSetup.EnsureLayer(db, tr, SpotLabelSettings.LabelLayer);
            LabelLink.EnsureRegApp(db, tr);

            var modelSpace = (BlockTableRecord)tr.GetObject(
                SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);

            var leader = new MLeader();
            // EDU: SetDatabaseDefaults applies the drawing's current settings, including the current
            // MLeader style (CMLEADERSTYLE). With a label style chosen, SpotLabelStyler overrides it below.
            leader.SetDatabaseDefaults(db);
            leader.Layer = SpotLabelSettings.LabelLayer;
            leader.ContentType = ContentType.MTextContent;

            var text = new MText();
            text.SetDatabaseDefaults(db);
            // Take the text style and height from the MLeader style instead of the TEXTSIZE default.
            text.TextStyleId = leader.TextStyleId;
            text.TextHeight = leader.TextHeight;
            text.Location = textLocation;
            leader.MText = text;

            // A leader line with one vertex: that vertex is the arrowhead, and the line runs from it
            // to the landing. Sync moves exactly this vertex.
            leader.AddLeaderLine(arrowPoint);

            modelSpace.AppendEntity(leader);
            tr.AddNewlyCreatedDBObject(leader, true);

            // XData is written after the MLeader is in the database, so its app name can be checked there.
            LabelLink.Write(leader, featureLineHandle, style?.Definition.CivilStyleName);

            // Same code path as Sync, so a new label and a synced label always look identical.
            SpotLabelStyler.Apply(leader, style, values);

            return leader.ObjectId;
        }
    }
}
