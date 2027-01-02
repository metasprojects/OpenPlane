using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using OpenPlane.Core.Physics;
using OpenPlane.Core.Skin;
using Xunit;
using Xunit.Abstractions;

namespace OpenPlane.Core.Tests
{
    using Math = System.Math;

    /// <summary>Points along a wing, each with its own depth, place, twist and section.</summary>
    public class WingStationTests
    {
        private readonly ITestOutputHelper _out;
        public WingStationTests(ITestOutputHelper o) => _out = o;

        private static double Quad(double[] a, double[] b, double[] c, double[] d)
        {
            Vec3 p = Vec3.FromArray(a), q = Vec3.FromArray(b), r = Vec3.FromArray(c), s = Vec3.FromArray(d);
            return (Vec3.Cross(q - p, r - p).Length + Vec3.Cross(r - p, s - p).Length) / 2;
        }
        private static double Area(WingPanel w) => Quad(w.RootLeading, w.RootTrailing, w.TipTrailing, w.TipLeading) + w.Surfaces.Sum(s => Quad(s.RootLeading, s.RootTrailing, s.TipTrailing, s.TipLeading));
        private static List<WingPanel> Right(AircraftDesign d, string name) => d.Wings.Where(w => w.Name == name + " (right)").ToList();

        [Theory]
        [InlineData("trainer")]
        [InlineData("bomber")]
        [InlineData("strike")]
        public void ANewPointChangesNothing(string template)
        {
            PlaneSpec Make() => template == "strike" ? Templates.StrikeFighter() : Templates.All.First(t => t.Id == template).Create();
            var plain = Make(); var cut = Make();
            // (From a straight wing: what a point leaves out follows the line from root to tip, not the points a wing like the Wren's has already.)
            plain.Wings[0].Stations = null; cut.Wings[0].Stations = new List<WingStation> { new WingStation { AtPct = 40 }, new WingStation { AtPct = 70 } };
            var a = DesignGenerator.Generate(plain); var b = DesignGenerator.Generate(cut);
            Assert.Equal(3, Right(b.Design, cut.Wings[0].Name).Count);
            Assert.InRange(b.Design.Wings.Sum(Area) / a.Design.Wings.Sum(Area), 0.9998, 1.0002);
            var x = FlightModel.Analyze(a.Design, a.Meshes); var y = FlightModel.Analyze(b.Design, b.Meshes);
            _out.WriteLine($"{template}: mass {x.EmptyMassKg:0} -> {y.EmptyMassKg:0}, stall {x.StallSpeedMs:0.0} -> {y.StallSpeedMs:0.0}, top {x.Performance!.TopSpeedMs:0} -> {y.Performance!.TopSpeedMs:0}, lift {x.NeutralPointZ:0.000} -> {y.NeutralPointZ:0.000}");
            Assert.InRange(y.EmptyMassKg / x.EmptyMassKg, 0.99, 1.01);
            Assert.InRange(y.StallSpeedMs / x.StallSpeedMs, 0.98, 1.02);
            Assert.InRange(y.Performance!.TopSpeedMs / x.Performance!.TopSpeedMs, 0.98, 1.02);
            Assert.InRange(y.StaticMarginPercent - x.StaticMarginPercent, -1.5, 1.5);   // about 6 cm: flaps are cut at the points too
        }

