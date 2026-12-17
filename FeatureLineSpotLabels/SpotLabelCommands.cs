using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;
using FeatureLine = Autodesk.Civil.DatabaseServices.FeatureLine;

// EDU: This assembly-level attribute tells AutoCAD which class holds the commands, so it doesn't
// have to scan every type in the DLL when it loads.
[assembly: CommandClass(typeof(FeatureLineSpotLabels.SpotLabelCommands))]

namespace FeatureLineSpotLabels
{
    public class SpotLabelCommands
    {
        // EDU: A static field belongs to the class, not to one object, so it survives between command runs.
        // AutoCAD may create a new SpotLabelCommands object per document, which would lose an instance field.
        // These last for the AutoCAD session and are shared by all open drawings.
        /// <summary>Civil 3D label style used by FLSPOT, or null for the plain format.</summary>
        private static string? s_currentStyleName;
        /// <summary>Civil 3D marker style used by FLSPOT, or null for no marker (visible leader instead).</summary>
        private static string? s_currentMarkerStyleName;

        /// <summary>Pick a feature line, a spot on it, and a text location (Enter for the style's default).</summary>
        [CommandMethod("FLSPOT")]
        public void PlaceSpotLabel()
        {
            Document doc = AcApp.DocumentManager.MdiActiveDocument;
            Editor ed = doc.Editor;
            Database db = doc.Database;

            ed.WriteMessage($"\nLabel style: {s_currentStyleName ?? "<none>"} (FLSPOTSTYLE), " +
                            $"marker: {s_currentMarkerStyleName ?? "<none>"} (FLSPOTMARKER).");

            var entityOptions = new PromptEntityOptions("\nSelect feature line: ");
            entityOptions.SetRejectMessage("\nThat is not a feature line.");
            entityOptions.AddAllowedClass(typeof(FeatureLine), false);
            PromptEntityResult entityResult = ed.GetEntity(entityOptions);
            if (entityResult.Status != PromptStatus.OK)
                return;

            PromptPointResult spotResult = ed.GetPoint("\nPick spot on feature line: ");
            if (spotResult.Status != PromptStatus.OK)
                return;

            // EDU: Prompts return points in the current UCS; the database stores everything in WCS.
            // Transforming by the UCS matrix converts, so the tool still works in a rotated UCS.
            Matrix3d ucs = ed.CurrentUserCoordinateSystem;
            Point3d spotWcs = spotResult.Value.TransformBy(ucs);

            // EDU: A Transaction groups database changes. Nothing is final until Commit; if an exception
            // escapes, "using" disposes the transaction without committing and every change is rolled back.
            using Transaction tr = db.TransactionManager.StartTransaction();

            var featureLine = (FeatureLine)tr.GetObject(entityResult.ObjectId, OpenMode.ForRead);
            SpotSample sample = FeatureLineSampler.Sample(featureLine, spotWcs);

            // The spot: on the line in plan, at the picked point's Z so the MLeader stays flat.
            var spot = new Point3d(sample.PointOnLine.X, sample.PointOnLine.Y, spotWcs.Z);

            var styles = new SpotStyleResolver(db, tr);
            ResolvedSpotStyle? style = styles.Resolve(s_currentStyleName);
            ResolvedMarker? marker = styles.ResolveMarker(s_currentMarkerStyleName);

            var textOptions = new PromptPointOptions(style != null
                ? "\nPick label location <style default>: "
                : "\nPick label location: ")
            {
                UseBasePoint = true,                            // rubber-band line from the spot
                BasePoint = spot.TransformBy(ucs.Inverse()),    // the base point is given in UCS
                AllowNone = style != null                       // Enter = the label style's own offset
            };
            PromptPointResult textResult = ed.GetPoint(textOptions);
            Point3d textWcs;
            if (textResult.Status == PromptStatus.OK)
                textWcs = textResult.Value.TransformBy(ucs);
            else if (textResult.Status == PromptStatus.None && style != null)
                textWcs = spot + style.ModelOffset;
            else
                return;   // tr is disposed without Commit, so nothing is changed

            SpotLabelFactory.Create(db, tr, spot, textWcs, sample.Values, featureLine.Handle, style, marker);
            tr.Commit();

            foreach (string message in styles.Messages)
                ed.WriteMessage($"\n  {message}");
            ed.WriteMessage($"\nLabeled elevation {SpotLabelFormatter.Format(sample.Elevation)}.");
        }

        /// <summary>Lists the drawing's spot elevation label styles and sets the one FLSPOT uses.</summary>
        [CommandMethod("FLSPOTSTYLE")]
        public void ChooseSpotStyle()
        {
            Document doc = AcApp.DocumentManager.MdiActiveDocument;
            Database db = doc.Database;

            List<(string Name, ObjectId Id)> styles;
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                styles = LabelStyleReader.ListSpotElevationStyles(db, tr);
                tr.Commit();
            }

            if (PickFromList(doc.Editor, "Spot elevation label styles", "plain elevation, current MLeader style",
                             styles, s_currentStyleName, out string? chosen))
            {
                s_currentStyleName = chosen;
                doc.Editor.WriteMessage($"\nFLSPOT will use label style: {chosen ?? "<none>"}. Existing labels keep their own.");
            }
        }

