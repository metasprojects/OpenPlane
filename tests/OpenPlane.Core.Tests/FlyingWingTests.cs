using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using Xunit;
using Xunit.Abstractions;

namespace OpenPlane.Core.Tests
{
    /// <summary>Flying wings: split rudders and the OP-5 Swift.</summary>
    public class FlyingWingTests
    {
        private readonly ITestOutputHelper _out;
        public FlyingWingTests(ITestOutputHelper output) { _out = output; }

        [Fact]
        public void SplitRudderDragMatchesAFlatPlate()
        {
            // Fully open (45° each half), 2 m², 100 m/s at sea level: about 0.5 × 1.225 × 100² × 2 × 1.17 = 14.3 kN.
            double k = SplitRudder.SplitDrag(2, 45);
            Assert.InRange(SplitRudder.Force(k, 45, 1.225, 100), 14000, 14700);
            Assert.Equal(0, SplitRudder.Force(k, 0, 1.225, 100));
            Assert.Equal(0, SplitRudder.SplitDrag(0, 45));
        }

        /// <summary>The nose hold brings the nose back at the same pace whatever the rudders' strength, within sane limits.</summary>
        [Fact]
        public void TheNoseHoldSuitsTheRuddersStrength()
        {
            // The Swift (1.64 rad/s2 for full yaw) comes out at the 0.05 per degree the game's own flying wing uses.
            Assert.InRange(SplitRudder.NoseHold(1.64), 0.045, 0.055);
            Assert.Equal(SplitRudder.NoseHold(1.2) * 1.2, SplitRudder.NoseHold(2.4) * 2.4, 6);
            Assert.Equal(0.1, SplitRudder.NoseHold(0.05), 6);
            Assert.Equal(0.02, SplitRudder.NoseHold(50), 6);
            Assert.Equal(0, SplitRudder.NoseHold(0));
            Assert.Equal(0, SplitRudder.NoseHold(double.NaN));
        }

        [Fact]
        public void TheSwiftIsATaillessPlaneThatPassesItsChecks()
        {
            var spec = Templates.FlyingWing();
            Assert.DoesNotContain(Templates.Starters, s => s.Template == "flyingwing");   // experimental: a template, not a starter
            var g = DesignGenerator.Generate(spec);
            var d = g.Design;
            var f = FlightModel.Analyze(d, g.Meshes);
            foreach (var c in f.Checks) _out.WriteLine($"{c.Level}: {c.Message}");
            _out.WriteLine($"donor {d.Donor}, empty {f.EmptyMassKg:0} kg, T/W {f.ThrustToWeight:0.00}, stall {f.StallSpeedKnots:0} kt, runway {f.RunwayNeededM:0} m, stability {f.Stability}");
            // No fin, but split rudders on both tips, opening the opposite way for yaw.
            Assert.DoesNotContain(d.Wings, w => !DesignStats.IsHorizontal(w));
            var splits = d.Wings.SelectMany(w => w.Surfaces.Where(s => s.Role == SplitRudder.Role).Select(s => (w, s))).ToList();
            Assert.Equal(2, splits.Count);
            Assert.Contains(splits, p => p.s.RootLeading[0] > 0);
            Assert.Contains(splits, p => p.s.RootLeading[0] < 0);
            Assert.All(splits, p => Assert.Equal(45, System.Math.Abs(p.s.Inputs.Single(i => i.Axis == "yaw").Gain)));
            Assert.DoesNotContain(f.Checks, c => c.Level == CheckLevel.Problem);
            Assert.Contains(f.Checks, c => c.Message.StartsWith("A flying wing"));
            Assert.DoesNotContain(f.Checks, c => c.Message.StartsWith("There's no fin"));
            Assert.InRange(f.ThrustToWeight, 0.3, 1.2);
        }
    }
}
