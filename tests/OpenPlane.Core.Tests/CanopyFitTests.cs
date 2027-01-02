using System;
using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Skin;
using Xunit;
using Xunit.Abstractions;

namespace OpenPlane.Core.Tests
{
    /// <summary>The fitted canopy: on every template it closes onto the skin, covers the pilot, and can be fitted again.</summary>
    public class CanopyFitTests
    {
        private readonly ITestOutputHelper _out;
        public CanopyFitTests(ITestOutputHelper output) { _out = output; }

        [Fact]
        public void ItClosesOntoTheSkinOfEveryTemplate()
        {
            foreach (var t in Templates.All.Where(t => t.Id != "blank"))
            {
                var s = t.Create();
                bool fits = CanopyFit.Apply(s);
                _out.WriteLine($"{t.Id}: {(fits ? "fits" : "no body under the eye")}");
                if (!fits) continue;
                var glass = s.Shapes.Single(x => x.Id == CanopyFit.GlassId);
                Assert.Single(s.Shapes, x => x.Id == CanopyFit.FrameId);
                Assert.DoesNotContain(s.Shapes, x => x.Id == "canopy-bows");
                var eye = s.Cockpit!.EyeOrDefault();
                var at = glass.Vertices.Select(v => new[] { v[0] + glass.Position[0], v[1] + glass.Position[1], v[2] + glass.Position[2] }).ToList();
                Assert.All(at, v => Assert.All(v, x => Assert.False(double.IsNaN(x) || double.IsInfinity(x))));
                Assert.True(at.Max(v => v[1]) > eye[1] + 0.15, $"{t.Id}: no headroom");
                Assert.True(at.Max(v => v[2]) > eye[2] + 0.3 && at.Min(v => v[2]) < eye[2] - 0.3, $"{t.Id}: too short");

                // Each side's edge lies on the skin: a finger under it, never floating.
                var skin = CanopyFit.Skin(s);
                const int row = 29;
                int rows = at.Count / row, floating = 0, sides = 0; double worst = 0;
                for (int i = 0; i < rows; i++)
                    foreach (int k in new[] { 0, row - 1 })
                    {
                        var p = at[i * row + k];
                        if (!(CockpitOpening.HighestAt(skin, p[0], p[2], p[1] + 0.4) is double top)) continue;
                        sides++; worst = System.Math.Max(worst, p[1] - top);
                        if (p[1] > top + 0.02) floating++;
                    }
                _out.WriteLine($"   {rows} sections, {sides} edges over skin, {floating} floating, highest {worst * 1000:0} mm");
                Assert.True(floating <= sides / 20, $"{t.Id}: {floating} of {sides} edges float");

                // It faces outward: seen from the middle of the glass, every big face looks away.
                double cy = s.Cockpit.EyeOrDefault()[1] - 0.2; int inward = 0;
                foreach (var f in glass.Faces)
                {
                    double[] a = at[f[0]], b = at[f[1]], c = at[f[2]];
                    double nx = (b[1] - a[1]) * (c[2] - a[2]) - (b[2] - a[2]) * (c[1] - a[1]), ny = (b[2] - a[2]) * (c[0] - a[0]) - (b[0] - a[0]) * (c[2] - a[2]), nz = (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0]);
                    if (nx * nx + ny * ny + nz * nz < 1e-8) continue;
                    if (nx * (a[0] - glass.Position[0]) + ny * (a[1] - cy) + nz * (a[2] - eye[2]) < 0) inward++;
                }
                Assert.True(inward <= glass.Faces.Count / 20, $"{t.Id}: {inward} of {glass.Faces.Count} faces look in");

                // Fitted again it is replaced, not doubled.
                int n = s.Shapes.Count;
                Assert.True(CanopyFit.Apply(s));
                Assert.Equal(n, s.Shapes.Count);
            }
        }

