using System;
using System.Collections.Generic;
using IxMilia.Dxf;
using IxMilia.Dxf.Entities;

namespace DxfSegmenter.Core
{
    /// <summary>
    /// Raw geometry of a loaded DXF track plan, as read by <see cref="DxfConverter"/>.
    /// </summary>
    /// <remarks>
    /// The model is deliberately "dumb": it only holds the DXF entities. All
    /// interpretation (which lines are roadbed edges, tracks or height
    /// markers) happens later based on the entity colours.
    /// </remarks>
    public class TrackModel
    {
        /// <summary>Full path of the DXF file the model was loaded from.</summary>
        public string FileName { get; set; } = string.Empty;

        // ---------------------------------------------------------
        // RAW DXF GEOMETRY
        // ---------------------------------------------------------
        public List<DxfLine> Lines { get; set; } = new();

        public List<DxfArc> Arcs { get; set; } = new();

        public List<DxfText> Texts { get; set; } = new();

        /// <summary>(LW)POLYLINE objects already present in the DXF (POLYLINE converted to LWPOLYLINE).</summary>
        public List<DxfLwPolyline> Polylines { get; set; } = new();

        /// <summary>Layer colours, needed for entities whose colour is "BYLAYER".</summary>
        public Dictionary<string, int> LayerColors { get; } =
            new(StringComparer.OrdinalIgnoreCase);

        // ---------------------------------------------------------
        // EFFECTIVE COLOUR (AutoCAD colour index)
        // ---------------------------------------------------------

        /// <summary>
        /// Effective colour index of an entity, resolving BYLAYER/BYBLOCK via the
        /// layer table (white/7 if the layer is unknown).
        /// </summary>
        public int ColorOf(DxfEntity entity)
        {
            int raw = entity.Color.RawValue;

            // 0 = BYBLOCK, 256 = BYLAYER
            if (raw == 0 || raw == 256)
            {
                return LayerColors.TryGetValue(entity.Layer ?? string.Empty, out int layerColor)
                    ? Math.Abs(layerColor)
                    : 7;
            }

            return Math.Abs(raw);
        }

        // ---------------------------------------------------------
        // HIDDEN (DASHED / DOTTED) ENTITIES
        // ---------------------------------------------------------

        /// <summary>
        /// True for entities drawn with a non-continuous line type. WinTrack
        /// uses dotted lines for hidden track (tunnels, staging yards); such
        /// track is processed like any other.
        /// </summary>
        public static bool IsDotted(DxfEntity entity)
        {
            string name = entity.LineTypeName ?? string.Empty;

            return name.Length > 0 &&
                   !name.Equals("CONTINUOUS", StringComparison.OrdinalIgnoreCase) &&
                   !name.Equals("BYLAYER", StringComparison.OrdinalIgnoreCase) &&
                   !name.Equals("BYBLOCK", StringComparison.OrdinalIgnoreCase);
        }

        // ---------------------------------------------------------
        // OVERALL BOUNDING BOX
        // ---------------------------------------------------------

        /// <summary>Bounding box of all lines, arcs and polylines; false if the model is empty.</summary>
        public bool TryGetBounds(out double minX, out double minY, out double maxX, out double maxY)
        {
            double x0 = double.MaxValue, y0 = double.MaxValue;
            double x1 = double.MinValue, y1 = double.MinValue;
            bool found = false;

            // Out parameters cannot be captured by a local function, hence the locals.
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
