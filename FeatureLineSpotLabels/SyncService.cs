using System;
using System.Collections.Generic;
using System.Linq;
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

    /// <summary>What the "which number?" popup shows when a label's text has more than one number.</summary>
    /// <param name="Suggested">The number to pre-select: last time's choice if still in range, else the first.</param>
    internal sealed record NumberQuestion(string Handle, Point3d Spot, string PlainText, IReadOnlyList<string> Numbers,
                                          string NewElevation, int Suggested);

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
        /// <param name="restyleText">Markers whose text gets its label style applied again (the palette changed it).</param>
        /// <param name="restyleMarker">Markers that get their marker style applied again.</param>
        /// <param name="chooseNumber">
        /// Asks which number to replace when a text has several and it isn't known which is the elevation.
        /// Returns its index, or -1 to skip the label. Null: such labels are skipped and reported.
        /// </param>
        /// <remarks>
        /// Everything else gets only its elevation number swapped and a new position. All other text and formatting,
        /// including anything changed by hand, stays; so do edits to the Civil 3D styles and annotation scale
        /// changes, until a restyle.
        /// </remarks>
        public static SyncResult Sync(Database db, Transaction tr, IEnumerable<ObjectId> selectedIds,
                                      ISet<ObjectId>? restyleText = null, ISet<ObjectId>? restyleMarker = null,
                                      Func<NumberQuestion, int>? chooseNumber = null)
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
                if (restyleMarker != null && restyleMarker.Contains(markerId))
                {
                    ResolvedMarker? markerStyle = styles.ResolveMarker(link.MarkerStyleName);
                    if (markerStyle != null)
                        MarkerBuilder.Update(marker, markerStyle);
                }

                ResolvedSpotStyle style = styles.Resolve(link.StyleName);
                // The scale the text was last styled at. Older labels without one use the current scale.
                double styledScale = link.LastScale > 0 ? link.LastScale : scale;
                int numberIndex = link.NumberIndex, numberCount = link.NumberCount;
                MText? text = OpenOwnedText(db, tr, marker, link);
                if (text == null)
                {
                    // New marker copy, or its text was erased: fresh, fully styled text at the style's offset.
                    text = SpotTextBuilder.Create(db, tr, marker, style, sample.Values, scale, spot + style.DefaultOffset(scale));
                    styledScale = scale;
                    (numberIndex, numberCount) = SpotTextBuilder.LocateElevation(style, sample.Values);
                    result.TextsCreated++;
                }
                else
                {
                    text.UpgradeOpen();
                    // The text keeps its offset from the marker.
                    Vector3d offset = text.Location - oldSpot;
                    if (restyleText != null && restyleText.Contains(markerId))
                    {
                        // Restyled at the current annotation scale: if that changed since the label was last
                        // styled, the offset scales with it, so the label keeps its look at the new scale.
                        offset *= scale / styledScale;
                        SpotTextBuilder.Apply(text, style, sample.Values, scale);
                        styledScale = scale;
                        (numberIndex, numberCount) = SpotTextBuilder.LocateElevation(style, sample.Values);
                    }
                    else
                    {
                        ReplaceElevation(text, spot, sample.Elevation, chooseNumber, result, ref numberIndex, ref numberCount);
                    }
                    text.Location = spot + offset;
                }

                // Nullable<T>.Equals: false when the stored handle is null or different.
                if (!link.FeatureLineHandle.Equals(featureLine.Handle))
                    result.Relinked++;

                LabelLink updated = link with { FeatureLineHandle = featureLine.Handle, TextHandle = text.Handle, LastScale = styledScale,
                                                NumberIndex = numberIndex, NumberCount = numberCount };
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
        /// Swaps the elevation number in the text and nothing else. Which number: the only one; or the one
        /// recorded last time, if the text still has the same count of numbers; otherwise the user is asked.
        /// </summary>
        // EDU: "ref" passes the caller's variables themselves, not copies, so the method can update them.
        private static void ReplaceElevation(MText text, Point3d spot, double elevation, Func<NumberQuestion, int>? chooseNumber,
                                             SyncResult result, ref int index, ref int count)
        {
            string contents = text.Contents;
            List<TextNumber> numbers = TextNumbers.Find(contents);

            int chosen;
            if (numbers.Count == 0)
            {
                result.Problems.Add($"{text.Handle}: the text has no number to update; left as is.");
                return;
            }
            if (numbers.Count == 1)
            {
                chosen = 0;
            }
            else if (numbers.Count == count && index >= 0 && index < count)
            {
                chosen = index;   // same layout as when it was last decided
            }
            else
            {
                chosen = chooseNumber == null ? -1 : chooseNumber(new NumberQuestion(
                    text.Handle.ToString(), spot, text.Text, numbers.Select(n => n.Text).ToList(),
                    SpotLabelFormatter.Format(elevation), index >= 0 && index < numbers.Count ? index : 0));
                if (chosen < 0 || chosen >= numbers.Count)
                {
                    result.Problems.Add($"{text.Handle}: several numbers in the text, none chosen; left as is.");
                    return;
                }
            }

            string updated = TextNumbers.Replace(contents, numbers[chosen], elevation);
            if (updated != contents)
                text.Contents = updated;
            index = chosen;
            count = numbers.Count;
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
