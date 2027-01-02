using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Math;

namespace OpenPlane.Core.Builder
{
    /// <summary>
    /// A lighter copy of a dense mesh: edges are folded away, those that change the shape least first (measured, as Garland and
    /// Heckbert do, by how far a point ends up from the planes of the faces it stands for). Open borders, lines where the material
    /// changes and cuts in the picture hold their place, and every face keeps its material and its place on the picture.
    /// </summary>
    public static class MeshSimplifier
    {
        /// <summary>How much more a border or a seam counts than the skin.</summary>
        private const double Hold = 10;

        /// <param name="targetTriangles">Stops at this many triangles, or when nothing more can go.</param>
        /// <param name="maxErrorM">Stops when a point would end up farther than this from the faces it stands for; 0 for no limit.</param>
        public static PolyMesh Reduce(PolyMesh m, int targetTriangles, double maxErrorM = 0)
        {
            var w = new Work(m);
            if (w.Count > targetTriangles && w.Scale > 0)
            {
                double limit = maxErrorM > 0 ? maxErrorM * w.Scale * maxErrorM * w.Scale : double.MaxValue;
                for (int pass = 0; pass < 200 && w.Count > targetTriangles; pass++) if (!w.Pass(targetTriangles, limit)) break;
            }
            return w.Result();
        }

        private sealed class Work
        {
            /// <summary>Triangles left.</summary>
            public int Count;
            public readonly double Scale;
            private readonly double[] _x, _y, _z;
            private int[] _t, _slot;
            private float[]? _uv;                    // six numbers a triangle
            private readonly bool _slots;
            private readonly bool[]? _bare;          // (faces of the source without a place on the picture)
            private int[]? _face;
            private readonly double[] _q;            // ten numbers a point: the sum of its faces' planes
            private readonly Vec3 _middle;
            private int[] _first = new int[0], _ring = new int[0];
            private byte[] _kind = new byte[0];      // 0 skin all round; 1 on a border or seam; 2 where they end or meet, which stays
            private int[] _mark = new int[0]; private int _stamp;

            public Work(PolyMesh m)
            {
                int n = m.Vertices.Count;
                _x = new double[n]; _y = new double[n]; _z = new double[n]; _q = new double[n * 10];
                if (n > 0)
                {
                    var (min, max) = ShapeMesh.Bounds(m.Vertices); var size = max - min;
                    double longest = System.Math.Max(size.X, System.Math.Max(size.Y, size.Z));
                    Scale = longest > 0 && !double.IsInfinity(longest) ? 1 / longest : 0; _middle = (min + max) / 2;
                    for (int i = 0; i < n; i++) { var p = (m.Vertices[i] - _middle) * (Scale > 0 ? Scale : 1); _x[i] = p.X; _y[i] = p.Y; _z[i] = p.Z; }
                }
                Count = ShapeMesh.TriangleCount(m.Faces);
                _t = new int[Count * 3]; _slot = new int[Count]; _slots = m.FaceMaterials != null;
                if (m.FaceUvs != null) { _uv = new float[Count * 6]; _bare = m.FaceUvs.Select(u => u == null).ToArray(); if (_bare.Any(b => b)) _face = new int[Count]; }
                int at = 0;
                for (int f = 0; f < m.Faces.Count; f++)
                {
                    var c = m.Faces[f]; var uv = m.FaceUvs?[f];
                    for (int k = 1; k + 1 < c.Length; k++, at++)
                    {
                        _t[at * 3] = c[0]; _t[at * 3 + 1] = c[k]; _t[at * 3 + 2] = c[k + 1];
                        _slot[at] = m.FaceMaterials?[f] ?? 0;
                        if (_face != null) _face[at] = f;
                        if (_uv != null && uv != null)
                            for (int j = 0; j < 3; j++) { int from = (j == 0 ? 0 : j == 1 ? k : k + 1) * 2; _uv[at * 6 + j * 2] = (float)uv[from]; _uv[at * 6 + j * 2 + 1] = (float)uv[from + 1]; }
                    }
                }
                for (int t = 0; t < Count; t++)
                {
                    int a = _t[t * 3], b = _t[t * 3 + 1], c = _t[t * 3 + 2];
                    if (!Normal(a, b, c, out double nx, out double ny, out double nz)) continue;
                    double d = -(nx * _x[a] + ny * _y[a] + nz * _z[a]);
                    Plane(a, nx, ny, nz, d, 1); Plane(b, nx, ny, nz, d, 1); Plane(c, nx, ny, nz, d, 1);
                }
                Rings();
                // Borders and seams: a wall standing on each such edge.
                for (int t = 0; t < Count; t++)
                    for (int k = 0; k < 3; k++)
                    {
                        int a = _t[t * 3 + k], b = _t[t * 3 + (k + 1) % 3];
                        if (!Seam(t, a, b) || !Normal(_t[t * 3], _t[t * 3 + 1], _t[t * 3 + 2], out double nx, out double ny, out double nz)) continue;
                        double ex = _x[b] - _x[a], ey = _y[b] - _y[a], ez = _z[b] - _z[a];
                        double wx = ey * nz - ez * ny, wy = ez * nx - ex * nz, wz = ex * ny - ey * nx, l = System.Math.Sqrt(wx * wx + wy * wy + wz * wz);
                        if (l < 1e-12) continue;
                        wx /= l; wy /= l; wz /= l;
                        double d = -(wx * _x[a] + wy * _y[a] + wz * _z[a]);
                        Plane(a, wx, wy, wz, d, Hold); Plane(b, wx, wy, wz, d, Hold);
                    }
            }

