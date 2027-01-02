using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Engines;
using Xunit;
using Xunit.Abstractions;

namespace OpenPlane.Core.Tests
{
    using Math = System.Math;

    /// <summary>The engine maths against published engines. Airflow, pressure, bypass, thrust and fuel are published (jet-engine.net's tables); the turbine heat and the year are estimates where the tables have none.</summary>
    public class JetEngineTests
    {
        private readonly ITestOutputHelper _out;
        public JetEngineTests(ITestOutputHelper o) { _out = o; }

        private const double Lb = 0.45359237, Lbf = 4.4482216, Thirst = 28.3255;

        public static JetEngine Make(double airLb, double pressure, double turbineK, double bypass, double? fan, double burnerK, double year)
            => new JetEngine(new JetDesign { AirflowKgS = airLb * Lb, Pressure = pressure, TurbineK = turbineK, Bypass = bypass, FanPressure = fan, AfterburnerK = burnerK, Year = year });

        // Air (lb/s), pressure, turbine (K, estimate), bypass, fan, afterburner (K, estimate), year | thrust dry and wet (lbf), fuel dry and wet (lb/lbf h); 0: not published | weight (lb)
        [Theory]
        [InlineData("J79-GE-17", 170, 13.5, 1260, 0, 0, 1950, 1960, 11870, 17900, .843, 1.97, 3855)]
        [InlineData("Atar 9K-50", 160, 6.2, 1230, 0, 0, 1950, 1968, 11055, 15873, .981, 1.991, 3487)]
        [InlineData("AL-21F-3", 230, 14.8, 1385, 0, 0, 1950, 1970, 17200, 24800, 0, 1.86, 4420)]
        [InlineData("F110-GE-100", 264, 29, 1630, .87, 2.98, 2050, 1985, 16600, 28000, .745, 1.971, 3920)]
        [InlineData("F404-GE-400", 142, 25, 1600, .34, 0, 2000, 1980, 10600, 16000, .853, 1.85, 2195)]
        [InlineData("F404-GE-402", 146, 26, 1690, .27, 0, 2050, 1990, 11950, 17700, 0, 1.74, 2282)]
        [InlineData("EJ200", 163, 25, 1755, .4, 4.2, 2050, 1995, 13250, 20000, .785, 1.667, 2286)]
        [InlineData("AL-31F", 243, 23, 1665, .57, 0, 2050, 1985, 17850, 27560, .657, 1.96, 3373)]
        [InlineData("Adour 811", 95, 11.3, 1450, .75, 0, 1950, 1975, 5520, 8400, 0, 0, 1627)]
        [InlineData("CFM56-7B24", 754, 26, 1600, 5.3, 0, 0, 1995, 24200, 0, .37, 0, 5216)]
        [InlineData("CFM56-3B1", 655, 22.6, 1540, 6, 0, 0, 1983, 20000, 0, .38, 0, 4276)]
        [InlineData("CF6-50C2", 1476, 30.4, 1600, 4.31, 0, 0, 1975, 52500, 0, .371, 0, 8731)]
        [InlineData("TFE731-2", 113, 13, 1250, 2.66, 1.54, 0, 1973, 3500, 0, .504, 0, 743)]
        public void RealEnginesComeOutRight(string name, double air, double pressure, double turbine, double bypass, double fan, double burner, double year, double dry, double wet, double dryFuel, double wetFuel, double weight)
        {
            var e = Make(air, pressure, turbine, bypass, fan > 0 ? fan : (double?)null, burner, year);
            var off = new List<(string what, double by, double most)> { ("thrust", e.Ground.ThrustN / (dry * Lbf) - 1, 0.10), ("weight", e.WeightKg / (weight * Lb) - 1, 0.25) };
            if (dryFuel > 0) off.Add(("fuel", e.Ground.Thirst / (dryFuel * Thirst) - 1, 0.14));
            if (wet > 0) off.Add(("thrust with afterburner", e.GroundWet!.ThrustN / (wet * Lbf) - 1, 0.12));
            if (wetFuel > 0) off.Add(("fuel with afterburner", e.GroundWet!.Thirst / (wetFuel * Thirst) - 1, 0.10));
            _out.WriteLine($"{name}: {string.Join(", ", off.Select(o => $"{o.what} {100 * o.by:+0;-0} %"))}; fan {e.FanPressure:0.00}, idle {e.Idle:0.00}, {e.WidthM:0.00} x {e.LengthM:0.0} m, spool {e.SpoolS:0.0} s");
            Assert.All(off, o => Assert.True(Math.Abs(o.by) < o.most, $"{name}: {o.what} is {100 * o.by:0} % off"));
        }

