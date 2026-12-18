# Feature Line Spot Labels

Spot elevation labels for Civil 3D feature lines. Civil 3D 2025 (.NET 10 update line).

**Status: version 1.0 (working version).** A label is two independent objects linked only by XData:
- a **marker**: a block reference whose insertion point is the spot on the feature line, drawn from a
  Civil 3D marker style;
- a **text**: a plain MText, styled from a Civil 3D surface spot elevation label style (or the plain
  format in `SpotLabelSettings.cs` when no label style is chosen).

Both are ordinary AutoCAD objects: select, move, rotate and edit either one in the Properties palette.

## To do
- **UI touch-ups:** the palette and the command options work, but need some adjustments to their
  layout and behavior. Details to be decided.

## Command
| Command | What it does |
|---|---|
| `FLSPOT` | Pick spots until Enter. Each pick snaps to the nearest point on the nearest feature line and gets a marker, and a text at the label style's offset. Type `P` (Palette) to open the palette. |

Labels are not dynamic. After editing feature lines, moving labels, editing a style or changing the
annotation scale, press Sync in the palette.

A label isn't tied to one feature line. Placing and syncing both use the nearest feature line in model
space, however far away. If a label sits where two lines meet (within `TieTolerance`, 0.01), it stays on
the line it was on.

## The palette (FLSPOT, then P)
For everything except placing labels. It shows one drawing at a time, the active one.
- **New labels:** label style and marker style that `FLSPOT` uses. A marker style is required; `FLSPOT` opens the palette if none is set.
- **Select labels in drawing:** pick markers or texts; a marker and its own text count as one label.
- **Add labels by style:** lists the label and marker styles existing labels use, with counts; picking one adds all those labels.
- **List:** elevation, label style, marker style, handle. Remove (Ctrl/Shift+click for several) and Clear.
- **Change label to / Change marker to:** `<keep>` leaves that style alone.
- **Sync all** (header bar): restyles the listed labels that have a "change to" style, then syncs every label
  in the drawing, as one undo step. See below for what an ordinary sync changes.

The list clears after Sync, when the palette closes, and when you switch drawings. It isn't live: a row
shows the label as it was when added. A listed label erased in the meantime is skipped at Sync and counted.

The buttons run `FLSPOTPALADD` and `FLSPOTPALSYNC` at the command line (that's how a palette gets proper
selection prompts and undo). Typed by hand they only work while the palette is open on that drawing.

## What Sync changes, and what it doesn't
On every label:
- **Marker position:** snapped onto the nearest feature line in plan (its own Z kept).
- **Text position:** moved by the same distance as the marker, so any offset you gave it is kept.
- **Elevation number:** only that number in the text is replaced, at the same number of decimals. Every
  other character and all formatting stay exactly as they are, including edits made by hand.
- **Never:** rotation, layer, or any other text.

Which number is the elevation:
- If the text has one number, that one.
- When a label is placed or restyled, the tool works out which of its numbers is the elevation and stores
  that (and how many numbers there were) in the marker's XData. Later syncs reuse it silently as long as
  the text still has the same count of numbers.
- Otherwise (the text was edited and now has a different count of numbers, or an older label), a popup
  lists the numbers and asks which to replace: **Replace**, **Skip label** (left as is, listed at the command
  line), or **Cancel sync** (nothing in the drawing changes). "Same choice for every other label with N
  numbers" answers the rest of that sync.
- Numbers inside formatting codes (like the 1.6 in `\H1.6;`) are ignored. Comma decimals aren't recognized.

Only labels **in the palette's list with a "change to" style** are restyled: their text gets the label style's
height, color, text style, attachment, border, mask and contents again (at the current annotation scale, with
the text offset scaled to match), and/or their marker gets the marker style's block, size and color. Picking
the style a label already has counts too: that's how to bring labels up to date after editing a Civil 3D
style or changing the annotation scale.

A text that has to be recreated (erased, or its marker was copied alone) is created fully styled.

## Copies and deletions
- Marker and text copied together: they stay linked (AutoCAD translates the handles stored in XData).
- Marker copied alone: gets a new text at the style's default offset at the next sync.
- Text erased: recreated at the default offset at the next sync.
- Text with no marker (copied alone, or its marker erased): reported by handle, never deleted.
- Marker erased: its text becomes orphaned and is reported as above.

## How the files fit together
```
SpotLabelCommands   FLSPOT: prompts, transactions, and the sync summary printed at the command line
CurrentStyles       the label/marker style for new labels, shared by the commands and the palette
LabelQuery          finds labels: marker for a selected object, all markers, one palette row
 ├─ FeatureLineSampler   geometry only: nearest feature line, closest point on it, its elevation/northing/easting
 ├─ SpotLabelFactory     creates a new label: marker + text + both XData links
 └─ SyncService          for each marker: nearest feature line, snap, rewrite values, move the text with it

The two objects
 MarkerBuilder        builds the marker block per marker style; creates/updates marker references
 SpotTextBuilder      creates the MText and applies a style + values to it (shared by create and sync)
 LabelLink            marker XData (FLSPOTLABEL): feature line, label style, marker style, last scale, text handle
 TextLink             text XData (FLSPOTTEXT): points back to its marker
 TextNumbers          finds the numbers in MText contents (skipping formatting codes) and replaces one

Style translation
 SpotStyleResolver    style name -> ResolvedSpotStyle / ResolvedMarker, cached once per command
  ├─ LabelStyleReader     the only Civil 3D label style API code -> SpotStyleDefinition
  ├─ MarkerStyleReader    the only Civil 3D marker style API code -> MarkerDefinition
  ├─ SpotStyleDefinition  plain data: text lines, text style, attachment, default offset, warnings
  ├─ ContentTemplate      parses <[Surface Elevation(P2|RN|...)]> and fills in values
  └─ LabelScale           drawing units, and plotted (paper) size -> model size at the annotation scale

SpotLabelFormatter  plain number format
SpotLabelSettings   constants: layer, precision, plain text height, search radius
DrawingSetup        creates the layer and XData app names if missing
PluginEntry         runs once when the DLL loads

Palette/
 SpotPalette              the dockable window (PaletteSet); follows the active drawing
 SpotPaletteControl.xaml  the layout (WPF)
 SpotPaletteControl.xaml.cs  dropdowns, list, buttons; only reads the drawing
 PaletteCommands          FLSPOTPALADD / FLSPOTPALSYNC, the commands the buttons send
 NumberChoiceWindow       the "which number?" popup Sync shows
```

