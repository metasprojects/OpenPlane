using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Builder
{
    /// <summary>
    /// Builds a detailed fitting (a seat, a console, a row of switches) out of simple solids, as one editable shape. Places are
    /// metres from an origin: x to the right, y up, z forward. Every solid is closed and wound outwards.
    /// </summary>
    internal sealed class KitMesh
    {
        private readonly PolyMesh _m = new PolyMesh();

        public bool IsEmpty => _m.Faces.Count == 0;
        public int Count => _m.Vertices.Count;
        /// <summary>Moves every corner made since <paramref name="from"/>.</summary>
        public void Move(int from, Func<Vec3, Vec3> to) { for (int i = from; i < _m.Vertices.Count; i++) _m.Vertices[i] = to(_m.Vertices[i]); }

        /// <summary>Turns a point about its solid's middle: roll (about z), then tilt (about x: positive leans the top forward), then yaw.</summary>
        private static Vec3 Turn(Vec3 p, double tilt, double roll, double yaw)
        {
            const double d = System.Math.PI / 180;
            if (roll != 0) { double c = System.Math.Cos(roll * d), s = System.Math.Sin(roll * d); p = new Vec3(p.X * c - p.Y * s, p.X * s + p.Y * c, p.Z); }
            if (tilt != 0) { double c = System.Math.Cos(tilt * d), s = System.Math.Sin(tilt * d); p = new Vec3(p.X, p.Y * c - p.Z * s, p.Y * s + p.Z * c); }
            if (yaw != 0) { double c = System.Math.Cos(yaw * d), s = System.Math.Sin(yaw * d); p = new Vec3(p.X * c + p.Z * s, p.Y, -p.X * s + p.Z * c); }
            return p;
        }

        /// <summary>Adds a solid given about its own middle, turned round if it was wound inwards.</summary>
        private void Add(List<Vec3> v, List<int[]> f, Vec3 at, double tilt = 0, double roll = 0, double yaw = 0)
        {
            double volume = 0;
            foreach (var face in f)
                for (int k = 1; k + 1 < face.Length; k++) volume += Vec3.Dot(v[face[0]], Vec3.Cross(v[face[k]], v[face[k + 1]]));
            int n = _m.Vertices.Count;
            foreach (var p in v) _m.Vertices.Add(at + Turn(p, tilt, roll, yaw));
            foreach (var face in f)
            {
                var g = face.Select(i => i + n).ToArray();
                if (volume < 0) Array.Reverse(g);
                _m.Faces.Add(g);
            }
        }

        /// <summary>Winds each face of a convex solid about the origin outwards.</summary>
        private static void FaceOut(List<Vec3> v, List<int[]> f)
        {
            foreach (var g in f)
            {
                var mid = Vec3.Zero;
                foreach (int i in g) mid += v[i];
                if (Vec3.Dot(Vec3.Cross(v[g[1]] - v[g[0]], v[g[2]] - v[g[0]]), mid) < 0) Array.Reverse(g);
            }
        }

        /// <summary>A box, its edges cut off by <paramref name="bevel"/>.</summary>
        public KitMesh Box(double x, double y, double z, double sx, double sy, double sz, double bevel = 0, double tilt = 0, double roll = 0, double yaw = 0)
        {
            double[] h = { sx / 2, sy / 2, sz / 2 };
            var v = new List<Vec3>(); var f = new List<int[]>();
            double b = System.Math.Min(bevel, 0.49 * System.Math.Min(sx, System.Math.Min(sy, sz)));
            if (b <= 1e-5)
            {
                for (int c = 0; c < 8; c++) v.Add(new Vec3((c & 1) == 0 ? -h[0] : h[0], (c & 2) == 0 ? -h[1] : h[1], (c & 4) == 0 ? -h[2] : h[2]));
                f.Add(new[] { 1, 3, 7, 5 }); f.Add(new[] { 0, 4, 6, 2 }); f.Add(new[] { 2, 6, 7, 3 }); f.Add(new[] { 0, 1, 5, 4 }); f.Add(new[] { 4, 5, 7, 6 }); f.Add(new[] { 0, 2, 3, 1 });
            }
            else
            {
                // Three points at each corner, one on each of its faces.
                for (int c = 0; c < 8; c++)
                    for (int a = 0; a < 3; a++)
                    {
                        var p = new double[3];
                        for (int k = 0; k < 3; k++) p[k] = ((c >> k & 1) == 0 ? -1 : 1) * (k == a ? h[k] : h[k] - b);
                        v.Add(new Vec3(p[0], p[1], p[2]));
                    }
                for (int a = 0; a < 3; a++)
                {
                    int p = 1 << (a + 1) % 3, q = 1 << (a + 2) % 3;
                    for (int s = 0; s < 2; s++) { int c = s << a; f.Add(new[] { c * 3 + a, (c | p) * 3 + a, (c | p | q) * 3 + a, (c | q) * 3 + a }); }
                    // The cut edges running along this axis, between the two other faces.
                    int e1 = (a + 1) % 3, e2 = (a + 2) % 3;
                    for (int s = 0; s < 4; s++)
                    {
                        int c0 = ((s & 1) << e1) | ((s >> 1) << e2), c1 = c0 | 1 << a;
                        f.Add(new[] { c0 * 3 + e1, c1 * 3 + e1, c1 * 3 + e2, c0 * 3 + e2 });
                    }
                }
                for (int c = 0; c < 8; c++) f.Add(new[] { c * 3, c * 3 + 1, c * 3 + 2 });
            }
            FaceOut(v, f);
            Add(v, f, new Vec3(x, y, z), tilt, roll, yaw);
            return this;
        }

        /// <summary>A round bar, knob or button along an axis ('x', 'y' or 'z'), <paramref name="r2"/> wide at its far end.</summary>
        public KitMesh Round(double x, double y, double z, double r, double length, char axis, double r2 = -1, int sides = 10, double tilt = 0, double roll = 0, double yaw = 0)
        {
            var dir = axis == 'x' ? Vec3.Right : axis == 'y' ? Vec3.Up : Vec3.Forward;
            Bar(new Vec3(x, y, z), dir * (length / 2), r, r2 < 0 ? r : r2, sides, tilt, roll, yaw);
            return this;
        }

        private void Bar(Vec3 mid, Vec3 half, double r, double r2, int sides, double tilt = 0, double roll = 0, double yaw = 0)
        {
            var dir = half.Normalized;
            var side = Vec3.Cross(dir, System.Math.Abs(dir.Y) > 0.9 ? Vec3.Forward : Vec3.Up).Normalized;
            var other = Vec3.Cross(dir, side);
            var v = new List<Vec3>(); var f = new List<int[]>();
            for (int e = 0; e < 2; e++)
                for (int k = 0; k < sides; k++)
                {
                    double a = 2 * System.Math.PI * k / sides;
                    v.Add((e == 0 ? -half : half) + (side * System.Math.Cos(a) + other * System.Math.Sin(a)) * (e == 0 ? r : r2));
                }
            for (int k = 0; k < sides; k++) f.Add(new[] { k, (k + 1) % sides, sides + (k + 1) % sides, sides + k });
            f.Add(Enumerable.Range(0, sides).ToArray()); f.Add(Enumerable.Range(sides, sides).ToArray());
            FaceOut(v, f);
            Add(v, f, mid, tilt, roll, yaw);
        }

        /// <summary>A tube, hose or handle through points (x, y, z each).</summary>
        public KitMesh Tube(double r, int sides, params double[][] points)
        {
            for (int i = 0; i + 1 < points.Length; i++)
            {
                var a = Vec3.FromArray(points[i]); var b = Vec3.FromArray(points[i + 1]);
                var d = b - a;
                if (d.Length < 1e-6) continue;
                // A little longer than the gap, so the bends close.
                var over = d.Normalized * (points.Length > 2 ? r * 0.35 : 0);
                Bar((a + b) / 2, d / 2 + over, r, r, sides);
            }
            return this;
        }

        /// <summary>A profile (y, z points round a convex outline) carried across the plane, each point's height bent by <paramref name="bend"/>(point, x).</summary>
        public KitMesh Across(double[][] profile, double halfWidth, int steps, Func<int, double, double> bend)
        {
            int n = profile.Length;
            var v = new List<Vec3>(); var f = new List<int[]>();
            for (int s = 0; s <= steps; s++)
            {
                double x = -halfWidth + 2 * halfWidth * s / steps;
                for (int k = 0; k < n; k++) v.Add(new Vec3(x, profile[k][0] + bend(k, x), profile[k][1]));
            }
            for (int s = 0; s < steps; s++)
                for (int k = 0; k < n; k++) f.Add(new[] { s * n + k, s * n + (k + 1) % n, (s + 1) * n + (k + 1) % n, (s + 1) * n + k });
            f.Add(Enumerable.Range(0, n).Reverse().ToArray());
            f.Add(Enumerable.Range(steps * n, n).ToArray());
            Add(v, f, Vec3.Zero);
            return this;
        }

        // Letters drawn as strokes on a grid 4 wide and 6 high: points "xy", strokes apart by a space.
        private static readonly Dictionary<char, string> Letters = new Dictionary<char, string>
        {
            ['A'] = "0004264440 0242", ['B'] = "00063645443303 3342413000", ['C'] = "4536160501103041", ['D'] = "00062644422000", ['E'] = "46060040 0333", ['F'] = "460600 0333",
            ['G'] = "45361605011030414323", ['H'] = "0006 4046 0343", ['I'] = "2026", ['J'] = "4641301001", ['K'] = "0006 460340", ['L'] = "060040", ['M'] = "0006234640", ['N'] = "00064046",
            ['O'] = "100105163645413010", ['P'] = "00063645443303", ['Q'] = "100105163645413010 2240", ['R'] = "00063645443303 2340", ['S'] = "453616050433424130 301001", ['T'] = "0646 2620",
            ['U'] = "060110304146", ['V'] = "062046", ['W'] = "0610233046", ['X'] = "0046 0640", ['Y'] = "062346 2320", ['Z'] = "06460040",
            ['0'] = "100105163645413010", ['1'] = "152620", ['2'] = "05163645440040", ['3'] = "06462333424130 301001", ['4'] = "30360242", ['5'] = "46060333424130 301001", ['6'] = "4536160501103041423303",
            ['7'] = "064610", ['8'] = "163645443313040516 13020110304142 4233", ['9'] = "0110304145361605041343", ['-'] = "1333", ['/'] = "0046", ['.'] = "2021", ['+'] = "1333 2422",
        };

        /// <summary>Whether there is at least one letter here that <see cref="Text"/> can draw.</summary>
        public static bool CanWrite(string text) => text.Any(c => Letters.ContainsKey(char.ToUpperInvariant(c)));

        /// <summary>
        /// Raised lettering, <paramref name="height"/> high, its middle at a place: on a face that looks back at the pilot, or lying
        /// (<paramref name="flat"/>) on a console and read from the seat.
        /// </summary>
        public KitMesh Text(string text, double x, double y, double z, double height, bool flat = false)
        {
            double u = height / 6, pen = height * 0.085, deep = 0.0006, step = 5.6 * u, from = x - (text.Length * step - 1.6 * u) / 2;
            Vec3 At(double px, double py, double back) => flat ? new Vec3(px, y - back, z + py) : new Vec3(px, y + py, z + back);
            for (int i = 0; i < text.Length; i++)
            {
                if (!Letters.TryGetValue(char.ToUpperInvariant(text[i]), out var strokes)) continue;
                foreach (var stroke in strokes.Split(' '))
                    for (int k = 0; k + 3 < stroke.Length; k += 2)
                    {
                        double ax = from + i * step + (stroke[k] - '0') * u, ay = (stroke[k + 1] - '0' - 3) * u, bx = from + i * step + (stroke[k + 2] - '0') * u, by = (stroke[k + 3] - '0' - 3) * u;
                        double l = System.Math.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay));
                        double dx = (bx - ax) / l * pen, dy = (by - ay) / l * pen;
                        ax -= dx * 0.6; ay -= dy * 0.6; bx += dx * 0.6; by += dy * 0.6;
                        // A flat stroke with a ridge behind it, so that it is a solid.
                        var v = new List<Vec3> { At(ax - dy, ay + dx, 0), At(bx - dy, by + dx, 0), At(bx + dy, by - dx, 0), At(ax + dy, ay - dx, 0), At(ax, ay, deep), At(bx, by, deep) };
                        Add(v, new List<int[]> { new[] { 0, 1, 2, 3 }, new[] { 0, 4, 5, 1 }, new[] { 2, 5, 4, 3 }, new[] { 0, 3, 4 }, new[] { 1, 5, 2 } }, Vec3.Zero);
                    }
            }
            return this;
        }

        /// <summary>A solid through a row of sections with the same number of corners each, its ends closed.</summary>
        public KitMesh Loft(IReadOnlyList<Vec3[]> sections)
        {
            int n = sections[0].Length, m = sections.Count;
            var v = sections.SelectMany(q => q).ToList(); var f = new List<int[]>();
            for (int i = 0; i + 1 < m; i++)
                for (int k = 0; k < n; k++) f.Add(new[] { i * n + k, i * n + (k + 1) % n, (i + 1) * n + (k + 1) % n, (i + 1) * n + k });
            f.Add(Enumerable.Range(0, n).Reverse().ToArray()); f.Add(Enumerable.Range((m - 1) * n, n).ToArray());
            Add(v, f, Vec3.Zero);
            return this;
        }

        /// <summary>A flat plate of any convex outline (x, y points) facing the pilot.</summary>
        public KitMesh Plate(double z, double thick, params double[][] outline)
        {
            int n = outline.Length;
            var v = outline.Select(p => new Vec3(p[0], p[1], z)).Concat(outline.Select(p => new Vec3(p[0], p[1], z + thick))).ToList();
            var f = new List<int[]> { Enumerable.Range(0, n).Reverse().ToArray(), Enumerable.Range(n, n).ToArray() };
            for (int k = 0; k < n; k++) f.Add(new[] { k, (k + 1) % n, n + (k + 1) % n, n + k });
            Add(v, f, Vec3.Zero);
            return this;
        }

        /// <summary>The fitting as plain triangles, in its own frame.</summary>
        public MeshData ToMesh()
        {
            var tris = ShapeMesh.Triangulate(_m.Faces);
            return new MeshData { Vertices = _m.Vertices.SelectMany(p => new[] { (float)p.X, (float)p.Y, (float)p.Z }).ToArray(), Triangles = tris.ToArray(), TriangleMaterials = new int[tris.Count / 3] };
        }

        /// <summary>The fitting as a shape of the plane, its middle at its own origin so it turns and scales about itself.</summary>
        public ShapeSpec ToShape(string id, string name, double[] origin, string material)
        {
            var lo = _m.Vertices.Aggregate(Vec3.Min); var hi = _m.Vertices.Aggregate(Vec3.Max);
            var mid = (lo + hi) / 2;
            var own = new PolyMesh { Vertices = _m.Vertices.Select(p => p - mid).ToList(), Faces = _m.Faces };
            var s = new ShapeSpec
            {
                Id = id, Name = name, Source = "mesh", MaterialId = material, Interior = true,
                Position = new[] { System.Math.Round(origin[0] + mid.X, 5), System.Math.Round(origin[1] + mid.Y, 5), System.Math.Round(origin[2] + mid.Z, 5) },
            };
            own.WriteTo(s);
            return s;
        }
    }
}
