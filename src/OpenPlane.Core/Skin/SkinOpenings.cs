using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Skin
{
    /// <summary>
    /// Windows and holes in the skin (<see cref="OpeningSpec"/>): the skin inside the outline is cut out of the bodies, to be a pane
    /// or an opening with walls and a floor, and a raised frame goes round it. It is cut while the plane is made, so the game only
    /// sees a body that has windows. The builder draws the same thing itself (builder/openings.js).
    /// </summary>
    public static partial class SkinOpenings
    {
        public const int MaxOpenings = 64, MaxInRow = 60;
        /// <summary>How many windows a plane can have in all, rows and mirrored ones counted one by one.</summary>
        public const int MaxInAll = 400;
        /// <summary>How far off the skin an opening may be placed and still find it (m).</summary>
        public const double Search = 0.4;
        /// <summary>The least a skin has to face an opening to be cut by it (the cosine of the angle between them).</summary>
        public const double Facing = 0.2;

        /// <summary>One window: its middle, the way it faces, and its outline (right, up; anticlockwise).</summary>
        public sealed class Place
        {
            public Vec3 At, Right, Up, Out;
            public List<double[]> Outline = new List<double[]>();
            /// <summary>Which one of the row it is; the row's twin on the other side counts from 0 again.</summary>
            public int Number;
            /// <summary>How far down the row it is (m).</summary>
            public double Along;
            public double Radius;
        }

        private static double Clamp(double v, double lo, double hi) => double.IsNaN(v) ? lo : System.Math.Max(lo, System.Math.Min(hi, v));

        /// <summary>
        /// The outline round (0, 0): a rectangle with rounded corners (<paramref name="corners"/> 0 square, 1 as round as it goes),
        /// narrower at the top (<paramref name="taper"/> above 0) or at the bottom, and leaning over to one side; with <paramref name="point"/>
        /// its top and bottom run out to a point in the middle, so deep (m) and within the height. Always convex.
        /// </summary>
        public static List<double[]> Outline(double width, double height, double corners, double taper, double lean, double point = 0)
        {
            double hw = Clamp(width, 0.02, 10) / 2, hh = Clamp(height, 0.02, 10) / 2, tip = Clamp(point, 0, 0.8 * hh), side = hh - tip, r = Clamp(corners, 0, 1) * System.Math.Min(hw, side);
            int steps = r < 0.002 ? 0 : System.Math.Min(10, System.Math.Max(2, (int)System.Math.Ceiling(System.Math.Sqrt(r) * 12)));
            taper = Clamp(taper, -0.7, 0.7); lean = Clamp(lean, -1, 1);
            var list = new List<double[]>();
            void Add(double x, double y)
            {
                double up = (y / hh + 1) / 2;
                x = x * (taper > 0 ? 1 - taper * up : 1 + taper * (1 - up)) + lean * y;
                bool Same(double[] p) => System.Math.Abs(p[0] - x) < 1e-5 && System.Math.Abs(p[1] - y) < 1e-5;
                if (list.Count > 0 && (Same(list[list.Count - 1]) || Same(list[0]))) return;
                list.Add(new[] { x, y });
            }
            for (int c = 0; c < 4; c++)
            {
                double cx = (c == 0 || c == 1 ? 1 : -1) * (hw - (steps == 0 ? 0 : r)), cy = (c == 1 || c == 2 ? 1 : -1) * (side - (steps == 0 ? 0 : r));
                for (int i = 0; i <= steps; i++)
                {
                    double a = (c - 1 + (steps == 0 ? 0 : (double)i / steps)) * System.Math.PI / 2;
                    double x = cx + (steps == 0 ? 0 : r * System.Math.Cos(a)), y = cy + (steps == 0 ? 0 : r * System.Math.Sin(a));
                    Add(x, y + (c == 1 || c == 2 ? tip : -tip) * (1 - System.Math.Abs(x) / hw));
                }
                if (tip > 0 && c == 1) Add(0, hh);
                if (tip > 0 && c == 3) Add(0, -hh);
            }
            return list;
        }

        /// <summary>Every window an opening stands for: its row, running back along the plane, and the copy on the other side.</summary>
        public static List<Place> Places(OpeningSpec o)
        {
            var frame = Decals.Frame(DesignGenerator.MakeDecal(new DecalSpec { Position = o.Position, Normal = o.Normal, RotationDeg = o.RotationDeg }));
            var outline = Outline(o.WidthM, o.HeightM, o.Corners, o.Taper, o.Lean, o.PointM);
            Vec3 at = Vec3.FromArray(o.Position ?? new double[3]), n = frame.normal;
            // Back along the skin; across it on a skin that faces straight ahead or back.
            var back = new Vec3(0, 0, -1) - n * Vec3.Dot(new Vec3(0, 0, -1), n);
            back = back.Length < 0.2 ? frame.right : back.Normalized;
            int count = System.Math.Max(1, System.Math.Min(MaxInRow, o.Count));
            double apart = Clamp(o.SpacingM, 0.02, 20);
            var list = new List<Place>();
            for (int i = 0; i < count; i++) list.Add(new Place { At = at + back * (i * apart), Right = frame.right, Up = frame.up, Out = n, Outline = outline, Number = i, Along = i * apart });
            if (o.Mirror && System.Math.Abs(at.X) > DesignGenerator.CentreTolerance)
            {
                Vec3 M(Vec3 v) => new Vec3(-v.X, v.Y, v.Z);
                var turned = outline.Select(p => new[] { -p[0], p[1] }).Reverse().ToList();
                foreach (var p in list.ToList()) list.Add(new Place { At = M(p.At), Right = Vec3.Cross(M(n), M(p.Up)), Up = M(p.Up), Out = M(n), Outline = turned, Number = p.Number, Along = p.Along });
            }
            foreach (var p in list) p.Radius = p.Outline.Max(q => System.Math.Sqrt(q[0] * q[0] + q[1] * q[1]));
            return list;
        }

        /// <summary>A piece of skin while it is being cut: its corners (x, y, z and its spot on the paint sheet), its material slot.</summary>
        private sealed class Piece
        {
            public List<double[]> P = new List<double[]>();
            public int Slot;
            public Vec3 Out;
            /// <summary>The middle of the triangle it is of, and how far its corners are from there.</summary>
            public Vec3 Mid;
            public double Far;
        }

        /// <summary>A body near an opening: the skin that may get cut, and what comes in its place.</summary>
        private sealed class Body
        {
            public MeshData Mesh = new MeshData();
            public List<Piece> Near = new List<Piece>(), Added = new List<Piece>();
            public List<Piece> AsItWas = new List<Piece>();
            public HashSet<int> Taken = new HashSet<int>();
            public bool Cut;
            /// <summary>Its mesh is a copy with a full material table, to add to.</summary>
            public bool Own;
            /// <summary>Only its new pieces make the mesh (a door), with nothing of the old one.</summary>
            public bool Alone;
        }

        /// <summary>
        /// The ribs of a hole `deep` m deep: bars about 27 cm apart across its floor, and a post up the wall at each end of them.
        /// Each from a0 to a1 across, b0 to b1 along, and how far it stands up from the floor. (The app's ribsOf in openings.js.)
        /// </summary>
        public static IEnumerable<(double a0, double a1, double b0, double b1, double top)> Ribs(IReadOnlyList<double[]> line, double deep)
        {
            double low = line.Min(p => p[1]), high = line.Max(p => p[1]);
            int n = System.Math.Min(12, (int)System.Math.Round((high - low) / 0.27) - 1);
            for (int k = 1; k <= n && deep > 0.05; k++)
            {
                double b = low + (high - low) * k / (n + 1), from = double.MaxValue, to = double.MinValue;
                for (int i = 0; i < line.Count; i++)
                {
                    double[] p = line[i], q = line[(i + 1) % line.Count];
                    if ((p[1] > b) == (q[1] > b)) continue;
                    double a = p[0] + (q[0] - p[0]) * (b - p[1]) / (q[1] - p[1]);
                    from = System.Math.Min(from, a); to = System.Math.Max(to, a);
                }
                if (!(to - from > 0.1)) continue;
                yield return (from, to, b - 0.012, b + 0.012, deep * 0.3);
                yield return (from, from + 0.035, b - 0.012, b + 0.012, deep * 0.85);
                yield return (to - 0.035, to, b - 0.012, b + 0.012, deep * 0.85);
            }
        }

        /// <summary>What to cut: a window, how, and the palette materials of its pane, of the walls behind it and of its frame (null: the skin's own).</summary>
        public sealed class Job
        {
            public string Id = "", Kind = OpeningSpec.Window;
            public Place Where = new Place();
            public double Depth, Frame;
            /// <summary>Ribs across the floor and up the walls of a hole.</summary>
            public bool Ribs;
            public int Pane, Walls;
            public int? Ring;
            /// <summary>After <see cref="Cut"/>: whether there was skin there.</summary>
            public bool Done;
            /// <summary>After <see cref="Cut"/>: the skin inside the outline (m²).</summary>
            public double Area;
            /// <summary>A hole's doors: 0, 1 or 2. After <see cref="Cut"/> they are in <see cref="Made"/>, and among the meshes.</summary>
            public int Doors;
            public string Name = "";
            public readonly List<MeshData> Made = new List<MeshData>();
        }

        /// <summary>Cuts them all, in order. Meshes that change are replaced in the list. <paramref name="glass"/>: the palette's glass, for bodies without a material table.</summary>
        public static void Cut(List<MeshData> meshes, List<Job> jobs, Func<int> glass)
        {
            if (jobs.Count == 0) return;
            var bodies = new List<(int at, Body body)>();
            for (int i = 0; i < meshes.Count; i++)
                if (meshes[i].Role == null && !(meshes[i].Motion?.Driver is MotionDef.Gear or MotionDef.Bay) && Around(meshes[i], jobs) is Body b) bodies.Add((i, b));
            double low = 0;
            foreach (var j in jobs)
            {
                if (j.Where.Number == 0) low = 0;       // (a row follows the skin from one window to the next)
                CutOne(bodies.Select(x => x.body).ToList(), j, glass, ref low);
            }
            foreach (var (at, body) in bodies) if (body.Cut) meshes[at] = Rebuilt(body);
            foreach (var j in jobs) meshes.AddRange(j.Made);
        }

        private static Body? Around(MeshData m, List<Job> jobs)
        {
            var v = m.Vertices; var t = m.Triangles;
            double x0 = 1e9, y0 = 1e9, z0 = 1e9, x1 = -1e9, y1 = -1e9, z1 = -1e9;
            foreach (var j in jobs)
            {
                double r = j.Where.Radius + 2 * Search + 0.4 * j.Where.Along; var p = j.Where.At;     // (the skin may bend away along a row)
                x0 = System.Math.Min(x0, p.X - r); y0 = System.Math.Min(y0, p.Y - r); z0 = System.Math.Min(z0, p.Z - r);
                x1 = System.Math.Max(x1, p.X + r); y1 = System.Math.Max(y1, p.Y + r); z1 = System.Math.Max(z1, p.Z + r);
            }
            bool uv = m.Uvs != null && m.Uvs.Length == v.Length / 3 * 2, pictures = m.HasPictureUvs();
            Body? body = null;
            for (int i = 0; i + 2 < t.Length; i += 3)
            {
                int a = t[i] * 3, b = t[i + 1] * 3, c = t[i + 2] * 3;
                if ((v[a] < x0 && v[b] < x0 && v[c] < x0) || (v[a] > x1 && v[b] > x1 && v[c] > x1) || (v[a + 1] < y0 && v[b + 1] < y0 && v[c + 1] < y0)
                    || (v[a + 1] > y1 && v[b + 1] > y1 && v[c + 1] > y1) || (v[a + 2] < z0 && v[b + 2] < z0 && v[c + 2] < z0) || (v[a + 2] > z1 && v[b + 2] > z1 && v[c + 2] > z1)) continue;
                Vec3 pa = new Vec3(v[a], v[a + 1], v[a + 2]), pb = new Vec3(v[b], v[b + 1], v[b + 2]), pc = new Vec3(v[c], v[c + 1], v[c + 2]), o = Vec3.Cross(pb - pa, pc - pa);
                double l = o.Length;
                if (l < 1e-12) continue;
                body ??= new Body { Mesh = m };
                body.Taken.Add(i / 3);
                var piece = new Piece { Slot = i / 3 < m.TriangleMaterials.Length ? m.TriangleMaterials[i / 3] : 0, Out = o / l, Mid = (pa + pb + pc) / 3 };
                piece.Far = new[] { pa, pb, pc }.Max(p => (p - piece.Mid).Length);
                for (int k = 0; k < 3; k++)
                {
                    int q = t[i + k];
                    piece.P.Add(new[] { v[q * 3], v[q * 3 + 1], v[q * 3 + 2], uv ? m.Uvs![q * 2] : -1.0, uv ? m.Uvs![q * 2 + 1] : -1.0, pictures ? m.PictureUvs![q * 2] : 0, pictures ? m.PictureUvs![q * 2 + 1] : 0 });
                }
                body.Near.Add(piece); body.AsItWas.Add(piece);
            }
            return body;
        }

        private static void CutOne(List<Body> bodies, Job job, Func<int> glass, ref double low)
        {
            var w = job.Where;
            double[] Local(double[] p, Vec3 at) { var q = new Vec3(p[0], p[1], p[2]) - at; return new[] { Vec3.Dot(q, w.Right), Vec3.Dot(q, w.Up), Vec3.Dot(q, w.Out) }; }
            // The skin it looks at: flat triangles as the window sees them (right, up, out from its middle).
            double reach = w.Radius + 0.3;
            double sofar = System.Math.Abs(low);
            bool By(Piece p) => (p.Mid - w.At).Length <= p.Far + w.Radius + 0.8 + sofar;      // (whether it can matter here at all)
            var skin = bodies.SelectMany(b => b.AsItWas).Where(p => Vec3.Dot(p.Out, w.Out) >= Facing && By(p)).Select(p => p.P.Select(q => Local(q, w.At)).ToList())
                .Where(p => p.Min(q => q[0]) < reach && p.Max(q => q[0]) > -reach && p.Min(q => q[1]) < reach && p.Max(q => q[1]) > -reach).ToList();
            // How high the skin is there, the nearest to a height when there is more than one.
            double? Height(double a, double b, double near, double within)
            {
                double? best = null;
                foreach (var t in skin)
                {
                    if (!(HeightOn(t, a, b) is double z)) continue;
                    if (System.Math.Abs(z - near) <= within && (best == null || System.Math.Abs(z - near) < System.Math.Abs(best.Value - near))) best = z;
                }
                return best;
            }
            var middle = Height(0, 0, low, Search);
            if (middle == null) return;
            low = middle.Value;
            double deep = 0.35 * w.Radius * 2 + 0.04, mid = low;
            double At(double[] p) => Height(p[0], p[1], mid, deep) ?? mid;

            var line = w.Outline;
            // The box round the outline (so the corners' cuts stay small), its sides, then how near the skin has to be: 0 and up is inside.
            double x0 = line.Min(p => p[0]), x1 = line.Max(p => p[0]), y0 = line.Min(p => p[1]), y1 = line.Max(p => p[1]);
            var sides = new List<Func<double[], double>> { p => x1 - p[0], p => y1 - p[1], p => p[0] - x0, p => p[1] - y0 };
            for (int e = 0; e < line.Count; e++)
            {
                double[] a = line[e], c = line[(e + 1) % line.Count];
                double ex = c[0] - a[0], ey = c[1] - a[1], l = System.Math.Sqrt(ex * ex + ey * ey);
                sides.Add(p => (ex * (p[1] - a[1]) - ey * (p[0] - a[0])) / l);
            }
            sides.Add(p => p[2] - (mid - deep)); sides.Add(p => mid + deep - p[2]);
            Body? host = null; double most = 0; int slot = 0;
            // Where the window sits on the skin's own picture: its frame takes the colour there.
            double[] spot = { 0, 0 }; double widest = 0;
            var pieces = job.Kind == OpeningSpec.Hole && job.Doors > 0 ? new List<(Body, int, List<double[]>)>() : null;
            foreach (var b in bodies)
            {
                double area = 0; int first = -1;
                var left = new List<Piece>(b.Near.Count);
                foreach (var piece in b.Near)
                {
                    if (Vec3.Dot(piece.Out, w.Out) < Facing || !By(piece)) { left.Add(piece); continue; }
                    // Its corners as the window sees them, then where they are.
                    var seen = piece.P.Select(q => Local(q, w.At)).ToList();
                    if (seen.All(q => q[0] >= x1) || seen.All(q => q[0] <= x0) || seen.All(q => q[1] >= y1) || seen.All(q => q[1] <= y0)) { left.Add(piece); continue; }
                    var poly = seen.Select((q, i) => q.Concat(piece.P[i]).ToArray()).ToList();
                    var outside = new List<List<double[]>>();
                    bool gone = false;
                    foreach (var side in sides)
                    {
                        if (gone) break;
                        var (inn, ou) = Split(poly, side);
                        if (ou.Count >= 3) outside.Add(ou);
                        poly = inn; gone = poly.Count < 3;
                    }
                    if (gone || AreaOf(poly) < 1e-9) { left.Add(piece); continue; }
                    foreach (var ou in outside) if (AreaOf(ou) > 1e-10) left.Add(new Piece { P = ou.Select(p => p.Skip(3).ToArray()).ToList(), Slot = piece.Slot, Out = piece.Out, Mid = piece.Mid, Far = piece.Far });
                    double here = AreaOf(poly);
                    area += here;
                    if (here > widest) { widest = here; spot = new[] { poly.Average(p => p[8]), poly.Average(p => p[9]) }; }
                    if (first < 0) first = piece.Slot;
                    pieces?.Add((b, piece.Slot, poly));
                    b.Cut = true;
                    if (job.Kind != OpeningSpec.Hole) b.Added.Add(new Piece { P = poly.Select(p => new[] { p[3], p[4], p[5], -1, -1 }).ToList(), Slot = SlotFor(b, job.Pane, glass), Out = piece.Out });
                }
                b.Near = left;
                job.Area += area;
                if (area > most) { most = area; host = b; slot = first; }
            }
            if (host == null) return;
            job.Done = true;
            if (pieces != null) MakeDoors(job, host, mid, deep, skin, pieces, glass);

            // The edge, with more points where the skin bends away between two corners.
            var edge = new List<double[]>();       // right, up, height
            void Between(double[] a, double[] b, int more)
            {
                var m = new[] { (a[0] + b[0]) / 2, (a[1] + b[1]) / 2, 0 }; m[2] = At(m);
                double l = System.Math.Sqrt((a[0] - b[0]) * (a[0] - b[0]) + (a[1] - b[1]) * (a[1] - b[1]));
                if (more == 0 || l < 0.03 || System.Math.Abs(m[2] - (a[2] + b[2]) / 2) < 0.001) return;
                Between(a, m, more - 1); edge.Add(m); Between(m, b, more - 1);
            }
            var corners = line.Select(p => new[] { p[0], p[1], At(p) }).ToList();
            for (int i = 0; i < corners.Count; i++) { edge.Add(corners[i]); Between(corners[i], corners[(i + 1) % corners.Count], 5); }

            Vec3 World(double a, double b, double z) => w.At + w.Right * a + w.Up * b + w.Out * z;
            void Quad(int s, Vec3 towards, params Vec3[] p)
            {
                var o = Vec3.Cross(p[1] - p[0], p[2] - p[0]);
                if (p.Length > 3 && o.Length < 1e-12) o = Vec3.Cross(p[2] - p[0], p[3] - p[0]);
                var list = p.Select(q => new[] { q.X, q.Y, q.Z, -1, -1, spot[0], spot[1] }).ToList();
                if (Vec3.Dot(o, towards) < 0) list.Reverse();
                host.Added.Add(new Piece { P = list, Slot = s });
            }
            Vec3 Sideways(double a, double b) => w.Right * a + w.Up * b;
            if (job.Kind == OpeningSpec.Hole || (job.Kind == OpeningSpec.Glass && job.Depth > 0))
            {
                // (From the middle of the opening: a tall one on a round body would come out at the belly otherwise.)
                double floor = System.Math.Min(mid - Clamp(job.Depth, 0.01, 10), edge.Min(p => p[2]) - 0.02);
                int inside = SlotFor(host, job.Walls, glass);
                for (int i = 0; i < edge.Count; i++)
                {
                    double[] a = edge[i], b = edge[(i + 1) % edge.Count];
                    var inward = Sideways(-(b[1] - a[1]), b[0] - a[0]);
                    Quad(inside, inward, World(a[0], a[1], a[2]), World(b[0], b[1], b[2]), World(b[0], b[1], floor), World(a[0], a[1], floor));
                }
                Quad(inside, w.Out, line.Select(p => World(p[0], p[1], floor)).ToArray());
                if (job.Ribs && job.Kind == OpeningSpec.Hole) foreach (var (a0, a1, b0, b1, top) in Ribs(line, edge.Min(p => p[2]) - floor))
                    for (int k = 0; k < 5; k++)
                    {
                        // A bar's top, its two long sides and its two ends.
                        double f = floor, t = floor + top;
                        if (k == 0) Quad(inside, w.Out, World(a0, b0, t), World(a1, b0, t), World(a1, b1, t), World(a0, b1, t));
                        else if (k < 3) { double b = k == 1 ? b0 : b1; Quad(inside, Sideways(0, k == 1 ? -1 : 1), World(a0, b, f), World(a1, b, f), World(a1, b, t), World(a0, b, t)); }
                        else { double a = k == 3 ? a0 : a1; Quad(inside, Sideways(k == 3 ? -1 : 1, 0), World(a, b0, f), World(a, b1, f), World(a, b1, t), World(a, b0, t)); }
                    }
            }
            if (job.Frame > 0.001)
            {
                double wide = Clamp(job.Frame, 0.002, 0.5), high = Clamp(wide * 0.3, 0.003, 0.03);
                int ring = job.Ring is int r ? SlotFor(host, r, glass) : slot;
                var outer = new List<double[]>();
                for (int i = 0; i < edge.Count; i++)
                {
                    double[] before = edge[(i + edge.Count - 1) % edge.Count], here = edge[i], after = edge[(i + 1) % edge.Count];
                    double[] N(double[] a, double[] b) { double x = b[1] - a[1], y = a[0] - b[0], l = System.Math.Max(1e-9, System.Math.Sqrt(x * x + y * y)); return new[] { x / l, y / l }; }
                    var n1 = N(before, here); var n2 = N(here, after);
                    double k = wide / System.Math.Max(0.5, 1 + n1[0] * n2[0] + n1[1] * n2[1]);
                    var p = new[] { here[0] + (n1[0] + n2[0]) * k, here[1] + (n1[1] + n2[1]) * k, 0 }; p[2] = Height(p[0], p[1], here[2], deep) ?? here[2];
                    outer.Add(p);
                }
                for (int i = 0; i < edge.Count; i++)
                {
                    int j = (i + 1) % edge.Count;
                    double[] a = edge[i], b = edge[j], c = outer[i], d = outer[j];
                    var away = Sideways(b[1] - a[1], a[0] - b[0]);
                    Quad(ring, w.Out, World(a[0], a[1], a[2] + high), World(b[0], b[1], b[2] + high), World(d[0], d[1], d[2] + high * 0.6), World(c[0], c[1], c[2] + high * 0.6));
                    Quad(ring, -away, World(a[0], a[1], a[2] + high), World(b[0], b[1], b[2] + high), World(b[0], b[1], b[2] - 0.006), World(a[0], a[1], a[2] - 0.006));
                    Quad(ring, away, World(c[0], c[1], c[2] + high * 0.6), World(d[0], d[1], d[2] + high * 0.6), World(d[0], d[1], d[2] - 0.006), World(c[0], c[1], c[2] - 0.006));
                }
            }
        }

        /// <summary>The body's slot for a palette material, added to its table when it isn't there yet.</summary>
        private static int SlotFor(Body b, int material, Func<int> glass)
        {
            var m = b.Mesh;
            if (!b.Own)
            {
                b.Own = true;
                // (A body without a table: slot 0 is the plane's paint and any other one glass.)
                int slots = m.TriangleMaterials.Length == 0 ? 1 : m.TriangleMaterials.Max() + 1;
                var table = m.Materials?.ToList() ?? new List<int>();
                for (int s = table.Count; s < slots; s++) table.Add(s == 0 ? -1 : glass());
                b.Mesh = m = new MeshData { Name = m.Name, Vertices = m.Vertices, Triangles = m.Triangles, TriangleMaterials = m.TriangleMaterials, Materials = table.ToArray(), Role = m.Role, Uvs = m.Uvs, PictureUvs = m.PictureUvs, Motion = m.Motion };
            }
            int at = Array.IndexOf(m.Materials!, material);
            if (at >= 0) return at;
            m.Materials = m.Materials!.Append(material).ToArray();
            return m.Materials.Length - 1;
        }

        private static MeshData Rebuilt(Body b)
        {
            var m = b.Mesh;
            float[] Was(float[] of) => b.Alone ? new float[0] : of;
            var v = new List<float>(Was(m.Vertices)); var uv = m.Uvs != null && m.Uvs.Length == m.Vertices.Length / 3 * 2 ? new List<float>(Was(m.Uvs)) : null;
            var seen = m.HasPictureUvs() ? new List<float>(Was(m.PictureUvs!)) : null;
            var t = new List<int>(m.Triangles.Length); var s = new List<int>(m.Triangles.Length / 3);
            for (int i = 0; i + 2 < m.Triangles.Length && !b.Alone; i += 3)
            {
                if (b.Taken.Contains(i / 3)) continue;
                t.Add(m.Triangles[i]); t.Add(m.Triangles[i + 1]); t.Add(m.Triangles[i + 2]);
                s.Add(i / 3 < m.TriangleMaterials.Length ? m.TriangleMaterials[i / 3] : 0);
            }
            foreach (var p in b.Near.Concat(b.Added))
            {
                int start = v.Count / 3;
                bool bare = p.P.Any(q => q[3] < 0);
                foreach (var q in p.P) { v.Add((float)q[0]); v.Add((float)q[1]); v.Add((float)q[2]); if (uv != null) { uv.Add(bare ? -1 : (float)q[3]); uv.Add(bare ? -1 : (float)q[4]); } if (seen != null) { seen.Add(q.Length > 5 ? (float)q[5] : 0); seen.Add(q.Length > 5 ? (float)q[6] : 0); } }
                for (int k = 1; k + 1 < p.P.Count; k++) { t.Add(start); t.Add(start + k); t.Add(start + k + 1); s.Add(p.Slot); }
            }
            return new MeshData { Name = m.Name, Vertices = v.ToArray(), Triangles = t.ToArray(), TriangleMaterials = s.ToArray(), Materials = m.Materials, Role = m.Role, Uvs = uv?.ToArray(), PictureUvs = seen?.ToArray(), Motion = m.Motion };
        }

        /// <summary>What of a polygon lies on a line's good side (0 and up), and what doesn't.</summary>
        private static (List<double[]> inside, List<double[]> outside) Split(List<double[]> poly, Func<double[], double> side)
        {
            var inn = new List<double[]>(); var ou = new List<double[]>();
            double Of(double[] p) { double d = side(p); return System.Math.Abs(d) < 1e-7 ? 0 : d; }
            var ds = poly.Select(Of).ToList();
            if (ds.All(d => d >= 0)) return (poly, ou);
            if (ds.All(d => d <= 0)) return (inn, poly);
            for (int i = 0; i < poly.Count; i++)
            {
                int j = (i + 1) % poly.Count;
                double[] a = poly[i], b = poly[j]; double da = ds[i], db = ds[j];
                if (da >= 0) inn.Add(a);
                if (da <= 0) ou.Add(a);
                if ((da < 0 && db > 0) || (da > 0 && db < 0))
                {
                    double k = da / (da - db);
                    var p = new double[a.Length];
                    for (int c = 0; c < p.Length; c++) p[c] = a[c] + k * (b[c] - a[c]);
                    inn.Add(p); ou.Add(p);
                }
            }
            return (inn, ou);
        }

        /// <summary>A flat polygon's area (its first three numbers are a place).</summary>
        private static double AreaOf(List<double[]> p)
        {
            var sum = new Vec3(0, 0, 0); var a = new Vec3(p[0][0], p[0][1], p[0][2]);
            for (int k = 1; k + 1 < p.Count; k++) sum += Vec3.Cross(new Vec3(p[k][0], p[k][1], p[k][2]) - a, new Vec3(p[k + 1][0], p[k + 1][1], p[k + 1][2]) - a);
            return sum.Length / 2;
        }
    }
}