        [Fact]
        public void ItsSizeCanBeSet()
        {
            var s = Templates.StrikeFighter();
            double Size(int axis, Func<IEnumerable<double>, double> f) { var g = s.Shapes.Single(x => x.Id == CanopyFit.GlassId); return f(g.Vertices.Select(v => v[axis] + g.Position[axis])); }
            Assert.True(CanopyFit.Apply(s));
            var eye = s.Cockpit!.EyeOrDefault();
            double usualBack = Size(2, v => v.Min()), usualTop = Size(1, v => v.Max()); int frame = s.Shapes.Single(x => x.Id == CanopyFit.FrameId).Vertices.Count;
            s.Cockpit.Canopy = new CanopyDef();
            Assert.True(CanopyFit.Apply(s));
            Assert.Equal(usualBack, Size(2, v => v.Min()), 6); Assert.Equal(usualTop, Size(1, v => v.Max()), 6);
            s.Cockpit.Canopy = new CanopyDef { AheadM = 1.5, BehindM = 2.2, AboveM = 0.3, Bows = 0 };
            Assert.True(CanopyFit.Apply(s));
            Assert.Equal(eye[2] - 2.2, Size(2, v => v.Min()), 2); Assert.Equal(usualTop + 0.06, Size(1, v => v.Max()), 2);
            Assert.True(s.Shapes.Single(x => x.Id == CanopyFit.FrameId).Vertices.Count < frame);
            Assert.Equal(2.2, s.Cockpit.Clone().Canopy!.BehindM);
        }

        /// <summary>The glass can end at a frame, with a painted fairing behind it; fitted again it is replaced, and goes when it isn't wanted.</summary>
        [Fact]
        public void ItCanHaveASolidEnd()
        {
            var s = Templates.StrikeFighter(); s.Cockpit!.Canopy = new CanopyDef { BehindM = 1.9, FrameM = 0.05 };
            ShapeSpec Of(string id) => s.Shapes.Single(x => x.Id == id);
            double Back(string id) => Of(id).Vertices.Min(v => v[2] + Of(id).Position[2]);
            Assert.True(CanopyFit.Apply(s)); double end = Back(CanopyFit.GlassId); int frame = Of(CanopyFit.FrameId).Vertices.Count; Assert.DoesNotContain(s.Shapes, x => x.Id == CanopyFit.TailId);
            s.Cockpit.Canopy.TailM = 0.6; Assert.True(CanopyFit.Apply(s)); int n = s.Shapes.Count; double top = Of(CanopyFit.GlassId).Vertices.Max(v => v[1] + Of(CanopyFit.GlassId).Position[1]);
            Assert.Equal(end + 0.6, Back(CanopyFit.GlassId), 2); Assert.Equal(end, Back(CanopyFit.TailId), 2); Assert.Null(Of(CanopyFit.TailId).MaterialId); Assert.True(Of(CanopyFit.FrameId).Vertices.Count > frame, "no frame where the glass ends");
            foreach (var id in new[] { CanopyFit.GlassId, CanopyFit.TailId }) Assert.All(Of(id).Faces, f => Assert.All(f, v => Assert.InRange(v, 0, Of(id).Vertices.Count - 1)));
            Assert.DoesNotContain(DesignGenerator.Generate(s).Notes, x => x.ItemId == CanopyFit.TailId);      // a closed shape
            Assert.True(CanopyFit.Apply(s)); Assert.Equal(n, s.Shapes.Count); Assert.Equal(top, Of(CanopyFit.GlassId).Vertices.Max(v => v[1] + Of(CanopyFit.GlassId).Position[1]), 4);
            var paint = Of(CanopyFit.TailId).PaintArea = new PaintArea(); s.Cockpit.Canopy.TailM = 0.7; Assert.True(CanopyFit.Apply(s)); Assert.Same(paint, Of(CanopyFit.TailId).PaintArea);      // fitted again it keeps its paint
            s.Cockpit.Canopy.TailM = null; Assert.True(CanopyFit.Apply(s)); Assert.DoesNotContain(s.Shapes, x => x.Id == CanopyFit.TailId); Assert.Equal(end, Back(CanopyFit.GlassId), 4);
        }

