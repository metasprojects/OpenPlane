using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;

namespace OpenPlane.Core.Skin
{
    /// <summary>
    /// A weapons bay: the stations inside the body that sit together, the opening under them and its two doors, cut out of the
    /// belly's own skin (so the paint, panel lines and shape run over them), and the bay seen when they open.
    /// </summary>
    public sealed class WeaponBay
    {
        /// <summary>The opening seen from above (design space, metres) and the height the skin is cut below.</summary>
        public double X0, X1, Z0, Z1, Top;
        /// <summary>The design's hardpoints in it (indices).</summary>
        public readonly List<int> Stations = new List<int>();
        /// <summary>The doors' skin, a piece for each body mesh they were cut from. Empty when there is no skin under the stations.</summary>
        public readonly List<MeshData> Left = new List<MeshData>(), Right = new List<MeshData>();
        /// <summary>The bay's walls and roof, and the doors' inner faces (plain, unpainted).</summary>
        public MeshData Inside = new MeshData();
        public MeshData LeftInside = new MeshData(), RightInside = new MeshData();
        /// <summary>What the bay is fitted with: frames and the stiffeners on the doors' inner faces, a launch rail over each station, pipes along the roof.</summary>
        public MeshData Ribs = new MeshData(), LeftRibs = new MeshData(), RightRibs = new MeshData(), Rails = new MeshData(), Pipes = new MeshData();
        /// <summary>The points at the front and back of the opening (0: straight ends) and how deep they are (m), within Z0 and Z1.</summary>
        public int Teeth;
        public double Deep;
        /// <summary>The skin between the teeth. It stays on the plane; the builder, which hides all the skin over an open bay, draws it again.</summary>
        public readonly List<MeshData> Between = new List<MeshData>();
        /// <summary>The doors' hinge lines, back to front.</summary>
        public double[] LeftHingeA = new double[3], LeftHingeB = new double[3], RightHingeA = new double[3], RightHingeB = new double[3];
        public bool HasDoors => Left.Count > 0 && Right.Count > 0;
        public double MidX => (X0 + X1) / 2;

        /// <summary>How far the opening's ends are drawn in beside the middle of its teeth, and where they lie.</summary>
        private double DrawnIn(double x)
        {
            if (Teeth < 1 || !(Deep > 0) || !(X1 > X0)) return 0;
            double t = System.Math.Max(0, System.Math.Min(1, (x - X0) / (X1 - X0))) * Teeth;
            return Deep * System.Math.Abs(1 - 2 * (t - System.Math.Floor(t)));
        }
        private double BackAt(double x) => Z0 + DrawnIn(x);
        private double FrontAt(double x) => Z1 - DrawnIn(x);
        /// <summary>Where the ends turn, from side to side; between two of these places they run straight.</summary>
        private double[] Turns() => Teeth < 1 || !(Deep > 0) ? new[] { X0, X1 } : Enumerable.Range(0, 2 * Teeth + 1).Select(i => X0 + (X1 - X0) * i / (2 * Teeth)).ToArray();

        private const double StoreLengthM = 4.2, StoreHalfWidthM = 0.42, EdgeM = 0.12, StepM = 0.35;

