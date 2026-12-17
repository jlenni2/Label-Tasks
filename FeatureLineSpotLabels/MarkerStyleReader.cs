using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.Civil.ApplicationServices;
using MarkerStyle = Autodesk.Civil.DatabaseServices.Styles.MarkerStyle;

namespace FeatureLineSpotLabels
{
    internal enum MarkerShape { None, Dot, Plus, X, VerticalLine, AutoCADPoint, Block }

    /// <summary>A Civil 3D marker style, translated into geometry this tool can draw. Plain data.</summary>
    internal sealed class MarkerDefinition
    {
        public string CivilStyleName { get; set; } = "";
        public MarkerShape Shape { get; set; } = MarkerShape.X;
        public bool Circle { get; set; }
        public bool Square { get; set; }
        /// <summary>Block name when Shape is Block.</summary>
        public string? BlockName { get; set; }
        /// <summary>Paper size (inches or mm), or model size when SizeIsAbsolute.</summary>
        public double Size { get; set; } = 0.1;
        public bool SizeIsAbsolute { get; set; }
        public Color Color { get; set; } = Color.FromColorIndex(ColorMethod.ByLayer, 256);
        public List<string> Warnings { get; } = new();
    }

    /// <summary>Reads Civil 3D marker styles. The only marker code that touches the Civil 3D styles API.</summary>
    internal static class MarkerStyleReader
    {
        public static List<(string Name, ObjectId Id)> ListMarkerStyles(Database db, Transaction tr)
        {
            var styles = new List<(string Name, ObjectId Id)>();
            foreach (ObjectId id in CivilDocument.GetCivilDocument(db).Styles.MarkerStyles)
            {
                var style = (MarkerStyle)tr.GetObject(id, OpenMode.ForRead);
                styles.Add((style.Name, id));
            }
            styles.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            return styles;
        }

        public static ObjectId FindMarkerStyle(Database db, Transaction tr, string name)
        {
            foreach (var (styleName, id) in ListMarkerStyles(db, tr))
            {
                if (string.Equals(styleName, name, StringComparison.OrdinalIgnoreCase))
                    return id;
            }
            return ObjectId.Null;
        }

        public static MarkerDefinition Read(Database db, Transaction tr, ObjectId styleId)
        {
            var style = (MarkerStyle)tr.GetObject(styleId, OpenMode.ForRead);
            var definition = new MarkerDefinition { CivilStyleName = style.Name };

            // VERIFY (every property name in this method). Enum values are compared as lowercase text
            // through Convert.ToString, so the exact enum value names don't matter, only the property names.
            string markerType = Lower(style.MarkerType);
            if (markerType.Contains("block") || markerType.Contains("symbol"))
            {
                // TODO: read the block name. MarkerStyle has no "MarkerBlockName"; the real property name
                // is still to be looked up. Until then block markers are drawn as an X.
                definition.Shape = MarkerShape.X;
                definition.Warnings.Add("Block-based markers aren't read yet; drawing an X instead.");
            }
            else if (markerType.Contains("point"))
            {
                definition.Shape = MarkerShape.AutoCADPoint;   // drawn as a POINT, so PDMODE/PDSIZE apply
            }
            else
            {
                string custom = Lower(style.CustomMarkerStyle);
                definition.Shape =
                    custom.EndsWith("none") ? MarkerShape.None :
                    custom.EndsWith("dot") ? MarkerShape.Dot :
                    custom.EndsWith("plus") ? MarkerShape.Plus :
                    custom.EndsWith("x") ? MarkerShape.X :
                    custom.Contains("line") || custom.Contains("vertical") ? MarkerShape.VerticalLine :
                    MarkerShape.X;

                string superimpose = Lower(style.CustomMarkerSuperimposeStyle);
                definition.Circle = superimpose.Contains("circle");
                definition.Square = superimpose.Contains("square");
            }

            definition.Size = style.MarkerSize;
            string sizeType = Lower(style.SizeType);
            // "Absolute units" and "fixed scale" are model sizes (a 2' fixed-scale X is 2' in the drawing).
            // Fixed scale's own X/Y factors are assumed to be 1.
            definition.SizeIsAbsolute = sizeType.Contains("absolute") || sizeType.Contains("fixed");
            if (!definition.SizeIsAbsolute)
            {
                // "Drawing scale": a plotted size, which comes back in drawing units like label text heights.
                definition.Size *= LabelScale.PaperUnitsPerDrawingUnit(db);
                if (sizeType.Contains("screen"))
                    definition.Warnings.Add($"Marker size type \"{sizeType}\" is treated as drawing scale.");
            }

            definition.Color = style.GetMarkerDisplayStylePlan().Color;
            return definition;
        }

        private static string Lower(object? value) => (Convert.ToString(value) ?? "").ToLowerInvariant();
    }
}
