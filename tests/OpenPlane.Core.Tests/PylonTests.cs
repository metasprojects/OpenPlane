using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Skin;
using Xunit;

namespace OpenPlane.Core.Tests
{
    /// <summary>The pylons made to fit between a wing and the stations under it.</summary>
    public class PylonTests
    {
        private static (AircraftDesign design, List<MeshData> meshes, List<MeshData?> pylons) Of(PlaneSpec spec)
        {
            var g = DesignGenerator.Generate(spec);
            return (g.Design, g.Meshes, Pylon.For(g.Design, g.Meshes));
        }

        private static double Low(MeshData m) => Enumerable.Range(0, m.Vertices.Length / 3).Min(i => m.Vertices[i * 3 + 1]);
        private static double High(MeshData m) => Enumerable.Range(0, m.Vertices.Length / 3).Max(i => m.Vertices[i * 3 + 1]);

        [Fact]
        public void EveryStarterWingStationIsJoinedToItsWing()
        {
            for (int s = 0; s < Templates.Starters.Count; s++)
            {
                var (d, meshes, pylons) = Of(Templates.Starter(s));
                for (int i = 0; i < d.Hardpoints.Count; i++)
                {
                    var h = d.Hardpoints[i]; var p = pylons[i];
                    if (h.Internal) { Assert.Null(p); continue; }
                    if (p == null) continue;                            // (a wingtip rail sits on the wing itself)
                    Assert.InRange(Low(p), h.Position[1] - 0.03, h.Position[1]);
                    Assert.True(High(p) > h.Position[1] + Pylon.LeastM, d.Name + ": the pylon reaches up to the wing");
                    Assert.True(High(p) < h.Position[1] + 0.75, d.Name + ": the pylon comes out on top of the wing");
                }
                Assert.True(pylons.Count(p => p != null) >= 2, d.Name + " has wing stations without a pylon");
            }
        }

        [Fact]
        public void AStationAtTheWingIsNoticed()
        {
            var s = Templates.Fighter(); var (d, _, pylons) = Of(s); int i = pylons.FindIndex(p => p != null); var at = d.Hardpoints[i].Position; double wing = High(pylons[i]!);
            Assert.All(d.Hardpoints, h => Assert.False(Pylon.TooClose(d, h.Position)));
            Assert.True(Pylon.TooClose(d, new[] { at[0], wing - 0.03, at[2] }));       // (a pylon's top goes 2 cm into the wing)
            Assert.False(Pylon.TooClose(d, new[] { at[0], wing - 0.30, at[2] })); Assert.False(Pylon.TooClose(d, new[] { 40.0, wing, at[2] }));
        }

        [Fact]
        public void BothSidesGetTheSamePylon()
        {
            var (d, _, pylons) = Of(Templates.Starter(0));
            var two = pylons.Where(p => p != null).ToList();
            Assert.Equal(2, two.Count);
            Assert.Equal(High(two[0]!), High(two[1]!), 3);
            Assert.Equal(two[0]!.Vertices.Where((_, i) => i % 3 == 2).Max(), two[1]!.Vertices.Where((_, i) => i % 3 == 2).Max(), 3);
        }

        [Fact]
        public void ItsFacesPointOutwards()
        {
            var (_, _, pylons) = Of(Templates.Starter(3));
            var m = pylons.First(p => p != null)!;
            double Coord(int v, int k) => m.Vertices[v * 3 + k];
            double midX = Enumerable.Range(0, m.Vertices.Length / 3).Average(i => Coord(i, 0));
            int sides = 0;
            for (int t = 0; t < m.Triangles.Length; t += 3)
            {
                int a = m.Triangles[t], b = m.Triangles[t + 1], c = m.Triangles[t + 2];
                double uy = Coord(b, 1) - Coord(a, 1), uz = Coord(b, 2) - Coord(a, 2), vy = Coord(c, 1) - Coord(a, 1), vz = Coord(c, 2) - Coord(a, 2);
                double nx = uy * vz - uz * vy, off = (Coord(a, 0) + Coord(b, 0) + Coord(c, 0)) / 3 - midX;
                if (System.Math.Abs(nx) < 1e-3 || System.Math.Abs(off) < 0.01) continue;
                Assert.True(nx * off > 0, "a side face points inwards");
                sides++;
            }
            Assert.True(sides > 10);
        }

        [Fact]
        public void NoneForAStationOnTheSkinInsideTheWingOrFarFromIt()
        {
            var spec = Templates.Starter(0);
            var (d, _, fitted) = Of(spec);
            int i = fitted.FindIndex(p => p != null);
            double wing = High(fitted[i]!) - 0.02;
            foreach (double y in new[] { wing - 0.01, wing + 0.04, wing - 1.2 })
            {
                var moved = Templates.Starter(0);
                moved.Hardpoints[0].Position = new[] { moved.Hardpoints[0].Position[0], y, moved.Hardpoints[0].Position[2] };
                Assert.All(Of(moved).pylons, Assert.Null);
            }
        }
    }
}
