using System.Collections.Generic;
using System.Linq;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using Xunit;

namespace OpenPlane.Core.Tests
{
    /// <summary>What a player sees at the tail and in a wreck: found by flying the two-engine jet (0.2.5), and wrong on every plane.</summary>
    public class WreckAndHookTests
    {
        private static MeshData Box(string name, double x0, double x1, double y0, double y1, double z0, double z1)
        {
            var v = new List<float>();
            foreach (double z in new[] { z0, z1 }) foreach (double y in new[] { y0, y1 }) foreach (double x in new[] { x0, x1 }) { v.Add((float)x); v.Add((float)y); v.Add((float)z); }
            return new MeshData { Name = name, Vertices = v.ToArray(), Triangles = new[] { 0, 1, 5, 0, 5, 4, 2, 6, 7, 2, 7, 3, 0, 4, 6, 0, 6, 2, 1, 3, 7, 1, 7, 5, 0, 2, 3, 0, 3, 1, 4, 5, 7, 4, 7, 6 } };
        }

        private static AircraftDesign Twin() => new AircraftDesign
        {
            Name = "Twin",
            Engines = { new EngineDef { Type = "turbofan", DiameterM = 1, Position = new[] { -0.6, 0, -5 } }, new EngineDef { Type = "turbofan", DiameterM = 1, Position = new[] { 0.6, 0, -5.0 } } },
        };

        // Body to z -5.5, a nozzle each side to -6.5 whose inner skins come within 0.1 m of the middle.
        private static List<MeshData> TwinSkin() => new List<MeshData>
        {
            Box("Body", -1, 1, -0.5, 0.8, -5.5, 6), Box("Nozzle left", -1.1, -0.1, -0.5, 0.5, -6.5, -5.5), Box("Nozzle right", 0.1, 1.1, -0.5, 0.5, -6.5, -5.5),
        };

        [Fact]
        public void The_hook_hangs_on_the_body_not_in_the_gap_between_two_nozzles()
        {
            var spot = HookPlace.Find(Twin(), TwinSkin(), -2, -1, 1.0, 1.8)!;
            Assert.NotNull(spot);
            Assert.True(spot.Position[2] > -5.5, $"hinge at {spot.Position[2]}: behind the body");
            Assert.InRange(spot.Position[1], -0.5, -0.4);
            Assert.True(spot.Position[2] - 1.8 * spot.Size > -6.75, "it sticks out behind the plane");
        }

        [Fact]
        public void The_hook_goes_where_the_design_draws_one()
        {
            var skin = TwinSkin(); skin.Add(Box("Arrestor hook", -0.08, 0.08, -0.62, -0.5, -5.6, -3.7));
            var spot = HookPlace.Find(Twin(), skin, -2, -1, 1.0, 1.8)!;
            Assert.True(spot.Own);
            Assert.Equal(-3.7, spot.Position[2], 3);
        }

        [Fact]
        public void Aerials_and_a_middle_engines_nozzle_are_not_body()
        {
            var d = new AircraftDesign { Name = "Single", Engines = { new EngineDef { Type = "turbofan", DiameterM = 1, Position = new[] { 0.0, 0, -5 } } } };
            var skin = new List<MeshData> { Box("Body", -0.5, 0.5, -0.5, 0.5, -6.5, 6), Box("Blade aerial", -0.01, 0.01, -0.9, -0.5, -3, -2.8) };
            var under = HookPlace.Underside(d, skin);
            Assert.True((under.Keys.First() + 0.5) * HookPlace.Slice > -5.89, "the nozzle counted as body");
            Assert.All(under.Values, y => Assert.InRange(y, -0.51, -0.49));
        }

        [Fact]
        public void A_high_tail_gets_a_bigger_hook_and_a_far_too_high_one_none()
        {
            var some = HookPlace.Find(Twin(), TwinSkin(), -2.4, -1, 0.9, 1.8)!;
            Assert.InRange(some.Size, 1.01, HookPlace.Largest);
            Assert.Null(HookPlace.Find(Twin(), TwinSkin(), -6, -1, 0.9, 1.8));
        }

        [Fact]
        public void A_flat_stock_flame_comes_out_round()
        {
            var s = EngineExits.FlameSize(0.65, 0.35, 0.5);
            Assert.Equal(0.5, 0.65 * s[0], 6);
            Assert.Equal(0.5, 0.35 * s[1], 6);
            Assert.InRange(s[2], 1.0, 1.1);
        }

        [Fact]
        public void Every_place_on_the_skin_leaves_with_one_part()
        {
            var parts = new[] { new BreakLines.Box(0, 0, 0, 1, 1, 3), new BreakLines.Box(0, 0, 5, 1, 1, 2), new BreakLines.Box(0, 0, 8, 0.5, 0.5, 1) };
            Assert.Equal(0, BreakLines.Owner(parts, 0, 1.2, 0));
            Assert.Equal(1, BreakLines.Owner(parts, 0, 1.2, 5));
            Assert.Equal(2, BreakLines.Owner(parts, 0, 0, 12));
            Assert.Equal(-1, BreakLines.Owner(new BreakLines.Box[0], 0, 0, 0));
        }

        [Fact]
        public void Paint_burns_with_the_part_it_is_on()
        {
            Assert.Equal(0, BreakLines.Burn(100));
            Assert.Equal(1, BreakLines.Burn(-20));
            Assert.True(BreakLines.Burn(20) > BreakLines.Burn(60));
        }
    }
}
