using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;
// EDU: Two Application classes: Core.Application (no user interface, used for documents) and this one in
// AcMgd, which can show windows. ShowModalWindow is only on this one.
using AcUiApp = Autodesk.AutoCAD.ApplicationServices.Application;
using Choice = FeatureLineSpotLabels.SpotPaletteControl.Choice;
using ChoiceKind = FeatureLineSpotLabels.SpotPaletteControl.ChoiceKind;

// EDU: An assembly can name several command classes; each needs its own CommandClass attribute.
[assembly: CommandClass(typeof(FeatureLineSpotLabels.PaletteCommands))]

namespace FeatureLineSpotLabels
{
    /// <summary>
    /// The commands behind the palette's buttons. They can be typed too, but they only work while the
    /// palette is open on the active drawing.
    /// </summary>
    public class PaletteCommands
    {
        /// <summary>Select labels (markers or texts) in the drawing and add them to the palette's list.</summary>
        // EDU: NoHistory keeps these out of "repeat last command" (Enter/Space at an empty prompt),
        // so pressing Enter after a palette button repeats the last command you actually typed.
        [CommandMethod("FLSPOTPALADD", CommandFlags.NoHistory)]
        public void AddToPalette()
        {
            Document doc = AcApp.DocumentManager.MdiActiveDocument;
            Editor ed = doc.Editor;
            try
            {
                SpotPaletteControl? palette = PaletteFor(doc);
                if (palette == null)
                    return;

                // EDU: -4 codes are the logical operators of a selection filter, written as brackets:
                // (marker block with our XData) OR (MText with our text XData). Nothing else can be picked.
                var filter = new SelectionFilter(new[]
                {
                    new TypedValue(-4, "<OR"),
                        new TypedValue(-4, "<AND"),
                            new TypedValue((int)DxfCode.Start, "INSERT"),
                            new TypedValue((int)DxfCode.ExtendedDataRegAppName, LabelLink.AppName),
                        new TypedValue(-4, "AND>"),
                        new TypedValue(-4, "<AND"),
                            new TypedValue((int)DxfCode.Start, "MTEXT"),
                            new TypedValue((int)DxfCode.ExtendedDataRegAppName, TextLink.AppName),
                        new TypedValue(-4, "AND>"),
                    new TypedValue(-4, "OR>"),
                });
                var options = new PromptSelectionOptions { MessageForAdding = "\nSelect spot labels (marker or text): " };
                PromptSelectionResult selection = ed.GetSelection(options, filter);
                if (selection.Status != PromptStatus.OK)
                    return;

                Database db = doc.Database;
                var rows = new List<LabelRow>();
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    // A marker and its own text count once.
                    var markers = new HashSet<ObjectId>();
                    foreach (ObjectId id in selection.Value.GetObjectIds())
                    {
                        ObjectId markerId = LabelQuery.MarkerFor(db, tr, tr.GetObject(id, OpenMode.ForRead));
                        if (!markerId.IsNull && markers.Add(markerId))
                            rows.Add(LabelQuery.BuildRow(db, tr, markerId));
                    }
                    tr.Commit();
                }
                palette.AddRows(rows);
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage($"\nFLSPOTPALADD failed: {ex.Message}");
            }
        }