        // Cruise: air, pressure, turbine, bypass, fan, year, Mach, height (ft) | thrust (lbf), fuel (lb/lbf h)
        [Theory]
        [InlineData("CFM56-7B24", 754, 26, 1600, 5.3, 0, 1995, .8, 35000, 5480, .627)]
        [InlineData("CFM56-3B1", 655, 22.6, 1540, 6, 0, 1983, .8, 35000, 4650, .667)]
        [InlineData("CF6-50C2", 1476, 30.4, 1600, 4.31, 0, 1975, .8, 35000, 11555, .63)]
        [InlineData("TFE731-2", 113, 13, 1250, 2.66, 1.54, 1973, .8, 40000, 755, .815)]
        public void CruiseIsRight(string name, double air, double pressure, double turbine, double bypass, double fan, double year, double mach, double feet, double thrust, double fuel)
        {
            var e = Make(air, pressure, turbine, bypass, fan > 0 ? fan : (double?)null, 0, year);
            double lo = 0, hi = 1, want = thrust * Lbf; var p = e.Run(mach, feet * 0.3048);
            Assert.True(p.ThrustN > want * 0.88, $"{name} can't hold its cruise: {p.ThrustN / want:0.00}");
            if (p.ThrustN > want) for (int i = 0; i < 20; i++) { double t = (lo + hi) / 2; p = e.Run(mach, feet * 0.3048, t); if (p.ThrustN > want) hi = t; else lo = t; }
            _out.WriteLine($"{name}: {p.Thirst / (fuel * Thirst) - 1:+0 %;-0 %} at cruise, throttle {hi:0.00}");
            Assert.InRange(p.Thirst / (fuel * Thirst), 0.90, 1.10);
        }

        /// <summary>Every engine a player can set up gives sensible numbers everywhere, and more of anything costs something.</summary>
        [Fact]
        public void AnySettingsGiveAnEngineThatWorks()
        {
            int tried = 0;
            foreach (double air in new[] { 3.0, 900 }) foreach (double bypass in new[] { 0, 0.4, 1.2, 3, 9 }) foreach (double pressure in new[] { 4.0, 15, 45 }) foreach (double turbine in new[] { 1050.0, 1500, 2000 })
            {
                var e = new JetEngine(new JetDesign { AirflowKgS = air, Bypass = bypass, Pressure = pressure, TurbineK = turbine, AfterburnerK = bypass < 2 ? 2000 : 0, Year = 1990 });
                tried++;
                string who = $"air {air}, bypass {bypass}, pressure {pressure}, turbine {turbine}";
                foreach (var (mach, height) in new[] { (0.0, 0.0), (0.8, 0.0), (0.9, 11000), (2, 12000), (0.5, 18000) }) foreach (double throttle in new[] { 0, 0.5, 1 }) foreach (bool wet in new[] { false, true })
                {
                    var p = e.Run(mach, height, throttle, wet);
                    foreach (double v in new[] { p.ThrustN, p.Fuel, p.AirKgS, p.T3, p.T4, p.T5, p.TOut, p.P3, p.ExhaustMs }) Assert.False(double.IsNaN(v) || double.IsInfinity(v), who);
                    Assert.True(p.Fuel >= 0 && p.T4 <= turbine + 1, who);
                }
            }
            Assert.Equal(90, tried);
        }

