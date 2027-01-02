using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Builder
{
    /// <summary>
    /// How much room there is round the pilot: from the middle of the cockpit to the body's skin or the canopy's glass on each side.
    /// The cockpit kits are made to it, so a slim nose gets a narrower panel instead of one that sticks out through the skin.
    /// </summary>
    public sealed class CockpitRoom
    {
        /// <summary>Kept clear of the skin: the wall itself.</summary>
        public const double Skin = 0.022;
        /// <summary>No kit is squeezed narrower than this to each side; a smaller body is no place for a pilot.</summary>
        public const double Least = 0.20;
        private const double Step = 0.02, Bridge = 0.03, Widest = 3;

        private readonly List<List<(Vec3 a, Vec3 b, Vec3 c)>> _bodies = new List<List<(Vec3, Vec3, Vec3)>>(), _glass = new List<List<(Vec3, Vec3, Vec3)>>();
        private readonly Dictionary<(int, int, int), double> _known = new Dictionary<(int, int, int), double>();
        private readonly Dictionary<int, Cut> _cuts = new Dictionary<int, Cut>();

        /// <summary>The bodies and the glass cut across at one place along the plane, as lines (all from the eye).</summary>
        private sealed class Cut
        {
            public readonly List<List<(double x0, double y0, double x1, double y1)>> Bodies = new List<List<(double, double, double, double)>>();
            public readonly List<(double x0, double y0, double x1, double y1)> Glass = new List<(double, double, double, double)>();

            /// <summary>Whether a place is inside a body, or under the glass with a body below it. <paramref name="side"/> is the way out.</summary>
            public bool Inside(double x, double y, int side)
            {
                foreach (var body in Bodies)
                {
                    int walls = 0;
                    foreach (var (x0, y0, x1, y1) in body)
                        if (y0 > y != y1 > y && (x0 + (y - y0) / (y1 - y0) * (x1 - x0) - x) * side > 0) walls++;
                    if (walls % 2 == 1) return true;
                }
                bool Over((double x0, double y0, double x1, double y1) l, int way) => l.x0 > x != l.x1 > x && (l.y0 + (x - l.x0) / (l.x1 - l.x0) * (l.y1 - l.y0) - y) * way > 0;
                return Glass.Any(l => Over(l, 1)) && Bodies.Any(b => b.Any(l => Over(l, -1)));
            }
        }

        public CockpitRoom(PlaneSpec s, double[] eye)
        {
            bool Glass(ShapeSpec x) => x.Material == ShapeSpec.Glass || s.Materials.Any(m => m.Id == x.MaterialId && m.Kind == MaterialDef.Glass);
            var glass = new PlaneSpec { Name = s.Name, Materials = s.Materials, Paint = s.Paint, Shapes = s.Shapes.Where(x => x != null && !x.Interior && Glass(x)).ToList() };
            double back = -0.8 - (s.Cockpit?.RearSeat?.Within().BehindM ?? 0);
            void Take(IEnumerable<MeshData> meshes, List<List<(Vec3, Vec3, Vec3)>> into)
            {
                foreach (var m in meshes)
                {
                    var near = new List<(Vec3, Vec3, Vec3)>();
                    for (int i = 0; i + 2 < m.Triangles.Length; i += 3)
                    {
                        Vec3 V(int k) { int j = m.Triangles[i + k] * 3; return new Vec3(m.Vertices[j] - eye[0], m.Vertices[j + 1] - eye[1], m.Vertices[j + 2] - eye[2]); }
                        var (a, b, c) = (V(0), V(1), V(2));
                        if (System.Math.Max(a.Z, System.Math.Max(b.Z, c.Z)) < back || System.Math.Min(a.Z, System.Math.Min(b.Z, c.Z)) > 1.1) continue;
                        near.Add((a, b, c));
                    }
                    if (near.Count > 0) into.Add(near);
                }
            }
            Take(CanopyFit.Skin(s), _bodies);
            if (glass.Shapes.Count > 0) Take(DesignGenerator.Generate(glass).Meshes.Where(m => m.Role == null), _glass);
        }

        private Cut At(int place)
        {
            if (_cuts.TryGetValue(place, out var had)) return had;
            var cut = new Cut(); double z = place * Step + 0.0011;
            void Lines(List<(Vec3 a, Vec3 b, Vec3 c)> from, List<(double, double, double, double)> into)
            {
                foreach (var (a, b, c) in from)
                {
                    var ends = new List<(double x, double y)>(2);
                    foreach (var (p, q) in new[] { (a, b), (b, c), (c, a) })
                        if (p.Z > z != q.Z > z) { double t = (z - p.Z) / (q.Z - p.Z); ends.Add((p.X + t * (q.X - p.X), p.Y + t * (q.Y - p.Y))); }
                    if (ends.Count == 2) into.Add((ends[0].x, ends[0].y, ends[1].x, ends[1].y));
                }
            }
            foreach (var b in _bodies) { var l = new List<(double, double, double, double)>(); Lines(b, l); if (l.Count > 0) cut.Bodies.Add(l); }
            foreach (var g in _glass) Lines(g, cut.Glass);
            return _cuts[place] = cut;
        }

        /// <summary>The room to the nearer wall at a height and distance ahead of the eye; endless out in the open.</summary>
        public double Half(double dy, double dz) => System.Math.Min(Side(dy, dz, -1), Side(dy, dz, 1));

        /// <summary>The room to the left (-1) or right (1). A pilot who sits beside another has more on one side.</summary>
        public double Side(double dy, double dz, int side)
        {
            var key = ((int)System.Math.Round(dy / Step), (int)System.Math.Round(dz / Step), side);
            if (_known.TryGetValue(key, out double had)) return had;
            // (A hair off the grid, so the look sideways never runs exactly along a mirrored body's edges.)
            double y = key.Item1 * Step + 0.0007;
            var cut = At(key.Item2);
            if (!cut.Inside(0.0003 * side, y, side)) return _known[key] = double.PositiveInfinity;
            double last = 0, step = 0.01;
            // Out to the wall, over a slit between the glass and the skin below it.
            for (double x = step; x < Widest && x - last <= Bridge; x += step) if (cut.Inside(x * side, y, side)) last = x;
            double lo = last, hi = last + step;
            for (int i = 0; i < 4; i++) { double mid = (lo + hi) / 2; if (cut.Inside(mid * side, y, side)) lo = mid; else hi = mid; }
            return _known[key] = System.Math.Max(Least, lo - Skin);
        }

        /// <summary>The least room over a stretch of the cockpit.</summary>
        public double Half(double low, double high, double back, double front)
        {
            double least = double.PositiveInfinity;
            for (double y = low; y <= high + 1e-9; y += 0.04)
                for (double z = back; z <= front + 1e-9; z += 0.04) least = System.Math.Min(least, Half(y, z));
            return least;
        }

        /// <summary>
        /// Brings a cockpit kit's pieces in from the walls: a small one (a knob, a screw) moves in whole, a wide one (the glare shield)
        /// is cut to follow the skin.
        /// </summary>
        public static void Trim(PlaneSpec s)
        {
            if (s.Cockpit == null) return;
            var eye = s.Cockpit.EyeOrDefault();
            var kit = s.Shapes.Where(x => x?.Id != null && x.Id.StartsWith(CockpitKits.IdPrefix, System.StringComparison.Ordinal)
                                          && x.RotationDeg.All(r => r == 0) && x.Scale.All(k => k == 1)).ToList();
            if (kit.Count == 0) return;
            var room = new CockpitRoom(s, eye);
            foreach (var shape in kit)
            {
                var piece = Pieces(shape);
                double ox = shape.Position[0] - eye[0], oy = shape.Position[1] - eye[1], oz = shape.Position[2] - eye[2];
                double X(int i) => shape.Vertices[i][0] + ox;
                void Set(int i, double x) => shape.Vertices[i][0] = System.Math.Round(x - ox, 5);
                foreach (var g in Enumerable.Range(0, shape.Vertices.Count).GroupBy(i => piece[i]))
                {
                    var over = g.Select(i => (i, by: System.Math.Abs(X(i)) - room.Side(shape.Vertices[i][1] + oy, shape.Vertices[i][2] + oz, X(i) < 0 ? -1 : 1))).Where(o => o.by > 1e-5).ToList();
                    if (over.Count == 0) continue;
                    double min = g.Min(X), max = g.Max(X);
                    if (max - min < 0.12 && (min > 0 || max < 0))
                    {
                        double by = System.Math.Min(over.Max(o => o.by), System.Math.Min(System.Math.Abs(min), System.Math.Abs(max))) * System.Math.Sign(min + max);
                        foreach (int i in g) Set(i, X(i) - by);
                    }
                    else
                        foreach (var (i, by) in over) Set(i, X(i) - System.Math.Sign(X(i)) * by);
                }
            }
        }

        /// <summary>Which solid each corner belongs to (corners joined by faces).</summary>
        private static int[] Pieces(ShapeSpec s)
        {
            var up = Enumerable.Range(0, s.Vertices.Count).ToArray();
            int Top(int i) { while (up[i] != i) i = up[i] = up[up[i]]; return i; }
            foreach (var f in s.Faces) for (int k = 1; k < f.Length; k++) up[Top(f[k])] = Top(f[0]);
            return up.Select((_, i) => Top(i)).ToArray();
        }
    }
}