        /// <summary>Lists the drawing's marker styles and sets the one FLSPOT uses.</summary>
        [CommandMethod("FLSPOTMARKER")]
        public void ChooseMarkerStyle()
        {
            Document doc = AcApp.DocumentManager.MdiActiveDocument;
            Database db = doc.Database;

            List<(string Name, ObjectId Id)> styles;
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                styles = MarkerStyleReader.ListMarkerStyles(db, tr);
                tr.Commit();
            }

            if (PickFromList(doc.Editor, "Marker styles", "no marker, visible leader instead",
                             styles, s_currentMarkerStyleName, out string? chosen))
            {
                s_currentMarkerStyleName = chosen;
                doc.Editor.WriteMessage($"\nFLSPOT will use marker style: {chosen ?? "<none>"}. Existing labels keep their own.");
            }
        }

        /// <summary>
        /// Prints a numbered list (0 = none) and asks for a number. Returns false if cancelled or Enter
        /// was pressed (keep the current choice); chosen is null when 0 was picked.
        /// </summary>
        // EDU: Shared by FLSPOTSTYLE and FLSPOTMARKER. When two commands repeat the same steps, one helper
        // method keeps them identical and means a fix only has to be made once.
        private static bool PickFromList(Editor ed, string title, string noneMeaning,
                                         List<(string Name, ObjectId Id)> items, string? current, out string? chosen)
        {
            chosen = null;
            ed.WriteMessage($"\n{title}:");
            ed.WriteMessage($"\n  0. <none> ({noneMeaning})");
            int currentNumber = 0;
            for (int i = 0; i < items.Count; i++)
            {
                bool isCurrent = string.Equals(items[i].Name, current, StringComparison.OrdinalIgnoreCase);
                if (isCurrent)
                    currentNumber = i + 1;
                ed.WriteMessage($"\n  {i + 1}. {items[i].Name}{(isCurrent ? "  (current)" : "")}");
            }

            var options = new PromptIntegerOptions($"\nNumber <{currentNumber}>: ")
            {
                AllowNone = true,   // Enter keeps the current choice
                LowerLimit = 0,
                UpperLimit = items.Count
            };
            PromptIntegerResult result = ed.GetInteger(options);
            if (result.Status != PromptStatus.OK)
                return false;

            chosen = result.Value == 0 ? null : items[result.Value - 1].Name;
            return true;
        }

        /// <summary>
        /// Syncs spot labels. Labels selected before running the command are synced;
        /// with nothing selected, every spot label in the drawing is synced.
        /// </summary>
        // EDU: CommandFlags.UsePickSet lets the command see what was selected before it started
        // (the "pickfirst" selection), the same way ERASE works on pre-selected objects.
        [CommandMethod("FLSPOTSYNC", CommandFlags.UsePickSet)]
        public void SyncSpotLabels()
        {
            Document doc = AcApp.DocumentManager.MdiActiveDocument;
            Editor ed = doc.Editor;
            Database db = doc.Database;

            ObjectId[] ids;
            PromptSelectionResult preselected = ed.SelectImplied();
            if (preselected.Status == PromptStatus.OK)
            {
                ids = preselected.Value.GetObjectIds();   // SyncService skips anything untagged
            }
            else
            {
                // EDU: A SelectionFilter works like FILTER/QSELECT: only MLeaders ("MULTILEADER" is the
                // DXF name) carrying this app's XData match. Other MLeaders are never touched.
                var filter = new SelectionFilter(new[]
                {
                    new TypedValue((int)DxfCode.Start, "MULTILEADER"),
                    new TypedValue((int)DxfCode.ExtendedDataRegAppName, LabelLink.AppName)
                });
                PromptSelectionResult all = ed.SelectAll(filter);
                if (all.Status != PromptStatus.OK)
                {
                    ed.WriteMessage("\nNo feature line spot labels found.");
                    return;
                }
                ids = all.Value.GetObjectIds();
            }

            SyncResult result;
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                result = SyncService.Sync(db, tr, ids);
                tr.Commit();
            }

            ed.WriteMessage($"\nSynced {result.Synced} label(s), {result.Relinked} relinked to a different feature line.");
            if (result.MarkersRemoved > 0)
                ed.WriteMessage($"\nRemoved {result.MarkersRemoved} marker(s) with no label.");
            if (result.NotSpotLabels > 0)
                ed.WriteMessage($"\nIgnored {result.NotSpotLabels} selected object(s) that are not feature line spot labels.");
            foreach (string message in result.StyleMessages)
                ed.WriteMessage($"\n  {message}");
            if (result.MultipleLeaders > 0 || result.NoFeatureLine > 0)
            {
                ed.WriteMessage($"\nSkipped {result.MultipleLeaders + result.NoFeatureLine} label(s) (handles listed):");
                foreach (string problem in result.Problems)
                    ed.WriteMessage($"\n  {problem}");
            }
        }
    }
}