        [Fact]
        public void EveryStretchMeetsTheNextAndPointsComeInOrder()
        {
            var spec = Templates.Trainer(); var w = spec.Wings[0];
            w.Stations = new List<WingStation> { new WingStation { AtPct = 80, Rise = 0.4, TwistDeg = -3, ThicknessRatio = 0.08 }, new WingStation { AtPct = 30, Chord = w.RootChord * 1.1, Back = -0.2, Camber = 0.03 }, new WingStation { AtPct = 30.1 } };
            foreach (var curved in new[] { false, true })
            {
                w.Curved = curved; var d = DesignGenerator.Generate(spec).Design; var all = Right(d, w.Name);
                Assert.Equal(curved ? 8 : 3, all.Count);   // rounded: 3 + 3 + 2
                for (int i = 0; i + 1 < all.Count; i++)
                {
                    Assert.True(Vec3.Distance(Vec3.FromArray(all[i].TipLeading), Vec3.FromArray(all[i + 1].RootLeading)) < 1e-6);
                    Assert.Equal(all[i].TipTwistDeg, all[i + 1].RootTwistDeg, 6);
                    Assert.Equal(all[i].Section?.TipThickness ?? all[i].ThicknessRatio, all[i + 1].ThicknessRatio, 6);
                }
                // The skins meet too: the last row of one stretch is the first of the next.
                var shapes = WingShape.Of(d).Take(all.Count).Select(s => s.Panel()).ToList();
                foreach (var m in shapes) Assert.All(m.Positions, v => Assert.False(double.IsNaN(v)));
                for (int i = 0; i + 1 < shapes.Count; i++)
                {
                    var next = Points(shapes[i + 1]); double far = all[i].TipLeading[0];
                    var end = Points(shapes[i]).Where(p => Math.Abs(p.X - far) < 0.002).ToList();
                    Assert.NotEmpty(end);
                    Assert.All(end, p => Assert.True(next.Min(q => Vec3.Distance(p, q)) < 0.03));
                }
            }
        }

        private static List<Vec3> Points(SkinMesh m) => Enumerable.Range(0, m.Positions.Count / 3).Select(i => new Vec3(m.Positions[i * 3], m.Positions[i * 3 + 1], m.Positions[i * 3 + 2])).ToList();

        [Fact]
        public void FoldingSwingingAndTurningWingsKeepWorking()
        {
            var spec = Templates.Fighter(); var w = spec.Wings[0]; var points = new List<WingStation> { new WingStation { AtPct = 30, Chord = w.RootChord * 0.8 }, new WingStation { AtPct = 85 } };
            w.Stations = points; w.Fold = new FoldDef { At = 0.6, AngleDeg = 100 };
            var d = DesignGenerator.Generate(spec).Design; var all = Right(d, w.Name);
            Assert.Equal(4, all.Count);                                      // cut at the hinge as well
            Assert.Equal(new double?[] { null, null, 100, null }, all.Select(p => p.FoldDeg));
            // Everything beyond the hinge goes up with it, on both sides, and the plane gets narrower.
            Assert.Equal(new[] { 2, 2 }, Enumerable.Range(0, 4).Select(i => d.Wings.IndexOf(all[i])).Select(i => WingFold.Beyond(d.Wings).TryGetValue(i, out int h) ? h - d.Wings.IndexOf(all[0]) : -1).Where(h => h >= 0));
            Assert.Equal(4, WingFold.Beyond(d.Wings).Count);
            Assert.True(WingFold.Folded(all[2], all[3].TipLeading).Y > all[2].RootLeading[1] + 0.3);
            Assert.True(WingFold.FoldedWidth(d) < 2 * 0.75 * all[3].TipLeading[0]);

            // A hinge close to a point uses the point.
            w.Fold.At = 0.31; Assert.Equal(3, Right(DesignGenerator.Generate(spec).Design, w.Name).Count);

            // One that turns as a whole stays in one piece, and the player is told.
            w.Fold = null; w.Moving = new SurfaceSpec { Type = "elevator" };
            var r = DesignGenerator.Generate(spec); Assert.Single(Right(r.Design, w.Name)); Assert.Contains(r.Notes, m => m.Message.Contains("points along it"));
        }

        [Fact]
        public void PointsSurviveSavingAndAPlainWingStoresNothing()
        {
            var spec = Templates.Trainer(); Assert.DoesNotContain("\"stations\"", OplanePackage.ToJson(spec)); Assert.DoesNotContain("\"curved\"", OplanePackage.ToJson(spec));
            spec.Wings[0].Stations = new List<WingStation> { new WingStation { AtPct = 45, Chord = 1.5, Rise = 0.1 } }; spec.Wings[0].Curved = true;
            var again = OplanePackage.FromJson<PlaneSpec>(OplanePackage.ToJson(spec)).Wings[0];
            Assert.True(again.Curved); Assert.Equal((45.0, 1.5, 0.1), (again.Stations![0].AtPct, again.Stations[0].Chord!.Value, again.Stations[0].Rise)); Assert.Null(again.Stations[0].TwistDeg);
        }
    }
}
