using System;

namespace OpenPlane.Core.Engines
{
    using Math = System.Math;

    /// <summary>
    /// A designed engine's thrust and fuel at every speed and height, worked out once and then only looked up: the plane's numbers, the files for other
    /// programs and the game all read the same table.
    /// </summary>
    public sealed class JetTable
    {
        private const double MachStep = 0.2, HeightStep = 2750;       // (a row at 11 km, where the air stops getting colder)
        private const int Machs = 16, Heights = 9;
        private readonly double[,,] _thrust = new double[2, Machs, Heights], _fuel = new double[2, Machs, Heights];
        private readonly double[] _share = new double[11], _burnt = new double[11];

        internal JetTable(JetEngine e)
        {
            for (int h = 0; h < Heights; h++)
            {
                bool over = false; double air = GasModel.Air(h * HeightStep).P;       // (kept for each pascal outside: nearly a straight line between two heights)
                for (int m = 0; m < Machs; m++)
                {
                    var (dry, wet) = e.Both(m * MachStep, h * HeightStep);
                    over |= dry.TooHot && m > 0;
                    for (int w = 0; w < 2; w++)
                    {
                        var p = w == 0 ? dry : wet;
                        // Past its heat limit an engine is throttled back: its thrust fades instead of growing with the speed.
                        _thrust[w, m, h] = over ? 0.6 * _thrust[w, m - 1, h] : Math.Max(0, p.ThrustN) / air;
                        _fuel[w, m, h] = over ? 0.6 * _fuel[w, m - 1, h] : p.Fuel / air;
                    }
                }
            }
            // What it burns for part of its thrust, cruising: near idle most of the fuel only keeps it turning.
            var full = e.Run(0.8, 10000);
            for (int i = 0; i <= 10; i++) { var p = e.Run(0.8, 10000, i / 10.0); _share[i] = Math.Max(0, p.ThrustN / full.ThrustN); _burnt[i] = p.Fuel / full.Fuel; }
        }

        private static double At(double[,,] t, bool wet, double mach, double height)
        {
            double x = Math.Max(0, Math.Min(Machs - 1.0001, mach / MachStep)), y = Math.Max(0, Math.Min(Heights - 1.0001, height / HeightStep)); int m = (int)x, h = (int)y, w = wet ? 1 : 0; x -= m; y -= h;
            return ((t[w, m, h] * (1 - x) + t[w, m + 1, h] * x) * (1 - y) + (t[w, m, h + 1] * (1 - x) + t[w, m + 1, h + 1] * x) * y) * GasModel.Air(Math.Max(0, height)).P;
        }

        /// <summary>The most thrust (N) at a speed (Mach) and height (m).</summary>
        public double Thrust(double mach, double height, bool afterburner) => At(_thrust, afterburner, mach, height);
        /// <summary>The fuel (kg/s) it burns for that.</summary>
        public double Fuel(double mach, double height, bool afterburner) => At(_fuel, afterburner, mach, height);
        /// <summary>The share of its full fuel it burns to give a share of its full thrust (without the afterburner).</summary>
        public double Part(double share)
        {
            double s = Math.Max(0, Math.Min(1, share));
            for (int i = 1; i <= 10; i++) if (s <= _share[i]) return _burnt[i - 1] + (_burnt[i] - _burnt[i - 1]) * Math.Max(0, (s - _share[i - 1]) / Math.Max(1e-9, _share[i] - _share[i - 1]));
            return 1;
        }
    }
}