            private bool Normal(int a, int b, int c, out double nx, out double ny, out double nz)
            {
                double ux = _x[b] - _x[a], uy = _y[b] - _y[a], uz = _z[b] - _z[a], vx = _x[c] - _x[a], vy = _y[c] - _y[a], vz = _z[c] - _z[a];
                nx = uy * vz - uz * vy; ny = uz * vx - ux * vz; nz = ux * vy - uy * vx;
                double l = System.Math.Sqrt(nx * nx + ny * ny + nz * nz);
                if (l < 1e-16) return false;
                nx /= l; ny /= l; nz /= l;
                return true;
            }

            private void Plane(int v, double a, double b, double c, double d, double w)
            {
                int i = v * 10;
                _q[i] += w * a * a; _q[i + 1] += w * a * b; _q[i + 2] += w * a * c; _q[i + 3] += w * a * d; _q[i + 4] += w * b * b;
                _q[i + 5] += w * b * c; _q[i + 6] += w * b * d; _q[i + 7] += w * c * c; _q[i + 8] += w * c * d; _q[i + 9] += w * d * d;
            }

            /// <summary>Which triangles stand round each point, and which points hold a border or a seam.</summary>
            private void Rings()
            {
                int n = _x.Length;
                if (_first.Length != n + 1) { _first = new int[n + 1]; _kind = new byte[n]; _mark = new int[n]; }
                else Array.Clear(_first, 0, n + 1);
                if (_ring.Length < Count * 3) _ring = new int[Count * 3];
                for (int i = 0; i < Count * 3; i++) _first[_t[i] + 1]++;
                for (int i = 0; i < n; i++) _first[i + 1] += _first[i];
                var next = new int[n]; Array.Copy(_first, next, n);
                for (int i = 0; i < Count * 3; i++) _ring[next[_t[i]]++] = i / 3;
                Array.Clear(next, 0, n);
                for (int t = 0; t < Count; t++)
                    for (int k = 0; k < 3; k++)
                    {
                        int a = _t[t * 3 + k], b = _t[t * 3 + (k + 1) % 3];
                        if (Seam(t, a, b) && First(t, a, b)) { next[a]++; next[b]++; }
                    }
                for (int i = 0; i < n; i++) _kind[i] = (byte)(next[i] == 0 ? 0 : next[i] == 2 ? 1 : 2);
            }

            private int Corner(int t, int v) => _t[t * 3] == v ? 0 : _t[t * 3 + 1] == v ? 1 : _t[t * 3 + 2] == v ? 2 : -1;

            /// <summary>Whether no triangle before this one has the edge (so each edge is counted once).</summary>
            private bool First(int t, int a, int b)
            {
                for (int i = _first[a]; i < _first[a + 1]; i++) { int o = _ring[i]; if (o < t && Corner(o, b) >= 0) return false; }
                return true;
            }

            /// <summary>Whether an edge is a border, or the material or the picture changes across it.</summary>
            private bool Seam(int t, int a, int b)
            {
                int other = -1, more = 0;
                for (int i = _first[a]; i < _first[a + 1]; i++) { int o = _ring[i]; if (o != t && Corner(o, b) >= 0) { other = o; more++; } }
                if (more != 1 || _slot[other] != _slot[t]) return true;
                return _uv != null && !(Same(t, Corner(t, a), other, Corner(other, a)) && Same(t, Corner(t, b), other, Corner(other, b)));
            }