        /// <summary>
        /// The design's bays, from its inside stations: those whose stores hang side by side (within a store's width and half a
        /// length of each other) share one. Bays never run into each other, nor past the end of the belly their stations hang in.
        /// </summary>
        public static List<WeaponBay> Plan(AircraftDesign d, IList<MeshData> meshes)
        {
            var bays = new List<WeaponBay>();
            var inside = Enumerable.Range(0, d.Hardpoints.Count).Where(i => d.Hardpoints[i].Internal).ToList();
            if (inside.Count == 0) return bays;
            var skin = meshes.Where(m => m.IsBody()).ToList();
            var (front, back) = BodySection.Ends(skin, 3);
            double length = System.Math.Min(StoreLengthM, 0.35 * System.Math.Max(0, front - back));
            if (!(length > 0.8) || double.IsInfinity(length)) length = StoreLengthM;
            var left = new List<int>(inside);
            while (left.Count > 0)
            {
                var bay = new WeaponBay();
                bay.Stations.Add(left[0]); left.RemoveAt(0);
                for (bool grew = true; grew;)
                {
                    grew = false;
                    foreach (int i in left.ToList())
                    {
                        var p = d.Hardpoints[i].Position;
                        if (!bay.Stations.Any(k => System.Math.Abs(d.Hardpoints[k].Position[0] - p[0]) <= 2 * StoreHalfWidthM + EdgeM
                                                   && System.Math.Abs(d.Hardpoints[k].Position[2] - p[2]) <= 0.6 * length)) continue;
                        bay.Stations.Add(i); left.Remove(i); grew = true;
                    }
                }
                var at = bay.Stations.Select(i => d.Hardpoints[i].Position).ToList();
                bay.X0 = at.Min(p => p[0]) - StoreHalfWidthM; bay.X1 = at.Max(p => p[0]) + StoreHalfWidthM;
                bay.Z0 = at.Min(p => p[2]) - length / 2; bay.Z1 = at.Max(p => p[2]) + length / 2;
                bay.Top = at.Max(p => p[1]) + 0.05;
                // Kept inside the body: a hand's width of skin stays round the opening.
                bay.Z0 = System.Math.Max(bay.Z0, back + 0.3); bay.Z1 = System.Math.Min(bay.Z1, front - 0.3);
                foreach (var p in at)
                {
                    var (from, to) = Belly(skin, p[0], p[2], length / 2 + 0.3);
                    bay.Z0 = System.Math.Max(bay.Z0, from + 0.3); bay.Z1 = System.Math.Min(bay.Z1, to - 0.3);
                }
                foreach (double z in new[] { bay.Z0, (bay.Z0 + bay.Z1) / 2, bay.Z1 })
                {
                    var s = BodySection.At(skin, z, 6);
                    if (!s.Any) continue;
                    bay.X0 = System.Math.Max(bay.X0, s.MinX + EdgeM); bay.X1 = System.Math.Min(bay.X1, s.MaxX - EdgeM);
                    // The skin's lower third is always the belly, wherever in the bay the station was placed.
                    bay.Top = System.Math.Max(bay.Top, s.MinY + 0.33 * (s.MaxY - s.MinY));
                }
                bays.Add(bay);
            }
            // Two openings that would run into each other stop short of the middle of what they share.
            for (int i = 0; i < bays.Count; i++)
                for (int k = i + 1; k < bays.Count; k++)
                {
                    WeaponBay a = bays[i], b = bays[k];
                    double wide = System.Math.Min(a.X1, b.X1) - System.Math.Max(a.X0, b.X0) + EdgeM, along = System.Math.Min(a.Z1, b.Z1) - System.Math.Max(a.Z0, b.Z0) + EdgeM;
                    if (wide <= 0 || along <= 0) continue;
                    if (along <= wide || a.X1 - a.X0 - wide < 0.3 || b.X1 - b.X0 - wide < 0.3)
                    {
                        var (rear, fore) = a.Z0 + a.Z1 <= b.Z0 + b.Z1 ? (a, b) : (b, a);
                        double mid = (System.Math.Min(a.Z1, b.Z1) + System.Math.Max(a.Z0, b.Z0)) / 2;
                        rear.Z1 = mid - EdgeM / 2; fore.Z0 = mid + EdgeM / 2;
                    }
                    else
                    {
                        var (left1, right1) = a.X0 + a.X1 <= b.X0 + b.X1 ? (a, b) : (b, a);
                        double mid = (System.Math.Min(a.X1, b.X1) + System.Math.Max(a.X0, b.X0)) / 2;
                        left1.X1 = mid - EdgeM / 2; right1.X0 = mid + EdgeM / 2;
                    }
                }
            if (d.BayDoors is { } ends && ends.TeethOf() > 0)
                foreach (var b in bays) { b.Teeth = ends.TeethOf(); b.Deep = System.Math.Max(0.02, System.Math.Min(ends.DeepM, 0.2 * System.Math.Max(0, b.Z1 - b.Z0))); }
            return bays;
        }

