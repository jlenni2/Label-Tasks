# Feature Line Spot Labels

Spot elevation labels for Civil 3D feature lines, built as MLeaders. Civil 3D 2025 (.NET 10 update line).

**Status: phase 2.** Labels can mimic a Civil 3D surface spot elevation label style. Without a style
they use the current MLeader style and the plain format in `SpotLabelSettings.cs`.

## Commands
| Command | What it does |
|---|---|
| `FLSPOTSTYLE` | Lists the drawing's spot elevation label styles; pick the one `FLSPOT` uses (0 = none). Remembered for the AutoCAD session. |
| `FLSPOT` | Select a feature line, pick a spot on it, pick the text location. Uses the style from `FLSPOTSTYLE`. |
| `FLSPOTSYNC` | For each label: snaps the arrowhead back onto its feature line, recomputes the elevation, rewrites the text. Uses the labels selected before the command; with nothing selected, syncs every label in the drawing. |

Labels are not dynamic. After editing feature lines, moving labels, editing a label style or changing
the annotation scale, run `FLSPOTSYNC`. Sync also re-applies the style, so manual formatting edits to a
label are overwritten.

## How the files fit together
```
SpotLabelCommands   the three commands: prompts, transactions, command-line summary
 ├─ FeatureLineSampler   geometry only: closest point on a feature line, its elevation/northing/easting
 ├─ SpotLabelFactory     builds a new MLeader, then hands it to SpotLabelStyler
 ├─ SyncService          for each tagged label: choose feature line, snap, hand to SpotLabelStyler
 ├─ LabelLink            XData tag: "spot label, linked to feature line X, using label style Y"
 └─ SpotLabelStyler      applies a style + values to one MLeader (shared by create and sync)

Style translation (phase 2)
 SpotStyleResolver    style name -> ResolvedSpotStyle, cached once per command
  ├─ LabelStyleReader     the only Civil 3D styles API code: reads a label style into a SpotStyleDefinition
  ├─ SpotStyleDefinition  plain data: template, text style, sizes, colors, arrowhead, warnings
  ├─ ContentTemplate      parses <[Surface Elevation(P2|RN|...)]> and fills in values
  ├─ MLeaderStyleBuilder  creates/updates the "FLSpot - <style>" MLeader style; finds arrow blocks
  └─ LabelScale           plotted (paper) size -> model size at the current annotation scale

SpotLabelFormatter  plain format used when a label has no style
SpotLabelSettings   constants: layer, precision, search radius
DrawingSetup        creates the layer if missing
PluginEntry         runs once when the DLL loads
```

## Style translation
The Civil 3D style is the single source of truth. Each command re-reads it, so editing the label style
and syncing updates every label using it. The generated `FLSpot - <style>` MLeader style is rebuilt from
it each time; don't edit that MLeader style by hand.

Sizes: Civil 3D styles store plotted sizes. They're converted to model sizes with the current annotation
scale (CANNOSCALE) when a label is created or synced. MLeaders aren't annotative here, so labels follow
the scale that was current at the last sync, the same way they'd look at that scale in Civil 3D.

What carries over: text contents (elevation, northing, easting fields with their precision, rounding,
unit and decimal character), text style, height, color, border, background mask, layer, arrowhead type and
size, leader color, straight/spline leader.
**Not yet:** arrowhead type, arrowhead size and straight/spline leader aren't read yet (API property names
still to be confirmed). Labels currently get a closed filled arrow sized like the text and a straight leader.

What doesn't (each is reported at the command line):
- Line, block and tick components.
- Several text components merge into one MText, top to bottom, using the top component's height and color.
- Other fields (e.g. surface name) show as `?Field name?`.
- Digit grouping and sign flags in field codes.
- Component offsets/anchors, dragged-state text formatting, child styles (only top-level styles are listed).

## What makes an MLeader a spot label
XData under the app name `FLSPOTLABEL` (schema version, feature line handle, label style name). Sync ignores every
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