        /// <summary>
        /// Seen from the side the glass runs in one curve from its highest place into the back of the body: it never goes down and up again, and
        /// a solid end carries it on from the same width and height at the same slope. Measured from the body underneath it dipped where a
        /// low deck ends at a high back, as on the Wren and the Kite, and the end stood behind it like a hood.
        /// </summary>
        [Theory]
        [InlineData("fighter", 0.62)]
        [InlineData("trainer", 0.5)]
        [InlineData("trainer", 0.9)]
        [InlineData("trainer", null)]
        [InlineData("strike", 0.6)]
        [InlineData("back", 0.7)]
        public void TheGlassRunsSmoothlyIntoTheBack(string id, double? solid)
        {
            PlaneSpec s;
            if (id != "back") s = Templates.All.Single(t => t.Id == id).Create();
            else
            {
                // A box for a back, standing up half a metre from one place to the next.
                s = Templates.Trainer(); var eye = s.Cockpit!.EyeOrDefault(); double deck = CockpitOpening.HighestAt(CanopyFit.Skin(s), 0.003, eye[2] - 1, eye[1] + 0.6)!.Value, z0 = eye[2] - 0.9, z1 = z0 - 2.5, x = 0.24, y0 = deck - 0.3, y1 = deck + 0.5;
                s.Shapes.Add(new ShapeSpec { Id = "back", Name = "Back", Source = "mesh",
                    Vertices = new[] { (-x, y0, z0), (x, y0, z0), (x, y1, z0), (-x, y1, z0), (-x, y0, z1), (x, y0, z1), (x, y1, z1), (-x, y1, z1) }.Select(v => new[] { v.Item1, v.Item2, v.Item3 }).ToList(),
                    Faces = new[] { new[] { 0, 1, 2, 3 }, new[] { 5, 4, 7, 6 }, new[] { 4, 0, 3, 7 }, new[] { 1, 5, 6, 2 }, new[] { 3, 2, 6, 7 }, new[] { 4, 5, 1, 0 } }.ToList() });
                s.Cockpit.Canopy = new CanopyDef { BehindM = 2.0, FrameM = 0.05 };
            }
            s.Cockpit!.Canopy ??= new CanopyDef(); s.Cockpit.Canopy.TailM = solid;
            Assert.True(CanopyFit.Apply(s));
            const int row = 29;
            List<(double Z, double Top, double Wide, double Foot)> Rows(string shape)
            {
                var x = s.Shapes.SingleOrDefault(q => q.Id == shape); if (x == null) return new();
                return Enumerable.Range(0, x.Vertices.Count / row).Select(i => x.Vertices.Skip(i * row).Take(row).ToList()).Select(v => (v[0][2] + x.Position[2], v.Max(p => p[1]) + x.Position[1], v.Max(p => p[0]) + x.Position[0], v[0][1] + x.Position[1])).ToList();
            }
            var glass = Rows(CanopyFit.GlassId); var tail = Rows(CanopyFit.TailId); var all = glass.Concat(tail.Skip(1)).ToList();
            foreach (var r in all.Where((_, i) => i % 3 == 0 || i >= glass.Count - 1)) _out.WriteLine($"{r.Z:0.00} top {r.Top:0.000} wide {r.Wide:0.000} foot {r.Foot:0.000}");
            int peak = all.FindIndex(r => r.Top == all.Max(q => q.Top));
            for (int i = 1; i < all.Count; i++) Assert.True(i <= peak ? all[i].Top > all[i - 1].Top - 0.001 : all[i].Top < all[i - 1].Top + 0.001, $"the top line dips at {all[i].Z:0.00}: {all[i - 1].Top:0.000} to {all[i].Top:0.000}");
            // It comes down onto the back, no step at the very end.
            var skin = CanopyFit.Skin(s); double? at = CockpitOpening.HighestAt(skin, 0.003, all.Last().Z, all.Max(r => r.Top) + 0.1);
            Assert.NotNull(at); Assert.InRange(all.Last().Top - at!.Value, -0.012, 0.012);
            Assert.Equal(solid != null, tail.Count > 0); if (solid == null) return;

            // The joint: the same section, and neither the top line nor the sides bend there.
            var a = glass.Last(); var b = tail.First();
            Assert.Equal(a.Z, b.Z, 3); Assert.Equal(a.Top, b.Top, 3); Assert.Equal(a.Wide, b.Wide, 3); Assert.Equal(a.Foot, b.Foot, 3);
            double Slope(List<(double Z, double Top, double Wide, double Foot)> l, int i, bool top) => ((top ? l[i].Top - l[i + 1].Top : l[i].Wide - l[i + 1].Wide)) / (l[i].Z - l[i + 1].Z);
            foreach (bool top in new[] { true, false }) { double ahead = Slope(glass, glass.Count - 2, top), behind = Slope(tail, 0, top); Assert.True(System.Math.Abs(ahead - behind) < 0.10, $"{(top ? "the top line" : "the side")} bends at the joint: {ahead:0.00} to {behind:0.00}"); }
            // And the solid end lies down on the back all round, so there is no lip of a hood at its end.
            if (id == "strike") return;
            var end = s.Shapes.Single(q => q.Id == CanopyFit.TailId); var last = end.Vertices.Skip(end.Vertices.Count - row).ToList(); var at3 = end.Position;
            double? Over(double[] v) => v[1] + at3[1] - CockpitOpening.HighestAt(skin, v[0] + at3[0], v[2] + at3[2], all.Max(r => r.Top) + 0.1);
            Assert.All(last, v => Assert.True(!(CockpitOpening.HighestAt(skin, v[0] + end.Position[0], v[2] + end.Position[2], all.Max(r => r.Top) + 0.1) < v[1] + end.Position[1] - 0.012), "the end stands off the back"));
            if (id == "back") return;      // (a box has upright sides: how high something is over it says nothing beside them)
            // Its rear edge is one clean line: a few millimetres over the back right up to it, nowhere the back shows through, and then a small lip under it.
            int rows = end.Vertices.Count / row; Assert.All(last.Skip(1).Take(row - 2), v => Assert.InRange(Over(v) ?? -0.012, -0.020, -0.008));
            double least = 1, most = 0;
            for (int i = rows / 2; i < rows - 1; i++) for (int k = 1; k < row - 1; k++)
                {
                    double[] P(int a, int b) => end.Vertices[a * row + b];
                    var on = new List<double[]> { P(i, k) }; if (i < rows - 2 && k < row - 2) on.Add(Enumerable.Range(0, 3).Select(q => (P(i, k)[q] + P(i + 1, k)[q] + P(i, k + 1)[q] + P(i + 1, k + 1)[q]) / 4).ToArray());
                    foreach (var v in on) if (Over(v) is double h) { least = System.Math.Min(least, h); if (i == rows - 2) most = System.Math.Max(most, h); }
                }
            _out.WriteLine($"over the back {least * 1000:0.0} mm at least, {most * 1000:0.0} mm at most at the rear edge");
            Assert.True(least > 0.001, $"the back shows through the end: {least * 1000:0.0} mm"); Assert.InRange(most, 0.002, 0.010);
            var edge = Enumerable.Range(1, row - 2).Select(k => end.Vertices[(rows - 2) * row + k]).ToList(); Assert.True(edge.Max(v => v[2]) - edge.Min(v => v[2]) < 0.001, "the rear edge isn't straight");
        }

