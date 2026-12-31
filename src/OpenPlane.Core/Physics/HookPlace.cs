using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;

namespace OpenPlane.Core.Physics
{
    /// <summary>
    /// Where a carrier tail hook hangs on a design: where its maker put one (the "Arrestor hook" detail), else under the body on
    /// the centre line, far enough forward that the hook lies along the body and doesn't stick out behind it. Nozzles, and the gap
    /// between two of them, aren't body.
    /// </summary>
    public static class HookPlace
    {
        public const double Slice = 0.25, Largest = 1.6;

        public sealed class Spot
        {
            /// <summary>The hinge (m, the design's own axes).</summary>
            public double[] Position { get; set; } = new double[3];
            /// <summary>How much bigger than the game's hook it has to be to reach the deck.</summary>
            public double Size { get; set; } = 1;
            /// <summary>It is where the design's own hook is drawn.</summary>
            public bool Own { get; set; }
        }

        /// <summary>A hook that is only drawn.</summary>
        public static bool IsHook(MeshData m)
        {
            string n = (m?.Name ?? "").ToLowerInvariant();
            return n.Contains("arrestor hook") || n.Contains("arrester hook") || n.Contains("arresting hook") || n.Contains("tail hook") || n.Contains("tailhook");
        }

        /// <summary>The body's lowest skin on the centre line, by slice of <see cref="Slice"/> m. Thin things (aerials, fins) and nozzles don't count.</summary>
        public static SortedDictionary<int, double> Underside(AircraftDesign d, IList<MeshData> meshes)
        {
            var bottom = new SortedDictionary<int, double>();
            foreach (var m in meshes)
            {
                var v = m?.Vertices; var t = m?.Triangles;
                if (v == null || t == null || v.Length < 9 || m!.Role != null || IsHook(m)) continue;
                double lo = double.MaxValue, hi = double.MinValue;
                for (int i = 0; i < v.Length; i += 3) { if (v[i] < lo) lo = v[i]; if (v[i] > hi) hi = v[i]; }
                if (hi - lo < 0.35 || lo > 0 || hi < 0) continue;
                for (int i = 0; i + 2 < t.Length; i += 3)
                {
                    // Where the triangle cuts the middle of the plane.
                    double y0 = 0, z0 = 0, y1 = 0, z1 = 0; int n = 0;
                    for (int k = 0; k < 3 && n < 2; k++)
                    {
                        int a = t[i + k] * 3, b = t[i + (k + 1) % 3] * 3;
                        double xa = v[a], xb = v[b];
                        if ((xa <= 0) == (xb <= 0)) continue;
                        double s = xa / (xa - xb), y = v[a + 1] + s * (v[b + 1] - v[a + 1]), z = v[a + 2] + s * (v[b + 2] - v[a + 2]);
                        if (n++ == 0) { y0 = y; z0 = z; } else { y1 = y; z1 = z; }
                    }
                    if (n < 2) continue;
                    int from = (int)System.Math.Floor(System.Math.Min(z0, z1) / Slice), to = (int)System.Math.Floor(System.Math.Max(z0, z1) / Slice);
                    for (int k = from; k <= to; k++)
                    {
                        double z = System.Math.Max(System.Math.Min(z0, z1), System.Math.Min(System.Math.Max(z0, z1), (k + 0.5) * Slice));
                        double y = System.Math.Abs(z1 - z0) < 1e-6 ? System.Math.Min(y0, y1) : y0 + (y1 - y0) * (z - z0) / (z1 - z0);
                        if (!bottom.TryGetValue(k, out double low) || y < low) bottom[k] = y;
                    }
                }
            }
            foreach (var e in EngineExits.Find(d, meshes))
            {
                double dia = e.RadiusM / 0.42;
                if (System.Math.Abs(e.Position[0]) > dia / 2) continue;
                foreach (int k in bottom.Keys.Where(k => (k + 0.5) * Slice < e.Position[2] + 0.62 * dia).ToList()) bottom.Remove(k);
            }
            return bottom;
        }

        /// <summary>
        /// The hook's place; null when the tail is too high or too short for it. <paramref name="ground"/>: the ground's height under
        /// the plane at rest, <paramref name="mainZ"/>: its main wheels, <paramref name="reach"/>: how far below its hinge the game's
        /// hook gets with the plane pitched up 10 degrees about its main wheels, <paramref name="length"/>: how long it is.
        /// </summary>
        public static Spot? Find(AircraftDesign d, IList<MeshData> meshes, double ground, double mainZ, double reach, double length)
        {
            double tan = System.Math.Tan(10 * System.Math.PI / 180), can = System.Math.Max(0.2, reach + 0.15);
            double Size(double y, double z) => System.Math.Max(1, ((y - ground) - (mainZ - z) * tan) / can);
            var drawn = meshes.FirstOrDefault(m => IsHook(m) && m.Vertices != null && m.Vertices.Length >= 9);
            if (drawn != null)
            {
                double front = double.MinValue, top = double.MinValue, side = 0; int n = 0;
                for (int i = 0; i + 2 < drawn.Vertices.Length; i += 3) { front = System.Math.Max(front, drawn.Vertices[i + 2]); top = System.Math.Max(top, drawn.Vertices[i + 1]); side += drawn.Vertices[i]; n++; }
                double s = Size(top, front);
                if (front < mainZ && System.Math.Abs(side / n) < 0.5 && s <= Largest) return new Spot { Position = new[] { 0, top, front }, Size = s, Own = true };
            }
            var under = Underside(d, meshes);
            if (under.Count == 0) return null;
            double aft = EngineExits.Find(d, meshes).Select(e => e.Position[2]).Append(under.Keys.First() * Slice).Min();
            var places = under.Select(k => (z: (k.Key + 0.5) * Slice, y: k.Value)).Where(p => p.z <= mainZ - 1 && p.y - ground >= 0.3).Select(p => (p.z, p.y, s: Size(p.y, p.z))).ToList();
            foreach (bool lies in new[] { true, false })
            {
                var ok = places.Where(p => p.s <= Largest && (!lies || p.z >= aft + 0.9 * length * p.s)).ToList();
                if (ok.Count == 0) continue;
                double least = ok.Min(p => p.s);
                var best = ok.Where(p => p.s <= least + 0.02).OrderBy(p => p.z).First();
                return new Spot { Position = new[] { 0, best.y + 0.05, best.z }, Size = best.s };
            }
            return null;
        }
    }
}
