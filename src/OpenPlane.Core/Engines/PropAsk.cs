using System;
using System.Linq;

namespace OpenPlane.Core.Engines
{
    using Math = System.Math;

    /// <summary>The easy way to an engine with a propeller: what it's for, how much power, how high, how old. <see cref="Answer"/> works out the rest.</summary>
    public sealed class PropAsk
    {
        public const string Light = "light", Trainer = "trainer", Fighter = "fighter", Cargo = "cargo", Racer = "racer";
        public string Kind { get; set; } = PropDesign.Piston;
        public string Use { get; set; } = Fighter;
        /// <summary>Power at take-off (kW).</summary>
        public double PowerKw { get; set; } = 1000;
        /// <summary>0: strongest near the ground, 1: strongest up high.</summary>
        public double High { get; set; } = 0.5;
        public double Year { get; set; } = 1942;
        /// <summary>Piston: how the cylinders stand; null picks what suits the power and the year.</summary>
        public string? Layout { get; set; }

        private static readonly (double, double)[] Boosts = { (1915, 1), (1925, 1.05), (1935, 1.25), (1940, 1.45), (1945, 1.85), (1950, 2) };
        private static readonly (double, double)[] Heat = { (1945, 1050), (1955, 1150), (1965, 1290), (1980, 1360), (1995, 1450), (2010, 1520), (2030, 1620) };
        private static readonly (double, double)[] Squeeze = { (1945, 5), (1955, 7.5), (1965, 9.5), (1985, 14), (2005, 20), (2030, 26) };

        public PropDesign Answer()
        {
            double In(double v, double a, double b, double other) => double.IsNaN(v) || double.IsInfinity(v) ? other : Math.Max(a, Math.Min(b, v));
            double kw = In(PowerKw, 5, 12000, 1000), high = In(High, 0, 1, 0.5), year = In(Year, 1910, 2040, 1942); bool fast = Use == Fighter || Use == Racer;
            var d = new PropDesign { Kind = Kind, Year = year };
            if (Kind == PropDesign.Turboprop) { d.Year = year = Math.Max(1945, year); d.TurbineK = Math.Round(JetEngine.Between(year, Heat)); d.Pressure = Math.Round(JetEngine.Between(year, Squeeze) * (kw < 1000 ? 0.75 : 1), 1); }
            else if (Kind == PropDesign.Electric) d.MotorKw = Math.Round(kw, 1);
            else
            {
                d.Kind = PropDesign.Piston; bool small = kw < 330 && !fast;
                d.Layout = Layout ?? (small ? year < 1930 ? PropDesign.Radial : PropDesign.Flat : fast && Use != Racer && kw > 1450 && year < 1946 ? PropDesign.Radial : fast ? PropDesign.Vee : PropDesign.Radial);
                d.Boost = small ? 1 : Math.Round(JetEngine.Between(year, Boosts) * (fast ? 1 : 0.88), 2);
                d.Blower = d.Boost < 1.04 ? PropDesign.NoBlower : high > 0.75 && year >= 1938 ? PropDesign.Turbo : high > 0.35 && year >= 1939 ? PropDesign.TwoSpeed : PropDesign.Geared;
                d.BoostToM = d.Blower == PropDesign.NoBlower ? 0 : Math.Round((500 + 8500 * high) / 100) * 100; d.ChargeCooler = d.BoostToM > 5500 && year >= 1940;
                d.Squeeze = small ? year < 1940 ? 5.6 : 8.2 : year < 1930 ? 5.3 : 6.6; d.Rpm = d.Layout == PropDesign.Radial ? 2500 : small ? 2700 : year < 1930 ? 1900 : 2900;
            }
            d.PropM = 3; d = d.Sane();
            // Size it until the power is right: more air, or more and bigger cylinders.
            for (int i = 0; i < 14 && d.Kind != PropDesign.Electric; i++)
            {
                double now = Math.Max(0.1, new PropEngine(d).PowerKw), by = Math.Max(0.3, Math.Min(3, kw / now)); if (Math.Abs(by - 1) < 0.002) break;
                if (d.Kind == PropDesign.Turboprop) { d.AirflowKgS = Math.Max(0.3, Math.Min(80, d.AirflowKgS * by)); continue; }
                double swept = d.SweptM3 * by, litres = swept * 1000;
                int n = d.Layout == PropDesign.Radial ? litres < 9 ? 5 : litres < 14 ? 7 : litres < 32 ? 9 : litres < 43 ? 14 : litres < 60 ? 18 : 28
                    : d.Layout == PropDesign.Flat ? litres < 1.5 ? 2 : litres < 6.4 ? 4 : litres < 10.5 ? 6 : 8 : d.Layout == PropDesign.Line ? litres < 6.5 ? 4 : litres < 16 ? 6 : 8 : litres < 11 ? 8 : 12;
                double shape = d.Layout == PropDesign.Flat ? 0.88 : 1.1, bore = Math.Pow(swept / n / (Math.PI / 4 * shape), 1.0 / 3);
                d.Cylinders = n; d.BoreM = Math.Max(0.03, Math.Min(0.2, bore)); d.StrokeM = Math.Max(0.03, Math.Min(0.22, bore * shape));
            }
            // A propeller as wide as fits the power: wide and slow for slow planes, smaller for fast ones.
            // (kW on each square metre it sweeps: a T-6 Texan II 170, a PC-9 150, a T-6 Texan 76, a Cessna Caravan 88)
            double load = Use == Cargo ? 210 : fast ? 165 : Use == Trainer ? Kind == PropDesign.Turboprop ? 145 : 80 : Kind == PropDesign.Turboprop ? 90 : 75, wide = Math.Sqrt(kw / load * 4 / Math.PI); if (kw < 330 && !fast) wide = Math.Max(0.5, 1.93 * Math.Pow(kw / 134, 0.25));
            d.PropM = Math.Round(Math.Min(6.2, wide), 2); double each = kw / (d.PropM * d.PropM);
            d.Blades = each < 42 ? 2 : each < 85 || year < 1935 ? 3 : each < 150 || year < 1990 ? 4 : each < 260 ? 6 : 8;
            d.AirflowKgS = Math.Round(d.AirflowKgS, 2); d.BoreM = Math.Round(d.BoreM, 4); d.StrokeM = Math.Round(d.StrokeM, 4);
            return d.Sane();
        }
    }
}