        /// <summary>
        /// A second seat behind the first: one long opening in the skin, a canopy highest over the second helmet with a bow between the two, a
        /// panel and controls for each that can be read from its own seat, and nothing of it left when the seat is taken out again.
        /// </summary>
        [Theory]
        [InlineData(CockpitKits.AnalogJet)]
        [InlineData(CockpitKits.Glass)]
        [InlineData(CockpitKits.StrikeFighter)]
        public void ASecondSeatFitsBehindTheFirst(string kit)
        {
            var s = Templates.Trainer(); s.Cockpit!.Canopy = new CanopyDef { BehindM = 1.3, FrameM = 0.05, TailM = 0.5, Bows = 3 };
            Assert.True(CanopyFit.Apply(s)); Assert.True(CockpitKits.Apply(s, kit));
            CockpitOpening Hole() { var g = DesignGenerator.Generate(s); return CockpitOpening.Plan(g.Design, g.Meshes)!; }
            double Of(string id, int axis, bool most) { var x = s.Shapes.Single(q => q.Id == id); var v = x.Vertices.Select(p => p[axis] + x.Position[axis]); return most ? v.Max() : v.Min(); }
            var alone = Hole(); int shapes = s.Shapes.Count, dials = s.Instruments.Count; double back = Of(CanopyFit.GlassId, 2, false);

            s.Cockpit.RearSeat = new RearSeatDef { BehindM = 1.4, UpM = 0.2 }; CockpitKits.Refit(s);
            var eye = s.Cockpit.EyeOrDefault(); var rear = s.Cockpit.RearEye()!; var two = Hole();
            Assert.Equal(eye[2] - 1.4, rear[2], 6); Assert.Equal(eye[1] + 0.2, rear[1], 6);
            Assert.Equal(alone.Z1, two.Z1, 2); Assert.True(two.Z0 < rear[2] - 0.4, $"the opening ends {rear[2] - two.Z0:0.00} m behind the second pilot");
            Assert.True(two.Holds(rear[0], rear[1] - 0.5, rear[2]) && two.Holds(0, eye[1] - 0.5, eye[2] - 0.7), "skin left between or over the seats");
            Assert.Equal(back - 1.4, Of(CanopyFit.GlassId, 2, false), 1);
            // Clear over both helmets, and no lower over the second.
            var glass = s.Shapes.Single(x => x.Id == CanopyFit.GlassId);
            double Over(double z) => glass.Vertices.Select(v => (z: v[2] + glass.Position[2], y: v[1] + glass.Position[1])).GroupBy(v => v.z).OrderBy(g => System.Math.Abs(g.Key - z)).First().Max(v => v.y);
            Assert.InRange(Over(eye[2]) - eye[1], 0.16, 0.40); Assert.InRange(Over(rear[2]) - rear[1], 0.16, 0.30); Assert.True(Over(eye[2] + 0.6) < Over(eye[2]) - 0.1);
            // Each has a panel, a seat and a stick; only the first has a head-up display.
            foreach (var id in new[] { "ck-panel", "ck-2-panel", "ck-seat", "ck-2-seat" }) Assert.Single(s.Shapes, x => x.Id == id);
            Assert.Single(s.Instruments, x => x.Kind == "hud"); Assert.Equal(2, s.Instruments.Count(x => x.Reads == "stick" || x.Id.EndsWith("stick")));
            Assert.True(Of("ck-2-glare", 2, true) < Of("ck-seat", 2, false) + 0.02, "the second panel stands in the front seat");
            var g2 = DesignGenerator.Generate(s); var seen = OpenPlane.Core.Physics.CockpitSight.Look(g2.Design, g2.Meshes, two)!;
            Assert.Empty(seen.Instruments.Where(i => !i.Seen).Select(i => $"{i.Name}: {i.Why}"));
            Assert.Empty(CockpitKits.Checks(g2.Design).Where(n => n.Contains("out of reach")));
            CanopyFit.Hinge(s); Assert.Equal(new double[] { 0, 0, 1 }, s.Shapes.Single(x => x.Id == CanopyFit.GlassId).Motion!.Axis);

            s.Cockpit.RearSeat = null; CockpitKits.Refit(s);
            Assert.Equal(shapes, s.Shapes.Count); Assert.Equal(dials, s.Instruments.Count); Assert.Equal(back, Of(CanopyFit.GlassId, 2, false), 3);
        }