        [Fact]
        public void ThrustFollowsThrottleSpeedAndHeight()
        {
            var e = Make(146, 26, 1690, .27, null, 2050, 1990);
            double last = -1;
            for (double t = 0; t <= 1.0001; t += 0.1) { double now = e.Run(0, 0, t).ThrustN; Assert.True(now > last, $"throttle {t:0.0}"); last = now; }
            Assert.InRange(e.Run(0, 0, 0).ThrustN / e.Ground.ThrustN, 0.03, 0.08);
            Assert.True(e.Run(0.9, 11000, 1, true).ThrustN < 0.5 * e.GroundWet!.ThrustN);                                      // thin air
            Assert.True(e.Run(1.8, 11000, 1, true).ThrustN > 1.5 * e.Run(0.9, 11000, 1, true).ThrustN);                       // fast air is pressed in
            Assert.InRange(e.Run(0.9, 11000, 1, true, 0.8).ThrustN / e.Run(0.9, 11000, 1, true).ThrustN, 0.70, 0.86);         // a poor intake
            var fan = Make(754, 26, 1600, 5.3, null, 0, 1995);
            Assert.True(fan.Run(0.8, 0).ThrustN < 0.65 * fan.Ground.ThrustN);                                                 // big fans fade with speed
            Assert.True(e.Ground.Thirst > 1.8 * fan.Ground.Thirst);
        }

        /// <summary>The easy questions give an engine of the asked width whose answers go the way the words say.</summary>
        [Fact]
        public void TheEasyQuestionsGiveFittingEngines()
        {
            foreach (var use in new[] { JetAsk.Fighter, JetAsk.Trainer, JetAsk.Bomber, JetAsk.Cargo, JetAsk.Drone }) foreach (double year in new[] { 1955.0, 1975, 1995, 2020 })
            {
                double wide = use == JetAsk.Cargo ? 1.8 : use == JetAsk.Drone ? 0.3 : 0.74;
                JetEngine Get(double far) => new JetEngine(new JetAsk { Use = use, FanM = wide, Far = far, Year = year, Afterburner = use == JetAsk.Fighter }.Answer());
                var fast = Get(0); var far = Get(1); string who = $"{use} {year}";
                _out.WriteLine($"{who}: fast {fast.Ground.ThrustN / 1000:0} / {fast.GroundWet?.ThrustN / 1000 ?? 0:0} kN {fast.WeightKg:0} kg {fast.Ground.Thirst:0.0}, far {far.Ground.ThrustN / 1000:0} kN {far.WeightKg:0} kg {far.Ground.Thirst:0.0}; rows {fast.FanStages}+{fast.CompressorStages}+{fast.TurbineStages}+{fast.FanTurbineStages}, {fast.Blades} at {fast.Ground.T3:0} K");
                Assert.InRange(fast.FanM / wide, 0.98, 1.02);
                Assert.True(far.Run(0.8, 9000).Thirst < fast.Run(0.8, 9000).Thirst * 1.005, $"{who}: far burns {far.Run(0.8, 9000).Thirst:0.0}, fast {fast.Run(0.8, 9000).Thirst:0.0}");
                if (year >= 1975) Assert.True(fast.Run(1.6, 11000).ThrustN / fast.Ground.ThrustN > far.Run(1.6, 11000).ThrustN / far.Ground.ThrustN, who);
                Assert.True(use == JetAsk.Fighter == (fast.GroundWet != null), who);
            }
        }

        /// <summary>Each choice costs something: another row of blades, hotter metal, a nozzle that moves.</summary>
        [Fact]
        public void EveryChoiceHasItsPrice()
        {
            var plain = new JetAsk().Answer();
            JetEngine With(Action<JetDesign> change) { var d = plain.Sane(); change(d); return new JetEngine(d); }
            var e = new JetEngine(plain); var more = With(d => d.CompressorStages = e.CompressorStages + 1); var fewer = With(d => d.CompressorStages = Math.Max(1, e.CompressorStages - 2));
            Assert.True(more.WeightKg > e.WeightKg && more.Ground.Thirst < e.Ground.Thirst, "one more row");
            Assert.True(fewer.WeightKg < e.WeightKg && fewer.Ground.Thirst > e.Ground.Thirst * 1.005, "two rows fewer");
            var turbine = With(d => d.TurbineStages = e.TurbineStages + 1);
            Assert.True(turbine.WeightKg > e.WeightKg && turbine.Ground.Thirst < e.Ground.Thirst, "one more turbine row");
            Assert.True(With(d => d.Nozzle = JetDesign.Moving).WeightKg > e.WeightKg * 1.03);
            Assert.True(With(d => d.Nozzle = JetDesign.Flat).Ground.ThrustN < e.Ground.ThrustN * 0.99);
            Assert.True(With(d => d.Blades = "steel").Run(1.6, 3000).ThrustN < With(d => d.Blades = "nickel").Run(1.6, 3000).ThrustN);      // hot air low and fast
            var hotter = With(d => d.TurbineK += 100);
            Assert.True(hotter.Ground.ThrustN > e.Ground.ThrustN && hotter.Cooling > e.Cooling);
        }

