using System;

namespace OpenPlane.Core.Engines
{
    using Math = System.Math;

    /// <summary>
    /// Air and burnt gas with the heat they really hold at a temperature: Walsh and Fletcher's polynomials ("Gas Turbine Performance").
    /// Temperatures in K, pressures in Pa, <c>f</c> is kilograms of fuel burnt for each kilogram of air.
    /// </summary>
    public static class GasModel
    {
        public const double R = 287.05;
        /// <summary>What a kilogram of jet fuel gives (J).</summary>
        public const double FuelHeat = 43.1e6;
        private static readonly double[] A = { 0.992313, 0.236688, -1.852148, 6.083152, -8.893933, 7.097112, -3.234725, 0.794571, -0.081873 };
        private static readonly double[] B = { -0.718874, 8.747481, -15.863157, 17.254096, -10.233795, 3.081778, -0.361112, -0.003919 };

        /// <summary>Heat to warm a kilogram by one degree, at constant pressure (J/kg K).</summary>
        public static double Cp(double t, double f = 0)
        {
            double z = Math.Min(t, 2400) / 1000, a = 0, b = 0;
            for (int i = A.Length - 1; i >= 0; i--) a = a * z + A[i];
            if (f > 0) for (int i = B.Length - 1; i >= 0; i--) b = b * z + B[i];
            return 1000 * (a + f / (1 + f) * b);
        }

        /// <summary>The heat in a kilogram (J/kg), counted from 0 K.</summary>
        public static double H(double t, double f = 0)
        {
            double z = t / 1000, a = 0, b = 0;
            for (int i = A.Length - 1; i >= 0; i--) a = a * z + A[i] / (i + 1);
            if (f > 0) for (int i = B.Length - 1; i >= 0; i--) b = b * z + B[i] / (i + 1);
            return 1e6 * z * (a + f / (1 + f) * b);
        }

        /// <summary>The temperature of gas holding this much heat.</summary>
        public static double T(double h, double f = 0, double near = 900)
        {
            double t = near;
            for (int i = 0; i < 30; i++)
            {
                double d = (H(t, f) - h) / Cp(t, f);
                t = Math.Min(3200, Math.Max(100, t - d));
                if (Math.Abs(d) < 1e-5) break;
            }
            return t;
        }

        /// <summary>The temperature after the pressure changes by <paramref name="ratio"/>. Squeezing: <paramref name="e"/> is 1 over the efficiency; letting it expand: the efficiency.</summary>
        public static double After(double t, double ratio, double f = 0, double e = 1)
        {
            const int n = 8;
            double s = Math.Log(ratio) / n;
            for (int i = 0; i < n; i++)
            {
                double mid = t * Math.Exp(R / Cp(t, f) * e * s / 2);
                t *= Math.Exp(R / Cp(mid, f) * e * s);
            }
            return t;
        }

        /// <summary>The pressure ratio that takes gas from one temperature to the other (above 1 when it gets hotter). <paramref name="e"/>: the efficiency when squeezing, 1 over it when expanding.</summary>
        public static double Ratio(double from, double to, double f = 0, double e = 1)
        {
            const int n = 8;
            double step = Math.Pow(to / from, 1.0 / n), half = Math.Sqrt(step), log = Math.Log(step), t = from, s = 0;
            for (int i = 0; i < n; i++) { s += Cp(t * half, f) / R * log * e; t *= step; }
            return Math.Exp(s);
        }

        /// <summary>The air at a height (m): its temperature (K) and pressure (Pa), standard day.</summary>
        public static (double T, double P) Air(double altitude)
        {
            if (altitude < 11000) { double t = 288.15 - 0.0065 * altitude; return (t, 101325 * Math.Pow(t / 288.15, 5.25588)); }
            return (216.65, 22632.1 * Math.Exp(-9.80665 * (altitude - 11000) / (R * 216.65)));
        }

        /// <summary>How fast gas leaves a nozzle (m/s), and the push its left-over pressure adds (N for each kg/s). <paramref name="opens"/>: the nozzle widens again after its throat, so nothing is left over.</summary>
        public static (double Speed, double Extra) Leave(double t, double p, double outside, double f, bool opens, double loss = 0.968)
        {
            double ratio = p / outside;
            if (ratio <= 1.0001) return (0, 0);
            double throat = t * 0.86;
            for (int i = 0; i < 12; i++) throat = t - 1.33 * R * throat / (2 * Cp((t + throat) / 2, f));
            double choked = Ratio(throat, t, f);
            if (opens || ratio <= choked) return (loss * Math.Sqrt(Math.Max(0, 2 * (H(t, f) - H(After(t, 1 / ratio, f), f)))), 0);
            double v = Math.Sqrt(2 * (H(t, f) - H(throat, f))), pe = p / choked;
            return (loss * v, (pe - outside) / (pe / (R * throat) * v));
        }
    }
}
