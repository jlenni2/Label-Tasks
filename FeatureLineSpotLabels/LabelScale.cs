using Autodesk.AutoCAD.DatabaseServices;

namespace FeatureLineSpotLabels
{
    internal enum LinearUnit { Feet, Meters, Other }

    /// <summary>
    /// Unit and annotation-scale math. Civil 3D label sizes are plotted sizes (what you see on paper);
    /// objects in the drawing need model sizes (drawing units), so every size goes through here.
    /// </summary>
    internal static class LabelScale
    {
        /// <summary>
        /// Drawing linear unit. Civil 3D's own setting (Drawing Settings > Units and Zone) comes first;
        /// INSUNITS is only a fallback, because templates often leave it at 0 (unitless).
        /// </summary>
        public static LinearUnit DrawingUnit(Database db)
        {
            // VERIFY: Settings.DrawingSettings.UnitZoneSettings.DrawingUnits property path.
            // ToString on the enum avoids depending on exact value names (Feet, Meters, ...).
            string civilUnits = Autodesk.Civil.ApplicationServices.CivilDocument.GetCivilDocument(db)
                .Settings.DrawingSettings.UnitZoneSettings.DrawingUnits.ToString();
            if (civilUnits.Contains("Feet") || civilUnits.Contains("Foot")) return LinearUnit.Feet;
            if (civilUnits.Contains("Meter")) return LinearUnit.Meters;

            // ToString on the enum covers both Feet and USSurveyFeet without naming each value.
            string units = db.Insunits.ToString();
            if (units.Contains("Feet")) return LinearUnit.Feet;
            if (units == "Meters") return LinearUnit.Meters;
            return LinearUnit.Other;
        }

        /// <summary>
        /// Converts a Civil 3D style size to paper units (inches for feet drawings, mm for meter drawings).
        /// </summary>
        /// <remarks>
        /// VERIFY: this assumes the API returns plotted heights in drawing units, e.g. 0.1" comes back
        /// as 0.00833 (feet). If FLSpot text comes out 12x (or 1000x) too big, the API already
        /// returns paper units and this should return 1.
        /// </remarks>
        public static double PaperUnitsPerDrawingUnit(Database db) => DrawingUnit(db) switch
        {
            // EDU: A switch expression maps each case to a value in one expression; "_" is the catch-all.
            LinearUnit.Feet => 12.0,
            LinearUnit.Meters => 1000.0,
            _ => 1.0
        };

        /// <summary>Model units per paper unit at the current annotation scale, e.g. 20 at 1:20.</summary>
        public static double ModelPerPaper(Database db) => 1.0 / db.Cannoscale.Scale;

        /// <summary>Paper size to model size at the current annotation scale (CANNOSCALE).</summary>
        public static double ToModel(Database db, double paperSize)
        {
            // EDU: AnnotationScale.Scale is paper units / drawing units. For 1" = 20' that is 1/20,
            // so dividing a 0.1" paper height by it gives 2.0' in the model.
            return paperSize / db.Cannoscale.Scale;
        }
    }
}
