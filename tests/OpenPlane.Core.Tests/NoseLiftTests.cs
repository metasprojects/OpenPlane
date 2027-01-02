using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using Xunit;
using Xunit.Abstractions;

namespace OpenPlane.Core.Tests
{
    /// <summary>Wheels behind the balance point, and whether the pitch controls can lift the nose over them.</summary>
    public class NoseLiftTests
    {
        private readonly ITestOutputHelper _out;
        public NoseLiftTests(ITestOutputHelper o) { _out = o; }

        [Fact]
        public void EveryTemplateLiftsItsNose()
        {
            foreach (var t in Templates.All)
            {
                var g = DesignGenerator.Generate(t.Create());
                var r = FlightModel.Analyze(g.Design, g.Meshes); var n = NoseLift.Of(g.Design, r);
                _out.WriteLine($"{t.Name}: " + (n == null ? "-" : $"needs {n.Needed:0.00}, last wheels {n.BehindM:0.00} m behind, at most {n.MostBehindM:0.00}"));
                if (n != null) Assert.False(n.Stuck, t.Name);
                Assert.DoesNotContain(r.Checks, c => c.Message.Contains("lift the nose over them"));
            }
        }

        [Fact]
        public void RowsOfWheelsFarBehindAreTold()
        {
            var g = DesignGenerator.Generate(Templates.Bomber());
            var main = g.Design.Gear.OrderBy(x => x.Position[2]).First();
            double cg = FlightModel.Analyze(g.Design, g.Meshes).CenterOfMass[2];
            void Row(double z)
            {
                foreach (int side in new[] { 1, -1 })
                    g.Design.Gear.Add(new GearDef { Position = new[] { side * System.Math.Abs(main.Position[0]), main.Position[1], z }, StrutLength = main.StrutLength, WheelRadius = main.WheelRadius, Travel = main.Travel, Brakes = true });
            }
            // The plane that ran 2.5 km in the game: two more rows, 1.3 m apart.
            Row(main.Position[2] - 1.3); Row(main.Position[2] - 2.6);
            var r = FlightModel.Analyze(g.Design, g.Meshes); var n = NoseLift.Of(g.Design, r)!;
            _out.WriteLine($"needs {n.Needed:0.00}, {n.BehindM:0.00} m behind, at most {n.MostBehindM:0.00}");
            Assert.True(n.Stuck);
            Assert.Contains(r.Checks, c => c.Level == CheckLevel.Warning && c.Message.Contains("lift the nose over them"));
            // Where the warning says they may stand, it's gone.
            foreach (var x in g.Design.Gear.Where(x => cg - x.Position[2] > n.MostBehindM)) x.Position[2] = cg - n.MostBehindM + 0.02;
            var mended = FlightModel.Analyze(g.Design, g.Meshes);
            Assert.DoesNotContain(mended.Checks, c => c.Message.Contains("lift the nose over them"));
        }

        /// <summary>The yellow plane of the clip "My first plane": wheels typed in by hand, 1 m apart and 1.75 m from nose to main. In the game it fell onto its wingtip and never came off the runway.</summary>
        [Fact]
        public void WheelsTooCloseTogetherAreTold()
        {
            bool Told(GeneratedPlane g) => FlightModel.Analyze(g.Design, g.Meshes).Checks.Any(c => c.Message.Contains("tips over on the ground"));
            foreach (var t in Templates.All)
            {
                var made = DesignGenerator.Generate(t.Create());
                _out.WriteLine($"{t.Name}: {GearPlacer.TipOver(made.Design, FlightModel.Analyze(made.Design, made.Meshes).CenterOfMass):0} degrees"); Assert.False(Told(made), t.Name);
            }
            var g = DesignGenerator.Generate(Templates.Trainer()); var d = g.Design; double cg = FlightModel.Analyze(d, g.Meshes).CenterOfMass[2];
            d.Gear.Clear();
            foreach (int side in new[] { 1, -1 }) d.Gear.Add(new GearDef { Position = new[] { side * 0.5, -0.5, cg - 0.94 }, StrutLength = 0.8, WheelRadius = 0.3 });
            d.Gear.Add(new GearDef { Position = new[] { 0.0, -0.5, cg + 0.81 }, StrutLength = 0.9, WheelRadius = 0.2 });
            Assert.True(Told(g));
        }

        [Fact]
        public void ATailWheelIsNoProblem()
        {
            var g = DesignGenerator.Generate(Templates.Trainer());
            var d = g.Design; double cg = FlightModel.Analyze(d, g.Meshes).CenterOfMass[2];
            d.Gear.Clear();
            d.Gear.Add(new GearDef { Position = new[] { 1.0, -0.4, cg + 0.5 }, StrutLength = 1.1, WheelRadius = 0.3 });
            d.Gear.Add(new GearDef { Position = new[] { -1.0, -0.4, cg + 0.5 }, StrutLength = 1.1, WheelRadius = 0.3 });
            d.Gear.Add(new GearDef { Position = new[] { 0.0, -0.2, cg - 4 }, StrutLength = 0.2, WheelRadius = 0.15 });
            Assert.Null(NoseLift.Of(d, FlightModel.Analyze(d, g.Meshes)));
        }
    }
}
