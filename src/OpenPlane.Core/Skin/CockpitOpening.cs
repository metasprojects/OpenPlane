using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;

namespace OpenPlane.Core.Skin
{
    /// <summary>
    /// The open cockpit: the skin under the canopy cut away round the seat, and the tub built in the hole. The walls start at the
    /// skin's cut edge, step out under it as a real cockpit's do, and carry frames; a dark sill covers the edge. Worked out each
    /// time from the body, so it follows every change to the shape.
    /// </summary>
    public sealed class CockpitOpening
    {
        /// <summary>The opening seen from above (design space, metres), the floor, and the height above which the skin is left alone.</summary>
        public double X0, X1, Z0, Z1, Floor, Top;
        /// <summary>
        /// Under a canopy that ends in a point the opening narrows with the glass: ahead of <see cref="ZFront"/> by <see cref="FrontSlope"/> on each side for
        /// every metre, behind <see cref="ZRear"/> by <see cref="RearSlope"/>. Both slopes are 0 where the glass covers the corners.
        /// </summary>
        public double ZRear = double.NegativeInfinity, ZFront = double.PositiveInfinity, RearSlope, FrontSlope;
        /// <summary>Half the opening's width at a place along the plane.</summary>
        public double HalfAt(double z) => (X1 - X0) / 2 - (z > ZFront ? (z - ZFront) * FrontSlope : z < ZRear ? (ZRear - z) * RearSlope : 0);
        /// <summary>True for a place inside the opening.</summary>
        public bool Holds(double x, double y, double z) => z > Z0 && z < Z1 && y > Floor && y < Top && System.Math.Abs(x - (X0 + X1) / 2) < HalfAt(z);
        /// <summary>Half the tub's width under the sill.</summary>
        public double TubHalf;
        /// <summary>Floor, walls and frames (facing the pilot).</summary>
        public MeshData Tub = new MeshData();
        /// <summary>The sill round the opening's edge.</summary>
        public MeshData Sill = new MeshData();

        /// <summary>The lower of the two side sills at a place along the plane.</summary>
        public Func<double, double> SideSill = _ => 0;

        /// <summary>How high the skin is at a place (x, z) seen from above; null beside the body.</summary>
        public Func<double, double, double?> SkinAt = (_, _) => null;

        private const double FloorBelowEye = 0.98;

