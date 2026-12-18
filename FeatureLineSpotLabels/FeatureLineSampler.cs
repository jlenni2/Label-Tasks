using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
// EDU: An alias pulls in one type only. "using Autodesk.Civil.DatabaseServices;" would bring in Civil's own
// Entity, Label, etc., which clash with AutoCAD's names and cause "ambiguous reference" errors.
using FeatureLine = Autodesk.Civil.DatabaseServices.FeatureLine;

namespace FeatureLineSpotLabels
{
    // EDU: A "record struct" is a small value type with the constructor and properties generated for you.
    // Good for bundling a few related results together instead of using several "out" parameters.
    /// <summary>Result of sampling a feature line at a picked spot.</summary>
    internal readonly record struct SpotSample(Point3d PointOnLine, double PlanDistance)
    {
        /// <summary>The feature line's elevation at the sampled point.</summary>
        public double Elevation => PointOnLine.Z;

        /// <summary>Everything a label template can show, taken from the point on the line (WCS).</summary>
        public SpotValues Values => new(PointOnLine.Z, PointOnLine.Y, PointOnLine.X);
    }

    /// <summary>Finds where a point lands on a feature line, and which feature line is nearest. Never modifies the drawing.</summary>
    internal static class FeatureLineSampler
    {
        public static SpotSample Sample(FeatureLine featureLine, Point3d target)
        {
            // EDU: In the .NET API, Civil 3D entities like FeatureLine inherit from AutoCAD's Curve class,
            // so Curve methods work on them. This overload projects along the Z axis, i.e. it finds the
            // closest point *in plan* and returns it at the line's real 3D elevation.
            // VERIFY on first run: compare a label with the Elevation Editor at the same spot.
            Point3d onLine = featureLine.GetClosestPointTo(target, Vector3d.ZAxis, false);

            double dx = onLine.X - target.X;
            double dy = onLine.Y - target.Y;
            return new SpotSample(onLine, Math.Sqrt(dx * dx + dy * dy));
        }

        /// <summary>
        /// The feature line nearest to the point in plan, out of all of them, however far away.
        /// Null only when there are none. Used both when placing a label and when syncing one.
        /// </summary>
        /// <param name="previous">
        /// The line the label was on last time, if any. It's kept on a tie (within TieTolerance), so a label
        /// sitting where two lines meet doesn't flip between them from one sync to the next.
        /// </param>
        public static FeatureLine? Nearest(Transaction tr, IEnumerable<ObjectId> featureLineIds, Point3d point,
                                           Handle? previous, out SpotSample sample)
        {
            FeatureLine? nearest = null;
            sample = default;
            foreach (ObjectId id in featureLineIds)
            {
                var candidate = (FeatureLine)tr.GetObject(id, OpenMode.ForRead);
                SpotSample s = Sample(candidate, point);
                bool isPrevious = previous.Equals(candidate.Handle);

                // Closer by more than the tolerance wins outright; within it, the previous line wins.
                if (nearest == null
                    || s.PlanDistance < sample.PlanDistance - SpotLabelSettings.TieTolerance
                    || (isPrevious && s.PlanDistance <= sample.PlanDistance + SpotLabelSettings.TieTolerance))
                {
                    nearest = candidate;
                    sample = s;
                }
            }
            return nearest;
        }

        /// <summary>Every feature line in model space.</summary>
        public static List<ObjectId> FindModelSpaceFeatureLines(Database db, Transaction tr)
        {
            // EDU: Every ObjectId knows its object's class (an RXClass) without opening the object.
            // Checking ObjectClass first avoids opening every line, block and text in model space.
            RXClass featureLineClass = RXObject.GetClass(typeof(FeatureLine));

            var modelSpace = (BlockTableRecord)tr.GetObject(
                SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);

            var ids = new List<ObjectId>();
            foreach (ObjectId id in modelSpace)
            {
                if (id.ObjectClass.IsDerivedFrom(featureLineClass))
                    ids.Add(id);
            }
            return ids;
        }
    }
}
