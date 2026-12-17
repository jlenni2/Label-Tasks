using Autodesk.AutoCAD.DatabaseServices;

namespace FeatureLineSpotLabels
{
    /// <summary>
    /// Creates or updates a real AutoCAD MLeader style ("FLSpot - [Civil style name]") from a definition,
    /// so the labels also look right to AutoCAD's own tools.
    /// </summary>
    internal static class MLeaderStyleBuilder
    {
        public static string StyleNameFor(string civilStyleName) =>
            // EDU: RepairSymbolName replaces characters AutoCAD doesn't allow in names (e.g. < > / \ " : ; ? * | , = `).
            SymbolUtilityServices.RepairSymbolName("FLSpot - " + civilStyleName, false);

        public static ObjectId Ensure(Database db, Transaction tr, ResolvedSpotStyle resolved)
        {
            string name = StyleNameFor(resolved.Definition.CivilStyleName);
            var dictionary = (DBDictionary)tr.GetObject(db.MLeaderStyleDictionaryId, OpenMode.ForRead);

            if (dictionary.Contains(name))
            {
                var existing = (MLeaderStyle)tr.GetObject(dictionary.GetAt(name), OpenMode.ForWrite);
                Configure(existing, resolved);
                return existing.ObjectId;
            }

            var style = new MLeaderStyle();
            Configure(style, resolved);
            // EDU: MLeader styles live in a dictionary, not a symbol table like layers, so they're added
            // with PostMLeaderStyleToDb instead of table.Add.
            ObjectId id = style.PostMLeaderStyleToDb(db, name);
            tr.AddNewlyCreatedDBObject(style, true);
            return id;
        }

        private static void Configure(MLeaderStyle style, ResolvedSpotStyle resolved)
        {
            SpotStyleDefinition d = resolved.Definition;
            style.ContentType = ContentType.MTextContent;
            style.TextStyleId = resolved.TextStyleId;
            style.TextHeight = resolved.ModelTextHeight;
            style.TextColor = d.TextColor;
            style.EnableFrameText = d.ShowBorder;

            // Spot labels show a marker at the point instead of a leader. The leader still exists
            // (its hidden arrowhead point is what Sync keeps on the feature line), it just isn't drawn.
            style.LeaderLineType = LeaderType.InVisibleLeader;
            style.EnableLanding = false;
            style.EnableDogleg = false;
            style.MaxLeaderSegmentsPoints = 2;
        }
    }
}
