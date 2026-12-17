using System.Collections.Generic;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;

namespace FeatureLineSpotLabels
{
    /// <summary>A marker definition plus its block and model size at the current scale.</summary>
    internal sealed class ResolvedMarker
    {
        public required MarkerDefinition Definition { get; init; }
        public required ObjectId BlockId { get; init; }
        public required double ModelSize { get; init; }
    }

    /// <summary>
    /// Builds marker blocks and keeps each label's marker block reference in place.
    /// </summary>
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

        /// <summary>
        /// Puts the label's marker at the point, creating it if the label has none of its own.
        /// Removes it if the label shouldn't have a marker. Returns the marker's handle, or null.
        /// </summary>
        /// <param name="label">Must be in the database.</param>
        public static Handle? SyncMarker(Database db, Transaction tr, MLeader label, LabelLink link,
                                         ResolvedMarker? marker, Point3d point)
        {
            BlockReference? existing = OpenOwnedMarker(db, tr, label, link);

            if (marker == null)
            {
                if (existing != null)
                {
                    existing.UpgradeOpen();
                    existing.Erase();
                }
                return null;
            }

            BlockReference reference;
            if (existing == null)
            {
                // No marker of its own: a new label, a label copied without its marker, or a deleted marker.
                var modelSpace = (BlockTableRecord)tr.GetObject(
                    SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                reference = new BlockReference(point, marker.BlockId);
                reference.SetDatabaseDefaults(db);
                modelSpace.AppendEntity(reference);
                tr.AddNewlyCreatedDBObject(reference, true);

                DrawingSetup.EnsureRegApp(db, tr, MarkerLink.AppName);
                MarkerLink.Write(reference, label.Handle);
            }
            else
            {
                reference = existing;
                reference.UpgradeOpen();
                reference.BlockTableRecord = marker.BlockId;
                reference.Position = point;
            }

            reference.ScaleFactors = new Scale3d(marker.ModelSize);
            reference.Rotation = 0;
            reference.Layer = label.Layer;
            reference.Color = marker.Definition.Color;
            return reference.Handle;
        }

        /// <summary>The label's marker, only if the marker also points back at this label.</summary>
        private static BlockReference? OpenOwnedMarker(Database db, Transaction tr, MLeader label, LabelLink link)
        {
            if (link.MarkerHandle is not Handle handle)
                return null;
            if (!db.TryGetObjectId(handle, out ObjectId id) || id.IsNull || id.IsErased)
                return null;
            if (tr.GetObject(id, OpenMode.ForRead) is not BlockReference reference)
                return null;

            // A label copied on its own still carries the original's marker handle. The back-link
            // check stops the copy from taking over (and moving) the original label's marker.
            return MarkerLink.TryRead(reference, out Handle? owner) && owner.Equals(label.Handle) ? reference : null;
        }

        /// <summary>
        /// Erases markers in model space whose label is gone or doesn't point back at them
        /// (e.g. a marker copied on its own). Returns how many were erased.
        /// </summary>
        public static int RemoveOrphans(Database db, Transaction tr)
        {
            RXClass referenceClass = RXObject.GetClass(typeof(BlockReference));
            var modelSpace = (BlockTableRecord)tr.GetObject(
                SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);

            int erased = 0;
            foreach (ObjectId id in modelSpace)
            {
                if (!id.ObjectClass.IsDerivedFrom(referenceClass))
                    continue;
                var reference = (BlockReference)tr.GetObject(id, OpenMode.ForRead);
                if (!MarkerLink.TryRead(reference, out Handle? owner))
                    continue;   // an ordinary block, not ours

                if (!IsOwnedBy(db, tr, reference, owner))
                {
                    reference.UpgradeOpen();
                    reference.Erase();
                    erased++;
                }
            }
            return erased;
        }

        private static bool IsOwnedBy(Database db, Transaction tr, BlockReference marker, Handle? owner)
        {
            if (owner is not Handle handle)
                return false;
            if (!db.TryGetObjectId(handle, out ObjectId labelId) || labelId.IsNull || labelId.IsErased)
                return false;
            if (tr.GetObject(labelId, OpenMode.ForRead) is not MLeader label)
                return false;
            LabelLink? link = LabelLink.Read(label);
            return link != null && link.MarkerHandle.Equals(marker.Handle);
        }
    }
}
