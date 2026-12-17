using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.Civil.ApplicationServices;
using LabelStyle = Autodesk.Civil.DatabaseServices.Styles.LabelStyle;
using LabelStyleComponentType = Autodesk.Civil.DatabaseServices.Styles.LabelStyleComponentType;
using LabelStyleTextComponent = Autodesk.Civil.DatabaseServices.Styles.LabelStyleTextComponent;

namespace FeatureLineSpotLabels
{
    /// <summary>
    /// Reads Civil 3D surface spot elevation label styles into SpotStyleDefinitions.
    /// The only class that touches the Civil 3D styles API, so API fixes stay in one place.
    /// </summary>
    internal static class LabelStyleReader
    {
        /// <summary>Spot elevation label styles in the drawing, sorted by name. Top-level styles only (no child styles).</summary>
        public static List<(string Name, ObjectId Id)> ListSpotElevationStyles(Database db, Transaction tr)
        {
            // EDU: CivilDocument is Civil 3D's layer on top of the AutoCAD Database. Styles and settings live there.
            CivilDocument civilDoc = CivilDocument.GetCivilDocument(db);

            // EDU: (string Name, ObjectId Id) is a tuple: a quick unnamed pair, handy for small return values.
            var styles = new List<(string Name, ObjectId Id)>();
            foreach (ObjectId id in civilDoc.Styles.LabelStyles.SurfaceLabelStyles.SpotElevationLabelStyles)
            {
                var style = (LabelStyle)tr.GetObject(id, OpenMode.ForRead);
                styles.Add((style.Name, id));
            }
            styles.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            return styles;
        }

        /// <summary>Finds a spot elevation label style by name, or ObjectId.Null.</summary>
        public static ObjectId FindSpotElevationStyle(Database db, Transaction tr, string name)
        {
            foreach (var (styleName, id) in ListSpotElevationStyles(db, tr))
            {
                if (string.Equals(styleName, name, StringComparison.OrdinalIgnoreCase))
                    return id;
            }
            return ObjectId.Null;
        }

        public static SpotStyleDefinition Read(Database db, Transaction tr, ObjectId styleId)
        {
            var style = (LabelStyle)tr.GetObject(styleId, OpenMode.ForRead);
            double toPaper = LabelScale.PaperUnitsPerDrawingUnit(db);

            var definition = new SpotStyleDefinition { CivilStyleName = style.Name };

            // EDU: Civil 3D style settings are wrapped in property objects (PropertyString, PropertyDouble...)
            // that also carry lock/override state. ".Value" is the setting itself.
            definition.TextStyleName = style.Properties.Label.TextStyle.Value;
            string layer = style.Properties.Label.Layer.Value;
            definition.Layer = string.IsNullOrEmpty(layer) || layer == "0" ? null : layer;

            ReadTextComponents(tr, style, definition, toPaper);
            WarnAboutDroppedComponents(style, definition);

            return definition;
        }

        private static void ReadTextComponents(Transaction tr, LabelStyle style, SpotStyleDefinition definition, double toPaper)
        {
            var visible = new List<LabelStyleTextComponent>();
            foreach (ObjectId id in style.GetComponents(LabelStyleComponentType.Text))
            {
                var component = (LabelStyleTextComponent)tr.GetObject(id, OpenMode.ForRead);
                if (component.General.Visible.Value)
                    visible.Add(component);
            }

            if (visible.Count == 0)
            {
                definition.Warnings.Add("No visible text component; showing elevation only.");
                definition.Lines.Add(new TextLine(ContentTemplate.Default, SpotLabelSettings.PlainTextHeightPaper,
                    Autodesk.AutoCAD.Colors.Color.FromColorIndex(Autodesk.AutoCAD.Colors.ColorMethod.ByLayer, 256)));
                return;
            }

            // EDU: LINQ (OrderByDescending/ThenBy/ToList) sorts a collection by a key you describe
            // with a lambda ("c => ..."), without writing the sort loop yourself.
            // Top-to-bottom order: highest Y offset first. Offsets are relative to each component's anchor,
            // so this is an approximation when components anchor to each other.
            List<LabelStyleTextComponent> ordered = visible
                .OrderByDescending(c => c.Text.YOffset.Value)
                .ThenBy(c => c.Text.XOffset.Value)
                .ToList();

            // One MText line per component, each keeping its own height and color.
            foreach (LabelStyleTextComponent c in ordered)
            {
                ContentTemplate content = ContentTemplate.Parse(c.Text.Contents.Value);
                definition.Lines.Add(new TextLine(content, c.Text.Height.Value * toPaper, c.Text.Color.Value));
                foreach (string field in content.UnsupportedFields.Distinct())
                    definition.Warnings.Add($"Field \"{field}\" isn't supported and shows as ?{field}?.");
            }

            LabelStyleTextComponent top = ordered[0];

            // VERIFY: Text.Attachment property name. Civil 3D names like "Bottom Left" or "BottomLeft"
            // both match AutoCAD's AttachmentPoint.BottomLeft once spaces are removed.
            string attachment = (Convert.ToString(top.Text.Attachment.Value) ?? "").Replace(" ", "");
            if (Enum.TryParse(attachment, true, out AttachmentPoint parsed))
                definition.TextAttachment = parsed;
            else
                definition.Warnings.Add($"Text attachment \"{attachment}\" not recognized; using bottom left.");

            // Offsets are relative to the component's anchor. For spot labels that's normally the point itself.
            definition.DefaultOffsetPaper = new Vector2d(top.Text.XOffset.Value * toPaper, top.Text.YOffset.Value * toPaper);

            // VERIFY: Border.Visible and Border.BackgroundMask property names.
            definition.ShowBorder = ordered.Any(c => c.Border.Visible.Value);
            definition.BackgroundMask = ordered.Any(c => c.Border.BackgroundMask.Value);

            if (ordered.Count > 1)
                definition.Warnings.Add($"{ordered.Count} text components stacked as lines of one MText; their offsets from each other are lost.");
        }

        private static void WarnAboutDroppedComponents(LabelStyle style, SpotStyleDefinition definition)
        {
            var dropped = new[] { LabelStyleComponentType.Line, LabelStyleComponentType.Block, LabelStyleComponentType.Tick };
            foreach (LabelStyleComponentType type in dropped)
            {
                int count;
                try
                {
                    count = style.GetComponents(type).Count;
                }
                catch (ArgumentException)
                {
                    // EDU: Civil 3D throws ArgumentException ("The type of component is not supported") when a
                    // label style type can't have that component at all, e.g. Tick on a spot elevation style.
                    // Catch only this exception type, so any other error still surfaces instead of being hidden.
                    continue;
                }
                if (count > 0)
                    definition.Warnings.Add($"{count} {type} component(s) aren't supported and were left out.");
            }
        }
    }
}
