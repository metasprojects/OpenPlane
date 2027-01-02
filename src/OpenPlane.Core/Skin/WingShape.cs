using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Skin
{
    /// <summary>Triangles to draw, with their own normals and skin coordinates (metres along the surface, for panel lines and rivets).</summary>
    public sealed class SkinMesh
    {
        public readonly List<float> Positions = new List<float>();
        public readonly List<float> Normals = new List<float>();
        public readonly List<float> Uvs = new List<float>();
        public readonly List<int> Triangles = new List<int>();
        /// <summary>For each vertex of a wing piece's skin: how far along its span and back along its chord it is (0..1), and 1 on the upper side, -1 under it or <see cref="End"/> on its ends.</summary>
        public readonly List<float> Places = new List<float>();

        /// <summary>The side of the faces that close a piece: they take the colour of the edge they touch.</summary>
        public const int End = 2;

        public int Add(Vec3 p, Vec3 n, double u, double v)
        {
            Positions.Add((float)p.X); Positions.Add((float)p.Y); Positions.Add((float)p.Z);
            Normals.Add((float)n.X); Normals.Add((float)n.Y); Normals.Add((float)n.Z);
            Uvs.Add((float)u); Uvs.Add((float)v);
            Places.Add(0); Places.Add(0); Places.Add(0);
            return Positions.Count / 3 - 1;
        }

        public Vec3 P(int i) => new Vec3(Positions[i * 3], Positions[i * 3 + 1], Positions[i * 3 + 2]);
        public Vec3 N(int i) => new Vec3(Normals[i * 3], Normals[i * 3 + 1], Normals[i * 3 + 2]);

        /// <summary>A triangle, turned to face the way its corners' normals point; one without area is left out.</summary>
        public void Tri(int a, int b, int c)
        {
            var f = Vec3.Cross(P(b) - P(a), P(c) - P(a));
            if (f.LengthSquared < 1e-16) return;
            bool flip = Vec3.Dot(f, N(a) + N(b) + N(c)) < 0;
            Triangles.Add(a); Triangles.Add(flip ? c : b); Triangles.Add(flip ? b : c);
        }

        public void Quad(int a, int b, int c, int d) { Tri(a, b, c); Tri(a, c, d); }
    }

    /// <summary>
    /// The solid shape of a wing panel and its strips: one wing section (a symmetric NACA four-digit profile of the panel's
    /// thickness) from the nose of its leading strips to the end of its trailing strips, cut where the pieces meet. A moving
    /// surface gets a rounded front that turns inside the wing and a small gap around it; a free tip is rounded off.
    /// wingshape.js mirrors this exactly for the builder's preview; the tests compare the two.
    /// </summary>
    public sealed class WingShape
    {
        private readonly WingPanel _w;
        private readonly Vec3 _rl, _rt, _tl, _tt, _up, _spanDir, _rootMid;
        private readonly double _spanLen, _tc, _tcTip;
        private readonly WingSection? _section;
        private readonly bool _freeTip;
        /// <summary>Where the next panel leans another way: the direction both share at the joint, so their skins meet. Null elsewhere.</summary>
        private readonly Vec3? _rootUp, _tipUp;
        private readonly double _camber, _camberTip;
        private readonly List<(double s0, double s1, double f0, double f1)> _lead = new List<(double, double, double, double)>();
        private readonly List<(double s0, double s1, double f0, double f1)> _trail = new List<(double, double, double, double)>();
        private readonly Vec3 _uvO, _uvU, _uvV;

        /// <summary>Points closer than this to a section's nose or end count as on it.</summary>
        private const double NoseTol = 0.012, EndTol = 0.985;

        public WingShape(WingPanel w, bool freeTip, Vec3? rootUp = null, Vec3? tipUp = null)
        {
            _w = w; _rootUp = rootUp; _tipUp = tipUp;
            _rl = Vec3.FromArray(w.RootLeading); _rt = Vec3.FromArray(w.RootTrailing); _tl = Vec3.FromArray(w.TipLeading); _tt = Vec3.FromArray(w.TipTrailing);
            var up = Vec3.FromArray(w.Up);
            _up = up.LengthSquared > 1e-9 ? up.Normalized : new Vec3(0, 1, 0);
            _tc = w.ThicknessRatio > 0 ? System.Math.Max(0.02, System.Math.Min(0.3, w.ThicknessRatio)) : 0.1;
            _section = WingSection.Of(w.Section);
            _tcTip = _section?.TipThickness ?? _tc;
            _camber = _section?.Camber ?? 0; _camberTip = _section?.TipCamber ?? _camber;
            _freeTip = freeTip;
            _rootMid = (_rl + _rt) / 2;
            var span = (_tl + _tt) / 2 - _rootMid;
            var chord = (_rt - _rl) + (_tt - _tl);
            var c = chord.LengthSquared > 1e-12 ? chord.Normalized : new Vec3(0, 0, -1);
            // Along the span, square to the chord.
            var e = span - c * Vec3.Dot(span, c);
            _spanLen = e.Length;
            _spanDir = _spanLen > 1e-6 ? e / _spanLen : Vec3.Cross(_up, c).Normalized;
            if (_spanLen < 1e-6) _spanLen = 1e-6;
            foreach (var s in w.Surfaces)
            {
                bool lead = s.Edge == "leading";
                var a = Vec3.FromArray(lead ? s.RootLeading : s.RootTrailing); var b = Vec3.FromArray(lead ? s.TipLeading : s.TipTrailing);
                double s0 = SpanOf(a), s1 = SpanOf(b);
                double f0 = Beyond(a, s0, lead), f1 = Beyond(b, s1, lead);
                if (s1 < s0) (s0, s1, f0, f1) = (s1, s0, f1, f0);
                (lead ? _lead : _trail).Add((s0, s1, f0, f1));
            }
            // Skin coordinates: along the line at 40 % of the chord and square to it, in metres.
            var (o0, f0v) = Section(0); var (o1, f1v) = Section(1);
            var p0 = o0 + f0v * 0.4; var p1 = o1 + f1v * 0.4;
            _uvO = p0;
            _uvU = (p1 - p0).LengthSquared > 1e-9 ? (p1 - p0).Normalized : _spanDir;
            var v = c - _uvU * Vec3.Dot(c, _uvU);
            _uvV = v.LengthSquared > 1e-9 ? v.Normalized : c;
        }

        private double SpanOf(Vec3 p) => Vec3.Dot(p - _rootMid, _spanDir) / _spanLen;

        /// <summary>How far a strip's outer edge reaches past the panel's edge, as a share of the panel's chord there.</summary>
        private double Beyond(Vec3 p, double s, bool lead)
        {
            s = Clamp01(s);
            var l = Vec3.Lerp(_rl, _tl, s); var cv = Vec3.Lerp(_rt, _tt, s) - l;
            double pc2 = System.Math.Max(1e-8, cv.LengthSquared);
            double x = Vec3.Dot(p - l, cv) / pc2;
            return System.Math.Max(0, System.Math.Min(20, lead ? -x : x - 1));
        }

        private static double Reach(List<(double s0, double s1, double f0, double f1)> strips, double s)
        {
            double best = -1, near = 0, dist = double.MaxValue;
            foreach (var (s0, s1, f0, f1) in strips)
            {
                double t = s1 - s0 > 1e-9 ? Clamp01((s - s0) / (s1 - s0)) : 0;
                double f = f0 + (f1 - f0) * t;
                double d = s < s0 ? s0 - s : s > s1 ? s - s1 : 0;
                if (d <= 1e-4) best = System.Math.Max(best, f);
                else if (d < dist) { dist = d; near = f; }
            }
            return best >= 0 ? best : near;
        }

        /// <summary>The whole section at a place along the span: its nose and the vector from there to its end.</summary>
        private (Vec3 nose, Vec3 chord) Section(double s)
        {
            s = Clamp01(s);
            var l = Vec3.Lerp(_rl, _tl, s); var cv = Vec3.Lerp(_rt, _tt, s) - l;
            double a = Reach(_lead, s), b = Reach(_trail, s);
            return (l - cv * a, cv * (1 + a + b));
        }

        /// <summary>Where a point sits in its section: the share of the chord behind the nose, and the chord.</summary>
        private (double x, double chord) Place(Vec3 p)
        {
            var (nose, f) = Section(SpanOf(p));
            double len2 = System.Math.Max(1e-8, f.LengthSquared);
            double x = Clamp01(Vec3.Dot(p - nose, f) / len2);
            if (x < NoseTol) x = 0; else if (x > EndTol) x = 1;
            return (x, System.Math.Sqrt(len2));
        }

        /// <summary>Half the thickness of the section (as a share of its chord) for a thickness ratio of 1, closing to a point at the end.</summary>
        public static double HalfThickness(double x, bool sharp = false)
            => sharp ? 2 * x * (1 - x) : 5 * (0.2969 * System.Math.Sqrt(x) - 0.1260 * x - 0.3516 * x * x + 0.2843 * x * x * x - 0.1036 * x * x * x * x);

        private static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;

        /// <summary>Where a point lies between four corners: along the span (0 root, 1 tip) and back from the front edge (0..1); beyond that range outside them.</summary>
        public static (double t, double f) PlaceIn(Vec3 p, Vec3 rl, Vec3 rt, Vec3 tl, Vec3 tt)
        {
            double t = 0.5, f = 0.5;
            for (int i = 0; i < 12; i++)
            {
                var front = Vec3.Lerp(rl, tl, t); var back = Vec3.Lerp(rt, tt, t);
                var miss = p - (front + (back - front) * f);
                var dt = (tl - rl) * (1 - f) + (tt - rt) * f; var df = back - front;
                double a = dt.LengthSquared, b = Vec3.Dot(dt, df), c = df.LengthSquared, u = Vec3.Dot(miss, dt), v = Vec3.Dot(miss, df), det = a * c - b * b;
                if (det < 1e-14) break;
                double st = (u * c - v * b) / det, sf = (a * v - b * u) / det;
                t = System.Math.Max(-5, System.Math.Min(6, t + st)); f = System.Math.Max(-5, System.Math.Min(6, f + sf));
                if (System.Math.Abs(st) + System.Math.Abs(sf) < 1e-9) break;
            }
            return (t, f);
        }

        /// <summary>The fixed panel itself.</summary>
        public SkinMesh Panel() => Piece(_rl, _rt, _tt, _tl, false, false);

        /// <summary>One of the panel's strips; <paramref name="moving"/> for one that turns on its hinge.</summary>
        public SkinMesh Surface(SurfaceDef s, bool moving)
            => Piece(Vec3.FromArray(s.RootLeading), Vec3.FromArray(s.RootTrailing), Vec3.FromArray(s.TipTrailing), Vec3.FromArray(s.TipLeading), moving, s.Edge == "leading");

        /// <summary>A part of the wing between four corners (root leading, root trailing, tip trailing, tip leading), as thick as the wing is there.</summary>
        public SkinMesh Piece(Vec3 rl, Vec3 rt, Vec3 tt, Vec3 tl, bool moving, bool leading)
        {
            var m = new SkinMesh();
            var (_, cr) = Place((rl + rt) / 2);
            if (moving)
            {
                // A gap a few millimetres wide around the surface.
                double g = System.Math.Max(0.003, System.Math.Min(0.008, 0.004 * cr));
                double rs = ((tl + tt) / 2 - (rl + rt) / 2).Length;
                double k = rs > 1e-6 ? System.Math.Min(0.05, g / rs) : 0;
                Vec3 rl2 = Vec3.Lerp(rl, tl, k), rt2 = Vec3.Lerp(rt, tt, k), tl2 = Vec3.Lerp(tl, rl, k), tt2 = Vec3.Lerp(tt, rt, k);
                rl = rl2; rt = rt2; tl = tl2; tt = tt2;
                double kc = System.Math.Min(0.1, g / System.Math.Max(1e-6, ((rt + tt) / 2 - (rl + tl) / 2).Length));
                if (leading) { rt = Vec3.Lerp(rt, rl, kc); tt = Vec3.Lerp(tt, tl, kc); }
                else { rl = Vec3.Lerp(rl, rt, kc); tl = Vec3.Lerp(tl, tt, kc); }
            }

            // Along the span: both ends, and for the panel the ends of its strips (so it meets each of them exactly).
            var stations = new List<double> { 0, 1 };
            double sa = SpanOf((rl + rt) / 2), sb = SpanOf((tl + tt) / 2);
            if (System.Math.Abs(sb - sa) > 1e-6)
                foreach (var (s0, s1, _, _) in _lead.Concat(_trail))
                    foreach (var s in new[] { s0, s1 })
                    {
                        double t = (s - sa) / (sb - sa);
                        if (t > 0.004 && t < 0.996 && stations.All(q => System.Math.Abs(q - t) > 0.004)) stations.Add(t);
                    }
            stations.Sort();

            var (x0r, _) = Place(rl); var (x0t, _) = Place(tl); var (x1r, _) = Place(rt); var (x1t, _) = Place(tt);
            bool nose = x0r == 0 && x0t == 0, end = x1r == 1 && x1t == 1;
            // Across the chord: close together round the nose, evenly elsewhere.
            double cover = System.Math.Max(x1r - x0r, x1t - x0t);
            int n = nose ? (cover > 0.5 ? 14 : 9) : (cover > 0.5 ? 8 : 4);
            var us = Enumerable.Range(0, n + 1).Select(i => { double q = i / (double)n; return nose ? q * q * (0.35 + 0.65 * q) : q; }).ToArray();
            us[n] = 1;

            var tipOut = _spanDir;
            var rows = new List<Row>();
            foreach (var t in stations) {
                var row = MakeRow(Vec3.Lerp(rl, tl, t), Vec3.Lerp(rt, tt, t), us, moving && !leading && !nose);
                row.T = t; row.Us = us;
                rows.Add(row);
            }
            var first = rows[0]; var last = rows[rows.Count - 1];

            // The skin: over the top, and under the bottom, each row to the next.
            foreach (int side in new[] { 1, -1 })
            {
                var grid = rows.Select(r => EmitRow(m, r, side)).ToList();
                for (int r = 0; r + 1 < rows.Count; r++)
                {
                    var spanwise = rows[r + 1].Mid[0] - rows[r].Mid[0];
                    if (spanwise.LengthSquared < 1e-14) continue;
                    for (int i = 0; i + 1 < grid[r].Length; i++) m.Quad(grid[r][i], grid[r][i + 1], grid[r + 1][i + 1], grid[r + 1][i]);
                }
            }
            // The front and back faces where the piece is cut from its section (a moving surface's rounded front is in its rows).
            for (int r = 0; r + 1 < rows.Count; r++)
            {
                if (!nose && !rows[r].Rounded) Wall(m, rows[r], rows[r + 1], 0, -1);
                Wall(m, rows[r], rows[r + 1], rows[r].Mid.Length - 1, 1);
            }
            Cap(m, first, tipOut * -1, false);
            bool free = _freeTip && SpanOf((tl + tt) / 2) > 0.98;
            Cap(m, last, tipOut, free);
            return m;
        }

        /// <summary>One line across the wing: its middle line, half thickness and direction of the upper side at each point.</summary>
        private sealed class Row
        {
            public Vec3[] Mid = new Vec3[0];
            public double[] Half = new double[0];
            /// <summary>How fast the half thickness grows towards the end, per metre.</summary>
            public double[] Slope = new double[0];
            /// <summary>How fast the middle line rises towards the end, per metre (camber).</summary>
            public double[] Lean = new double[0];
            public Vec3 Up, Chord;
            public bool Rounded;
            public double T;
            public double[] Us = new double[0];
        }

        private Row MakeRow(Vec3 a, Vec3 b, double[] us, bool rounded)
        {
            var (xa, ca) = Place(a); var (xb, cb) = Place(b);
            var chord = b - a;
            double len = chord.Length;
            var c = len > 1e-9 ? chord / len : new Vec3(0, 0, -1);
            double along = Clamp01(SpanOf((a + b) / 2)); var lean = _rootUp == null && _tipUp == null ? _up : Vec3.Lerp(_rootUp ?? _up, _tipUp ?? _up, along).Normalized;
            var up = lean - c * Vec3.Dot(lean, c);
            up = up.LengthSquared > 1e-9 ? up.Normalized : _up;
            double camber = _camber + (_camberTip - _camber) * along;
            double tc = _tcTip == _tc ? _tc : _tc + (_tcTip - _tc) * along;
            bool sharp = _section?.Sharp == true;
            double Half(double u)
            {
                double x = xa + (xb - xa) * u, full = ca + (cb - ca) * u;
                double min = x <= 0 ? 0 : System.Math.Min(0.004, 0.0015 * full);
                return System.Math.Max(min, HalfThickness(x, sharp) * tc * full);
            }
            // The camber: how far the middle line stands over the chord, and how steeply it rises towards the end.
            Vec3 Rise(double u) => _section == null ? Vec3.Zero : up * (_section.Line(xa + (xb - xa) * u, camber) * (ca + (cb - ca) * u));
            double Lean(double u) => _section == null ? 0 : _section.Slope(xa + (xb - xa) * u, camber);
            var mid = new List<Vec3>(); var half = new List<double>(); var slope = new List<double>(); var rises = new List<double>();
            if (rounded)
            {
                // The rounded front: a half circle about the hinge line, turning inside the wing.
                double h0 = Half(0);
                foreach (double deg in new[] { 90.0, 65, 40, 18 })
                {
                    double r = deg * System.Math.PI / 180;
                    mid.Add(a - c * (h0 * System.Math.Sin(r)) + Rise(0));
                    rises.Add(Lean(0));
                    half.Add(h0 * System.Math.Cos(r));
                    slope.Add(deg >= 90 ? 1e6 : System.Math.Tan(r));
                }
            }
            for (int i = 0; i < us.Length; i++)
            {
                double u = us[i];
                mid.Add(Vec3.Lerp(a, b, u) + Rise(u));
                rises.Add(Lean(u));
                half.Add(Half(u));
                double x = xa + (xb - xa) * u;
                if (x <= 1e-6 && xa <= 1e-6 && !sharp) { slope.Add(1e6); continue; }
                const double d = 1e-3;
                double u0 = System.Math.Max(0, u - d), u1 = System.Math.Min(1, u + d);
                slope.Add(len > 1e-9 ? (Half(u1) - Half(u0)) / ((u1 - u0) * len) : 0);
            }
            return new Row { Mid = mid.ToArray(), Half = half.ToArray(), Slope = slope.ToArray(), Lean = rises.ToArray(), Up = up, Chord = c, Rounded = rounded };
        }

        private (double u, double v) Uv(Vec3 p, int side)
        {
            var d = p - _uvO;
            // The underside's lines sit elsewhere than the top's.
            return ((side > 0 ? 0 : 1.3) - Vec3.Dot(d, _uvV), Vec3.Dot(d, _uvU) + (side > 0 ? 0.3 : 1.9));
        }

        private int[] EmitRow(SkinMesh m, Row r, int side)
        {
            var ids = new int[r.Mid.Length];
            for (int i = 0; i < ids.Length; i++)
            {
                var p = r.Mid[i] + r.Up * (side * r.Half[i]);
                var n = (r.Up * side - r.Chord * (r.Slope[i] + side * r.Lean[i])).Normalized;
                var (u, v) = Uv(p, side);
                ids[i] = m.Add(p, n, u, v);
                Place(m, ids[i], r, i, side);
            }
            return ids;
        }

        /// <summary>Notes where a corner lies on the piece: along its span, back along its chord, and its side.</summary>
        private static void Place(SkinMesh m, int id, Row r, int i, int side)
        {
            int at = i - (r.Mid.Length - r.Us.Length), k = id * 3;
            m.Places[k] = (float)r.T; m.Places[k + 1] = at < 0 ? 0 : (float)r.Us[at]; m.Places[k + 2] = side;
        }

        /// <summary>A flat face across the thickness between two rows, at one end of them; facing forwards (-1) or back (1).</summary>
        private void Wall(SkinMesh m, Row a, Row b, int i, int facing)
        {
            if (a.Half[i] + b.Half[i] < 1e-5) return;
            var n = a.Chord * facing;
            int A(Row r, int side) { var p = r.Mid[i] + r.Up * (side * r.Half[i]); var (u, v) = Uv(p, 1); int id = m.Add(p, n, u, v); Place(m, id, r, i, SkinMesh.End); return id; }
            m.Quad(A(a, 1), A(b, 1), A(b, -1), A(a, -1));
        }

        /// <summary>Closes a piece's end: flat, or rounded off over half its thickness for a free tip.</summary>
        private void Cap(SkinMesh m, Row r, Vec3 outward, bool round)
        {
            var rings = new List<int[]>();
            foreach (double deg in round ? new[] { 0.0, 30, 60, 90 } : new[] { 0.0 })
                foreach (int side in new[] { 1, -1 })
                {
                    double a = deg * System.Math.PI / 180, sin = System.Math.Sin(a), cos = System.Math.Cos(a);
                    var ids = new int[r.Mid.Length];
                    for (int i = 0; i < ids.Length; i++)
                    {
                        var p = r.Mid[i] + r.Up * (side * r.Half[i] * cos) + outward * (r.Half[i] * sin);
                        var n = round ? (r.Up * (side * cos) - r.Chord * (System.Math.Min(4, r.Slope[i]) * cos * 0.5) + outward * System.Math.Max(0.02, sin)).Normalized : outward;
                        var (u, v) = Uv(p, side);
                        ids[i] = m.Add(p, n, u, v);
                        Place(m, ids[i], r, i, SkinMesh.End);
                    }
                    rings.Add(ids);
                }
            if (!round)
            {
                for (int i = 0; i + 1 < r.Mid.Length; i++) m.Quad(rings[0][i], rings[0][i + 1], rings[1][i + 1], rings[1][i]);
                return;
            }
            for (int k = 0; k + 2 < rings.Count; k++)
                for (int i = 0; i + 1 < r.Mid.Length; i++) m.Quad(rings[k][i], rings[k][i + 1], rings[k + 2][i + 1], rings[k + 2][i]);
        }

        /// <summary>The shape of each wing panel of a design, in order. A tip is free when no other panel carries on from it.</summary>
        public static List<WingShape> Of(AircraftDesign design)
        {
            var mids = design.Wings.Select(w => (
                root: (Vec3.FromArray(w.RootLeading) + Vec3.FromArray(w.RootTrailing)) / 2,
                tip: (Vec3.FromArray(w.TipLeading) + Vec3.FromArray(w.TipTrailing)) / 2,
                chord: (Vec3.FromArray(w.TipLeading) - Vec3.FromArray(w.TipTrailing)).Length)).ToList();
            var list = new List<WingShape>();
            for (int i = 0; i < design.Wings.Count; i++)
            {
                double near = System.Math.Max(0.08, 0.3 * mids[i].chord);
                bool joined = false;
                for (int j = 0; j < mids.Count && !joined; j++)
                    if (j != i) joined = (mids[j].root - mids[i].tip).Length < near || (mids[j].tip - mids[i].tip).Length < near;
                Vec3? rootUp = null, tipUp = null;
                for (int j = 0; j < design.Wings.Count; j++)
                {
                    if (j == i) continue;
                    if (rootUp == null) rootUp = Shared(design.Wings[j], design.Wings[i]);
                    if (tipUp == null) tipUp = Shared(design.Wings[i], design.Wings[j]);
                }
                list.Add(new WingShape(design.Wings[i], !joined, rootUp, tipUp));
            }
            return list;
        }

        /// <summary>The direction halfway between two panels that carry on from each other and lean differently; null for any others.</summary>
        private static Vec3? Shared(WingPanel inner, WingPanel outer)
        {
            bool Meet(double[] a, double[] b) => System.Math.Abs(a[0] - b[0]) < 0.002 && System.Math.Abs(a[1] - b[1]) < 0.002 && System.Math.Abs(a[2] - b[2]) < 0.002;
            if (!Meet(inner.TipLeading, outer.RootLeading) || !Meet(inner.TipTrailing, outer.RootTrailing)) return null;
            Vec3 a = Vec3.FromArray(inner.Up), b = Vec3.FromArray(outer.Up);
            if (a.LengthSquared < 1e-9 || b.LengthSquared < 1e-9) return null;
            a = a.Normalized; b = b.Normalized; double same = Vec3.Dot(a, b);
            return same > 0.999999 || same < -0.2 ? (Vec3?)null : (a + b).Normalized;
        }
    }
}