        /// <summary>The opening for a design whose cockpit is open; null when it isn't, or there is no skin under the pilot to open.</summary>
        public static CockpitOpening? Plan(AircraftDesign d, IList<MeshData> meshes)
        {
            if (d.Cockpit?.Open != true) return null;
            var eye = d.Cockpit.EyeOrDefault(); var rear = d.Cockpit.RearEye();
            double behind = rear == null ? 0 : eye[2] - rear[2];      // the second seat shares the opening
            var skin = new List<MeshData>(); var glass = new List<MeshData>();
            foreach (var m in meshes)
            {
                if (m.Role != null) continue;
                var (s, g) = Sort(d, m, eye, behind);
                if (s != null) skin.Add(s);
                if (g != null) glass.Add(g);
            }
            double ex = eye[0], ey = eye[1], ez = eye[2];
            var o = new CockpitOpening { Top = System.Math.Max(ey, rear?[1] ?? ey) - 0.02 };
            var at = HighestAt(skin, ex, ez, o.Top);
            if (at == null || at < ey - 0.95) return null;      // nothing under the pilot, or they stand on top of it
            double rim = at.Value;

            // As wide and long as the glass where it meets the skin, less a finger; without glass, a usual fighter's.
            double half = 0.36, z0 = ez - behind - 0.74, z1 = ez + 0.80;
            var cross = Crossing(glass, rim).ToList();
            // (A pilot to one side has the glass nearer on that side.)
            var sides = cross.Where(p => (System.Math.Abs(p[1] - ez) < 0.35 || System.Math.Abs(p[1] - ez + behind) < 0.35) && System.Math.Abs(p[0] - ex) < 0.9).GroupBy(p => p[0] < ex).Select(g => g.Average(p => System.Math.Abs(p[0] - ex))).ToList();
            if (sides.Count > 0) half = sides.Min() - 0.02;
            // Ahead and behind, to where the glass comes down on the skin, however that slopes.
            if (cross.Count > 0)
            {
                double End(double from, double to)
                {
                    double way = System.Math.Sign(to - from), z = from;
                    for (; (to - z) * way > 0; z += 0.02 * way)
                    {
                        double next = z + 0.06 * way;
                        var g = HighestAt(glass, ex, next, ey + 1); var l = HighestAt(skin, ex, next, o.Top);
                        if (g == null || l == null || g < l + 0.05) break;
                    }
                    return (to - z) * way < 0 ? to : z;
                }
                z1 = End(ez + 0.3, z1); z0 = End(ez - 0.3, z0);
            }
            half = System.Math.Max(0.22, System.Math.Min(0.42, half));

            // Never wider or longer than the body: a few fingers of skin stay round it.
            double Solid(double z)
            {
                double w = 0, mid = HighestAt(skin, ex, z, o.Top) ?? rim;
                for (double x = 0.05; x <= 0.60; x += 0.025)
                {
                    var l = HighestAt(skin, ex - x, z, o.Top); var r = HighestAt(skin, ex + x, z, o.Top);
                    if (l == null || r == null || System.Math.Min(l.Value, r.Value) < mid - 0.30) break;
                    w = x;
                }
                return w;
            }
            double body = new[] { ez - 0.4, ez, ez + 0.4 }.Concat(rear == null ? new double[0] : new[] { rear[2] - 0.4, rear[2] }).Select(Solid).Min();
            if (body < 0.2) return null;
            half = System.Math.Min(half, body - 0.03);
            // (Where the body tapers away under the opening's corners, the opening stops: its sides would be cut through.)
            double corner = System.Math.Max(0.1, half - 0.06);
            while (z1 > ez + 0.35 && Solid(z1 + 0.04) < corner) z1 -= 0.05;
            while (z0 < ez - behind - 0.45 && Solid(z0 - 0.04) < corner) z0 += 0.05;
            o.X0 = ex - half; o.X1 = ex + half; o.Z0 = z0; o.Z1 = z1;
            if (glass.Count > 0) o.Narrow(glass, skin, half);
            o.TubHalf = System.Math.Max(half, System.Math.Min(0.45, body - 0.03));
            var low = WeaponBay.LowestAt(skin, ex, ez, o.Top);
            o.Floor = System.Math.Max(ey - FloorBelowEye, low.HasValue && low < rim - 0.2 ? low.Value + 0.04 : double.NegativeInfinity);
            if (rim - o.Floor < 0.15) return null;
            o.SideSill = z => System.Math.Min(HighestAt(skin, ex - o.HalfAt(z), z, o.Top) ?? rim, HighestAt(skin, ex + o.HalfAt(z), z, o.Top) ?? rim);
            o.SkinAt = (x, z) => HighestAt(skin, x, z, o.Top);
            o.Build((x, z) => HighestAt(skin, x, z, o.Top) ?? rim, rear == null ? (double?)null : rear[2] + 0.55, rear == null ? 0 : rear[1] - ey);
            // A stock plane's cockpit has a floor and walls of its own.
            if (d.Cockpit.Stock?.Any() == true && d.Cockpit.Stock.Interior != false) o.Tub = new MeshData { Name = "cockpit tub" };
            return o;
        }

        /// <summary>Where the glass ends in a point, the opening's corners would lie outside it: it narrows from the last place the glass covers it whole.</summary>
        private void Narrow(List<MeshData> glass, List<MeshData> skin, double half)
        {
            double ex = (X0 + X1) / 2, middle = (Z0 + Z1) / 2;
            double Covered(double z)
            {
                double w = 0;
                for (double x = 0.04; x <= half + 1e-9; x += 0.01)
                {
                    if (new[] { ex - x, ex + x }.Any(at => HighestAt(glass, at, z, Top + 1.5) is not { } g || g < (HighestAt(skin, at, z, Top) ?? double.NegativeInfinity) - 0.03)) break;
                    w = x;
                }
                return w;
            }
            // (Glass that doesn't even cover the pilot's shoulders is no canopy to go by.)
            if (Covered(middle) < half - 0.03) return;
            (double from, double slope) End(double end)
            {
                double way = System.Math.Sign(end - middle), at = Covered(end - way * 0.01) - 0.01;
                if (at >= half - 0.03) return (way > 0 ? double.PositiveInfinity : double.NegativeInfinity, 0);
                double from = end;
                while ((from - middle) * way > 0.05 && Covered(from) < half - 0.015) from -= 0.02 * way;
                // At its end it stays wide enough to look like an opening.
                return (from, (half - System.Math.Max(0.08, at)) / System.Math.Max(0.02, System.Math.Abs(end - from)));
            }
            (ZFront, FrontSlope) = End(Z1); (ZRear, RearSlope) = End(Z0);
        }