        /// <summary>The pieces lie one behind the other, inside the engine's skin, whatever the design.</summary>
        [Fact]
        public void ThePiecesFitTogether()
        {
            foreach (var use in new[] { JetAsk.Fighter, JetAsk.Trainer, JetAsk.Bomber, JetAsk.Cargo, JetAsk.Drone }) foreach (double far in new[] { 0, 0.5, 1 }) foreach (double year in new[] { 1950.0, 1970, 1995, 2030 }) foreach (bool wet in new[] { false, true })
            {
                var e = new JetEngine(new JetAsk { Use = use, FanM = use == JetAsk.Cargo ? 2.2 : 0.7, Far = far, Year = year, Afterburner = wet }.Answer());
                var all = JetLayout.Of(e); string who = $"{use} {far} {year} {wet}";
                Assert.Equal(0, all[0].From); Assert.Equal(e.LengthM, all[^1].To, 6);
                for (int i = 0; i < all.Count; i++)
                {
                    var s = all[i];
                    Assert.True(s.To > s.From && (i == 0 || s.From == all[i - 1].To), $"{who}: {s.Id}");
                    for (int k = 0; k < 2; k++) Assert.True(s.Hub[k] >= 0 && s.Tip[k] > s.Hub[k] && s.Tip[k] <= e.FanM / 2 + 1e-9, $"{who}: {s.Id} {k} {s.Hub[k]:0.000} {s.Tip[k]:0.000} in {e.FanM / 2:0.000}");
                }
                Assert.Contains(all, s => s.Id == "burner"); Assert.Equal(wet && e.Design.AfterburnerK > 0, all.Any(s => s.Id == "afterburner"));
            }
        }

        /// <summary>A plane whose engine was made in the engine builder: the finished plane has just that engine's thrust and size, and reads back the same.</summary>
        [Fact]
        public void APlaneCarriesItsEnginesDesign()
        {
            var spec = OpenPlane.Core.Builder.Templates.Fighter(); var ask = new JetAsk { FanM = 0.7 }; var made = new JetEngine(ask.Answer());
            foreach (var x in spec.Engines) { x.Design = ask.Answer(); x.DesignAsk = ask; x.ThrustKn = 1; }
            var def = OpenPlane.Core.Builder.DesignGenerator.EngineOf(spec.Engines[0]);
            Assert.Equal(made.Ground.ThrustN, def.MaxThrustN, 0); Assert.Equal(made.GroundWet!.ThrustN, def.AfterburnerThrustN, 0); Assert.Equal(made.WidthM, def.DiameterM, 3);
            var json = Newtonsoft.Json.JsonConvert.SerializeObject(spec.Engines[0], OpenPlane.Core.Design.OplanePackage.Json);
            Assert.Contains("\"airflow_kg_s\"", json);
            var back = Newtonsoft.Json.JsonConvert.DeserializeObject<OpenPlane.Core.Builder.EngineSpec>(json, OpenPlane.Core.Design.OplanePackage.Json)!;
            Assert.Equal(spec.Engines[0].Design!.Pressure, back.Design!.Pressure); Assert.Equal(0.7, back.DesignAsk!.FanM);
            // Other engines are written as before.
            Assert.DoesNotContain("design", Newtonsoft.Json.JsonConvert.SerializeObject(new OpenPlane.Core.Builder.EngineSpec(), OpenPlane.Core.Design.OplanePackage.Json).Replace("designed", ""));
        }

