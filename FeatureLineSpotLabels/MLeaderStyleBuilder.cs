using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

namespace FeatureLineSpotLabels
{
    /// <summary>
    /// Creates or updates a real AutoCAD MLeader style ("FLSpot - [Civil style name]") from a definition,
    /// so the labels also look right to AutoCAD's own tools, and finds arrowhead blocks.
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

            style.ArrowSymbolId = resolved.ArrowId;
            style.ArrowSize = resolved.ModelArrowSize;
            style.LeaderLineColor = d.LeaderColor;
            style.LeaderLineType = d.SplineLeader ? LeaderType.SplineLeader : LeaderType.StraightLeader;
            style.MaxLeaderSegmentsPoints = 2;   // one straight segment, matching a spot label leader

            // Civil 3D has no exact equivalent; sized from the text so it looks right at any scale.
            style.EnableLanding = true;
            style.EnableDogleg = true;
            style.DoglegLength = resolved.ModelTextHeight;
            style.LandingGap = resolved.ModelTextHeight * 0.5;
        }

        // Civil 3D arrowhead names (spaces removed, lowercase) to AutoCAD's built-in arrow block names.
        // "" means the default closed filled arrow, which has no block (ObjectId.Null).
        private static readonly Dictionary<string, string> ArrowBlocks = new()
        {
            ["closedfilled"] = "",
            ["closed"] = "_CLOSED",
            ["closedblank"] = "_CLOSEDBLANK",
            ["dot"] = "_DOT",
            ["dotsmall"] = "_DOTSMALL",
            ["dotblank"] = "_DOTBLANK",
            ["open"] = "_OPEN",
            ["open30"] = "_OPEN30",
            ["rightangle"] = "_OPEN90",
            ["architecturaltick"] = "_ARCHTICK",
            ["oblique"] = "_OBLIQUE",
            ["none"] = "_NONE",
            ["boxfilled"] = "_BOXFILLED",
            ["boxblank"] = "_BOXBLANK",
            ["datumtrianglefilled"] = "_DATUMFILLED",
            ["datumtriangle"] = "_DATUMBLANK",
            ["integral"] = "_INTEGRAL",
            ["originindicator"] = "_ORIGIN",
            ["originindicator2"] = "_ORIGIN2",
            ["small"] = "_SMALL",
        };

        /// <summary>Arrow block for a Civil 3D arrowhead name. Unknown names fall back to closed filled.</summary>
        public static ObjectId ArrowBlockFor(Database db, string civilArrowName, List<string> warnings)
        {
            string key = civilArrowName.Replace(" ", "").ToLowerInvariant();

            string blockName;
            if (key.Length == 0)
                blockName = "";
            else if (ArrowBlocks.TryGetValue(key, out string? mapped))
                blockName = mapped;
            else if (!FindBlock(db, civilArrowName).IsNull)
                blockName = civilArrowName;   // already a block name (custom arrow)
            else
            {
                warnings.Add($"Arrowhead \"{civilArrowName}\" not recognized; using closed filled.");
                blockName = "";
            }

            if (blockName.Length == 0)
                return ObjectId.Null;

            ObjectId id = FindBlock(db, blockName);
            if (id.IsNull)
            {
                // EDU: AutoCAD creates its built-in arrow blocks on demand. Setting DIMBLK is the usual way
                // to make it create one; the old value is restored right after.
                string old = (string)AcApp.GetSystemVariable("DIMBLK");
                AcApp.SetSystemVariable("DIMBLK", blockName);
                AcApp.SetSystemVariable("DIMBLK", old.Length == 0 ? "." : old);   // "." resets to closed filled
                id = FindBlock(db, blockName);
            }
            return id;
        }

        private static ObjectId FindBlock(Database db, string name)
        {
            // EDU: A normal Transaction keeps everything it opened open until Commit. An OpenCloseTransaction
            // closes its objects when disposed. Here that matters: the block table must be closed so AutoCAD
            // can add the arrow block when DIMBLK is set, while the command's main transaction is still running.
            using Transaction lookup = db.TransactionManager.StartOpenCloseTransaction();
            var blocks = (BlockTable)lookup.GetObject(db.BlockTableId, OpenMode.ForRead);
            return blocks.Has(name) ? blocks[name] : ObjectId.Null;
        }
    }
}
