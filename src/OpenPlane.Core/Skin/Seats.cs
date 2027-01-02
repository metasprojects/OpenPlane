using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;

namespace OpenPlane.Core.Skin
{
    /// <summary>
    /// Where things that stand on or hang under the body meet its skin: turrets, rotor masts and wheel legs. The app draws them there and
    /// the mod builds them there, so nothing floats beside the plane.
    /// </summary>
    public static class Seats
    {
        /// <summary>A mast: how high its foot stands (sunk a little into the skin), and the size of the fairing round a tall one.</summary>
        public sealed class Mast
        {
            public double FootY { get; set; }
            /// <summary>Half the fairing's length along the plane at its foot; 0: a bare mast.</summary>
            public double FairingM { get; set; }
        }

        /// <summary>How far a turret may be from the skin and still be set on it, and how far a leg reaches up to the belly.</summary>
        private const double TurretReachM = 1.5, LegReachM = 2.5;

        private static List<MeshData> Body(IEnumerable<MeshData> meshes) => meshes.Where(m => m.Role == null && m.Motion == null).ToList();

        /// <summary>For each gun: null, or for a turret on the back or belly the height of the skin it stands on.</summary>
        public static List<double?> Turrets(AircraftDesign d, IList<MeshData> meshes)
        {
            var body = Body(meshes);
            return d.Guns.Select(g =>
            {
                if (g == null || !Design.Turrets.Is(g) || g.Position == null || g.Position.Length != 3 || Design.Turrets.Find(g.Turret)?.Side == true) return (double?)null;
                var h = Heights(body, g.Position[0], g.Position[2]);
                if (h.Count < 2) return null;
                double top = h.Max(), bottom = h.Min(), y = g.Position[1];
                double at = y >= (top + bottom) / 2 ? top : bottom;
                return System.Math.Abs(at - y) <= TurretReachM ? at : (double?)null;
            }).ToList();
        }

        /// <summary>The main rotors' masts, in the design's order; null where there is no body under the hub.</summary>
        public static List<Mast?> Masts(AircraftDesign d, IList<MeshData> meshes)
        {
            var body = Body(meshes);
            return (d.Rotors ?? new List<RotorDef>()).Where(r => r != null && r.Role == RotorDef.Main).Select(r =>
            {
                var under = Heights(body, r.Position[0], r.Position[2]).Where(h => h < r.Position[1]).ToList();
                if (under.Count == 0) return null;
                double skin = under.Max(), tall = r.Position[1] - skin;
                return new Mast { FootY = skin - System.Math.Min(0.25, 0.1 + 0.1 * tall), FairingM = tall > 0.7 ? System.Math.Min(0.95, 0.3 + 0.28 * tall) : 0 };
            }).ToList();
        }

        /// <summary>Where a wheel's leg meets the body: on the belly over it (over its top end, when it leans), or on the nearest belly further in. Null: nothing to reach.</summary>
        public static double[]? LegTop(GearDef g, IList<MeshData> meshes)
        {
            if (g?.Position == null || g.Position.Length != 3) return null;
            var body = Body(meshes);
            double x = g.Position[0], z = g.Position[2], foot = g.Position[1] - g.StrutLength, side = System.Math.Sign(x);
            for (double w = System.Math.Max(0, System.Math.Abs(x) - g.LegInM); w >= 0; w -= 0.04)
            {
                var over = Heights(body, side * w, z).Where(h => h > foot && h < foot + g.StrutLength + LegReachM).ToList();
                if (over.Count > 0) return new[] { side * w, over.Min() + 0.05, z };
                if (w < 0.04) break;
            }
            return null;
        }

        /// <summary>The heights at which a vertical line passes through the skin.</summary>
        internal static List<double> Heights(List<MeshData> body, double x, double z)
        {
            var at = new List<double>();
            foreach (var m in body)
            {
                var v = m.Vertices; var t = m.Triangles;
                for (int i = 0; i + 2 < t.Length; i += 3)
                {
                    int a = t[i] * 3, b = t[i + 1] * 3, c = t[i + 2] * 3;
                    if ((v[a] < x && v[b] < x && v[c] < x) || (v[a] > x && v[b] > x && v[c] > x) || (v[a + 2] < z && v[b + 2] < z && v[c + 2] < z) || (v[a + 2] > z && v[b + 2] > z && v[c + 2] > z)) continue;
                    double q = ((double)v[b + 2] - v[c + 2]) * ((double)v[a] - v[c]) + ((double)v[c] - v[b]) * ((double)v[a + 2] - v[c + 2]);
                    if (System.Math.Abs(q) < 1e-12) continue;
                    double wa = (((double)v[b + 2] - v[c + 2]) * (x - v[c]) + ((double)v[c] - v[b]) * (z - v[c + 2])) / q;
                    double wb = (((double)v[c + 2] - v[a + 2]) * (x - v[c]) + ((double)v[a] - v[c]) * (z - v[c + 2])) / q;
                    if (wa < -1e-6 || wb < -1e-6 || wa + wb > 1 + 1e-6) continue;
                    at.Add(wa * v[a + 1] + wb * v[b + 1] + (1 - wa - wb) * v[c + 1]);
                }
            }
            return at;
        }
    }
}
