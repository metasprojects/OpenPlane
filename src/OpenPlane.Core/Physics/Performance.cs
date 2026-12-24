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
        /// <summary>How far it flies on 95 % of its fuel at its best speed and height, unarmed (km); and that speed and height.</summary>
        public double RangeKm { get; set; }
        public double RangeSpeedMs { get; set; }
        public double RangeAltitudeM { get; set; }
        /// <summary>How long it stays up on that fuel at its thriftiest (minutes).</summary>
        public double EnduranceMin { get; set; }
        /// <summary>The g limit used (the plane's own, or 9 when it has none set).</summary>
        public double GLimit { get; set; }
        /// <summary>The drag numbers behind it, for the curious: zero-lift drag coefficient and the induced drag factor.</summary>
        public double ZeroLiftDrag { get; set; }
        public double InducedDragFactor { get; set; }
        /// <summary>The most shock drag its shape gives it (a drag coefficient, just past the speed of sound), from the area rule.</summary>
        public double ShockDragPeak { get; set; }
        /// <summary>The mass used: empty plus half the fuel.</summary>
        public double MassKg { get; set; }
        public string Note { get; set; } = "";
    }

    /// <summary>
    /// Point performance from a simple drag polar: zero-lift drag from the skin area (equivalent skin friction 0.004 for
    /// jets, 0.0055 for propeller planes), induced drag with an Oswald factor from the aspect ratio, and shock
    /// drag from the plane's own shape above Mach 0.85 (the area rule). Jet thrust falls with air density^0.7; a propeller gives 80 % of its power as thrust, up to
    /// its static thrust. International Standard Atmosphere. Clean lift coefficient as the stall speed uses it.
    /// Estimates for comparing designs, not the game's own numbers; self-test flights can calibrate them later.
    /// </summary>
    public static class Performance
    {
        private const double G = FlightModel.Gravity;
        private const double Rho0 = FlightModel.SeaLevelDensity;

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
            double total = 0;
            foreach (var e in engines) total += ThrustOf(e, v, h, afterburner);
            return total;
        }

        /// <summary>One engine's thrust at a speed and height.</summary>
        public static double ThrustOf(EngineDef e, double v, double h, bool afterburner)
        {
            var (rho, a) = Atmosphere(h);
            double sigma = rho / Rho0;
            {
                if (IsProp(e) && e.PowerKw is > 0)
                {
                    // Pistons lose power faster than the air thins (Gagg-Ferrar: none left near 16 km); turboprops slower.
                    double lapse = e.Type == "electric-prop" ? 1 : e.Type == "turboprop" ? System.Math.Pow(sigma, 0.7) : System.Math.Max(0, 1.132 * sigma - 0.132);
                    double p = e.PowerKw.Value * 1000 * lapse;
                    double d = e.PropDiameterM is > 0 ? e.PropDiameterM.Value : 2.5;
                    double disc = System.Math.PI * d * d / 4;
                    double staticThrust = 0.85 * System.Math.Pow(p * p * 2 * rho * disc, 1.0 / 3);
                    return System.Math.Min(staticThrust, 0.8 * p / System.Math.Max(v, 1));
                }
                else
                {
                    double t = afterburner && e.AfterburnerThrustN > e.MaxThrustN ? e.AfterburnerThrustN : e.MaxThrustN;
                    return e.Type == EngineCurves.Booster ? t * EngineCurves.Share(e.Type, v / a) : t * EngineCurves.Share(e.Type, v / a) * System.Math.Pow(sigma, 0.7);
                }
            }
        }

        /// <summary>The Mach number shock drag starts at.</summary>
        public const double ShockFrom = 0.85;

        /// <summary>How much of its peak the shock drag has at a speed: rising from Mach 0.85, most at 1.05, then falling off slowly.</summary>
        public static double ShockShare(double mach)
        {
            const double peakAt = 1.05;
            if (mach <= ShockFrom) return 0;
            if (mach <= peakAt) { double x = (mach - ShockFrom) / (peakAt - ShockFrom); return x * x; }
            return System.Math.Sqrt(peakAt / mach);
        }

        /// <summary>
        /// The peak of the shock drag (a coefficient on the wing area): the area rule's, less the sixth or so that real planes
        /// come out below it (an F-16 has about 0.026), and never far from the skin's own drag. Without a body to slice, 1.3 times that.
        /// </summary>
        public static double ShockPeak(AreaRule? area, double wingAreaM2, double cd0)
            => area == null || !(area.DragAreaM2 > 0) || !(wingAreaM2 > 0.1) ? 1.3 * cd0
             : System.Math.Max(0.5 * cd0, System.Math.Min(6 * cd0, 0.85 * area.DragAreaM2 / wingAreaM2));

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
            var engines = d.Engines.ToList();
            if (r.BoosterN > 0) engines.Add(new EngineDef { Type = EngineCurves.Booster, MaxThrustN = r.BoosterN });
            bool props = d.Engines.All(IsProp);
            bool hasAb = d.Engines.Any(e => !IsProp(e) && e.AfterburnerThrustN > e.MaxThrustN);
            double cd0 = (props ? 0.0055 : 0.0040) * System.Math.Max(wettedAreaM2, 2.2 * s) / s;
            double ar = r.MainAspectRatio > 0.5 ? r.MainAspectRatio : r.AspectRatio > 0.5 ? r.AspectRatio : 4;
            double e = System.Math.Max(0.6, System.Math.Min(0.9, 1.78 * (1 - 0.045 * System.Math.Pow(ar, 0.68)) - 0.64));
            double k = 1 / (System.Math.PI * e * ar);
            double shock = ShockPeak(r.Area, s, cd0);
            double w = mass * G;
            double gLimit = d.Handling?.GLimit > 0 ? d.Handling.GLimit : 9;
            p.ZeroLiftDrag = System.Math.Round(cd0, 4);
            p.InducedDragFactor = System.Math.Round(k, 4);
            p.GLimit = gLimit;
            p.ShockDragPeak = System.Math.Round(shock, 5);

            double Drag(double v, double h, double n)
            {
                var (rho, a) = Atmosphere(h);
                double q = 0.5 * rho * v * v;
                double cl = n * w / (q * s);
                return q * s * (cd0 + shock * ShockShare(v / a) + k * cl * cl);
            }
            double StallSpeed(double h) => System.Math.Sqrt(2 * w / (Atmosphere(h).rho * s * r.MostLift));
            // Accelerate from just above the stall until thrust no longer beats drag: the first crossing is the top speed
            // (a plane can't push through a drag hump it can't beat).
            double TopSpeed(double h, bool ab)
            {
                double v = 1.05 * StallSpeed(h), top = 0;
                double vMax = 3.5 * Atmosphere(h).a;
                if (Thrust(engines, v, h, ab) < Drag(v, h, 1)) return 0;
                for (; v < vMax; v += 1)
                {
                    if (Thrust(engines, v, h, ab) < Drag(v, h, 1)) break;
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
                    double rate = (Thrust(engines, v, h, hasAb) - Drag(v, h, 1)) * v / w;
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

            // Cruise: the speed and height that take a kilogram of fuel furthest, and the ones that make it last longest.
            if (r.FuelMassKg > 0)
            {
                double furthest = 0, longest = 0, fuel = 0.95 * r.FuelMassKg;
                for (double h = 0; h <= p.CeilingM; h += 1000)
                {
                    double top = TopSpeed(h, false), a = Atmosphere(h).a;
                    for (double v = 1.15 * StallSpeed(h); v <= top; v += 3)
                    {
                        double need = Drag(v, h, 1), have = 0, burn = 0;
                        foreach (var e2 in engines)
                        {
                            double t = ThrustOf(e2, v, h, false);
                            have += t;
                            burn += t * EngineCurves.Burn(e2.Type, v / a, false) * (IsProp(e2) ? v / 0.8 : 1);
                        }
                        if (have < need || !(burn > 0)) continue;
                        double flow = burn * need / have;
                        if (v / flow > furthest) { furthest = v / flow; p.RangeSpeedMs = System.Math.Round(v, 1); p.RangeAltitudeM = h; }
                        longest = System.Math.Max(longest, 1 / flow);
                    }
                }
                p.RangeKm = System.Math.Round(furthest * fuel / 1000);
                p.EnduranceMin = System.Math.Round(longest * fuel / 60);
            }

            // Turns near the ground.
            {
                var (rho, _) = Atmosphere(0);
                double vs = StallSpeed(0), top = System.Math.Max(p.TopSpeedSeaLevelMs, vs);
                for (double v = 1.05 * vs; v <= top; v += 1)
                {
                    double q = 0.5 * rho * v * v;
                    double nLift = q * s * r.MostLift / w;
                    double spare = Thrust(engines, v, 0, hasAb) / (q * s) - cd0 - shock * ShockShare(v / Atmosphere(0).a);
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
