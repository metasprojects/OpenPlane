using System;
using System.IO;
using System.Linq;
using OpenPlane.Core.Flyout;
using OpenPlane.Core.Physics;
using Xunit;

namespace OpenPlane.Core.Tests
{
    public class FlightModelTests
    {
        [Fact]
        public void RunwayEstimateIsPhysicalAndNeverBelowTheStockSetting()
        {
            // A Me 262-like jet: stall about 62 m/s, thrust 0.34 of its weight: around a kilometre and a half.
            double jet = GameEstimates.RunwayNeededM(62, 0.34);
            Assert.InRange(jet, 1000, 2000);
            // More thrust or a lower stall speed shortens it.
            Assert.True(GameEstimates.RunwayNeededM(62, 0.6) < jet);
            Assert.True(GameEstimates.RunwayNeededM(50, 0.34) < jet);
            Assert.Equal(0, GameEstimates.RunwayNeededM(0, 0.5));
            // The game never offers a plane at a runway shorter than its stock plane's setting.
            Assert.Equal(1200, GameEstimates.RunwayInGameM("Fighter1", 30, 2));
            Assert.Equal(100, GameEstimates.RunwayInGameM("COIN", 20, 1.5));
            Assert.Contains("too short", GameEstimates.WhereItCanTakeOff(1200));
            Assert.Contains("only start in the air", GameEstimates.WhereItCanTakeOff(5000));
            Assert.Equal("the desert airbase", GameEstimates.AirbaseName("airbase_desert1"));
        }

        private static string? Root()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var c = Path.Combine(dir.FullName, "samples-private", "flyout", "craft");
                if (Directory.Exists(c)) return c;
                dir = dir.Parent;
            }
            return null;
        }

        [Fact]
        public void EveryConvertedCraftGetsFiniteNumbers()
        {
            var root = Root(); if (root == null) return;
            foreach (var folder in Directory.GetFiles(root, "data.txt", SearchOption.AllDirectories).Select(Path.GetDirectoryName))
            {
                var r = FlyoutConverter.Convert(FlyoutCraft.Load(folder!));
                var f = FlightModel.Analyze(r.Design, r.Meshes);
                foreach (var v in new[] { f.EmptyMassKg, f.GrossMassKg, f.NeutralPointZ, f.StaticMarginPercent, f.ThrustToWeight, f.StallSpeedMs, f.WingLoadingKgM2 })
                    Assert.False(double.IsNaN(v) || double.IsInfinity(v), $"{r.Design.Name}: a flight number is not finite");
                Assert.True(f.EmptyMassKg > 200, $"{r.Design.Name}: empty mass {f.EmptyMassKg}");
                Assert.NotEmpty(f.Checks);
            }
        }

        /// <summary>A plane from the builder weighs about what real planes of its size do, and typing that weight in changes nothing.</summary>
        [Theory]
        [InlineData("trainer", 1500, 2400)]     // 9 m, 820 kW: Tucano 1,810 kg, T-6 Texan II 2,087 kg
        [InlineData("fighter", 4500, 8000)]     // 14.6 m, 28 m²: F-5E 4,350 kg, JF-17 6,590 kg, Gripen 6,800 kg
        [InlineData("bomber", 16000, 26000)]    // 26 m, 114 m²: B-57 12,285 kg, B-45 20,700 kg
        public void BuilderPlanesWeighLikeRealOnes(string template, double low, double high)
        {
            var g = OpenPlane.Core.Builder.DesignGenerator.Generate(OpenPlane.Core.Builder.Templates.Find(template)!.Create());
            var f = FlightModel.Analyze(g.Design, g.Meshes);
            Assert.InRange(f.EmptyMassKg, low, high);
            Assert.Equal(f.EmptyMassKg, f.MassBreakdown.Where(i => i.Name != "Fuel").Sum(i => i.Kg), 0);
            g.Design.Mass.EmptyKg = f.EmptyMassKg;
            var typed = FlightModel.Analyze(g.Design, g.Meshes);
            Assert.Equal(f.EmptyMassKg, typed.EmptyMassKg, 0);
            Assert.Equal(f.StaticMarginPercent, typed.StaticMarginPercent, 1);
        }

        /// <summary>The game drives a plane with its stock plane's own engines: a jet on a propeller plane would never push.</summary>
        [Theory]
        [InlineData("COIN", "turbojet", true)]
        [InlineData("COIN", "turboprop", false)]
        [InlineData("Fighter1", "turboprop", true)]
        [InlineData("Fighter1", "turbofan", false)]
        [InlineData("auto", "turbojet", false)]
        public void SaysWhenTheStockPlaneHasTheOtherKindOfEngine(string donor, string type, bool warned)
        {
            var g = OpenPlane.Core.Builder.DesignGenerator.Generate(OpenPlane.Core.Builder.Templates.Find("fighter")!.Create());
            g.Design.Donor = donor;
            foreach (var e in g.Design.Engines) { e.Type = type; e.AfterburnerThrustN = 0; if (type == "turboprop") e.PowerKw = 1200; }
            var f = FlightModel.Analyze(g.Design, g.Meshes);
            Assert.Equal(warned, f.Checks.Any(c => c.Level == CheckLevel.Warning && c.Message.Contains("won't push in the game")));
        }

        [Fact]
        public void JetThrustMatchesTheRealEngine()
        {
            // The Me 262 replica's Jumo 004B engines: real static thrust 8.8 kN each.
            var root = Root(); if (root == null) return;
            var folder = Directory.GetDirectories(root, "Me-262A-1", SearchOption.AllDirectories).First();
            var r = FlyoutConverter.Convert(FlyoutCraft.Load(folder));
            var jets = r.Design.Engines.Where(e => e.Type == "turbojet").ToList();
            Assert.Equal(2, jets.Count);  // the small power turbine is left out
            Assert.All(jets, e => Assert.InRange(e.MaxThrustN, 7500, 10500));
            var f = FlightModel.Analyze(r.Design, r.Meshes);
            Assert.InRange(f.EmptyMassKg, 3000, 4600);  // real Me 262 A-1a empty: 3,795 kg
        }
    }
}
