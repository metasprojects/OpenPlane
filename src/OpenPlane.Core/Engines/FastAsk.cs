using System.Collections.Generic;

namespace OpenPlane.Core.Engines
{
    using Math = System.Math;

    /// <summary>A ramjet from three easy answers: how strong at its best, how fast that is, and when it was made.</summary>
    public sealed class RamAsk
    {
        /// <summary>Thrust at its own speed, 11 km up (kN).</summary>
        public double ThrustKn { get; set; } = 40;
        public double BestMach { get; set; } = 2.5;
        public double Year { get; set; } = 1960;

        public RamDesign Answer()
        {
            double year = double.IsNaN(Year) ? 1960 : Math.Max(1940, Math.Min(2040, Year)), kn = double.IsNaN(ThrustKn) ? 40 : Math.Max(0.3, Math.Min(400, ThrustKn));
            var d = new RamDesign { MouthM = 1, BestMach = BestMach, BurnerK = Math.Round((1750 + 8 * Math.Max(0, Math.Min(60, year - 1945))) / 10) * 10, Cone = BestMach > 1.7, Year = year }.Sane();
            // (its thrust grows with the area of its mouth)
            d.MouthM = Math.Round(Math.Sqrt(kn * 1000 / Math.Max(1, new RamEngine(d).BestN)), 3); return d.Sane();
        }
    }

    /// <summary>A rocket engine from easy answers: how strong, for thick air or thin, when it was made, and what it burns if that is told.</summary>
    public sealed class RocketAsk
    {
        /// <summary>Thrust on the ground (kN).</summary>
        public double ThrustKn { get; set; } = 15;
        /// <summary>0: strongest near the ground; 1: made for the edge of space.</summary>
        public double High { get; set; } = 0.3;
        public double Year { get; set; } = 1957;
        /// <summary>One of <see cref="RocketEngine.Mixes"/>; null picks what was usual then.</summary>
        public string? Mix { get; set; }

        public RocketDesign Answer()
        {
            double year = double.IsNaN(Year) ? 1957 : Math.Max(1940, Math.Min(2040, Year)), kn = double.IsNaN(ThrustKn) ? 15 : Math.Max(0.5, Math.Min(2500, ThrustKn)), high = double.IsNaN(High) ? 0.3 : Math.Max(0, Math.Min(1, High));
            double p = Math.Round(Math.Min(150, 19 * Math.Exp(0.028 * (year - 1944))));
            var d = new RocketDesign { Mix = Mix ?? (year < 1950 ? "peroxide-alcohol" : year < 1962 ? "peroxide-kerosene" : year < 2015 ? "oxygen-kerosene" : "oxygen-methane"), PressureBar = p, ThroatM = 0.1, Bell = Math.Round((1.8 + p / 11) * (1 + 1.6 * high * high), 1), Chambers = kn > 900 ? 4 : 1, Year = year }.Sane();
            d.ThroatM = Math.Round(0.1 * Math.Sqrt(kn * 1000 / Math.Max(1, new RocketEngine(d).ThrustN(0))), 4); return d.Sane();
        }
    }

    /// <summary>Ready-made ramjets and rockets to start from, none of them a real engine.</summary>
    public sealed class FastReady
    {
        public string Id { get; } public string Name { get; } public string Text { get; }
        public RamAsk? Ram { get; } public RocketAsk? Rocket { get; }
        private FastReady(string id, string name, string text, RamAsk? ram, RocketAsk? rocket) { Id = id; Name = name; Text = text; Ram = ram; Rocket = rocket; }

        public static readonly IReadOnlyList<FastReady> All = new[]
        {
            new FastReady("ram-fast", "Mach 2.5 ramjet", "Does nothing below the speed of sound, then beats any jet of its size.", new RamAsk { ThrustKn = 45, BestMach = 2.5, Year = 1960 }, null),
            new FastReady("ram-early", "Early ramjet", "1950: a simple pipe for a research plane.", new RamAsk { ThrustKn = 12, BestMach = 1.6, Year = 1950 }, null),
            new FastReady("ram-drone", "Mach 3 drone", "Small, light and very quick.", new RamAsk { ThrustKn = 8, BestMach = 3.2, Year = 1975 }, null),
            new FastReady("rocket-interceptor", "Interceptor rocket", "1944: straight up for a few minutes, then a glider.", null, new RocketAsk { ThrustKn = 16, High = 0.2, Year = 1944 }),
            new FastReady("rocket-helper", "Climb helper", "A little rocket beside a jet, for the last stretch up.", null, new RocketAsk { ThrustKn = 14, High = 0.5, Year = 1961, Mix = "acid-kerosene" }),
            new FastReady("rocket-space", "Edge of space", "One big rocket for a plane that leaves the air.", null, new RocketAsk { ThrustKn = 220, High = 0.8, Year = 1960, Mix = "oxygen-ammonia" }),
        };
    }
}
