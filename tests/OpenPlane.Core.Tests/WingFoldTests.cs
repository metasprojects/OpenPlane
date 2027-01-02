using System;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using OpenPlane.Core.Physics;
using Xunit;
using Xunit.Abstractions;

namespace OpenPlane.Core.Tests
{
    public class WingFoldTests
    {
        private readonly ITestOutputHelper _out;
        public WingFoldTests(ITestOutputHelper o) => _out = o;

        private static double Area(double[] a, double[] b, double[] c, double[] d)
        {
            var (p, q, r, s) = (Vec3.FromArray(a), Vec3.FromArray(b), Vec3.FromArray(c), Vec3.FromArray(d));
            return (Vec3.Cross(q - p, r - p).Length + Vec3.Cross(r - p, s - p).Length) / 2;
        }
        private static double Area(WingPanel w) => Area(w.RootLeading, w.RootTrailing, w.TipTrailing, w.TipLeading) + w.Surfaces.Sum(s => Area(s.RootLeading, s.RootTrailing, s.TipTrailing, s.TipLeading));

        [Theory]
        [InlineData("fighter")]
        [InlineData("trainer")]
        [InlineData("bomber")]
        [InlineData("strike")]
        public void AFoldingWingFliesLikeTheSameWingInOnePiece(string template)
        {
            var plain = Templates.All.First(t => t.Id == template).Create();
            var fold = Templates.All.First(t => t.Id == template).Create();
            fold.Wings[0].Fold = new FoldDef { At = 0.55, AngleDeg = 110 };
            var a = DesignGenerator.Generate(plain); var b = DesignGenerator.Generate(fold);
            Assert.Equal(a.Design.Wings.Count + (fold.Wings[0].Mirror ? 2 : 1), b.Design.Wings.Count);
            Assert.InRange(b.Design.Wings.Sum(Area) / a.Design.Wings.Sum(Area), 0.9999, 1.0001);
            var x = FlightModel.Analyze(a.Design, a.Meshes); var y = FlightModel.Analyze(b.Design, b.Meshes);
            _out.WriteLine($"{template}: mass {x.EmptyMassKg:0} -> {y.EmptyMassKg:0}, stall {x.StallSpeedMs:0.0} -> {y.StallSpeedMs:0.0}, top {x.Performance!.TopSpeedMs:0} -> {y.Performance!.TopSpeedMs:0}, balance {x.CenterOfMass[2]:0.000} -> {y.CenterOfMass[2]:0.000}, lift {x.NeutralPointZ:0.000} -> {y.NeutralPointZ:0.000}; {y.Checks.First(c => c.Message.StartsWith("Folding")).Message}");
            Assert.InRange(y.EmptyMassKg / x.EmptyMassKg, 0.99, 1.01);
            Assert.InRange(y.StallSpeedMs / x.StallSpeedMs, 0.98, 1.02);
            Assert.InRange(y.Performance!.TopSpeedMs / x.Performance!.TopSpeedMs, 0.98, 1.02);
            // Cutting the wing must not move its lift: ticking "Folds up" turned a stable plane into an unstable one.
            double chord = a.Design.Wings.Sum(Area) / (2 * a.Design.Wings.Max(w => System.Math.Abs(w.TipLeading[0])));
            Assert.InRange((y.NeutralPointZ - x.NeutralPointZ) / chord, -0.01, 0.01);
            Assert.InRange(y.StaticMarginPercent - x.StaticMarginPercent, -1, 1);
            Assert.InRange(y.GameMarginPercent - x.GameMarginPercent, -1, 1);
            // A surface across the hinge is two lengths of itself, with the same controls.
            var both = b.Design.Wings.Where(w => w.Name == b.Design.Wings[0].Name).ToList();
            Assert.Equal(a.Design.Wings.Where(w => w.Name == a.Design.Wings[0].Name).SelectMany(w => w.Surfaces).SelectMany(s => s.Inputs).Select(i => i.Axis).Distinct().OrderBy(s => s), both.SelectMany(w => w.Surfaces).SelectMany(s => s.Inputs).Select(i => i.Axis).Distinct().OrderBy(s => s));
        }

        [Fact]
        public void BothTipsGoUp()
        {
            var spec = Templates.Fighter();
            spec.Wings[0].Fold = new FoldDef { At = 0.5, AngleDeg = 90 };
            var d = DesignGenerator.Generate(spec).Design;
            var tips = d.Wings.Where(w => w.FoldDeg.HasValue).ToList();
            Assert.Equal(2, tips.Count);
            foreach (var t in tips)
            {
                double span = System.Math.Abs(t.TipLeading[0] - t.RootLeading[0]);
                var p = WingFold.Folded(t, t.TipLeading);
                Assert.InRange(p.Y - t.RootLeading[1], 0.8 * span, 1.2 * span);
                Assert.InRange((WingFold.Folded(t, t.RootTrailing) - Vec3.FromArray(t.RootTrailing)).Length, 0, 1e-9);
            }
            double open = 2 * d.Wings.Max(w => System.Math.Abs(w.TipLeading[0])), folded = WingFold.FoldedWidth(d)!.Value;
            _out.WriteLine($"{open:0.00} m -> {folded:0.00} m");
            Assert.InRange(folded, 0.4 * open, 0.85 * open);
            Assert.Null(WingFold.FoldedWidth(DesignGenerator.Generate(Templates.Fighter()).Design));

            // Numbers out of range from a file are pulled back; a swing wing doesn't fold.
            tips[0].FoldDeg = 5000; DesignValidator.Check(d, DesignGenerator.Generate(spec).Meshes);
            Assert.Equal(170, tips[0].FoldDeg);
            spec.Wings[0].Swing = new SwingDef();
            Assert.DoesNotContain(DesignGenerator.Generate(spec).Design.Wings, w => w.FoldDeg.HasValue);
        }
    }
}
