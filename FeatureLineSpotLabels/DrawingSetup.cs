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
    }
}
