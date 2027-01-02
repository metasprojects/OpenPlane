using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Builder
{
    /// <summary>Simple solids put together into one mesh, each triangle with its material: weapons' bodies, engines and propellers.</summary>
    internal sealed class SolidMesh
    {
        private readonly List<Vec3> _v = new List<Vec3>();
        private readonly List<int> _t = new List<int>(), _m = new List<int>();

        private readonly int _end;
        /// <param name="end">What a turned body's back end is made of.</param>
        public SolidMesh(int end) { _end = end; }

        private void Tri(int a, int b, int c, int mat) { _t.Add(a); _t.Add(b); _t.Add(c); _m.Add(mat); }

        /// <summary>Everything of another one, moved sideways.</summary>
        public void Add(SolidMesh other, double x, double y) { int first = _v.Count; foreach (var v in other._v) _v.Add(new Vec3(v.X + x, v.Y + y, v.Z)); foreach (int i in other._t) _t.Add(first + i); _m.AddRange(other._m); }

        /// <summary>A closed turned body, its rings running from the nose back.</summary>
        public void Lathe(List<(double z, double r, int mat)> rings, int sides)
        {
            int first = _v.Count;
            foreach (var (z, r, _) in rings)
                for (int k = 0; k < sides; k++) { double a = 2 * System.Math.PI * k / sides; _v.Add(new Vec3(r * System.Math.Cos(a), r * System.Math.Sin(a), z)); }
            for (int i = 0; i + 1 < rings.Count; i++)
                for (int k = 0; k < sides; k++)
                {
                    int a = first + i * sides + k, b = first + (i + 1) * sides + k, n = (k + 1) % sides, c = first + (i + 1) * sides + n, d = first + i * sides + n;
                    Tri(a, b, c, rings[i].mat); Tri(a, c, d, rings[i].mat);
                }
            int tip = _v.Count; _v.Add(new Vec3(0, 0, rings[0].z + rings[0].r * 0.12));
            int end = _v.Count; _v.Add(new Vec3(0, 0, rings[rings.Count - 1].z)); int last = first + (rings.Count - 1) * sides;
            for (int k = 0; k < sides; k++) { Tri(tip, first + k, first + (k + 1) % sides, rings[0].mat); Tri(end, last + (k + 1) % sides, last + k, _end); }
        }

        /// <summary>A turned wall open at both ends: seen from outside where its rings run back, from inside where they run forward.</summary>
        public void Wall(IList<(double z, double r, int mat)> rings, int sides)
        {
            int first = _v.Count;
            foreach (var (z, r, _) in rings)
                for (int k = 0; k < sides; k++) { double a = 2 * System.Math.PI * k / sides; _v.Add(new Vec3(r * System.Math.Cos(a), r * System.Math.Sin(a), z)); }
            for (int i = 0; i + 1 < rings.Count; i++)
                for (int k = 0; k < sides; k++)
                {
                    int a = first + i * sides + k, b = a + sides, n = (k + 1) % sides, c = first + (i + 1) * sides + n, d = first + i * sides + n;
                    Tri(a, b, c, rings[i].mat); Tri(a, c, d, rings[i].mat);
                }
        }

        /// <summary>A flat round face looking forward (+z) or back.</summary>
        public void Face(double z, double r, bool forward, int mat, int sides)
        {
            int mid = _v.Count; _v.Add(new Vec3(0, 0, z));
            for (int k = 0; k < sides; k++) { double a = 2 * System.Math.PI * k / sides; _v.Add(new Vec3(r * System.Math.Cos(a), r * System.Math.Sin(a), z)); }
            for (int k = 0; k < sides; k++) { int a = mid + 1 + k, b = mid + 1 + (k + 1) % sides; if (forward) Tri(mid, a, b, mat); else Tri(mid, b, a, mat); }
        }

        /// <summary>A closed body through outlines with the same number of points, one after another.</summary>
        public void Loft(IList<Vec3[]> cuts, IList<int> mats) => Loft(cuts, (i, _) => mats[System.Math.Min(i, mats.Count - 1)]);

        /// <summary>The same with a material for each side: of the stretch from cut i on, between the outline's points k and k + 1.</summary>
        public void Loft(IList<Vec3[]> cuts, System.Func<int, int, int> mat)
        {
            int first = _v.Count, n = cuts[0].Length;
            foreach (var c in cuts) _v.AddRange(c);
            Vec3 Mid(int i) => cuts[i].Aggregate(Vec3.Zero, (x, q) => x + q) / n;
            void Out(int a, int b, int c, Vec3 from, int of)
            {
                if (Vec3.Dot(Vec3.Cross(_v[b] - _v[a], _v[c] - _v[a]), (_v[a] + _v[b] + _v[c]) / 3 - from) < 0) Tri(a, c, b, of); else Tri(a, b, c, of);
            }
            for (int i = 0; i + 1 < cuts.Count; i++)
            {
                var mid = (Mid(i) + Mid(i + 1)) / 2;
                for (int k = 0; k < n; k++)
                {
                    int a = first + i * n + k, b = first + i * n + (k + 1) % n, c = b + n, d = a + n;
                    Out(a, b, c, mid, mat(i, k)); Out(a, c, d, mid, mat(i, k));
                }
            }
            var middle = (Mid(0) + Mid(cuts.Count - 1)) / 2;
            for (int k = 1; k + 1 < n; k++) { Out(first, first + k, first + k + 1, middle, mat(0, k)); int e = first + (cuts.Count - 1) * n; Out(e, e + k, e + k + 1, middle, mat(cuts.Count - 1, k)); }
        }

        /// <summary>A solid whose faces all look away from its middle.</summary>
        public void Convex(Vec3[] p, int[][] faces, int mat)
        {
            int n = _v.Count; _v.AddRange(p);
            var mid = p.Aggregate(Vec3.Zero, (s, q) => s + q) / p.Length;
            foreach (var f in faces)
            {
                var g = Vec3.Dot(Vec3.Cross(p[f[1]] - p[f[0]], p[f[2]] - p[f[0]]), (p[f[0]] + p[f[1]] + p[f[2]]) / 3 - mid) < 0 ? Enumerable.Reverse(f).ToArray() : f;
                for (int k = 1; k + 1 < g.Length; k++) Tri(n + g[0], n + g[k], n + g[k + 1], mat);
            }
        }

        public static readonly int[][] Prism = { new[] { 0, 1, 2, 3 }, new[] { 4, 5, 6, 7 }, new[] { 0, 1, 5, 4 }, new[] { 1, 2, 6, 5 }, new[] { 2, 3, 7, 6 }, new[] { 3, 0, 4, 7 } };

        /// <summary>A fin with sharp edges, thickest at a third of its chord, standing out from the body at an angle about z.</summary>
        public void Fin(double angle, double lead, double chord, double tip, double sweep, double from, double to, double thick, int mat, double lift = 0)
        {
            double slide = System.Math.Min((to - from) * System.Math.Tan(sweep * System.Math.PI / 180), chord * 0.95);
            double a = angle * System.Math.PI / 180;
            Vec3 P(double along, double side, double z) => new Vec3(along * System.Math.Cos(a) - side * System.Math.Sin(a), along * System.Math.Sin(a) + side * System.Math.Cos(a) + lift, z);
            var p = new List<Vec3>();
            foreach (var (r, c, z, w) in new[] { (from, chord, lead, thick), (to, tip, lead - slide, thick * 0.6) })
            { p.Add(P(r, 0, z)); p.Add(P(r, w / 2, z - c * 0.34)); p.Add(P(r, 0, z - c)); p.Add(P(r, -w / 2, z - c * 0.34)); }
            Convex(p.ToArray(), Prism, mat);
        }

        /// <summary>A low bevelled block on the skin where a fin's drive sits.</summary>
        public void Housing(double angle, double z, double length, double R, double height, double width, int mat)
        {
            double a = angle * System.Math.PI / 180;
            Vec3 P(double along, double side, double zz) => new Vec3(along * System.Math.Cos(a) - side * System.Math.Sin(a), along * System.Math.Sin(a) + side * System.Math.Cos(a), zz);
            double lo = R * 0.93, hi = R + height, h = length / 2, w = width / 2;
            Convex(new[] { P(lo, -w, z + h), P(lo, w, z + h), P(lo, w, z - h), P(lo, -w, z - h), P(hi, -w * 0.6, z + h * 0.72), P(hi, w * 0.6, z + h * 0.72), P(hi, w * 0.6, z - h * 0.8), P(hi, -w * 0.6, z - h * 0.8) }, Prism, mat);
        }

        public void Box(double x, double y, double z, double sx, double sy, double sz, int mat)
        {
            double a = sx / 2, b = sy / 2, c = sz / 2, k = 0.8;
            Vec3 P(double px, double py, double pz) => new Vec3(x + px, y + py, z + pz);
            Convex(new[] { P(-a, -b * k, c * 0.97), P(a, -b * k, c * 0.97), P(a, b * k, c * 0.97), P(-a, b * k, c * 0.97), P(-a, -b * k, -c), P(a, -b * k, -c), P(a, b * k, -c), P(-a, b * k, -c) }, Prism, mat);
        }

        public MeshData ToMesh(string name) => new MeshData
        {
            Name = name, Vertices = _v.SelectMany(p => new[] { (float)p.X, (float)p.Y, (float)p.Z }).ToArray(), Triangles = _t.ToArray(), TriangleMaterials = _m.ToArray(),
        };
    }
}
