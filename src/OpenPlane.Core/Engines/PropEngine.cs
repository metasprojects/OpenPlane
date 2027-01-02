using System;

namespace OpenPlane.Core.Engines
{
    using Math = System.Math;

    /// <summary>
    /// A piston engine, turboprop or electric motor worked out from its <see cref="PropDesign"/>. The pistons' maths was set by eleven engines of 1936 to 1965,
    /// from the O-200 to the R-3350: power at take-off within a twelfth of the published numbers, weight within a sixth. The turboprops' was set by eight, from the
    /// PT6A to the NK-12: most within a twentieth, weight within a tenth.
    /// </summary>
    public sealed class PropEngine
    {
        public PropDesign D { get; }
        /// <summary>Power on the propeller's shaft, standing still on the ground (kW).</summary>
        public double PowerKw { get; }
        /// <summary>The most it gives at any height (kW), and where (m).</summary>
        public double BestKw { get; }
        public double BestAtM { get; }
        /// <summary>Fuel at full power on the ground (kg/s); an electric motor burns none.</summary>
        public double FuelKgS { get; }
        public double WeightKg { get; }
        public double LengthM { get; }
        /// <summary>Across (m), without the propeller.</summary>
        public double WidthM { get; }
        /// <summary>The propeller's turns a minute.</summary>
        public double PropRpm { get; }
        public double TipMs => PropRpm * Math.PI * D.PropM / 60;
        /// <summary>Thrust standing still on the ground (N).</summary>
        public double ThrustN { get; }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, PropEngine> Made = new System.Collections.Concurrent.ConcurrentDictionary<string, PropEngine>();

        /// <summary>The engine of a design, worked out once for the same numbers. Don't change its design.</summary>
        public static PropEngine For(PropDesign design)
        {
            string key = Newtonsoft.Json.JsonConvert.SerializeObject(design.Sane());
            if (Made.Count > 200) Made.Clear();
            return Made.GetOrAdd(key, _ => new PropEngine(design));
        }

        public PropEngine(PropDesign design)
        {
            D = design.Sane();
            (PowerKw, FuelKgS) = At(0, 0);
            for (double h = 0; h <= 12000; h += 250) { double p = At(h, 0).Kw; if (p > BestKw + 1e-6) { BestKw = p; BestAtM = h; } }
            double turns = D.Kind == PropDesign.Piston ? D.Rpm : D.Kind == PropDesign.Electric ? 2400 : 30000 / Math.Sqrt(Math.Max(0.3, D.AirflowKgS));
            PropRpm = D.Gear is double g ? turns * g : D.Kind == PropDesign.Piston && Propeller.GoodRpm(D.PropM) >= D.Rpm * 0.93 ? D.Rpm : Math.Min(turns, Propeller.GoodRpm(D.PropM));
            (WeightKg, LengthM, WidthM) = Size();
            ThrustN = Thrust(0, 0);
        }

        /// <summary>Shaft power (kW) and fuel (kg/s) at full throttle, at a height (m) and speed (m/s).</summary>
        public (double Kw, double Fuel) At(double height, double v)
        {
            var (t, p, sound) = Air(height); double m = v / sound, ram = 1 + 0.2 * m * m;
            // The air a plane runs into is squeezed on its way in; scoops keep about 80 % of that.
            double t0 = t * ram, p0 = p * (1 + 0.8 * (Math.Pow(ram, 3.5) - 1));
            if (D.Kind == PropDesign.Electric) return (D.MotorKw, 0);
            return D.Kind == PropDesign.Turboprop ? Turbine(t0, p0, p, v) : Pistons(t0, p0, p);
        }

        /// <summary>Thrust (N) at a height (m) and speed (m/s), with a share of its full power.</summary>
        public double Thrust(double height, double v, double share = 1)
        {
            var (t, p, sound) = Air(height); double rho = p / (287.05 * t), push = 0;
            if (D.Kind == PropDesign.Turboprop) push = JetPush(height, v) * share;
            return Propeller.Thrust(At(height, v).Kw * 1000 * share, D.PropM, D.Blades, TipMs, v, rho, sound) + push;
        }

        /// <summary>Pistons: the pressure in the inlet pipe at full throttle (atmospheres).</summary>
        public double Pipe(double height)
        {
            if (D.Kind != PropDesign.Piston) return 0;
            double p = Air(height).P / 101325; return D.Blower == PropDesign.NoBlower ? p * 0.97 : Math.Min(D.Boost, p * Math.Max(1, D.Boost / (Air(D.BoostToM).P / 101325)));
        }

