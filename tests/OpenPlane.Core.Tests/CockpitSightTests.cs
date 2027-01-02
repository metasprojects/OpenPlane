using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using Xunit;
using Xunit.Abstractions;

namespace OpenPlane.Core.Tests
{
    /// <summary>What the pilot can see from the seat, and a stock plane's cockpit in a plane of one's own.</summary>
    public class CockpitSightTests
    {
        private readonly ITestOutputHelper _out;
        public CockpitSightTests(ITestOutputHelper output) { _out = output; }

        private static (CockpitSight sight, List<FlightCheck> checks) Look(PlaneSpec s)
        {
            var g = DesignGenerator.Generate(s);
            var f = FlightModel.Analyze(g.Design, g.Meshes);
            Assert.NotNull(f.Sight);
            return (f.Sight!, f.Checks);
        }

        /// <summary>Straight ahead has to be on a head-up display's glass, or its gun cross is never seen.</summary>
        private static IEnumerable<string> LooksPastTheGlass(PlaneSpec s)
        {
            var eye = s.Cockpit!.EyeOrDefault();
            foreach (var g in s.Instruments.Where(i => i.Kind == "hud"))
            {
                double up = (eye[1] - g.Position[1]) / (g.Size * 0.4), across = (eye[0] - g.Position[0]) / (g.Size / 2);
                if (System.Math.Abs(up) > 0.9 || System.Math.Abs(across) > 0.9) yield return $"straight ahead is off the head-up display's glass ({across:0.00} across, {up:0.00} up)";
            }
        }

        [Fact]
        public void EveryTemplatesPilotSeesTheInstrumentsAndTheHud()
        {
            var wrong = new List<string>();
            foreach (var t in Templates.All.Concat(Templates.Helicopters))
            {
                var s = t.Create();
                if (s.Cockpit == null) continue;
                var (see, _) = Look(s);
                _out.WriteLine($"{t.Name}: {see.Instruments.Count(i => i.Seen)}/{see.Instruments.Count} seen, over the nose {see.OverNoseDeg:0} deg, HUD clear {see.HudClear:0.00} {see.HudBehind}, headroom {see.HeadroomM:0.00} m");
                wrong.AddRange(see.Instruments.Where(i => !i.Seen).Select(i => $"{t.Name}: {i.Name} {i.Why}"));
                wrong.AddRange(LooksPastTheGlass(s).Select(n => $"{t.Name}: {n}"));
                if (see.HudClear < 0.6) wrong.Add($"{t.Name}: {see.HudBehind} in front of the HUD ({see.HudClear:0.00} clear)");
                if (see.OverNoseDeg < 9) wrong.Add($"{t.Name}: only {see.OverNoseDeg:0} deg down over the nose");
            }
            Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        }

        [Fact]
        public void EveryKitCanBeSeenFromTheSeat()
        {
            var wrong = new List<string>();
            foreach (var kit in new[] { CockpitKits.AnalogJet, CockpitKits.Glass, CockpitKits.StrikeFighter, CockpitKits.Helicopter })
            {
                var s = Templates.Fighter();
                Assert.True(CockpitKits.Apply(s, kit));
                var (see, _) = Look(s);
                _out.WriteLine($"{kit}: {see.Instruments.Count(i => i.Seen)}/{see.Instruments.Count} seen, over the nose {see.OverNoseDeg:0} deg, HUD clear {see.HudClear:0.00} {see.HudBehind}, headroom {see.HeadroomM:0.00} m");
                wrong.AddRange(see.Instruments.Where(i => !i.Seen).Select(i => $"{kit}: {i.Name} {i.Why}"));
                wrong.AddRange(LooksPastTheGlass(s).Select(n => $"{kit}: {n}"));
                if (see.OverNoseDeg < 9) wrong.Add($"{kit}: only {see.OverNoseDeg:0} deg down over the nose");
            }
            Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        }

