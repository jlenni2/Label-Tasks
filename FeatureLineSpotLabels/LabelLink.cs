using System;
using System.Collections.Generic;
using System.Globalization;
using Autodesk.AutoCAD.DatabaseServices;

namespace FeatureLineSpotLabels
{
    /// <summary>
    /// The XData on a spot label MLeader: marks it as a spot label and records what it's linked to.
    /// </summary>
    /// <remarks>
    /// XData layout (schema version 3). Values are read by order within their type, so older labels still read:
    ///   1001  "FLSPOTLABEL"   registered application name (the tag)
    ///   1070  3               schema version
    ///   1005  handle          the linked feature line                      (all versions)
    ///   1000  style name      Civil 3D label style, "" = plain format      (version 2+)
    ///   1000  marker style    Civil 3D marker style, "" = no marker        (version 3+)
    ///   1005  handle          this label's marker block reference          (version 3+, only if it has one)
    /// </remarks>
    // EDU: A "record" class gets value equality (two records with equal properties are ==) and "with"
    // expressions, which copy a record while changing some properties: link with { MarkerHandle = h }.
    internal sealed record LabelLink(Handle? FeatureLineHandle, string? StyleName, Handle? MarkerHandle, string? MarkerStyleName)
    {
        // EDU: XData is extra data attached to one entity, grouped under a registered app name.
        // It belongs to the entity, so COPY, COPYCLIP/PASTECLIP, MIRROR and ARRAY copy it automatically.
        // That's what makes copied labels stay recognized as feature line labels.
        public const string AppName = "FLSPOTLABEL";
        private const short SchemaVersion = 3;

        /// <summary>Writes this link to the entity. Entity must be open for write, in the database, and AppName registered.</summary>
        public void Write(Entity entity)
        {
            if (FeatureLineHandle is not Handle featureLine)
                throw new InvalidOperationException("A spot label must be linked to a feature line before it's written.");

            var values = new List<TypedValue>
            {
                new((int)DxfCode.ExtendedDataRegAppName, AppName),
                new((int)DxfCode.ExtendedDataInteger16, SchemaVersion),
                // EDU: A 1005 (handle) code is a reference AutoCAD knows about: when objects are copied together,
                // AutoCAD translates it to the copy's handle instead of leaving the original's number behind.
                new((int)DxfCode.ExtendedDataHandle, featureLine.ToString()),
                new((int)DxfCode.ExtendedDataAsciiString, StyleName ?? ""),
                new((int)DxfCode.ExtendedDataAsciiString, MarkerStyleName ?? ""),
            };
            if (MarkerHandle is Handle marker)
                values.Add(new TypedValue((int)DxfCode.ExtendedDataHandle, marker.ToString()));

            // EDU: "using" disposes the ResultBuffer when the statement ends. It wraps native memory,
            // and Dispose releases that right away instead of waiting for the garbage collector.
            // Setting XData replaces only the apps named in the buffer; other programs' XData stays.
            using var buffer = new ResultBuffer(values.ToArray());
            entity.XData = buffer;
        }

        /// <summary>Returns the link, or null if this entity isn't a feature line spot label.</summary>
        public static LabelLink? Read(Entity entity)
        {
            using ResultBuffer? buffer = entity.GetXDataForApplication(AppName);
            if (buffer == null)
                return null;   // not tagged: some other MLeader, which Sync must leave alone

            var handles = new List<Handle?>();
            var strings = new List<string>();
            foreach (TypedValue value in buffer)
            {
                if (value.TypeCode == (short)DxfCode.ExtendedDataHandle)
                    handles.Add(ParseHandle(value.Value));
                else if (value.TypeCode == (short)DxfCode.ExtendedDataAsciiString)
                    strings.Add(value.Value as string ?? "");
            }

            return new LabelLink(
                handles.Count > 0 ? handles[0] : null,
                strings.Count > 0 && strings[0].Length > 0 ? strings[0] : null,
                handles.Count > 1 ? handles[1] : null,
                strings.Count > 1 && strings[1].Length > 0 ? strings[1] : null);
        }

        /// <summary>Reads a 1005 value. It usually comes back as a hex string; a Handle is accepted too.</summary>
        internal static Handle? ParseHandle(object? raw)
        {
            // EDU: "is" with a variable name is pattern matching: it checks the type and casts in one step.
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
