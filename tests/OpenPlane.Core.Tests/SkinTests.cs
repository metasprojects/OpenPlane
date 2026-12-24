using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using OpenPlane.Core.Skin;
using Xunit;

namespace OpenPlane.Core.Tests
{
    public class SkinTests
    {
        private static WingPanel Panel(double thickness = 0.12) => new WingPanel
        {
            RootLeading = new double[] { 0, 0, 1 }, RootTrailing = new double[] { 0, 0, -1 }, TipLeading = new double[] { 4, 0, 0.5 }, TipTrailing = new double[] { 4, 0, -0.5 },
            Up = new double[] { 0, 1, 0 }, ThicknessRatio = thickness,
        };

        private static double Volume(SkinMesh m)
        {
            double v = 0;
            for (int t = 0; t < m.Triangles.Count; t += 3) v += Vec3.Dot(m.P(m.Triangles[t]), Vec3.Cross(m.P(m.Triangles[t + 1]), m.P(m.Triangles[t + 2]))) / 6;
            return v;
        }

        [Theory]
        [InlineData(0.05)]
        [InlineData(0.12)]
        [InlineData(0.2)]
        public void AWingIsAsThickAsItsRatioAndFacesOutwards(double ratio)
        {
            var m = new WingShape(Panel(ratio), false).Panel();
            var root = Enumerable.Range(0, m.Positions.Count / 3).Select(m.P).Where(p => System.Math.Abs(p.X) < 1e-6).ToList();
            Assert.InRange(root.Max(p => p.Y) - root.Min(p => p.Y), ratio * 2 * 0.98, ratio * 2 * 1.01);
            // Thickest about 30 % back, sharp at the end, round at the nose.
            Assert.InRange(root.OrderByDescending(p => p.Y).First().Z, 1 - 2 * 0.4, 1 - 2 * 0.2);
            Assert.True(root.Where(p => p.Z < -0.999).All(p => System.Math.Abs(p.Y) < 0.005));
            // Closed and wound outwards: its volume is a wing section's (0.685 of thickness times chord).
            double mean = 0; for (int i = 0; i < 100; i++) { double c = 2 - (i + 0.5) / 100; mean += c * c / 100; }
            Assert.InRange(Volume(m), 0.95 * 0.685 * ratio * mean * 4, 1.05 * 0.685 * ratio * mean * 4);
        }

        [Fact]
        public void StripsMeetTheirPanelAndMovingOnesLeaveAGap()
        {
            var g = DesignGenerator.Generate(Templates.All.First(t => t.Id == "trainer" || t.Create().Wings.Any(w => w.Surfaces.Count > 0)).Create());
            foreach (var (w, shape) in g.Design.Wings.Zip(WingShape.Of(g.Design), (a, b) => (a, b)))
            {
                var panel = shape.Panel();
                var edge = Enumerable.Range(0, panel.Positions.Count / 3).Select(panel.P).ToList();
                foreach (var s in w.Surfaces)
                {
                    var fixedPiece = shape.Surface(s, false);
                    // A corner of the strip's front edge is on the panel's back edge, at the same height.
                    var corner = Vec3.FromArray(s.Edge == "leading" ? s.RootTrailing : s.RootLeading);
                    var top = Enumerable.Range(0, fixedPiece.Positions.Count / 3).Select(fixedPiece.P).OrderBy(p => (p - corner).Length).First();
                    if (w.Surfaces.Count(x => x.Edge == s.Edge) == 1) Assert.True(edge.Min(p => (p - top).Length) < 0.01);
                    if (s.Inputs.Count == 0) continue;
                    // Measured straight out along the wing, square to the chord: a gap at each end.
                    Vec3 rl = Vec3.FromArray(s.RootLeading), tl = Vec3.FromArray(s.TipLeading), chord = (Vec3.FromArray(s.RootTrailing) - rl).Normalized;
                    var hinge = (tl - rl).Normalized; var across = (tl - rl - chord * Vec3.Dot(tl - rl, chord)).Normalized;
                    double Span(SkinMesh m, Vec3 dir) { var q = Enumerable.Range(0, m.Positions.Count / 3).Select(i => Vec3.Dot(m.P(i), dir)).ToList(); return q.Max() - q.Min(); }
                    var turns = shape.Surface(s, true);
                    Assert.True(Span(turns, across) < Span(fixedPiece, across) - 0.004,
                        $"{w.Name} {s.Role}: across {Span(turns, across):0.0000} of {Span(fixedPiece, across):0.0000}, along the hinge {Span(turns, hinge):0.0000} of {Span(fixedPiece, hinge):0.0000}");
                }
            }
        }

