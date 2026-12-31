using System.Linq;
using OpenPlane.Core.Builder;
using Xunit;
using Xunit.Abstractions;

namespace OpenPlane.Core.Tests
{
    public class AutoGearTests
    {
        private readonly ITestOutputHelper _out;
        public AutoGearTests(ITestOutputHelper o) => _out = o;

        /// <summary>A rail at the wingtip is no body: it must not pull the main legs out along the wing.</summary>
        [Fact]
        public void DetailsAtTheWingtipDontMoveTheLegs()
        {
            foreach (var t in Templates.All)
            {
                var s = t.Create();
                if (s.Fuselages.Count == 0) continue;
                double Track() => GearPlacer.AutoPlace(s).Single(g => g.Kind == "main").Position[0];
                double before = Track();
                double tip = s.Wings.Count == 0 ? 5 : s.Wings.Max(w => System.Math.Abs(w.Root?[0] ?? 0) + w.Span);
                for (int i = 0; i < 9; i++)
                    s.Shapes.Add(new ShapeSpec { Id = "rail" + i, Name = "Rail", Source = "mesh", Position = new[] { tip, 0.0, 2.0 - i * 0.5 }, Mirror = true,
                        Vertices = Enumerable.Range(0, 8).Select(k => new[] { (k & 1) * 0.1, (k & 2) * 0.05, (k & 4) * 0.125 }).ToList(),
                        Faces = new[] { new[] { 0, 2, 3, 1 }, new[] { 4, 5, 7, 6 }, new[] { 0, 1, 5, 4 }, new[] { 2, 6, 7, 3 }, new[] { 0, 4, 6, 2 }, new[] { 1, 3, 7, 5 } }.ToList() });
                double after = Track();
                _out.WriteLine($"{t.Id}: {before} -> {after}");
                Assert.InRange(after, before - 0.3, before + 0.3);
            }
        }
    }
}
