using System.Collections.Generic;
using System.Linq;

namespace OpenPlane.Core.Design
{
    using Math = System.Math;

    /// <summary>A fuel tank where the player put it. With at least one, the plane carries what its tanks hold, and it weighs there.</summary>
    public sealed class FuelTankDef
    {
        public double[] Position { get; set; } = new double[3];
        /// <summary>Fuel it holds when full.</summary>
        public double Kg { get; set; }
    }

    public static class FuelTanks
    {
        public const int Max = 48;
        public const double MostKg = 200000;

        /// <summary>All the tanks' fuel and the point it balances at; nothing when the design has no tanks of its own.</summary>
        public static (double Kg, double[] At)? Sum(IEnumerable<FuelTankDef>? tanks)
        {
            var full = (tanks ?? Enumerable.Empty<FuelTankDef>()).Where(t => t != null && t.Kg > 0).ToList();
            double kg = full.Sum(t => t.Kg);
            if (!(kg > 0)) return null;
            return (kg, new[] { 0, 1, 2 }.Select(i => full.Sum(t => t.Kg * t.Position[i]) / kg).ToArray());
        }

        /// <summary>
        /// The wing panel a tank sits in (an index of <see cref="AircraftDesign.Wings"/>), or -1 for one in the body: its middle is over
        /// the panel seen from above, and no further from it up or down than a third of the panel's depth there.
        /// </summary>
        public static int WingOf(AircraftDesign d, FuelTankDef t)
        {
            double x = t.Position[0], y = t.Position[1], z = t.Position[2]; int best = -1; double nearest = double.MaxValue;
            for (int i = 0; i < d.Wings.Count; i++)
            {
                var w = d.Wings[i]; double dx = w.TipLeading[0] - w.RootLeading[0];
                if (Math.Abs(dx) < 0.05 || Math.Abs(w.TipLeading[1] - w.RootLeading[1]) > Math.Abs(dx)) continue;   // a fin, or as steep as one
                double s = (x - w.RootLeading[0]) / dx; if (s < 0 || s > 1) continue;
                double At(double[] a, double[] b, int k) => a[k] + (b[k] - a[k]) * s;
                double front = At(w.RootLeading, w.TipLeading, 2), back = At(w.RootTrailing, w.TipTrailing, 2), up = (At(w.RootLeading, w.TipLeading, 1) + At(w.RootTrailing, w.TipTrailing, 1)) / 2;
                if (z > front || z < back) continue;
                double off = Math.Abs(y - up); if (off > (front - back) / 3 || off >= nearest) continue;
                nearest = off; best = i;
            }
            return best;
        }
    }
}
