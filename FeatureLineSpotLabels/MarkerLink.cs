using Autodesk.AutoCAD.DatabaseServices;

namespace FeatureLineSpotLabels
{
    /// <summary>
    /// The XData on a marker block reference: marks it as a spot label marker and points back to its label.
    /// </summary>
    /// <remarks>
    /// XData layout (schema version 1):
    ///   1001  "FLSPOTMARKER"   registered application name
    ///   1070  1                schema version
    ///   1005  handle           the label (MLeader) that owns this marker
    /// The label also stores the marker's handle. A marker is valid only when both point at each other;
    /// that two-way check is how Sync tells a real pair apart from a copy of just one of them.
    /// </remarks>
    internal static class MarkerLink
    {
        public const string AppName = "FLSPOTMARKER";
        private const short SchemaVersion = 1;

        public static void Write(Entity marker, Handle labelHandle)
        {
            using var buffer = new ResultBuffer(
                new TypedValue((int)DxfCode.ExtendedDataRegAppName, AppName),
                new TypedValue((int)DxfCode.ExtendedDataInteger16, SchemaVersion),
                new TypedValue((int)DxfCode.ExtendedDataHandle, labelHandle.ToString()));
            marker.XData = buffer;
        }

        /// <summary>False if the entity isn't a spot label marker. labelHandle is null if the back-link is unreadable.</summary>
        public static bool TryRead(Entity entity, out Handle? labelHandle)
        {
            labelHandle = null;
            using ResultBuffer? buffer = entity.GetXDataForApplication(AppName);
            if (buffer == null)
                return false;

            foreach (TypedValue value in buffer)
            {
                if (value.TypeCode == (short)DxfCode.ExtendedDataHandle)
                    labelHandle = LabelLink.ParseHandle(value.Value);
            }
            return true;
        }
    }
}
