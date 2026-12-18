using System.Collections.Generic;
using System.Globalization;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace FeatureLineSpotLabels
{
    /// <summary>
    /// Creates a label's MText and applies its style. A full Apply happens only when a label is placed or its
    /// style is changed; an ordinary sync only swaps the elevation number (see TextNumbers).
    /// </summary>
    internal static class SpotTextBuilder
    {
        /// <summary>Creates the MText at a location, linked back to its marker. The marker must be in the database.</summary>
        public static MText Create(Database db, Transaction tr, BlockReference marker, ResolvedSpotStyle style,
                                   SpotValues values, double modelPerPaper, Point3d location)
        {
            var modelSpace = (BlockTableRecord)tr.GetObject(
                SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);

            var text = new MText();
            text.SetDatabaseDefaults(db);
            text.Location = location;
            text.Layer = style.Layer;
            text.Rotation = 0;
            Apply(text, style, values, modelPerPaper);

            modelSpace.AppendEntity(text);
            tr.AddNewlyCreatedDBObject(text, true);

            DrawingSetup.EnsureRegApp(db, tr, TextLink.AppName);
            TextLink.Write(text, marker.Handle);
            return text;
        }

        /// <summary>
        /// Rewrites contents and formatting from the style. Never touches location, rotation or layer,
        /// so moves, rotations and layer changes made by hand survive a sync.
        /// </summary>
        /// <param name="text">Open for write.</param>
        public static void Apply(MText text, ResolvedSpotStyle style, SpotValues values, double modelPerPaper)
        {
            SpotStyleDefinition d = style.Definition;
            TextLine first = d.Lines[0];

            text.TextStyleId = style.TextStyleId;
            text.TextHeight = first.HeightPaper * modelPerPaper;
            text.Color = first.Color;
            text.Attachment = d.TextAttachment;
            text.Contents = Compose(d, values, style.DrawingUnit, modelPerPaper);
            text.ShowBorders = d.ShowBorder;
            text.BackgroundFill = d.BackgroundMask;
            if (d.BackgroundMask)
            {
                text.UseBackgroundColor = true;     // mask with the drawing background color
                text.BackgroundScaleFactor = 1.25;
            }
        }

        /// <summary>
        /// Which number in the style's text is the elevation, and how many numbers there are. Found by filling
        /// in the text twice with different elevations and seeing which number changes.
        /// Index -1 when that isn't exactly one number (e.g. a style that shows the elevation twice).
        /// </summary>
        public static (int Index, int Count) LocateElevation(ResolvedSpotStyle style, SpotValues values)
        {
            List<TextNumber> a = TextNumbers.Find(Compose(style.Definition, values, style.DrawingUnit, 1));
            // EDU: "with" on a record struct copies it with one value changed; the original stays as it was.
            List<TextNumber> b = TextNumbers.Find(Compose(style.Definition, values with { Elevation = values.Elevation + 1111.111 },
                                                          style.DrawingUnit, 1));
            if (a.Count != b.Count)
                return (-1, a.Count);

            int index = -1;
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i].Text == b[i].Text)
                    continue;
                if (index >= 0)
                    return (-1, a.Count);   // more than one number follows the elevation
                index = i;
            }
            return (index, a.Count);
        }

        /// <summary>
        /// One line per text component. The first line uses the MText's own height and color; the others
        /// carry theirs as inline MText codes, e.g. {\H1.6;\C1;EL=101.25}.
        /// </summary>
        private static string Compose(SpotStyleDefinition d, SpotValues values, LinearUnit unit, double modelPerPaper)
        {
            var lines = new List<string>();
            for (int i = 0; i < d.Lines.Count; i++)
            {
                TextLine line = d.Lines[i];
                string body = line.Content.Evaluate(values, unit);
                if (i == 0)
                {
                    lines.Add(body);
                    continue;
                }

                // EDU: MText formatting codes: \H<height>; sets the height, \C<n>; sets an AutoCAD color index
                // (256 = ByLayer, 0 = ByBlock), \P is a line break, and { } limit a code to the text inside.
                string height = (line.HeightPaper * modelPerPaper).ToString("0.####", CultureInfo.InvariantCulture);
                string color = line.Color.IsByLayer ? "\\C256;"
                             : line.Color.IsByBlock ? "\\C0;"
                             : line.Color.IsByAci ? $"\\C{line.Color.ColorIndex};"
                             : "";   // true colors: not translated yet, the line uses the MText's color
                lines.Add($"{{\\H{height};{color}{body}}}");
            }
            return string.Join("\\P", lines);
        }
    }
}
