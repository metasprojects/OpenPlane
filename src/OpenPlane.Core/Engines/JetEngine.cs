using System;
using System.Linq;

namespace OpenPlane.Core.Engines
{
    using Math = System.Math;

    /// <summary>
    /// A jet engine worked out from its design: first the point it's made for (standing still at sea level), then any other speed, height and
    /// throttle by what a real engine can't change: its turbine passes a fixed amount of gas for its heat and pressure, and gives a fixed share of the
    /// heat as work. Checked against published engines of 1955 to 1995 (JetEngineTests).
    /// </summary>
    public sealed class JetEngine
    {
        private const double Sea = 101325, Day = 288.15, BurnShare = 0.995;
        /// <summary>The rough edges: losses by the year it was made (and by size: small engines leak more).</summary>
        private readonly double _burnLoss, _cool, _afterburn;
        private double _squeeze, _expand;
        private double _fan;                        // the fan's pressure ratio (1: a turbojet)
        private double _workCore, _workFan, _choke, _coreHeat, _fanHeat, _squeezeHeat;

        public JetDesign Design { get; }
        /// <summary>Low-bypass engines mix both streams before the nozzle; airliner engines have two nozzles.</summary>
        public bool Mixed { get; }
        public double FanPressure => _fan;
        /// <summary>The share of the core's air that cools the turbine.</summary>
        public double Cooling => _cool;
        /// <summary>Full power without the afterburner, standing still at sea level.</summary>
        public JetPoint Ground { get; }
        /// <summary>The same with the afterburner; null without one.</summary>
        public JetPoint? GroundWet { get; }
        /// <summary>The fan speed that gives a twentieth of its thrust on the ground: as slow as it turns.</summary>
        public double Idle { get; } = 0.45;

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, JetEngine> Made = new System.Collections.Concurrent.ConcurrentDictionary<string, JetEngine>();

        /// <summary>The engine of a design, worked out once for the same numbers. Don't change its design.</summary>
        public static JetEngine For(JetDesign design)
        {
            var d = design.Sane();
            string key = string.Join("|", new object?[] { d.AirflowKgS, d.Bypass, d.FanPressure, d.Pressure, d.TurbineK, d.AfterburnerK, d.OpenNozzle, d.Year, d.HotReserve, d.FanStages, d.CompressorStages, d.TurbineStages, d.Blades, d.Nozzle }.Select(v => Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture)));
            if (Made.Count > 200) Made.Clear();
            return Made.GetOrAdd(key, _ => new JetEngine(d));
        }

