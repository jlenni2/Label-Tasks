# Feature Line Spot Labels

Spot elevation labels for Civil 3D feature lines, built as MLeaders. Civil 3D 2025 (.NET 10 update line).

**Status: phase 3.** A label is two linked objects: an MLeader for the text (styled from a Civil 3D surface
spot elevation label style) and a marker block on the point (drawn from a Civil 3D marker style). The leader
is hidden when there's a marker. Without a label style, the text uses the current MLeader style and the plain
format in `SpotLabelSettings.cs`; without a marker style, the leader stays visible to show the point.

## Commands
| Command | What it does |
|---|---|
| `FLSPOTSTYLE` | Lists the drawing's spot elevation label styles; pick the one `FLSPOT` uses (0 = none). Remembered for the AutoCAD session. |
| `FLSPOTMARKER` | Lists the drawing's marker styles; pick the one `FLSPOT` uses (0 = none). Remembered for the AutoCAD session. |
| `FLSPOT` | Select a feature line, pick a spot on it, pick the text location (Enter = the label style's own offset). Uses the styles from `FLSPOTSTYLE` and `FLSPOTMARKER`. |
| `FLSPOTSYNC` | For each label: snaps its point back onto its feature line, recomputes the elevation, rewrites the text, moves text and marker with the point. Then removes markers with no label. Uses the labels selected before the command; with nothing selected, syncs every label in the drawing. |

Labels are not dynamic. After editing feature lines, moving labels, editing a label style or changing
the annotation scale, run `FLSPOTSYNC`. Sync also re-applies the style, so manual formatting edits to a
label are overwritten. Text position is kept relative to the point, so nudging a label aside sticks.

## Label and marker
- Each label's XData stores its marker's handle; the marker's XData stores its label's handle. A pair is
  valid only when both point at each other.
- **Co-selection:** clicking a label (no command running) also selects its marker, and the other way round;
  Shift+click deselects both. So ERASE, MOVE, COPY started afterwards act on the pair.
  Not covered: picking at a command's "Select objects:" prompt (e.g. typing ERASE first).
- **Copies:** COPY of the pair keeps them linked (AutoCAD translates the handles). A label copied alone gets
  a new marker at the next sync. A marker copied alone, or left behind by deleting only its label, is
  removed at the next sync.
- **Marker geometry:** custom markers (dot, plus, X, vertical line, with circle and/or square around them)
  are redrawn in a generated block `FLSpot Marker - <style>`, sized 1 x 1 and scaled to the style's size.
  Markers that use a block use that block. "AutoCAD point" markers use a POINT (PDMODE/PDSIZE apply).
  The dot size (20% of the marker size) is a guess at Civil 3D's look.

## How the files fit together
```
SpotLabelCommands   the four commands: prompts, transactions, command-line summary
 ├─ FeatureLineSampler   geometry only: closest point on a feature line, its elevation/northing/easting
 ├─ SpotLabelFactory     builds a new MLeader + marker, using SpotLabelStyler and MarkerBuilder
 ├─ SyncService          for each tagged label: choose feature line, snap, restyle, move text and marker
 ├─ LabelLink            label XData: feature line, label style, marker style, marker handle
 └─ SpotLabelStyler      applies a style + values to one MLeader (shared by create and sync)

Markers (phase 3)
 MarkerStyleReader    the only Civil 3D marker API code: reads a marker style into a MarkerDefinition
 MarkerBuilder        builds the marker block; creates/moves/removes each label's marker reference
 MarkerLink           marker XData: points back to its label
 CoSelection          selection event: selecting one of a pair selects the other

Style translation (phase 2)
 SpotStyleResolver    style name -> ResolvedSpotStyle, cached once per command
  ├─ LabelStyleReader     the only Civil 3D styles API code: reads a label style into a SpotStyleDefinition
  ├─ SpotStyleDefinition  plain data: template, text style, size, color, attachment, default offset, warnings
  ├─ ContentTemplate      parses <[Surface Elevation(P2|RN|...)]> and fills in values
  ├─ MLeaderStyleBuilder  creates/updates the "FLSpot - <style>" MLeader style (hidden leader)
  └─ LabelScale           plotted (paper) size -> model size at the current annotation scale

SpotLabelFormatter  plain format used when a label has no style
SpotLabelSettings   constants: layer, precision, search radius
DrawingSetup        creates the layer and XData app names if missing
PluginEntry         runs once when the DLL loads; hooks CoSelection into every drawing
```

## Style translation
The Civil 3D style is the single source of truth. Each command re-reads it, so editing the label style
and syncing updates every label using it. The generated `FLSpot - <style>` MLeader style is rebuilt from
it each time; don't edit that MLeader style by hand.

Sizes: Civil 3D styles store plotted sizes. They're converted to model sizes with the current annotation
scale (CANNOSCALE) when a label is created or synced. MLeaders aren't annotative here, so labels follow
the scale that was current at the last sync, the same way they'd look at that scale in Civil 3D.

What carries over: text contents (elevation, northing, easting fields with their precision, rounding,
unit and decimal character), text style, height, color, border, background mask, layer, text attachment,
and the top text component's offset as the default text position.

What doesn't (each is reported at the command line):
- Line, block and tick components.
- Several text components merge into one MText, top to bottom, using the top component's height and color.
- Other fields (e.g. surface name) show as `?Field name?`.
- Digit grouping and sign flags in field codes.
- Offsets of components anchored to other components, dragged-state formatting, child styles (only
  top-level styles are listed).

## What makes an MLeader a spot label
XData under the app name `FLSPOTLABEL` (schema version, feature line handle, label style, marker style, marker
handle; older labels still read). Sync ignores every
MLeader without it. XData travels with the entity, so labels made with COPY, COPYCLIP/PASTECLIP,
MIRROR or ARRAY are spot labels too.

## How Sync picks the feature line
A copy still carries its original's link, so Sync can't trust the link alone:
1. A different feature line clearly closer to the arrowhead (and within `SearchRadius`, 5 units) wins.
   Copies placed on another line relink here.
2. Otherwise the label snaps back to its linked feature line.
3. If the link is gone (line deleted, label pasted from another drawing), the nearest line within `SearchRadius`.
4. Otherwise it's reported by handle and left unchanged.

A label with more than one leader line is also reported and left unchanged.

## Build and load
1. Open `FeatureLineSpotLabels.csproj` in Visual Studio, or run `dotnet build -c Release`.
   Assembly paths assume `C:\Program Files\Autodesk\AutoCAD 2025\`. Override with `-p:AcadDir=...`.
2. Test with NETLOAD, or deploy as a bundle: `FeatureLineSpotLabels.bundle\PackageContents.xml` +
   `FeatureLineSpotLabels.bundle\Contents\FeatureLineSpotLabels.dll` in `%APPDATA%\Autodesk\ApplicationPlugins\`.

## Verify on first run
This was written without access to a Civil 3D install, so it hasn't been compiled. Check:
- [ ] It builds. Report any compile errors as-is.
- [ ] Label elevations match the Elevation Editor at the same spots, including on arcs and between PIs.
- [ ] Arrowheads sit on the feature line after FLSPOT and after FLSPOTSYNC.
- [ ] Copy a label to another feature line and sync: it relinks and shows that line's elevation.
- [ ] COPYCLIP a label into another drawing with feature lines and sync it there.
- [ ] Untagged MLeaders are untouched by FLSPOTSYNC.

Phase 2 (the Civil 3D styles API parts were written from memory and are marked `VERIFY` in the code):
- [ ] It builds. Most likely trouble spots: property names in `LabelStyleReader` (`Border.BackgroundMask`,
      `DraggedStateComponents.Leader*`).
- [ ] FLSPOTSTYLE lists the same styles as the Civil 3D style list for surface spot elevations.
- [ ] Text height: a 0.1" style at 1" = 20' should give 2.0' text. If it's 12x too big, the API already
      returns paper units: set the Feet case in `LabelScale.PaperUnitsPerDrawingUnit` to 1.0 (same for 1000 on Meters).
- [ ] Compare an FLSpot label with a real Civil 3D spot label using the same style: text, precision, arrowhead.
- [ ] Field flags: try a style with round up / truncate, and one with a comma decimal.
- [ ] Phase 1 labels (no style in their XData) still sync with the plain format.

Phase 3:
- [ ] It builds. Most likely trouble spots: every property in `MarkerStyleReader.Read` (MarkerType,
      CustomMarkerStyle, CustomMarkerSuperimposeStyle, MarkerBlockName, MarkerSize, SizeType,
      GetMarkerDisplayStylePlan), `Text.Attachment` in `LabelStyleReader`, and the drawing units path in `LabelScale`.
- [ ] Text height now matches the Civil 3D label (0.08" at 1:20 should be 1.6').
- [ ] Marker matches a Civil 3D spot label's marker: shape, size, color.
- [ ] FLSPOT with Enter at the location prompt puts the text where Civil 3D would.
- [ ] Click a label: its marker is selected too. Shift+click: both deselected. ERASE after selecting: both gone.
- [ ] Copy a label alone, sync: the copy gets its own marker. Copy a marker alone, sync: it's removed.
- [ ] Edit a feature line, sync: marker and text move with the point.