        /// <summary>Cuts the opening out of the skin. Returns the meshes as they were when there is none.</summary>
        public static (List<MeshData> meshes, CockpitOpening? opening) Cut(AircraftDesign d, IList<MeshData> meshes)
        {
            var o = Plan(d, meshes);
            return o == null ? (meshes.ToList(), null) : (meshes.Select(m => m.Role != null || m.Motion != null ? m : o.CutOne(d, m) ?? m).ToList(), o);
        }

        /// <summary>True when the plane's own glass passes over a place (someone's head, say).</summary>
        public static bool UnderGlass(AircraftDesign d, IList<MeshData> meshes, double x, double y, double z)
        {
            var glass = new List<MeshData>();
            foreach (var m in meshes)
                if (m.Role == null && Sort(d, m, new[] { x, y, z }).glass is { } g) glass.Add(g);
            return HighestAt(glass, x, z, y + 1.5) is { } over && over > y;
        }

        private static bool IsGlass(AircraftDesign d, MeshData m, int slot)
        {
            if (m.Materials == null || slot < 0 || slot >= m.Materials.Length) return slot != 0;     // no palette: slot 1 is glass
            int i = m.Materials[slot];
            return d.Materials != null && i >= 0 && i < d.Materials.Count && d.Materials[i].Kind == MaterialDef.Glass;
        }

        /// <summary>The mesh's skin and its glass, only what is near the pilot (<paramref name="near"/>).</summary>
        private static (MeshData? skin, MeshData? glass) Sort(AircraftDesign d, MeshData m, double[] near, double behind = 0)
        {
            var s = new List<int>(); var g = new List<int>();
            bool Far(int i, int axis, double reach, double back = 0)
            {
                double a = m.Vertices[m.Triangles[i] * 3 + axis] - near[axis], b = m.Vertices[m.Triangles[i + 1] * 3 + axis] - near[axis], c = m.Vertices[m.Triangles[i + 2] * 3 + axis] - near[axis];
                return (a > reach && b > reach && c > reach) || (a < -reach - back && b < -reach - back && c < -reach - back);
            }
            for (int i = 0; i + 2 < m.Triangles.Length; i += 3)
            {
                if (Far(i, 0, 1) || Far(i, 2, 1.5, behind)) continue;
                int slot = m.TriangleMaterials != null && i / 3 < m.TriangleMaterials.Length ? m.TriangleMaterials[i / 3] : 0;
                var to = IsGlass(d, m, slot) ? g : s;
                to.Add(m.Triangles[i]); to.Add(m.Triangles[i + 1]); to.Add(m.Triangles[i + 2]);
            }
            MeshData? Of(List<int> t) => t.Count == 0 ? null : new MeshData { Vertices = m.Vertices, Triangles = t.ToArray() };
            return (Of(s), Of(g));
        }

        /// <summary>Where a mesh crosses a height: points (x, z).</summary>
        private static IEnumerable<double[]> Crossing(IList<MeshData> meshes, double y)
        {
            foreach (var m in meshes)
            {
                var v = m.Vertices; var t = m.Triangles;
                for (int i = 0; i + 2 < t.Length; i += 3)
                    for (int e = 0; e < 3; e++)
                    {
                        int a = t[i + e] * 3, b = t[i + (e + 1) % 3] * 3;
                        double ya = v[a + 1] - y, yb = v[b + 1] - y;
                        if (ya > 0 == yb > 0) continue;
                        double k = ya / (ya - yb);
                        yield return new[] { v[a] + k * (v[b] - v[a]), v[a + 2] + k * (v[b + 2] - v[a + 2]) };
                    }
            }
        }

