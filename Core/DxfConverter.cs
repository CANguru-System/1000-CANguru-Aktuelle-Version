using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Clipper2Lib;
using IxMilia.Dxf;
using IxMilia.Dxf.Entities;

namespace DxfSegmenter.Core
{
    /// <summary>
    /// Reads a DXF file (typically a WinTrack export) into a <see cref="TrackModel"/>.
    /// </summary>
    public static class DxfConverter
    {
        // ---------------------------------------------------------
        // LOAD DXF AND CONVERT IT INTO A TRACKMODEL
        // ---------------------------------------------------------
        public static TrackModel Load(string filename)
        {
            var file = DxfFile.Load(filename);
            var model = new TrackModel { FileName = filename };

            // -----------------------------------------------------
            // Diagnostic output of the DXF structure (debug only)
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
            // Store the raw geometry in the model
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
            // Keep LWPOLYLINEs, convert classic POLYLINEs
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

    /// <summary>
    /// Helpers for converting DXF curves into point lists.
    /// </summary>
    public static class DxfGeometry
    {
        /// <summary>
        /// Splits an arc into points so that the chord deviation from the true
        /// arc stays below <paramref name="chordTolerance"/> (mm). DXF arcs run
        /// counter-clockwise from start to end angle.
        /// </summary>
        public static List<PointD> TessellateArc(DxfArc arc, double chordTolerance = 0.05)
        {
            double start = NormalizeAngle(arc.StartAngle);
            double end = NormalizeAngle(arc.EndAngle);
            double sweep = end - start;

            if (sweep <= 0.0)
                sweep += 360.0;

            // Angular step (degrees) that keeps the sagitta below the tolerance.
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

        /// <summary>Vertices of a polyline; closed polylines repeat the first point at the end. Bulges are ignored.</summary>
        public static List<PointD> PolylinePoints(DxfLwPolyline poly)
        {
            var pts = poly.Vertices.Select(v => new PointD(v.X, v.Y)).ToList();

            if (poly.IsClosed && pts.Count > 2)
                pts.Add(pts[0]);

            return pts;
        }

        /// <summary>Maps an angle in degrees to the range [0, 360).</summary>
        public static double NormalizeAngle(double angle)
        {
            angle %= 360.0;

            if (angle < 0.0)
                angle += 360.0;

            return angle;
        }
    }
}
