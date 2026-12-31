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
            var s = Templates.All.Single(t => t.Id == "strike").Create();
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

        /// <summary>A broad frame's bows stand in the rails on both sides: none ends in the air above them, on any starter plane.</summary>
        [Fact]
        public void TheBowsStandInTheRails()
        {
            int seen = 0;
            foreach (var t in Templates.All)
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
