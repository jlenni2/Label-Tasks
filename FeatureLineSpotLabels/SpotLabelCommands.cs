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
        /// Pick spots until Enter. Each pick snaps to the nearest point on the nearest feature line and gets a
        /// marker, and a text at the label style's offset. The Palette option opens the palette instead.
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
                                $"marker: {CurrentStyles.MarkerStyle ?? "<none>"}. Change them in the palette.");

                // EDU: "[Palette]" in the prompt plus Keywords.Add makes a clickable option; typing P picks it.
                // The result's Status is then Keyword instead of OK. AllowNone lets Enter end the command.
                var spotOptions = new PromptPointOptions("\nPick spot or [Palette] <done>: ") { AllowNone = true };
                spotOptions.Keywords.Add("Palette");

                // EDU: Prompts return points in the current UCS; the database stores everything in WCS.
                // Transforming by the UCS matrix converts, so the tool still works in a rotated UCS.
                Matrix3d ucs = ed.CurrentUserCoordinateSystem;
                bool messagesShown = false;
                int placed = 0;

                // Keep asking until Enter/Esc. Each spot has its own transaction, so Esc keeps earlier labels.
                while (true)
                {
                    PromptPointResult spotResult = ed.GetPoint(spotOptions);
                    if (spotResult.Status == PromptStatus.Keyword)
                    {
                        SpotPalette.Show();
                        break;
                    }
                    if (spotResult.Status != PromptStatus.OK)
                        break;

                    // The marker style is required, and is picked in the palette.
                    if (CurrentStyles.MarkerStyle == null)
                    {
                        ed.WriteMessage("\nPick a marker style in the palette first, then run FLSPOT again.");
                        SpotPalette.Show();
                        break;
                    }

                    Point3d pickWcs = spotResult.Value.TransformBy(ucs);

                    // EDU: A Transaction groups database changes. Nothing is final until Commit; if an exception
                    // escapes, "using" disposes the transaction without committing and every change is rolled back.
                    using Transaction tr = db.TransactionManager.StartTransaction();

                    // Feature lines are found again for every pick, in case one was added or erased in between.
                    FeatureLine? featureLine = FeatureLineSampler.Nearest(
                        tr, FeatureLineSampler.FindModelSpaceFeatureLines(db, tr), pickWcs, null, out SpotSample sample);
                    if (featureLine == null)
                    {
                        ed.WriteMessage("\nThis drawing has no feature lines in model space.");
                        break;
                    }
                    // On the line in plan, at the picked point's Z so the marker and text stay flat.
                    var spot = new Point3d(sample.PointOnLine.X, sample.PointOnLine.Y, pickWcs.Z);

                    var styles = new SpotStyleResolver(db, tr);
                    ResolvedSpotStyle style = styles.Resolve(CurrentStyles.LabelStyle);
                    ResolvedMarker? marker = styles.ResolveMarker(CurrentStyles.MarkerStyle);
                    if (marker == null)
                    {
                        ed.WriteMessage($"\nMarker style \"{CurrentStyles.MarkerStyle}\" isn't in this drawing. Pick another in the palette.");
                        SpotPalette.Show();
                        break;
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

        /// <summary>Prints a sync's summary at the command line. Used by the palette's Sync.</summary>
        internal static void Report(Editor ed, SyncResult result)
        {
            ed.WriteMessage($"\nSynced {result.Synced} label(s), {result.Relinked} moved to a different feature line.");
            if (result.TextsCreated > 0)
                ed.WriteMessage($"\nCreated {result.TextsCreated} text(s) for markers that had none (copied alone, or text erased).");
            if (result.NotSpotLabels > 0)
                ed.WriteMessage($"\nIgnored {result.NotSpotLabels} selected object(s) that are not feature line spot labels.");
            foreach (string message in result.StyleMessages)
                ed.WriteMessage($"\n  {message}");
            if (result.Problems.Count > 0)
            {
                ed.WriteMessage($"\n{result.Problems.Count} label(s) not fully updated (handles listed):");
                foreach (string problem in result.Problems)
                    ed.WriteMessage($"\n  {problem}");
            }
            if (result.OrphanTexts.Count > 0)
                ed.WriteMessage($"\n{result.OrphanTexts.Count} label text(s) have no marker (left as is): " +
                                string.Join(", ", result.OrphanTexts));
        }
    }
}
