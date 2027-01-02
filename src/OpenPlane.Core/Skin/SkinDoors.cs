using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Skin
{
    /// <summary>
    /// Doors over a hole, cut from the skin that lay there: shut they are the body's own shape and paint, and they swing out with the landing
    /// gear. They hinge at the hole's long sides (seen along the plane), and hang straight out of it when open. The builder does the same (builder/skindoors.js).
    /// </summary>
    public static partial class SkinOpenings
    {
        /// <summary>How many doors a plane can have in all.</summary>
        public const int MaxDoors = 32;
        private const double DoorGap = 0.004, DoorThick = 0.022, BarHigh = 0.014, BarWide = 0.022;

        /// <summary>One door while it is made: which side it hinges on (-1 or 1), its outline seen from outside, what cuts it, and how it moves.</summary>
        public sealed class Leaf
        {
            public int Side;
            public List<double[]> Line = new List<double[]>();
            public List<Func<double[], double>> Sides = new List<Func<double[], double>>();
            public MotionDef Motion = new MotionDef();
        }

        /// <summary>The doors a hole gets. <paramref name="top"/>: how high the outermost skin is at a place of it (right, up).</summary>
        public static List<Leaf> Leaves(Place w, int doors, Func<double, double, double> top)
        {
            var list = new List<Leaf>(); var line = w.Outline;
            int c = AcrossOf(w), l = 1 - c;
            double c0 = line.Min(p => p[c]), c1 = line.Max(p => p[c]), l0 = line.Min(p => p[l]), l1 = line.Max(p => p[l]), half = (c0 + c1) / 2;
            Vec3 World(double across, double along)
            {
                var (a, b) = c == 0 ? (across, along) : (along, across);
                return w.At + w.Right * a + w.Up * b + w.Out * top(a, b);
            }
            foreach (int s in doors > 1 ? new[] { -1, 1 } : new[] { HungOn(w, c == 0 ? w.Right : w.Up) })
            {
                double hinge = s > 0 ? c1 : c0, free = doors > 1 ? half : s > 0 ? c0 : c1, tenth = (l1 - l0) * 0.1, inside = hinge - s * System.Math.Min(0.01, (c1 - c0) / 10);
                var leaf = new Leaf { Side = s };
                for (int e = 0; e < line.Count; e++)
                {
                    double[] a = line[e], b = line[(e + 1) % line.Count]; double ex = b[0] - a[0], ey = b[1] - a[1], n = System.Math.Sqrt(ex * ex + ey * ey);
                    leaf.Sides.Add(p => (ex * (p[1] - a[1]) - ey * (p[0] - a[0])) / n - DoorGap);
                }
                if (doors > 1) leaf.Sides.Add(p => s * (p[c] - half) - DoorGap / 2);
                var poly = line.Select(p => new[] { p[0], p[1] }).ToList();
                foreach (var side in leaf.Sides) { poly = Split(poly, side).inside; if (poly.Count < 3) break; }
                if (poly.Count < 3) continue;
                leaf.Line = poly;
                Vec3 from = World(inside, l0 + tenth), to = World(inside, l1 - tenth), axis = (to - from).Normalized;
                Vec3 Flat(Vec3 v) => (v - axis * Vec3.Dot(v, axis)).Normalized;
                Vec3 reach = Flat(World(free + s * 0.01, (l0 + l1) / 2) - World(inside, (l0 + l1) / 2)), way = Flat(w.Out);
                double open = System.Math.Acos(System.Math.Max(-1, System.Math.Min(1, Vec3.Dot(reach, way)))) * 180 / System.Math.PI;
                open = System.Math.Max(60, System.Math.Min(115, open));
                leaf.Motion = new MotionDef { Driver = MotionDef.Gear, Pivot = ((from + to) / 2).ToArray(), Axis = axis.ToArray(), Amount = System.Math.Round(Vec3.Dot(Vec3.Cross(axis, reach), way) < 0 ? -open : open, 1), Seconds = 1.5 };
                list.Add(leaf);
            }
            return list;
        }

        /// <summary>Which of an outline's two ways (0 right, 1 up) runs across the plane's length: the doors' hinges lie along the other.</summary>
        private static int AcrossOf(Place w) => System.Math.Abs(w.Up.Z) >= System.Math.Abs(w.Right.Z) - 1e-6 ? 0 : 1;

        /// <summary>A single door hinges on the side away from the plane's middle; in the plane's side, on the upper one.</summary>
        private static int HungOn(Place w, Vec3 across)
        {
            if (System.Math.Abs(w.Out.Y) < 0.7) return across.Y >= 0 ? 1 : -1;
            return (w.At.X >= -1e-6 ? 1 : -1) * (across.X >= 0 ? 1 : -1);
        }

        /// <summary>The bars on a door's inner side: from and to (across), and where along it.</summary>
        private static IEnumerable<(double a0, double a1, double at)> Bars(List<double[]> line, int c)
        {
            int l = 1 - c; double low = line.Min(p => p[l]), high = line.Max(p => p[l]);
            int n = System.Math.Min(8, System.Math.Max(1, (int)System.Math.Floor((high - low) / 0.38 + 0.5)));
            for (int k = 0; k < n && high - low > 0.25; k++)
            {
                double b = low + (high - low) * (k + 0.5) / n, from = double.MaxValue, to = double.MinValue;
                for (int i = 0; i < line.Count; i++)
                {
                    double[] p = line[i], q = line[(i + 1) % line.Count];
                    if ((p[l] > b) == (q[l] > b)) continue;
                    double a = p[c] + (q[c] - p[c]) * (b - p[l]) / (q[l] - p[l]); from = System.Math.Min(from, a); to = System.Math.Max(to, a);
                }
                if (to - from > 0.12) yield return (from + 0.02, to - 0.02, b);
            }
        }

        /// <summary>Makes a hole's doors from the skin cut out of it. `pieces`: of each body, a corner being right, up, out, then what a piece's corner has.</summary>
        private static void MakeDoors(Job job, Body host, double mid, double deep, List<List<double[]>> skin, List<(Body body, int slot, List<double[]> poly)> pieces, Func<int> glass)
        {
            var w = job.Where; int c = AcrossOf(w);
            // The outermost skin at a place (a body may lie behind another there).
            double At(double a, double b)
            {
                double? best = null;
                foreach (var t in skin) if (HeightOn(t, a, b) is double z && System.Math.Abs(z - mid) <= deep && !(z <= best)) best = z;
                return best ?? mid;
            }
            Vec3 World(double a, double b, double z) => w.At + w.Right * a + w.Up * b + w.Out * z;
            var outer = pieces.Where(x => x.poly.Average(p => p[2]) >= At(x.poly.Average(p => p[0]), x.poly.Average(p => p[1])) - 0.004).ToList();
            foreach (var leaf in Leaves(w, job.Doors, At))
            {
                string side = job.Doors < 2 ? "" : (c == 0 ? w.Right : w.Up).X * leaf.Side < 0 ? ", left" : ", right";
                foreach (var of in outer.GroupBy(x => x.body))
                {
                    var made = new List<Piece>(); int inside = SlotFor(of.Key, job.Walls, glass);
                    void Quad(Vec3 towards, params Vec3[] p)
                    {
                        if (Vec3.Dot(Vec3.Cross(p[1] - p[0], p[2] - p[0]), towards) < 0) Array.Reverse(p);
                        made.Add(new Piece { P = p.Select(q => new[] { q.X, q.Y, q.Z, -1, -1, 0, 0 }).ToList(), Slot = inside });
                    }
                    foreach (var (_, slot, whole) in of)
                    {
                        var poly = whole;
                        foreach (var cut in leaf.Sides) { poly = Split(poly, cut).inside; if (poly.Count < 3) break; }
                        if (poly.Count < 3 || AreaOf(poly) < 1e-8) continue;
                        made.Add(new Piece { P = poly.Select(p => p.Skip(3).ToArray()).ToList(), Slot = slot });
                        made.Add(new Piece { P = Enumerable.Reverse(poly).Select(p => { var q = World(p[0], p[1], p[2] - DoorThick); return new[] { q.X, q.Y, q.Z, -1, -1, 0, 0 }; }).ToList(), Slot = inside });
                    }
                    if (made.Count == 0) continue;
                    if (of.Key == host)
                    {
                        var rim = new List<double[]>();
                        void Between(double[] a, double[] b, int more)
                        {
                            var m = new[] { (a[0] + b[0]) / 2, (a[1] + b[1]) / 2, 0 }; m[2] = At(m[0], m[1]);
                            if (more == 0 || System.Math.Sqrt((a[0] - b[0]) * (a[0] - b[0]) + (a[1] - b[1]) * (a[1] - b[1])) < 0.03 || System.Math.Abs(m[2] - (a[2] + b[2]) / 2) < 0.002) return;
                            Between(a, m, more - 1); rim.Add(m); Between(m, b, more - 1);
                        }
                        var corners = leaf.Line.Select(p => new[] { p[0], p[1], At(p[0], p[1]) }).ToList();
                        for (int i = 0; i < corners.Count; i++) { rim.Add(corners[i]); Between(corners[i], corners[(i + 1) % corners.Count], 4); }
                        for (int i = 0; i < rim.Count; i++)
                        {
                            double[] a = rim[i], b = rim[(i + 1) % rim.Count];
                            Quad(w.Right * (b[1] - a[1]) + w.Up * (a[0] - b[0]), World(a[0], a[1], a[2]), World(b[0], b[1], b[2]), World(b[0], b[1], b[2] - DoorThick), World(a[0], a[1], a[2] - DoorThick));
                        }
                        foreach (var (a0, a1, at) in Bars(leaf.Line, c))
                        {
                            Vec3 P(double a, double b, double lower) { var (x, y) = c == 0 ? (a, b) : (b, a); return World(x, y, At(x, y) - DoorThick - lower); }
                            double half = (a0 + a1) / 2; var along = c == 0 ? w.Up : w.Right;
                            foreach (var (f, t) in new[] { (a0, half), (half, a1) })
                            {
                                Quad(-w.Out, P(f, at - BarWide, BarHigh), P(t, at - BarWide, BarHigh), P(t, at + BarWide, BarHigh), P(f, at + BarWide, BarHigh));
                                foreach (int s in new[] { -1, 1 }) Quad(along * s, P(f, at + s * BarWide, 0), P(t, at + s * BarWide, 0), P(t, at + s * BarWide, BarHigh), P(f, at + s * BarWide, BarHigh));
                            }
                        }
                    }
                    var door = Rebuilt(new Body { Mesh = of.Key.Mesh, Near = made, Alone = true });
                    door.Name = (job.Name.Length > 0 ? job.Name : "Hole") + " door" + side; door.Motion = leaf.Motion.Clone();
                    job.Made.Add(door);
                }
            }
        }

        /// <summary>How high a flat triangle is over a place (right, up), or null beside it.</summary>
        private static double? HeightOn(List<double[]> t, double a, double b)
        {
            double d = (t[1][1] - t[2][1]) * (t[0][0] - t[2][0]) + (t[2][0] - t[1][0]) * (t[0][1] - t[2][1]);
            if (System.Math.Abs(d) < 1e-14) return null;
            double u = ((t[1][1] - t[2][1]) * (a - t[2][0]) + (t[2][0] - t[1][0]) * (b - t[2][1])) / d, v = ((t[2][1] - t[0][1]) * (a - t[2][0]) + (t[0][0] - t[2][0]) * (b - t[2][1])) / d;
            if (u < -1e-6 || v < -1e-6 || u + v > 1 + 1e-6) return null;
            return u * t[0][2] + v * t[1][2] + (1 - u - v) * t[2][2];
        }
    }
}
