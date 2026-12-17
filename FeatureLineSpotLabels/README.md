# Feature Line Spot Labels

Spot elevation labels for Civil 3D feature lines, built as MLeaders. Civil 3D 2025 (.NET 10 update line).

**Status: phase 1.** Place a label, then sync it. Text uses the current MLeader style and the
hardcoded settings in `SpotLabelSettings.cs`. Phase 2 translates Civil 3D spot elevation label styles.

## Commands
| Command | What it does |
|---|---|
| `FLSPOT` | Select a feature line, pick a spot on it, pick the text location. |
| `FLSPOTSYNC` | For each label: snaps the arrowhead back onto its feature line, recomputes the elevation, rewrites the text. Uses the labels selected before the command; with nothing selected, syncs every label in the drawing. |

Labels are not dynamic. After editing feature lines or moving labels, run `FLSPOTSYNC`.

## How the files fit together
```
SpotLabelCommands   the two commands: prompts, transactions, command-line summary
 ├─ FeatureLineSampler   geometry only: closest point on a feature line and its elevation
 ├─ SpotLabelFormatter   number -> label text (precision, prefix, suffix)
 ├─ SpotLabelFactory     builds a new MLeader, creates the layer and RegApp if missing
 ├─ LabelLink            XData tag: "this MLeader is a spot label, linked to feature line X"
 └─ SyncService          for each tagged label: choose feature line, snap, update text
SpotLabelSettings   constants: layer, precision, search radius
PluginEntry         runs once when the DLL loads
```

## What makes an MLeader a spot label
XData under the app name `FLSPOTLABEL` (schema version + feature line handle). Sync ignores every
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
