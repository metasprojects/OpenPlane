using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using OpenPlane.Core.Skin;

namespace OpenPlane.Core.Physics
{
    /// <summary>
    /// The area rule: how much of the plane the air meets at each place along it, wings and all, and the drag that costs near the
    /// speed of sound. A plane whose area swells and shrinks evenly slips through; a bump where the wing starts makes a shock.
    /// </summary>
    public sealed class AreaRule
    {
        /// <summary>Places along the plane from nose to tail (z), and the area cut there (m²): all of it, and the body alone.</summary>
        public double[] Z { get; set; } = new double[0];
        public double[] Total { get; set; } = new double[0];
        public double[] Body { get; set; } = new double[0];
        /// <summary>The smoothest shape of the same length and volume, with the same open tail (Sears-Haack when that is closed).</summary>
        public double[] Ideal { get; set; } = new double[0];
        public double LengthM { get; set; }
        public double MaxAreaM2 { get; set; }
        /// <summary>Its shock drag against that of the smoothest shape of the same length and volume: 1 is perfect.</summary>
        public double Rating { get; set; }
        /// <summary>Shock drag over dynamic pressure at Mach 1.2 (m²).</summary>
        public double DragAreaM2 { get; set; }
        /// <summary>Where it is fattest against the smooth shape, and where it is thinnest (z).</summary>
        public double BumpZ { get; set; }
        public double GapZ { get; set; }
        /// <summary>What to do about it, in plain words; empty when it is smooth.</summary>
        public string Tip { get; set; } = "";

        private const int Stations = 64;
        /// <summary>Waves shorter than this share of the length are left out: rivets and steps, not the shape.</summary>
        private const int Terms = 12;

        /// <summary>The Mach number the drag is worked out for: the slices lean back along its shock cone.</summary>
        private const double AtMach = 1.2;

        /// <summary>The area curve and rating of a plane; null when it has no body to speak of.</summary>
        public static AreaRule? Of(AircraftDesign d, IList<MeshData> meshes)
        {
            var body = new List<Soup>(); var flats = new List<Soup>(); var fins = new List<Soup>();
            foreach (var m in meshes)
            {
                if (m.Role == MeshData.Interior || m.Role == MeshData.Hover || m.Vertices == null || m.Triangles == null || m.Triangles.Length < 12) continue;
                body.Add(new Soup(m.Vertices, m.Triangles));
            }
            if (body.Count == 0) return null;
            var shapes = WingShape.Of(d);
            for (int i = 0; i < d.Wings.Count; i++)
            {
                var up = Vec3.FromArray(d.Wings[i].Up);
                var into = System.Math.Abs(up.Y) >= 0.6 * up.Length ? flats : fins;
                foreach (var m in d.Wings[i].Surfaces.Select(s => shapes[i].Surface(s, false)).Prepend(shapes[i].Panel()))
                    into.Add(new Soup(m.Positions.ToArray(), m.Triangles.ToArray()));
            }
            var all = body.Concat(flats).Concat(fins).ToList();
            double z0 = all.Min(s => s.MinZ), z1 = all.Max(s => s.MaxZ), l = z1 - z0;
            if (!(l > 0.5) || l > 400) return null;

            // Stations close together at both ends (x = l/2 (1 + cos θ)), which is what the drag sum wants.
            var r = new AreaRule { LengthM = l, Z = new double[Stations + 1], Total = new double[Stations + 1], Body = new double[Stations + 1], Ideal = new double[Stations + 1] };
            for (int j = 0; j <= Stations; j++) r.Z[j] = z0 + l / 2 * (1 + System.Math.Cos(System.Math.PI * j / Stations));
            var bodyCut = Cut(body, r.Z); var flatCut = Cut(flats, r.Z); var finCut = Cut(fins, r.Z);
            for (int j = 1; j < Stations; j++)
            {
                r.Body[j] = Fill(bodyCut[j], null, true);
                double fin = finCut[j].Count == 0 ? 0 : System.Math.Max(0, Fill(bodyCut[j], finCut[j], false) - Fill(bodyCut[j], null, false));
                r.Total[j] = (flatCut[j].Count == 0 ? r.Body[j] : Fill(bodyCut[j], flatCut[j], true)) + fin;
            }
            // A tail that ends blunt (a jet pipe) keeps its area to the last station; the nose starts at nothing.
            r.Total[Stations] = r.Total[Stations - 1]; r.Body[Stations] = r.Body[Stations - 1];
            // The drag: slices leaning along the shock cone, seen from all round the plane (the supersonic area rule). A straight
            // cut would meet a whole unswept wing at once, which only air at exactly Mach 1 does.
            double slope = System.Math.Sqrt(AtMach * AtMach - 1), drag = 0, weight = 0;
            var turns = all.Sum(s => s.T.Length) > 1_200_000 ? new[] { 90, 0, -90 } : new[] { 90, 45, 0, -45, -90 };
            foreach (int deg in turns)
            {
                double w = System.Math.Abs(deg) == 90 ? 0.5 : 1, c = slope * System.Math.Cos(deg * System.Math.PI / 180), s = slope * System.Math.Sin(deg * System.Math.PI / 180);
                var b = body.Select(x => x.Leaning(c, s)).ToList(); var f = flats.Select(x => x.Leaning(c, s)).ToList(); var u = fins.Select(x => x.Leaning(c, s)).ToList();
                drag += w * Drag(b, f, u); weight += w;
            }
            r.DragAreaM2 = drag / weight;
            r.Rate();
            return r;
        }

