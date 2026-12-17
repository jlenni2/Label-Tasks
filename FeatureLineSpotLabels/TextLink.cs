using Autodesk.AutoCAD.DatabaseServices;

namespace FeatureLineSpotLabels
{
    /// <summary>
    /// The XData on a spot label's text (MText): marks it as label text and points back to its marker.
    /// </summary>
    /// <remarks>
    /// XData layout (schema version 1):
    ///   1001  "FLSPOTTEXT"   registered application name
    ///   1070  1              schema version
    ///   1005  handle         the marker that owns this text
    /// The marker also stores the text's handle. Text belongs to a marker only when both point at each
    /// other; that two-way check is how Sync tells a real pair apart from a copy of just one of them.
    /// </remarks>
    internal static class TextLink
    {
        public const string AppName = "FLSPOTTEXT";
        private const short SchemaVersion = 1;

        public static void Write(Entity text, Handle markerHandle)
        {
            using var buffer = new ResultBuffer(
                new TypedValue((int)DxfCode.ExtendedDataRegAppName, AppName),
                new TypedValue((int)DxfCode.ExtendedDataInteger16, SchemaVersion),
                new TypedValue((int)DxfCode.ExtendedDataHandle, markerHandle.ToString()));
            text.XData = buffer;
        }

        /// <summary>False if the entity isn't label text. markerHandle is null if the back-link is unreadable.</summary>
        public static bool TryRead(Entity entity, out Handle? markerHandle)
        {
            markerHandle = null;
            using ResultBuffer? buffer = entity.GetXDataForApplication(AppName);
            if (buffer == null)
                return false;

            foreach (TypedValue value in buffer)
            {
                if (value.TypeCode == (short)DxfCode.ExtendedDataHandle)
                    markerHandle = LabelLink.ParseHandle(value.Value);
            }
            return true;
        }
    }
}
