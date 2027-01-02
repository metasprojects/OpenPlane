using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;

namespace OpenPlane.Core.Skin
{
    /// <summary>
    /// The pylon a store hangs from: a thin blade from the skin above a weapon station down to the station, made to fit whatever
    /// wing or body is there. (The stock planes' own pylons are made for their own wings: on another plane they float under it,
    /// or come out on top.)
    /// </summary>
    public static class Pylon
    {
        /// <summary>A station closer to the skin than this needs none; one further from it than <see cref="MostM"/> isn't hung from it.</summary>
        public const double LeastM = 0.03, MostM = 0.9;
        private const double HalfWidthM = 0.045, ReachM = 0.75, StepM = 0.05, SinkM = 0.02, JumpM = 0.12;
        private static readonly double[] Along = { 0, 0.05, 0.16, 0.34, 0.62, 0.84, 1 }, Width = { 0.12, 0.5, 0.86, 1, 0.92, 0.55, 0.12 };

        /// <summary>A pylon for each of the design's hardpoints, in design space; null for an inside station and where none is needed or possible.</summary>
        public static List<MeshData?> For(AircraftDesign d, IList<MeshData> meshes)
        {
            var list = d.Hardpoints.Select(_ => (MeshData?)null).ToList();
            if (d.Hardpoints.All(h => h.Internal)) return list;
            var skin = meshes.Where(m => m.Role == null && m.Motion == null).Select(m => (m.Vertices, m.Triangles)).ToList();
            foreach (var w in WingShape.Of(d))
            {
                var p = w.Panel();
                skin.Add((p.Positions.ToArray(), p.Triangles.ToArray()));
            }
            for (int i = 0; i < list.Count; i++)
                if (!d.Hardpoints[i].Internal) list[i] = Under(skin, d.Hardpoints[i].Position);
            return list;
        }

        /// <summary>
        /// Whether a station lies in a wing or so close under it that no pylon fits between them (<see cref="LeastM"/>). A rail at the wing's tip isn't
        /// meant to have one.
        /// </summary>
        public static bool TooClose(AircraftDesign d, double[] at)
        {
            double? low = null;
            foreach (var w in WingShape.Of(d))
            {
                var p = w.Panel(); var v = p.Positions; var t = p.Triangles; float tip = 0;
                for (int i = 0; i < v.Count; i += 3) tip = System.Math.Max(tip, System.Math.Abs(v[i]));
                if (System.Math.Abs(at[0]) > tip - 0.2) continue;
                for (int i = 0; i + 2 < t.Count; i += 3)
                {
                    int a = t[i] * 3, b = t[i + 1] * 3, c = t[i + 2] * 3;
                    double q = (v[b + 2] - v[c + 2]) * (v[a] - v[c]) + (v[c] - v[b]) * (v[a + 2] - v[c + 2]);
                    if (System.Math.Abs(q) < 1e-9) continue;
                    double wa = ((v[b + 2] - v[c + 2]) * (at[0] - v[c]) + (v[c] - v[b]) * (at[2] - v[c + 2])) / q, wb = ((v[c + 2] - v[a + 2]) * (at[0] - v[c]) + (v[a] - v[c]) * (at[2] - v[c + 2])) / q;
                    if (wa < 0 || wb < 0 || wa + wb > 1) continue;
                    double h = wa * v[a + 1] + wb * v[b + 1] + (1 - wa - wb) * v[c + 1];
                    if (low == null || h < low) low = h;
                }
            }
            return low is double skin && skin < at[1] + LeastM && skin > at[1] - 0.15;
        }