## Style translation
The Civil 3D styles are the single source of truth. Each command re-reads them, so editing a style and
syncing updates every label using it.

Sizes: Civil 3D label styles store plotted sizes. They're converted to model sizes with the current
annotation scale (CANNOSCALE) when a label is created or synced. The objects aren't annotative, so labels
follow the scale that was current at the last sync. Marker styles set to "fixed scale" are already a
model size and aren't scaled.

What carries over: text contents (elevation, northing, easting fields with their precision, rounding,
unit and decimal character), text style, height, color, border, background mask, layer, text attachment,
and the top text component's offset as the default text position.

What doesn't (each is reported at the command line):
- Line, block and tick components.
- Several text components are stacked as lines of one MText, top to bottom, each with its own height and color;
  their individual offsets are lost.
- Other fields (e.g. surface name) show as `?Field name?`.
- Digit grouping and sign flags in field codes.
- Offsets of components anchored to other components, dragged-state formatting, child styles (only
  top-level styles are listed).

- Marker styles that use a block are drawn as an X for now (the API property for the block name is unknown).

## What makes an object part of a label
XData. Sync only touches block references carrying `FLSPOTLABEL` and MText carrying `FLSPOTTEXT`; every
other object is ignored. XData travels with the entity, so labels made with COPY, COPYCLIP/PASTECLIP,
MIRROR or ARRAY are labels too.

## Build and load
1. Open `FeatureLineSpotLabels.csproj` in Visual Studio, or run `dotnet build -c Release`.
   Assembly paths assume `C:\Program Files\Autodesk\AutoCAD 2025\`. Override with `-p:AcadDir=...`.
2. Test with NETLOAD, or deploy as a bundle: `FeatureLineSpotLabels.bundle\PackageContents.xml` +
   `FeatureLineSpotLabels.bundle\Contents\FeatureLineSpotLabels.dll` in `%APPDATA%\Autodesk\ApplicationPlugins\`.

## Verify on first run (phase 4)
- [ ] It builds. Close AutoCAD first, or the copy step fails because the loaded DLL is locked.
- [ ] FLSPOT: no location prompt, text lands at the style's offset, keeps asking for spots until Enter.
- [ ] Text height matches the Civil 3D label (0.08" at 1:20 = 1.6'); marker size matches (fixed 2' X = 2' wide).
- [ ] Multi-line styles: each line has its own height and color. Border and mask show when the style has them.
- [ ] Move the text aside, edit the feature line, sync: the marker snaps, the text keeps its offset.
- [ ] Rotate the text or marker, sync: rotation stays.
- [ ] Change the annotation scale, sync: text height and its offset from the marker both scale.
- [ ] Copy marker + text together, sync: the copy keeps its own text (no new one created).
- [ ] Copy a marker alone, sync: it gets a new text. Erase a text, sync: recreated.
- [ ] Copy a text alone, sync: reported as having no marker, not deleted.

## Verify (phase 5, palette)
- [ ] It builds. Most likely trouble spots: `PaletteSet` members in `SpotPalette` (`StateEventIndex.Hide`,
      `PaletteSetStyles`, `DockSides`, `AddVisual`) and the XAML.
- [ ] FLSPOT, P: palette opens, dropdowns list the drawing's styles, current ones selected.
- [ ] Change the current style in the palette, run FLSPOT: it uses it.
- [ ] Select labels: picking a marker and its text adds one row. Picking again doesn't duplicate.
- [ ] Add by style adds every label with that style; counts are right.
- [ ] Change label to X, Sync: listed labels change, list clears, one UNDO reverts it all.
- [ ] Erase a listed label, then Sync: no crash, it's reported as skipped.
- [ ] Switch drawings: list clears, dropdowns show the other drawing's styles. Close the palette: list clears.

## Verify (phase 6, nearest feature line)
- [ ] FLSPOT asks only for spots (no feature line prompt); each lands on the nearest feature line.
- [ ] Move a marker next to a different feature line, Sync: it jumps there and shows that line's values,
      label and marker style unchanged.
- [ ] A label where two feature lines meet stays on the same line over repeated syncs.
- [ ] FLSPOTSTYLE, FLSPOTMARKER and FLSPOTSYNC are gone ("Unknown command").

## Verify (phase 7, number-only sync and FeatureLink-style palette)
- [ ] It builds. Likely trouble spots: `Application.ShowModalWindow` in `PaletteCommands`, the new XAML files.
- [ ] Palette looks like FeatureLink's: dark header with drawing name, Sync all and Select in CAD.
- [ ] Change a label's height or color by hand, move its feature line, Sync: only the elevation number changes.
- [ ] Add text with a number to a label (e.g. "TC 12"), Sync: popup lists both numbers. Replace, Skip and
      Cancel sync all do what they say; Cancel leaves the drawing untouched.
- [ ] Sync again without editing: no popup (the choice was remembered).
- [ ] A style showing elevation, northing and easting: placing and syncing don't ask.
- [ ] Change label to (same style), Sync: the label gets the style's formatting back.
