using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using FeatureLine = Autodesk.Civil.DatabaseServices.FeatureLine;

namespace FeatureLineSpotLabels
{
    /// <summary>Counts of what one sync did, for the summary printed at the command line.</summary>
    internal sealed class SyncResult
    {
        public int Synced;
        public int Relinked;
        public int TextsCreated;
        public int NotSpotLabels;
        public int NoFeatureLine;
        public List<string> Problems { get; } = new();
        /// <summary>Handles of label texts whose marker is gone or isn't theirs (e.g. text copied alone).</summary>
        public List<string> OrphanTexts { get; } = new();
        /// <summary>Style translation notes, from SpotStyleResolver.</summary>
        public List<string> StyleMessages { get; } = new();
    }

    /// <summary>
    /// For each label: snaps the marker onto the nearest feature line, moves the text by the same amount,
    /// and rewrites the values. The label's styles, rotation and text offset are kept.
    /// </summary>
    /// <remarks>
    /// A label isn't tied to a feature line: every sync moves it to the nearest one, whichever that is.
    /// The feature line handle in its XData only records the last one, for the palette's elevation column
    /// and as the tie-breaker where two lines meet. Labels are skipped only if the drawing has no feature lines.
    /// </remarks>
    internal static class SyncService
    {
        public static SyncResult Sync(Database db, Transaction tr, IEnumerable<ObjectId> selectedIds)
        {
            var result = new SyncResult();
            List<ObjectId> featureLineIds = FeatureLineSampler.FindModelSpaceFeatureLines(db, tr);
            var styles = new SpotStyleResolver(db, tr);
            double scale = LabelScale.ModelPerPaper(db);

            foreach (ObjectId markerId in FindMarkers(db, tr, selectedIds, result))
            {
                var marker = (BlockReference)tr.GetObject(markerId, OpenMode.ForRead);
                LabelLink link = LabelLink.Read(marker)!;   // FindMarkers only returns tagged markers
                Point3d oldSpot = marker.Position;

                FeatureLine? featureLine = FeatureLineSampler.Nearest(tr, featureLineIds, oldSpot, link.FeatureLineHandle,
                                                                      out SpotSample sample);
                if (featureLine == null)
                {
                    result.NoFeatureLine++;
                    result.Problems.Add($"{marker.Handle}: the drawing has no feature lines.");
                    continue;
                }

                // Keep the marker's own Z; only X and Y move onto the line.
                var spot = new Point3d(sample.PointOnLine.X, sample.PointOnLine.Y, oldSpot.Z);
                marker.UpgradeOpen();
                marker.Position = spot;
                ResolvedMarker? markerStyle = styles.ResolveMarker(link.MarkerStyleName);
                if (markerStyle != null)
                    MarkerBuilder.Update(marker, markerStyle);

                ResolvedSpotStyle style = styles.Resolve(link.StyleName);
                MText? text = OpenOwnedText(db, tr, marker, link);
                if (text == null)
                {
                    // New marker copy, or its text was erased: fresh text at the style's offset.
                    text = SpotTextBuilder.Create(db, tr, marker, style, sample.Values, scale, spot + style.DefaultOffset(scale));
                    result.TextsCreated++;
                }
                else
                {
                    text.UpgradeOpen();
                    // The text keeps its offset from the marker. If the annotation scale changed since the
                    // last sync, the offset scales with it, so the label keeps its look at the new scale.
                    Vector3d offset = text.Location - oldSpot;
                    if (link.LastScale > 0 && Math.Abs(scale - link.LastScale) > 1e-9)
                        offset *= scale / link.LastScale;
                    text.Location = spot + offset;
                    SpotTextBuilder.Apply(text, style, sample.Values, scale);
                }

                // Nullable<T>.Equals: false when the stored handle is null or different.
                if (!link.FeatureLineHandle.Equals(featureLine.Handle))
                    result.Relinked++;

                LabelLink updated = link with { FeatureLineHandle = featureLine.Handle, TextHandle = text.Handle, LastScale = scale };
                // EDU: Records compare by value, so "!=" is true only if a property actually changed.
                if (updated != link)
                    updated.Write(marker);
                result.Synced++;
            }

            FindOrphanTexts(db, tr, result);
            result.StyleMessages.AddRange(styles.Messages);
            return result;
        }

        /// <summary>
        /// The markers to sync. Selected label text counts as its marker, so selecting either works.
        /// </summary>
        private static HashSet<ObjectId> FindMarkers(Database db, Transaction tr, IEnumerable<ObjectId> selectedIds, SyncResult result)
        {
            // EDU: A HashSet ignores duplicates, so a marker selected together with its own text is synced once.
            var markers = new HashSet<ObjectId>();
            foreach (ObjectId id in selectedIds)
            {
                ObjectId markerId = LabelQuery.MarkerFor(db, tr, tr.GetObject(id, OpenMode.ForRead));
                if (markerId.IsNull)
                    result.NotSpotLabels++;   // something this tool didn't make (or a text with no marker): leave it alone
                else
                    markers.Add(markerId);
            }
            return markers;
        }

        /// <summary>The marker's text, only if the text also points back at this marker.</summary>
        private static MText? OpenOwnedText(Database db, Transaction tr, BlockReference marker, LabelLink link)
        {
            if (link.TextHandle is not Handle handle)
                return null;
            if (!db.TryGetObjectId(handle, out ObjectId id) || id.IsNull || id.IsErased)
                return null;
            if (tr.GetObject(id, OpenMode.ForRead) is not MText text)
                return null;

            // A marker copied on its own still carries the original's text handle. The back-link check
            // stops the copy from taking over (and moving) the original label's text.
            return TextLink.TryRead(text, out Handle? owner) && owner.Equals(marker.Handle) ? text : null;
        }

        /// <summary>Lists label texts in model space that no marker claims. They're reported, never erased.</summary>
        private static void FindOrphanTexts(Database db, Transaction tr, SyncResult result)
        {
            RXClass mtextClass = RXObject.GetClass(typeof(MText));
            var modelSpace = (BlockTableRecord)tr.GetObject(
                SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);

            foreach (ObjectId id in modelSpace)
            {
                if (!id.ObjectClass.IsDerivedFrom(mtextClass))
                    continue;
                var text = (MText)tr.GetObject(id, OpenMode.ForRead);
                if (!TextLink.TryRead(text, out Handle? owner))
                    continue;   // ordinary MText

                bool claimed = owner is Handle h
                    && db.TryGetObjectId(h, out ObjectId markerId) && !markerId.IsErased
                    && tr.GetObject(markerId, OpenMode.ForRead) is BlockReference marker
                    && LabelLink.Read(marker) is LabelLink link
                    && link.TextHandle.Equals(text.Handle);
                if (!claimed)
                    result.OrphanTexts.Add(text.Handle.ToString());
            }
        }
    }
}
