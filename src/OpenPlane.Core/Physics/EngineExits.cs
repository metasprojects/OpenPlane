using System;
using System.Collections.Generic;
using OpenPlane.Core.Design;

namespace OpenPlane.Core.Physics
{
    /// <summary>Where each jet engine's exhaust leaves the plane: that's where the game puts the thrust, the flame and the heat.</summary>
    public static class EngineExits
    {
        public sealed class Exit
        {
            /// <summary>Index into the design's engines.</summary>
            public int Engine { get; set; }
            public double[] Position { get; set; } = new double[3];
            public double RadiusM { get; set; }
        }

        /// <summary>
        /// How much to stretch a stock flame (its half width and half height, m) so that it fills a round nozzle: sideways, upwards and
        /// along the jet. Some stock flames are flat: sized by one side only, they came out nearly twice as wide as the nozzle.
        /// </summary>
        public static double[] FlameSize(double halfWidth, double halfHeight, double radius)
        {
            static double In(double v, double lo, double hi) => System.Math.Max(lo, System.Math.Min(hi, v));
            if (halfWidth < 0.01 || halfHeight < 0.01) return new[] { 1.0, 1, 1 };
            return new[] { In(radius / halfWidth, 0.15, 6), In(radius / halfHeight, 0.15, 6), In(radius / System.Math.Sqrt(halfWidth * halfHeight), 0.3, 3) };
        }

        public static bool IsJet(EngineDef e) => e != null && (e.Type == "turbofan" || e.Type == "turbojet" || e.Type == EngineCurves.Ramjet || e.Type == EngineCurves.Rocket);

        /// <summary>
        /// One exit per jet engine: the back end of its casing, or of the body around it when that reaches further back. Only skin
        /// close to the engine's axis counts (within 1.3 times its radius), so a tail boom or fin beside the jet doesn't move it.
        /// </summary>
        public static List<Exit> Find(AircraftDesign d, IList<MeshData> meshes)
        {
            var list = new List<Exit>();
            for (int i = 0; i < d.Engines.Count; i++)
            {
                var e = d.Engines[i];
                if (!IsJet(e) || e.Position == null || e.Position.Length < 3) continue;
                double dia = e.DiameterM > 0 ? System.Math.Min(4, System.Math.Max(0.2, e.DiameterM)) : 0.9;
                double r = dia / 2, reach = 1.3 * r, back = e.Position[2] - System.Math.Max(1.2, dia * 3) / 2;
                double x = e.Position[0], y = e.Position[1], end = back, sumX = 0, sumY = 0; int n = 0;
                foreach (var m in meshes)
                {
                    var v = m.Vertices;
                    if (v == null || m.Role == MeshData.Hover) continue;
                    for (int k = 0; k + 2 < v.Length; k += 3)
                    {
                        double dx = v[k] - x, dy = v[k + 1] - y;
                        if (v[k + 2] >= back || dx * dx + dy * dy > reach * reach) continue;
                        // A body that goes on far behind the engine isn't its nozzle (an engine on a long fuselage's back or belly).
                        if (v[k + 2] < back - 4 * dia) { n = -1; break; }
                        if (v[k + 2] < end - 0.05) { end = v[k + 2]; sumX = sumY = 0; n = 0; }
                        if (v[k + 2] <= end + 0.05) { sumX += v[k]; sumY += v[k + 1]; n++; }
                    }
                    if (n < 0) break;
                }
                bool body = n > 0;
                list.Add(new Exit
                {
                    Engine = i, RadiusM = 0.42 * dia,
                    // The nozzle follows the body's own end only a little: its height and side stay the engine's.
                    Position = new[] { x, y, body ? end : back },
                });
            }
            return list;
        }

        /// <summary>
        /// Shares the exits among the stock plane's nozzles, both sorted from left to right: every exit gets a nozzle and every
        /// nozzle an exit, evenly. Returns for each nozzle the exits it feeds.
        /// </summary>
        public static List<int>[] Share(IList<double> nozzleX, IList<double> exitX)
        {
            var result = new List<int>[nozzleX.Count];
            for (int i = 0; i < result.Length; i++) result[i] = new List<int>();
            if (nozzleX.Count == 0 || exitX.Count == 0) return result;
            var ns = Order(nozzleX); var es = Order(exitX);
            int N = ns.Length, E = es.Length;
            if (E >= N) for (int k = 0; k < E; k++) result[ns[k * N / E]].Add(es[k]);
            else for (int k = 0; k < N; k++) result[ns[k]].Add(es[k * E / N]);
            return result;
        }

        private static int[] Order(IList<double> v)
        {
            var o = new int[v.Count];
            for (int i = 0; i < o.Length; i++) o[i] = i;
            Array.Sort(o, (a, b) => v[a] != v[b] ? v[a].CompareTo(v[b]) : a.CompareTo(b));
            return o;
        }
    }
}
