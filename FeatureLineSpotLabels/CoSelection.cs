using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;

namespace FeatureLineSpotLabels
{
    /// <summary>
    /// Selecting a spot label also selects its marker, and the other way round. Deselecting one
    /// (Shift+click) deselects its partner. Works on the "pickfirst" selection, i.e. objects clicked
    /// while no command is running, which is also what ERASE, MOVE etc. act on when started afterwards.
    /// </summary>
    /// <remarks>
    /// Not covered: objects picked at a command's "Select objects:" prompt (e.g. ERASE first, then pick).
    /// A marker left behind that way is removed by the next FLSPOTSYNC.
    /// </remarks>
    internal static class CoSelection
    {
        // EDU: An event is a list of methods AutoCAD calls when something happens. "+=" adds our method
        // to that list; "-=" removes it. Here: called every time the pickfirst selection changes.
        public static void Attach(Document doc) => doc.ImpliedSelectionChanged += OnImpliedSelectionChanged;

        public static void Detach(Document doc)
        {
            doc.ImpliedSelectionChanged -= OnImpliedSelectionChanged;
            s_lastSelection.Remove(doc);
        }

        // The selection as this class last saw (or set) it, per drawing. Comparing against it tells us
        // what the user just added or removed, and stops a loop: our own SetImpliedSelection fires the
        // event again, but then nothing has changed, so we do nothing.
        private static readonly Dictionary<Document, HashSet<ObjectId>> s_lastSelection = new();

        private static void OnImpliedSelectionChanged(object? sender, EventArgs e)
        {
            // EDU: An exception escaping an event handler can take AutoCAD down, because there's no
            // command around it to catch it. Co-selection is a convenience, so on any error it does nothing.
            try
            {
                if (sender is Document doc && string.IsNullOrEmpty(doc.CommandInProgress))
                    Update(doc);
            }
            catch (System.Exception)
            {
            }
        }

        private static void Update(Document doc)
        {
            Editor ed = doc.Editor;
            PromptSelectionResult implied = ed.SelectImplied();
            var current = implied.Status == PromptStatus.OK
                ? new HashSet<ObjectId>(implied.Value.GetObjectIds())
                : new HashSet<ObjectId>();

            HashSet<ObjectId> last = s_lastSelection.TryGetValue(doc, out var previous) ? previous : new HashSet<ObjectId>();
            // EDU: Except is LINQ set subtraction: items in the first collection that aren't in the second.
            List<ObjectId> added = current.Except(last).ToList();
            List<ObjectId> removed = last.Except(current).ToList();

            var wanted = new HashSet<ObjectId>(current);
            Database db = doc.Database;
            using (Transaction tr = db.TransactionManager.StartOpenCloseTransaction())
            {
                foreach (ObjectId id in added)
                {
                    if (FindPartner(db, tr, id) is ObjectId partner)
                        wanted.Add(partner);
                }
                foreach (ObjectId id in removed)
                {
                    if (FindPartner(db, tr, id) is ObjectId partner)
                        wanted.Remove(partner);
                }
                tr.Commit();
            }

            s_lastSelection[doc] = wanted;
            if (!wanted.SetEquals(current))
                ed.SetImpliedSelection(wanted.ToArray());
        }

        /// <summary>A label's marker or a marker's label, or null for anything else.</summary>
        private static ObjectId? FindPartner(Database db, Transaction tr, ObjectId id)
        {
            if (id.IsNull || id.IsErased)
                return null;

            // Check the class name first, so ordinary objects in a big selection are never opened.
            string dxfName = id.ObjectClass.DxfName;
            Handle? partnerHandle;
            if (dxfName == "MULTILEADER")
            {
                var label = (Entity)tr.GetObject(id, OpenMode.ForRead);
                partnerHandle = LabelLink.Read(label)?.MarkerHandle;
            }
            else if (dxfName == "INSERT")
            {
                var reference = (Entity)tr.GetObject(id, OpenMode.ForRead);
                if (!MarkerLink.TryRead(reference, out partnerHandle))
                    return null;
            }
            else
            {
                return null;
            }

            if (partnerHandle is not Handle handle
                || !db.TryGetObjectId(handle, out ObjectId partnerId)
                || partnerId.IsNull || partnerId.IsErased)
                return null;
            return partnerId;
        }
    }
}