        [Fact]
        public void WhatCantBeSeenIsNamedWithTheReason()
        {
            var s = Templates.Fighter();
            CockpitKits.Apply(s, CockpitKits.AnalogJet);
            var eye = s.Cockpit!.Eye ?? new[] { s.Cockpit.Position[0], s.Cockpit.Position[1] + 0.7, s.Cockpit.Position[2] };
            InstrumentDef Dial(string name, double[] at, double[]? rot = null, double size = 0.08, string kind = "gauge") => new InstrumentDef
            { Id = name, Name = name, Kind = kind, Reads = kind == "gauge" ? "airspeed" : null, Position = at, Size = size, Rotation = rot ?? new[] { -0.70710678, 0, 0, 0.70710678 } };
            s.Instruments.Add(Dial("Behind", new[] { eye[0], eye[1], eye[2] - 0.5 }));
            s.Instruments.Add(Dial("Turned", new[] { eye[0], eye[1] + 0.1, eye[2] + 0.5 }, new[] { 0.70710678, 0, 0, 0.70710678 }));
            s.Instruments.Add(Dial("Tiny", new[] { eye[0] + 0.1, eye[1] + 0.1, eye[2] + 0.6 }, size: 0.012));
            s.Instruments.Add(Dial("Low glass", new[] { eye[0], eye[1] - 0.4, eye[2] + 0.5 }, size: 0.15, kind: "hud"));
            s.Instruments.Add(Dial("In the nose", new[] { eye[0], eye[1] - 0.45, eye[2] + 1.3 }));
            var (see, checks) = Look(s);
            string Why(string n) => see.Instruments.Single(i => i.Name == n).Why ?? "seen";
            Assert.Equal("behind the pilot", Why("Behind"));
            Assert.Equal("turned away from the pilot", Why("Turned"));
            Assert.StartsWith("too small", Why("Tiny"));
            Assert.StartsWith("not straight ahead", Why("Low glass"));
            Assert.StartsWith("hidden behind", Why("In the nose"));
            Assert.Contains(checks, c => c.Level == CheckLevel.Warning && c.Message.StartsWith("From the pilot's eye") && c.Message.Contains("Behind"));
        }

        [Fact]
        public void AnEyeBelowThePanelsTopLosesTheHud()
        {
            var s = Templates.Fighter();
            CockpitKits.Apply(s, CockpitKits.Glass);
            var eye = s.Cockpit!.Eye ?? new[] { s.Cockpit.Position[0], s.Cockpit.Position[1] + 0.7, s.Cockpit.Position[2] };
            // Lower and lower: first the panel comes in front of the head-up display, then the body in front of everything.
            bool hud = false;
            for (double down = 0.08; down < 0.34; down += 0.04)
            {
                s.Cockpit.Eye = new[] { eye[0], eye[1] - down, eye[2] };
                var g = DesignGenerator.Generate(s);
                var f = FlightModel.Analyze(g.Design, g.Meshes);
                _out.WriteLine($"{down:0.00} m lower: HUD clear {f.Sight?.HudClear:0.00}, behind {f.Sight?.HudBehind}");
                bool said = f.Checks.Any(c => c.Message.Contains("in front of the head-up display")), blocked = f.Checks.Any(c => c.Message.Contains("blocks the view ahead"));
                if (f.Sight != null) Assert.Equal(f.Sight.HudClear < 0.6, said);
                Assert.True(said || blocked || !hud, "a lower eye can't be better");
                hud |= said;
            }
            Assert.True(hud);
        }

        [Fact]
        public void AStockCockpitIsKeptInTheFileAndNeedsNoTub()
        {
            var s = Templates.Fighter();
            s.Cockpit!.Open = true;
            var plain = DesignGenerator.Generate(s);
            var tub = OpenPlane.Core.Skin.CockpitOpening.Plan(plain.Design, plain.Meshes);
            Assert.NotNull(tub); Assert.NotEmpty(tub!.Tub.Triangles);

            s.Cockpit.Stock = new StockCockpitDef { Plane = " Fighter1 ", Scale = 9, Shift = new[] { 0, 0.05, double.NaN }, Dials = false };
            var g = DesignGenerator.Generate(s);
            var open = OpenPlane.Core.Skin.CockpitOpening.Plan(g.Design, g.Meshes);
            Assert.NotNull(open); Assert.Empty(open!.Tub.Triangles); Assert.NotEmpty(open.Sill.Triangles);

            var path = Path.Combine(Path.GetTempPath(), "openplane-test-" + System.Guid.NewGuid().ToString("N") + ".oplane");
            OplanePackage.Write(path, g.Design, g.Meshes);
            StockCockpitDef back;
            try { back = OplanePackage.Read(path).Design.Cockpit!.Stock!; } finally { File.Delete(path); }
            Assert.Equal("Fighter1", back.Plane);
            Assert.Equal(StockCockpitDef.MaxScale, back.ScaleOrDefault());
            Assert.Equal(new[] { 0, 0.05, 0 }, back.ShiftOrDefault());
            Assert.False(back.Dials); Assert.Null(back.Interior);
            var again = SpecFromDesign.Create(g.Design, g.Meshes).Cockpit!.Stock!;
            Assert.Equal("Fighter1", again.Plane);
        }

