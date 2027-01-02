using System;
using System.Linq;

namespace OpenPlane.Core.Engines
{
    using Math = System.Math;

    /// <summary>The easy way to an engine: what it's for, how wide, fast or far. <see cref="Answer"/> works out the rest.</summary>
    public sealed class JetAsk
    {
        public const string Fighter = "fighter", Trainer = "trainer", Bomber = "bomber", Cargo = "cargo", Drone = "drone";
        public string Use { get; set; } = Fighter;
        /// <summary>Across the fan (m).</summary>
        public double FanM { get; set; } = 0.74;
        /// <summary>0: fast (more thrust high up and quick) to 1: far (less fuel).</summary>
        public double Far { get; set; } = 0.3;
        public bool Afterburner { get; set; } = true;
        public string Nozzle { get; set; } = JetDesign.Round;
        public double Year { get; set; } = 1995;

        /// <summary>What each kind is made of, from fast to far: bypass and pressure (of the 1990s), and how much cooler than a fighter's its turbine runs (K).</summary>
        private static readonly (string Use, double[] Bypass, double[] Pressure, double Cooler)[] Kinds =
        {
            (Fighter, new[] { 0.2, 0.9 }, new[] { 22.0, 32 }, 0), (Trainer, new[] { 0.4, 3.2 }, new[] { 11.0, 17 }, 230), (Bomber, new[] { 0.7, 2.2 }, new[] { 25.0, 33 }, 60),
            (Cargo, new[] { 3.5, 9.5 }, new[] { 25.0, 42 }, 40), (Drone, new[] { 0, 3.0 }, new[] { 7.0, 15 }, 300),
        };
        private static readonly (double, double)[] Heat = { (1950, 1100), (1960, 1240), (1970, 1400), (1980, 1580), (1990, 1700), (2005, 1850), (2020, 1980) };
        private static readonly (double, double)[] Squeeze = { (1950, 0.35), (1960, 0.5), (1970, 0.68), (1980, 0.87), (1990, 1), (2005, 1.12), (2020, 1.22) };

        /// <summary>The air a fan this wide swallows (kg/s), and the other way round.</summary>
        public static double AirThrough(double fanM) => 195 * Math.PI / 4 * fanM * fanM * (1 - 0.35 * 0.35);

        public JetDesign Answer()
        {
            var kind = Kinds.FirstOrDefault(k => k.Use == Use); if (kind.Use == null) kind = Kinds[0];
            double far = Math.Max(0, Math.Min(1, double.IsNaN(Far) ? 0.3 : Far)), year = Math.Max(1945, Math.Min(2040, Year)), wide = Math.Max(0.12, Math.Min(3.4, FanM));
            double Mix(double[] v) => v[0] + (v[1] - v[0]) * far;
            // The first jets had no fan, and big bypass came in the 1960s.
            double bypass = Mix(kind.Bypass) * Math.Max(0, Math.Min(1, (year - 1957) / 25));
            return new JetDesign
            {
                AirflowKgS = Math.Round(AirThrough(wide), 1), Bypass = bypass < 0.12 ? 0 : Math.Round(bypass, 2), Pressure = Math.Round(Math.Max(4, Mix(kind.Pressure) * JetEngine.Between(year, Squeeze)), 1),
                TurbineK = Math.Round(Math.Max(1000, JetEngine.Between(year, Heat) - kind.Cooler)), AfterburnerK = Afterburner && bypass < 2.5 ? Math.Round(1950 + Math.Max(0, Math.Min(150, (year - 1975) * 4))) : 0,
                HotReserve = Math.Round(1 + 0.09 * (1 - far) * Math.Max(0, Math.Min(1, (year - 1970) / 20)), 3), Year = year, Nozzle = Nozzle,
            }.Sane();
        }
    }
}
