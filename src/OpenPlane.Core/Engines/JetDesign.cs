using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenPlane.Core.Engines
{
    using Math = System.Math;

    /// <summary>The numbers a jet engine is made from. Everything else (thrust, fuel, size, weight) follows from them: <see cref="JetEngine"/>.</summary>
    public sealed class JetDesign
    {
        public string Name { get; set; } = "Engine";
        /// <summary>Air through the whole engine, standing still at sea level (kg/s): how big it is.</summary>
        public double AirflowKgS { get; set; } = 70;
        /// <summary>How much air goes around the core for each kilogram through it; 0 is a turbojet.</summary>
        public double Bypass { get; set; } = 0.4;
        /// <summary>How much the fan squeezes the air; null lets the engine pick what fits its bypass.</summary>
        public double? FanPressure { get; set; }
        /// <summary>How much the air is squeezed before it burns, fan and compressor together.</summary>
        public double Pressure { get; set; } = 25;
        /// <summary>How hot the gas may get before the turbine (K).</summary>
        public double TurbineK { get; set; } = 1650;
        /// <summary>How hot the afterburner makes the exhaust (K); 0 is no afterburner.</summary>
        public double AfterburnerK { get; set; }
        /// <summary>The nozzle widens again after its throat (for fast planes); null: with an afterburner, yes.</summary>
        public bool? OpenNozzle { get; set; }
        /// <summary>When it was made: later engines lose less, and their turbines need less cooling.</summary>
        public double Year { get; set; } = 1990;
        /// <summary>Above 1 it holds some turbine heat back on the ground, so that it still pulls when fast air heats it up (1 to 1.2).</summary>
        public double HotReserve { get; set; } = 1;

        /// <summary>Rows of blades in the fan, the compressor and the turbine behind the burner; null picks what its year could do with the least.</summary>
        public int? FanStages { get; set; }
        public int? CompressorStages { get; set; }
        public int? TurbineStages { get; set; }
        /// <summary>What the last compressor blades are made of: aluminium, steel, titanium or nickel; null picks one that stands the heat.</summary>
        public string? Blades { get; set; }
        public const string Round = "round", Moving = "moving", Flat = "flat";
        /// <summary>round, moving (turns the thrust for tight turns) or flat (harder to see, a little weaker).</summary>
        public string Nozzle { get; set; } = Round;

        /// <summary>Blade materials: how hot they may get (K), what they do to the weight.</summary>
        public static readonly (string Id, string Name, double MostK, double Weight)[] Materials =
        {
            ("aluminium", "Aluminium", 480, 0.96), ("steel", "Steel", 720, 1.05), ("titanium", "Titanium", 873, 1), ("nickel", "Nickel alloy", 1010, 1.06),
        };

        /// <summary>The same with every number inside what this maths can stand.</summary>
        public JetDesign Sane()
        {
            double In(double v, double a, double b, double other) => double.IsNaN(v) || double.IsInfinity(v) ? other : Math.Max(a, Math.Min(b, v));
            var d = (JetDesign)MemberwiseClone();
            d.AirflowKgS = In(AirflowKgS, 0.5, 2500, 70); d.Bypass = In(Bypass, 0, 12, 0); if (d.Bypass < 0.05) d.Bypass = 0;
            d.Pressure = In(Pressure, 3, 60, 20); d.Year = In(Year, 1945, 2040, 1990); d.HotReserve = In(HotReserve, 1, 1.25, 1);
            d.TurbineK = In(TurbineK, 950, 2200, 1500); d.AfterburnerK = AfterburnerK > 0 ? In(AfterburnerK, 1400, 2300, 1950) : 0;
            int? Rows(int? v, int most) => v is int n ? Math.Max(1, Math.Min(most, n)) : (int?)null;
            d.FanStages = d.Bypass > 0 ? Rows(FanStages, 6) : null; d.CompressorStages = Rows(CompressorStages, 20); d.TurbineStages = Rows(TurbineStages, 4);
            if (!Materials.Any(m => m.Id == Blades)) d.Blades = null;
            if (Nozzle != Moving && Nozzle != Flat) d.Nozzle = Round;
            if (FanPressure is double f) d.FanPressure = In(f, 1.1, Math.Min(6.5, d.Pressure * 0.75), 2);
            return d;
        }
    }

    /// <summary>What an engine does at one speed, height and throttle.</summary>
    public sealed class JetPoint
    {
        public double ThrustN { get; internal set; }
        /// <summary>kg/s.</summary>
        public double Fuel { get; internal set; }
        /// <summary>Fuel for its thrust (g/s for each kN).</summary>
        public double Thirst => ThrustN > 1 ? Fuel / ThrustN * 1e6 : 0;
        public double AirKgS { get; internal set; }
        public double CoreKgS { get; internal set; }
        /// <summary>The fan's speed against its speed at full power on the ground, both for the air they meet.</summary>
        public double Speed { get; internal set; }
        /// <summary>Temperatures (K) on the way through: in, after the fan, after the compressor, before the turbine, after it, out of the nozzle's front.</summary>
        public double T2 { get; internal set; }
        public double T13 { get; internal set; }
        public double T3 { get; internal set; }
        public double T4 { get; internal set; }
        public double T5 { get; internal set; }
        public double TOut { get; internal set; }
        /// <summary>Pressures (Pa) at the same places.</summary>
        public double P2 { get; internal set; }
        public double P13 { get; internal set; }
        public double P3 { get; internal set; }
        public double P5 { get; internal set; }
        public double POut { get; internal set; }
        /// <summary>How fast the (hot) exhaust leaves (m/s).</summary>
        public double ExhaustMs { get; internal set; }
        public bool Afterburner { get; internal set; }
        /// <summary>The compressor gets hotter than it can stand: too fast for this engine this low.</summary>
        public bool TooHot { get; internal set; }
        internal JetPoint Copy() => (JetPoint)MemberwiseClone();
    }
}