        private static MeshData? Under(List<(float[] v, int[] t)> skin, double[] at)
        {
            double x = at[0], y = at[1], z = at[2];
            // The faces over the line the pylon runs along.
            var near = new List<double[]>();
            foreach (var (v, t) in skin)
                for (int i = 0; i + 2 < t.Length; i += 3)
                {
                    int a = t[i] * 3, b = t[i + 1] * 3, c = t[i + 2] * 3;
                    if (System.Math.Min(v[a], System.Math.Min(v[b], v[c])) > x || System.Math.Max(v[a], System.Math.Max(v[b], v[c])) < x) continue;
                    if (System.Math.Min(v[a + 2], System.Math.Min(v[b + 2], v[c + 2])) > z + ReachM || System.Math.Max(v[a + 2], System.Math.Max(v[b + 2], v[c + 2])) < z - ReachM) continue;
                    near.Add(new double[] { v[a], v[a + 1], v[a + 2], v[b], v[b + 1], v[b + 2], v[c], v[c + 1], v[c + 2] });
                }
            // The lowest skin at a place along it, from just under the station up.
            double? Skin(double pz)
            {
                double? low = null;
                foreach (var f in near)
                {
                    double q = (f[5] - f[8]) * (f[0] - f[6]) + (f[6] - f[3]) * (f[2] - f[8]);
                    if (System.Math.Abs(q) < 1e-12) continue;
                    double wa = ((f[5] - f[8]) * (x - f[6]) + (f[6] - f[3]) * (pz - f[8])) / q, wb = ((f[8] - f[2]) * (x - f[6]) + (f[0] - f[6]) * (pz - f[8])) / q;
                    if (wa < -1e-6 || wb < -1e-6 || wa + wb > 1 + 1e-6) continue;
                    double h = wa * f[1] + wb * f[4] + (1 - wa - wb) * f[7];
                    if (h > y - MostM && (low == null || h < low)) low = h;
                }
                return low;
            }
            var over = Skin(z);
            // (Skin under the station: it sits inside the wing or on top of the body.)
            if (over == null || over < y + LeastM || over > y + MostM) return null;
            double gap = over.Value - y;
            double Run(int way)
            {
                double last = over!.Value, far = 0;
                for (double s = StepM; s <= ReachM + 1e-9; s += StepM)
                {
                    var h = Skin(z + way * s);
                    if (h == null || h < y + LeastM / 2 || System.Math.Abs(h.Value - last) > JumpM) break;
                    last = h.Value; far = s;
                }
                return far;
            }
            double front = z + Run(1) * 0.94, back = z - Run(-1) * 0.94;
            if (front - back < 0.25) return null;
            // Shorter at the store than at the wing, but never too short to look as if it carried something.
            double low0 = front - 0.35 * gap, low1 = back + 0.5 * gap, least = System.Math.Min(0.35, front - back);
            if (low0 - low1 < least) { double mid = System.Math.Min(front - least / 2, System.Math.Max(back + least / 2, z)); low0 = mid + least / 2; low1 = mid - least / 2; }

            int n = Along.Length;
            var top = new double[n][]; var end = new double[n][];
            for (int i = 0; i < n; i++)
            {
                double tz = front + (back - front) * Along[i], w = HalfWidthM * Width[i];
                top[i] = new[] { w, (Skin(tz) ?? over.Value) + SinkM, tz };
                end[i] = new[] { w, y - 0.01, low0 + (low1 - low0) * Along[i] };
            }
            var verts = new List<float>(); var tris = new List<int>();
            int Add(double side, double[] p) { verts.Add((float)(x + side * p[0])); verts.Add((float)p[1]); verts.Add((float)p[2]); return verts.Count / 3 - 1; }
            // Each side has its own corners, so the edges stay sharp when the game works out the shading.
            foreach (int side in new[] { 1, -1 })
            {
                int from = verts.Count / 3;
                for (int i = 0; i < n; i++) { Add(side, top[i]); Add(side, end[i]); }
                for (int i = 0; i + 1 < n; i++)
                {
                    int a = from + i * 2, b = a + 1, c = a + 2, e = a + 3;
                    tris.AddRange(side > 0 ? new[] { a, b, c, c, b, e } : new[] { a, c, b, c, e, b });
                }
            }
            int foot = verts.Count / 3;
            for (int i = 0; i < n; i++) { Add(-1, end[i]); Add(1, end[i]); }
            for (int i = 0; i + 1 < n; i++) { int a = foot + i * 2, b = a + 1, c = a + 2, e = a + 3; tris.AddRange(new[] { a, c, b, b, c, e }); }
            int nose = verts.Count / 3;
            Add(-1, top[0]); Add(-1, end[0]); Add(1, top[0]); Add(1, end[0]);
            tris.AddRange(new[] { nose, nose + 1, nose + 2, nose + 2, nose + 1, nose + 3 });
            int tail = verts.Count / 3;
            Add(-1, top[n - 1]); Add(-1, end[n - 1]); Add(1, top[n - 1]); Add(1, end[n - 1]);
            tris.AddRange(new[] { tail, tail + 2, tail + 1, tail + 2, tail + 3, tail + 1 });
            return new MeshData { Name = "pylon", Vertices = verts.ToArray(), Triangles = tris.ToArray(), TriangleMaterials = new int[tris.Count / 3] };
        }
    }
}