        private static double Drag(List<Soup> body, List<Soup> flats, List<Soup> fins)
        {
            var all = body.Concat(flats).Concat(fins).ToList();
            double z0 = all.Min(s => s.MinZ), l = all.Max(s => s.MaxZ) - z0;
            var z = new double[Stations + 1]; var area = new double[Stations + 1];
            for (int j = 0; j <= Stations; j++) z[j] = z0 + l / 2 * (1 + System.Math.Cos(System.Math.PI * j / Stations));
            var b = Cut(body, z); var f = Cut(flats, z); var u = Cut(fins, z);
            for (int j = 1; j < Stations; j++) area[j] = Fill(b[j], f[j], true) + (u[j].Count == 0 ? 0 : System.Math.Max(0, Fill(b[j], u[j], false) - Fill(b[j], null, false)));
            area[Stations] = area[Stations - 1];
            return ShockDrag(z, area, l);
        }

        /// <summary>Von Karman's slender body drag over dynamic pressure of an area curve at cosine stations.</summary>
        private static double ShockDrag(double[] z, double[] area, double l)
        {
            int n = z.Length - 1;
            double sum = 0;
            for (int k = 1; k <= Terms; k++)
            {
                double a = 0;
                for (int j = 0; j < n; j++) a += (area[j + 1] - area[j]) / (z[j + 1] - z[j]) * System.Math.Sin(k * System.Math.PI * (j + 0.5) / n);
                a *= 2 / (double)n / l;
                sum += k * a * a;
            }
            return System.Math.PI * l * l / 4 * sum;
        }

        /// <summary>The smoothest curve, the rating against it, and the tip.</summary>
        private void Rate()
        {
            int n = Z.Length - 1;
            double l = LengthM;
            MaxAreaM2 = Total.Max();
            if (!(MaxAreaM2 > 1e-6)) return;
            double volume = 0;
            for (int j = 0; j < n; j++) volume += (Total[j] + Total[j + 1]) / 2 * (Z[j] - Z[j + 1]);
            // The least drag for this length, volume and open tail takes only the first two waves.
            double a1 = 4 * Total[n] / (System.Math.PI * l * l), a2 = 2 * (8 * volume / (System.Math.PI * l * l * l) - a1);
            Rating = DragAreaM2 / (System.Math.PI * l * l / 4 * (a1 * a1 + 2 * a2 * a2));
            for (int j = 0; j <= n; j++)
            {
                double t = System.Math.PI * j / n, s = System.Math.Sin(t);
                Ideal[j] = System.Math.Max(0, l * l / 2 * (a1 * (t / 2 - System.Math.Sin(2 * t) / 4) + a2 * 2 / 3 * s * s * s));
            }
            double peak = Ideal.Max(), most = 0, least = 0;
            for (int j = 0; j <= n; j++)
            {
                double x = (Z[j] - Z[n]) / l;
                double over = Total[j] - Ideal[j];
                if (x > 0.08 && x < 0.92)
                {
                    if (over > most) { most = over; BumpZ = Z[j]; }
                    if (over < least) { least = over; GapZ = Z[j]; }
                }
            }
            double nose = Z[0];
            string At(double z) => (nose - z).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " m behind the nose";
            if (Rating > 2.2 && most > 0.12 * peak)
                Tip = $"It bulges most {At(BumpZ)}: slim the body there" + (least < -0.12 * peak ? $" and fill it out {At(GapZ)}." : ", or make the plane longer.");
        }

        private sealed class Soup
        {
            public readonly float[] V; public readonly int[] T; public readonly double MinZ = double.MaxValue, MaxZ = double.MinValue; public readonly bool Flip;
            /// <summary>The same skin moved along z by its place across, so a level cut of it is a leaning one of the plane.</summary>
            public Soup Leaning(double x, double y)
            {
                var v = (float[])V.Clone();
                for (int i = 0; i + 2 < v.Length; i += 3) v[i + 2] += (float)(v[i] * x + v[i + 1] * y);
                return new Soup(v, T);
            }

            public Soup(float[] v, int[] t)
            {
                V = v; T = t;
                for (int i = 2; i < v.Length; i += 3) { if (v[i] < MinZ) MinZ = v[i]; if (v[i] > MaxZ) MaxZ = v[i]; }
                double vol = 0;
                for (int i = 0; i + 2 < t.Length; i += 3)
                {
                    int a = t[i] * 3, b = t[i + 1] * 3, c = t[i + 2] * 3;
                    vol += v[a] * ((double)v[b + 1] * v[c + 2] - (double)v[b + 2] * v[c + 1]) - v[a + 1] * ((double)v[b] * v[c + 2] - (double)v[b + 2] * v[c]) + v[a + 2] * ((double)v[b] * v[c + 1] - (double)v[b + 1] * v[c]);
                }
                Flip = vol < 0;
            }
        }