            private bool Same(int t, int k, int o, int j)
                => System.Math.Abs(_uv![t * 6 + k * 2] - _uv[o * 6 + j * 2]) < 1e-5f && System.Math.Abs(_uv[t * 6 + k * 2 + 1] - _uv[o * 6 + j * 2 + 1]) < 1e-5f;

            private double Error(int a, int b, double x, double y, double z)
            {
                int i = a * 10, j = b * 10;
                double q0 = _q[i] + _q[j], q1 = _q[i + 1] + _q[j + 1], q2 = _q[i + 2] + _q[j + 2], q3 = _q[i + 3] + _q[j + 3], q4 = _q[i + 4] + _q[j + 4],
                       q5 = _q[i + 5] + _q[j + 5], q6 = _q[i + 6] + _q[j + 6], q7 = _q[i + 7] + _q[j + 7], q8 = _q[i + 8] + _q[j + 8], q9 = _q[i + 9] + _q[j + 9];
                return System.Math.Max(0, x * x * q0 + 2 * x * y * q1 + 2 * x * z * q2 + 2 * x * q3 + y * y * q4 + 2 * y * z * q5 + 2 * y * q6 + z * z * q7 + 2 * z * q8 + q9);
            }

            /// <summary>Where an edge folds to, and what that costs; false when it has to stay.</summary>
            private bool Fold(int t, int a, int b, out double x, out double y, out double z, out double cost)
            {
                x = _x[a]; y = _y[a]; z = _z[a]; cost = 0;
                int ka = _kind[a], kb = _kind[b];
                if (ka > 0 && kb > 0 && (ka == 2 && kb == 2 || !Seam(t, a, b))) return false;
                if (ka > kb) { cost = Error(a, b, x, y, z); return true; }
                if (kb > ka) { x = _x[b]; y = _y[b]; z = _z[b]; cost = Error(a, b, x, y, z); return true; }
                if (ka == 0)
                {
                    int i = a * 10, j = b * 10;
                    double q0 = _q[i] + _q[j], q1 = _q[i + 1] + _q[j + 1], q2 = _q[i + 2] + _q[j + 2], q3 = _q[i + 3] + _q[j + 3], q4 = _q[i + 4] + _q[j + 4],
                           q5 = _q[i + 5] + _q[j + 5], q6 = _q[i + 6] + _q[j + 6], q7 = _q[i + 7] + _q[j + 7], q8 = _q[i + 8] + _q[j + 8];
                    double c0 = q4 * q7 - q5 * q5, c1 = q2 * q5 - q1 * q7, c2 = q1 * q5 - q2 * q4, det = q0 * c0 + q1 * c1 + q2 * c2, trace = q0 + q4 + q7;
                    if (det > 1e-4 * trace * trace * trace)
                    {
                        double c4 = q0 * q7 - q2 * q2, c5 = q1 * q2 - q0 * q5, c8 = q0 * q4 - q1 * q1;
                        double px = -(c0 * q3 + c1 * q6 + c2 * q8) / det, py = -(c1 * q3 + c4 * q6 + c5 * q8) / det, pz = -(c2 * q3 + c5 * q6 + c8 * q8) / det;
                        double mx = (_x[a] + _x[b]) / 2 - px, my = (_y[a] + _y[b]) / 2 - py, mz = (_z[a] + _z[b]) / 2 - pz, ex = _x[a] - _x[b], ey = _y[a] - _y[b], ez = _z[a] - _z[b];
                        if (mx * mx + my * my + mz * mz <= ex * ex + ey * ey + ez * ez) { x = px; y = py; z = pz; cost = Error(a, b, x, y, z); return true; }
                    }
                }
                cost = Error(a, b, x, y, z);
                double at = Error(a, b, _x[b], _y[b], _z[b]);
                if (at < cost) { cost = at; x = _x[b]; y = _y[b]; z = _z[b]; }
                double hx = (_x[a] + _x[b]) / 2, hy = (_y[a] + _y[b]) / 2, hz = (_z[a] + _z[b]) / 2; at = Error(a, b, hx, hy, hz);
                if (at <= cost) { cost = at; x = hx; y = hy; z = hz; }
                return true;
            }

