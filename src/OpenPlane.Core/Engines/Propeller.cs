using System;

namespace OpenPlane.Core.Engines
{
    using Math = System.Math;

    /// <summary>
    /// What a propeller makes of an engine's power. The air it pushes back takes some of it (more for a small propeller and a slow plane), the blades' own drag some more,
    /// and tips near the speed of sound a lot.
    /// </summary>
    public static class Propeller
    {
        /// <summary>How fast the tips may go on the ground (m/s): fast planes gear their propellers down a little less, quiet ones more.</summary>
        public static double GoodRpm(double wideM, double tipMs = 265) => tipMs * 60 / (Math.PI * Math.Max(0.1, wideM));

        /// <summary>The share of the power left after the blades' drag and the loss at the tips.</summary>
        public static double Blade(double tipMs, double v, double sound, int blades)
        {
            double tip = Math.Sqrt(tipMs * tipMs + v * v) / Math.Max(1, sound), over = Math.Max(0, tip - 0.91);
            // Blades are twisted for flying: standing still their roots are half stalled, which costs a quarter (set by three propellers measured on a 180 hp engine).
            double stalled = 1 - 0.26 * (1 - Math.Min(1, Math.Max(0, v) / (0.17 * Math.Max(1, tipMs))));
            return Math.Max(0.3, (0.885 - 0.006 * (blades - 3) - 0.9 * over - 2 * over * over) * stalled);
        }

        /// <summary>Thrust (N) at a speed (m/s) from its power on the shaft (W).</summary>
        public static double Thrust(double watts, double wideM, int blades, double tipMs, double v, double rho, double sound)
        {
            if (!(watts > 0) || !(wideM > 0) || !(rho > 0)) return 0;
            double area = Math.PI / 4 * wideM * wideM, useful = watts * Blade(tipMs, v, sound, blades);
            // Few blades can't hold much: past this they stall and the rest only makes heat.
            double most = 0.5 * rho * tipMs * tipMs * area * 0.031 * blades * (1 + 0.6 * v / Math.Max(1, tipMs));
            // Momentum: useful = T (v + w), T = 2 rho A (v + w) w, solved for w.
            double lo = 0, hi = 400;
            for (int i = 0; i < 50; i++) { double w = (lo + hi) / 2; if (2 * rho * area * (v + w) * (v + w) * w * 1.13 < useful) lo = w; else hi = w; }
            double t = useful / Math.Max(0.5, v + lo * 1.13);
            return Math.Min(t, most);
        }
    }
}
