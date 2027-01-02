using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Builder
{
    /// <summary>
    /// Cuts the model a wing wears into the pieces that move with it: along x = 0 between the two sides, where the wing folds, and
    /// around every control surface. The cuts are closed, a control surface's front with a round nose about its hinge, so nobody
    /// looks into a hollow wing when it moves. The model may be open or untidy; nothing here needs a closed shape.
    /// </summary>
    public static class ModelCut
    {
        /// <summary>A mesh reaching at least this far over the centre line belongs to both sides (m).</summary>
        public const double BothSides = 0.05;
        /// <summary>A surface ending this close to the tip or root takes all there is beyond it (share of the span).</summary>
        private const double AtEnd = 0.01;

        /// <summary>One wing panel of the design with the place it has in the design's list.</summary>
        public readonly struct Panel
        {
            public readonly int Index; public readonly WingPanel Wing;
            public Panel(int index, WingPanel wing) { Index = index; Wing = wing; }
        }

        /// <summary>
        /// The pieces of one mesh on the wing's panels: <paramref name="right"/> (and <paramref name="left"/>, empty for a wing on one
        /// side), root to tip. With <paramref name="surface"/> the mesh is that control surface by itself and isn't cut around the
        /// others; else it is cut around every moving surface but those in <paramref name="own"/>, which have a model of their own.
        /// </summary>
        public static List<MeshData> Wing(MeshData mesh, IList<Panel> right, IList<Panel> left, string? surface = null, ISet<string>? own = null)
        {
            var made = new List<MeshData>();
            var cloth = new Cloth(mesh);
            var all = cloth.Start(mesh);
            if (left.Count == 0) OnSide(cloth, all, right);
            else
            {
                var (lo, hi) = cloth.Across(all);
                if (lo < -BothSides && hi > BothSides)
                {
                    var (l, r, _) = cloth.Split(all, Vec3.Zero, Vec3.Right);
                    OnSide(cloth, r, right); OnSide(cloth, l, left);
                }
                else OnSide(cloth, all, lo + hi >= 0 ? right : left);
            }
            return made;

            void OnSide(Cloth c, List<Tri> tris, IList<Panel> panels)
            {
                for (int i = 0; i < panels.Count && tris.Count > 0; i++)
                {
                    var here = tris;
                    if (i + 1 < panels.Count)
                    {
                        // Where the next length begins: it folds or tilts there.
                        var next = panels[i + 1].Wing; var a = V(next.RootLeading); var back = (V(next.RootTrailing) - a).Normalized; var up = Up(next);
                        var out0 = Towards(Vec3.Cross(back, up), V(next.TipLeading) - a);
                        var (inner, outer, cut) = c.Split(tris, a, out0);
                        c.Close(inner, cut, a, back, up, out0, double.NegativeInfinity, double.PositiveInfinity, false);
                        c.Close(outer, cut, a, back, up, out0 * -1, double.NegativeInfinity, double.PositiveInfinity, false);
                        here = inner; tris = outer;
                    }
                    OnPanel(c, here, panels[i]);
                }
            }

            void OnPanel(Cloth c, List<Tri> tris, Panel p)
            {
                var w = p.Wing;
                bool whole = w.Inputs != null && w.Inputs.Count > 0;
                var moving = Enumerable.Range(0, w.Surfaces.Count).Where(i => !whole && Moves(w.Surfaces[i])).ToList();
                if (surface != null)
                {
                    int at = Enumerable.Range(0, w.Surfaces.Count).Cast<int?>().FirstOrDefault(i => w.Surfaces[i!.Value].ItemId == surface) ?? -1;
                    Take(c, tris, p.Index, moving.Contains(at) ? at : (int?)null);
                    return;
                }
                foreach (int si in moving)
                {
                    var s = w.Surfaces[si];
                    if (s.ItemId != null && own != null && own.Contains(s.ItemId)) continue;
                    var (piece, rest) = Around(c, tris, w, s);
                    if (piece.Count == 0) continue;
                    Take(c, piece, p.Index, si);
                    tris = rest;
                }
                Take(c, tris, p.Index, null);
            }

            void Take(Cloth c, List<Tri> tris, int wing, int? si)
            {
                if (tris.Count == 0) return;
                var m = c.Made(tris, mesh);
                m.Role = MeshData.Cover; m.Covers = new CoverDef { Wing = wing, Surface = si };
                made.Add(m);
            }
        }

        public static bool Moves(SurfaceDef s) => s.Role != "fixed" && s.Inputs != null && s.Inputs.Count > 0;

        /// <summary>The part of the model behind a surface's hinge and between its ends, and what is left; both closed at the cuts.</summary>
        private static (List<Tri> piece, List<Tri> rest) Around(Cloth c, List<Tri> tris, WingPanel w, SurfaceDef s)
        {
            bool lead = s.Edge == "leading";
            Vec3 a = V(lead ? s.RootTrailing : s.RootLeading), b = V(lead ? s.TipTrailing : s.TipLeading);
            Vec3 fa = V(lead ? s.RootLeading : s.RootTrailing), fb = V(lead ? s.TipLeading : s.TipTrailing);
            var up = Up(w); var along = b - a; double len = along.Length;
            if (len < 1e-3) return (new List<Tri>(), tris);
            along = along / len;
            var into = Towards(Vec3.Cross(along, up), (fa + fb - a - b) / 2);
            if (into.LengthSquared < 0.5) return (new List<Tri>(), tris);
            up = Vec3.Cross(along, into).Normalized; if (Vec3.Dot(up, Up(w)) < 0) up = up * -1;

            var (front, back, hinge) = c.Split(tris, a, into);
            if (back.Count == 0) return (back, tris);
            var rest = front;
            // The ends, unless the surface runs out to the wing's own end.
            double span = (V(w.TipLeading) - V(w.RootLeading)).Length;
            double At(double[] q, Vec3 from) => System.Math.Abs(Vec3.Dot(V(q) - from, along));
            bool atRoot = At(w.RootTrailing, a) < AtEnd * span || At(w.RootLeading, a) < AtEnd * span && lead;
            bool atTip = At(w.TipTrailing, b) < AtEnd * span || At(w.TipLeading, b) < AtEnd * span && lead;
            var ends = new List<(Vec3 at, Vec3 chord, Vec3 inside, List<Seg> cut)>();
            foreach (var (at, free, skip, inward) in new[] { (a, fa, atRoot, along), (b, fb, atTip, along * -1) })
            {
                if (skip || (free - at).Length < 1e-4) continue;
                var chord = (free - at).Normalized;
                var inside = Towards(Vec3.Cross(chord, up), inward);
                var (off, on, cut) = c.Split(back, at, inside);
                rest.AddRange(off); back = on;
                ends.Add((at, chord, inside, cut));
            }
            if (back.Count == 0) return (back, rest);
            double t0 = atRoot ? double.NegativeInfinity : 0, t1 = atTip ? double.PositiveInfinity : len;
            c.Close(back, hinge, a, along, up, into * -1, t0, t1, true);
            c.Close(rest, hinge, a, along, up, into, t0, t1, false);
            foreach (var (at, chord, inside, cut) in ends)
            {
                c.Close(back, cut, at, chord, up, inside * -1, 0, double.PositiveInfinity, false);
                c.Close(rest, cut, at, chord, up, inside, 0, double.PositiveInfinity, false);
            }
            return (back, rest);
        }

        private static Vec3 V(double[] p) => Vec3.FromArray(p);
        private static Vec3 Up(WingPanel w) { var u = V(w.Up); return u.LengthSquared > 1e-9 ? u.Normalized : Vec3.Up; }
        private static Vec3 Towards(Vec3 n, Vec3 to) { if (n.LengthSquared < 1e-12) return Vec3.Zero; n = n.Normalized; return Vec3.Dot(n, to) < 0 ? n * -1 : n; }

        internal struct Tri { public int A, B, C, Slot; }
        internal struct Seg { public int P, Q, Slot; }

        /// <summary>A mesh being cut: points with their places on the paint sheet and the pictures, shared by all its pieces.</summary>
        internal sealed class Cloth
        {
            private readonly List<Vec3> _p; private readonly List<float>? _uv, _pic;
            private double[] _side = new double[0]; private int[] _known = new int[0]; private int _cut;

            public Cloth(MeshData m)
            {
                int n = m.Vertices.Length / 3;
                _p = new List<Vec3>(n + n / 8);
                for (int i = 0; i < n; i++) _p.Add(new Vec3(m.Vertices[i * 3], m.Vertices[i * 3 + 1], m.Vertices[i * 3 + 2]));
                _uv = m.Uvs != null && m.Uvs.Length == n * 2 ? new List<float>(m.Uvs) : null;
                _pic = m.HasPictureUvs() ? new List<float>(m.PictureUvs!) : null;
            }

            public List<Tri> Start(MeshData m) => Enumerable.Range(0, m.Triangles.Length / 3).Select(i => new Tri
            {
                A = m.Triangles[i * 3], B = m.Triangles[i * 3 + 1], C = m.Triangles[i * 3 + 2], Slot = i < m.TriangleMaterials.Length ? m.TriangleMaterials[i] : 0,
            }).ToList();

            public (double lo, double hi) Across(List<Tri> tris)
            {
                double lo = double.MaxValue, hi = double.MinValue;
                foreach (var t in tris) foreach (int i in new[] { t.A, t.B, t.C }) { lo = System.Math.Min(lo, _p[i].X); hi = System.Math.Max(hi, _p[i].X); }
                return (lo, hi);
            }

            private int Mix(int a, int b, double t)
            {
                _p.Add(Vec3.Lerp(_p[a], _p[b], t));
                foreach (var l in new[] { _uv, _pic })
                    if (l != null)
                        for (int k = 0; k < 2; k++) l.Add(l == _uv && (l[a * 2 + k] < 0 || l[b * 2 + k] < 0) ? -1 : (float)(l[a * 2 + k] + (l[b * 2 + k] - l[a * 2 + k]) * t));
                return _p.Count - 1;
            }

            private int Copy(int like, Vec3 at)
            {
                _p.Add(at);
                foreach (var l in new[] { _uv, _pic }) if (l != null) { l.Add(l[like * 2]); l.Add(l[like * 2 + 1]); }
                return _p.Count - 1;
            }

            /// <summary>Cuts triangles along a plane: those behind it, those on the side its normal points to, and the edges of the cut.</summary>
            public (List<Tri> behind, List<Tri> ahead, List<Seg> cut) Split(List<Tri> tris, Vec3 at, Vec3 normal)
            {
                const double Near = 1e-6;
                _cut++;
                if (_side.Length < _p.Count) { Array.Resize(ref _side, _p.Count * 2); Array.Resize(ref _known, _side.Length); }
                double Side(int i)
                {
                    if (i >= _side.Length) return 0;   // (made by this cut)
                    if (_known[i] != _cut) { double d = Vec3.Dot(_p[i] - at, normal); _side[i] = System.Math.Abs(d) < Near ? 0 : d; _known[i] = _cut; }
                    return _side[i];
                }
                var behind = new List<Tri>(); var ahead = new List<Tri>(); var cut = new List<Seg>();
                var made = new Dictionary<(int, int), int>();
                int Between(int i, int j)
                {
                    var key = i < j ? (i, j) : (j, i);
                    if (!made.TryGetValue(key, out int m)) made[key] = m = Mix(key.Item1, key.Item2, Side(key.Item1) / (Side(key.Item1) - Side(key.Item2)));
                    return m;
                }
                var over = new List<int>(5); var under = new List<int>(5); var on = new List<int>(3);
                foreach (var t in tris)
                {
                    double a = Side(t.A), b = Side(t.B), c = Side(t.C);
                    if (a <= 0 && b <= 0 && c <= 0) { behind.Add(t); continue; }
                    if (a >= 0 && b >= 0 && c >= 0)
                    {
                        ahead.Add(t);
                        // An edge of the mesh right on the plane is a cut too.
                        if (a == 0 && b == 0) cut.Add(new Seg { P = t.A, Q = t.B, Slot = t.Slot });
                        else if (b == 0 && c == 0) cut.Add(new Seg { P = t.B, Q = t.C, Slot = t.Slot });
                        else if (c == 0 && a == 0) cut.Add(new Seg { P = t.C, Q = t.A, Slot = t.Slot });
                        continue;
                    }
                    over.Clear(); under.Clear(); on.Clear();
                    for (int k = 0; k < 3; k++)
                    {
                        int i = k == 0 ? t.A : k == 1 ? t.B : t.C, j = k == 0 ? t.B : k == 1 ? t.C : t.A;
                        double si = k == 0 ? a : k == 1 ? b : c, sj = k == 0 ? b : k == 1 ? c : a;
                        if (si >= 0) over.Add(i);
                        if (si <= 0) under.Add(i);
                        if (si == 0) on.Add(i);
                        if (si > 0 && sj < 0 || si < 0 && sj > 0) { int m = Between(i, j); over.Add(m); under.Add(m); on.Add(m); }
                    }
                    for (int k = 1; k + 1 < over.Count; k++) ahead.Add(new Tri { A = over[0], B = over[k], C = over[k + 1], Slot = t.Slot });
                    for (int k = 1; k + 1 < under.Count; k++) behind.Add(new Tri { A = under[0], B = under[k], C = under[k + 1], Slot = t.Slot });
                    if (on.Count == 2) cut.Add(new Seg { P = on[0], Q = on[1], Slot = t.Slot });
                }
                return (behind, ahead, cut);
            }

            /// <summary>
            /// Closes a cut between its upper and lower outline, from <paramref name="from"/> to <paramref name="to"/> along it (m from
            /// <paramref name="at"/>): flat, or as a half round towards <paramref name="face"/>, the side it is seen from.
            /// </summary>
            public void Close(List<Tri> into, List<Seg> cut, Vec3 at, Vec3 along, Vec3 up, Vec3 face, double from, double to, bool round)
            {
                if (cut.Count == 0) return;
                var segs = new (double t0, double t1, double h0, double h1, int p, int q, int slot)[cut.Count];
                double lo = double.MaxValue, hi = double.MinValue;
                for (int i = 0; i < cut.Count; i++)
                {
                    var p = _p[cut[i].P] - at; var q = _p[cut[i].Q] - at;
                    double tp = Vec3.Dot(p, along), tq = Vec3.Dot(q, along), hp = Vec3.Dot(p, up), hq = Vec3.Dot(q, up);
                    segs[i] = tp <= tq ? (tp, tq, hp, hq, cut[i].P, cut[i].Q, cut[i].Slot) : (tq, tp, hq, hp, cut[i].Q, cut[i].P, cut[i].Slot);
                    lo = System.Math.Min(lo, segs[i].t0); hi = System.Math.Max(hi, segs[i].t1);
                }
                lo = System.Math.Max(lo, from); hi = System.Math.Min(hi, to);
                if (!(hi - lo > 1e-4)) return;
                int n = System.Math.Max(8, System.Math.Min(64, (int)System.Math.Ceiling((hi - lo) / 0.06)));
                int steps = round ? 6 : 1;
                var rows = new (int[] at, int top, int under)?[n + 1];
                for (int i = 0; i <= n; i++)
                {
                    double t = lo + (hi - lo) * System.Math.Max(1e-5, System.Math.Min(1 - 1e-5, i / (double)n));
                    double most = double.MinValue, least = double.MaxValue; int a = -1, b = -1; double fa = 0, fb = 0;
                    for (int k = 0; k < segs.Length; k++)
                    {
                        if (t < segs[k].t0 || t > segs[k].t1) continue;
                        double w = segs[k].t1 - segs[k].t0; double f = w > 1e-9 ? (t - segs[k].t0) / w : 0;
                        double h = segs[k].h0 + (segs[k].h1 - segs[k].h0) * f;
                        if (h > most) { most = h; a = k; fa = f; }
                        if (h < least) { least = h; b = k; fb = f; }
                    }
                    if (a < 0 || most - least < 2e-4) continue;
                    int top = Mix(segs[a].p, segs[a].q, fa), low = Mix(segs[b].p, segs[b].q, fb);
                    var row = new int[steps + 1]; row[0] = top; row[steps] = low;
                    double r = (most - least) / 2; var mid = (_p[top] + _p[low]) / 2;
                    for (int k = 1; k < steps; k++)
                    {
                        double turn = System.Math.PI * k / steps;
                        row[k] = Copy(k * 2 <= steps ? top : low, mid + up * (r * System.Math.Cos(turn)) + face * (r * System.Math.Sin(turn)));
                    }
                    rows[i] = (row, segs[a].slot, segs[b].slot);
                }
                bool? turned = null;
                for (int i = 0; i < n; i++)
                {
                    if (!(rows[i] is { } x) || !(rows[i + 1] is { } y)) continue;
                    // The way round that faces out, from the whole strip.
                    if (turned == null)
                    {
                        var normal = Vec3.Cross(_p[y.at[0]] - _p[x.at[0]], _p[x.at[steps]] - _p[x.at[0]]);
                        turned = Vec3.Dot(normal, face) < 0;
                    }
                    for (int k = 0; k < steps; k++)
                    {
                        int slot = k * 2 < steps ? x.top : x.under;
                        void Add(int p, int q, int r) { if (turned == true) (q, r) = (r, q); into.Add(new Tri { A = p, B = q, C = r, Slot = slot }); }
                        Add(x.at[k], y.at[k], x.at[k + 1]); Add(y.at[k], y.at[k + 1], x.at[k + 1]);
                    }
                }
            }

            /// <summary>Triangles as a mesh of their own, with the materials of the one they came from.</summary>
            public MeshData Made(List<Tri> tris, MeshData like)
            {
                var place = new Dictionary<int, int>();
                var v = new List<float>(); var uv = _uv == null ? null : new List<float>(); var pic = _pic == null ? null : new List<float>();
                int Put(int i)
                {
                    if (place.TryGetValue(i, out int at)) return at;
                    place[i] = at = v.Count / 3;
                    v.Add((float)_p[i].X); v.Add((float)_p[i].Y); v.Add((float)_p[i].Z);
                    uv?.Add(_uv![i * 2]); uv?.Add(_uv![i * 2 + 1]); pic?.Add(_pic![i * 2]); pic?.Add(_pic![i * 2 + 1]);
                    return at;
                }
                var t = new int[tris.Count * 3]; var slots = new int[tris.Count];
                for (int i = 0; i < tris.Count; i++) { t[i * 3] = Put(tris[i].A); t[i * 3 + 1] = Put(tris[i].B); t[i * 3 + 2] = Put(tris[i].C); slots[i] = tris[i].Slot; }
                return new MeshData { Name = like.Name, Vertices = v.ToArray(), Triangles = t, TriangleMaterials = slots, Materials = like.Materials, Uvs = uv?.ToArray(), PictureUvs = pic?.ToArray() };
            }
        }
    }
}