        internal static (double T, double P, double Sound) Air(double h)
        {
            double t = 288.15 - 0.0065 * Math.Min(Math.Max(h, 0), 11000), p = 101325 * Math.Pow(t / 288.15, 5.2559);
            if (h > 11000) p *= Math.Exp(-(h - 11000) / 6341.6);
            return (t, p, Math.Sqrt(1.4 * 287.05 * t));
        }

        // Fitted to the eleven engines (see the class): heat to work, blower losses, filling, rubbing, how much a tighter squeeze helps, what a charge cooler takes out.
        private const double Work = 0.769, BlowerGood = 0.80, Fill = 0.843, Rub = 0.845, SqueezeHelps = 0.375, Cooler = 0.302;

        private (double, double) Pistons(double t, double p0, double outside)
        {
            const double atm = 101325; double p = p0 / atm, back = outside / atm, turns = D.Rpm / 120, swept = D.SweptM3;
            double full = 1, made = 1, work = 1, pipe = p * 0.97;
            if (D.Blower != PropDesign.NoBlower)
            {
                double top = Air(D.BoostToM).P / atm; full = Math.Max(1, D.Boost / top);
                pipe = Math.Min(D.Boost, p * full); made = full; work = full;
                if (D.Blower == PropDesign.Slipping) { made = Math.Min(full, Math.Max(1, D.Boost / p)); work = made * 1.06; }
                else if (D.Blower == PropDesign.TwoSpeed)
                {
                    // The low gear reaches the same pressure a good deal lower down; it changes up where the high one gives more.
                    double low = Math.Max(1, D.Boost / (Air(D.BoostToM * 0.45).P / atm));
                    var a = Cylinder(t, Math.Min(D.Boost, p * low), low, low, back, turns, swept); var b = Cylinder(t, pipe, full, full, back, turns, swept);
                    return a.Kw >= b.Kw ? a : b;
                }
                else if (D.Blower == PropDesign.Turbo) { work = Math.Min(full, 1.75); made = Math.Max(work, Math.Min(full, Math.Max(1, D.Boost / p))); }
            }
            return Cylinder(t, pipe, made, work, back, turns, swept);
        }

        private (double Kw, double Fuel) Cylinder(double t, double pipe, double made, double work, double back, double turns, double swept)
        {
            const double atm = 101325;
            double warm = t + t * (Math.Pow(made, 0.286) - 1) / BlowerGood * (D.ChargeCooler ? 1 - Cooler : 1) + 8;
            double fill = Fill * (D.Squeeze - Math.Pow(back / Math.Max(0.02, pipe), 0.714)) / (D.Squeeze - 1);
            double air = Math.Max(0, fill) * pipe * atm / (287.05 * warm) * swept * turns;
            // An air-cooled engine under boost is kept cool with extra fuel, which costs some power. Later engines burn better.
            double extra = D.WaterCooled ? 0 : Math.Max(0, pipe - 1.3), rich = 1 - 0.15 * extra, late = 1 + 0.0012 * Math.Max(-20, Math.Min(60, D.Year - 1945));
            double gas = air * 2.95e6 * Work * rich * late * (1 - Math.Pow(D.Squeeze, -SqueezeHelps)) + (pipe - back) * atm * swept * turns * 0.8;
            double k = D.Rpm / 1000, rub = (0.97 + 0.15 * k + 0.05 * k * k) * Rub * 1e5 * swept * turns * (1 + 0.12 * (pipe - 1));
            double kw = (gas - rub - air * 1005 * t * (Math.Pow(work, 0.286) - 1) / BlowerGood) / 1000;
            return kw > 0 ? (kw, air * (0.080 + 0.03 * extra)) : (0, air * 0.04);
        }

        // ------------------------------------------------------------------ turboprop

        private double Late => Math.Max(0, Math.Min(1, (D.Year - 1950) / 60));

