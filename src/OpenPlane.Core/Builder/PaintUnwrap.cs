using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Builder
{
    /// <summary>
    /// Where a part of the builder lies on the plane's paint sheet: [left, bottom, right, top], 0 to 1 from the sheet's bottom left.
    /// The builder gives each part its place when it is painted; the layout inside a place comes from the part's own shape
    /// (<see cref="PaintUnwrap"/>), so the paint follows when the part is reshaped.
    /// </summary>
    public sealed class PaintArea
    {
        public double[]? Right { get; set; }
        /// <summary>The mirrored twin's own place; null shares the right side's.</summary>
        public double[]? Left { get; set; }
    }

    /// <summary>
    /// Lays the skin of the builder's parts out flat inside their places on the paint sheet. The builder's page does exactly the
    /// same (paintlayout.js; the tests compare the two).
    /// </summary>
    public static class PaintUnwrap
    {
        public static bool IsArea(double[]? r)
            => r != null && r.Length == 4 && r.All(x => !double.IsNaN(x) && x >= 0 && x <= 1) && r[2] > r[0] && r[3] > r[1];

        /// <summary>
        /// A lofted body: along it from left to right (by the distance its skin runs) and round it from bottom to top, with its flat
        /// ends as discs in a column at the right. Two numbers for each triangle corner; -1 from <paramref name="skin"/> on (the inside of open ends).
        /// </summary>
        public static double[] Body(List<(Vec3[] pts, bool point)> rings, List<int> tris, int sides, double[] area, int skin = int.MaxValue)
        {
            int m = rings.Count, n = sides;
            Vec3 At(int r, int k) => rings[r].point ? rings[r].pts[0] : rings[r].pts[k];
            var along = new double[m];
            for (int i = 1; i < m; i++)
            {
                double d = 0;
                for (int k = 0; k < n; k++) d += (At(i, k) - At(i - 1, k)).Length;
                along[i] = along[i - 1] + d / n;
            }
            double round = 1e-6;
            foreach (var (pts, point) in rings)
            {
                if (point) continue;
                double p = 0;
                for (int k = 0; k < n; k++) p += (pts[(k + 1) % n] - pts[k]).Length;
                round = System.Math.Max(round, p);
            }
            var caps = new List<(int ring, int first, Vec3 centre, double reach)>();
            double disc = 0;
            int next = rings.Sum(r => r.pts.Length);
            foreach (int r in new[] { 0, m - 1 })
            {
                if (rings[r].point) continue;
                var c = Vec3.Zero;
                foreach (var p in rings[r].pts) c += p;
                c /= n;
                double reach = 1e-6;
                foreach (var p in rings[r].pts) reach = System.Math.Max(reach, (p - c).Length);
                caps.Add((r, next, c, reach));
                disc = System.Math.Max(disc, 2 * reach);
                next += n + 1;
            }
            disc = System.Math.Min(disc, 0.49 * round);
            double length = System.Math.Max(1e-6, along[m - 1]), width = length + disc * 1.04;

            // Which ring and which corner of it each vertex is.
            var ringOf = new List<int>(); var cornerOf = new List<int>();
            for (int r = 0; r < m; r++) for (int k = 0; k < rings[r].pts.Length; k++) { ringOf.Add(r); cornerOf.Add(rings[r].point ? -1 : k); }

            var uv = new double[tris.Count * 2];
            for (int i = 0; i + 2 < tris.Count; i += 3)
            {
                if (i >= skin) { for (int c = 0; c < 6; c++) uv[i * 2 + c] = -1; continue; }
                if (tris[i] >= ringOf.Count)
                {
                    int q = caps.Count > 1 && tris[i] >= caps[1].first ? 1 : 0;
                    var cap = caps[q];
                    for (int c = 0; c < 3; c++)
                    {
                        int k = tris[i + c] - cap.first - 1;
                        double a = 2 * System.Math.PI * k / n, s = k < 0 ? 0 : 0.5 * disc * (rings[cap.ring].pts[k] - cap.centre).Length / cap.reach;
                        Put(uv, i + c, area, (width - 0.5 * disc + s * System.Math.Cos(a)) / width, (cap.ring == 0 ? 0.25 : 0.75) + s * System.Math.Sin(a) / round);
                    }
                    continue;
                }
                bool last = false; double sum = 0; int count = 0;
                for (int c = 0; c < 3; c++) last |= cornerOf[tris[i + c]] == n - 1;
                for (int c = 0; c < 3; c++) { int k = cornerOf[tris[i + c]]; if (k < 0) continue; sum += last && k == 0 ? n : k; count++; }
                for (int c = 0; c < 3; c++)
                {
                    int k = cornerOf[tris[i + c]];
                    double v = k < 0 ? sum / System.Math.Max(1, count) : last && k == 0 ? n : k;
                    Put(uv, i + c, area, along[ringOf[tris[i + c]]] / width, v / n);
                }
            }
            return uv;
        }

        /// <summary>
        /// A shape or a fixed body: seen from its six sides, each triangle on the side it faces most, in three rows (right and left,
        /// top and under, front and back). Two numbers for each triangle corner; <paramref name="scale"/> is the shape's own, and
        /// triangles that take no paint (<paramref name="bare"/>, by index) get -1.
        /// </summary>
        public static double[] Box(IList<Vec3> points, IList<int> tris, double[]? scale, double[] area, System.Func<int, bool>? bare = null)
        {
            var s = scale != null && scale.Length >= 3 ? scale : new double[] { 1, 1, 1 };
            var p = points.Select(q => new Vec3(q.X * s[0], q.Y * s[1], q.Z * s[2])).ToArray();
            var lo = new Vec3(double.MaxValue, double.MaxValue, double.MaxValue); var hi = new Vec3(double.MinValue, double.MinValue, double.MinValue);
            foreach (var q in p)
            {
                lo = new Vec3(System.Math.Min(lo.X, q.X), System.Math.Min(lo.Y, q.Y), System.Math.Min(lo.Z, q.Z));
                hi = new Vec3(System.Math.Max(hi.X, q.X), System.Math.Max(hi.Y, q.Y), System.Math.Max(hi.Z, q.Z));
            }
            double x = System.Math.Max(1e-4, hi.X - lo.X), y = System.Math.Max(1e-4, hi.Y - lo.Y), z = System.Math.Max(1e-4, hi.Z - lo.Z);
            double w = 2 * System.Math.Max(x, z), h = 2 * y + x;
            var uv = new double[tris.Count * 2];
            for (int i = 0; i + 2 < tris.Count; i += 3)
            {
                if (bare != null && bare(i / 3)) { for (int c = 0; c < 6; c++) uv[i * 2 + c] = -1; continue; }
                var a = p[tris[i]];
                var n = Vec3.Cross(p[tris[i + 1]] - a, p[tris[i + 2]] - a);
                // A little in favour of the sides, so a face at exactly 45 degrees falls the same way everywhere.
                double nx = System.Math.Abs(n.X), ny = System.Math.Abs(n.Y) * 0.97, nz = System.Math.Abs(n.Z) * 0.94;
                int row = nx >= ny && nx >= nz ? 0 : ny >= nz ? 1 : 2;
                bool far = (row == 0 ? n.X : row == 1 ? n.Y : n.Z) < 0;
                double across = row == 2 ? x : z, up = row == 1 ? x : y, bottom = row == 0 ? 0 : row == 1 ? y : y + x;
                for (int c = 0; c < 3; c++)
                {
                    var q = p[tris[i + c]] - lo;
                    double u = (row == 2 ? q.X : q.Z) / across, v = (row == 1 ? q.X : q.Y) / up;
                    Put(uv, i + c, area, ((far ? 0.5 * w : 0) + (0.02 + 0.96 * u) * across) / w, (bottom + (0.02 + 0.96 * v) * up) / h);
                }
            }
            return uv;
        }

        private static void Put(double[] uv, int corner, double[] area, double u, double v)
        {
            uv[corner * 2] = area[0] + (area[2] - area[0]) * System.Math.Max(0, System.Math.Min(1, u));
            uv[corner * 2 + 1] = area[1] + (area[3] - area[1]) * System.Math.Max(0, System.Math.Min(1, v));
        }

        /// <summary>
        /// The mesh with a place on the sheet for each vertex (<paramref name="uv"/>, two numbers for each triangle corner) and one on its
        /// materials' pictures (<paramref name="pictures"/>); corners at one point with different places become vertices of their own.
        /// </summary>
        public static MeshData Split(MeshData m, double[]? uv, float[]? pictures = null)
        {
            var v = new List<float>(m.Vertices.Length); var t = new int[m.Triangles.Length];
            var places = uv == null ? null : new List<float>(); var seen = pictures == null && !m.HasPictureUvs() ? null : new List<float>();
            var made = new Dictionary<(int, float, float, float, float), int>();
            for (int i = 0; i < t.Length; i++)
            {
                int c = m.Triangles[i];
                var key = (c, uv == null ? 0 : (float)uv[i * 2], uv == null ? 0 : (float)uv[i * 2 + 1],
                    seen == null ? 0 : pictures != null ? pictures[i * 2] : m.PictureUvs![c * 2], seen == null ? 0 : pictures != null ? pictures[i * 2 + 1] : m.PictureUvs![c * 2 + 1]);
                if (!made.TryGetValue(key, out int at))
                {
                    made[key] = at = v.Count / 3;
                    v.Add(m.Vertices[c * 3]); v.Add(m.Vertices[c * 3 + 1]); v.Add(m.Vertices[c * 3 + 2]);
                    places?.Add(key.Item2); places?.Add(key.Item3);
                    seen?.Add(key.Item4); seen?.Add(key.Item5);
                }
                t[i] = at;
            }
            return new MeshData
            {
                Name = m.Name, Vertices = v.ToArray(), Triangles = t, TriangleMaterials = m.TriangleMaterials, Materials = m.Materials, Role = m.Role,
                Uvs = places?.ToArray(), PictureUvs = seen?.ToArray(),
            };
        }

        /// <summary>The corners of a stored mesh as points.</summary>
        public static Vec3[] Points(MeshData m) => Enumerable.Range(0, m.Vertices.Length / 3).Select(i => FuselageLoft.Vertex(m.Vertices, i)).ToArray();

        /// <summary>Moves the places of a mirrored twin from its original's part of the sheet to its own.</summary>
        public static void Move(MeshData m, double[]? from, double[]? to)
        {
            if (m.Uvs == null || !IsArea(from) || !IsArea(to)) return;
            var uv = (float[])m.Uvs.Clone();
            for (int i = 0; i + 1 < uv.Length; i += 2)
                if (uv[i] >= 0) { uv[i] = (float)Shift(uv[i], from![0], from[2], to![0], to[2]); uv[i + 1] = (float)Shift(uv[i + 1], from[1], from[3], to[1], to[3]); }
            m.Uvs = uv;
        }

        private static double Shift(double x, double a0, double a1, double b0, double b1) => b0 + (x - a0) / (a1 - a0) * (b1 - b0);

        /// <summary>
        /// The part of a wing's place that a piece of it takes: from <paramref name="s0"/> to <paramref name="s1"/> along the span and
        /// <paramref name="f0"/> to <paramref name="f1"/> back along the chord. The upper side is in the lower half of the place.
        /// </summary>
        public static PaintPatch Wing(double[] area, double s0, double s1, double f0, double f1)
        {
            double U(double s) => area[0] + (area[2] - area[0]) * s;
            double V(double f, double from) => area[1] + (area[3] - area[1]) * (from + 0.49 * f);
            return new PaintPatch { Top = new[] { U(s0), V(f0, 0), U(s1), V(f1, 0) }, Under = new[] { U(s0), V(f0, 0.51), U(s1), V(f1, 0.51) } };
        }

        /// <summary>Moves a wing twin's paint from its original's part of the sheet to its own.</summary>
        public static void Move(PaintPatch? p, double[]? from, double[]? to)
        {
            if (p == null || !IsArea(from) || !IsArea(to)) return;
            foreach (var r in new[] { p.Top, p.Under })
                if (r != null)
                    for (int i = 0; i < 4; i++) r[i] = Shift(r[i], from![i % 2], from[i % 2 + 2], to![i % 2], to[i % 2 + 2]);
        }
    }
}
