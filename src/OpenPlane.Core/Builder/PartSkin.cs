using System.Collections.Generic;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Builder
{
    /// <summary>
    /// A part's triangles in a tree of boxes, to ask how far two parts are from each other and whether a point lies inside one. Made for
    /// <see cref="PartChecks"/>, which asks that of every part of the plane each time it changes.
    /// </summary>
    public sealed class PartSkin
    {
        private const int Leaf = 4;
        private readonly Vec3[] _a, _b, _c;
        // The tree: node k covers the triangles _order[_from[k].._to[k]); _right[k] is its second child (the first is k + 1), 0 for a leaf.
        private readonly int[] _order;
        private readonly List<int> _from = new List<int>(), _to = new List<int>(), _right = new List<int>();
        private readonly List<Vec3> _lo = new List<Vec3>(), _hi = new List<Vec3>();

        public int Count => _a.Length;
        public Vec3 Lo => _lo.Count > 0 ? _lo[0] : Vec3.Zero;
        public Vec3 Hi => _hi.Count > 0 ? _hi[0] : Vec3.Zero;
        public double Across => (Hi - Lo).Length;
        /// <summary>How much skin it has (m²).</summary>
        public double Area { get; }

        public PartSkin(IReadOnlyList<(IReadOnlyList<float> v, IReadOnlyList<int> t)> meshes)
        {
            int n = 0; foreach (var (_, t) in meshes) n += t.Count / 3;
            _a = new Vec3[n]; _b = new Vec3[n]; _c = new Vec3[n]; _order = new int[n];
            int at = 0; double area = 0;
            foreach (var (v, t) in meshes)
                for (int i = 0; i + 2 < t.Count; i += 3, at++)
                {
                    Vec3 P(int k) => new Vec3(v[k * 3], v[k * 3 + 1], v[k * 3 + 2]);
                    _a[at] = P(t[i]); _b[at] = P(t[i + 1]); _c[at] = P(t[i + 2]); _order[at] = at;
                    area += Vec3.Cross(_b[at] - _a[at], _c[at] - _a[at]).Length / 2;
                }
            Area = area;
            if (n > 0) Split(0, n);
        }

        public static PartSkin Of(IReadOnlyList<float> v, IReadOnlyList<int> t) => new PartSkin(new[] { (v, t) });

        /// <summary>A bar with four sides from one point to another: a leg, a barrel, or (with both ends the same) a small block.</summary>
        public static PartSkin Bar(Vec3 from, Vec3 to, double half)
        {
            var d = (to - from).Normalized; if (d.Length < 0.5) { d = Vec3.Forward; from -= d * half; to += d * half; }
            var x = Vec3.Cross(d, System.Math.Abs(d.Y) < 0.9 ? Vec3.Up : Vec3.Forward).Normalized * half; var y = Vec3.Cross(d, x).Normalized * half;
            var v = new List<float>();
            foreach (var end in new[] { from, to }) foreach (var c in new[] { x + y, y - x, -x - y, x - y }) { var p = end + c; v.Add((float)p.X); v.Add((float)p.Y); v.Add((float)p.Z); }
            return Of(v, new[] { 0, 1, 5, 0, 5, 4, 1, 2, 6, 1, 6, 5, 2, 3, 7, 2, 7, 6, 3, 0, 4, 3, 4, 7, 0, 2, 1, 0, 3, 2, 4, 5, 6, 4, 6, 7 });
        }

        /// <summary>The same skin with every corner put somewhere else.</summary>
        public PartSkin Moved(System.Func<Vec3, Vec3> place)
        {
            var v = new float[Count * 9]; var t = new int[Count * 3];
            for (int i = 0; i < Count; i++)
                for (int k = 0; k < 3; k++)
                {
                    var p = place(k == 0 ? _a[i] : k == 1 ? _b[i] : _c[i]); int at = i * 9 + k * 3;
                    v[at] = (float)p.X; v[at + 1] = (float)p.Y; v[at + 2] = (float)p.Z; t[i * 3 + k] = i * 3 + k;
                }
            return Of(v, t);
        }

        private int Split(int from, int to)
        {
            int me = _from.Count;
            Vec3 lo = new Vec3(double.MaxValue, double.MaxValue, double.MaxValue), hi = -lo, low = lo, high = hi;
            for (int i = from; i < to; i++)
            {
                int t = _order[i]; var m = Mid(t);
                lo = Vec3.Min(lo, Vec3.Min(_a[t], Vec3.Min(_b[t], _c[t]))); hi = Vec3.Max(hi, Vec3.Max(_a[t], Vec3.Max(_b[t], _c[t])));
                low = Vec3.Min(low, m); high = Vec3.Max(high, m);
            }
            _from.Add(from); _to.Add(to); _right.Add(0); _lo.Add(lo); _hi.Add(hi);
            if (to - from <= Leaf) return me;
            var size = high - low; int axis = size.X >= size.Y && size.X >= size.Z ? 0 : size.Y >= size.Z ? 1 : 2;
            double cut = axis == 0 ? (low.X + high.X) / 2 : axis == 1 ? (low.Y + high.Y) / 2 : (low.Z + high.Z) / 2; int at = from;
            for (int i = from; i < to; i++)
            {
                var m = Mid(_order[i]);
                if ((axis == 0 ? m.X : axis == 1 ? m.Y : m.Z) < cut) { int s = _order[i]; _order[i] = _order[at]; _order[at++] = s; }
            }
            if (at == from || at == to) at = (from + to) / 2;        // (all in one place: halve them as they come)
            Split(from, at); int right = Split(at, to); _right[me] = right;
            return me;
        }

        private Vec3 Mid(int t) => (_a[t] + _b[t] + _c[t]) / 3;

        /// <summary>Up to about <paramref name="most"/> points spread over its triangles: their middles.</summary>
        public List<Vec3> Points(int most)
        {
            var list = new List<Vec3>(); int step = System.Math.Max(1, Count / System.Math.Max(1, most));
            for (int i = 0; i < Count; i += step) list.Add(Mid(_order[i]));
            return list;
        }

        // ---------------------------------------------------------------- how far apart

        /// <summary>How far two boxes are from each other.</summary>
        private static double Apart(Vec3 alo, Vec3 ahi, Vec3 blo, Vec3 bhi)
        {
            double x = System.Math.Max(0, System.Math.Max(alo.X - bhi.X, blo.X - ahi.X)), y = System.Math.Max(0, System.Math.Max(alo.Y - bhi.Y, blo.Y - ahi.Y)), z = System.Math.Max(0, System.Math.Max(alo.Z - bhi.Z, blo.Z - ahi.Z));
            return System.Math.Sqrt(x * x + y * y + z * z);
        }

        public double BoxApart(PartSkin o) => Apart(Lo, Hi, o.Lo, o.Hi);

        /// <summary>
        /// The smallest distance between the two skins when it is under <paramref name="within"/>, with the two points, else infinity. 0 where they cut
        /// each other. It stops looking once it found one of at most <paramref name="enough"/>.
        /// </summary>
        public double To(PartSkin o, double within, double enough, out Vec3 mine, out Vec3 theirs)
        {
            double best = within; Vec3 p = Vec3.Zero, q = Vec3.Zero; bool found = false; mine = p; theirs = q;
            if (Count == 0 || o.Count == 0) return double.PositiveInfinity;
            var stack = new Stack<(int, int)>(); stack.Push((0, 0));
            while (stack.Count > 0 && !(found && best <= enough))
            {
                var (i, k) = stack.Pop();
                if (Apart(_lo[i], _hi[i], o._lo[k], o._hi[k]) >= best) continue;
                bool iLeaf = _right[i] == 0, kLeaf = o._right[k] == 0;
                if (iLeaf && kLeaf)
                {
                    for (int a = _from[i]; a < _to[i]; a++)
                        for (int b = o._from[k]; b < o._to[k]; b++)
                        {
                            double d = Triangles(this, _order[a], o, o._order[b], out var x, out var y);
                            if (d < best) { best = d; p = x; q = y; found = true; }
                        }
                    continue;
                }
                // The bigger box is opened first, and of its halves the nearer one is looked at first.
                if (!iLeaf && (kLeaf || (_hi[i] - _lo[i]).LengthSquared >= (o._hi[k] - o._lo[k]).LengthSquared))
                {
                    int l = i + 1, r = _right[i]; bool near = Apart(_lo[l], _hi[l], o._lo[k], o._hi[k]) <= Apart(_lo[r], _hi[r], o._lo[k], o._hi[k]);
                    stack.Push((near ? r : l, k)); stack.Push((near ? l : r, k));
                }
                else
                {
                    int l = k + 1, r = o._right[k]; bool near = Apart(_lo[i], _hi[i], o._lo[l], o._hi[l]) <= Apart(_lo[i], _hi[i], o._lo[r], o._hi[r]);
                    stack.Push((i, near ? r : l)); stack.Push((i, near ? l : r));
                }
            }
            mine = p; theirs = q;
            return found ? best : double.PositiveInfinity;
        }

        /// <summary>How far a point is from the skin when that is under <paramref name="within"/>, and the nearest place on it; else infinity.</summary>
        public double To(Vec3 p, double within, out Vec3 nearest)
        {
            double best = within; nearest = p; bool found = false; if (Count == 0) return double.PositiveInfinity;
            var stack = new Stack<int>(); stack.Push(0);
            while (stack.Count > 0)
            {
                int i = stack.Pop(); if (Apart(_lo[i], _hi[i], p, p) >= best) continue;
                if (_right[i] == 0)
                {
                    for (int a = _from[i]; a < _to[i]; a++)
                    {
                        int t = _order[a]; var q = Nearest(p, _a[t], _b[t], _c[t]); double d = (q - p).Length;
                        if (d < best) { best = d; nearest = q; found = true; }
                    }
                    continue;
                }
                int l = i + 1, r = _right[i]; bool near = Apart(_lo[l], _hi[l], p, p) <= Apart(_lo[r], _hi[r], p, p);
                stack.Push(near ? r : l); stack.Push(near ? l : r);
            }
            return found ? best : double.PositiveInfinity;
        }

        private static double Triangles(PartSkin s, int i, PartSkin o, int k, out Vec3 p, out Vec3 q)
        {
            Vec3 a0 = s._a[i], a1 = s._b[i], a2 = s._c[i], b0 = o._a[k], b1 = o._b[k], b2 = o._c[k];
            if (Cuts(a0, a1, b0, b1, b2, out p) || Cuts(a1, a2, b0, b1, b2, out p) || Cuts(a2, a0, b0, b1, b2, out p)
                || Cuts(b0, b1, a0, a1, a2, out p) || Cuts(b1, b2, a0, a1, a2, out p) || Cuts(b2, b0, a0, a1, a2, out p)) { q = p; return 0; }
            double best = double.MaxValue; Vec3 bp = a0, bq = b0;
            void Say(Vec3 x, Vec3 y) { double d = (x - y).LengthSquared; if (d < best) { best = d; bp = x; bq = y; } }
            Say(a0, Nearest(a0, b0, b1, b2)); Say(a1, Nearest(a1, b0, b1, b2)); Say(a2, Nearest(a2, b0, b1, b2));
            Say(Nearest(b0, a0, a1, a2), b0); Say(Nearest(b1, a0, a1, a2), b1); Say(Nearest(b2, a0, a1, a2), b2);
            for (int m = 0; m < 3; m++)
                for (int n = 0; n < 3; n++)
                {
                    Edges(m == 0 ? a0 : m == 1 ? a1 : a2, m == 0 ? a1 : m == 1 ? a2 : a0, n == 0 ? b0 : n == 1 ? b1 : b2, n == 0 ? b1 : n == 1 ? b2 : b0, out var x, out var y);
                    Say(x, y);
                }
            p = bp; q = bq;
            return System.Math.Sqrt(best);
        }

        /// <summary>Whether the line from p to q goes through the triangle.</summary>
        private static bool Cuts(Vec3 p, Vec3 q, Vec3 a, Vec3 b, Vec3 c, out Vec3 at)
        {
            at = p; var d = q - p; var e1 = b - a; var e2 = c - a; var h = Vec3.Cross(d, e2); double det = Vec3.Dot(e1, h);
            if (System.Math.Abs(det) < 1e-14) return false;
            var s = p - a; double u = Vec3.Dot(s, h) / det; if (u < 0 || u > 1) return false;
            var r = Vec3.Cross(s, e1); double v = Vec3.Dot(d, r) / det; if (v < 0 || u + v > 1) return false;
            double t = Vec3.Dot(e2, r) / det; if (t < 0 || t > 1) return false;
            at = p + d * t; return true;
        }

        private static Vec3 Nearest(Vec3 p, Vec3 a, Vec3 b, Vec3 c)
        {
            Vec3 ab = b - a, ac = c - a, ap = p - a;
            double d1 = Vec3.Dot(ab, ap), d2 = Vec3.Dot(ac, ap); if (d1 <= 0 && d2 <= 0) return a;
            var bp = p - b; double d3 = Vec3.Dot(ab, bp), d4 = Vec3.Dot(ac, bp); if (d3 >= 0 && d4 <= d3) return b;
            double vc = d1 * d4 - d3 * d2; if (vc <= 0 && d1 >= 0 && d3 <= 0) return d1 - d3 > 1e-18 ? a + ab * (d1 / (d1 - d3)) : a;
            var cp = p - c; double d5 = Vec3.Dot(ab, cp), d6 = Vec3.Dot(ac, cp); if (d6 >= 0 && d5 <= d6) return c;
            double vb = d5 * d2 - d1 * d6; if (vb <= 0 && d2 >= 0 && d6 <= 0) return d2 - d6 > 1e-18 ? a + ac * (d2 / (d2 - d6)) : a;
            double va = d3 * d6 - d5 * d4; if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0) { double s = d4 - d3 + d5 - d6; return s > 1e-18 ? b + (c - b) * ((d4 - d3) / s) : b; }
            double sum = va + vb + vc; return sum > 1e-24 ? a + ab * (vb / sum) + ac * (vc / sum) : a;
        }

        private static void Edges(Vec3 p1, Vec3 q1, Vec3 p2, Vec3 q2, out Vec3 x, out Vec3 y)
        {
            Vec3 d1 = q1 - p1, d2 = q2 - p2, r = p1 - p2; double a = d1.LengthSquared, e = d2.LengthSquared, f = Vec3.Dot(d2, r), s, t;
            static double In(double v) => v < 0 ? 0 : v > 1 ? 1 : v;
            if (a < 1e-18 && e < 1e-18) { x = p1; y = p2; return; }
            if (a < 1e-18) { s = 0; t = In(f / e); }
            else
            {
                double c = Vec3.Dot(d1, r);
                if (e < 1e-18) { t = 0; s = In(-c / a); }
                else
                {
                    double b = Vec3.Dot(d1, d2), den = a * e - b * b; s = den > 1e-18 ? In((b * f - c * e) / den) : 0; t = (b * s + f) / e;
                    if (t < 0) { t = 0; s = In(-c / a); } else if (t > 1) { t = 1; s = In((b - c) / a); }
                }
            }
            x = p1 + d1 * s; y = p2 + d2 * t;
        }

        // ---------------------------------------------------------------- inside or outside

        private static readonly Vec3[] Ways =
        {
            new Vec3(0.131, 0.987, 0.094).Normalized, new Vec3(-0.213, -0.961, 0.176).Normalized, new Vec3(0.954, 0.167, -0.249).Normalized,
            new Vec3(-0.938, 0.229, 0.260).Normalized, new Vec3(0.187, 0.313, 0.931).Normalized,
        };

        /// <summary>Whether a point lies inside: most of five lines drawn from it leave the skin once more than they enter it.</summary>
        public bool Holds(Vec3 p)
        {
            if (Count == 0 || p.X < Lo.X || p.Y < Lo.Y || p.Z < Lo.Z || p.X > Hi.X || p.Y > Hi.Y || p.Z > Hi.Z) return false;
            int yes = 0; foreach (var w in Ways) if (Out(p, w) > 0) yes++;
            return yes * 2 > Ways.Length;
        }

        /// <summary>How often a line from a point leaves the skin, less how often it enters it.</summary>
        private int Out(Vec3 p, Vec3 way)
        {
            int sum = 0; var stack = new Stack<int>(); stack.Push(0);
            while (stack.Count > 0)
            {
                int i = stack.Pop(); if (!Meets(p, way, _lo[i], _hi[i])) continue;
                if (_right[i] != 0) { stack.Push(_right[i]); stack.Push(i + 1); continue; }
                for (int k = _from[i]; k < _to[i]; k++) if (Hit(p, way, _order[k], out bool leaves, out _)) sum += leaves ? 1 : -1;
            }
            return sum;
        }

        /// <summary>How far along a line from a point the skin is met first; infinity when it isn't.</summary>
        public double Ahead(Vec3 p, Vec3 way)
        {
            double best = double.PositiveInfinity; if (Count == 0) return best; way = way.Normalized; var stack = new Stack<int>(); stack.Push(0);
            while (stack.Count > 0)
            {
                int i = stack.Pop(); if (!Meets(p, way, _lo[i], _hi[i])) continue;
                if (_right[i] != 0) { stack.Push(_right[i]); stack.Push(i + 1); continue; }
                for (int k = _from[i]; k < _to[i]; k++) if (Hit(p, way, _order[k], out _, out double t) && t < best) best = t;
            }
            return best;
        }

        private bool Hit(Vec3 p, Vec3 way, int k, out bool leaves, out double t)
        {
            leaves = false; t = 0; var e1 = _b[k] - _a[k]; var e2 = _c[k] - _a[k]; var h = Vec3.Cross(way, e2); double det = Vec3.Dot(e1, h);
            if (System.Math.Abs(det) < 1e-16) return false;
            var s = p - _a[k]; double u = Vec3.Dot(s, h) / det; if (u < 0 || u > 1) return false;
            var r = Vec3.Cross(s, e1); double v = Vec3.Dot(way, r) / det; if (v < 0 || u + v > 1) return false;
            leaves = Vec3.Dot(Vec3.Cross(e1, e2), way) > 0;
            return (t = Vec3.Dot(e2, r) / det) > 1e-9;
        }

        private static bool Meets(Vec3 p, Vec3 w, Vec3 lo, Vec3 hi)
        {
            double near = 0, far = double.MaxValue;
            static bool Slab(double p, double w, double lo, double hi, ref double near, ref double far)
            {
                if (System.Math.Abs(w) < 1e-12) return p >= lo && p <= hi;
                double a = (lo - p) / w, b = (hi - p) / w; if (a > b) { double s = a; a = b; b = s; }
                if (a > near) near = a; if (b < far) far = b; return near <= far;
            }
            return Slab(p.X, w.X, lo.X, hi.X, ref near, ref far) && Slab(p.Y, w.Y, lo.Y, hi.Y, ref near, ref far) && Slab(p.Z, w.Z, lo.Z, hi.Z, ref near, ref far);
        }
    }
}