        /// <summary>How far the belly under a place runs back and forward (at most <paramref name="reach"/>) before it ends or steps up or down.</summary>
        private static (double from, double to) Belly(IList<MeshData> skin, double x, double z, double reach)
        {
            // Only the faces over that line are looked at.
            var line = new List<MeshData>();
            foreach (var m in skin)
            {
                var t = new List<int>();
                for (int i = 0; i + 2 < m.Triangles.Length; i += 3)
                {
                    float a = m.Vertices[m.Triangles[i] * 3], b = m.Vertices[m.Triangles[i + 1] * 3], c = m.Vertices[m.Triangles[i + 2] * 3];
                    if (System.Math.Min(a, System.Math.Min(b, c)) - 1e-3 <= x && System.Math.Max(a, System.Math.Max(b, c)) + 1e-3 >= x) { t.Add(m.Triangles[i]); t.Add(m.Triangles[i + 1]); t.Add(m.Triangles[i + 2]); }
                }
                if (t.Count > 0) line.Add(new MeshData { Vertices = m.Vertices, Triangles = t.ToArray() });
            }
            if (LowestAt(line, x, z, double.MaxValue) == null) return (z - reach, z + reach);     // (no skin there: nothing to go by)
            double Run(int way)
            {
                double at = LowestAt(line, x, z, double.MaxValue)!.Value, far = 0;
                for (double d = 0.1; d <= reach + 1e-6; d += 0.1)
                {
                    var y = LowestAt(line, x, z + way * d, double.MaxValue);
                    if (y == null || System.Math.Abs(y.Value - at) > StepM) return far;
                    at = y.Value; far = d;
                }
                return double.PositiveInfinity;
            }
            return (z - Run(-1), z + Run(1));
        }

        /// <summary>
        /// Cuts the bays' doors out of the skin: returns the meshes with the openings (untouched ones as they are) and the bays
        /// with their doors. A bay with too little skin under it (a flying wing's, which is all wing) gets no doors.
        /// </summary>
        public static (List<MeshData> meshes, List<WeaponBay> bays) Cut(AircraftDesign d, IList<MeshData> meshes)
        {
            var bays = Plan(d, meshes);
            var now = meshes.ToList();
            foreach (var bay in bays)
            {
                if (bay.X1 - bay.X0 < 0.3 || bay.Z1 - bay.Z0 < 0.8) continue;
                var cut = new List<MeshData>();
                double skin = 0;
                var l = new List<Piece>(); var r = new List<Piece>(); var between = new List<Piece>();
                foreach (var m in now)
                {
                    if (!m.IsBody() || m.Motion != null) { cut.Add(m); continue; }
                    var (rest, lp, rp, bp) = bay.CutOne(m);
                    cut.Add(rest ?? m);
                    if (rest == null) continue;
                    skin += lp.PlanArea + rp.PlanArea;
                    l.Add(lp); r.Add(rp); between.Add(bp);
                }
                if (skin < 0.6 * (bay.X1 - bay.X0) * (bay.Z1 - bay.Z0 - bay.Deep) || l.All(p => p.Count == 0) || r.All(p => p.Count == 0)) continue;
                double Low(double x, double z) => LowestAt(now, x, z, bay.Top) ?? bay.Top - 0.2;
                bay.LeftHingeA = new[] { bay.X0, Low(bay.X0, bay.Z0), bay.Z0 }; bay.LeftHingeB = new[] { bay.X0, Low(bay.X0, bay.Z1), bay.Z1 };
                bay.RightHingeA = new[] { bay.X1, Low(bay.X1, bay.Z0), bay.Z0 }; bay.RightHingeB = new[] { bay.X1, Low(bay.X1, bay.Z1), bay.Z1 };
                bay.Left.AddRange(l.Where(p => p.Count > 0).Select(p => p.ToMesh("bay door left")));
                bay.Right.AddRange(r.Where(p => p.Count > 0).Select(p => p.ToMesh("bay door right")));
                bay.LeftInside = InnerFace(bay.Left); bay.RightInside = InnerFace(bay.Right);
                bay.Between.AddRange(between.Where(p => p.Count > 0).Select(p => p.ToMesh()));
                bay.Inside = bay.Box(Low);
                bay.Furnish(d, Low);
                now = cut;
            }
            return (now, bays);
        }

