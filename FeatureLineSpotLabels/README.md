# Feature Line Spot Labels

Spot elevation labels for Civil 3D feature lines. Civil 3D 2025 (.NET 10 update line).

**Status: phase 5 (palette).** A label is two independent objects linked only by XData:
- a **marker**: a block reference whose insertion point is the spot on the feature line, drawn from a
  Civil 3D marker style;
- a **text**: a plain MText, styled from a Civil 3D surface spot elevation label style (or the plain
  format in `SpotLabelSettings.cs` when no label style is chosen).

Both are ordinary AutoCAD objects: select, move, rotate and edit either one in the Properties palette.

## To do
- **UI touch-ups:** the palette and the command options work, but need some adjustments to their
  layout and behavior. Details to be decided.

## Commands
| Command | What it does |
|---|---|
| `FLSPOTSTYLE` | Lists the drawing's spot elevation label styles; pick the one `FLSPOT` uses (0 = plain text). Remembered for the AutoCAD session. |
| `FLSPOTMARKER` | Lists the drawing's marker styles; pick the one `FLSPOT` uses. A marker style is required; `FLSPOT` asks for one if none is set. |
| `FLSPOT` | Select a feature line, then pick spots on it until Enter. Each spot gets a marker, and a text at the label style's offset. Type `P` (Palette) at the first prompt to open the palette instead. |
| `FLSPOTSYNC` | Snaps each marker back onto its feature line, recomputes the values, rewrites the text from its style. Uses the markers or texts selected before the command; with nothing selected, syncs every label in the drawing. |

Labels are not dynamic. After editing feature lines, moving labels, editing a style or changing the
annotation scale, run `FLSPOTSYNC`.

## The palette (FLSPOT, then P)
For everything except placing labels. It shows one drawing at a time, the active one.
- **New labels:** label style and marker style that `FLSPOT` uses. Same setting as `FLSPOTSTYLE`/`FLSPOTMARKER`.
- **Select labels in drawing:** pick markers or texts; a marker and its own text count as one label.
- **Add labels by style:** lists the label and marker styles existing labels use, with counts; picking one adds all those labels.
- **List:** elevation, label style, marker style, handle. Remove (Ctrl/Shift+click for several) and Clear.
- **Change label to / Change marker to:** `<keep>` leaves that style alone.
- **Sync:** applies the "change to" styles to the listed labels, then syncs every label in the drawing, as one undo step.

The list clears after Sync, when the palette closes, and when you switch drawings. It isn't live: a row
shows the label as it was when added. A listed label erased in the meantime is skipped at Sync and counted.

The buttons run `FLSPOTPALADD` and `FLSPOTPALSYNC` at the command line (that's how a palette gets proper
selection prompts and undo). Typed by hand they only work while the palette is open on that drawing.

## What Sync changes, and what it doesn't
- **Marker:** position (snapped onto the line in plan, its own Z kept), block, scale and color from the marker style.
- **Text:** contents, height, color, text style, attachment, border and mask from the label style. Manual
  formatting edits to the text are overwritten.
- **Position:** never reset. The text moves by the same distance the marker moved, so any offset you gave
  it is kept. If the annotation scale changed since the last sync, that offset scales by the same ratio.
- **Rotation and layer:** never changed, on either object. Use ROTATE or the Properties palette.

## Copies and deletions
- Marker and text copied together: they stay linked (AutoCAD translates the handles stored in XData).
- Marker copied alone: gets a new text at the style's default offset at the next sync.
- Text erased: recreated at the default offset at the next sync.
- Text with no marker (copied alone, or its marker erased): reported by handle, never deleted.
- Marker erased: its text becomes orphaned and is reported as above.

## How the files fit together
```
SpotLabelCommands   the four commands: prompts, transactions, command-line summary
CurrentStyles       the label/marker style for new labels, shared by the commands and the palette
LabelQuery          finds labels: marker for a selected object, all markers, one palette row
 ├─ FeatureLineSampler   geometry only: closest point on a feature line, its elevation/northing/easting
 ├─ SpotLabelFactory     creates a new label: marker + text + both XData links
 └─ SyncService          for each marker: choose feature line, snap, restyle, move the text with it

The two objects
 MarkerBuilder        builds the marker block per marker style; creates/updates marker references
 SpotTextBuilder      creates the MText and applies a style + values to it (shared by create and sync)
 LabelLink            marker XData (FLSPOTLABEL): feature line, label style, marker style, last scale, text handle
 TextLink             text XData (FLSPOTTEXT): points back to its marker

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

## How Sync picks the feature line
A copy still carries its original's link, so Sync can't trust the link alone:
1. A different feature line clearly closer to the marker (and within `SearchRadius`, 5 units) wins.
   Copies placed on another line relink here.
2. Otherwise the marker snaps back to its linked feature line.
3. If the link is gone (line deleted, label pasted from another drawing), the nearest line within `SearchRadius`.
4. Otherwise it's reported by handle and left unchanged.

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
- [ ] Selecting a text and running FLSPOTSYNC syncs its marker.

## Verify (phase 5, palette)
- [ ] It builds. Most likely trouble spots: `PaletteSet` members in `SpotPalette` (`StateEventIndex.Hide`,
      `PaletteSetStyles`, `DockSides`, `AddVisual`) and the XAML.
- [ ] FLSPOT, P: palette opens, dropdowns list the drawing's styles, current ones selected.
- [ ] Change the current style in the palette, run FLSPOT: it uses it. FLSPOTSTYLE changes the palette's dropdown.
- [ ] Select labels: picking a marker and its text adds one row. Picking again doesn't duplicate.
- [ ] Add by style adds every label with that style; counts are right.
- [ ] Change label to X, Sync: listed labels change, list clears, one UNDO reverts it all.
- [ ] Erase a listed label, then Sync: no crash, it's reported as skipped.
- [ ] Switch drawings: list clears, dropdowns show the other drawing's styles. Close the palette: list clears.
