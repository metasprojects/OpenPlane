using System;
using OpenPlane.Core.Engines;
using Xunit;
using Xunit.Abstractions;

namespace OpenPlane.Core.Tests
{
    using Math = System.Math;

    public class RamRocketTests
    {
        private readonly ITestOutputHelper _out;
        public RamRocketTests(ITestOutputHelper output) => _out = output;

        /// <summary>Real rocket engines of planes: push, push for each kilogram, weight.</summary>
        [Fact]
        public void RealRocketsComeOutRight()
        {
            // Walter HWK 109-509A: 14.7 kN, 1800 N s/kg, 165 kg.
            var walter = new RocketEngine(new RocketDesign { Mix = "peroxide-alcohol", PressureBar = 19, ThroatM = 0.0885, Bell = 3.6, Year = 1944 });
            // SEPR 844: 15 kN on the ground, 16 kN at 15,850 m.
            var sepr = new RocketEngine(new RocketDesign { Mix = "acid-kerosene", PressureBar = 28, ThroatM = 0.0716, Bell = 3.4, Year = 1961 });
            // XLR99: about 250 kN up high, 62 times its own weight.
            var xlr = new RocketEngine(new RocketDesign { Mix = "oxygen-ammonia", PressureBar = 41, ThroatM = 0.212, Bell = 9.8, Year = 1960 });
            foreach (var (n, e) in new[] { ("HWK 509A", walter), ("SEPR 844", sepr), ("XLR99", xlr) })
                _out.WriteLine($"{n}: {e.ThrustN(0) / 1000:0.0} kN on the ground, {e.ThrustN(15850) / 1000:0.0} up high, {e.PushPerKg(0):0} / {e.PushPerKg(15850):0} N s/kg, {e.FlowKgS:0.0} kg/s, {e.WeightKg:0} kg, {e.WidthM:0.00} x {e.LengthM:0.00} m");
            Assert.InRange(walter.ThrustN(0) / 14700, 0.9, 1.1); Assert.InRange(walter.PushPerKg(0) / 1800, 0.88, 1.12); Assert.InRange(walter.WeightKg / 165, 0.8, 1.2);
            Assert.InRange(sepr.ThrustN(0) / 15000, 0.9, 1.1); Assert.InRange(sepr.ThrustN(15850) / sepr.ThrustN(0), 1.03, 1.25);
            Assert.InRange(xlr.ThrustN(13700) / 253500, 0.9, 1.1); Assert.InRange(xlr.WeightKg / 417, 0.8, 1.2);
        }

        /// <summary>A wide bell wins in thin air and loses on the ground.</summary>
        [Fact]
        public void BellsSuitTheirHeight()
        {
            RocketEngine Of(double bell) => new RocketEngine(new RocketDesign { Mix = "oxygen-kerosene", PressureBar = 60, ThroatM = 0.1, Bell = bell });
            Assert.True(Of(8).ThrustN(0) > Of(40).ThrustN(0) && Of(40).ThrustN(25000) > Of(8).ThrustN(25000));
        }

        /// <summary>A ramjet does nothing standing still, little below the speed of sound, and is thrifty near its own speed; a cone keeps it strong when very fast.</summary>
        [Fact]
        public void RamjetsNeedSpeed()
        {
            var e = new RamEngine(new RamDesign { MouthM = 0.6, BestMach = 2.5 });
            foreach (double m in new[] { 0.5, 0.9, 1.2, 1.6, 2, 2.5, 3, 3.5, 4 }) { var (n, f, a) = e.Run(m, 11000); _out.WriteLine($"Mach {m}: {n / 1000:0.0} kN, {f:0.00} kg/s, {a:0.0} kg/s of air, {(f > 0 ? n / f / 9.81 : 0):0} s"); }
            _out.WriteLine($"{e.WeightKg:0} kg, {e.WidthM:0.00} x {e.LengthM:0.00} m, best {e.BestN / 1000:0.0} kN");
            Assert.Equal(0, e.Run(0, 0).ThrustN); Assert.True(e.Run(0.9, 11000).ThrustN < 0.15 * e.BestN);
            var (best, fuel, _) = e.Run(2.5, 11000); Assert.InRange(best / fuel / 9.81, 1100, 2100);     // ramjets with kerosene reach 1,200 to 2,000 s there
            var plain = new RamEngine(new RamDesign { MouthM = 0.6, BestMach = 3.5, Cone = false }); var cone = new RamEngine(new RamDesign { MouthM = 0.6, BestMach = 3.5 }); Assert.True(cone.Run(3.5, 15000).ThrustN > 1.3 * plain.Run(3.5, 15000).ThrustN);
        }

