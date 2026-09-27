using System;
using System.Collections.Generic;
using IxMilia.Dxf;
using IxMilia.Dxf.Entities;

namespace DxfSegmenter.Core
{
    public class TrackModel
    {
        public string FileName { get; set; } = string.Empty;

        // ---------------------------------------------------------
        // ROHGEOMETRIE AUS DEM DXF
        // ---------------------------------------------------------
        public List<DxfLine> Lines { get; set; } = new();

        public List<DxfArc> Arcs { get; set; } = new();

        public List<DxfText> Texts { get; set; } = new();

        // Im DXF bereits vorhandene (LW)POLYLINE-Objekte.
        public List<DxfLwPolyline> Polylines { get; set; } = new();

        // Layerfarben für Objekte mit Farbe "VONLAYER".
        public Dictionary<string, int> LayerColors { get; } =
            new(StringComparer.OrdinalIgnoreCase);

        // ---------------------------------------------------------
        // WIRKSAME FARBE (AutoCAD-Farbindex)
        // ---------------------------------------------------------
        public int ColorOf(DxfEntity entity)
        {
            int raw = entity.Color.RawValue;

            // 0 = VONBLOCK, 256 = VONLAYER
            if (raw == 0 || raw == 256)
            {
                return LayerColors.TryGetValue(entity.Layer ?? string.Empty, out int layerColor)
                    ? Math.Abs(layerColor)
                    : 7;
            }

            return Math.Abs(raw);
        }

        // ---------------------------------------------------------
        // VERDECKTE (GESTRICHELTE / GEPUNKTETE) OBJEKTE
        // ---------------------------------------------------------
        public static bool IsDotted(DxfEntity entity)
        {
            string name = entity.LineTypeName ?? string.Empty;

            return name.Length > 0 &&
                   !name.Equals("CONTINUOUS", StringComparison.OrdinalIgnoreCase) &&
                   !name.Equals("BYLAYER", StringComparison.OrdinalIgnoreCase) &&
                   !name.Equals("BYBLOCK", StringComparison.OrdinalIgnoreCase);
        }

        // ---------------------------------------------------------
        // GESAMT-BOUNDING-BOX
        // ---------------------------------------------------------
        public bool TryGetBounds(out double minX, out double minY, out double maxX, out double maxY)
        {
            double x0 = double.MaxValue, y0 = double.MaxValue;
            double x1 = double.MinValue, y1 = double.MinValue;
            bool found = false;

            void Include(double x, double y)
            {
                x0 = Math.Min(x0, x);
                y0 = Math.Min(y0, y);
                x1 = Math.Max(x1, x);
                y1 = Math.Max(y1, y);
                found = true;
            }

            foreach (var line in Lines)
            {
                Include(line.P1.X, line.P1.Y);
                Include(line.P2.X, line.P2.Y);
            }

            foreach (var arc in Arcs)
            {
                foreach (var p in DxfGeometry.TessellateArc(arc, 1.0))
                    Include(p.x, p.y);
            }

            foreach (var poly in Polylines)
            {
                foreach (var v in poly.Vertices)
                    Include(v.X, v.Y);
            }

            minX = x0;
            minY = y0;
            maxX = x1;
            maxY = y1;
            return found;
        }
    }
}
