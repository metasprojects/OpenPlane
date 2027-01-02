using System;
using System.Linq;
using OpenPlane.Core.Engines;
using Xunit;
using Xunit.Abstractions;

namespace OpenPlane.Core.Tests
{
    using Math = System.Math;

    public class PropEngineTests
    {
        private readonly ITestOutputHelper _out;
        public PropEngineTests(ITestOutputHelper output) => _out = output;

        private static PropDesign P(string layout, int n, double boreMm, double strokeMm, double rpm, double squeeze, string blower = "none", double boost = 1, double to = 0, bool cooler = false, bool? liquid = null, double year = 1942)
            => new PropDesign { Layout = layout, Cylinders = n, BoreM = boreMm / 1000, StrokeM = strokeMm / 1000, Rpm = rpm, Squeeze = squeeze, Blower = blower, Boost = boost, BoostToM = to, ChargeCooler = cooler, Liquid = liquid, Year = year };
        private static PropDesign T(double air, double pressure, double heat, double year) => new PropDesign { Kind = "turboprop", AirflowKgS = air, Pressure = pressure, TurbineK = heat, Year = year };

        /// <summary>Published take-off power (kW) and dry weight (kg) of real engines.</summary>
        [Theory]
        [InlineData("DB 605A", 1085, 756, 0.10)]
        [InlineData("V-1710-39", 858, 595, 0.12)]
        [InlineData("R-2800-21", 1491, 1030, 0.10)]
        [InlineData("R-1820-97", 895, 537, 0.10)]
        [InlineData("O-360-A", 134, 117, 0.10)]
        [InlineData("O-200-A", 74.6, 77, 0.10)]
        [InlineData("PT6A-27", 550, 149, 0.10)]
        [InlineData("T56-A-15", 3424, 828, 0.10)]
        [InlineData("TP400-D6", 8200, 1890, 0.10)]
        [InlineData("Tyne 20", 4226, 1085, 0.10)]
        public void RealEnginesComeOutRight(string name, double kw, double kg, double off)
        {
            var d = name switch
            {
                "DB 605A" => P("v", 12, 154, 160, 2800, 7.4, "slipping", 1.374, 5700),
                "V-1710-39" => P("v", 12, 139.7, 152.4, 3000, 6.65, "geared", 1.52, 3600),
                "R-2800-21" => P("radial", 18, 146.05, 152.4, 2700, 6.65, "turbo", 1.74, 8200, true),
                "R-1820-97" => P("radial", 9, 155.6, 174.6, 2500, 6.7, "turbo", 1.54, 7600, true),
                "O-360-A" => P("flat", 4, 130.2, 111.1, 2700, 8.5, year: 1955),
                "O-200-A" => P("flat", 4, 103.2, 98.4, 2750, 7, year: 1947),
                "PT6A-27" => T(3.1, 6.5, 1228, 1968), "T56-A-15" => T(14.7, 9.5, 1350, 1964), "TP400-D6" => T(26.3, 25, 1500, 2009), _ => T(21.1, 13.5, 1273, 1965),
            };
            var e = new PropEngine(d);
            _out.WriteLine($"{name}: {e.PowerKw:0} kW ({e.PowerKw / kw - 1:+0%;-0%}), best {e.BestKw:0} at {e.BestAtM:0} m, {e.WeightKg:0} kg ({e.WeightKg / kg - 1:+0%;-0%}), {e.FuelKgS * 3600 / e.PowerKw:0.000} kg/kWh, {e.LengthM:0.00} x {e.WidthM:0.00} m");
            Assert.InRange(e.PowerKw / kw, 1 - off, 1 + off);
            Assert.InRange(e.WeightKg / kg, 0.82, 1.18);
        }

        /// <summary>A blower holds the power up high; without one it fades as the air thins. The two-speed one changes up on the way.</summary>
        [Fact]
        public void BlowersHoldThePowerUpHigh()
        {
            var merlin = new PropEngine(P("v", 12, 137.16, 152.4, 3000, 6, "two-speed", 2.02, 7200, true)); var plain = new PropEngine(P("v", 12, 137.16, 152.4, 3000, 6));
            for (int h = 0; h <= 12000; h += 1500) _out.WriteLine($"{h} m: two-speed {merlin.At(h, 0).Kw:0}, plain {plain.At(h, 0).Kw:0} kW");
            Assert.True(merlin.At(7000, 0).Kw > 0.8 * merlin.PowerKw && plain.At(7000, 0).Kw < 0.45 * plain.PowerKw);
            Assert.True(merlin.At(11000, 0).Kw < 0.7 * merlin.BestKw);
            Assert.InRange(plain.At(3000, 0).Kw / plain.PowerKw, 0.66, 0.76);     // the usual rule for a plain engine says 70 %
            Assert.True(merlin.At(9500, 180).Kw > 1.05 * merlin.At(9500, 0).Kw);    // above the height its blower can hold, the air it runs into helps
        }

