using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Builder
{
    /// <summary>
    /// Measures a model of a wing, tail or fin: slices it across the span and finds the straight-edged wing that lies in it, with its
    /// sweep, dihedral, twist, thickness and curve. Works on loose triangles, so an open or untidy model is fine.
    /// </summary>
    public sealed class WingFit
    {
        public Vec3 Root; public double Span, RootChord, TipChord, SweepDeg, LeanDeg, IncidenceDeg, TwistDeg, RootThickness, TipThickness, Camber, CamberAt = 0.4;
        /// <summary>How much of the model's outline the fitted wing covers and is covered by (0 to 1).</summary>
        public double Match;

        private const int Stations = 32;

        private struct Slice { public double S, Lead, Trail, LeadH, TrailH, Thick, Camber, CamberAt; }

        /// <summary>The wing in these triangles (one side of the plane; each three points in a row). Null when there is nothing flat enough to be one.</summary>
        public static WingFit? Of(List<Vec3> tris, bool vertical)
        {
            if (tris.Count < 6) return null;
            // The way the span goes, seen from the front: the long axis of the area, then straightened along the leading edge.
            double area = 0, mx = 0, my = 0, xx = 0, xy = 0, yy = 0;
            for (int i = 0; i + 2 < tris.Count; i += 3)
            {
                double a = Vec3.Cross(tris[i + 1] - tris[i], tris[i + 2] - tris[i]).Length / 2; if (!(a > 0)) continue;
                var c = (tris[i] + tris[i + 1] + tris[i + 2]) / 3;
                area += a; mx += a * c.X; my += a * c.Y; xx += a * c.X * c.X; xy += a * c.X * c.Y; yy += a * c.Y * c.Y;
            }
            if (!(area > 1e-6)) return null;
            mx /= area; my /= area; xx = xx / area - mx * mx; xy = xy / area - mx * my; yy = yy / area - my * my;
            double angle = 0.5 * System.Math.Atan2(2 * xy, xx - yy);
            var span = new Vec3(System.Math.Cos(angle), System.Math.Sin(angle), 0);
            if (vertical ? span.Y < 0 : span.X < 0) span = span * -1;
            var from = new Vec3(mx, my, 0);
            var cut = new List<Slice>(); double s0 = 0, s1 = 0; var up = Vec3.Up;
            for (int round = 0; round < 3; round++)
            {
                up = new Vec3(-span.Y, span.X, 0);
                (cut, s0, s1) = Slices(tris, from, span, up);
                if (cut.Count < 4 || s1 - s0 < 0.02) return null;
                var (h0, slope) = Line(cut.Select(c => (c.S, c.LeadH, 1.0)).ToList(), 0.02 * (s1 - s0));
                if (System.Math.Abs(slope) < 1e-4) break;
                span = (span + up * slope).Normalized;
            }
            double chord = cut.Average(c => c.Lead - c.Trail);
            if (!(chord > 0.01)) return null;
            var (l0, l1) = Line(cut.Select(c => (c.S, c.Lead, 1.0)).ToList(), 0.03 * chord);
            var (t0, t1) = Line(cut.Select(c => (c.S, c.Trail, 1.0)).ToList(), 0.03 * chord);
            var (y0, y1) = Line(cut.Select(c => (c.S, c.LeadH, 1.0)).ToList(), 0.01 * chord);
            double Lead(double s) => l0 + l1 * s; double Trail(double s) => t0 + t1 * s;
            double rootChord = System.Math.Max(0.05, Lead(s0) - Trail(s0)), tipChord = System.Math.Max(0.02, Lead(s1) - Trail(s1));

            // The chord's own tilt: nose up is positive, as the builder's incidence.
            var (i0, i1) = Line(cut.Select(c => (c.S, System.Math.Asin(Clamp((c.LeadH - c.TrailH) / System.Math.Max(0.01, c.Lead - c.Trail), -0.5, 0.5)) * 180 / System.Math.PI, c.Lead - c.Trail)).ToList(), 0.4);
            double tiltRoot = i0 + i1 * s0, tiltTip = i0 + i1 * s1, twist = tiltTip - tiltRoot;
            if (System.Math.Abs(twist) < 0.4) { tiltRoot = (tiltRoot + tiltTip) / 2; twist = 0; }
            if (System.Math.Abs(tiltRoot) < 0.25) tiltRoot = 0;

            var full = cut.Where(c => c.S < s0 + 0.9 * (s1 - s0)).ToList(); if (full.Count < 3) full = cut;
            var (k0, k1) = Line(full.Select(c => (c.S, c.Thick, 1.0)).ToList(), 0.01);
            double thickRoot = Clamp(k0 + k1 * s0, 0.02, 0.3), thickTip = Clamp(k0 + k1 * s1, 0.02, 0.3);
            double camber = Median(full.Select(c => c.Camber)), at = Median(full.Where(c => System.Math.Abs(c.Camber) > 0.004).Select(c => c.CamberAt).DefaultIfEmpty(0.4));

            // Both outlines side by side: what they share of what either has.
            double both = 0, either = 0;
            foreach (var c in cut)
            {
                double a = System.Math.Min(Lead(c.S), c.Lead) - System.Math.Max(Trail(c.S), c.Trail), b = System.Math.Max(Lead(c.S), c.Lead) - System.Math.Min(Trail(c.S), c.Trail);
                both += System.Math.Max(0, a); either += b;
            }
            var root = from + span * s0 + up * (y0 + y1 * s0);
            double lean = System.Math.Atan2(span.Y, span.X) * 180 / System.Math.PI;
            return new WingFit
            {
                Root = new Vec3(root.X, root.Y, Lead(s0)), Span = s1 - s0, RootChord = rootChord, TipChord = tipChord,
                SweepDeg = System.Math.Atan2(Lead(s0) - Lead(s1), s1 - s0) * 180 / System.Math.PI,
                LeanDeg = vertical ? 90 - lean : lean, IncidenceDeg = Clamp(tiltRoot, -10, 10), TwistDeg = Clamp(twist, -30, 30),
                RootThickness = thickRoot, TipThickness = thickTip, Camber = System.Math.Abs(camber) < 0.004 ? 0 : Clamp(camber, -WingSection.MostCamber, WingSection.MostCamber), CamberAt = Clamp(at, 0.15, 0.8),
                Match = either > 0 ? both / either : 0,
            };
        }

        /// <summary>The model cut across at even places along the span: its front and back edge there, how thick it is and how it curves.</summary>
        private static (List<Slice> cut, double s0, double s1) Slices(List<Vec3> tris, Vec3 from, Vec3 span, Vec3 up)
        {
            int n = tris.Count / 3;
            var s = new double[tris.Count]; double lo = double.MaxValue, hi = double.MinValue;
            for (int i = 0; i < tris.Count; i++) { s[i] = Vec3.Dot(tris[i] - from, span); lo = System.Math.Min(lo, s[i]); hi = System.Math.Max(hi, s[i]); }
            var lines = new List<(double z, double h, double z2, double h2)>[Stations];
            for (int k = 0; k < Stations; k++) lines[k] = new List<(double, double, double, double)>();
            double Place(int k) => lo + (hi - lo) * (0.03 + 0.94 * k / (Stations - 1.0));
            for (int t = 0; t < n; t++)
            {
                double a = s[t * 3], b = s[t * 3 + 1], c = s[t * 3 + 2], least = System.Math.Min(a, System.Math.Min(b, c)), most = System.Math.Max(a, System.Math.Max(b, c));
                int k0 = System.Math.Max(0, (int)System.Math.Ceiling(((least - lo) / (hi - lo) - 0.03) / 0.94 * (Stations - 1))), k1 = System.Math.Min(Stations - 1, (int)System.Math.Floor(((most - lo) / (hi - lo) - 0.03) / 0.94 * (Stations - 1)));
                for (int k = k0; k <= k1; k++)
                {
                    double at = Place(k); Vec3 p = default, q = default; int found = 0;
                    for (int e = 0; e < 3 && found < 2; e++)
                    {
                        int i = t * 3 + e, j = t * 3 + (e + 1) % 3;
                        if ((s[i] <= at) == (s[j] <= at)) continue;
                        var x = Vec3.Lerp(tris[i], tris[j], (at - s[i]) / (s[j] - s[i])) - from;
                        if (found++ == 0) p = x; else q = x;
                    }
                    if (found == 2) lines[k].Add((p.Z, Vec3.Dot(p, up), q.Z, Vec3.Dot(q, up)));
                }
            }
            var cut = new List<Slice>();
            for (int k = 0; k < Stations; k++)
            {
                var l = lines[k]; if (l.Count == 0) continue;
                double front = l.Max(x => System.Math.Max(x.z, x.z2)), back = l.Min(x => System.Math.Min(x.z, x.z2)), chord = front - back;
                if (!(chord > 0.005)) continue;
                double EdgeH(bool lead)
                {
                    var near = l.SelectMany(x => new[] { (x.z, x.h), (x.z2, x.h2) }).Where(x => lead ? x.Item1 > front - 0.004 * chord : x.Item1 < back + 0.004 * chord).Select(x => x.Item2).ToList();
                    return (near.Min() + near.Max()) / 2;
                }
                double lh = EdgeH(true), th = EdgeH(false), thick = 0, camber = 0, at = 0.4;
                for (int i = 1; i < 16; i++)
                {
                    double z = front - chord * i / 16, top = double.MinValue, low = double.MaxValue;
                    foreach (var (z1, h1, z2, h2) in l)
                    {
                        if (z < System.Math.Min(z1, z2) || z > System.Math.Max(z1, z2)) continue;
                        double h = System.Math.Abs(z2 - z1) < 1e-9 ? h1 : h1 + (h2 - h1) * (z - z1) / (z2 - z1);
                        top = System.Math.Max(top, h); low = System.Math.Min(low, h);
                    }
                    if (top < low) continue;
                    thick = System.Math.Max(thick, (top - low) / chord);
                    double off = ((top + low) / 2 - (lh + (th - lh) * i / 16)) / chord;
                    if (System.Math.Abs(off) > System.Math.Abs(camber)) { camber = off; at = i / 16.0; }
                }
                cut.Add(new Slice { S = Place(k), Lead = front, Trail = back, LeadH = lh, TrailH = th, Thick = thick, Camber = camber, CamberAt = at });
            }
            return (cut, lo, hi);
        }

        /// <summary>A straight line y = a + b x through points, which a few points far off it (a rounded tip, a strake) don't pull away.</summary>
        internal static (double a, double b) Line(IList<(double x, double y, double w)> pts, double close)
        {
            double a = 0, b = 0; close = System.Math.Max(1e-6, close);
            var w = pts.Select(p => p.w).ToArray();
            // Start from the middle slope between far-apart pairs: half the points may be off without moving it.
            var slopes = new List<double>(); int half = pts.Count / 2;
            for (int i = 0; i + half < pts.Count; i++) for (int j = i + half; j < pts.Count; j++) if (System.Math.Abs(pts[j].x - pts[i].x) > 1e-9) slopes.Add((pts[j].y - pts[i].y) / (pts[j].x - pts[i].x));
            if (slopes.Count > 0) { b = Median(slopes); a = Median(pts.Select(p => p.y - b * p.x)); }
            for (int round = 0; round < 12; round++)
            {
                double n = 0, x = 0, y = 0, xx = 0, xy = 0;
                for (int i = 0; i < pts.Count; i++)
                {
                    double r = System.Math.Abs(pts[i].y - a - b * pts[i].x), k = w[i] / (1 + r * r / (close * close));
                    n += k; x += k * pts[i].x; y += k * pts[i].y; xx += k * pts[i].x * pts[i].x; xy += k * pts[i].x * pts[i].y;
                }
                double d = n * xx - x * x; if (System.Math.Abs(d) < 1e-12) break;
                b = (n * xy - x * y) / d; a = (y - b * x) / n;
            }
            return (a, b);
        }

        internal static double Median(IEnumerable<double> of) { var l = of.OrderBy(x => x).ToList(); return l.Count == 0 ? 0 : l.Count % 2 == 1 ? l[l.Count / 2] : (l[l.Count / 2 - 1] + l[l.Count / 2]) / 2; }
        private static double Clamp(double v, double lo, double hi) => double.IsNaN(v) ? lo : System.Math.Max(lo, System.Math.Min(hi, v));
    }
}