        /// <summary>A broad frame's bows stand in the rails on both sides: none ends in the air above them, on any starter plane.</summary>
        [Fact]
        public void TheBowsStandInTheRails()
        {
            int seen = 0;
            // The finished planes, and the plain samples they took the place of: simple shapes the fitted canopy has to suit as well.
            var plain = new[] { ("plain trainer", (Func<PlaneSpec>)Templates.Trainer), ("plain fighter", Templates.Fighter), ("plain bomber", Templates.Bomber), ("plain strike fighter", Templates.StrikeFighter) };
            foreach (var t in Templates.All.Concat(plain.Select(x => new PlaneTemplate(x.Item1, "", "", x.Item2))))
            {
                double[][] Made(int bows, double? wide)
                {
                    var s = t.Create(); if (s.Cockpit == null) return Array.Empty<double[]>();
                    s.Cockpit.Canopy = new CanopyDef { Bows = bows, FrameM = 0.055, BowM = wide };
                    return CanopyFit.Apply(s) ? s.Shapes.Single(x => x.Id == CanopyFit.FrameId) is var f ? f.Vertices.Select(v => new[] { v[0] + f.Position[0], v[1] + f.Position[1], v[2] + f.Position[2] }).ToArray() : Array.Empty<double[]>() : Array.Empty<double[]>();
                }
                var rails = Made(0, null); var both = Made(1, 0.026);
                if (rails.Length == 0) continue;
                var eye = t.Create().Cockpit!.EyeOrDefault(); double z = eye[2] - 0.46;
                var bow = both.Where(v => System.Math.Abs(v[2] - z) < 0.0135 && !rails.Any(r => System.Math.Abs(r[0] - v[0]) + System.Math.Abs(r[1] - v[1]) + System.Math.Abs(r[2] - v[2]) < 1e-4)).ToList();
                if (bow.Count == 0) continue;
                seen++;
                foreach (int side in new[] { -1, 1 })
                {
                    double low = bow.Where(v => side * (v[0] - (System.Math.Abs(eye[0]) > 0.12 ? 0 : eye[0])) > 0.05).Min(v => v[1]);
                    double top = rails.Where(v => side * (v[0] - (System.Math.Abs(eye[0]) > 0.12 ? 0 : eye[0])) > 0.05).OrderBy(v => System.Math.Abs(v[2] - z)).Take(4).Max(v => v[1]);
                    Assert.True(low < top - 0.01, $"{t.Id}: the bow ends {(low - top) * 100:0.0} cm above the rail");
                }
            }
            Assert.True(seen > 3, $"only {seen} planes looked at");
        }
    }
}
