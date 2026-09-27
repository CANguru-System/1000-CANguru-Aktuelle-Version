using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Clipper2Lib;
using IxMilia.Dxf;
using IxMilia.Dxf.Entities;

namespace DxfSegmenter.Core
{
    public static class DxfConverter
    {
        // ---------------------------------------------------------
        // DXF LADEN UND IN TRACKMODEL UMWANDELN
        // ---------------------------------------------------------
        public static TrackModel Load(string filename)
        {
            var file = DxfFile.Load(filename);
            var model = new TrackModel { FileName = filename };

            // -----------------------------------------------------
            // Diagnose der DXF-Struktur
            // -----------------------------------------------------
            Debug.WriteLine("===== DXF ANALYSE =====");

            foreach (var layerGroup in file.Entities.GroupBy(e => e.Layer))
            {
                Debug.WriteLine($"Layer: {layerGroup.Key}");

                foreach (var typeGroup in
                         layerGroup.GroupBy(e => $"{e.GetType().Name} Farbe {e.Color.RawValue}"))
                {
                    Debug.WriteLine(
                        $"   {typeGroup.Key}: {typeGroup.Count()}");
                }
            }

            foreach (var layer in file.Layers)
                model.LayerColors[layer.Name] = layer.Color.RawValue;

            // -----------------------------------------------------
            // Rohgeometrie im Modell speichern
            // -----------------------------------------------------
            model.Lines = file.Entities
                .OfType<DxfLine>()
                .ToList();

            model.Arcs = file.Entities
                .OfType<DxfArc>()
                .ToList();

            model.Texts = file.Entities
                .OfType<DxfText>()
                .ToList();

            // -----------------------------------------------------
            // LWPOLYLINE übernehmen, klassische POLYLINE umwandeln
            // -----------------------------------------------------
            foreach (var lw in file.Entities.OfType<DxfLwPolyline>())
            {
                if (lw.Vertices.Count > 1)
                    model.Polylines.Add(lw);
            }

            foreach (var pl in file.Entities.OfType<DxfPolyline>())
            {
                var vertices = pl.Vertices
                    .Select(v => new DxfLwPolylineVertex
                    {
                        X = v.Location.X,
                        Y = v.Location.Y
                    })
                    .ToList();

                if (vertices.Count > 1)
                {
                    model.Polylines.Add(
                        new DxfLwPolyline(vertices)
                        {
                            IsClosed = pl.IsClosed,
                            Layer = pl.Layer,
                            Color = pl.Color,
                            LineTypeName = pl.LineTypeName
                        });
                }
            }

            Debug.WriteLine(
                $"Lines: {model.Lines.Count}, Arcs: {model.Arcs.Count}, " +
                $"Texts: {model.Texts.Count}, Polylines: {model.Polylines.Count}");

            return model;
        }
    }

    // ---------------------------------------------------------
    // HILFEN FÜR DXF-GEOMETRIE
    // ---------------------------------------------------------
    public static class DxfGeometry
    {
        // Bogen in Stützpunkte zerlegen. Die Sehnenabweichung
        // bleibt unter chordTolerance.
        public static List<PointD> TessellateArc(DxfArc arc, double chordTolerance = 0.05)
        {
            double start = NormalizeAngle(arc.StartAngle);
            double end = NormalizeAngle(arc.EndAngle);
            double sweep = end - start;

            if (sweep <= 0.0)
                sweep += 360.0;

            double r = Math.Max(arc.Radius, 1e-6);
            double maxStep = chordTolerance >= r
                ? 30.0
                : 2.0 * Math.Acos(1.0 - chordTolerance / r) * 180.0 / Math.PI;

            int count = Math.Max(2, (int)Math.Ceiling(sweep / Math.Max(0.2, maxStep)));
            var points = new List<PointD>(count + 1);

            for (int i = 0; i <= count; i++)
            {
                double a = (start + sweep * i / count) * Math.PI / 180.0;
                points.Add(new PointD(
                    arc.Center.X + r * Math.Cos(a),
                    arc.Center.Y + r * Math.Sin(a)));
            }

            return points;
        }

        public static List<PointD> PolylinePoints(DxfLwPolyline poly)
        {
            var pts = poly.Vertices.Select(v => new PointD(v.X, v.Y)).ToList();

            if (poly.IsClosed && pts.Count > 2)
                pts.Add(pts[0]);

            return pts;
        }

        public static double NormalizeAngle(double angle)
        {
            angle %= 360.0;

            if (angle < 0.0)
                angle += 360.0;

            return angle;
        }
    }
}