        // ------------------------------------------------------------------ cutting

        internal sealed class Piece
        {
            private readonly MeshData _from;
            private readonly List<float> _v = new List<float>();
            private readonly List<int> _t = new List<int>(), _m = new List<int>();
            private readonly List<float>? _uv, _pictures;
            public double PlanArea;
            public Piece(MeshData from) { _from = from; _uv = HasUvs(from) ? new List<float>() : null; _pictures = from.HasPictureUvs() ? new List<float>() : null; }
            private static bool HasUvs(MeshData m) => m.Uvs != null && m.Uvs.Length == m.Vertices.Length / 3 * 2;

            /// <summary>A mesh's triangle as corners to cut: place, then its spot on the paint sheet when the mesh is painted, then the one on its materials' pictures.</summary>
            public static List<double[]> Corners(MeshData m, int i)
            {
                var poly = new List<double[]>(3); var v = m.Vertices; bool uv = HasUvs(m), pictures = m.HasPictureUvs();
                bool painted = uv && Enumerable.Range(0, 3).All(k => m.Uvs![m.Triangles[i + k] * 2] >= 0);
                for (int k = 0; k < 3; k++)
                {
                    int c = m.Triangles[i + k], a = c * 3;
                    if (pictures) { poly.Add(new double[] { v[a], v[a + 1], v[a + 2], painted ? m.Uvs![c * 2] : -1, painted ? m.Uvs![c * 2 + 1] : -1, m.PictureUvs![c * 2], m.PictureUvs![c * 2 + 1] }); continue; }
                    poly.Add(!uv ? new double[] { v[a], v[a + 1], v[a + 2] } : new double[] { v[a], v[a + 1], v[a + 2], painted ? m.Uvs![c * 2] : -1, painted ? m.Uvs![c * 2 + 1] : -1 });
                }
                return poly;
            }

            public int Count => _m.Count;

            public void Add(List<double[]> poly, int slot)
            {
                for (int k = 1; k + 1 < poly.Count; k++)
                {
                    double[] a = poly[0], b = poly[k], c = poly[k + 1];
                    double plan = 0.5 * System.Math.Abs((b[0] - a[0]) * (c[2] - a[2]) - (c[0] - a[0]) * (b[2] - a[2]));
                    foreach (var p in new[] { a, b, c }) { _t.Add(_v.Count / 3); _v.Add((float)p[0]); _v.Add((float)p[1]); _v.Add((float)p[2]); if (_uv != null) { _uv.Add((float)p[3]); _uv.Add((float)p[4]); } if (_pictures != null) { _pictures.Add((float)p[5]); _pictures.Add((float)p[6]); } }
                    _m.Add(slot);
                    PlanArea += plan;
                }
            }

            public MeshData ToMesh(string? name = null) => new MeshData
            {
                Name = name ?? _from.Name, Role = _from.Role, Materials = _from.Materials,
                Vertices = _v.ToArray(), Triangles = _t.ToArray(), TriangleMaterials = _m.ToArray(), Uvs = _uv?.ToArray(), PictureUvs = _pictures?.ToArray(),
            };
        }

