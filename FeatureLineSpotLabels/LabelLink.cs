using System.Globalization;
using Autodesk.AutoCAD.DatabaseServices;

namespace FeatureLineSpotLabels
{
    /// <summary>
    /// Reads and writes the XData that marks an MLeader as a feature line spot label
    /// and records which feature line it belongs to.
    /// </summary>
    /// <remarks>
    /// XData layout (schema version 2):
    ///   1001  "FLSPOTLABEL"   registered application name (the tag)
    ///   1070  2               schema version, so later versions can read older labels
    ///   1005  handle          the linked feature line
    ///   1000  style name      Civil 3D spot elevation label style ("" = plain format). Added in version 2;
    ///                         version 1 labels read as having no style.
    /// </remarks>
    internal sealed class LabelLink
    {
        // EDU: XData is extra data attached to one entity, grouped under a registered app name.
        // It belongs to the entity, so COPY, COPYCLIP/PASTECLIP, MIRROR and ARRAY copy it automatically.
        // That's what makes copied labels stay recognized as feature line labels.
        public const string AppName = "FLSPOTLABEL";
        private const short SchemaVersion = 2;

        /// <summary>Linked feature line, or null if the link is missing or unreadable.</summary>
        public Handle? FeatureLineHandle { get; }

        /// <summary>Civil 3D label style name, or null for the plain format.</summary>
        public string? StyleName { get; }

        private LabelLink(Handle? featureLineHandle, string? styleName)
        {
            FeatureLineHandle = featureLineHandle;
            StyleName = styleName;
        }

        /// <summary>Registers the app name. XData can't be written until its app name is in the RegApp table.</summary>
        public static void EnsureRegApp(Database db, Transaction tr)
        {
            var regApps = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
            if (regApps.Has(AppName))
                return;

            // EDU: Open for read first, then UpgradeOpen only when a write is needed.
            // Opening for write locks the object, so it's best done only when required.
            regApps.UpgradeOpen();
            var record = new RegAppTableRecord { Name = AppName };
            regApps.Add(record);
            tr.AddNewlyCreatedDBObject(record, true);
        }

        /// <summary>Tags the entity and links it to a feature line. Entity must be open for write and in the database.</summary>
        public static void Write(Entity entity, Handle featureLineHandle, string? styleName)
        {
            // EDU: A 1005 (handle) code is a reference AutoCAD knows about: when objects are copied
            // between drawings, AutoCAD translates it instead of leaving a stale number behind.
            // Setting XData replaces only the apps named in the buffer; other programs' XData stays.
            // EDU: "using" disposes the ResultBuffer when the statement ends. It wraps native memory,
            // and Dispose releases that right away instead of waiting for the garbage collector.
            using var buffer = new ResultBuffer(
                new TypedValue((int)DxfCode.ExtendedDataRegAppName, AppName),
                new TypedValue((int)DxfCode.ExtendedDataInteger16, SchemaVersion),
                new TypedValue((int)DxfCode.ExtendedDataHandle, featureLineHandle.ToString()),
                new TypedValue((int)DxfCode.ExtendedDataAsciiString, styleName ?? ""));
            entity.XData = buffer;
        }

        /// <summary>Returns the link, or null if this entity isn't a feature line spot label.</summary>
        public static LabelLink? Read(Entity entity)
        {
            using ResultBuffer? buffer = entity.GetXDataForApplication(AppName);
            if (buffer == null)
                return null;   // not tagged: some other MLeader, which Sync must leave alone

            Handle? handle = null;
            string? styleName = null;
            foreach (TypedValue value in buffer)
            {
                if (value.TypeCode == (short)DxfCode.ExtendedDataHandle)
                    handle = ParseHandle(value.Value);
                else if (value.TypeCode == (short)DxfCode.ExtendedDataAsciiString && value.Value is string name && name.Length > 0)
                    styleName = name;
            }
            return new LabelLink(handle, styleName);
        }

        private static Handle? ParseHandle(object? raw)
        {
            // EDU: "is" with a variable name is pattern matching: it checks the type and casts in one step.
            // The value usually comes back as a hex string, but this also accepts a Handle to be safe.
            if (raw is Handle h)
                return h.Value == 0 ? null : h;

            if (raw is string text
                && long.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long number)
                && number != 0)
                return new Handle(number);

            return null;
        }
    }
}