            /// <summary>One round: the cheapest third of the edges, each only when nothing round it has changed yet. False when nothing more goes.</summary>
            public bool Pass(int target, double limit)
            {
                int edges = 0; var keys = new double[Count * 3 / 2 + 1024]; var where = new int[keys.Length];
                for (int t = 0; t < Count; t++)
                    for (int k = 0; k < 3; k++)
                    {
                        int a = _t[t * 3 + k], b = _t[t * 3 + (k + 1) % 3];
                        if (!First(t, a, b) || !Fold(t, a, b, out _, out _, out _, out double cost) || cost > limit) continue;
                        double ex = _x[a] - _x[b], ey = _y[a] - _y[b], ez = _z[a] - _z[b];
                        if (edges == keys.Length) { Array.Resize(ref keys, edges * 2); Array.Resize(ref where, edges * 2); }
                        keys[edges] = cost + 1e-7 * (ex * ex + ey * ey + ez * ez);    // (on flat skin the short ones first)
                        where[edges++] = t * 3 + k;
                    }
                if (edges == 0) return false;
                Array.Sort(keys, where, 0, edges);
                int before = Count, upto = System.Math.Max(System.Math.Min(edges, 64), edges / 3), left = Count, tried = 0;
                var held = new bool[_x.Length]; var gone = new bool[Count];
                // (When the cheapest can't go, the dearer ones get their turn.)
                for (int e = 0; e < edges && left > target && (tried < upto || left == before); e++)
                {
                    tried++;
                    int t = where[e] / 3, k = where[e] % 3, a = _t[t * 3 + k], b = _t[t * 3 + (k + 1) % 3];
                    if (gone[t] || held[a] || held[b]) continue;
                    if (!Fold(t, a, b, out double x, out double y, out double z, out _) || !Links(a, b) || Turns(a, b, x, y, z) || Turns(b, a, x, y, z)) continue;
                    if (_uv != null) Places(a, b, x, y, z);
                    for (int side = 0; side < 2; side++)
                    {
                        int v = side == 0 ? a : b, o = side == 0 ? b : a;
                        for (int i = _first[v]; i < _first[v + 1]; i++)
                        {
                            int r = _ring[i];
                            for (int c = 0; c < 3; c++) held[_t[r * 3 + c]] = true;
                            if (Corner(r, o) >= 0) { if (!gone[r]) { gone[r] = true; left--; } }
                        }
                    }
                    for (int i = _first[b]; i < _first[b + 1]; i++) { int r = _ring[i]; if (!gone[r]) _t[r * 3 + Corner(r, b)] = a; }
                    _x[a] = x; _y[a] = y; _z[a] = z;
                    for (int q = 0; q < 10; q++) _q[a * 10 + q] += _q[b * 10 + q];
                }
                if (left == before) return false;
                int to = 0;
                for (int t = 0; t < before; t++)
                {
                    if (gone[t]) continue;
                    if (to != t)
                    {
                        for (int c = 0; c < 3; c++) _t[to * 3 + c] = _t[t * 3 + c];
                        _slot[to] = _slot[t];
                        if (_face != null) _face[to] = _face[t];
                        if (_uv != null) for (int c = 0; c < 6; c++) _uv[to * 6 + c] = _uv[t * 6 + c];
                    }
                    to++;
                }
                Count = to;
                Rings();
                return true;
            }

            /// <summary>Whether folding the edge leaves a skin: its two points share just the neighbours across the edge.</summary>
            private bool Links(int a, int b)
            {
                int across = 0, shared = 0;
                _stamp++;
                for (int i = _first[a]; i < _first[a + 1]; i++)
                {
                    int t = _ring[i];
                    if (Corner(t, b) >= 0) across++;
                    for (int c = 0; c < 3; c++) _mark[_t[t * 3 + c]] = _stamp;
                }
                int once = ++_stamp;
                for (int i = _first[b]; i < _first[b + 1]; i++)
                    for (int c = 0; c < 3; c++)
                    {
                        int v = _t[_ring[i] * 3 + c];
                        if (v == a || v == b || _mark[v] != once - 1) continue;
                        _mark[v] = once; shared++;
                    }
                return shared == across && across <= 2;
            }

            /// <summary>Whether a triangle of a (not one on the edge a-b) would turn over or be squashed flat.</summary>
            private bool Turns(int a, int b, double x, double y, double z)
            {
                for (int i = _first[a]; i < _first[a + 1]; i++)
                {
                    int t = _ring[i];
                    if (Corner(t, b) >= 0) continue;
                    int k = Corner(t, a), c = _t[t * 3 + (k + 1) % 3], d = _t[t * 3 + (k + 2) % 3];
                    double ux = _x[c] - x, uy = _y[c] - y, uz = _z[c] - z, vx = _x[d] - x, vy = _y[d] - y, vz = _z[d] - z;
                    double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx, l = System.Math.Sqrt(nx * nx + ny * ny + nz * nz);
                    double wx = _x[d] - _x[c], wy = _y[d] - _y[c], wz = _z[d] - _z[c];
                    double longest = System.Math.Max(ux * ux + uy * uy + uz * uz, System.Math.Max(vx * vx + vy * vy + vz * vz, wx * wx + wy * wy + wz * wz));
                    bool was = Normal(a, c, d, out double ox, out double oy, out double oz);
                    if (l < 0.02 * longest) { if (was) return true; continue; }
                    if (was && (nx * ox + ny * oy + nz * oz) / l < 0.3) return true;
                }
                return false;
            }

