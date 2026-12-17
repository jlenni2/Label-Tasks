using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace FeatureLineSpotLabels
{
    /// <summary>A translated label style plus the drawing objects it needs.</summary>
    // EDU: "required" makes the compiler reject any "new ResolvedSpotStyle { ... }" that leaves one of
    // these out, so a half-filled object can't slip through. "init" means it can only be set there.
    internal sealed class ResolvedSpotStyle
    {
        public required SpotStyleDefinition Definition { get; init; }
        public required ObjectId TextStyleId { get; init; }
        public required string Layer { get; init; }
        public required LinearUnit DrawingUnit { get; init; }
        /// <summary>True when no Civil 3D label style is used (plain elevation format).</summary>
        public required bool IsPlain { get; init; }

        /// <summary>Default text position relative to the marker, in model units at the given scale.</summary>
        public Vector3d DefaultOffset(double modelPerPaper) =>
            new(Definition.DefaultOffsetPaper.X * modelPerPaper, Definition.DefaultOffsetPaper.Y * modelPerPaper, 0);
    }

    /// <summary>
    /// Turns Civil 3D label and marker style names into resolved styles, once per command.
    /// The Civil 3D styles are re-read every command, so edits to them show up on the next sync.
    /// </summary>
    internal sealed class SpotStyleResolver
    {
        private readonly Database _db;
        private readonly Transaction _tr;

        // EDU: Caching here means 200 labels with the same style read that style once, not 200 times.
        private readonly Dictionary<string, ResolvedSpotStyle> _styles = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ResolvedMarker?> _markers = new(StringComparer.OrdinalIgnoreCase);
        private ResolvedSpotStyle? _plain;

        /// <summary>Translation warnings and missing styles, each listed once, for the command line.</summary>
        public List<string> Messages { get; } = new();

        public SpotStyleResolver(Database db, Transaction tr)
        {
            _db = db;
            _tr = tr;
        }

        /// <summary>The label style, or the plain format when no name is given or the style isn't in this drawing.</summary>
        public ResolvedSpotStyle Resolve(string? civilStyleName)
        {
            if (string.IsNullOrEmpty(civilStyleName))
                return Plain();
            if (!_styles.TryGetValue(civilStyleName, out ResolvedSpotStyle? resolved))
            {
                resolved = BuildStyle(civilStyleName);
                _styles[civilStyleName] = resolved;
            }
            return resolved;
        }

        /// <summary>Null when no marker style is given or it isn't in this drawing.</summary>
        public ResolvedMarker? ResolveMarker(string? markerStyleName)
        {
            if (string.IsNullOrEmpty(markerStyleName))
                return null;
            if (!_markers.TryGetValue(markerStyleName, out ResolvedMarker? resolved))
            {
                resolved = BuildMarker(markerStyleName);
                _markers[markerStyleName] = resolved;
            }
            return resolved;
        }

        private ResolvedSpotStyle BuildStyle(string civilStyleName)
        {
            ObjectId styleId = LabelStyleReader.FindSpotElevationStyle(_db, _tr, civilStyleName);
            if (styleId.IsNull)
            {
                Messages.Add($"Label style \"{civilStyleName}\" isn't in this drawing; plain elevation format used.");
                return Plain();
            }

            SpotStyleDefinition definition = LabelStyleReader.Read(_db, _tr, styleId);
            foreach (string warning in definition.Warnings)
                Messages.Add($"\"{civilStyleName}\": {warning}");

            string layer = definition.Layer ?? SpotLabelSettings.LabelLayer;
            DrawingSetup.EnsureLayer(_db, _tr, layer);

            return new ResolvedSpotStyle
            {
                Definition = definition,
                TextStyleId = FindTextStyle(definition.TextStyleName),
                Layer = layer,
                DrawingUnit = LabelScale.DrawingUnit(_db),
                IsPlain = false,
            };
        }

        /// <summary>The format used without a label style: settings from SpotLabelSettings, current text style.</summary>
        private ResolvedSpotStyle Plain()
        {
            if (_plain != null)
                return _plain;

            string template = $"{SpotLabelSettings.Prefix}<[Surface Elevation(P{SpotLabelSettings.Precision}|RN|AP)]>{SpotLabelSettings.Suffix}";
            var definition = new SpotStyleDefinition
            {
                DefaultOffsetPaper = new Vector2d(SpotLabelSettings.PlainTextHeightPaper, SpotLabelSettings.PlainTextHeightPaper),
            };
            definition.Lines.Add(new TextLine(ContentTemplate.Parse(template), SpotLabelSettings.PlainTextHeightPaper,
                Autodesk.AutoCAD.Colors.Color.FromColorIndex(Autodesk.AutoCAD.Colors.ColorMethod.ByLayer, 256)));

            DrawingSetup.EnsureLayer(_db, _tr, SpotLabelSettings.LabelLayer);
            _plain = new ResolvedSpotStyle
            {
                Definition = definition,
                TextStyleId = _db.Textstyle,
                Layer = SpotLabelSettings.LabelLayer,
                DrawingUnit = LabelScale.DrawingUnit(_db),
                IsPlain = true,
            };
            return _plain;
        }

        private ResolvedMarker? BuildMarker(string markerStyleName)
        {
            ObjectId styleId = MarkerStyleReader.FindMarkerStyle(_db, _tr, markerStyleName);
            if (styleId.IsNull)
            {
                Messages.Add($"Marker style \"{markerStyleName}\" isn't in this drawing; markers keep their current look.");
                return null;
            }

            MarkerDefinition definition = MarkerStyleReader.Read(_db, _tr, styleId);
            foreach (string warning in definition.Warnings)
                Messages.Add($"Marker \"{markerStyleName}\": {warning}");

            return new ResolvedMarker
            {
                Definition = definition,
                BlockId = MarkerBuilder.EnsureBlock(_db, _tr, definition, Messages),
                ModelSize = definition.SizeIsAbsolute ? definition.Size : LabelScale.ToModel(_db, definition.Size),
            };
        }

        private ObjectId FindTextStyle(string name)
        {
            var textStyles = (TextStyleTable)_tr.GetObject(_db.TextStyleTableId, OpenMode.ForRead);
            if (textStyles.Has(name))
                return textStyles[name];

            Messages.Add($"Text style \"{name}\" not found; using the current text style.");
            return _db.Textstyle;
        }
    }
}