        /// <summary>The gas on its way through a turboprop: power for the shaft, fuel, and what is left to push.</summary>
        private (double Kw, double Fuel, double Air, double Jet) Gas(double t0, double p0, double outside)
        {
            const double cp = 1005, hot = 1150, g = 0.286, gh = 0.249;
            var (ts, ps, _) = (288.15, 101325.0, 0.0);
            // It keeps its turbine heat; the air it swallows follows the pressure outside and thins out when it's warm.
            double squeeze = Math.Max(1.5, 1 + (D.Pressure - 1) * Math.Pow(ts / t0, 1.3)), air = D.AirflowKgS * p0 / ps * Math.Sqrt(ts / t0) * Math.Pow(squeeze / D.Pressure, 0.45);
            double small = Math.Exp(-D.AirflowKgS / 4), good = 0.76 - 0.061 * small, turbine = 0.90 + 0.05 * Late - 0.013 * small;   // small ones leak more round their blades
            double t3 = t0 * (1 + (Math.Pow(squeeze, g) - 1) / good), cool = Math.Max(0, (D.TurbineK - 1150) / 1000 * (0.051 - 0.02 * Late));
            double t4 = Math.Max(t3 + 50, D.TurbineK), burn = (hot * (t4 - 288) - cp * (t3 - 288)) / (0.985 * 43.1e6);
            double p4 = p0 * squeeze * 0.94, pushed = 1.06 * outside;                // a little pressure is left for the exhaust pipe
            double drop = Math.Max(0, 1 - Math.Pow(pushed / p4, gh)) * turbine, taken = hot * t4 * drop * (1 + burn) * (1 - cool), needs = cp * (t3 - t0) / 0.99;
            return (Math.Max(0, taken - needs) * air * 0.97 / 1000, air * burn * (1 - cool), air, Math.Sqrt(Math.Max(0, 2 * hot * t4 * (1 - drop) * (1 - Math.Pow(outside / pushed, gh)))));
        }

        private (double, double) Turbine(double t0, double p0, double outside, double v) { var g = Gas(t0, p0, outside); return (g.Kw, g.Fuel); }

        private double JetPush(double h, double v)
        {
            var (t, p, sound) = Air(h); double m = v / sound, ram = 1 + 0.2 * m * m; var g = Gas(t * ram, p * (1 + 0.8 * (Math.Pow(ram, 3.5) - 1)), p);
            return g.Air * (g.Jet * 0.95 - v);
        }

        // ------------------------------------------------------------------ size and weight

        private (double Kg, double Long, double Wide) Size()
        {
            if (D.Kind == PropDesign.Electric)
            {
                double per = 1.2 + 3.8 * Math.Max(0, Math.Min(1, (D.Year - 1995) / 30)), kg = D.MotorKw / per, wide = 0.115 * Math.Pow(kg, 0.36);
                return (kg, wide * 0.55, wide);
            }
            if (D.Kind == PropDesign.Turboprop)
            {
                double kg = 37.2 * Math.Pow(D.AirflowKgS, 1.066) * Math.Pow(D.Pressure / 10, -0.12) * Math.Exp(0.532 * Late), wide = 0.29 * Math.Pow(D.AirflowKgS, 0.40);
                return (kg, 1.05 * Math.Pow(D.AirflowKgS, 0.38), wide);
            }
            double litres = D.SweptM3 * 1000, top = D.Blower == PropDesign.NoBlower ? 1 : D.Boost / (Air(D.BoostToM).P / 101325);
            double weight = 20.05 * Math.Pow(litres, 1.048) * Math.Pow(Math.Max(1, Math.Min(top, 4)), -0.134) * Math.Pow(D.Rpm / 2700, 1.42);
            double b = D.BoreM, s = D.StrokeM; int n = D.Cylinders;
            switch (D.Layout)
            {
                case PropDesign.Radial: int rings = n <= 9 ? 1 : n <= 18 ? 2 : 4; return (weight, 0.55 + rings * (b + 0.10) + (D.Blower == PropDesign.NoBlower ? 0 : 0.25), 2 * (s * 2.05 + b * 1.15 + 0.12));
                case PropDesign.Flat: return (weight, 0.28 + n / 2 * (b + 0.045), 2 * (s * 1.9 + b * 0.9 + 0.09));
                case PropDesign.Line: return (weight, 0.35 + n * (b + 0.03), b + 0.30);
                default: return (weight, 0.60 + n / 2 * (b + 0.035) + (D.Blower == PropDesign.NoBlower ? 0 : 0.30), 2 * (s * 1.45 + b * 0.55) * 0.95);
            }
        }
    }
}
