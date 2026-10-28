using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Clipper2Lib;
using DxfSegmenter.Core.Segmentierung;
using DxfSegmenter.Core.Trassen;
using IxMilia.Dxf;
using IxMilia.Dxf.Entities;

namespace DxfSegmenter.Core.Export
{
    /// <summary>
    /// DXF output for the laser cutter and for assembly.
    /// </summary>
    /// <remarks>
    /// Tile files (one file per tile, origin = lower-left tile corner):
    /// <list type="bullet">
    /// <item>SCHNITT – contours to cut</item>
    /// <item>GRAVUR – segment numbers to engrave</item>
    /// <item>KACHEL – tile frame (optional, must not be cut!)</item>
    /// <item>HILFSLINIEN – guide lines for gluing the foam rubber (engrave lightly, do not cut!)</item>
    /// </list>
    /// Assembly plan: all segments at their installed position with numbers,
    /// connectors on layer VERBINDER, and the original track plan on layer
    /// GLEISPLAN.
    /// </remarks>
    public static class DxfExport
    {
        private const string LayerSchnitt = "SCHNITT";
        private const string LayerGravur = "GRAVUR";
        private const string LayerKachel = "KACHEL";
        private const string LayerGleis = "GLEISPLAN";
        private const string LayerVerbinder = "VERBINDER";
        private const string LayerHilfslinien = "HILFSLINIEN";

        /// <summary>
        /// Writes one DXF per used tile, named "&lt;base&gt;_KachelNN.dxf" next to
        /// <paramref name="basisPfad"/>, and returns the file names. Unplaced
        /// segments are skipped; connectors are cut but not numbered.
        /// </summary>
        public static List<string> ExportiereKacheln(
            IReadOnlyList<Segment> segmente,
            SegmenterSettings settings,
            string basisPfad)
        {
            var dateien = new List<string>();
            string ordner = Path.GetDirectoryName(basisPfad) ?? ".";
            string name = Path.GetFileNameWithoutExtension(basisPfad);

            var kacheln = segmente
                .Where(s => s.IstPlatziert)
                .GroupBy(s => s.Kachel)
                .OrderBy(g => g.Key)
                .ToList();

            int nr = 0;
            foreach (var kachel in kacheln)
            {
                var file = NeueDatei();

                foreach (var seg in kachel.OrderBy(s => s.Nummer))
                {
                    var form = seg.FormAufKachel();
                    SchreibeKonturen(file, form, LayerSchnitt, geschlossen: true);

                    if (seg.Hilfslinien.Count > 0)
                        SchreibeKonturen(file, seg.HilfslinienAufKachel(), LayerHilfslinien, geschlossen: false);

                    if (settings.NummernGravieren && !seg.IstVerbinder)
                        SchreibeNummer(file, form, seg.Bezeichnung, settings.SchriftHoehe);
                }

                if (settings.KachelrahmenExportieren)
                {
                    SchreibeKonturen(
                        file,
                        new PathsD { Geo.RectPath(0, 0, settings.KachelBreite, settings.KachelHoehe) },
                        LayerKachel,
                        geschlossen: true);
                }

                string pfad = Path.Combine(ordner, $"{name}_Kachel{++nr:00}.dxf");
                file.Save(pfad);
                dateien.Add(pfad);
            }

            return dateien;
        }

        /// <summary>Writes the assembly plan: all parts in layout coordinates over the original track plan.</summary>
        public static void ExportiereMontageplan(
            TrackModel model,
            IReadOnlyList<Segment> segmente,
            SegmenterSettings settings,
            string pfad)
        {
            var file = NeueDatei();

            foreach (var line in model.Lines)
            {
                file.Entities.Add(new DxfLine(line.P1, line.P2)
                {
                    Layer = LayerGleis,
                    Color = DxfColor.FromIndex(8)
                });
            }

            foreach (var arc in model.Arcs)
            {
                file.Entities.Add(new DxfArc(arc.Center, arc.Radius, arc.StartAngle, arc.EndAngle)
                {
                    Layer = LayerGleis,
                    Color = DxfColor.FromIndex(8)
                });
            }

            foreach (var seg in segmente)
            {
                if (seg.IstVerbinder)
                {
                    SchreibeKonturen(file, seg.Form, LayerVerbinder, geschlossen: true);
                    continue;
                }

                SchreibeKonturen(file, seg.Form, LayerSchnitt, geschlossen: true);

                if (seg.Hilfslinien.Count > 0)
                    SchreibeKonturen(file, seg.Hilfslinien, LayerHilfslinien, geschlossen: false);

                SchreibeNummer(file, seg.Form, seg.Bezeichnung, Math.Max(settings.SchriftHoehe, 10.0));
            }

            file.Save(pfad);
        }

        // ---------------------------------------------------------
        // HELPERS
        // ---------------------------------------------------------
        // New DXF (AutoCAD 2000 format, units mm) with all layers predefined.
        private static DxfFile NeueDatei()
        {
            var file = new DxfFile();
            file.Header.Version = DxfAcadVersion.R2000;
            file.Header.DefaultDrawingUnits = DxfUnits.Millimeters;

            file.Layers.Add(new DxfLayer(LayerSchnitt, DxfColor.FromIndex(1)));
            file.Layers.Add(new DxfLayer(LayerGravur, DxfColor.FromIndex(5)));
            file.Layers.Add(new DxfLayer(LayerKachel, DxfColor.FromIndex(8)));
            file.Layers.Add(new DxfLayer(LayerGleis, DxfColor.FromIndex(8)));
            file.Layers.Add(new DxfLayer(LayerVerbinder, DxfColor.FromIndex(30)));
            file.Layers.Add(new DxfLayer(LayerHilfslinien, DxfColor.FromIndex(3)));

            return file;
        }

        // Writes each path as an LWPOLYLINE on the given layer.
        private static void SchreibeKonturen(DxfFile file, IEnumerable<PathD> pfade, string layer, bool geschlossen)
        {
            foreach (var pfad in pfade)
            {
                if (pfad.Count < 2)
                    continue;

                var vertices = pfad.Select(p => new DxfLwPolylineVertex { X = p.x, Y = p.y }).ToList();

                file.Entities.Add(new DxfLwPolyline(vertices)
                {
                    Layer = layer,
                    IsClosed = geschlossen,
                    Color = DxfColor.ByLayer
                });
            }
        }

        // Writes the segment number as stroke-font polylines on layer GRAVUR,
        // placed at the point with the most free space inside the part.
        private static void SchreibeNummer(DxfFile file, PathsD form, string text, double maxHoehe)
        {
            PointD ort = Geo.LabelPoint(form, out double freiraum);

            // Choose the text height so that the text box stays inside the
            // largest free circle of the part.
            double halbeBreite = Strichschrift.TextBreite(text, 1.0) / 2.0;
            double halbeDiagonale = Math.Sqrt(halbeBreite * halbeBreite + 0.25);
            double hoehe = Math.Min(maxHoehe, freiraum * 0.9 / halbeDiagonale);

            if (hoehe < 1.0)
                return;

            SchreibeKonturen(file, Strichschrift.Erzeuge(text, ort, hoehe), LayerGravur, geschlossen: false);
        }
    }
}
