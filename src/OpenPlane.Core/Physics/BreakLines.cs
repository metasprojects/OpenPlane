using System.Collections.Generic;

namespace OpenPlane.Core.Physics
{
    /// <summary>Which part of the plane a piece of its skin leaves with when the plane breaks up: the one it lies in or nearest to.</summary>
    public static class BreakLines
    {
        /// <summary>A part's box: middle and half sizes (m).</summary>
        public readonly struct Box
        {
            public readonly double X, Y, Z, W, H, L;
            public Box(double x, double y, double z, double w, double h, double l) { X = x; Y = y; Z = z; W = System.Math.Max(0.05, w); H = System.Math.Max(0.05, h); L = System.Math.Max(0.05, l); }
        }

        /// <summary>Exactly one part for every place, so nothing is drawn twice and nothing is left out. -1 only without parts.</summary>
        public static int Owner(IReadOnlyList<Box> parts, double x, double y, double z)
        {
            int best = -1; double bestOut = double.MaxValue, bestIn = double.MaxValue;
            for (int i = 0; i < parts.Count; i++)
            {
                var b = parts[i];
                double dx = System.Math.Abs(x - b.X), dy = System.Math.Abs(y - b.Y), dz = System.Math.Abs(z - b.Z);
                double ox = System.Math.Max(0, dx - b.W), oy = System.Math.Max(0, dy - b.H), oz = System.Math.Max(0, dz - b.L);
                double away = ox * ox + oy * oy + oz * oz, inside = dx * dx / (b.W * b.W) + dy * dy / (b.H * b.H) + dz * dz / (b.L * b.L);
                if (away < bestOut - 1e-6 || (away < bestOut + 1e-6 && inside < bestIn)) { best = i; bestOut = away; bestIn = inside; }
            }
            return best;
        }

        /// <summary>How burnt skin looks (0 as painted, 1 black) on a part with these hit points (100 whole, below 0 wrecked).</summary>
        public static double Burn(double hitPoints)
        {
            double t = System.Math.Max(0, System.Math.Min(1, (85 - hitPoints) / 100));
            return t * t * (3 - 2 * t);
        }
    }
}
