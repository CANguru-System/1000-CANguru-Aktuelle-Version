using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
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
            var model = new TrackModel();

            // -----------------------------------------------------
            // Diagnose der DXF-Struktur
            // -----------------------------------------------------
            Debug.WriteLine("===== DXF ANALYSE =====");

            foreach (var layerGroup in file.Entities.GroupBy(e => e.Layer))
            {
                Debug.WriteLine($"Layer: {layerGroup.Key}");

                foreach (var typeGroup in
                         layerGroup.GroupBy(e => e.GetType().Name))
                {
                    Debug.WriteLine(
                        $"   {typeGroup.Key}: {typeGroup.Count()}");
                }
            }

            // -----------------------------------------------------
            // Rohgeometrie im Modell speichern
            // -----------------------------------------------------
            model.Lines = file.Entities
                .OfType<DxfLine>()
                .ToList();

            model.Arcs = file.Entities
                .OfType<DxfArc>()
                .ToList();

            var polys = new List<DxfLwPolyline>();

            // -----------------------------------------------------
            // Entities nach WinTrack-Ebene gruppieren
            //
            // Die Layernummer bezeichnet die Anlagenebene.
            // Sie entscheidet nicht über den Geometrietyp.
            // -----------------------------------------------------
            var groups = file.Entities.GroupBy(e => e.Layer);

            foreach (var group in groups)
            {
                // -------------------------------------------------
                // Bereits vorhandene LWPOLYLINE übernehmen
                // -------------------------------------------------
                foreach (var lw in group.OfType<DxfLwPolyline>())
                {
                    if (lw.Vertices.Count > 1)
                        polys.Add(lw);
                }

                // -------------------------------------------------
                // Klassische POLYLINE in LWPOLYLINE konvertieren
                // -------------------------------------------------
                foreach (var pl in group.OfType<DxfPolyline>())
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
                        polys.Add(
                            new DxfLwPolyline(vertices));
                    }
                }

                // -------------------------------------------------
                // Einzelne LINE- und ARC-Elemente rekonstruieren
                //
                // Die Rekonstruktion erfolgt unabhängig von der
                // Anlagenebene. Damit funktionieren beispielsweise
                // Layer 8, 10 und 12 gleich.
                // -------------------------------------------------
                bool containsLines = group.OfType<DxfLine>().Any();
                bool containsArcs = group.OfType<DxfArc>().Any();

                if (containsLines || containsArcs)
                {
                    var reconstructed =
                        RekonstruiereKetten(group);

                    polys.AddRange(reconstructed);
                }
            }

            model.Polylines = polys;

            // -----------------------------------------------------
            // Vorläufige Track- und Trassenerkennung
            //
            // Diese verwendet derzeit weiterhin die beiden längsten
            // Polylinien. Das ist lediglich eine Zwischenlösung.
            // -----------------------------------------------------
            DxfLoader.ErzeugeTracks(model);
            DxfLoader.ErzeugeTrassen(model);

            Debug.WriteLine(
                $"Polylines: {model.Polylines.Count}");

            Debug.WriteLine(
                $"Trassen: {model.Trassen.Count}");

            Debug.WriteLine(
                $"Lines: {model.Lines.Count}");

            Debug.WriteLine(
                $"Arcs: {model.Arcs.Count}");

            return model;
        }

        // ---------------------------------------------------------
        // SEGMENTKETTEN REKONSTRUIEREN
        //
        // Diese Methode ist der bestehende vorläufige Algorithmus.
        // Er unterstützt einfache zusammenhängende Ketten, ist aber
        // noch nicht für beliebige Verzweigungen optimiert.
        // ---------------------------------------------------------
        private static List<DxfLwPolyline> RekonstruiereKetten(
            IEnumerable<DxfEntity> entities,
            double tolerance = 0.5)
        {
            var segmente =
                new List<(PointF A, PointF B)>();

            // -----------------------------------------------------
            // LINE und ARC in Start-/Endpunktpaare umwandeln
            // -----------------------------------------------------
            foreach (var entity in entities)
            {
                if (entity is DxfLine line)
                {
                    var start = new PointF(
                        (float)line.P1.X,
                        (float)line.P1.Y);

                    var end = new PointF(
                        (float)line.P2.X,
                        (float)line.P2.Y);

                    segmente.Add((start, end));
                }
                else if (entity is DxfArc arc)
                {
                    var startPoint =
                        BerechneBogenpunkt(
                            arc,
                            arc.StartAngle);

                    var endPoint =
                        BerechneBogenpunkt(
                            arc,
                            arc.EndAngle);

                    segmente.Add(
                        (startPoint, endPoint));
                }
            }

            if (segmente.Count == 0)
                return new List<DxfLwPolyline>();

            var comparer =
                new PointFTolerantComparer(tolerance);

            // -----------------------------------------------------
            // Verbindungsübersicht aufbauen
            //
            // Beide Richtungen speichern, weil DXF-Linien in
            // beliebiger Zeichenrichtung vorliegen können.
            // -----------------------------------------------------
            var lookup =
                new Dictionary<PointF, List<PointF>>(
                    comparer);

            foreach (var segment in segmente)
            {
                AddConnection(
                    lookup,
                    segment.A,
                    segment.B);

                AddConnection(
                    lookup,
                    segment.B,
                    segment.A);
            }

            var polylines =
                new List<DxfLwPolyline>();

            // Verarbeitete geometrische Kanten merken.
            var visitedEdges =
                new HashSet<string>();

            // -----------------------------------------------------
            // Offene Ketten zuerst beginnen
            //
            // Ein Punkt mit genau einem Nachbarn ist ein Endpunkt
            // einer offenen Kette.
            // -----------------------------------------------------
            foreach (var startPoint in lookup.Keys.ToList())
            {
                if (lookup[startPoint].Count != 1)
                    continue;

                while (HasUnvisitedEdge(
                           startPoint,
                           lookup,
                           visitedEdges))
                {
                    var chain =
                        BuildChain(
                            startPoint,
                            lookup,
                            visitedEdges);

                    AddPolyline(
                        polylines,
                        chain);
                }
            }

            // -----------------------------------------------------
            // Übrige Kanten bearbeiten
            //
            // Damit werden insbesondere geschlossene Schleifen
            // berücksichtigt, die keinen eindeutigen Endpunkt haben.
            // -----------------------------------------------------
            foreach (var startPoint in lookup.Keys.ToList())
            {
                while (HasUnvisitedEdge(
                           startPoint,
                           lookup,
                           visitedEdges))
                {
                    var chain =
                        BuildChain(
                            startPoint,
                            lookup,
                            visitedEdges);

                    AddPolyline(
                        polylines,
                        chain);
                }
            }

            return polylines;
        }

        // ---------------------------------------------------------
        // VERBINDUNG ZUM LOOKUP HINZUFÜGEN
        // ---------------------------------------------------------
        private static void AddConnection(
            Dictionary<PointF, List<PointF>> lookup,
            PointF from,
            PointF to)
        {
            if (!lookup.TryGetValue(
                    from,
                    out var neighbours))
            {
                neighbours = new List<PointF>();
                lookup[from] = neighbours;
            }

            if (!neighbours.Contains(to))
                neighbours.Add(to);
        }

        // ---------------------------------------------------------
        // PRÜFEN, OB NOCH EINE UNBESUCHTE KANTE EXISTIERT
        // ---------------------------------------------------------
        private static bool HasUnvisitedEdge(
            PointF point,
            Dictionary<PointF, List<PointF>> lookup,
            HashSet<string> visitedEdges)
        {
            if (!lookup.TryGetValue(
                    point,
                    out var neighbours))
            {
                return false;
            }

            foreach (var neighbour in neighbours)
            {
                string edgeKey =
                    CreateEdgeKey(
                        point,
                        neighbour);

                if (!visitedEdges.Contains(edgeKey))
                    return true;
            }

            return false;
        }

        // ---------------------------------------------------------
        // EINE ZUSAMMENHÄNGENDE KETTE AUFBAUEN
        // ---------------------------------------------------------
        private static List<PointF> BuildChain(
            PointF startPoint,
            Dictionary<PointF, List<PointF>> lookup,
            HashSet<string> visitedEdges)
        {
            var result = new List<PointF>();

            PointF current = startPoint;
            PointF? previous = null;

            result.Add(current);

            while (lookup.TryGetValue(
                       current,
                       out var neighbours))
            {
                PointF? next = null;

                // Eine noch nicht besuchte Kante suchen.
                foreach (var candidate in neighbours)
                {
                    string edgeKey =
                        CreateEdgeKey(
                            current,
                            candidate);

                    if (visitedEdges.Contains(edgeKey))
                        continue;

                    // Wenn möglich, nicht sofort zurückgehen.
                    if (previous.HasValue &&
                        PointsEqual(
                            candidate,
                            previous.Value))
                    {
                        continue;
                    }

                    next = candidate;
                    break;
                }

                // Falls nur die Rückrichtung übrig ist.
                if (!next.HasValue)
                {
                    foreach (var candidate in neighbours)
                    {
                        string edgeKey =
                            CreateEdgeKey(
                                current,
                                candidate);

                        if (!visitedEdges.Contains(edgeKey))
                        {
                            next = candidate;
                            break;
                        }
                    }
                }

                if (!next.HasValue)
                    break;

                string selectedEdge =
                    CreateEdgeKey(
                        current,
                        next.Value);

                visitedEdges.Add(selectedEdge);

                previous = current;
                current = next.Value;

                result.Add(current);

                // An Verzweigungen eine Kette beenden.
                // Die weiteren Zweige werden anschließend als
                // eigene Ketten bearbeitet.
                if (lookup.TryGetValue(
                        current,
                        out var currentNeighbours) &&
                    currentNeighbours.Count > 2)
                {
                    break;
                }

                // Geschlossene Schleife erkannt.
                if (result.Count > 2 &&
                    PointsEqual(
                        current,
                        startPoint))
                {
                    break;
                }
            }

            return result;
        }

        // ---------------------------------------------------------
        // KETTE ALS LWPOLYLINE SPEICHERN
        // ---------------------------------------------------------
        private static void AddPolyline(
            List<DxfLwPolyline> polylines,
            List<PointF> chain)
        {
            if (chain == null || chain.Count < 2)
                return;

            var vertices = chain
                .Select(point =>
                    new DxfLwPolylineVertex
                    {
                        X = point.X,
                        Y = point.Y
                    })
                .ToList();

            bool isClosed =
                chain.Count > 2 &&
                PointsEqual(
                    chain[0],
                    chain[^1]);

            var polyline =
                new DxfLwPolyline(vertices)
                {
                    IsClosed = isClosed
                };

            polylines.Add(polyline);
        }

        // ---------------------------------------------------------
        // PUNKT AUF EINEM KREISBOGEN BERECHNEN
        // ---------------------------------------------------------
        private static PointF BerechneBogenpunkt(
            DxfArc arc,
            double angleDegrees)
        {
            double angleRadians =
                angleDegrees * Math.PI / 180.0;

            double x =
                arc.Center.X +
                arc.Radius * Math.Cos(angleRadians);

            double y =
                arc.Center.Y +
                arc.Radius * Math.Sin(angleRadians);

            return new PointF(
                (float)x,
                (float)y);
        }

        // ---------------------------------------------------------
        // EINDEUTIGEN SCHLÜSSEL FÜR EINE UNGERICHTETE KANTE ERZEUGEN
        // ---------------------------------------------------------
        private static string CreateEdgeKey(
            PointF a,
            PointF b)
        {
            string keyA =
                $"{Math.Round(a.X, 3)};" +
                $"{Math.Round(a.Y, 3)}";

            string keyB =
                $"{Math.Round(b.X, 3)};" +
                $"{Math.Round(b.Y, 3)}";

            return string.CompareOrdinal(
                       keyA,
                       keyB) <= 0
                ? $"{keyA}|{keyB}"
                : $"{keyB}|{keyA}";
        }

        // ---------------------------------------------------------
        // PUNKTE VERGLEICHEN
        // ---------------------------------------------------------
        private static bool PointsEqual(
            PointF a,
            PointF b,
            double tolerance = 0.001)
        {
            double dx = a.X - b.X;
            double dy = a.Y - b.Y;

            return dx * dx + dy * dy <=
                   tolerance * tolerance;
        }
    }
}