        /// <summary>The highest skin at a place seen from above, under <paramref name="top"/>.</summary>
        public static double? HighestAt(IList<MeshData> meshes, double x, double z, double top)
        {
            double? high = null;
            foreach (var m in meshes)
            {
                var v = m.Vertices; var t = m.Triangles;
                for (int i = 0; i + 2 < t.Length; i += 3)
                {
                    int a = t[i] * 3, b = t[i + 1] * 3, c = t[i + 2] * 3;
                    double d = (v[b + 2] - v[c + 2]) * (v[a] - v[c]) + (v[c] - v[b]) * (v[a + 2] - v[c + 2]);
                    if (System.Math.Abs(d) < 1e-12) continue;
                    double wa = ((v[b + 2] - v[c + 2]) * (x - v[c]) + (v[c] - v[b]) * (z - v[c + 2])) / d;
                    double wb = ((v[c + 2] - v[a + 2]) * (x - v[c]) + (v[a] - v[c]) * (z - v[c + 2])) / d;
                    if (wa < -1e-6 || wb < -1e-6 || wa + wb > 1 + 1e-6) continue;
                    double y = wa * v[a + 1] + wb * v[b + 1] + (1 - wa - wb) * v[c + 1];
                    if (y <= top && (high == null || y > high)) high = y;
                }
            }
            return high;
        }

        /// <summary>A piece of skin split where the opening starts to narrow: each part with that place and how fast it narrows there.</summary>
        private List<(List<double[]> part, double from, double slope)> Zones(List<double[]> poly)
        {
            var zones = new List<(List<double[]>, double, double)>();
            if (poly.Count >= 3 && FrontSlope > 0) { var (behind, ahead) = WeaponBay.Split(poly, 2, ZFront); if (ahead.Count >= 3) zones.Add((ahead, ZFront, FrontSlope)); poly = behind; }
            if (poly.Count >= 3 && RearSlope > 0) { var (behind, ahead) = WeaponBay.Split(poly, 2, ZRear); if (behind.Count >= 3) zones.Add((behind, ZRear, RearSlope)); poly = ahead; }
            if (poly.Count >= 3) zones.Add((poly, 0, 0));
            return zones;
        }

        private MeshData? CutOne(AircraftDesign d, MeshData m)
        {
            var rest = new WeaponBay.Piece(m);
            bool cut = false;
            var t = m.Triangles;
            for (int i = 0; i + 2 < t.Length; i += 3)
            {
                int slot = m.TriangleMaterials != null && i / 3 < m.TriangleMaterials.Length ? m.TriangleMaterials[i / 3] : 0;
                var poly = WeaponBay.Piece.Corners(m, i);
                if (IsGlass(d, m, slot) || poly.All(p => p[0] <= X0) || poly.All(p => p[0] >= X1) || poly.All(p => p[2] <= Z0) || poly.All(p => p[2] >= Z1)
                    || poly.All(p => p[1] <= Floor) || poly.All(p => p[1] >= Top))
                { rest.Add(poly, slot); continue; }
                foreach (var (axis, at, keepAbove) in new[] { (0, X0, true), (0, X1, false), (2, Z0, true), (2, Z1, false), (1, Floor, true), (1, Top, false) })
                {
                    var (below, above) = WeaponBay.Split(poly, axis, at);
                    var gone = keepAbove ? below : above;
                    if (gone.Count >= 3) rest.Add(gone, slot);
                    poly = keepAbove ? above : below;
                    if (poly.Count < 3) break;
                }
                // Where it narrows, what lies beyond its slanted sides stays too.
                foreach (var (part, from, slope) in Zones(poly))
                {
                    var p = part;
                    foreach (double side in new[] { -1.0, 1.0 })
                    {
                        if (slope == 0 || p.Count < 3) continue;
                        // Leaned over by the slope, the slanted side is a straight one.
                        List<double[]> Lean(List<double[]> of, double by) => of.Select(q => { var r = (double[])q.Clone(); r[0] += by * side * System.Math.Abs(q[2] - from) * slope; return r; }).ToList();
                        var (low, high) = WeaponBay.Split(Lean(p, 1), 0, (X0 + X1) / 2 + side * (X1 - X0) / 2);
                        var (inside, outside) = side > 0 ? (low, high) : (high, low);
                        if (outside.Count >= 3) rest.Add(Lean(outside, -1), slot);
                        p = Lean(inside, -1);
                    }
                    if (p.Count >= 3) cut = true;
                }
            }
            return cut ? rest.ToMesh() : null;
        }

        // ------------------------------------------------------------------ the tub