        public JetEngine(JetDesign design)
        {
            var d = Design = design.Sane();
            double x = Math.Max(0, Math.Min(1.15, (d.Year - 1950) / 50)), up = 1 - Math.Exp(-1.6 * x);
            double small = Math.Max(0, Math.Min(0.05, 0.017 * Math.Log(60 / Math.Max(1, d.AirflowKgS / (1 + d.Bypass)))));
            _squeeze = 0.83 + 0.085 * up / 0.8 - small; _expand = 0.84 + 0.07 * up / 0.8 - 0.8 * small;
            _burnLoss = 0.06 - 0.02 * x; _afterburn = 0.83 + 0.06 * x;
            _cool = Math.Min(0.25, Math.Max(0, (d.TurbineK - 1170 - 130 * x) / 1000 * (0.36 - 0.08 * x)));
            Mixed = d.Bypass > 0 && d.Bypass < 2;
            PickFan();
            // Rows of blades: the fewest its year could do it with, or the player's number. Fewer work harder and lose more.
            double each = Between(d.Year, Compressors), eachFan = Between(d.Year, Fans);
            int Rows(double pressure, double by) => Math.Max(1, (int)Math.Ceiling(Math.Log(Math.Max(1.01, pressure)) / Math.Log(by) - 0.02));
            int autoFan = _fan > 1 ? Rows(_fan, eachFan) : 0, autoCompressor = Rows(d.Pressure / _fan, each);
            FanStages = _fan > 1 ? d.FanStages ?? autoFan : 0; CompressorStages = d.CompressorStages ?? autoCompressor;
            double Work(double pressure, int rows, double by) { double r = Math.Pow(pressure, 1.0 / rows); return r > by ? -0.40 * (r - by) : 0.12 * Math.Min(0.12, by - r); }
            double better = Work(d.Pressure / _fan, CompressorStages, each) - Work(d.Pressure / _fan, autoCompressor, each);
            if (_fan > 1) better += 0.5 * (Work(_fan, FanStages, eachFan) - Work(_fan, autoFan, eachFan));
            _squeeze = Math.Max(0.5, Math.Min(0.94, _squeeze + better));
            MakePoint(true);
            var made = MakePoint(false);
            double drop = made.T4 - _workCore * made.T4 / GasModel.Cp(made.T4 * 0.9, 0.03), hotDrop = made.T4 - drop, coldDrop = Math.Max(0, drop - made.T5), hard = Between(d.Year, Turbines);
            int autoTurbine = Math.Max(1, (int)Math.Ceiling(hotDrop / hard - 0.05));
            TurbineStages = d.TurbineStages ?? autoTurbine;
            if (TurbineStages != autoTurbine)
            {
                // The same for the turbine: a row that has to give too much wastes gas, one with little to do is kinder to it.
                double Loaded(int rows) { double l = hotDrop / rows / hard; return l > 1 ? -0.07 * (l - 1) : 0.03 * (1 - l); }
                _expand = Math.Max(0.5, Math.Min(0.94, _expand + Loaded(TurbineStages) - Loaded(autoTurbine)));
                MakePoint(true); made = MakePoint(false);
            }
            FanTurbineStages = _fan <= 1 ? 0 : d.Bypass > 2.5 ? (int)Math.Round(2 + 0.5 * d.Bypass) : Math.Max(1, (int)Math.Ceiling(coldDrop / (0.45 * hard)));
            _extraRows = 0.35 * (FanStages - autoFan) * 0.045 + (CompressorStages - autoCompressor) * 0.012 + (TurbineStages - autoTurbine) * 0.05;
            _coreHeat = GasModel.H(made.T3) - GasModel.H(Day); _fanHeat = Math.Max(1, GasModel.H(made.T13) - GasModel.H(Day)); _madeT3 = made.T3; _madeP3 = made.P3;
            _squeezeHeat = (GasModel.H(made.T3) - GasModel.H(made.T13)) / made.T4;
            var right = JetDesign.Materials.First(m => m.MostK >= made.T3 * 1.08 || m.Id == "nickel"); var used = JetDesign.Materials.First(m => m.Id == (d.Blades ?? right.Id));
            Blades = used.Id; _metal = used.Weight / right.Weight;
            if (d.Blades == null) _mostT3 = made.T3 * 1.12; else _mostT3 = used.MostK;
            Ground = Run(0, 0);
            GroundWet = d.AfterburnerK > 0 ? Run(0, 0, afterburner: true) : null;
            double lo = 0.35, hi = 0.8;
            for (int i = 0; i < 18; i++) { double n = (lo + hi) / 2; if (AtSpeed(0, 0, n, false, null).ThrustN < 0.05 * Ground.ThrustN) lo = n; else hi = n; }
            Idle = hi;
        }
        private readonly double _madeT3, _madeP3, _mostT3, _extraRows, _metal;

        // What a row of blades could do, by year.
        private static readonly (double, double)[] Compressors = { (1950, 1.15), (1955, 1.165), (1970, 1.25), (1985, 1.29), (2000, 1.38), (2015, 1.45) };
        private static readonly (double, double)[] Fans = { (1955, 1.35), (1960, 1.4), (1980, 1.62), (1995, 1.75), (2015, 1.85) };
        private static readonly (double, double)[] Turbines = { (1950, 115), (1955, 125), (1970, 200), (1983, 390), (2000, 460) };
        internal static double Between(double at, (double x, double y)[] line)
        {
            if (at <= line[0].x) return line[0].y;
            for (int i = 1; i < line.Length; i++) if (at <= line[i].x) return line[i - 1].y + (line[i].y - line[i - 1].y) * (at - line[i - 1].x) / (line[i].x - line[i - 1].x);
            return line[^1].y;
        }

        /// <summary>Rows of blades: fan, compressor, the turbine that drives the compressor, the one that drives the fan.</summary>
        public int FanStages { get; }
        public int CompressorStages { get; }
        public int TurbineStages { get; }
        public int FanTurbineStages { get; }
        /// <summary>What the last compressor blades are made of (<see cref="JetDesign.Materials"/>), and how hot the air may get there (K).</summary>
        public string Blades { get; }
        public double MostCompressorK => _mostT3;

