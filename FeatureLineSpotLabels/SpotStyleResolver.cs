using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;

namespace FeatureLineSpotLabels
{
    /// <summary>A translated style plus the drawing objects and model sizes it needs at the current scale.</summary>
    // EDU: "required" makes the compiler reject any "new ResolvedSpotStyle { ... }" that leaves one of
    // these out, so a half-filled object can't slip through. "init" means it can only be set there.
    internal sealed class ResolvedSpotStyle
    {
        public required SpotStyleDefinition Definition { get; init; }
        public required ObjectId TextStyleId { get; init; }
        public required ObjectId ArrowId { get; init; }
        public required double ModelTextHeight { get; init; }
        public required double ModelArrowSize { get; init; }
        public required string Layer { get; init; }
        public required LinearUnit DrawingUnit { get; init; }
        public ObjectId MLeaderStyleId { get; set; }
    }

    /// <summary>
    /// Turns a Civil 3D style name into a ResolvedSpotStyle, once per command.
    /// The Civil 3D style is re-read every command, so edits to it show up on the next sync.
    /// </summary>
    internal sealed class SpotStyleResolver
    {
        private readonly Database _db;
        private readonly Transaction _tr;

        // EDU: Caching here means 200 labels with the same style read that style once, not 200 times.
        private readonly Dictionary<string, ResolvedSpotStyle?> _cache = new(StringComparer.OrdinalIgnoreCase);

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
            if (_cache.TryGetValue(civilStyleName, out ResolvedSpotStyle? cached))
                return cached;

            ResolvedSpotStyle? resolved = Build(civilStyleName);
            _cache[civilStyleName] = resolved;
            return resolved;
        }

        private ResolvedSpotStyle? Build(string civilStyleName)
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
                ArrowId = MLeaderStyleBuilder.ArrowBlockFor(_db, definition.ArrowHeadName, Messages),
                ModelTextHeight = LabelScale.ToModel(_db, definition.TextHeightPaper),
                ModelArrowSize = LabelScale.ToModel(_db, definition.ArrowSizePaper),
                Layer = layer,
                DrawingUnit = LabelScale.DrawingUnit(_db),
            };
            resolved.MLeaderStyleId = MLeaderStyleBuilder.Ensure(_db, _tr, resolved);
            return resolved;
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