        private static readonly string[] Stock = { "Fighter1", "SmallFighter1", "Multirole1", "trainer", "COIN", "CAS1", "VTOLTrainer1", "EW1", "FastBomber1", "Darkreach", "QuadVTOL1", "AttackHelo1", "UtilityHelo1" };

        [Fact]
        public void EveryStockCockpitHasAnOutline()
        {
            foreach (var key in Stock)
            {
                var d = new AircraftDesign { Cockpit = new CockpitDef { Eye = new[] { 0, 1.0, 4.0 }, Stock = new StockCockpitDef { Plane = key } } };
                var o = OpenPlane.Core.Skin.StockCockpitShape.Plan(d, null);
                Assert.True(o != null, key);
                Assert.InRange(o!.Rim.Count, 14, 18); Assert.NotEmpty(o.Screens);
                // Round the pilot from one side to the other, the panel ahead of them and below their eyes.
                var ahead = o.Rim.Where(p => p[2] > 4.3).OrderBy(p => System.Math.Abs(p[0])).First();
                Assert.True(o.Rim[0][0] < -0.3 && o.Rim[o.Rim.Count - 1][0] > 0.3 && ahead[2] > 4.55 && ahead[1] < 0.95, key);
                Assert.True(System.Math.Abs(o.Rim[0][1] - o.Rim[o.Rim.Count - 1][1]) < 1e-9, key);
                foreach (var c in o.Screens)
                {
                    var mid = Enumerable.Range(0, 3).Select(k => c.Average(p => p[k])).ToArray();
                    Assert.True(mid[2] > 4.4 && mid[1] < ahead[1] + 0.03 && mid[0] > o.Rim.Min(p => p[0]) - 0.02 && mid[0] < o.Rim.Max(p => p[0]) + 0.02, key + " screen at " + string.Join(", ", mid));
                }
                // Twice as big about the eye is twice as far from it.
                d.Cockpit.Stock.Scale = 1.5;
                var big = OpenPlane.Core.Skin.StockCockpitShape.Plan(d, null)!;
                Assert.Equal((o.Rim[0][0]) * 1.5, big.Rim[0][0], 6); Assert.Equal(4 + (o.Rim[0][2] - 4) * 1.5, big.Rim[0][2], 6);
                d.Cockpit.Stock.Interior = false;
                Assert.Null(OpenPlane.Core.Skin.StockCockpitShape.Plan(d, null));
            }
        }

        [Fact]
        public void ACockpitTooWideForTheBodyIsNamedWithTheSizeThatFits()
        {
            foreach (var t in Templates.All.Concat(Templates.Helicopters))
            {
                var s = t.Create(); if (s.Cockpit == null) continue;
                s.Cockpit.Stock = new StockCockpitDef { Plane = "Fighter1" };
                var g = DesignGenerator.Generate(s);
                var o = OpenPlane.Core.Skin.StockCockpitShape.Plan(g.Design, g.Meshes)!;
                _out.WriteLine($"{t.Name}: out {o.OutM * 100:0} cm, fits at {o.FitScale}, panel in the open {o.PanelInTheOpen}");
            }
            var f = Templates.Fighter();
            f.Cockpit!.Stock = new StockCockpitDef { Plane = "Fighter1" };
            var wide = DesignGenerator.Generate(f);
            var r = FlightModel.Analyze(wide.Design, wide.Meshes);
            Assert.True(r.StockCockpit!.OutM > 0.1);
            var said = r.Checks.Single(c => c.Message.StartsWith("The stock cockpit is wider than the body"));
            Assert.NotNull(r.StockCockpit.FitScale);
            double fits = r.StockCockpit.FitScale!.Value;
            Assert.Contains($"{fits:0.00}", said.Message);
            f.Cockpit.Stock.Scale = fits;
            wide = DesignGenerator.Generate(f);
            var good = OpenPlane.Core.Skin.StockCockpitShape.Plan(wide.Design, wide.Meshes)!;
            Assert.True(good.OutM <= 0.03 && !good.PanelInTheOpen && good.FitScale == null, $"out {good.OutM:0.00}, open {good.PanelInTheOpen}, fits at {good.FitScale}");
        }
    }
}