        /// <summary>Planes carry them: thrust, fuel and weight are the design's, and the game follows the same numbers, the booster of a plane with only ramjets with them.</summary>
        [Fact]
        public void PlanesFlyWithThem()
        {
            var rocket = OpenPlane.Core.Builder.DesignGenerator.EngineOf(new OpenPlane.Core.Builder.EngineSpec { Variant = "rocket", RocketDesign = new RocketDesign() }); var made = new RocketEngine(new RocketDesign());
            Assert.Equal("rocket", rocket.Type); Assert.Equal(made.ThrustN(12000), OpenPlane.Core.Physics.Performance.ThrustOf(rocket, 300, 12000, false), 0); Assert.Equal(made.FlowKgS, OpenPlane.Core.Physics.Performance.FullFuel(rocket, 1, 9000, false), 2);
            var ram = OpenPlane.Core.Builder.DesignGenerator.EngineOf(new OpenPlane.Core.Builder.EngineSpec { Variant = "ramjet", RamDesign = new RamDesign() }); var tube = new RamEngine(new RamDesign());
            Assert.Equal(tube.BestN, ram.MaxThrustN, 0); double a = OpenPlane.Core.Physics.Performance.Atmosphere(11000).a; Assert.Equal(tube.Run(1.8, 11000).ThrustN, OpenPlane.Core.Physics.Performance.ThrustOf(ram, 1.8 * a, 11000, false), 0);
            var game = OpenPlane.Core.Physics.DesignedJets.Of(new[] { ram }, 60000)!; double all = ram.MaxThrustN + 60000; Assert.Equal(60000 / all, game.Dry(0, 0), 3); Assert.InRange(game.Dry(2.5, 11000), 0.98 * ram.MaxThrustN / all, 1.02 * ram.MaxThrustN / all);
            var both = OpenPlane.Core.Physics.DesignedJets.Of(new[] { ram, rocket })!; Assert.True(both.Fuel(2.5, 11000) > 5);
        }

        /// <summary>A small engine sounds higher than the stock one, a big one lower, and only turbines whine.</summary>
        [Fact]
        public void EnginesSoundLikeTheirSize()
        {
            OpenPlane.Core.Design.EngineDef E(string type, double n) => new OpenPlane.Core.Design.EngineDef { Type = type, MaxThrustN = n }; var small = new[] { E("turbofan", 8000) }; var big = new[] { E("turbofan", 250000) };
            Assert.Equal(1, OpenPlane.Core.Physics.EngineTone.Jet(new[] { E("turbojet", 60000) }, 60000, 1), 6); Assert.InRange(OpenPlane.Core.Physics.EngineTone.Jet(small, 60000, 1), 1.3, 1.5); Assert.InRange(OpenPlane.Core.Physics.EngineTone.Jet(big, 60000, 1), 0.7, 0.8);
            Assert.True(OpenPlane.Core.Physics.EngineTone.Whines(small)); Assert.False(OpenPlane.Core.Physics.EngineTone.Whines(new[] { E("rocket", 15000), E("ramjet", 40000) }));
            Assert.True(OpenPlane.Core.Physics.EngineTone.Roar(new[] { E("rocket", 60000) }, 60000, 1) < 0.8);
        }

        /// <summary>Whatever is typed in, the numbers stay numbers.</summary>
        [Fact]
        public void NonsenseStaysFinite()
        {
            var r = new Random(5);
            for (int i = 0; i < 300; i++)
            {
                double N() => r.Next(10) == 0 ? double.NaN : r.Next(9) == 0 ? -1e7 : Math.Pow(10, r.NextDouble() * 9 - 4);
                var a = new RamEngine(new RamDesign { MouthM = N(), BestMach = N(), BurnerK = N(), Cone = r.Next(2) == 0, Year = N() }); var b = new RocketEngine(new RocketDesign { Mix = r.Next(2) == 0 ? "?" : "oxygen-kerosene", PressureBar = N(), ThroatM = N(), Bell = N(), Chambers = r.Next(-3, 20), Year = N() });
                foreach (double v in new[] { a.Run(2, 0).ThrustN, a.Run(5, 20000).FuelKgS, a.WeightKg, a.LengthM, b.ThrustN(0), b.ThrustN(30000), b.WeightKg, b.FlowKgS, b.WidthM }) Assert.True(!double.IsNaN(v) && !double.IsInfinity(v) && v >= 0);
            }
        }
    }
}