        [Fact]
        public void NoWingPointIsBrokenOnAnyTemplate()
        {
            foreach (var t in Templates.All)
            {
                var d = DesignGenerator.Generate(t.Create()).Design;
                foreach (var (w, shape) in d.Wings.Zip(WingShape.Of(d), (a, b) => (a, b)))
                    foreach (var m in w.Surfaces.Select(s => shape.Surface(s, s.Inputs.Count > 0)).Prepend(shape.Panel()))
                    {
                        Assert.True(m.Triangles.Count > 0);
                        Assert.All(m.Positions.Concat(m.Normals).Concat(m.Uvs), v => Assert.False(float.IsNaN(v) || float.IsInfinity(v)));
                    }
            }
        }

        [Theory]
        [InlineData("panels")]
        [InlineData("riveted")]
        [InlineData("stealth")]
        public void SkinTilesRepeatWithoutASeamAndKeepTheirPlainSpot(string style)
        {
            const int n = 512;
            var a = SkinTexture.Make(style, 1, n)!; var b = SkinTexture.Make(style, 1, n)!;
            Assert.Equal(a.Shade, b.Shade); Assert.Equal(a.Normal, b.Normal);
            int at = (int)(SkinTexture.PlainAt / SkinTexture.TileM * n), i = at * n + at;
            Assert.InRange(a.Normal[i * 3], 127, 128); Assert.InRange(a.Normal[i * 3 + 1], 127, 128);
            Assert.InRange(a.Shade[i * 3], (int)(SkinTexture.Level * 255) - 1, (int)(SkinTexture.Level * 255) + 1);
            // Mostly the paint as chosen, with darker seams: never washed out or black overall.
            Assert.InRange(a.Shade.Average(v => (double)v), 200, 245);
            // Across the tile's own edge the shade changes no more than across the seams inside it.
            double Step(int x) { int l = (x + n - 1) % n; return Enumerable.Range(0, n).Average(y => System.Math.Abs(a.Shade[(y * n + x) * 3] - a.Shade[(y * n + l) * 3])); }
            Assert.True(Step(0) <= 1.5 * Enumerable.Range(1, n - 1).Max(Step));
        }

        [Fact]
        public void SmoothHasNoTileAndWearDirties()
        {
            Assert.Null(SkinTexture.Make("smooth", 1)); Assert.Null(SkinTexture.Make("no such", 1));
            double Mean(int wear) => SkinTexture.Make("riveted", wear, 256)!.Shade.Average(v => (double)v);
            Assert.True(Mean(0) > Mean(1) && Mean(1) > Mean(2));
        }

        [Fact]
        public void MaterialsPickTheirSkin()
        {
            var d = new AircraftDesign();
            Assert.Equal("panels", DesignMaterials.SkinOf(d, DesignMaterials.PaintOf(d)));
            d.Paint = new PaintDef { Skin = "riveted", Wear = 9 };
            Assert.Equal("riveted", DesignMaterials.SkinOf(d, new MaterialDef()));
            Assert.Equal("stealth", DesignMaterials.SkinOf(d, new MaterialDef { Skin = "stealth" }));
            Assert.Equal("smooth", DesignMaterials.SkinOf(d, new MaterialDef { Finish = "Fabric" }));
            Assert.Equal("smooth", DesignMaterials.SkinOf(d, MaterialDef.DefaultGlass()));
            Assert.Equal(2, DesignMaterials.WearOf(d));
            // A plane that never chose writes neither.
            var json = OplanePackage.ToJson(new AircraftDesign());
            Assert.DoesNotContain("\"skin\"", json); Assert.DoesNotContain("\"wear\"", json);
        }
    }
}
