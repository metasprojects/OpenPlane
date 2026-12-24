using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using Xunit;
using Xunit.Abstractions;

namespace OpenPlane.Core.Tests
{
    /// <summary>The area rule: the area curve, its rating against the perfect shape, and what it does to the top speed.</summary>
    public class AreaRuleTests
    {
        private readonly ITestOutputHelper _out;
        public AreaRuleTests(ITestOutputHelper output) { _out = output; }

        /// <summary>A round body whose area follows <paramref name="area"/> (0 nose to 1 tail), 10 m long.</summary>
        private static PlaneSpec Round(System.Func<double, double> area)
        {
            var f = new FuselageSpec { Id = "f", Name = "Body", Sides = 48, Rings = { } };
            for (int i = 0; i <= 60; i++)
            {
                double x = 0.5 - 0.5 * System.Math.Cos(System.Math.PI * i / 60), w = 2 * System.Math.Sqrt(System.Math.Max(0, area(x)) / System.Math.PI);
                f.Rings.Add(new FuselageRing { Z = 5 - 10 * x, Width = w, Height = w });
            }
            return new PlaneSpec { Name = "Round", Fuselages = { f } };
        }

        private static AreaRule Of(PlaneSpec s) { var g = DesignGenerator.Generate(s); return AreaRule.Of(g.Design, g.Meshes)!; }

        private static double SearsHaack(double x) => System.Math.Pow(System.Math.Max(0, 4 * x * (1 - x)), 1.5);

        [Fact]
        public void ThePerfectShapeRatesOne()
        {
            var a = Of(Round(SearsHaack));
            _out.WriteLine($"rating {a.Rating:0.000}, max {a.MaxAreaM2:0.000} m2, D/q {a.DragAreaM2:0.0000}");
            Assert.InRange(a.MaxAreaM2, 0.98, 1.01);
            Assert.InRange(a.Rating, 0.95, 1.08);
            Assert.Equal("", a.Tip);
            for (int j = 0; j < a.Z.Length; j++) Assert.InRange(a.Total[j] - a.Ideal[j], -0.03, 0.03);
        }

        [Fact]
        public void ABumpCostsAndAWaistSavesIt()
        {
            double Bump(double x) => 0.35 * System.Math.Exp(-System.Math.Pow((x - 0.55) / 0.08, 2));
            var bumpy = Of(Round(x => SearsHaack(x) + Bump(x)));
            Assert.True(bumpy.Rating > 1.25, $"{bumpy.Rating}");
            Assert.InRange(bumpy.BumpZ, -1.2, 0.3);

            // A wing put on a plain body is such a bump; pulling the body in where the wing is takes it away again.
            PlaneSpec Winged(double waist)
            {
                var s = Round(x => SearsHaack(x) - waist * Bump(x));
                s.Wings.Add(new WingSpec { Id = "w", Name = "Wing", Mirror = true, Root = new[] { 0.3, 0, 0.9 }, Span = 9, RootChord = 2.6, TipChord = 1.4, SweepDeg = 10 });
                return s;
            }
            var plain = Of(Winged(0)); var waisted = Of(Winged(0.8));
            _out.WriteLine($"bump {bumpy.Rating:0.00}; winged {plain.Rating:0.00} D/q {plain.DragAreaM2:0.000}; with a waist {waisted.Rating:0.00} D/q {waisted.DragAreaM2:0.000}");
            Assert.True(waisted.DragAreaM2 < 0.95 * plain.DragAreaM2);
            Assert.True(plain.Total.Max() > plain.Body.Max() + 0.1);
        }

        [Fact]
        public void PiecesInsideEachOtherCountOnce()
        {
            var one = Round(SearsHaack);
            var two = Round(SearsHaack);
            two.Fuselages.Add(new FuselageSpec { Id = "in", Name = "Inside", Sides = 24, Rings = { new FuselageRing { Z = 1, Width = 0.5, Height = 0.5 }, new FuselageRing { Z = -1, Width = 0.5, Height = 0.5 } } });
            Assert.Equal(Of(one).DragAreaM2, Of(two).DragAreaM2, 3);
        }

        [Fact]
        public void EveryTemplateGetsACurveQuickly()
        {
            foreach (var t in Templates.All.Where(t => t.Id != "blank"))
            {
                var g = DesignGenerator.Generate(t.Create());
                AreaRule.Of(g.Design, g.Meshes);
                var w = System.Diagnostics.Stopwatch.StartNew();
                var a = AreaRule.Of(g.Design, g.Meshes)!;
                var ms = w.ElapsedMilliseconds;
                var r = FlightModel.Analyze(g.Design, g.Meshes);
                _out.WriteLine($"{t.Id}: rating {a.Rating:0.00}, max {a.MaxAreaM2:0.00} m2 over {a.LengthM:0.0} m, wave cd {a.DragAreaM2 / r.WingAreaM2:0.0000} (cd0 {r.Performance!.ZeroLiftDrag}), top {r.Performance.TopSpeedSeaLevelMs} / {r.Performance.TopSpeedMs} m/s, {ms} ms. {a.Tip}");
                Assert.InRange(a.Rating, 0.9, 20);
                Assert.True(ms < 400, $"{t.Id} took {ms} ms");
            }
        }
    }
}
