using System;

namespace OpenPlane.Core.Engines
{
    using Math = System.Math;

    /// <summary>What a ramjet is made from: a tube that only works when the plane is already fast. Thrust and fuel follow: <see cref="RamEngine"/>.</summary>
    public sealed class RamDesign
    {
        /// <summary>How wide its mouth is (m).</summary>
        public double MouthM { get; set; } = 0.6;
        /// <summary>The speed (Mach) its mouth and throat are made for.</summary>
        public double BestMach { get; set; } = 2.5;
        /// <summary>How hot it burns (K).</summary>
        public double BurnerK { get; set; } = 2100;
        /// <summary>A pointed cone in the mouth slows the air in steps and loses less of its pressure when very fast.</summary>
        public bool Cone { get; set; } = true;
        public double Year { get; set; } = 1960;

        public RamDesign Sane()
        {
            double In(double v, double a, double b, double other) => double.IsNaN(v) || double.IsInfinity(v) ? other : Math.Max(a, Math.Min(b, v));
            return new RamDesign { MouthM = In(MouthM, 0.05, 3, 0.6), BestMach = In(BestMach, 1.2, 4.5, 2.5), BurnerK = In(BurnerK, 1200, 2500, 2100), Cone = Cone, Year = In(Year, 1940, 2040, 1960) };
        }
    }

    /// <summary>
    /// A ramjet at any speed and height: the air is squeezed only by running into it, heated, and let out through a throat made for one speed. Below that speed
    /// the throat passes less air than the mouth meets and the rest spills round it; standing still there is no thrust at all.
    /// </summary>
    public sealed class RamEngine
    {
        public RamDesign D { get; }
        public double MouthM2 { get; }
        /// <summary>What its throat passes: kg/s x sqrt(K) for each Pa before it.</summary>
        private readonly double _throat;
        public double WidthM { get; }
        public double LengthM { get; }
        public double WeightKg { get; }

        public RamEngine(RamDesign design)
        {
            D = design.Sane(); MouthM2 = Math.PI / 4 * D.MouthM * D.MouthM; WidthM = D.MouthM * 1.22; LengthM = D.MouthM * 1.22 * 5.2;
            var (t, p) = GasModel.Air(11000); double air = MouthM2 * p / (GasModel.R * t) * D.BestMach * Math.Sqrt(1.4 * GasModel.R * t), tt = t * (1 + 0.2 * D.BestMach * D.BestMach);
            double f = Fuel(tt); _throat = air * (1 + f) * Math.Sqrt(D.BurnerK) / (p * Total(D.BestMach) * Kept(D.BestMach, D.Cone) * Burned);
            // A tube of thin plate with flame holders and a fuel pump: about 45 kg for each square metre of its skin in 1960.
            WeightKg = 45 * Math.Pow(0.985, Math.Max(-20, D.Year - 1960) * 0.6) * Math.PI * WidthM * LengthM + 60 * MouthM2;
        }

        private const double Burned = 0.88;
        private static double Total(double mach) => Math.Pow(1 + 0.2 * mach * mach, 3.5);
        /// <summary>The share of the pressure it runs into that is left behind the mouth: one shock across a plain mouth, several weaker ones at a cone.</summary>
        internal static double Kept(double m, bool cone)
        {
            if (m <= 1) return 0.97;
            double one = Math.Pow(6 * m * m / (m * m + 5), 3.5) * Math.Pow(6 / (7 * m * m - 1), 2.5);
            return 0.97 * (cone ? Math.Max(one, 1 - 0.075 * Math.Pow(m - 1, 1.35)) : one);
        }
        /// <summary>Fuel for a kilogram of air. The hotter the air arrives, the less it takes to the same heat.</summary>
        private double Fuel(double tt) => Math.Max(0, (GasModel.H(D.BurnerK, 0.04) - GasModel.H(tt)) / (0.92 * GasModel.FuelHeat - GasModel.H(D.BurnerK, 0.04)));

        /// <summary>Thrust (N), fuel (kg/s) and air (kg/s) at a speed (Mach) and height (m).</summary>
        public (double ThrustN, double FuelKgS, double AirKgS) Run(double mach, double height)
        {
            if (!(mach > 0.3)) return (0, 0, 0);
            var (t, p) = GasModel.Air(Math.Max(0, height)); double v = mach * Math.Sqrt(1.4 * GasModel.R * t), tt = t * (1 + 0.2 * mach * mach), f = Fuel(tt); if (f <= 0) return (0, 0, 0);
            double before = p * Total(mach) * Kept(mach, D.Cone) * Burned, meets = MouthM2 * p / (GasModel.R * t) * v, passes = _throat * before / (Math.Sqrt(D.BurnerK) * (1 + f)), air = Math.Min(meets, passes);
            double burner = before * (air / Math.Max(1e-9, passes));      // (more throat than the air can fill: the pressure falls until it fits)
            var (speed, extra) = GasModel.Leave(D.BurnerK, burner, p, f, true, 0.96);
            // What spills round the mouth costs drag, more of it when fast.
            double spilt = mach > 1 ? 0.35 * (meets - air) * v * (1 - 1 / mach) : 0, push = air * ((1 + f) * (speed + extra) - v) - spilt;
            return push > 0 ? (push, air * f, air) : (0, air * f, air);
        }

        /// <summary>Thrust at its own speed, 11 km up (N): the number it goes by.</summary>
        public double BestN => Run(D.BestMach, 11000).ThrustN;
    }
}