        /// <summary>Splits a polygon at a plane across an axis: what lies below the value, and above.</summary>
        internal static (List<double[]> below, List<double[]> above) Split(List<double[]> poly, int axis, double at)
        {
            var lo = new List<double[]>(); var hi = new List<double[]>();
            for (int i = 0; i < poly.Count; i++)
            {
                var a = poly[i]; var b = poly[(i + 1) % poly.Count];
                double da = a[axis] - at, db = b[axis] - at;
                if (da <= 0) lo.Add(a);
                if (da >= 0) hi.Add(a);
                if ((da < 0 && db > 0) || (da > 0 && db < 0))
                {
                    double k = da / (da - db);
                    var p = new double[a.Length];
                    for (int c = 0; c < p.Length; c++) p[c] = a[c] + k * (b[c] - a[c]);
                    p[axis] = at;
                    lo.Add(p); hi.Add(p);
                }
            }
            return (lo.Count >= 3 ? lo : new List<double[]>(), hi.Count >= 3 ? hi : new List<double[]>());
        }

        /// <summary>The same along any straight line or plane: how far a corner is above it.</summary>
        private static (List<double[]> below, List<double[]> above) Split(List<double[]> poly, Func<double[], double> over)
        {
            var lo = new List<double[]>(); var hi = new List<double[]>();
            for (int i = 0; i < poly.Count; i++)
            {
                var a = poly[i]; var b = poly[(i + 1) % poly.Count];
                double da = over(a), db = over(b);
                if (da <= 0) lo.Add(a);
                if (da >= 0) hi.Add(a);
                if (!((da < 0 && db > 0) || (da > 0 && db < 0))) continue;
                double k = da / (da - db);
                var p = new double[a.Length];
                for (int c = 0; c < p.Length; c++) p[c] = a[c] + k * (b[c] - a[c]);
                lo.Add(p); hi.Add(p);
            }
            return (lo.Count >= 3 ? lo : new List<double[]>(), hi.Count >= 3 ? hi : new List<double[]>());
        }

        private (MeshData? rest, Piece left, Piece right, Piece between) CutOne(MeshData m)
        {
            var rest = new Piece(m); var l = new Piece(m); var r = new Piece(m); var between = new Piece(m);
            var turns = Turns();
            var t = m.Triangles;
            for (int i = 0; i + 2 < t.Length; i += 3)
            {
                int slot = m.TriangleMaterials != null && i / 3 < m.TriangleMaterials.Length ? m.TriangleMaterials[i / 3] : 0;
                var poly = Piece.Corners(m, i);
                if (poly.All(p => p[0] <= X0) || poly.All(p => p[0] >= X1) || poly.All(p => p[2] <= Z0) || poly.All(p => p[2] >= Z1) || poly.All(p => p[1] >= Top))
                { rest.Add(poly, slot); continue; }
                foreach (var (axis, at, keepAbove) in new[] { (0, X0, true), (0, X1, false), (2, Z0, true), (2, Z1, false), (1, Top, false) })
                {
                    var (below, above) = Split(poly, axis, at);
                    var gone = keepAbove ? below : above;
                    if (gone.Count >= 3) rest.Add(gone, slot);
                    poly = keepAbove ? above : below;
                    if (poly.Count < 3) break;
                }
                if (poly.Count < 3) continue;
                if (turns.Length > 2)
                {
                    for (int s = 0; s + 1 < turns.Length; s++)
                    {
                        // Between two turns the ends are straight, so the strip there is cut by a line at each.
                        var strip = Split(Split(poly, 0, turns[s]).above, 0, turns[s + 1]).below;
                        if (strip.Count < 3) continue;
                        var (behind, ahead) = Split(strip, p => p[2] - BackAt(p[0]));
                        var (door, before) = Split(ahead, p => p[2] - FrontAt(p[0]));
                        foreach (var stays in new[] { behind, before }) if (stays.Count >= 3) { rest.Add(stays, slot); between.Add(stays, slot); }
                        if (door.Count >= 3) (s < Teeth ? l : r).Add(door, slot);
                    }
                    continue;
                }
                var (pl, pr) = Split(poly, 0, MidX);
                if (pl.Count >= 3) l.Add(pl, slot);
                if (pr.Count >= 3) r.Add(pr, slot);
            }
            return l.Count + r.Count == 0 ? (null, l, r, between) : (rest.ToMesh(), l, r, between);
        }

