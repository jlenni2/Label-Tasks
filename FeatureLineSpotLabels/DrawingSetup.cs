using Autodesk.AutoCAD.DatabaseServices;

namespace FeatureLineSpotLabels
{
    /// <summary>Creates drawing objects the labels depend on, if they're missing.</summary>
    internal static class DrawingSetup
    {
        public static void EnsureLayer(Database db, Transaction tr, string name)
        {
            var layers = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            if (layers.Has(name))
                return;

            layers.UpgradeOpen();
            var layer = new LayerTableRecord { Name = name };
            layers.Add(layer);
            tr.AddNewlyCreatedDBObject(layer, true);
        }

        /// <summary>Registers an XData app name. XData can't be written until its app name is in the RegApp table.</summary>
        public static void EnsureRegApp(Database db, Transaction tr, string appName)
        {
            var regApps = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
            if (regApps.Has(appName))
                return;

            // EDU: Open for read first, then UpgradeOpen only when a write is needed.
            // Opening for write locks the object, so it's best done only when required.
            regApps.UpgradeOpen();
            var record = new RegAppTableRecord { Name = appName };
            regApps.Add(record);
            tr.AddNewlyCreatedDBObject(record, true);
        }
    }
}
