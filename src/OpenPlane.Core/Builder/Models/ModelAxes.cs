using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Builder.Models
{
    /// <summary>
    /// How a model turns into the plane's axes (x right, y up, z forward, metres): which way is up in it, where its nose
    /// points and how big its unit is. What the file or the player says counts; the rest is worked out from the shape.
    /// </summary>
    public sealed class ModelAxes
    {
        /// <summary>"y" or "z".</summary>
        public string Up { get; private set; } = "y";
        /// <summary>+x, -x, +y, -y, +z or -z.</summary>
        public string Forward { get; private set; } = "+x";
        /// <summary>Metres per unit of the file.</summary>
        public double Scale { get; private set; } = 1;
        /// <summary>The longest side in the file's own units.</summary>
        public double Longest { get; private set; }
        /// <summary>From the file's axes (and units) to the plane's. It mirrors, so faces are rewound.</summary>
        public double[] Matrix { get; private set; } = Mat4.Identity;
        /// <summary>Where the shape itself says the nose is; null when it doesn't look like a whole plane.</summary>
        public string? Looks { get; private set; }
        /// <summary>The other axis ("y" or "z") when the shape looks like a plane that has that one up; null when up looks right or can't be told.</summary>
        public string? LooksUp { get; private set; }

        private static readonly string[] Ways = { "+x", "-x", "+y", "-y", "+z", "-z" };

        public static ModelAxes For(ModelScene s, ImportOptions o)
        {
            var pts = Points(s);
            var (min, max) = ShapeMesh.Bounds(pts);
            var size = max - min;
            var a = new ModelAxes { Longest = System.Math.Max(size.X, System.Math.Max(size.Y, size.Z)) };

            var up = (o.Up ?? "auto").ToLowerInvariant();
            a.Up = up == "y" || up == "z" ? up : s.ZUp ? "z" : "y";
            a.Looks = Nose(pts, a.Up, min, max);
            // A plane is much lower than it is long and wide, and even left and right only.
            double high = a.Up == "z" ? size.Z : size.Y, flat = a.Up == "z" ? size.Y : size.Z;
            if (flat < 0.5 * high && flat < 0.5 * size.X && Nose(pts, a.Up == "z" ? "y" : "z", min, max) != null) a.LooksUp = a.Up == "z" ? "y" : "z";
            var way = (o.Forward ?? "auto").ToLowerInvariant();
            a.Forward = Ways.Contains(way) && way[1] != a.Up[0] ? way : s.Forward != null && s.Forward[1] != a.Up[0] ? s.Forward : a.Looks ?? "+x";

            a.Scale = o.UnitMetres;
            // (The units an .fbx names are often wrong; they count when they make it as big as a plane can be.)
            if (a.Scale <= 0 && s.UnitMetres > 0 && a.Longest * s.UnitMetres is >= 1 and <= 100) a.Scale = s.UnitMetres;
            if (a.Scale <= 0) { a.Scale = 1; while (a.Longest * a.Scale > 60) a.Scale /= 10; }

            Vec3 f = Axis(a.Forward), u = Axis("+" + a.Up), r = Vec3.Cross(f, u);
            double k = a.Scale;
            a.Matrix = new[] { r.X * k, u.X * k, f.X * k, 0, r.Y * k, u.Y * k, f.Y * k, 0, r.Z * k, u.Z * k, f.Z * k, 0, 0, 0, 0, 1 };
            return a;
        }

        /// <summary>The other way round: +x for -x.</summary>
        public static string Opposite(string way) => (way[0] == '+' ? "-" : "+") + way.Substring(1);

        private static Vec3 Axis(string way)
        {
            double d = way[0] == '-' ? -1 : 1;
            return way[1] == 'x' ? new Vec3(d, 0, 0) : way[1] == 'y' ? new Vec3(0, d, 0) : new Vec3(0, 0, d);
        }

        /// <summary>The model's points in their places (every n-th one of a very big model).</summary>
        private static List<Vec3> Points(ModelScene s)
        {
            long all = s.Nodes.Sum(n => (long)(n.Mesh?.Points.Count ?? 0));
            int step = (int)System.Math.Max(1, all / 400000);
            var pts = new List<Vec3>();
            for (int n = 0; n < s.Nodes.Count; n++)
            {
                var mesh = s.Nodes[n].Mesh;
                if (mesh == null) continue;
                var world = s.World(n);
                for (int i = 0; i < mesh.Points.Count; i += step) pts.Add(Mat4.Apply(world, mesh.Points[i]));
            }
            return pts;
        }

        /// <summary>
        /// A plane is the same left and right but not front and back, which gives the line its nose lies on. Its fins (the
        /// highest points) and swept wing tips lie towards the tail, which gives the end.
        /// </summary>
        private static string? Nose(List<Vec3> pts, string up, Vec3 min, Vec3 max)
        {
            if (pts.Count < 8) return null;
            var size = max - min;
            double longest = System.Math.Max(size.X, System.Math.Max(size.Y, size.Z));
            if (longest <= 0) return null;
            // The two flat axes: a is x, b is the one that isn't up.
            Func<Vec3, double> A = p => p.X, B, H;
            char b;
            if (up == "z") { B = p => p.Y; H = p => p.Z; b = 'y'; } else { B = p => p.Z; H = p => p.Y; b = 'z'; }
            double cell = longest / 300;
            double Same(Func<Vec3, double> across, Func<Vec3, double> along)
            {
                double Score(double middle)
                {
                    var cells = new HashSet<(int, int, int)>();
                    (int, int, int) At(Vec3 p, double side) => ((int)System.Math.Round(side / cell), (int)System.Math.Round(along(p) / cell), (int)System.Math.Round(H(p) / cell));
                    foreach (var p in pts) cells.Add(At(p, across(p) - middle));
                    int hit = 0, seen = 0;
                    foreach (var (i, j, k) in cells)
                    {
                        seen++;
                        bool found = false;
                        for (int di = -1; di <= 1 && !found; di++) for (int dj = -1; dj <= 1 && !found; dj++) for (int dk = -1; dk <= 1 && !found; dk++) found = cells.Contains((-i + di, j + dj, k + dk));
                        if (found) hit++;
                    }
                    return seen == 0 ? 0 : (double)hit / seen;
                }
                // The middle is the middle of the whole or the file's own zero (a probe on one wing moves the first).
                return System.Math.Max(Score((pts.Min(across) + pts.Max(across)) / 2), Score(0));
            }
            double leftRightIsA = Same(A, B), leftRightIsB = Same(B, A);
            if (System.Math.Max(leftRightIsA, leftRightIsB) < 0.6 || System.Math.Abs(leftRightIsA - leftRightIsB) < 0.2) return null;
            bool alongA = leftRightIsB > leftRightIsA;
            var along = alongA ? A : B;
            var across = alongA ? B : A;
            double lo = pts.Min(along), hi = pts.Max(along), mid = (lo + hi) / 2, half = System.Math.Max(1e-9, (hi - lo) / 2);
            double top = pts.Max(H), low = pts.Min(H), sideMid = (pts.Min(across) + pts.Max(across)) / 2, span = pts.Max(across) - sideMid;
            double Mean(Func<Vec3, bool> which) { var some = pts.Where(which).ToList(); return some.Count == 0 ? 0 : (some.Average(along) - mid) / half; }
            double tail = Mean(p => H(p) > top - 0.15 * (top - low)) + 0.5 * Mean(p => System.Math.Abs(across(p) - sideMid) > 0.85 * span);
            return (tail > 0.05 ? "-" : "+") + (alongA ? 'x' : b);
        }
    }
}