        /// <summary>The lowest skin at a place seen from below, under <paramref name="top"/>.</summary>
        public static double? LowestAt(IList<MeshData> meshes, double x, double z, double top)
        {
            double? low = null;
            foreach (var m in meshes)
            {
                if (!m.IsBody()) continue;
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
                    if (y <= top && (low == null || y < low)) low = y;
                }
            }
            return low;
        }

        /// <summary>The doors' inner faces: the same skin turned round, a finger's width in.</summary>
        private static MeshData InnerFace(List<MeshData> doors)
        {
            var v = new List<float>(); var t = new List<int>();
            foreach (var m in doors)
            {
                int at = v.Count / 3;
                for (int i = 0; i < m.Vertices.Length; i += 3) { v.Add(m.Vertices[i]); v.Add(m.Vertices[i + 1] + 0.02f); v.Add(m.Vertices[i + 2]); }
                for (int i = 0; i + 2 < m.Triangles.Length; i += 3) { t.Add(at + m.Triangles[i]); t.Add(at + m.Triangles[i + 2]); t.Add(at + m.Triangles[i + 1]); }
            }
            return new MeshData { Name = "bay door inside", Vertices = v.ToArray(), Triangles = t.ToArray(), TriangleMaterials = new int[t.Count / 3] };
        }

        /// <summary>The bay itself: four walls from the skin's edge up, and a roof, all facing in.</summary>
        private MeshData Box(Func<double, double, double> low)
        {
            var box = new Fitting();
            double roof = Roof;
            const int steps = 6;
            for (int i = 0; i < steps; i++)
            {
                double z0 = BackAt(X0), z1 = FrontAt(X0), za = z0 + (z1 - z0) * i / steps, zb = z0 + (z1 - z0) * (i + 1) / steps;
                foreach (var (x, dir) in new[] { (X0, 1.0), (X1, -1.0) })
                    box.Quad(new[] { x, low(x, za), za }, new[] { x, low(x, zb), zb }, new[] { x, roof, zb }, new[] { x, roof, za }, new[] { dir, 0, 0 });
            }
            // The walls at its ends follow the teeth, and so does the roof.
            var turns = Turns(); int parts = System.Math.Max(1, (steps + turns.Length - 2) / (turns.Length - 1));
            for (int s = 0; s + 1 < turns.Length; s++)
                for (int i = 0; i < parts; i++)
                {
                    double xa = turns[s] + (turns[s + 1] - turns[s]) * i / parts, xb = turns[s] + (turns[s + 1] - turns[s]) * (i + 1) / parts;
                    foreach (var (a, b, dir) in new[] { (BackAt(xa), BackAt(xb), 1.0), (FrontAt(xa), FrontAt(xb), -1.0) })
                        box.Quad(new[] { xa, low(xa, a), a }, new[] { xb, low(xb, b), b }, new[] { xb, roof, b }, new[] { xa, roof, a }, new[] { 0, 0, dir });
                    box.Quad(new[] { xa, roof, BackAt(xa) }, new[] { xb, roof, BackAt(xb) }, new[] { xb, roof, FrontAt(xb) }, new[] { xa, roof, FrontAt(xa) }, new double[] { 0, -1, 0 });
                }
            return box.Mesh("bay");
        }

        private double Roof => Top + 0.25;

        /// <summary>Faces set down one by one, each wound so that it shows on the side it is seen from, the way the skin's outside is wound (see Faces).</summary>
        private sealed class Fitting
        {
            private readonly List<float> _v = new List<float>();
            private readonly List<int> _t = new List<int>();

