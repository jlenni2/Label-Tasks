using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace FeatureLineSpotLabels
{
    /// <summary>A translated style plus the drawing objects and model sizes it needs at the current scale.</summary>
    // EDU: "required" makes the compiler reject any "new ResolvedSpotStyle { ... }" that leaves one of
    // these out, so a half-filled object can't slip through. "init" means it can only be set there.
    internal sealed class ResolvedSpotStyle
    {
        public required SpotStyleDefinition Definition { get; init; }
        public required ObjectId TextStyleId { get; init; }
        public required double ModelTextHeight { get; init; }
        /// <summary>Default text position relative to the point, in model units.</summary>
        public required Vector3d ModelOffset { get; init; }
        public required string Layer { get; init; }
        public required LinearUnit DrawingUnit { get; init; }
        public ObjectId MLeaderStyleId { get; set; }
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
        private readonly Dictionary<string, ResolvedSpotStyle?> _styles = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ResolvedMarker?> _markers = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Translation warnings and missing styles, each listed once, for the command line.</summary>
        public List<string> Messages { get; } = new();

        public SpotStyleResolver(Database db, Transaction tr)
        {
            _db = db;
            _tr = tr;
        }

        /// <summary>Null when no style is assigned or the Civil 3D style isn't in this drawing (plain format is used).</summary>
        public ResolvedSpotStyle? Resolve(string? civilStyleName)
        {
            if (string.IsNullOrEmpty(civilStyleName))
                return null;
            if (!_styles.TryGetValue(civilStyleName, out ResolvedSpotStyle? resolved))
            {
                resolved = BuildStyle(civilStyleName);
                _styles[civilStyleName] = resolved;
            }
            return resolved;
        }

        /// <summary>Null when no marker style is assigned or it isn't in this drawing (no marker is drawn).</summary>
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

        private ResolvedSpotStyle? BuildStyle(string civilStyleName)
        {
            ObjectId styleId = LabelStyleReader.FindSpotElevationStyle(_db, _tr, civilStyleName);
            if (styleId.IsNull)
            {
                Messages.Add($"Label style \"{civilStyleName}\" isn't in this drawing; plain elevation format used.");
                return null;
            }

            SpotStyleDefinition definition = LabelStyleReader.Read(_db, _tr, styleId);
            foreach (string warning in definition.Warnings)
                Messages.Add($"\"{civilStyleName}\": {warning}");

            string layer = definition.Layer ?? SpotLabelSettings.LabelLayer;
            DrawingSetup.EnsureLayer(_db, _tr, layer);

            var resolved = new ResolvedSpotStyle
            {
                Definition = definition,
                TextStyleId = FindTextStyle(definition.TextStyleName),
                ModelTextHeight = LabelScale.ToModel(_db, definition.TextHeightPaper),
                ModelOffset = new Vector3d(
                    LabelScale.ToModel(_db, definition.DefaultOffsetPaper.X),
                    LabelScale.ToModel(_db, definition.DefaultOffsetPaper.Y),
                    0),
                Layer = layer,
                DrawingUnit = LabelScale.DrawingUnit(_db),
            };
            resolved.MLeaderStyleId = MLeaderStyleBuilder.Ensure(_db, _tr, resolved);
            return resolved;
        }

        private ResolvedMarker? BuildMarker(string markerStyleName)
        {
            ObjectId styleId = MarkerStyleReader.FindMarkerStyle(_db, _tr, markerStyleName);
            if (styleId.IsNull)
            {
                Messages.Add($"Marker style \"{markerStyleName}\" isn't in this drawing; no marker drawn.");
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
