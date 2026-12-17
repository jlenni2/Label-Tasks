using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace FeatureLineSpotLabels
{
    /// <summary>Creates new spot labels: the MLeader, plus its marker when a marker style is set.</summary>
    internal static class SpotLabelFactory
    {
        /// <param name="arrowPoint">The spot, already on the feature line in plan (WCS). The leader's hidden arrowhead and the marker go here.</param>
        /// <param name="textLocation">Where the text goes (WCS).</param>
        /// <param name="values">Elevation, northing and easting at the spot.</param>
        /// <param name="featureLineHandle">Feature line the label is linked to.</param>
        /// <param name="style">Translated label style, or null for the plain format and current MLeader style.</param>
        /// <param name="marker">Resolved marker style, or null for no marker (the leader then stays visible).</param>
        public static ObjectId Create(Database db, Transaction tr, Point3d arrowPoint, Point3d textLocation,
                                      SpotValues values, Handle featureLineHandle,
                                      ResolvedSpotStyle? style, ResolvedMarker? marker)
        {
            DrawingSetup.EnsureLayer(db, tr, SpotLabelSettings.LabelLayer);
            DrawingSetup.EnsureRegApp(db, tr, LabelLink.AppName);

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

            // A leader line with one vertex: that vertex is the arrowhead. With a marker the line is hidden,
            // but the vertex still marks the spot. Sync moves exactly this vertex.
            leader.AddLeaderLine(arrowPoint);

            modelSpace.AppendEntity(leader);
            tr.AddNewlyCreatedDBObject(leader, true);

            // Same code path as Sync, so a new label and a synced label always look identical.
            SpotLabelStyler.Apply(leader, style, values, marker != null);
            KeepTextAt(leader, textLocation);

            var link = new LabelLink(featureLineHandle, style?.Definition.CivilStyleName,
                                     null, marker?.Definition.CivilStyleName);
            // The marker is created after the MLeader is in the database: the marker stores the label's handle.
            Handle? markerHandle = MarkerBuilder.SyncMarker(db, tr, leader, link, marker, arrowPoint);
            (link with { MarkerHandle = markerHandle }).Write(leader);

            return leader.ObjectId;
        }

        /// <summary>Sets the text location (styling can shift it when the MLeader style changes).</summary>
        internal static void KeepTextAt(MLeader leader, Point3d location)
        {
            MText text = leader.MText;
            text.Location = location;
            leader.MText = text;
        }
    }
}
