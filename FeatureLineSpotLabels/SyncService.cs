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
        public int NotSpotLabels;
        public int MultipleLeaders;
        public int NoFeatureLine;
        public int MarkersRemoved;
        public List<string> Problems { get; } = new();

        /// <summary>Style translation notes, from SpotStyleResolver.</summary>
        public List<string> StyleMessages { get; } = new();
    }

    /// <summary>
    /// Snaps each label's arrowhead onto its feature line, recomputes the elevation, rewrites the text,
    /// moves the text and marker with the point, and cleans up markers whose label is gone.
    /// </summary>
    /// <remarks>
    /// Which feature line a label belongs to:
    ///   1. If another feature line is closer to the arrowhead than the linked one (by more than
    ///      RelinkTolerance) and within SearchRadius, relink to it. This covers copies and labels
    ///      dragged to a different line.
    ///   2. Otherwise, if the linked feature line still exists, snap back onto it.
    ///   3. Otherwise (link missing, e.g. pasted from another drawing), link to the nearest
    ///      feature line within SearchRadius.
    ///   4. Otherwise report the label and leave it unchanged.
    /// </remarks>
    internal static class SyncService
    {
        public static SyncResult Sync(Database db, Transaction tr, IEnumerable<ObjectId> labelIds)
        {
            var result = new SyncResult();
            List<ObjectId> featureLineIds = FindModelSpaceFeatureLines(db, tr);
            var styles = new SpotStyleResolver(db, tr);

            foreach (ObjectId id in labelIds)
            {
                // EDU: "is not MLeader leader" checks the type and, when it matches, gives a typed variable to use.
                // Anything that isn't an MLeader is skipped instead of causing a cast exception.
                DBObject selected = tr.GetObject(id, OpenMode.ForRead);
                if (selected is BlockReference markerRef && MarkerLink.TryRead(markerRef, out _))
                    continue;   // a label's marker, co-selected with it: handled through its label
                if (selected is not MLeader leader)
                {
                    result.NotSpotLabels++;
                    continue;
                }

                LabelLink? link = LabelLink.Read(leader);
                if (link == null)
                {
                    result.NotSpotLabels++;   // an MLeader this tool didn't make: leave it alone
                    continue;
                }

                // EDU: An MLeader holds "leaders" (groups, e.g. one each side of the text), and each leader
                // holds leader lines. Count the lines across all leaders. These methods predate generics and
                // return an untyped ArrayList; "foreach (int ...)" casts each item.
                var lineIndexes = new List<int>();
                foreach (int leaderIndex in leader.GetLeaderIndexes())
                    foreach (int index in leader.GetLeaderLineIndexes(leaderIndex))
                        lineIndexes.Add(index);
                if (lineIndexes.Count != 1)
                {
                    result.MultipleLeaders++;
                    result.Problems.Add($"{leader.Handle}: has {lineIndexes.Count} leader lines, expected 1.");
                    continue;
                }
                int lineIndex = lineIndexes[0];
                Point3d arrow = leader.GetFirstVertex(lineIndex);

                // The text keeps its offset from the spot, so it follows the point when the feature line
                // moves, and a label you nudged aside stays nudged aside.
                Vector3d textOffset = leader.MText.Location - arrow;

                FeatureLine? featureLine = ChooseFeatureLine(db, tr, link, arrow, featureLineIds, out SpotSample sample);
                if (featureLine == null)
                {
                    result.NoFeatureLine++;
                    result.Problems.Add($"{leader.Handle}: no feature line within {SpotLabelSettings.SearchRadius} units.");
                    continue;
                }

                leader.UpgradeOpen();

                // Keep the arrowhead's own Z so the MLeader stays flat in its plane; only X and Y move.
                var spot = new Point3d(sample.PointOnLine.X, sample.PointOnLine.Y, arrow.Z);
                leader.SetFirstVertex(lineIndex, spot);

                // Re-applies the label style at the current annotation scale and rewrites the text.
                ResolvedMarker? marker = styles.ResolveMarker(link.MarkerStyleName);
                SpotLabelStyler.Apply(leader, styles.Resolve(link.StyleName), sample.Values, marker != null);
                SpotLabelFactory.KeepTextAt(leader, spot + textOffset);

                // Moves the label's marker, or creates one for a label copied without its marker.
                Handle? markerHandle = MarkerBuilder.SyncMarker(db, tr, leader, link, marker, spot);

                // Nullable<T>.Equals: false when the stored handle is null or different.
                if (!link.FeatureLineHandle.Equals(featureLine.Handle))
                    result.Relinked++;

                LabelLink updated = link with { FeatureLineHandle = featureLine.Handle, MarkerHandle = markerHandle };
                // EDU: Records compare by value, so "!=" is true only if a property actually changed.
                if (updated != link)
                {
                    DrawingSetup.EnsureRegApp(db, tr, LabelLink.AppName);
                    updated.Write(leader);
                }
                result.Synced++;
            }

            // After every label has its marker, anything still unclaimed is an orphan.
            result.MarkersRemoved = MarkerBuilder.RemoveOrphans(db, tr);
            result.StyleMessages.AddRange(styles.Messages);
            return result;
        }

        private static FeatureLine? ChooseFeatureLine(Database db, Transaction tr, LabelLink link, Point3d arrow,
                                                      List<ObjectId> featureLineIds, out SpotSample sample)
        {
            FeatureLine? linked = OpenLinkedFeatureLine(db, tr, link);
            SpotSample linkedSample = linked != null ? FeatureLineSampler.Sample(linked, arrow) : default;

            FeatureLine? nearest = null;
            SpotSample nearestSample = default;
            foreach (ObjectId id in featureLineIds)
            {
                var candidate = (FeatureLine)tr.GetObject(id, OpenMode.ForRead);
                SpotSample s = FeatureLineSampler.Sample(candidate, arrow);
                if (nearest == null || s.PlanDistance < nearestSample.PlanDistance)
                {
                    nearest = candidate;
                    nearestSample = s;
                }
            }

            bool nearestInRange = nearest != null && nearestSample.PlanDistance <= SpotLabelSettings.SearchRadius;

            // Rule 1: a different line is clearly closer and in range.
            if (nearestInRange && (linked == null
                    || nearestSample.PlanDistance < linkedSample.PlanDistance - SpotLabelSettings.RelinkTolerance))
            {
                sample = nearestSample;   // also covers rule 3 (no linked line)
                return nearest;
            }

            // Rule 2: stay on the linked line.
            if (linked != null)
            {
                sample = linkedSample;
                return linked;
            }

            // Rule 4: nothing to attach to.
            sample = default;
            return null;
        }

        private static FeatureLine? OpenLinkedFeatureLine(Database db, Transaction tr, LabelLink link)
        {
            if (link.FeatureLineHandle is not Handle handle)
                return null;

            // The handle might not exist (deleted line, or a label pasted from another drawing),
            // might point at something erased, or in theory at a non-feature-line object.
            if (!db.TryGetObjectId(handle, out ObjectId id) || id.IsNull || id.IsErased)
                return null;

            return tr.GetObject(id, OpenMode.ForRead) as FeatureLine;
        }

        private static List<ObjectId> FindModelSpaceFeatureLines(Database db, Transaction tr)
        {
            // EDU: Every ObjectId knows its object's class (an RXClass) without opening the object.
            // Checking ObjectClass first avoids opening every line, block and text in model space.
            RXClass featureLineClass = RXObject.GetClass(typeof(FeatureLine));

            var modelSpace = (BlockTableRecord)tr.GetObject(
                SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);

            var ids = new List<ObjectId>();
            foreach (ObjectId id in modelSpace)
            {
                if (id.ObjectClass.IsDerivedFrom(featureLineClass))
                    ids.Add(id);
            }
            return ids;
        }
    }
}