        /// <summary>The plane flies with its designed engine: thrust, weight and fuel come from the engine's own table, and the far kind takes it further.</summary>
        [Fact]
        public void ThePlanesNumbersFollowItsEngine()
        {
            (OpenPlane.Core.Physics.FlightReport r, OpenPlane.Core.Design.EngineDef e) Fly(double far, bool burner)
            {
                var spec = OpenPlane.Core.Builder.Templates.Fighter();
                foreach (var x in spec.Engines) x.Design = new JetAsk { FanM = 0.75, Far = far, Afterburner = burner }.Answer();
                var g = OpenPlane.Core.Builder.DesignGenerator.Generate(spec); return (OpenPlane.Core.Physics.FlightModel.Analyze(g.Design, g.Meshes), g.Design.Engines[0]);
            }
            var fast = Fly(0, true); var thrifty = Fly(1, true); var made = new JetEngine(fast.e.Design!);
            // The table says what the engine itself does.
            foreach (var (m, h) in new[] { (0.0, 0.0), (0.9, 0.0), (0.8, 9000.0), (1.6, 11000.0) })
            {
                double a = OpenPlane.Core.Physics.Performance.Atmosphere(h).a, own = made.Run(m, h, 1, true).ThrustN, table = OpenPlane.Core.Physics.Performance.ThrustOf(fast.e, m * a, h, true);
                Assert.True(Math.Abs(table / own - 1) < 0.02, $"Mach {m} at {h} m: the table is {100 * (table / own - 1):0.0} % off");
            }
            _out.WriteLine($"fast: {fast.r.Performance!.TopSpeedMs * 3.6:0} km/h, {fast.r.Performance.RangeKm:0} km, {fast.r.GrossMassKg:0} kg; far: {thrifty.r.Performance!.TopSpeedMs * 3.6:0} km/h, {thrifty.r.Performance.RangeKm:0} km, {thrifty.r.GrossMassKg:0} kg");
            Assert.True(thrifty.r.Performance.RangeKm > fast.r.Performance.RangeKm * 1.03);
            Assert.True(fast.r.Performance.TopSpeedMs * 3.6 is > 1200 and < 2700, $"fast {fast.r.Performance.TopSpeedMs * 3.6:0} km/h");
            var t = made.Table; Assert.Equal(1, t.Part(1), 6); Assert.InRange(t.Part(0.5), 0.45, 0.65); Assert.True(t.Part(0.05) > 0.06);
            for (double m = 2; m <= 3; m += 0.1) Assert.True(t.Thrust(m + 0.1, 0, true) <= t.Thrust(m, 0, true), "past its heat limit it fades");
        }

        /// <summary>What the game scales its engines by: the design's own thrust and fuel at every speed and height, and nothing at all for planes without a designed engine.</summary>
        [Fact]
        public void TheGameGetsTheDesignsThrustAndFuel()
        {
            var spec = OpenPlane.Core.Builder.Templates.Fighter();
            Assert.Null(OpenPlane.Core.Physics.DesignedJets.Of(OpenPlane.Core.Builder.DesignGenerator.Generate(spec).Design.Engines));
            foreach (var x in spec.Engines) x.Design = new JetAsk { FanM = 0.75, Far = 0.3 }.Answer();
            var jets = OpenPlane.Core.Builder.DesignGenerator.Generate(spec).Design.Engines; var made = new JetEngine(jets[0].Design!);
            var g = OpenPlane.Core.Physics.DesignedJets.Of(jets)!;
            Assert.Equal(1, g.Dry(0, 0), 3); Assert.Equal(1, g.Extra(0, 0), 3); Assert.Equal(made.SpoolS, g.SpoolS, 6);
            foreach (var (m, h) in new[] { (0.0, 0.0), (0.6, 0.0), (0.9, 0.0), (0.8, 5000.0), (0.9, 11000.0), (1.6, 11000.0), (1.8, 15000.0) })
            {
                var dry = made.Run(m, h); var wet = made.Run(m, h, 1, true);
                Assert.InRange(g.Dry(m, h) * made.Ground.ThrustN / dry.ThrustN, 0.96, 1.04);
                double push = g.Dry(m, h) * made.Ground.ThrustN + g.Extra(m, h) * (made.GroundWet!.ThrustN - made.Ground.ThrustN);
                Assert.InRange(push / wet.ThrustN, 0.96, 1.04);
                _out.WriteLine($"Mach {m}, {h / 1000} km: {g.Dry(m, h):0.00} dry, {g.Extra(m, h):0.00} more, fuel {g.Fuel(m, h):0.00} and {g.ExtraFuel(m, h):0.00}");
            }
            // It burns about what an engine of its kind does on the runway, and far less in thin air.
            Assert.InRange(g.Fuel(0, 0), 0.7, 1.3); Assert.InRange(g.ExtraFuel(0, 0), 0.7, 1.4); Assert.InRange(g.Fuel(0.9, 11000) / g.Fuel(0.9, 0), 0.15, 0.5);
            // One designed engine beside an ordinary one: both are counted.
            jets.Add(new OpenPlane.Core.Design.EngineDef { Type = "turbofan", MaxThrustN = 50000, DiameterM = 0.8 }); var mixed = OpenPlane.Core.Physics.DesignedJets.Of(jets)!;
            Assert.Equal(1, mixed.Dry(0, 0), 3); Assert.NotEqual(g.Dry(0.9, 11000), mixed.Dry(0.9, 11000), 3);
        }

