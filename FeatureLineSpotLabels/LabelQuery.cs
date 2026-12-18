using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Runtime;
using FeatureLine = Autodesk.Civil.DatabaseServices.FeatureLine;

namespace FeatureLineSpotLabels
{
    /// <summary>One row of the palette's list: a label, shown by its marker's data.</summary>
    // EDU: WPF reads these properties by name ({Binding Elevation} in the XAML). That's done by reflection
    // at run time, which is why the class and the shown properties are public.
    public sealed class LabelRow
    {
        public string Elevation { get; init; } = "?";
        public string LabelStyle { get; init; } = "";
        public string MarkerStyle { get; init; } = "";
        public string Handle { get; init; } = "";
        internal ObjectId MarkerId { get; init; }
    }

    /// <summary>Read-only lookups for finding labels in a drawing. Used by Sync and the palette.</summary>
    internal static class LabelQuery
    {
        public const string PlainName = "<plain>";

        /// <summary>
        /// The label marker this object belongs to: itself if it's a marker, its marker if it's a label text
        /// whose marker still exists. ObjectId.Null for anything else.
        /// </summary>
        public static ObjectId MarkerFor(Database db, Transaction tr, DBObject obj)
        {
            if (obj is BlockReference reference && LabelLink.Read(reference) != null)
                return reference.ObjectId;

            if (obj is MText text && TextLink.TryRead(text, out Handle? owner)
                && owner is Handle h && db.TryGetObjectId(h, out ObjectId markerId) && !markerId.IsErased
                && tr.GetObject(markerId, OpenMode.ForRead) is BlockReference marker && LabelLink.Read(marker) != null)
                return markerId;

            return ObjectId.Null;
        }

        /// <summary>Every label marker in model space.</summary>
        // EDU: "yield return" hands back one item at a time as the caller loops, instead of building a
        // whole list first. The method body only runs while something is looping over the result.
        public static IEnumerable<ObjectId> AllMarkers(Database db, Transaction tr)
        {
            RXClass referenceClass = RXObject.GetClass(typeof(BlockReference));
            var modelSpace = (BlockTableRecord)tr.GetObject(
                SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);

            foreach (ObjectId id in modelSpace)
            {
                if (!id.ObjectClass.IsDerivedFrom(referenceClass))
                    continue;
                if (LabelLink.Read((Entity)tr.GetObject(id, OpenMode.ForRead)) != null)
                    yield return id;
            }
        }

        /// <summary>The palette row for one marker. Never throws for a bad link: unknown values show as "?".</summary>
        public static LabelRow BuildRow(Database db, Transaction tr, ObjectId markerId)
        {
            var marker = (BlockReference)tr.GetObject(markerId, OpenMode.ForRead);
            LabelLink? link = LabelLink.Read(marker);

            // Elevation on the feature line it was last synced to (cheap; the next Sync may pick a nearer line).
            string elevation = "?";
            if (link?.FeatureLineHandle is Handle h && db.TryGetObjectId(h, out ObjectId lineId) && !lineId.IsErased
                && tr.GetObject(lineId, OpenMode.ForRead) is FeatureLine featureLine)
            {
                try
                {
                    elevation = SpotLabelFormatter.Format(FeatureLineSampler.Sample(featureLine, marker.Position).Elevation);
                }
                catch (System.Exception)
                {
                    // EDU: "System." is spelled out because Autodesk.AutoCAD.Runtime also has a class named
                    // Exception. System.Exception is the base of every error type, AutoCAD's included,
                    // so any failure here just leaves "?" in the row.
                }
            }

            return new LabelRow
            {
                MarkerId = markerId,
                Handle = marker.Handle.ToString(),
                Elevation = elevation,
                LabelStyle = link?.StyleName ?? PlainName,
                MarkerStyle = link?.MarkerStyleName ?? "?",
            };
        }
    }
}
