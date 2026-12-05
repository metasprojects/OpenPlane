using System.Linq;
using Newtonsoft.Json.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using Xunit;

namespace OpenPlane.Core.Tests
{
    /// <summary>Swing wings (variable sweep): the design model.</summary>
    public class SwingWingTests
    {
        [Fact]
        public void TurnsBackAboutThePivotOnBothSides()
        {
            var right = SwingWing.Turn(new double[] { 5, 0, 0 }, new double[] { 1, 0, 0 }, 90);
            Assert.Equal(1, right[0], 6); Assert.Equal(-4, right[2], 6);
            var left = SwingWing.Turn(new double[] { -5, 0, 0 }, new double[] { -1, 0, 0 }, 90);
            Assert.Equal(-1, left[0], 6); Assert.Equal(-4, left[2], 6);
            var s = new SwingDef { ForwardMach = 0.6, SweptMach = 0.9 };
            Assert.Equal(0, SwingWing.Fraction(s, 0.5));
            Assert.Equal(0.5, SwingWing.Fraction(s, 0.75), 6);
            Assert.Equal(1, SwingWing.Fraction(s, 1.2));
        }

        [Fact]
        public void TheBuilderSavesASwingWingWithMirroredPivots()
        {
            var spec = Templates.Fighter();
            var wing = spec.Wings.First(w => w.Id == "wing1");
            wing.Swing = new SwingDef { SweptDeg = 35 };
            var g = DesignGenerator.Generate(spec);
            var panels = g.Design.Wings.Where(w => w.Swing != null).ToList();
            Assert.Equal(2, panels.Count);
            var r = panels.Single(p => p.Swing!.Pivot[0] > 0);
            var l = panels.Single(p => p.Swing!.Pivot[0] < 0);
            Assert.Equal(r.Swing!.Pivot[0], -l.Swing!.Pivot[0], 6);
            // Default pivot: a third of the root chord back from the root's leading edge.
            Assert.Equal(wing.Root[2] - wing.RootChord / 3, r.Swing.Pivot[2], 6);
            // Swept fully back, the leading edge sweeps 35° more on both sides.
            Assert.Equal(SwingWing.LeadingEdgeSweepDeg(r) + 35, SwingWing.LeadingEdgeSweepDeg(SwingWing.Swept(r, 1)), 3);
            Assert.Equal(SwingWing.LeadingEdgeSweepDeg(l) + 35, SwingWing.LeadingEdgeSweepDeg(SwingWing.Swept(l, 1)), 3);
            // The surfaces go with it.
            var swept = SwingWing.Swept(r, 1);
            Assert.True(swept.Surfaces.Last().TipTrailing[2] < r.Surfaces.Last().TipTrailing[2] - 1);
            var f = FlightModel.Analyze(g.Design, g.Meshes);
            Assert.Contains(f.Checks, c => c.Message.StartsWith("Swing wings"));
            var json = JObject.FromObject(g.Design, Newtonsoft.Json.JsonSerializer.Create(OplanePackage.Json));
            Assert.NotNull(json["wings"]!.First(w => w["swing"] != null)["swing"]!["pivot"]);
            var plain = JObject.FromObject(DesignGenerator.Generate(Templates.Fighter()).Design, Newtonsoft.Json.JsonSerializer.Create(OplanePackage.Json));
            Assert.DoesNotContain(plain["wings"]!, w => w["swing"] != null);
        }
    }
}