        /// <param name="deckTo">The floor is raised from the back to here, by <paramref name="deck"/>, under a second seat that stands higher.</param>
        private void Build(Func<double, double, double> rim, double? deckTo = null, double deck = 0)
        {
            var v = new List<float>(); var t = new List<int>();
            void Quad(double[] a, double[] b, double[] c, double[] e, double[] towards)
            {
                double ux = b[0] - a[0], uy = b[1] - a[1], uz = b[2] - a[2], wx = c[0] - a[0], wy = c[1] - a[1], wz = c[2] - a[2];
                double n = (uy * wz - uz * wy) * towards[0] + (uz * wx - ux * wz) * towards[1] + (ux * wy - uy * wx) * towards[2];
                int at = v.Count / 3;
                foreach (var p in new[] { a, b, c, e }) { v.Add((float)p[0]); v.Add((float)p[1]); v.Add((float)p[2]); }
                t.AddRange(n > 0 ? new[] { at, at + 1, at + 2, at, at + 2, at + 3 } : new[] { at, at + 2, at + 1, at, at + 3, at + 2 });
            }
            void Block(double x0, double x1, double y0, double y1, double z0, double z1)
            {
                double[] P(int i) => new[] { (i & 1) == 0 ? x0 : x1, (i & 2) == 0 ? y0 : y1, (i & 4) == 0 ? z0 : z1 };
                Quad(P(0), P(2), P(6), P(4), new double[] { -1, 0, 0 }); Quad(P(1), P(3), P(7), P(5), new double[] { 1, 0, 0 });
                Quad(P(2), P(3), P(7), P(6), new double[] { 0, 1, 0 }); Quad(P(0), P(1), P(5), P(4), new double[] { 0, -1, 0 });
                Quad(P(0), P(1), P(3), P(2), new double[] { 0, 0, -1 }); Quad(P(4), P(5), P(7), P(6), new double[] { 0, 0, 1 });
            }
            double mid = (X0 + X1) / 2, w0 = mid - TubHalf, w1 = mid + TubHalf;
            int steps = deckTo == null ? 12 : 24;
            // The lining hangs a little under the skin's edge, then steps out to the tub's full width.
            double Ledge(double x, double z) => System.Math.Max(Floor + 0.05, rim(x, z) - 0.05);
            // (A step ends where the opening starts to narrow.)
            var along = Enumerable.Range(0, steps + 1).Select(i => Z0 + (Z1 - Z0) * i / steps).Concat(new[] { ZRear, ZFront }.Where(z => z > Z0 + 1e-6 && z < Z1 - 1e-6)).OrderBy(z => z).ToList();
            for (int i = 0; i + 1 < along.Count; i++)
            {
                double za = along[i], zb = along[i + 1];
                foreach (var (dir, w) in new[] { (1.0, w0), (-1.0, w1) })
                {
                    double a = mid - dir * HalfAt(za), b = mid - dir * HalfAt(zb), ya = Ledge(a, za), yb = Ledge(b, zb);
                    Quad(new[] { a, rim(a, za), za }, new[] { b, rim(b, zb), zb }, new[] { b, yb, zb }, new[] { a, ya, za }, new[] { dir, 0, 0 });
                    if (System.Math.Max(System.Math.Abs(w - a), System.Math.Abs(w - b)) > 0.005)
                        Quad(new[] { a, ya, za }, new[] { b, yb, zb }, new[] { w, yb - 0.02, zb }, new[] { w, ya - 0.02, za }, new double[] { 0, -1, 0 });
                    Quad(new[] { w, ya - 0.02, za }, new[] { w, yb - 0.02, zb }, new[] { w, Floor, zb }, new[] { w, Floor, za }, new[] { dir, 0, 0 });
                }
            }
            for (int i = 0; i < steps; i++)
                foreach (var (z, dir) in new[] { (Z0, 1.0), (Z1, -1.0) })
                {
                    double xa = mid - HalfAt(z) + 2 * HalfAt(z) * i / steps, xb = mid - HalfAt(z) + 2 * HalfAt(z) * (i + 1) / steps;
                    double ta = w0 + (w1 - w0) * i / steps, tb = w0 + (w1 - w0) * (i + 1) / steps;
                    double ya = Ledge(xa, z), yb = Ledge(xb, z);
                    Quad(new[] { xa, rim(xa, z), z }, new[] { xb, rim(xb, z), z }, new[] { xb, yb, z }, new[] { xa, ya, z }, new[] { 0, 0, dir });
                    Quad(new[] { ta, ya - 0.02, z }, new[] { tb, yb - 0.02, z }, new[] { tb, Floor, z }, new[] { ta, Floor, z }, new[] { 0, 0, dir });
                    Quad(new[] { xa, ya, z }, new[] { xb, yb, z }, new[] { tb, yb - 0.02, z }, new[] { ta, ya - 0.02, z }, new[] { 0, 0, dir });
                }
            Quad(new[] { w0, Floor, Z0 }, new[] { w1, Floor, Z0 }, new[] { w1, Floor, Z1 }, new[] { w0, Floor, Z1 }, new double[] { 0, 1, 0 });
            // Frames up the side walls, a stringer along them, and the floor's tread strips.
            int frames = System.Math.Max(3, (int)System.Math.Round((Z1 - Z0) / 0.26));
            for (int i = 0; i <= frames; i++)
            {
                double z = Z0 + 0.03 + (Z1 - Z0 - 0.06) * i / frames;
                foreach (var (w, s) in new[] { (w0, 1), (w1, -1) })
                    Block(System.Math.Min(w, w + s * 0.016), System.Math.Max(w, w + s * 0.016), Floor, Ledge(mid - s * HalfAt(z), z) - 0.022, z - 0.013, z + 0.013);
            }
            foreach (var (x, w, s) in new[] { (X0, w0, 1), (X1, w1, -1) })
                Block(System.Math.Min(w, w + s * 0.011), System.Math.Max(w, w + s * 0.011), Floor + 0.30, Floor + 0.325, Z0, Z1);
            if (deckTo is double to && deck > 0.02) Block(w0, w1, Floor, Floor + deck, Z0, to);
            foreach (double x in new[] { -0.12, 0.12 }) Block(mid + x - 0.05, mid + x + 0.05, Floor, Floor + 0.008, Z0 + (Z1 - Z0) * 0.45, Z1 - 0.02);
            Tub = Mesh("cockpit tub", v, t);

            // The sill: a dark strip lying over the cut edge all the way round, proud of the skin.
            v = new List<float>(); t = new List<int>();
            const double wide = 0.022, high = 0.009;
            void Strip(double xa, double za, double xb, double zb, double ox, double oz)
            {
                double ya = rim(xa, za), yb = rim(xb, zb), yao = rim(xa + ox * wide, za + oz * wide), ybo = rim(xb + ox * wide, zb + oz * wide);
                double[] a = { xa - ox * 0.006, ya + high, za - oz * 0.006 }, b = { xb - ox * 0.006, yb + high, zb - oz * 0.006 };
                double[] ao = { xa + ox * wide, yao + high * 0.7, za + oz * wide }, bo = { xb + ox * wide, ybo + high * 0.7, zb + oz * wide };
                double[] al = { a[0], ya - 0.02, a[2] }, bl = { b[0], yb - 0.02, b[2] }, aol = { ao[0], yao - 0.01, ao[2] }, bol = { bo[0], ybo - 0.01, bo[2] };
                Quad(a, b, bo, ao, new double[] { 0, 1, 0 });
                Quad(a, b, bl, al, new[] { -ox, 0, -oz });
                Quad(ao, bo, bol, aol, new[] { ox, 0, oz });
            }
            for (int i = 0; i + 1 < along.Count; i++)
            {
                double za = along[i], zb = along[i + 1], ha = HalfAt(za), hb = HalfAt(zb), l = System.Math.Sqrt((zb - za) * (zb - za) + (hb - ha) * (hb - ha));
                foreach (double s in new[] { -1.0, 1.0 }) Strip(mid + s * ha, za, mid + s * hb, zb, s * (zb - za) / l, (ha - hb) / l);
            }
            for (int i = 0; i < steps; i++)
                foreach (var (z, way) in new[] { (Z0, -1.0), (Z1, 1.0) })
                {
                    double h = HalfAt(z);
                    Strip(mid - h + 2 * h * i / steps, z, mid - h + 2 * h * (i + 1) / steps, z, 0, way);
                }
            Sill = Mesh("cockpit sill", v, t);
        }

        private static MeshData Mesh(string name, List<float> v, List<int> t) => new MeshData { Name = name, Role = MeshData.Interior, Vertices = v.ToArray(), Triangles = t.ToArray(), TriangleMaterials = new int[t.Count / 3] };
    }
}