        /// <summary>Intakes that are too small starve a designed engine: less thrust, said with the size that would do; that size is enough. Ordinary engines are left as they were.</summary>
        [Fact]
        public void SmallIntakesStarveADesignedEngine()
        {
            foreach (var spec in new[] { OpenPlane.Core.Builder.Templates.StrikeFighter(), OpenPlane.Core.Builder.Templates.FlyingWing() })
            {
                var plain = OpenPlane.Core.Builder.DesignGenerator.Generate(spec); var had = plain.Design.Engines.Select(e => e.MaxThrustN).ToList();
                Assert.NotNull(plain.Intakes); Assert.InRange(plain.Intakes!.AreaM2, 0.3, 4); Assert.True(plain.Intakes.WantsKgS > 0); Assert.DoesNotContain(plain.Notes, n => n.Fix != null);
                _out.WriteLine($"{spec.Name}: {plain.Intakes.AreaM2:0.00} m2 lets in {plain.Intakes.LetsInKgS:0} kg/s, its engines want {plain.Intakes.WantsKgS:0}");
                // Engines that want a quarter more than gets in.
                double each = plain.Intakes.LetsInKgS * 1.25 / plain.Design.Engines.Count;
                foreach (var e in spec.Engines) e.Design = new JetDesign { AirflowKgS = each, Bypass = 0.4, AfterburnerK = 1950 };
                var small = OpenPlane.Core.Builder.DesignGenerator.Generate(spec); var made = JetEngine.For(spec.Engines[0].Design!);
                var note = Assert.Single(small.Notes, n => n.Fix == OpenPlane.Core.Builder.BuilderNote.WiderIntakes);
                _out.WriteLine(note.Message);
                Assert.Equal(1.25, note.By!.Value, 2); Assert.All(small.Design.Engines, e => Assert.InRange(e.MaxThrustN / made.Ground.ThrustN, 0.79, 0.81));
                Assert.All(small.Design.Engines, e => Assert.InRange(e.AfterburnerThrustN / made.GroundWet!.ThrustN, 0.79, 0.81));
                foreach (var f in spec.Fuselages.Where(f => f.OpenNose > 0)) foreach (var r in f.Rings) { double k = System.Math.Sqrt(note.By.Value * 1.02); r.Width *= k; r.Height *= k; if (r.Points != null) foreach (var q in r.Points) { q[0] *= k; q[1] *= k; } }
                var wide = OpenPlane.Core.Builder.DesignGenerator.Generate(spec); Assert.DoesNotContain(wide.Notes, n => n.Fix != null);
                Assert.All(wide.Design.Engines, e => Assert.InRange(e.MaxThrustN / made.Ground.ThrustN, 0.999, 1.001));
                // No opening drawn at all: nobody can tell, so nothing is taken off.
                foreach (var f in spec.Fuselages) f.OpenNose = 0; spec.Openings.Clear();
                var shut = OpenPlane.Core.Builder.DesignGenerator.Generate(spec); Assert.DoesNotContain(shut.Notes, n => n.Fix != null); Assert.All(shut.Design.Engines, e => Assert.InRange(e.MaxThrustN / made.Ground.ThrustN, 0.999, 1.001));
            }
        }
    }
}
