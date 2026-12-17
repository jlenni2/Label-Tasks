using System.Collections.Generic;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace FeatureLineSpotLabels
{
    /// <summary>A marker definition plus its block and model size at the current scale.</summary>
    internal sealed class ResolvedMarker
    {
        public required MarkerDefinition Definition { get; init; }
        public required ObjectId BlockId { get; init; }
        public required double ModelSize { get; init; }
    }

    /// <summary>Builds marker blocks and creates/updates marker block references.</summary>
    internal static class MarkerBuilder
    {
        /// <summary>
        /// The block a marker style is drawn with. Custom markers get a generated block,
        /// "FLSpot Marker - [style]", drawn at size 1 around its origin; references scale it to size.
        /// Block markers use the style's own block.
        /// </summary>
        public static ObjectId EnsureBlock(Database db, Transaction tr, MarkerDefinition definition, List<string> messages)
        {
            var blocks = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);

            if (definition.Shape == MarkerShape.Block)
            {
                if (definition.BlockName != null && blocks.Has(definition.BlockName))
                    return blocks[definition.BlockName];
                messages.Add($"Marker block \"{definition.BlockName}\" not found; drawing an X instead.");
                definition.Shape = MarkerShape.X;
            }

            string name = SymbolUtilityServices.RepairSymbolName("FLSpot Marker - " + definition.CivilStyleName, false);
            BlockTableRecord block;
            if (blocks.Has(name))
            {
                block = (BlockTableRecord)tr.GetObject(blocks[name], OpenMode.ForWrite);

                // Rebuild the contents so edits to the marker style show up. Ids are collected first:
                // erasing while iterating the same collection is a classic source of bugs.
                var old = new List<ObjectId>();
                foreach (ObjectId id in block)
                    old.Add(id);
                foreach (ObjectId id in old)
                    tr.GetObject(id, OpenMode.ForWrite).Erase();
            }
            else
            {
                block = new BlockTableRecord { Name = name, Origin = Point3d.Origin };
                blocks.UpgradeOpen();
                blocks.Add(block);
                tr.AddNewlyCreatedDBObject(block, true);
            }

            foreach (Entity entity in Geometry(definition))
            {
                // EDU: Geometry inside a block on layer 0 with color/linetype ByBlock takes on the block
                // reference's layer and color. That's how one marker block can appear in different colors.
                entity.Layer = "0";
                entity.Color = Color.FromColorIndex(ColorMethod.ByBlock, 0);
                entity.Linetype = "ByBlock";
                block.AppendEntity(entity);
                tr.AddNewlyCreatedDBObject(entity, true);
            }
            return block.ObjectId;
        }

        /// <summary>Marker geometry at size 1 (a 1 x 1 box), centered on the origin.</summary>
        // EDU: "yield return" makes this an iterator: it hands back one item at a time to the foreach
        // that consumes it, without building a list first.
        private static IEnumerable<Entity> Geometry(MarkerDefinition d)
        {
            const double h = 0.5;
            switch (d.Shape)
            {
                case MarkerShape.Plus:
                    yield return new Line(new Point3d(-h, 0, 0), new Point3d(h, 0, 0));
                    yield return new Line(new Point3d(0, -h, 0), new Point3d(0, h, 0));
                    break;
                case MarkerShape.X:
                    yield return new Line(new Point3d(-h, -h, 0), new Point3d(h, h, 0));
                    yield return new Line(new Point3d(-h, h, 0), new Point3d(h, -h, 0));
                    break;
                case MarkerShape.VerticalLine:
                    yield return new Line(new Point3d(0, -h, 0), new Point3d(0, h, 0));
                    break;
                case MarkerShape.Dot:
                    // A filled dot is a closed polyline of two half-circle arcs (bulge 1) with a width
                    // equal to its own diameter, the same trick AutoCAD's DONUT command uses.
                    const double dotDiameter = 0.2;
                    var dot = new Polyline();
                    dot.AddVertexAt(0, new Point2d(-dotDiameter / 4, 0), 1, dotDiameter / 2, dotDiameter / 2);
                    dot.AddVertexAt(1, new Point2d(dotDiameter / 4, 0), 1, dotDiameter / 2, dotDiameter / 2);
                    dot.Closed = true;
                    yield return dot;
                    break;
                case MarkerShape.AutoCADPoint:
                    yield return new DBPoint(Point3d.Origin);
                    break;
            }

            if (d.Circle)
                yield return new Circle(Point3d.Origin, Vector3d.ZAxis, h);
            if (d.Square)
            {
                var square = new Polyline();
                square.AddVertexAt(0, new Point2d(-h, -h), 0, 0, 0);
                square.AddVertexAt(1, new Point2d(h, -h), 0, 0, 0);
                square.AddVertexAt(2, new Point2d(h, h), 0, 0, 0);
                square.AddVertexAt(3, new Point2d(-h, h), 0, 0, 0);
                square.Closed = true;
                yield return square;
            }
        }

        /// <summary>Creates a marker block reference at the spot. Its XData is written by the caller.</summary>
        public static BlockReference Create(Database db, Transaction tr, Point3d spot, ResolvedMarker marker, string layer)
        {
            var modelSpace = (BlockTableRecord)tr.GetObject(
                SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
            var reference = new BlockReference(spot, marker.BlockId);
            reference.SetDatabaseDefaults(db);
            reference.Layer = layer;
            modelSpace.AppendEntity(reference);
            tr.AddNewlyCreatedDBObject(reference, true);
            Update(reference, marker);
            return reference;
        }

        /// <summary>
        /// Applies the marker style: block, size, color. Never touches position, rotation or layer,
        /// so ROTATE and layer changes made by hand survive a sync.
        /// </summary>
        public static void Update(BlockReference reference, ResolvedMarker marker)
        {
            reference.BlockTableRecord = marker.BlockId;
            reference.ScaleFactors = new Scale3d(marker.ModelSize);
            reference.Color = marker.Definition.Color;
        }
    }
}
