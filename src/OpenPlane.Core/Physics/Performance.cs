using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;

namespace OpenPlane.Core.Physics
{
    /// <summary>What the plane should do in the air, estimated from its shape, weight and engines (half fuel, no weapons).</summary>
    public sealed class PerformanceEstimate
    {
        /// <summary>Fastest level speed near the ground (full afterburner if it has one).</summary>
        public double TopSpeedSeaLevelMs { get; set; }
        /// <summary>Fastest level speed at the best height, and that height.</summary>
        public double TopSpeedMs { get; set; }
        public double TopSpeedAltitudeM { get; set; }
        public double TopSpeedMach { get; set; }
        /// <summary>Fastest level speed near the ground without afterburner (0 when it has none).</summary>
        public double TopSpeedDryMs { get; set; }
        /// <summary>Best climb rate near the ground, and the speed it climbs best at.</summary>
        public double ClimbRateMs { get; set; }
        public double BestClimbSpeedMs { get; set; }
        /// <summary>Highest height where it still climbs at 0.5 m/s.</summary>
        public double CeilingM { get; set; }
        /// <summary>Best turn it can hold without losing speed or height, near the ground, and its speed and g.</summary>
        public double SustainedTurnDegS { get; set; }
        public double SustainedTurnSpeedMs { get; set; }
        public double SustainedTurnG { get; set; }
        /// <summary>Fastest turn for a moment (the wing's lift or the g limit), near the ground, at the corner speed.</summary>
        public double InstantTurnDegS { get; set; }
        public double CornerSpeedMs { get; set; }
        /// <summary>The g limit used (the plane's own, or 9 when it has none set).</summary>
        public double GLimit { get; set; }
        /// <summary>The drag numbers behind it, for the curious: zero-lift drag coefficient and the induced drag factor.</summary>
        public double ZeroLiftDrag { get; set; }
        public double InducedDragFactor { get; set; }
        /// <summary>The mass used: empty plus half the fuel.</summary>
        public double MassKg { get; set; }
        public string Note { get; set; } = "";
    }

    /// <summary>
    /// Point performance from a simple drag polar: zero-lift drag from the skin area (equivalent skin friction 0.004 for
    /// jets, 0.0055 for propeller planes), induced drag with an Oswald factor from the aspect ratio, and a transonic drag
    /// rise above Mach 0.85. Jet thrust falls with air density^0.7; a propeller gives 80 % of its power as thrust, up to
    /// its static thrust. International Standard Atmosphere. Clean lift coefficient 1.3 (as the stall speed uses).
    /// Estimates for comparing designs, not the game's own numbers; self-test flights can calibrate them later.
    /// </summary>
    public static class Performance
    {
        private const double G = FlightModel.Gravity;
        private const double Rho0 = FlightModel.SeaLevelDensity;
        public const double ClMax = 1.3;

        /// <summary>Air density (kg/m³) and speed of sound (m/s) at a height, International Standard Atmosphere.</summary>
        public static (double rho, double a) Atmosphere(double h)
        {
            h = System.Math.Max(0, System.Math.Min(h, 25000));
            if (h <= 11000)
            {
                double t = 288.15 - 0.0065 * h;
                return (Rho0 * System.Math.Pow(t / 288.15, 4.2559), System.Math.Sqrt(1.4 * 287.05 * t));
            }
            return (0.36392 * System.Math.Exp(-(h - 11000) / 6341.6), 295.07);
        }

        private static bool IsProp(EngineDef e) => (e.Type ?? "").EndsWith("prop", StringComparison.Ordinal);

        /// <summary>Total thrust at a speed and height.</summary>
        public static double Thrust(IList<EngineDef> engines, double v, double h, bool afterburner)
        {
            var (rho, _) = Atmosphere(h);
            double sigma = rho / Rho0;
            double total = 0;
            foreach (var e in engines)
            {
                if (IsProp(e) && e.PowerKw is > 0)
                {
                    // Pistons lose power faster than the air thins (Gagg-Ferrar: none left near 16 km); turboprops slower.
                    double lapse = e.Type == "electric-prop" ? 1 : e.Type == "turboprop" ? System.Math.Pow(sigma, 0.7) : System.Math.Max(0, 1.132 * sigma - 0.132);
                    double p = e.PowerKw.Value * 1000 * lapse;
                    double d = e.PropDiameterM is > 0 ? e.PropDiameterM.Value : 2.5;
                    double disc = System.Math.PI * d * d / 4;
                    double staticThrust = 0.85 * System.Math.Pow(p * p * 2 * rho * disc, 1.0 / 3);
                    total += System.Math.Min(staticThrust, 0.8 * p / System.Math.Max(v, 1));
                }
                else
                {
                    double t = afterburner && e.AfterburnerThrustN > e.MaxThrustN ? e.AfterburnerThrustN : e.MaxThrustN;
                    total += t * System.Math.Pow(sigma, 0.7);
                }
            }
            return total;
        }

        /// <summary>Extra zero-lift drag near and past the speed of sound.</summary>
        public static double WaveDrag(double mach, double cd0)
        {
            const double start = 0.85, peakAt = 1.05;
            double peak = 1.3 * cd0;
            if (mach <= start) return 0;
            if (mach <= peakAt) { double x = (mach - start) / (peakAt - start); return peak * x * x; }
            return peak * System.Math.Sqrt(peakAt / mach);
        }

