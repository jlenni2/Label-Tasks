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
        // It lasts for the AutoCAD session and is shared by all open drawings.
        /// <summary>Civil 3D label style used by FLSPOT, or null for the plain format.</summary>
        private static string? s_currentStyleName;

        /// <summary>Pick a feature line, a spot on it, and a text location.</summary>
        [CommandMethod("FLSPOT")]
        public void PlaceSpotLabel()
        {
            Document doc = AcApp.DocumentManager.MdiActiveDocument;
            Editor ed = doc.Editor;
            Database db = doc.Database;

            ed.WriteMessage($"\nLabel style: {s_currentStyleName ?? "<none>"} (FLSPOTSTYLE to change).");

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

            // Arrowhead: on the line in plan, at the picked point's Z so the MLeader stays flat.
            var arrow = new Point3d(sample.PointOnLine.X, sample.PointOnLine.Y, spotWcs.Z);

            var textOptions = new PromptPointOptions("\nPick label location: ")
            {
                UseBasePoint = true,                            // rubber-band line from the arrowhead
                BasePoint = arrow.TransformBy(ucs.Inverse())    // the base point is given in UCS
            };
            PromptPointResult textResult = ed.GetPoint(textOptions);
            if (textResult.Status != PromptStatus.OK)
                return;   // tr is disposed without Commit, so nothing is changed
            Point3d textWcs = textResult.Value.TransformBy(ucs);

            var styles = new SpotStyleResolver(db, tr);
            ResolvedSpotStyle? style = styles.Resolve(s_currentStyleName);

            SpotLabelFactory.Create(db, tr, arrow, textWcs, sample.Values, featureLine.Handle, style);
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
            Editor ed = doc.Editor;
            Database db = doc.Database;

            List<(string Name, ObjectId Id)> styles;
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                styles = LabelStyleReader.ListSpotElevationStyles(db, tr);
                tr.Commit();
            }

            ed.WriteMessage("\nSpot elevation label styles:");
            ed.WriteMessage("\n  0. <none> (plain elevation, current MLeader style)");
            int currentNumber = 0;
            for (int i = 0; i < styles.Count; i++)
            {
                bool isCurrent = string.Equals(styles[i].Name, s_currentStyleName, StringComparison.OrdinalIgnoreCase);
                if (isCurrent)
                    currentNumber = i + 1;
                ed.WriteMessage($"\n  {i + 1}. {styles[i].Name}{(isCurrent ? "  (current)" : "")}");
            }

            var options = new PromptIntegerOptions($"\nStyle number <{currentNumber}>: ")
            {
                AllowNone = true,   // Enter keeps the current style
                LowerLimit = 0,
                UpperLimit = styles.Count
            };
            PromptIntegerResult result = ed.GetInteger(options);
            if (result.Status != PromptStatus.OK)
                return;

            s_currentStyleName = result.Value == 0 ? null : styles[result.Value - 1].Name;
            ed.WriteMessage($"\nFLSPOT will use: {s_currentStyleName ?? "<none>"}. Existing labels keep their own style.");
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