        /// <summary>Applies the palette's "change to" styles to the listed labels, then syncs every label.</summary>
        [CommandMethod("FLSPOTPALSYNC", CommandFlags.NoHistory)]
        public void SyncFromPalette()
        {
            Document doc = AcApp.DocumentManager.MdiActiveDocument;
            Editor ed = doc.Editor;
            try
            {
                SpotPaletteControl? palette = PaletteFor(doc);
                if (palette == null)
                    return;

                var (markerIds, labelChange, markerChange) = palette.GetPending();
                Database db = doc.Database;
                int changed = 0, missing = 0;
                // Only labels whose style the palette set get restyled; the rest only get new values.
                // Picking a style a label already has still counts: that's how to refresh it after
                // editing the Civil 3D style or changing the annotation scale.
                var restyleText = new HashSet<ObjectId>();
                var restyleMarker = new HashSet<ObjectId>();
                SyncResult result;

                // One transaction: the style changes and the sync are one undo step, and if anything
                // fails, neither is kept.
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    foreach (ObjectId id in markerIds)
                    {
                        // The list isn't live: a listed label may have been erased since it was added.
                        if (id.IsNull || id.IsErased || id.Database != db
                            || tr.GetObject(id, OpenMode.ForRead) is not BlockReference marker
                            || LabelLink.Read(marker) is not LabelLink link)
                        {
                            missing++;
                            continue;
                        }

                        if (labelChange is { Kind: ChoiceKind.Plain or ChoiceKind.Style })
                            restyleText.Add(id);
                        if (markerChange is { Kind: ChoiceKind.Style })
                            restyleMarker.Add(id);

                        LabelLink updated = link with
                        {
                            StyleName = Apply(labelChange, link.StyleName),
                            MarkerStyleName = Apply(markerChange, link.MarkerStyleName),
                        };
                        if (updated != link)
                        {
                            marker.UpgradeOpen();
                            updated.Write(marker);
                            changed++;
                        }
                    }

                    // ToList: AllMarkers reads model space lazily, and Sync changes it (it can add texts).
                    result = SyncService.Sync(db, tr, LabelQuery.AllMarkers(db, tr).ToList(), restyleText, restyleMarker,
                                              AskWhichNumber());
                    tr.Commit();
                }

                if (restyleText.Count + restyleMarker.Count > 0)
                    ed.WriteMessage($"\nRestyled {restyleText.Count} text(s) and {restyleMarker.Count} marker(s); {changed} changed style.");
                if (missing > 0)
                    ed.WriteMessage($"\nSkipped {missing} listed label(s) that no longer exist.");
                SpotLabelCommands.Report(ed, result);

                palette.AfterSync($"Synced {result.Synced} label(s); changed {changed}."
                                  + (missing > 0 ? $" {missing} listed label(s) no longer existed." : ""));
            }
            catch (OperationCanceledException)
            {
                // Thrown by the popup's Cancel sync. The transaction wasn't committed, so nothing changed.
                ed.WriteMessage("\nSync cancelled. Nothing was changed.");
                SpotPalette.Control?.SetStatus("Sync cancelled. Nothing was changed; the list is kept.");
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage($"\nFLSPOTPALSYNC failed: {ex.Message}");
            }
        }

        /// <summary>
        /// The question Sync asks when a label has several numbers: shows the popup, and remembers a
        /// "same choice for the rest" answer per count of numbers until this sync ends.
        /// </summary>
        // EDU: This returns a function. The lambda "captures" the remembered dictionary: each sync gets
        // a fresh dictionary, which lives as long as the function that uses it.
        private static Func<NumberQuestion, int> AskWhichNumber()
        {
            var remembered = new Dictionary<int, int>();   // count of numbers -> index to use (-1 = skip)
            return question =>
            {
                int count = question.Numbers.Count;
                if (remembered.TryGetValue(count, out int index))
                    return index;

                var window = new NumberChoiceWindow(question);
                AcUiApp.ShowModalWindow(window);
                switch (window.Result)
                {
                    case NumberChoiceWindow.Outcome.Replace:
                        index = window.ChosenIndex;
                        break;
                    case NumberChoiceWindow.Outcome.Skip:
                        index = -1;
                        break;
                    default:
                        // EDU: Throwing ends the sync from deep inside SyncService. The "using" transaction is
                        // disposed without Commit on the way out, which undoes everything the sync did.
                        throw new OperationCanceledException();
                }
                if (window.ApplyToRest)
                    remembered[count] = index;
                return index;
            };
        }

        /// <summary>The new style name for a "change to" choice. Keep (or nothing chosen) leaves it as it is.</summary>
        // EDU: A property pattern ({ Kind: ... }) checks the object isn't null and matches its property in one step.
        private static string? Apply(Choice? choice, string? current) => choice switch
        {
            { Kind: ChoiceKind.Plain } => null,        // no label style = plain format
            { Kind: ChoiceKind.Style } c => c.Value,
            _ => current,
        };

        /// <summary>The palette, if it's open on this drawing. Otherwise says why and returns null.</summary>
        private static SpotPaletteControl? PaletteFor(Document doc)
        {
            SpotPaletteControl? palette = SpotPalette.Control;
            if (palette == null || palette.Document != doc)
            {
                doc.Editor.WriteMessage("\nOpen the palette in this drawing first (FLSPOT, then Palette).");
                return null;
            }
            return palette;
        }
    }
}