        /// <summary>The fan's pressure: mixed streams need the same pressure where they meet; two nozzles want the most thrust.</summary>
        private void PickFan()
        {
            var d = Design;
            if (d.Bypass <= 0) { _fan = 1; return; }
            if (d.FanPressure is double set) { _fan = set; return; }
            if (Mixed)
            {
                double lo = 1.2, hi = Math.Min(6.5, d.Pressure * 0.7);
                for (int i = 0; i < 40; i++) { _fan = (lo + hi) / 2; var p = MakePoint(false); if (p.P5 > p.P13 * 0.97) lo = _fan; else hi = _fan; }
                return;
            }
            double best = 0, at = 1.2;
            for (_fan = 1.2; _fan < Math.Min(4, d.Pressure * 0.7); _fan += 0.05)
            {
                var p = MakePoint(false);
                if (!(p.P5 > Sea * 1.15)) break;
                if (p.ThrustN > best) { best = p.ThrustN; at = _fan; }
            }
            _fan = at;
        }

        /// <summary>The point it's made for. <paramref name="keep"/>: remembers what a real engine keeps at every other point.</summary>
        private JetPoint MakePoint(bool keep)
        {
            var d = Design;
            double t13 = _fan > 1 ? GasModel.After(Day, _fan, 0, 1 / _squeeze) : Day, t3 = GasModel.After(t13, d.Pressure / _fan, 0, 1 / _squeeze);
            var p = new JetPoint { T2 = Day, P2 = Sea, AirKgS = d.AirflowKgS, CoreKgS = d.AirflowKgS / (1 + d.Bypass), T13 = t13, P13 = Sea * _fan, T3 = t3, P3 = Sea * d.Pressure, T4 = d.TurbineK / d.HotReserve, Speed = 1 };
            return Through(p, Sea, 0, false, false, keep);
        }

        /// <summary>From the burner to the nozzle. <paramref name="matched"/>: away from the point it's made for, where the turbines give their fixed share of heat as work.</summary>
        private JetPoint Through(JetPoint p, double outside, double speed, bool afterburner, bool matched, bool keep = false)
        {
            double f = FuelTo(p.T4, p.T3), p4 = p.P3 * (1 - _burnLoss), core = p.CoreKgS, hot = core * (1 - _cool), gas = hot * (1 + f), h4 = GasModel.H(p.T4, f), h3 = GasModel.H(p.T3);
            double t45 = GasModel.T(matched ? h4 - _workCore * p.T4 : h4 - core * (h3 - GasModel.H(p.T13)) / (0.995 * gas), f, p.T4 * 0.8);
            double p45 = p4 / GasModel.Ratio(t45, p.T4, f, 1 / _expand);
            // The cooling air comes back in behind the first turbine.
            double fm = hot * f / core, all = gas + core * _cool, tm = GasModel.T((gas * GasModel.H(t45, f) + core * _cool * h3) / all, fm, t45), hm = GasModel.H(tm, fm);
            double fanWork = p.AirKgS * (GasModel.H(p.T13) - GasModel.H(p.T2));
            p.T5 = GasModel.T(matched ? hm - _workFan * tm : hm - fanWork / (0.99 * all), fm, tm * 0.8);
            p.P5 = p.T5 < tm ? p45 / GasModel.Ratio(p.T5, tm, fm, 1 / _expand) : p45;
            if (keep)
            {
                _workCore = (h4 - GasModel.H(t45, f)) / p.T4; _workFan = p.T5 < tm ? (hm - GasModel.H(p.T5, fm)) / tm : 0;
                _choke = gas * Math.Sqrt(p.T4) / p4;
            }
            double by = p.AirKgS - core, flow = all, share = fm, wasFuel = hot * f;
            if (Mixed)
            {
                flow = all + by; share = wasFuel / (flow - wasFuel);
                p.TOut = GasModel.T((all * GasModel.H(p.T5, fm) + by * GasModel.H(p.T13)) / flow, share, p.T5); p.POut = (all * p.P5 + by * p.P13 * 0.97) / flow * 0.97;
            }
            else { p.TOut = p.T5; p.POut = p.P5 * (Design.AfterburnerK > 0 ? 0.95 : 0.985); }
            p.Fuel = wasFuel; p.Afterburner = false;
            if (afterburner && Design.AfterburnerK > p.TOut)
            {
                double f2 = share, had = GasModel.H(p.TOut, share) * (1 + share);
                for (int i = 0; i < 4; i++) f2 = Math.Min(0.066, (GasModel.H(Design.AfterburnerK, f2) * (1 + f2) - had) / (GasModel.FuelHeat * _afterburn) + share);
                p.Fuel += (f2 - share) * flow / (1 + share); flow *= (1 + f2) / (1 + share); share = f2;
                p.TOut = Design.AfterburnerK; p.POut *= 0.95; p.Afterburner = true;
            }
            bool opens = Design.OpenNozzle ?? Design.AfterburnerK > 0;
            var (v, extra) = GasModel.Leave(p.TOut, p.POut, outside, share, opens, Design.Nozzle == JetDesign.Flat ? 0.948 : 0.968);
            p.ExhaustMs = v; p.ThrustN = flow * (v + extra) - p.AirKgS * speed;
            if (by > 0 && !Mixed) { var (v2, extra2) = GasModel.Leave(p.T13, p.P13 * 0.985, outside, 0, false); p.ThrustN += by * (v2 + extra2); }
            return p;
        }

