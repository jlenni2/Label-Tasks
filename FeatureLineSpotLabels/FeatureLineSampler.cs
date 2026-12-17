using System;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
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

    /// <summary>Pure geometry: finds where a point lands on a feature line. Never modifies the drawing.</summary>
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
    }
}