        /// <summary>The propeller: a 180 hp Cessna's pull standing still, a Spitfire's at speed, and tips past the speed of sound that cost a lot.</summary>
        [Fact]
        public void PropellersPull()
        {
            var cessna = new PropEngine(new PropDesign { Layout = "flat", Cylinders = 4, BoreM = 0.1302, StrokeM = 0.1111, Rpm = 2700, Squeeze = 8.5, Blower = "none", Blades = 2, PropM = 1.93, Year = 1975 });
            _out.WriteLine($"Cessna: {cessna.PowerKw:0} kW, {cessna.ThrustN:0} N standing, {cessna.Thrust(0, 60):0} N at 60 m/s, propeller {cessna.PropRpm:0} rpm, tips {cessna.TipMs:0} m/s");
            Assert.InRange(cessna.ThrustN, 2900, 3950);
            // Measured by their owners on a 180 hp engine at 1,500 ft and 80 F: 76, 80 and 83 inches across, 672, 784 and 799 lb.
            foreach (var (wide, pull) in new[] { (1.930, 2989.0), (2.032, 3487.0), (2.108, 3554.0) }) Assert.InRange(Propeller.Thrust(126000, wide, 2, 273, 0, 1.115, 347) / pull, 0.88, 1.12);
            Assert.InRange(cessna.Thrust(0, 60) * 60 / (cessna.PowerKw * 1000), 0.70, 0.87);
            double Good(double tip, double v) => Propeller.Thrust(1e6, 3.3, 4, tip, v, 0.7, 316) * v / 1e6;
            _out.WriteLine($"1000 kW, 3.3 m: {Good(220, 150):0.00} at 150 m/s, {Good(220, 200):0.00} at 200, {Good(300, 200):0.00} with fast tips");
            Assert.InRange(Good(220, 150), 0.76, 0.88);
            // It never pulls harder once it rolls, and a trainer's is as wide as real ones.
            var strong = new PropAsk { Kind = "piston", Use = "fighter", PowerKw = 1500, High = 0.6, Year = 1943 }.Answer(); var hot = new PropEngine(strong);
            for (int v = 0; v < 200; v += 10) Assert.True(hot.Thrust(0, v + 10) <= hot.Thrust(0, v) * 1.002, $"{v} m/s");
            Assert.InRange(new PropAsk { Kind = "turboprop", Use = "trainer", PowerKw = 820, High = 0.4, Year = 1995 }.Answer().PropM, 2.3, 2.9);
            Assert.True(Good(300, 200) < 0.8 * Good(200, 200));
            Assert.Equal(0, Propeller.Thrust(0, 3, 3, 200, 50, 1.2, 340)); Assert.Equal(0, Propeller.Thrust(1e5, double.NaN, 3, 200, 50, 1.2, 340));
        }

        /// <summary>The easy questions give an engine with the power asked for, of a kind that belongs to its time.</summary>
        [Theory]
        [InlineData("piston", "light", 120, 0, 1970, "flat")]
        [InlineData("piston", "fighter", 1050, 0.6, 1942, "v")]
        [InlineData("piston", "fighter", 1500, 0.9, 1943, "radial")]
        [InlineData("piston", "cargo", 900, 0.3, 1938, "radial")]
        [InlineData("piston", "racer", 1700, 0.1, 1948, "v")]
        [InlineData("turboprop", "trainer", 700, 0.3, 1985, null)]
        [InlineData("turboprop", "cargo", 3400, 0.3, 1964, null)]
        [InlineData("electric", "light", 80, 0, 2022, null)]
        public void EasyQuestionsGiveTheRightPower(string kind, string use, double kw, double high, double year, string? layout)
        {
            var d = new PropAsk { Kind = kind, Use = use, PowerKw = kw, High = high, Year = year }.Answer(); var e = new PropEngine(d);
            _out.WriteLine($"{use} {year}: {d.Kind} {d.Layout} {d.Cylinders} cyl {d.SweptM3 * 1000:0.0} l {d.BoreM * 1000:0} x {d.StrokeM * 1000:0} mm {d.Rpm:0} rpm {d.Blower} {d.Boost:0.00} atm to {d.BoostToM:0} m; air {d.AirflowKgS:0.0}; {e.PowerKw:0} kW, best {e.BestKw:0} at {e.BestAtM:0}, {e.WeightKg:0} kg, propeller {d.Blades} x {d.PropM:0.00} m at {e.PropRpm:0} rpm, {e.ThrustN:0} N");
            Assert.InRange(e.PowerKw / kw, 0.97, 1.03);
            if (layout != null) Assert.Equal(layout, d.Layout);
            Assert.InRange(e.TipMs, 100, 300); Assert.True(e.ThrustN > kw * 6);
        }