        public static PerformanceEstimate Estimate(AircraftDesign d, FlightReport r, double wettedAreaM2)
        {
            var p = new PerformanceEstimate();
            double s = r.WingAreaM2;
            double mass = r.EmptyMassKg + 0.5 * r.FuelMassKg;
            p.MassKg = System.Math.Round(mass);
            if (s <= 0.1 || mass <= 0 || d.Engines.Count == 0 || d.Engines.All(e => e.MaxThrustN <= 0 && !(e.PowerKw > 0)))
            {
                p.Note = s <= 0.1 ? "No wings, so no performance estimate." : "No engine thrust, so no performance estimate.";
                return p;
            }
            bool props = d.Engines.All(IsProp);
            bool hasAb = d.Engines.Any(e => !IsProp(e) && e.AfterburnerThrustN > e.MaxThrustN);
            double cd0 = (props ? 0.0055 : 0.0040) * System.Math.Max(wettedAreaM2, 2.2 * s) / s;
            double ar = r.MainAspectRatio > 0.5 ? r.MainAspectRatio : r.AspectRatio > 0.5 ? r.AspectRatio : 4;
            double e = System.Math.Max(0.6, System.Math.Min(0.9, 1.78 * (1 - 0.045 * System.Math.Pow(ar, 0.68)) - 0.64));
            double k = 1 / (System.Math.PI * e * ar);
            double w = mass * G;
            double gLimit = d.Handling?.GLimit > 0 ? d.Handling.GLimit : 9;
            p.ZeroLiftDrag = System.Math.Round(cd0, 4);
            p.InducedDragFactor = System.Math.Round(k, 4);
            p.GLimit = gLimit;

            double Drag(double v, double h, double n)
            {
                var (rho, a) = Atmosphere(h);
                double q = 0.5 * rho * v * v;
                double cl = n * w / (q * s);
                return q * s * (cd0 + WaveDrag(v / a, cd0) + k * cl * cl);
            }
            double StallSpeed(double h) => System.Math.Sqrt(2 * w / (Atmosphere(h).rho * s * ClMax));
            // Accelerate from just above the stall until thrust no longer beats drag: the first crossing is the top speed
            // (a plane can't push through a drag hump it can't beat).
            double TopSpeed(double h, bool ab)
            {
                double v = 1.05 * StallSpeed(h), top = 0;
                double vMax = 3.5 * Atmosphere(h).a;
                if (Thrust(d.Engines, v, h, ab) < Drag(v, h, 1)) return 0;
                for (; v < vMax; v += 1)
                {
                    if (Thrust(d.Engines, v, h, ab) < Drag(v, h, 1)) break;
                    top = v;
                }
                return top;
            }
            double Climb(double h, out double bestV)
            {
                double best = double.NegativeInfinity; bestV = 0;
                double top = TopSpeed(h, hasAb);
                if (top <= 0) return 0;
                for (double v = 1.1 * StallSpeed(h); v <= top; v += 2)
                {
                    double rate = (Thrust(d.Engines, v, h, hasAb) - Drag(v, h, 1)) * v / w;
                    if (rate > best) { best = rate; bestV = v; }
                }
                return System.Math.Max(0, best);
            }

            p.TopSpeedSeaLevelMs = System.Math.Round(TopSpeed(0, hasAb), 1);
            if (hasAb) p.TopSpeedDryMs = System.Math.Round(TopSpeed(0, false), 1);
            for (double h = 0; h <= 18000; h += 500)
            {
                double v = TopSpeed(h, hasAb);
                if (v <= 0) break;
                if (v > p.TopSpeedMs) { p.TopSpeedMs = System.Math.Round(v, 1); p.TopSpeedAltitudeM = h; p.TopSpeedMach = System.Math.Round(v / Atmosphere(h).a, 2); }
            }
            p.ClimbRateMs = System.Math.Round(Climb(0, out var bestClimbV), 1);
            p.BestClimbSpeedMs = System.Math.Round(bestClimbV, 1);
            for (double h = 0; h <= 20000; h += 250)
            {
                if (Climb(h, out _) < 0.5) break;
                p.CeilingM = h;
            }

            // Turns near the ground.
            {
                var (rho, _) = Atmosphere(0);
                double vs = StallSpeed(0), top = System.Math.Max(p.TopSpeedSeaLevelMs, vs);
                for (double v = 1.05 * vs; v <= top; v += 1)
                {
                    double q = 0.5 * rho * v * v;
                    double nLift = q * s * ClMax / w;
                    double spare = Thrust(d.Engines, v, 0, hasAb) / (q * s) - cd0 - WaveDrag(v / Atmosphere(0).a, cd0);
                    double nThrust = spare > 0 ? (q * s / w) * System.Math.Sqrt(spare / k) : 0;
                    double nSustained = System.Math.Min(System.Math.Min(nLift, nThrust), gLimit);
                    if (nSustained > 1)
                    {
                        double rate = G * System.Math.Sqrt(nSustained * nSustained - 1) / v * 180 / System.Math.PI;
                        if (rate > p.SustainedTurnDegS) { p.SustainedTurnDegS = System.Math.Round(rate, 1); p.SustainedTurnSpeedMs = v; p.SustainedTurnG = System.Math.Round(nSustained, 1); }
                    }
                    double nInstant = System.Math.Min(nLift, gLimit);
                    if (nInstant > 1)
                    {
                        double rate = G * System.Math.Sqrt(nInstant * nInstant - 1) / v * 180 / System.Math.PI;
                        if (rate > p.InstantTurnDegS) { p.InstantTurnDegS = System.Math.Round(rate, 1); p.CornerSpeedMs = v; }
                    }
                }
            }
            p.Note = "Estimates at half fuel and no weapons, for comparing designs; the game's own flight can differ.";
            return p;
        }
    }
}