        /// <summary>Fuel for each kilogram of air to get this hot.</summary>
        private static double FuelTo(double t4, double t3)
        {
            double f = 0.02;
            for (int i = 0; i < 4; i++) f = Math.Max(0, (GasModel.H(t4, f) * (1 + f) - GasModel.H(t3)) / (GasModel.FuelHeat * BurnShare));
            return f;
        }

        /// <summary>
        /// The engine at a speed (Mach) and height (m). <paramref name="throttle"/>: 0 idles, 1 is all it has without the afterburner.
        /// <paramref name="recovery"/>: the share of the air's pressure its intake keeps; null is a good intake.
        /// </summary>
        public JetPoint Run(double mach, double altitude, double throttle = 1, bool afterburner = false, double? recovery = null)
        {
            double t = Math.Max(0, Math.Min(1, throttle));
            return AtSpeed(mach, altitude, Idle + (1 - Idle) * t, afterburner && Design.AfterburnerK > 0 && t >= 1, recovery);
        }

        /// <summary>What a good intake keeps of the air's pressure at a speed.</summary>
        public static double GoodIntake(double mach) => mach <= 1 ? 1 : Math.Max(0.2, 1 - 0.075 * Math.Pow(mach - 1, 1.35));

        private JetTable? _table;
        /// <summary>Its thrust and fuel at every speed and height.</summary>
        public JetTable Table => _table ??= new JetTable(this);

        /// <summary>At full throttle, without the afterburner and with it (the same twice for an engine that has none).</summary>
        internal (JetPoint dry, JetPoint wet) Both(double mach, double altitude)
        {
            var p = Matched(mach, altitude, 1, null, out double outside, out double speed);
            var dry = Through(p.Copy(), outside, speed, false, true);
            return (dry, Design.AfterburnerK > 0 ? Through(p, outside, speed, true, true) : dry);
        }

        private JetPoint AtSpeed(double mach, double altitude, double power, bool afterburner, double? recovery)
        {
            var p = Matched(mach, altitude, power, recovery, out double outside, out double speed);
            return Through(p, outside, speed, afterburner, true);
        }

        /// <summary>How hot, how fast and how squeezed it runs there, up to the burner.</summary>
        private JetPoint Matched(double mach, double altitude, double power, double? recovery, out double p0, out double v0)
        {
            mach = Math.Max(0, mach);
            double t0; (t0, p0) = GasModel.Air(altitude);
            double heat = 1 + 0.2 * mach * mach, t2 = t0 * heat, p2 = p0 * Math.Pow(heat, 3.5) * (recovery ?? GoodIntake(mach));
            v0 = mach * Math.Sqrt(1.4 * GasModel.R * t0);
            // Big fans turn faster than on the ground once they are up and moving.
            double most = 1 + 0.09 * Math.Min(1, Math.Max(0, (Design.Bypass - 1.5) / 2)) * Math.Min(1, mach + altitude / 11000), top = power * most, hot = _mostT3;
            double lo = 600, hi = Design.TurbineK;
            bool Fits(JetPoint p) => p.Speed <= top && p.T3 <= hot && p.P3 <= _madeP3 * 1.45;
            var best = Match(hi, t2, p2);
            if (!Fits(best))
                for (int i = 0; i < 20; i++)
                {
                    double t4 = (lo + hi) / 2; best = Match(t4, t2, p2);
                    if (Fits(best)) lo = t4; else hi = t4;
                }
            bool over = best.T3 > hot * 1.01 || (power >= 1 && best.Speed < 0.7);        // (heat holds it back so much that a real one would be past its limits)
            best.TooHot = over;
            return best;
        }

        /// <summary>Slow parts work worse.</summary>
        private static double Slow(double n) => Math.Max(0.45, 1 - 0.30 * Math.Pow(Math.Max(0, 1 - n), 1.3));

