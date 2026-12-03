using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Clipper2Lib;
using DxfSegmenter.Core.Anordnung;
using DxfSegmenter.Core.Segmentierung;
using DxfSegmenter.Core.Trassen;

namespace DxfSegmenter.Core.Moosgummi
{
    /// <summary>
    /// Plans the foam rubber layer between roadbed and track.
    /// </summary>
    /// <remarks>
    /// The foam rubber follows the track: it is a band of
    /// <see cref="MoosgummiSettings.StreifenBreite"/> centred on every track
    /// centre line, clipped to the roadbed. Where tracks diverge or cross,
    /// the bands overlap and merge into a turnout piece, just like the
    /// roadbed itself. Parallel station tracks keep separate strips.
    /// The strips are cut and nested with the same code as the roadbed,
    /// but independently of it, so their joints are usually staggered
    /// against the roadbed joints. They get no connectors (plain ends).
    /// </remarks>
    public static class MoosgummiPlaner
    {
        // Parts smaller than this (mm²) are clipping artefacts.
        private const double MinFlaeche = 100.0;

        // Guide lines closer than this to a roadbed edge or cut are dropped (mm).
        private const double RandAbstandLinien = 1.0;

        // Shorter guide line pieces are dropped (mm).
        private const double MinLinienLaenge = 3.0;

        /// <summary>
        /// Foam rubber area of one roadbed area: bands around all centre
        /// lines, clipped to the roadbed.
        /// </summary>
        public static PathsD StreifenFlaeche(TrassenFlaeche flaeche, double breite)
        {
            double halb = breite / 2.0;

            var offen = new PathsD(flaeche.Mittellinien.Where(m => !m.Geschlossen && m.Punkte.Count > 1).Select(m => m.Punkte));
            var ringe = new PathsD(flaeche.Mittellinien.Where(m => m.Geschlossen && m.Punkte.Count > 2).Select(m => m.Punkte));

            var baender = new PathsD();
            if (offen.Count > 0)
                baender.AddRange(Clipper.InflatePaths(offen, halb, JoinType.Round, EndType.Butt, 2.0, Geo.Precision, 0.1));
            if (ringe.Count > 0)
                baender.AddRange(Clipper.InflatePaths(ringe, halb, JoinType.Round, EndType.Joined, 2.0, Geo.Precision, 0.1));

            var band = Clipper.Union(baender, new PathsD(), FillRule.NonZero, Geo.Precision);
            var holz = Clipper.Union(new PathsD(flaeche.Teile.SelectMany(t => t)), new PathsD(), FillRule.EvenOdd, Geo.Precision);

            return Clipper.Intersect(band, holz, FillRule.NonZero, Geo.Precision);
        }

        /// <summary>
        /// Network of foam rubber areas with the same centre lines and
        /// heights as the roadbed network; input for the segmentation.
        /// </summary>
        public static TrassenNetz BaueNetz(TrassenNetz holz, double breite)
        {
            var netz = new TrassenNetz { Breite = breite };

            foreach (var f in holz.Flaechen)
            {
                var neu = new TrassenFlaeche { Id = f.Id, HoeheMin = f.HoeheMin, HoeheMax = f.HoeheMax };
                neu.Mittellinien.AddRange(f.Mittellinien);

                foreach (var teil in Geo.BooleanParts(ClipType.Union, StreifenFlaeche(f, breite), new PathsD()))
                {
                    if (Geo.Area(teil) >= MinFlaeche)
                        neu.Teile.Add(teil);
                }

                if (neu.Teile.Count > 0)
                    netz.Flaechen.Add(neu);
            }

            return netz;
        }

        // Minimum distance of a foam rubber joint from a roadbed joint (mm),
        // so that the foam bridges the roadbed joints.
        private const double StossVersatz = 40.0;

