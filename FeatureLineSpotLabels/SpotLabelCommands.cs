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
        /// <summary>Pick a feature line, a spot on it, and a text location.</summary>
        [CommandMethod("FLSPOT")]
        public void PlaceSpotLabel()
        {
            Document doc = AcApp.DocumentManager.MdiActiveDocument;
            Editor ed = doc.Editor;
            Database db = doc.Database;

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

            SpotLabelFactory.Create(db, tr, arrow, textWcs, sample.Elevation, featureLine.Handle);
            tr.Commit();

            ed.WriteMessage($"\nLabeled {SpotLabelFormatter.Format(sample.Elevation)}.");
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
            if (result.MultipleLeaders > 0 || result.NoFeatureLine > 0)
            {
                ed.WriteMessage($"\nSkipped {result.MultipleLeaders + result.NoFeatureLine} label(s) (handles listed):");
                foreach (string problem in result.Problems)
                    ed.WriteMessage($"\n  {problem}");
            }
        }
    }
}