            /// <summary>New places on the picture for the corners that move: where the point lies in the triangles that go, each side of a seam for itself.</summary>
            private void Places(int a, int b, double x, double y, double z)
            {
                for (int side = 0; side < 2; side++)
                {
                    int v = side == 0 ? a : b, o = side == 0 ? b : a;
                    if (x == _x[v] && y == _y[v] && z == _z[v]) continue;
                    for (int i = _first[v]; i < _first[v + 1]; i++)
                    {
                        int t = _ring[i], k = Corner(t, v);
                        if (Corner(t, o) >= 0) continue;
                        double best = double.MaxValue, nu = 0, nv = 0; bool found = false;
                        for (int j = _first[v]; j < _first[v + 1]; j++)
                        {
                            int g = _ring[j], gv = Corner(g, v), go = Corner(g, o);
                            if (go < 0 || _slot[g] != _slot[t] || !Same(t, k, g, gv)) continue;
                            // The point in the triangle's own directions; the one it lies in, or nearest to, says.
                            int gc = 3 - gv - go, c = _t[g * 3 + gc];
                            double ex = _x[o] - _x[v], ey = _y[o] - _y[v], ez = _z[o] - _z[v], fx = _x[c] - _x[v], fy = _y[c] - _y[v], fz = _z[c] - _z[v], px = x - _x[v], py = y - _y[v], pz = z - _z[v];
                            double ee = ex * ex + ey * ey + ez * ez, ff = fx * fx + fy * fy + fz * fz, ef = ex * fx + ey * fy + ez * fz, pe = px * ex + py * ey + pz * ez, pf = px * fx + py * fy + pz * fz, det = ee * ff - ef * ef;
                            double s = det > 1e-12 * ee * ff ? (pe * ff - pf * ef) / det : ee > 0 ? pe / ee : 0, r = det > 1e-12 * ee * ff ? (pf * ee - pe * ef) / det : 0;
                            double off = System.Math.Max(0, -r) + System.Math.Max(0, -s) + System.Math.Max(0, r + s - 1);
                            if (off >= best) continue;
                            best = off; found = true;
                            if (_kind[v] > 0) r = 0;       // (along the seam it stays on the seam)
                            double u0 = _uv![g * 6 + gv * 2], v0 = _uv[g * 6 + gv * 2 + 1];
                            nu = u0 + s * (_uv[g * 6 + go * 2] - u0) + r * (_uv[g * 6 + gc * 2] - u0); nv = v0 + s * (_uv[g * 6 + go * 2 + 1] - v0) + r * (_uv[g * 6 + gc * 2 + 1] - v0);
                        }
                        if (found) { _later.Add((t * 6 + k * 2, (float)nu, (float)nv)); }
                    }
                }
                foreach (var (at, u, w) in _later) { _uv![at] = u; _uv[at + 1] = w; }
                _later.Clear();
            }
            private readonly List<(int at, float u, float v)> _later = new List<(int, float, float)>();

            public PolyMesh Result()
            {
                var m = new PolyMesh();
                double back = Scale > 0 ? 1 / Scale : 1;
                for (int i = 0; i < _x.Length; i++) m.Vertices.Add(new Vec3(_x[i], _y[i], _z[i]) * back + _middle);
                if (_slots) m.FaceMaterials = new List<int>(Count);
                if (_uv != null) m.FaceUvs = new List<double[]?>(Count);
                for (int t = 0; t < Count; t++)
                {
                    m.Faces.Add(new[] { _t[t * 3], _t[t * 3 + 1], _t[t * 3 + 2] });
                    m.FaceMaterials?.Add(_slot[t]);
                    m.FaceUvs?.Add(_face != null && _bare![_face[t]] ? null : Enumerable.Range(t * 6, 6).Select(i => (double)_uv![i]).ToArray());
                }
                ShapeMesh.Compact(m);
                return m;
            }
        }
    }
}
