using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using Xunit;

namespace OpenPlane.Core.Tests
{
    /// <summary>Exhaust places, price and rank, airbrakes and the thrust a plane needs to take off.</summary>
    public class EngineSystemsTests
    {
        [Fact]
        public void EveryJetHasItsExhaustBehindItself()
        {
            foreach (var t in new[] { "fighter", "bomber", "flyingwing", "strike" })
            {
                var g = DesignGenerator.Generate(Templates.Find(t)!.Create(), new List<MeshData>());
                var exits = EngineExits.Find(g.Design, g.Meshes);
                Assert.Equal(g.Design.Engines.Count(EngineExits.IsJet), exits.Count);
                double tail = g.Design.Stats!.BoundsMin[2];
                foreach (var e in exits)
                {
                    var eng = g.Design.Engines[e.Engine];
                    Assert.True(e.Position[2] < eng.Position[2] && e.Position[2] > tail - 0.5, $"{t}: exit {e.Position[2]}, engine {eng.Position[2]}, tail {tail}");
                    Assert.Equal(eng.Position[0], e.Position[0], 6);
                    Assert.InRange(e.RadiusM, 0.08, 1.7);
                }
            }
        }

        [Fact]
        public void PropPlanesHaveNoJetExhaust()
        {
            var g = DesignGenerator.Generate(Templates.Find("trainer")!.Create(), new List<MeshData>());
            Assert.Empty(EngineExits.Find(g.Design, g.Meshes));
        }

        [Fact]
        public void NozzlesAreSharedLeftToRight()
        {
            // Two stock nozzles, four engines: the left one feeds the two on the left.
            var s = EngineExits.Share(new[] { 1.0, -1.0 }, new[] { -3.0, -1.5, 1.5, 3.0 });
            Assert.Equal(new[] { 2, 3 }, s[0].OrderBy(x => x));
            Assert.Equal(new[] { 0, 1 }, s[1].OrderBy(x => x));
            // Four stock nozzles, one engine: all of them.
            Assert.All(EngineExits.Share(new[] { -2.0, -1, 1, 2 }, new[] { 0.0 }), x => Assert.Equal(new[] { 0 }, x));
            // One nozzle, two engines; and nothing to share.
            Assert.Equal(2, EngineExits.Share(new[] { 0.0 }, new[] { -1.0, 1 })[0].Count);
            Assert.Empty(EngineExits.Share(new[] { 0.0 }, new double[0])[0]);
        }

        [Theory]
        [InlineData("Cricket", 3850, 0.5, 510, 11.5, 0)]
        [InlineData("trainer", 5200, 0.12, 1060, 21.8, 1)]
        [InlineData("Brawler", 10620, 0.6, 740, 36, 2)]
        [InlineData("Revoker", 10700, 0.08, 1445, 65, 3)]
        [InlineData("Vortex", 10700, 0.001, 1495, 90, 3)]
        [InlineData("Ifrit", 16040, 0.0015, 1500, 126, 4)]
        [InlineData("Medusa", 19040, 0.006, 1030, 145, 4)]
        [InlineData("Darkreach", 70070, 0.01, 1005, 225, 5)]
        [InlineData("Alkyon", 34100, 0.0025, 1725, 390, 6)]
        public void PriceRuleFitsTheGamesPlanes(string name, double kg, double m2, double kmh, double price, int rank)
        {
            double p = GameEstimates.PriceM(kg, m2, kmh / 3.6);
            Assert.InRange(p / price, 0.67, 1.35);
            Assert.True(System.Math.Abs(GameEstimates.RankFor(p) - rank) <= 1, $"{name}: {p} -> rank {GameEstimates.RankFor(p)}");
            Assert.Equal(rank, GameEstimates.RankFor(price));
        }

        [Fact]
        public void PriceAndRankCanBeSet()
        {
            var spec = Templates.Find("strike")!.Create();
            var g = DesignGenerator.Generate(spec, new List<MeshData>());
            Assert.DoesNotContain("\"game\"", OplanePackage.ToJson(g.Design));
            Assert.DoesNotContain("vectoring", OplanePackage.ToJson(g.Design));
            var flight = FlightModel.Analyze(g.Design, g.Meshes);
            var seen = Signature.Estimate(g.Design, g.Meshes);
            var (price, rank) = GameEstimates.PriceAndRank(g.Design, flight, seen);
            Assert.InRange(price, 20, 200);
            Assert.InRange(rank, 1, 5);
            g.Design.Game = new GameDef { PriceM = 42, Rank = 1 };
            Assert.Equal((42.0, 1), GameEstimates.PriceAndRank(g.Design, flight, seen));
            var back = SpecFromDesign.Create(OplanePackage.FromJson<AircraftDesign>(OplanePackage.ToJson(g.Design)), g.Meshes);
            Assert.Equal(42, back.Game!.PriceM);
        }

        [Fact]
        public void VectoringIsKept()
        {
            var spec = Templates.Find("strike")!.Create();
            foreach (var e in spec.Engines) { e.VectoringDeg = 12; e.VectoringYaw = true; }
            var g = DesignGenerator.Generate(spec, new List<MeshData>());
            Assert.All(g.Design.Engines, e => { Assert.Equal(12, e.VectoringDeg); Assert.True(e.VectoringYaw); });
            Assert.All(SpecFromDesign.Create(g.Design, g.Meshes).Engines, e => { Assert.Equal(12, e.VectoringDeg); Assert.True(e.VectoringYaw); });
        }

        [Fact]
        public void WeakEnginesGetOnlyTheHelpTheyNeed()
        {
            // The He 162: 2.8 t, 7.8 kN, stalls near 45 m/s. It leaves the runway on its own.
            Assert.Equal(0, GameEstimates.ThrustShortfallN(45, 2800, 7800));
            double help = GameEstimates.ThrustShortfallN(80, 20000, 20000);
            Assert.True(help > 0);
            Assert.InRange(GameEstimates.RunwayNeededM(80, (20000 + help) / (20000 * FlightModel.Gravity)), 1, 0.601 * GameEstimates.LongestRunwayM);
        }

        [Fact]
        public void AirbrakeDragIsAFlatPlates()
        {
            // The Revoker's setting is 1: about 2 m2 of plate fully open.
            Assert.InRange(GameEstimates.AirbrakeDrag(2, 60), 0.7, 1.1);
            Assert.Equal(0, GameEstimates.AirbrakeDrag(0, 60));
            Assert.True(GameEstimates.AirbrakeDrag(2, 30) < GameEstimates.AirbrakeDrag(2, 60));
        }
    }
}
