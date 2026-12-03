# DXF Segmenter

**Laser-cut roadbeds for model railways – straight from your WinTrack track plan.**

DXF Segmenter reads a track plan exported from [WinTrack](https://www.wintrack.de) as DXF,
detects the roadbeds (the plywood strips the track is mounted on in open-grid
benchwork), cuts them into pieces that fit the work area of a laser cutter, joins
neighbouring pieces with dovetail connectors and packs everything onto as few
laser sheets ("tiles") as possible. The result is one DXF file per sheet, ready
for the laser, plus an assembly plan.

*Deutsche Fassung: [README.de.md](README.de.md)*

---

## Why?

Roadbeds are traditionally drawn onto large plywood sheets and cut out with a
jigsaw – slow, dusty and rarely accurate to better than a millimetre or two.
A laser cutter is precise and repeatable, but its work area is small
(often around 400 × 400 mm). Splitting metres of roadbed by hand so that every
piece fits, the cuts are sensible and the joints line up is tedious.
DXF Segmenter automates exactly that.

## Features

- **Roadbed detection without track recognition** – the roadbed edges from the
  DXF are joined into bands and merged. Turnouts, crossings and station throats
  come out right automatically because their bands simply overlap.
- **Automatic roadbed width** – determined from the drawing (70 mm in the sample
  plans), or set manually.
- **Station boards** – parallel roadbeds with small gaps (default ≤ 10 mm) are
  merged into one board.
- **Height-aware** – WinTrack height markers are interpolated across the whole
  track network, including turnout connections. Overlapping roadbeds are merged
  only if their heights match, so bridges, helixes and ramps above other tracks
  stay separate. Suspiciously small height differences are reported.
- **Hidden track** (dotted in WinTrack: tunnels, staging yards) is processed like
  any other track.
- **Smart segmentation** – cuts are always perpendicular to the track, as long as
  the tile allows, never at an angle across another track, without thin webs.
  Short leftover pieces are merged with a neighbour if the result still fits a
  tile and stays compact. Numbering follows the track.
- **Double-dovetail connectors** at every joint: both pieces get half a pocket,
  a separately cut symmetric connector locks them together.
- **Nesting** – parts are rotated in 15° steps and packed bottom-left with a
  guaranteed spacing; the small connectors fill the gaps.
- **Interactive tile view** – drag parts (also onto another or a new tile),
  rotate them, conflicts are highlighted in red.
- **Magnifier** (Ctrl+L) – a round lens follows the cursor in both views, so
  details of large layouts stay readable without zooming in and out;
  Shift + mouse wheel sets the magnification (1.5× to 10×).
- **Laser-ready export** – one DXF per tile with layers `SCHNITT` (cut) and
  `GRAVUR` (engrave, numbers as stroke-font polylines), plus an assembly plan
  as DXF or as a printable one-page PDF (segment and tile numbers).

## Download (no build required)

The ready-to-run program is published on the
[**Releases page**](https://github.com/CANguru-System/1000-CANguru-Aktuelle-Version/releases/tag/dxfsegmenter-v1.4.1):
download [`DxfSegmenter.exe`](https://github.com/CANguru-System/1000-CANguru-Aktuelle-Version/releases/download/dxfsegmenter-v1.4.1/DxfSegmenter.exe)
(≈ 50 MB, self-contained) and start it – no installation and no .NET runtime
needed (Windows 10/11, 64-bit). Windows SmartScreen may warn because the file
is not code-signed; choose *More info → Run anyway*.
See also [`DXFSEGMENTER/LIESMICH.txt`](DXFSEGMENTER/LIESMICH.txt).

## Requirements (to build from source)

- Windows 10/11
- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- A track plan exported from WinTrack as DXF (other CAD programs work if the
  roadbed edges are drawn as lines of their own colour – see *Input format*)

## Build and run

Build from source and start the program:

```powershell
git clone https://github.com/CANguru-System/1000-CANguru-Aktuelle-Version.git
cd 1000-CANguru-Aktuelle-Version/6000-DxfSegmenter
dotnet build
dotnet run
```

Or open `DxfSegmenter.slnx` in Visual Studio 2026 and press F5.
The repository contains a local `nuget.config` that restores packages from
nuget.org only.

To create the same single-file program as on the Releases page (written to
`DXFSEGMENTER\DxfSegmenter.exe`):

```powershell
dotnet publish DxfSegmenter.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o DXFSEGMENTER
```

## Usage

1. **Datei → DXF öffnen** (Ctrl+O). The plan is shown and the roadbeds are
   detected immediately (green area).
2. **Segmentierung → Einstellungen** – set your laser's work area (default
   410 × 400 mm), margins, part spacing and connector dimensions. Settings are
   saved in `%AppData%\DxfSegmenter\einstellungen.json`.
3. **Segmentierung → Segmentieren und anordnen** (F5). After about a second the
   tile view opens.
4. **Kacheln** tab – adjust if needed:
   - drag a part with the left mouse button (also onto *Neue Kachel* to start a new tile)
   - Ctrl + mouse wheel rotates by 5° (with Shift: 1°), **R** rotates by 90°
   - red outline = overlap or outside the usable area; **F6** re-arranges everything
5. **Datei → Kacheln als DXF exportieren** (Ctrl+E) – writes `<name>_Kachel01.dxf`, …
6. **Datei → Montageplan als DXF / PDF exportieren** (PDF: Ctrl+P) – assembly plan
   with all numbered parts; the PDF is a printable A4 page that also shows the
   tile of every part (e.g. "K3").

In both views: mouse wheel zooms, middle button pans, double-click fits the
drawing into the window. **Ansicht → Lupe** (Ctrl+L) switches the magnifier on
and off; Shift + mouse wheel changes its magnification.
**Hilfe → Bedienung** (F1) opens a short user guide (German) with all mouse and
keyboard commands; it can stay open next to the program.

In the laser software, assign *cut* to layer `SCHNITT` and a light *line/engrave*
setting to layer `GRAVUR`. Do a test cut of two pieces with one connector first
and adjust the connector clearance (*Spiel*) to your material and laser.

## Input format

WinTrack puts everything on one layer and distinguishes elements by colour
(AutoCAD colour index). The colours can be changed in the settings.

| Colour | Meaning |
|---|---|
| 16 | Roadbed edges (both sides of every roadbed) |
| 250 | Track outlines (used to decide on which side of an edge the roadbed lies) |
| 230 | Height markers: numeric text (height in mm) plus a "T" symbol |
| line type DOT | hidden track – processed normally |

## Settings

| Setting | Default | Meaning |
|---|---|---|
| Kachelbreite × Kachelhöhe | 410 × 400 mm | laser work area (one tile) |
| Randabstand | 5 mm | free margin along the tile edges |
| Teileabstand | 3 mm | minimum spacing between parts |
| Max. Segmentlänge | 0 (off) | optionally force shorter pieces |
| Trassenbreite | 0 (auto) | roadbed width |
| Lücken schließen | ≤ 10 mm | merge parallel roadbeds into one board |
| Höhentoleranz | 10 mm | max. height difference for merging |
| Verbinder Länge / Taille / Ende | 40 / 12 / 22 mm | connector length, waist and end width |
| Verbinder Spiel / Mindeststeg | 0.1 / 5 mm | clearance and minimum wood around a pocket |
| Schrifthöhe | 8 mm | height of the engraved numbers |

## How it works

The processing is a pipeline of independent stages (`Core/`):

| Stage | Class | What it does |
|---|---|---|
| Read | `DxfConverter`, `TrackModel` | loads lines, arcs, texts and their colours |
| Detect | `Trassen/TrassenErkennung` | joins edges into chains, estimates the width, determines the roadbed side, interpolates heights over a graph of all centre lines (harmonic interpolation), splits bands into 100 mm pieces and grows height-consistent areas |
| Segment | `Segmentierung/TrassenSegmentierer` | cuts perpendicular to the centre lines from the ends inwards, checking every piece with `Passpruefung` (minimum-area rectangle must fit the tile); finally merges short leftover pieces with a neighbour where the union still fits and stays compact |
| Connect | `Segmentierung/Verbinder` | finds joints geometrically and cuts the dovetail pockets |
| Arrange | `Anordnung/Nester` | raster-based bottom-left nesting with 64-bit row masks |
| Export | `Export/DxfExport`, `Export/Strichschrift`, `Export/PdfExport` | writes tile files and the assembly plan (DXF, or PDF written directly without a library) |

The UI (`MainForm`, `TrackView`, `KachelView`, `EinstellungenDialog`,
`HilfeDialog`, `InfoDialog`) is WinForms; both views derive from
`Rendering/ZoomPanView`, which also provides the magnifier. Polygon operations use
[Clipper2](https://github.com/AngusJohnson/Clipper2), DXF I/O uses
[IxMilia.Dxf](https://github.com/ixmilia/dxf).

> **Naming note:** identifiers are German because the domain language of the
> project is German (e.g. *Trasse* = roadbed, *Kachel* = tile, *Verbinder* =
> connector, *Fläche* = area, *Höhe* = height). All code comments are in English.

## Project layout

```
*.cs (root)       main window, views and dialogs (WinForms)
Core/
  DxfConverter.cs, TrackModel.cs, Geo.cs, SegmenterSettings.cs
  Trassen/        roadbed detection and data model
  Segmentierung/  segmentation, fit test, connectors
  Anordnung/      nesting
  Export/         DXF and PDF export, stroke font
Rendering/        zoom/pan base view with magnifier
Utils/            segment colours
Resources/        program icon
TEST/
  WinTrack_Export/      sample WinTrack plans (DXF) with preview images
  KachelnFuerDenLaser/  the resulting tile files for the laser, per plan
  Montageplaene/        the resulting assembly plans (PDF)
DXFSEGMENTER/     release notes (LIESMICH.txt); the .exe is published as a GitHub release
```

## Results with the sample plans

Default settings (tile 410 × 400 mm), files in `TEST/WinTrack_Export`:

| Plan | Roadbed pieces | Connectors | Tiles |
|---|---|---|---|
| Branch line with ramp (`Nebenbahn.dxf`) | 9 | 10 | 3 |
| Station with turnouts and crossing (`Bahnhof.dxf`) | 23 | 33 | 8 |
| Staging yard with ramp (`SBH.dxf`) | 22 | 44 | 9 |

Processing time is about one second per plan. The tile files and assembly plans
produced from these plans are in `TEST/KachelnFuerDenLaser` and
`TEST/Montageplaene`.

## Limitations

- Tailored to WinTrack exports; other programs need roadbed edges in a dedicated colour.
- Height interpolation is only as good as the height markers; a marker placed
  exactly between two tracks may be assigned to the wrong one.
- Nesting typically reaches 50–60 % sheet utilisation with curved parts; manual
  tweaking in the tile view can sometimes save a sheet.
- Cuts are always made across the track, never lengthwise between tracks. A
  station board of many merged parallel tracks that is wider than the tile
  cannot be split; the program reports it, and switching off *Lücken zwischen
  Trassen schließen* in the settings keeps every track a separate board.

## Safety

Laser cutting wood produces smoke and fire risk. Use proper extraction, wear
eye protection suitable for your laser's wavelength and never leave the machine
unattended.

## License

Released under the [MIT License](LICENSE). The third-party libraries
Clipper2 (Boost Software License 1.0) and IxMilia.Dxf (MIT) keep their own licenses.

---

© 2026 CANguru
