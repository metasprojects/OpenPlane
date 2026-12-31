using System.Linq;
using OpenPlane.Core.Builder;
using Xunit;

namespace OpenPlane.Core.Tests
{
    public class CockpitPiecesTests
    {
        [Fact]
        public void EveryPieceSitsOnItsFaceAndHasItsMaterials()
        {
            foreach (var kind in CockpitPieces.All)
            {
                var s = CockpitPieces.Make(kind, "ONE, TWO", "cp-1");
                Assert.NotNull(s);
                Assert.NotEmpty(s!.Shapes);
                Assert.Equal(s.Shapes.Count, s.Shapes.Select(x => x.Id).Distinct().Count());
                foreach (var x in s.Shapes)
                {
                    Assert.StartsWith("cp-1-", x.Id);
                    Assert.True(x.Interior);
                    Assert.Contains(s.Materials, m => m.Id == x.MaterialId);
                    // In front of the panel (towards the pilot, -z) or let into it, never hanging behind it.
                    var z = x.Vertices!.Select(v => v[2] + x.Position[2]).ToList();
                    Assert.True(z.Min() < 0 && z.Max() < 0.03, $"{kind} {x.Name}: {z.Min():0.0000} to {z.Max():0.0000}");
                    Assert.All(x.Vertices!, v => Assert.True(System.Math.Abs(v[0] + x.Position[0]) < 0.2 && System.Math.Abs(v[1] + x.Position[1]) < 0.2, $"{kind} {x.Name}"));
                }
            }
        }

        [Theory]
        [InlineData("words", "")]
        [InlineData("placard", "!?")]
        [InlineData("knobs", null)]
        [InlineData("nothing", "A")]
        public void NothingToMakeGivesNothing(string kind, string? text) => Assert.Null(CockpitPieces.Make(kind, text, "x"));

        [Fact]
        public void OneNameIsEnoughAndLongNamesGetRoom()
        {
            double Wide(string kind, string text) => CockpitPieces.Make(kind, text, "x")!.Shapes.SelectMany(x => x.Vertices!.Select(v => v[0] + x.Position[0])).Max();
            foreach (var kind in new[] { "knobs", "buttons" })
            {
                Assert.True(double.IsFinite(Wide(kind, "ONE")));
                Assert.True(Wide(kind, "EMERGENCY, LIGHTS") > Wide(kind, "A, B"));
            }
        }
    }
}