            public void Quad(double[] a, double[] b, double[] c, double[] e, double[] seen)
            {
                double ux = b[0] - a[0], uy = b[1] - a[1], uz = b[2] - a[2], wx = c[0] - a[0], wy = c[1] - a[1], wz = c[2] - a[2];
                double n = (uy * wz - uz * wy) * seen[0] + (uz * wx - ux * wz) * seen[1] + (ux * wy - uy * wx) * seen[2];
                int at = _v.Count / 3;
                foreach (var p in new[] { a, b, c, e }) { _v.Add((float)p[0]); _v.Add((float)p[1]); _v.Add((float)p[2]); }
                _t.AddRange(n > 0 ? new[] { at, at + 1, at + 2, at, at + 2, at + 3 } : new[] { at, at + 2, at + 1, at, at + 3, at + 2 });
            }

            public void Block(double x0, double x1, double y0, double y1, double z0, double z1)
            {
                if (!(x1 > x0) || !(y1 > y0) || !(z1 > z0)) return;
                double[] P(int i) => new[] { (i & 1) == 0 ? x0 : x1, (i & 2) == 0 ? y0 : y1, (i & 4) == 0 ? z0 : z1 };
                Quad(P(0), P(1), P(3), P(2), new double[] { 0, 0, -1 }); Quad(P(4), P(5), P(7), P(6), new double[] { 0, 0, 1 });
                Quad(P(0), P(2), P(6), P(4), new double[] { -1, 0, 0 }); Quad(P(1), P(3), P(7), P(5), new double[] { 1, 0, 0 });
                Quad(P(0), P(1), P(5), P(4), new double[] { 0, -1, 0 }); Quad(P(2), P(3), P(7), P(6), new double[] { 0, 1, 0 });
            }

            public void Pipe(double x, double y, double r, double z0, double z1)
            {
                const int n = 8;
                for (int i = 0; i < n && z1 > z0; i++)
                {
                    double a = 2 * System.Math.PI * i / n, b = 2 * System.Math.PI * (i + 1) / n, m = (a + b) / 2;
                    double[] P(double t, double z) => new[] { x + r * System.Math.Cos(t), y + r * System.Math.Sin(t), z };
                    Quad(P(a, z0), P(b, z0), P(b, z1), P(a, z1), new[] { System.Math.Cos(m), System.Math.Sin(m), 0 });
                }
            }

            public MeshData Mesh(string name) => new MeshData { Name = name, Vertices = _v.ToArray(), Triangles = _t.ToArray(), TriangleMaterials = new int[_t.Count / 3] };
        }

