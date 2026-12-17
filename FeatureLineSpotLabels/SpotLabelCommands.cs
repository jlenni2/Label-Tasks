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
        /// <summary>
        /// Pick a feature line, then spots on it until Enter. Each spot gets a marker and a text
        /// placed at the label style's offset. The Palette option opens the palette instead.
        /// </summary>
        [CommandMethod("FLSPOT")]
        public void PlaceSpotLabel()
        {
            Document doc = AcApp.DocumentManager.MdiActiveDocument;
            Editor ed = doc.Editor;
            Database db = doc.Database;

            // EDU: Any exception that leaves a command method shows AutoCAD's crash dialog. Catching it
            // here turns it into a one-line message. Open transactions are rolled back by their "using".
            try
            {
                ed.WriteMessage($"\nLabel style: {CurrentStyles.LabelStyle ?? "<plain>"}, " +
                                $"marker: {CurrentStyles.MarkerStyle ?? "<none>"}.");

                // EDU: "[Palette]" in the prompt plus Keywords.Add makes a clickable option; typing P picks it.
                // The result's Status is then Keyword instead of OK.
                var entityOptions = new PromptEntityOptions("\nSelect feature line or [Palette]: ");
                entityOptions.SetRejectMessage("\nThat is not a feature line.");
                entityOptions.AddAllowedClass(typeof(FeatureLine), false);
                entityOptions.Keywords.Add("Palette");
                PromptEntityResult entityResult = ed.GetEntity(entityOptions);
                if (entityResult.Status == PromptStatus.Keyword)
                {
                    SpotPalette.Show();
                    return;
                }
                if (entityResult.Status != PromptStatus.OK)
                    return;

                if (CurrentStyles.MarkerStyle == null)
                {
                    ed.WriteMessage("\nFLSPOT needs a marker style first.");
                    ChooseMarkerStyle();
                    if (CurrentStyles.MarkerStyle == null)
                        return;
                }

                // EDU: Prompts return points in the current UCS; the database stores everything in WCS.
                // Transforming by the UCS matrix converts, so the tool still works in a rotated UCS.
                Matrix3d ucs = ed.CurrentUserCoordinateSystem;
                var spotOptions = new PromptPointOptions("\nPick spot on feature line <done>: ") { AllowNone = true };
                bool messagesShown = false;
                int placed = 0;

                // Keep asking until Enter/Esc. Each spot has its own transaction, so Esc keeps earlier labels.
                while (true)
                {
                    PromptPointResult spotResult = ed.GetPoint(spotOptions);
                    if (spotResult.Status != PromptStatus.OK)
                        break;
                    Point3d spotWcs = spotResult.Value.TransformBy(ucs);

                    // EDU: A Transaction groups database changes. Nothing is final until Commit; if an exception
                    // escapes, "using" disposes the transaction without committing and every change is rolled back.
                    using Transaction tr = db.TransactionManager.StartTransaction();

                    var featureLine = (FeatureLine)tr.GetObject(entityResult.ObjectId, OpenMode.ForRead);
                    SpotSample sample = FeatureLineSampler.Sample(featureLine, spotWcs);
                    // On the line in plan, at the picked point's Z so the marker and text stay flat.
                    var spot = new Point3d(sample.PointOnLine.X, sample.PointOnLine.Y, spotWcs.Z);

                    var styles = new SpotStyleResolver(db, tr);
                    ResolvedSpotStyle style = styles.Resolve(CurrentStyles.LabelStyle);
                    ResolvedMarker? marker = styles.ResolveMarker(CurrentStyles.MarkerStyle);
                    if (marker == null)
                    {
                        ed.WriteMessage($"\nMarker style \"{CurrentStyles.MarkerStyle}\" not found in this drawing. Pick another in the palette or with FLSPOTMARKER.");
                        return;
                    }

                    SpotLabelFactory.Create(db, tr, spot, sample.Values, featureLine.Handle, style, marker);
                    tr.Commit();
                    placed++;

                    // The style notes are the same for every spot, so print them once.
                    if (!messagesShown)
                    {
                        foreach (string message in styles.Messages)
                            ed.WriteMessage($"\n  {message}");
                        messagesShown = true;
                    }
                    ed.WriteMessage($"\nLabeled elevation {SpotLabelFormatter.Format(sample.Elevation)}.");
                }

                if (placed > 0)
                    ed.WriteMessage($"\nPlaced {placed} spot label(s).");
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage($"\nFLSPOT failed: {ex.Message}");
            }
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

            if (PickFromList(doc.Editor, "Spot elevation label styles", "plain elevation text",
                             styles, CurrentStyles.LabelStyle, out string? chosen))
            {
                CurrentStyles.LabelStyle = chosen;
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

            if (PickFromList(doc.Editor, "Marker styles", "keeps the current one: a marker is required",
                             styles, CurrentStyles.MarkerStyle, out string? chosen) && chosen != null)
            {
                CurrentStyles.MarkerStyle = chosen;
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

            try
            {
                Sync(doc);
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage($"\nFLSPOTSYNC failed: {ex.Message}");
            }
        }

        private static void Sync(Document doc)
        {
            Editor ed = doc.Editor;
            Database db = doc.Database;

            ObjectId[] ids;
            PromptSelectionResult preselected = ed.SelectImplied();
            if (preselected.Status == PromptStatus.OK)
            {
                // Markers or texts; SyncService maps a text to its marker and skips anything untagged.
                ids = preselected.Value.GetObjectIds();
            }
            else
            {
                // EDU: A SelectionFilter works like FILTER/QSELECT: only block references ("INSERT" is the
                // DXF name) carrying this app's XData match. Other blocks are never touched.
                var filter = new SelectionFilter(new[]
                {
                    new TypedValue((int)DxfCode.Start, "INSERT"),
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
            Report(ed, result);
        }

        /// <summary>Prints a sync's summary at the command line. Shared with the palette's Sync.</summary>
        internal static void Report(Editor ed, SyncResult result)
        {
            ed.WriteMessage($"\nSynced {result.Synced} label(s), {result.Relinked} relinked to a different feature line.");
            if (result.TextsCreated > 0)
                ed.WriteMessage($"\nCreated {result.TextsCreated} text(s) for markers that had none (copied alone, or text erased).");
            if (result.NotSpotLabels > 0)
                ed.WriteMessage($"\nIgnored {result.NotSpotLabels} selected object(s) that are not feature line spot labels.");
            foreach (string message in result.StyleMessages)
                ed.WriteMessage($"\n  {message}");
            if (result.NoFeatureLine > 0)
            {
                ed.WriteMessage($"\nSkipped {result.NoFeatureLine} label(s):");
                foreach (string problem in result.Problems)
                    ed.WriteMessage($"\n  {problem}");
            }
            if (result.OrphanTexts.Count > 0)
                ed.WriteMessage($"\n{result.OrphanTexts.Count} label text(s) have no marker (left as is): " +
                                string.Join(", ", result.OrphanTexts));
        }
    }
}