        /// <summary>A piece of skin cut at a station: its two ends, and which way it faces.</summary>
        private struct Edge { public float X0, Y0, X1, Y1; public sbyte Nx, Ny; }

        private static List<Edge>[] Cut(List<Soup> soups, double[] z)
        {
            var at = new List<Edge>[z.Length];
            for (int j = 0; j < z.Length; j++) at[j] = new List<Edge>();
            int n = z.Length - 1;
            double lo = z[n], l = z[0] - lo;
            foreach (var s in soups)
            {
                var v = s.V; var t = s.T;
                for (int i = 0; i + 2 < t.Length; i += 3)
                {
                    int a = t[i] * 3, b = t[i + 1] * 3, c = t[i + 2] * 3;
                    double min = System.Math.Min(v[a + 2], System.Math.Min(v[b + 2], v[c + 2])), max = System.Math.Max(v[a + 2], System.Math.Max(v[b + 2], v[c + 2]));
                    if (max <= min) continue;
                    // The stations it reaches: z falls as j grows.
                    int j0 = System.Math.Max(1, (int)System.Math.Ceiling(System.Math.Acos(System.Math.Max(-1, System.Math.Min(1, 2 * (max - lo) / l - 1))) / System.Math.PI * n - 1e-9));
                    for (int j = j0; j < n && z[j] >= min; j++)
                    {
                        var e = new Edge(); int got = 0;
                        for (int k = 0; k < 3 && got < 2; k++)
                        {
                            int p = t[i + k] * 3, q = t[i + (k + 1) % 3] * 3;
                            double zp = v[p + 2] - z[j], zq = v[q + 2] - z[j];
                            if (zp > 0 == zq > 0) continue;
                            double f = zp / (zp - zq);
                            float x = (float)(v[p] + f * (v[q] - v[p])), y = (float)(v[p + 1] + f * (v[q + 1] - v[p + 1]));
                            if (got++ == 0) { e.X0 = x; e.Y0 = y; } else { e.X1 = x; e.Y1 = y; }
                        }
                        if (got < 2) continue;
                        double ux = v[b] - v[a], uy = v[b + 1] - v[a + 1], uz = v[b + 2] - v[a + 2], wx = v[c] - v[a], wy = v[c + 1] - v[a + 1], wz = v[c + 2] - v[a + 2];
                        int turn = s.Flip ? -1 : 1;
                        e.Nx = (sbyte)(turn * System.Math.Sign(uy * wz - uz * wy)); e.Ny = (sbyte)(turn * System.Math.Sign(uz * wx - ux * wz));
                        at[j].Add(e);
                    }
                }
            }
            return at;
        }

        /// <summary>The area inside the skin (overlapping pieces count once), summed in upright strips, or in level ones for a fin.</summary>
        private static double Fill(List<Edge> a, List<Edge>? b, bool upright)
        {
            double lo = double.MaxValue, hi = double.MinValue;
            foreach (var list in new[] { a, b })
                if (list != null) foreach (var e in list) { double p = upright ? e.X0 : e.Y0, q = upright ? e.X1 : e.Y1; lo = System.Math.Min(lo, System.Math.Min(p, q)); hi = System.Math.Max(hi, System.Math.Max(p, q)); }
            if (!(hi > lo)) return 0;
            int n = System.Math.Max(60, System.Math.Min(400, (int)((hi - lo) / 0.04)));
            double step = (hi - lo) / n;
            var cross = new List<(float at, sbyte dir)>[n];
            foreach (var list in new[] { a, b })
                if (list != null)
                    foreach (var e in list)
                    {
                        double p = upright ? e.X0 : e.Y0, q = upright ? e.X1 : e.Y1, s = upright ? e.Y0 : e.X0, t = upright ? e.Y1 : e.X1;
                        sbyte face = upright ? e.Ny : e.Nx;
                        if (p == q || face == 0) continue;
                        int from = System.Math.Max(0, (int)System.Math.Ceiling((System.Math.Min(p, q) - lo) / step - 0.5)), to = System.Math.Min(n - 1, (int)System.Math.Ceiling((System.Math.Max(p, q) - lo) / step - 0.5) - 1);
                        for (int i = from; i <= to; i++)
                            (cross[i] ??= new List<(float, sbyte)>()).Add(((float)(s + (t - s) * ((lo + (i + 0.5) * step - p) / (q - p))), (sbyte)-face));
                    }
            double area = 0;
            foreach (var c in cross)
            {
                if (c == null || c.Count < 2) continue;
                c.Sort((x, y) => x.at.CompareTo(y.at));
                // A piece whose skin faces down is where the inside begins, one that faces up is where it ends.
                int depth = 0; double begin = 0;
                foreach (var (y, dir) in c)
                {
                    if (depth <= 0 && depth + dir > 0) begin = y;
                    else if (depth > 0 && depth + dir <= 0) area += (y - begin) * step;
                    depth = System.Math.Max(0, depth + dir);
                }
            }
            return area;
        }
    }
}
