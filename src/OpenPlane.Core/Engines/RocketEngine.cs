using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenPlane.Core.Engines
{
    using Math = System.Math;

    /// <summary>What a rocket engine is made from. It carries its own oxygen, so it works at any height and speed, but drinks its tanks empty in minutes.</summary>
    public sealed class RocketDesign
    {
        /// <summary>One of <see cref="RocketEngine.Mixes"/>.</summary>
        public string Mix { get; set; } = "peroxide-kerosene";
        /// <summary>Pressure where it burns (bar), and how wide the throat behind that is (m).</summary>
        public double PressureBar { get; set; } = 30;
        public double ThroatM { get; set; } = 0.07;
        /// <summary>How many times wider in area the bell's end is than its throat. Wide bells suit thin air.</summary>
        public double Bell { get; set; } = 8;
        /// <summary>Chambers side by side.</summary>
        public int Chambers { get; set; } = 1;
        public double Year { get; set; } = 1957;

        public RocketDesign Sane()
        {
            double In(double v, double a, double b, double other) => double.IsNaN(v) || double.IsInfinity(v) ? other : Math.Max(a, Math.Min(b, v));
            return new RocketDesign { Mix = RocketEngine.Mixes.Any(m => m.Id == Mix) ? Mix : "peroxide-kerosene", PressureBar = In(PressureBar, 5, 250, 30), ThroatM = In(ThroatM, 0.01, 0.6, 0.07), Bell = In(Bell, 1.5, 80, 8), Chambers = Math.Max(1, Math.Min(8, Chambers)), Year = In(Year, 1935, 2040, 1957) };
        }
    }

    /// <summary>A pair of fuels: how fast its burnt gas lets pressure turn into push (c*, m/s, as real engines reach it), the gas's stiffness, and how heavy a litre of both is.</summary>
    public sealed class RocketMix
    {
        public string Id { get; } public string Name { get; } public double Speed { get; } public double Gamma { get; } public double KgPerL { get; }
        internal RocketMix(string id, string name, double speed, double gamma, double kgPerL) { Id = id; Name = name; Speed = speed; Gamma = gamma; KgPerL = kgPerL; }
    }

    /// <summary>A rocket engine's push at any height: the classic nozzle maths. It grows as the air outside thins.</summary>
    public sealed class RocketEngine
    {
        public static readonly IReadOnlyList<RocketMix> Mixes = new[]
        {
            new RocketMix("peroxide", "Peroxide alone", 900, 1.27, 1.36), new RocketMix("peroxide-alcohol", "Peroxide and alcohol", 1370, 1.2, 1.3), new RocketMix("peroxide-kerosene", "Peroxide and kerosene", 1540, 1.2, 1.28), new RocketMix("acid-kerosene", "Nitric acid and kerosene", 1500, 1.22, 1.33),
            new RocketMix("oxygen-alcohol", "Liquid oxygen and alcohol", 1600, 1.21, 0.99), new RocketMix("oxygen-ammonia", "Liquid oxygen and ammonia", 1680, 1.21, 0.89), new RocketMix("oxygen-kerosene", "Liquid oxygen and kerosene", 1730, 1.21, 1.02), new RocketMix("oxygen-methane", "Liquid oxygen and methane", 1800, 1.2, 0.83),
        };

        public RocketDesign D { get; }
        public RocketMix Mix { get; }
        /// <summary>What it burns, fuel and oxygen together (kg/s).</summary>
        public double FlowKgS { get; }
        public double WidthM { get; }
        public double LengthM { get; }
        public double WeightKg { get; }
        private readonly double _area, _vacuum, _end;

        public RocketEngine(RocketDesign design)
        {
            D = design.Sane(); Mix = Mixes.First(m => m.Id == D.Mix); double g = Mix.Gamma, pc = D.PressureBar * 1e5; _area = D.Chambers * Math.PI / 4 * D.ThroatM * D.ThroatM;
            FlowKgS = pc * _area / Mix.Speed;
            // The speed of the gas at the bell's end follows from how much wider that is than the throat.
            double lo = 1, hi = 12; for (int i = 0; i < 60; i++) { double m = (lo + hi) / 2, a = Math.Pow(2 / (g + 1) * (1 + (g - 1) / 2 * m * m), (g + 1) / (2 * (g - 1))) / m; if (a < D.Bell) lo = m; else hi = m; }
            _end = pc * Math.Pow(1 + (g - 1) / 2 * lo * lo, -g / (g - 1));
            double best = Math.Sqrt(2 * g * g / (g - 1) * Math.Pow(2 / (g + 1), (g + 1) / (g - 1)) * (1 - Math.Pow(_end / pc, (g - 1) / g)));
            _vacuum = 0.96 * best * pc * _area + _end * D.Bell * _area;     // (a bell's sides and a little unburnt fuel cost 4 %)
            double one = D.ThroatM * Math.Sqrt(D.Bell); WidthM = Math.Max(one * (D.Chambers > 1 ? D.Chambers > 4 ? 3 : 2.1 : 1), 3.2 * D.ThroatM); LengthM = one * 1.5 + D.ThroatM * 6 + 0.25;
            // Chamber, bell, pumps and valves. Small ones and old ones are heavy for their push: 11 kg for each kN of a 15 kN engine, 1.7 of a 250 kN one.
            double kn = _vacuum / 1000; WeightKg = Math.Pow(0.988, Math.Max(-22, Math.Min(40, D.Year - 1957))) * (38 * Math.Pow(kn, 0.43));
        }

        /// <summary>Thrust at full power at a height (N). Bells much too wide for thick air pull the gas off their sides, so the loss stops there.</summary>
        public double ThrustN(double height)
        {
            double outside = GasModel.Air(Math.Max(0, height)).P, full = _vacuum - outside * D.Bell * _area;
            if (_end > 0.35 * outside) return Math.Max(0, full);
            double g = Mix.Gamma, pc = D.PressureBar * 1e5, end = 0.35 * outside; if (end >= 0.55 * pc) return 0;
            double best = Math.Sqrt(2 * g * g / (g - 1) * Math.Pow(2 / (g + 1), (g + 1) / (g - 1)) * (1 - Math.Pow(end / pc, (g - 1) / g))), m = Math.Sqrt(2 / (g - 1) * (Math.Pow(pc / end, (g - 1) / g) - 1));
            double a = Math.Pow(2 / (g + 1) * (1 + (g - 1) / 2 * m * m), (g + 1) / (2 * (g - 1))) / m; return Math.Max(0, 0.96 * best * pc * _area + (end - outside) * a * _area);
        }

        /// <summary>Push for a kilogram of fuel and oxygen (N s/kg) at a height.</summary>
        public double PushPerKg(double height) => ThrustN(height) / FlowKgS;
    }
}
