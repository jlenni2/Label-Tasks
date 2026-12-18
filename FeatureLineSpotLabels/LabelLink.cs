using System;
using System.Collections.Generic;
using System.Globalization;
using Autodesk.AutoCAD.DatabaseServices;

namespace FeatureLineSpotLabels
{
    /// <summary>
    /// The XData on a spot label's marker (block reference). The marker is the label's anchor: it sits on
    /// the feature line and carries everything Sync needs.
    /// </summary>
    /// <remarks>
    /// XData layout (schema version 5):
    ///   1001  "FLSPOTLABEL"   registered application name (the tag)
    ///   1070  5               schema version
    ///   1005  handle          the linked feature line
    ///   1000  label style     Civil 3D spot elevation label style, "" = plain format
    ///   1000  marker style    Civil 3D marker style
    ///   1040  scale           model units per paper unit when the text was last styled (e.g. 20 at 1:20)
    ///   1005  handle          the label's text (MText), only if it has one
    ///   1070  index           which number in the text is the elevation (0 = first), -1 = unknown
    ///   1070  count           how many numbers the text had when that was decided
    /// Values are read by order within their type. Version 4 labels have no index/count: read as unknown.
    /// </remarks>
    // EDU: A "record" class gets value equality (two records with equal properties are ==) and "with"
    // expressions, which copy a record while changing some properties: link with { TextHandle = h }.
    internal sealed record LabelLink(Handle? FeatureLineHandle, string? StyleName, string? MarkerStyleName,
                                     double LastScale, Handle? TextHandle,
                                     int NumberIndex = -1, int NumberCount = 0)
    {
        // EDU: XData is extra data attached to one entity, grouped under a registered app name.
        // It belongs to the entity, so COPY, COPYCLIP/PASTECLIP, MIRROR and ARRAY copy it automatically.
        // That's what makes copied markers stay recognized as spot labels.
        public const string AppName = "FLSPOTLABEL";
        private const short SchemaVersion = 5;

        /// <summary>Writes this link to the marker. It must be open for write, in the database, and AppName registered.</summary>
        public void Write(Entity marker)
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
                new((int)DxfCode.ExtendedDataReal, LastScale),
            };
            if (TextHandle is Handle text)
                values.Add(new TypedValue((int)DxfCode.ExtendedDataHandle, text.ToString()));
            values.Add(new TypedValue((int)DxfCode.ExtendedDataInteger16, (short)NumberIndex));
            values.Add(new TypedValue((int)DxfCode.ExtendedDataInteger16, (short)NumberCount));

            // EDU: "using" disposes the ResultBuffer when the statement ends. It wraps native memory,
            // and Dispose releases that right away instead of waiting for the garbage collector.
            // Setting XData replaces only the apps named in the buffer; other programs' XData stays.
            using var buffer = new ResultBuffer(values.ToArray());
            marker.XData = buffer;
        }

        /// <summary>Returns the link, or null if this entity isn't a spot label marker.</summary>
        public static LabelLink? Read(Entity entity)
        {
            using ResultBuffer? buffer = entity.GetXDataForApplication(AppName);
            if (buffer == null)
                return null;   // not tagged: an ordinary block, which Sync must leave alone

            var handles = new List<Handle?>();
            var strings = new List<string>();
            var integers = new List<short>();   // [0] schema version, [1] number index, [2] number count
            double scale = 0;
            foreach (TypedValue value in buffer)
            {
                if (value.TypeCode == (short)DxfCode.ExtendedDataHandle)
                    handles.Add(ParseHandle(value.Value));
                else if (value.TypeCode == (short)DxfCode.ExtendedDataAsciiString)
                    strings.Add(value.Value as string ?? "");
                else if (value.TypeCode == (short)DxfCode.ExtendedDataReal && value.Value is double d)
                    scale = d;
                else if (value.TypeCode == (short)DxfCode.ExtendedDataInteger16 && value.Value is short n)
                    integers.Add(n);
            }

            return new LabelLink(
                handles.Count > 0 ? handles[0] : null,
                strings.Count > 0 && strings[0].Length > 0 ? strings[0] : null,
                strings.Count > 1 && strings[1].Length > 0 ? strings[1] : null,
                scale,
                handles.Count > 1 ? handles[1] : null,
                integers.Count > 1 ? integers[1] : -1,
                integers.Count > 2 ? integers[2] : 0);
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