        /// <summary>
        /// Cuts the foam rubber into pieces that fit the foam sheet and
        /// arranges them on sheets. The pieces are numbered from 1 and
        /// labelled "M1", "M2", …; messages get the prefix "Moosgummi:".
        /// If the roadbed pieces are given, the foam joints keep a distance
        /// of <see cref="StossVersatz"/> from the roadbed joints.
        /// </summary>
        public static List<Segment> Segmentiere(
            TrassenNetz holzNetz,
            MoosgummiSettings mg,
            SegmenterSettings holzSettings,
            List<string> hinweise,
            IProgress<string>? progress = null,
            CancellationToken ct = default,
            IReadOnlyList<Segment>? holz = null)
        {
            var settings = mg.AlsSegmenterSettings(holzSettings);
            var netz = BaueNetz(holzNetz, mg.StreifenBreite);
            var sperrzonen = holz != null ? Fugenzonen(holz, StossVersatz) : null;

            var eigene = new List<string>();
            var segmente = TrassenSegmentierer.Segmentiere(netz, settings, eigene, progress, ct, sperrzonen)
                .Select(s => s.Als(SegmentArt.Moosgummi, "M"))
                .ToList();

            hinweise.AddRange(eigene.Select(h => "Moosgummi: " + h));

            progress?.Report("Ordne Moosgummi an …");
            Nester.Anordnen(segmente, settings, progress, ct);
            return segmente;
        }

        /// <summary>
        /// Zones around all joints between two adjacent roadbed pieces,
        /// grown by <paramref name="abstand"/>.
        /// </summary>
        public static PathsD Fugenzonen(IReadOnlyList<Segment> holz, double abstand)
        {
            const double Fuge = 0.1;

            var teile = holz.Where(s => !s.IstVerbinder).ToList();
            var gross = teile
                .Select(s => Clipper.InflatePaths(s.Form, Fuge, JoinType.Miter, EndType.Polygon, 2.0, Geo.Precision))
                .ToList();
            var boxen = gross.Select(g => Clipper.GetBounds(g)).ToList();

            var zonen = new PathsD();
            for (int i = 0; i < teile.Count; i++)
            {
                for (int j = i + 1; j < teile.Count; j++)
                {
                    var a = boxen[i];
                    var b = boxen[j];
                    if (a.left > b.right || a.right < b.left || a.top > b.bottom || a.bottom < b.top)
                        continue;

                    var fuge = Clipper.Intersect(gross[i], gross[j], FillRule.NonZero, Geo.Precision);
                    if (Geo.Area(fuge) > 0.5)
                        zonen.AddRange(Clipper.InflatePaths(fuge, abstand, JoinType.Round, EndType.Polygon, 2.0, Geo.Precision, 0.5));
                }
            }

            return Clipper.Union(zonen, new PathsD(), FillRule.NonZero, Geo.Precision);
        }

        /// <summary>
        /// Sets the guide lines on all roadbed pieces: the edges of the foam
        /// rubber strip, without the parts that run along a roadbed edge or
        /// a cut. Removes them if <paramref name="setzen"/> is false.
        /// </summary>
        public static void SetzeHilfslinien(List<Segment> holz, TrassenNetz holzNetz, double breite, bool setzen = true)
        {
            var umrisse = new Dictionary<int, PathsD>();

            if (setzen)
            {
                foreach (var f in holzNetz.Flaechen)
                {
                    // Outline of the strip area as closed polylines.
                    var linien = new PathsD();
                    foreach (var kontur in StreifenFlaeche(f, breite).Where(k => k.Count > 2))
                    {
                        var p = new PathD(kontur) { kontur[0] };
                        linien.Add(p);
                    }
                    umrisse[f.Id] = linien;
                }
            }

            foreach (var seg in holz.Where(s => s.Art == SegmentArt.Trasse))
            {
                seg.Hilfslinien = new PathsD();

                if (!setzen || !umrisse.TryGetValue(seg.FlaecheId, out var linien) || linien.Count == 0)
                    continue;

                var innen = Clipper.InflatePaths(seg.Form, -RandAbstandLinien, JoinType.Miter, EndType.Polygon, 2.0, Geo.Precision);
                if (innen.Count == 0)
                    continue;

                var clipper = new ClipperD(Geo.Precision);
                clipper.AddOpenSubject(linien);
                clipper.AddClip(innen);

                var geschlossen = new PathsD();
                var offen = new PathsD();
                clipper.Execute(ClipType.Intersection, FillRule.NonZero, geschlossen, offen);

                seg.Hilfslinien = new PathsD(offen.Where(l => Laenge(l) >= MinLinienLaenge));
            }
        }

        private static double Laenge(PathD p)
        {
            double l = 0;
            for (int i = 1; i < p.Count; i++)
                l += Geo.Dist(p[i - 1], p[i]);
            return l;
        }
    }
}
