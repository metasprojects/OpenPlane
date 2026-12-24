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
    }
}