        /// <summary>Fits the bay out: a frame about every 45 cm with a stiffener on each door in line with it, a stringer along each side, pipes under the roof, and a launch rail over every station.</summary>
        private void Furnish(AircraftDesign d, Func<double, double, double> low)
        {
            const double Half = 0.014, High = 0.035;
            double roof = Roof, a = BackAt(X0) + 0.06, b = FrontAt(X0) - 0.06, length = b - a;
            if (!(length > 0.3)) return;
            Fitting ribs = new Fitting(), left = new Fitting(), right = new Fitting(), rails = new Fitting(), pipes = new Fitting();
            void Stiffener(Fitting door, double x0, double x1, double z)
            {
                const int parts = 3;
                for (int i = 0; i < parts && x1 - x0 > 0.06; i++)
                {
                    double xa = x0 + (x1 - x0) * i / parts, xb = x0 + (x1 - x0) * (i + 1) / parts, ya = low(xa, z) + 0.02, yb = low(xb, z) + 0.02;
                    door.Quad(new[] { xa, ya + High, z - Half }, new[] { xb, yb + High, z - Half }, new[] { xb, yb + High, z + Half }, new[] { xa, ya + High, z + Half }, new double[] { 0, 1, 0 });
                    foreach (int s in new[] { -1, 1 })
                        door.Quad(new[] { xa, ya, z + s * Half }, new[] { xb, yb, z + s * Half }, new[] { xb, yb + High, z + s * Half }, new[] { xa, ya + High, z + s * Half }, new double[] { 0, 0, s });
                }
            }
            int n = System.Math.Max(2, System.Math.Min(10, (int)System.Math.Round(length / 0.45)));
            for (int i = 0; i < n; i++)
            {
                double z = a + length * (i + 0.5) / n;
                ribs.Block(X0, X1, roof - High, roof - 0.002, z - Half, z + Half);
                ribs.Block(X0 + 0.002, X0 + High, low(X0 + 0.02, z) + 0.07, roof - High, z - Half, z + Half);
                ribs.Block(X1 - High, X1 - 0.002, low(X1 - 0.02, z) + 0.07, roof - High, z - Half, z + Half);
                Stiffener(left, X0 + 0.05, MidX - 0.03, z); Stiffener(right, MidX + 0.03, X1 - 0.05, z);
            }
            double foot = (low(X0 + 0.02, (a + b) / 2) + roof) / 2;
            ribs.Block(X0 + 0.002, X0 + 0.022, foot - 0.014, foot + 0.014, a, b); ribs.Block(X1 - 0.022, X1 - 0.002, foot - 0.014, foot + 0.014, a, b);
            if (X1 - X0 > 0.5)
            {
                pipes.Pipe(X0 + 0.06, roof - 0.07, 0.018, a, b); pipes.Pipe(X0 + 0.055, roof - 0.115, 0.010, a, b);
                pipes.Pipe(X1 - 0.06, roof - 0.07, 0.014, a, b); pipes.Pipe(X1 - 0.055, roof - 0.108, 0.010, a, b);
            }
            foreach (int i in Stations)
            {
                // The rail a store hangs from, held off the roof by two struts.
                var p = d.Hardpoints[i].Position; double half = System.Math.Min(1.1, 0.3 * length), top = System.Math.Min(p[1] + 0.13, roof - 0.01);
                rails.Block(p[0] - 0.04, p[0] + 0.04, p[1] + 0.03, top, System.Math.Max(a, p[2] - half), System.Math.Min(b, p[2] + half));
                foreach (int s in new[] { -1, 1 }) rails.Block(p[0] - 0.025, p[0] + 0.025, top, roof, p[2] + s * 0.6 * half - 0.07, p[2] + s * 0.6 * half + 0.07);
            }
            Ribs = ribs.Mesh("bay frames"); LeftRibs = left.Mesh("bay door frames"); RightRibs = right.Mesh("bay door frames"); Rails = rails.Mesh("bay rails"); Pipes = pipes.Mesh("bay pipes");
        }

        /// <summary>The doors' outline on the belly (a closed loop of points, design space), for the builder's view.</summary>
        public List<double[]> Outline(IList<MeshData> meshes, int steps = 12)
        {
            var turns = Turns(); int parts = System.Math.Max(2, steps / (turns.Length - 1)); var list = new List<double[]>();
            if (turns.Length == 2) parts = steps;
            for (int i = 0; i + 1 < turns.Length; i++) list.AddRange(Line(meshes, parts, turns[i], BackAt(turns[i]), turns[i + 1], BackAt(turns[i + 1])));
            list.AddRange(Line(meshes, steps, X1, BackAt(X1), X1, FrontAt(X1)));
            for (int i = turns.Length - 1; i > 0; i--) list.AddRange(Line(meshes, parts, turns[i], FrontAt(turns[i]), turns[i - 1], FrontAt(turns[i - 1])));
            list.AddRange(Line(meshes, steps, X0, FrontAt(X0), X0, BackAt(X0)));
            return list;
        }

        /// <summary>The line the two doors meet on, back to front.</summary>
        public List<double[]> MiddleSeam(IList<MeshData> meshes, int steps = 12) => Line(meshes, steps, MidX, BackAt(MidX), MidX, FrontAt(MidX)).ToList();

        /// <summary>Points on the belly just under the skin's surface, from one place towards another (the end left out).</summary>
        private IEnumerable<double[]> Line(IList<MeshData> meshes, int steps, double xa, double za, double xb, double zb)
        {
            for (int i = 0; i < steps; i++)
            {
                double x = xa + (xb - xa) * i / steps, z = za + (zb - za) * i / steps;
                var y = LowestAt(meshes, x, z, Top);
                if (y.HasValue) yield return new[] { x, y.Value - 0.01, z };
            }
        }
    }
}