        /// <summary>With this much heat before the turbine: how fast the fan turns and how much air it brings, so that the turbines give just what fan and compressor take.</summary>
        private JetPoint Match(double t4, double t2, double p2)
        {
            double cold = Math.Sqrt(Day / t2), h2 = GasModel.H(t2);
            // (How much a turbine lets through goes by its heat and pressure.)
            (double t3, double p3, double core, double f) Core(double t13, double p13, double n)
            {
                double t3 = GasModel.T(GasModel.H(t13) + _squeezeHeat * t4, 0, t13 + 400), p3 = p13 * GasModel.Ratio(t13, t3, 0, _squeeze * Slow(n)), f = FuelTo(t4, t3);
                return (t3, p3, _choke * p3 * (1 - _burnLoss) / Math.Sqrt(t4) / ((1 - _cool) * (1 + f)), f);
            }
            if (_fan <= 1)
            {
                double t = GasModel.T(h2 + _squeezeHeat * t4, 0, t2 + 400), n = Math.Sqrt((GasModel.H(t) - h2) / _coreHeat) * cold;
                var c = Core(t2, p2, n);
                return new JetPoint { T2 = t2, P2 = p2, T13 = t2, P13 = p2, T3 = c.t3, P3 = c.p3, T4 = t4, CoreKgS = c.core, AirKgS = c.core, Speed = n };
            }
            double lo = 1.01, hi = _fan * 1.6;
            JetPoint? at = null;
            for (int i = 0; i < 22; i++)
            {
                double ratio = (lo + hi) / 2, n = Math.Sqrt((GasModel.H(GasModel.After(t2, ratio, 0, 1 / _squeeze)) - h2) / _fanHeat) * cold;
                double t13 = GasModel.After(t2, ratio, 0, 1 / (_squeeze * Slow(n))), p13 = p2 * ratio, air = Design.AirflowKgS * (n < 1 ? n : 1 + 0.7 * (n - 1)) * p2 / Sea * cold;
                var c = Core(t13, p13, n);
                double core = Math.Min(air * 0.98, c.core), gas = (1 - _cool) * (1 + c.f), t45 = t4 - _workCore * t4 / GasModel.Cp(t4 * 0.9, c.f), tm = (t45 * gas + c.t3 * _cool) / (gas + _cool);
                at = new JetPoint { T2 = t2, P2 = p2, T13 = t13, P13 = p13, T3 = c.t3, P3 = c.p3, T4 = t4, CoreKgS = core, AirKgS = air, Speed = n };
                if (core * (gas + _cool) * _workFan * tm * 0.99 > air * (GasModel.H(t13) - h2)) lo = ratio; else hi = ratio;
            }
            return at!;
        }

        // ---- How big and heavy (rules fitted to twenty real engines: weight mostly within 20 %, length within 16 %)

        /// <summary>Across the fan (or the compressor's front), m: 195 kg/s of air go through each square metre.</summary>
        public double FanM => Math.Sqrt(4 * Design.AirflowKgS / 195 / (1 - 0.35 * 0.35) / Math.PI);
        /// <summary>Across its thickest place (m).</summary>
        public double WidthM => 1.219 * Math.Pow(FanM, 0.872);
        public double LengthM => Math.Exp(-1.155 + 0.505 * Math.Log(CoreAir) + 0.086 * Math.Log(1 + Design.Bypass) + (Design.AfterburnerK > 0 ? 0.582 : 0) + 0.08 * Math.Log(Design.Pressure / 20) - 0.04 * (Design.Year - 1980) / 10) * (1 + 0.6 * _extraRows);
        public double WeightKg => Math.Exp(2.563 + 1.012 * Math.Log(CoreAir) + 0.565 * Math.Log(1 + Design.Bypass) + (Design.AfterburnerK > 0 ? 0.299 : 0) + 0.12 * Math.Log(Design.Pressure / 20) - 0.05 * (Design.Year - 1980) / 10)
            * (1 + _extraRows) * _metal * (Design.Nozzle == JetDesign.Moving ? 1.06 : Design.Nozzle == JetDesign.Flat ? 1.04 : 1);
        private double CoreAir => Design.AirflowKgS / (1 + Design.Bypass);
        /// <summary>From idle to full power (s): big fans and high pressures take longer.</summary>
        public double SpoolS => 2.2 + 1.3 * FanM + 0.045 * Design.Pressure;
    }
}