        /// <summary>A plane carries its designed propeller engine: the power, weight and fuel are the design's, and it has more up high than one with a plain engine.</summary>
        [Fact]
        public void PlanesFlyWithTheirDesignedPropellerEngine()
        {
            var ask = new PropAsk { Use = "fighter", PowerKw = 1100, High = 0.7, Year = 1943 }; var spec = new OpenPlane.Core.Builder.EngineSpec { Type = "prop", Variant = "piston", PropDesign = ask.Answer(), PropAsk = ask };
            var made = OpenPlane.Core.Builder.DesignGenerator.EngineOf(spec); var plain = OpenPlane.Core.Builder.DesignGenerator.EngineOf(new OpenPlane.Core.Builder.EngineSpec { Type = "prop", Variant = "piston", PowerKw = made.PowerKw!.Value, PropDiameterM = made.PropDiameterM!.Value });
            Assert.Equal("piston-prop", made.Type); Assert.InRange(made.PowerKw.Value, 1060, 1140);
            double At(OpenPlane.Core.Design.EngineDef e, double h) => OpenPlane.Core.Physics.Performance.ThrustOf(e, 150, h, false);
            _out.WriteLine($"thrust at 150 m/s: designed {At(made, 0):0} / {At(made, 7000):0} N, plain {At(plain, 0):0} / {At(plain, 7000):0} N");
            Assert.InRange(At(made, 0) / At(plain, 0), 0.8, 1.2); Assert.True(At(made, 7000) > 1.5 * At(plain, 7000));
            Assert.InRange(OpenPlane.Core.Physics.Performance.FuelOf(made, At(made, 0), 150, 0, 1) * 3600 / made.PowerKw.Value, 0.24, 0.5);
        }

        /// <summary>What the mod gives the game's turbine: its own loss in thin air is taken back, so that at every height the power is the design's.</summary>
        [Fact]
        public void TheGameGetsThePowerOfEveryHeight()
        {
            var d = new OpenPlane.Core.Design.AircraftDesign(); var e = OpenPlane.Core.Builder.DesignGenerator.EngineOf(new OpenPlane.Core.Builder.EngineSpec { Type = "prop", Variant = "piston", PropDesign = new PropAsk { PowerKw = 1100, High = 0.7, Year = 1943 }.Answer() }); d.Engines.Add(e);
            var by = OpenPlane.Core.Physics.EngineCurves.PowerByHeight(d, OpenPlane.Core.Physics.Munitions.Density)!; var made = new PropEngine(e.PropDesign!);
            foreach (int km in new[] { 0, 5, 9 }) Assert.Equal(made.At(km * 1000, 0).Kw / made.PowerKw, by[km].Factor * OpenPlane.Core.Physics.Munitions.Density(km * 1000) / OpenPlane.Core.Physics.Munitions.Density(0), 3);
            Assert.InRange(OpenPlane.Core.Physics.EngineCurves.DesignedFuel(d) * 3600 / e.PowerKw!.Value, 0.25, 0.45);
            e.PropDesign = null; Assert.Null(OpenPlane.Core.Physics.EngineCurves.PowerByHeight(d, OpenPlane.Core.Physics.Munitions.Density));
        }

        /// <summary>Whatever is typed in, the numbers stay numbers.</summary>
        [Fact]
        public void NonsenseStaysFinite()
        {
            var r = new Random(4);
            for (int i = 0; i < 400; i++)
            {
                double N() => r.Next(12) == 0 ? double.NaN : r.Next(10) == 0 ? -1e6 : Math.Pow(10, r.NextDouble() * 9 - 4);
                var d = new PropDesign { Kind = new[] { "piston", "turboprop", "electric", "x" }[r.Next(4)], Layout = new[] { "v", "line", "radial", "flat", "?" }[r.Next(5)], Cylinders = r.Next(-3, 60), BoreM = N() / 100, StrokeM = N() / 100, Rpm = N(), Squeeze = N(), Boost = N(), BoostToM = N(),
                    Blower = new[] { "none", "geared", "two-speed", "slipping", "turbo", "" }[r.Next(6)], AirflowKgS = N(), Pressure = N(), TurbineK = N(), MotorKw = N(), Blades = r.Next(-2, 20), PropM = N(), Year = N(), Gear = r.Next(2) == 0 ? N() : (double?)null };
                var e = new PropEngine(d);
                foreach (var v in new[] { e.PowerKw, e.BestKw, e.FuelKgS, e.WeightKg, e.LengthM, e.WidthM, e.PropRpm, e.ThrustN, e.Thrust(9000, 200), e.At(15000, 250).Kw })
                    Assert.True(!double.IsNaN(v) && !double.IsInfinity(v) && v > -1e6, $"{d.Kind} {v}");
                Assert.True(e.WeightKg > 0 && e.LengthM > 0 && e.PropRpm > 0);
            }
            var ring = new PropDesign { Layout = "radial", Cylinders = 8 }.Sane(); Assert.Equal(9, ring.Cylinders);
            Assert.Equal(18, new PropDesign { Layout = "radial", Cylinders = 18 }.Sane().Cylinders); Assert.Equal(28, new PropDesign { Layout = "radial", Cylinders = 28 }.Sane().Cylinders);
        }
    }
}
