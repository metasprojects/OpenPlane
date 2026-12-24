using System.Linq;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using Xunit;

namespace OpenPlane.Core.Tests
{
    public class GearMatchTests
    {
        private static readonly (double, double)[] Tricycle = { (0, 4), (-1.5, -1), (1.5, -1) };
        // The game's tilt-wing: two nose legs and two main legs.
        private static readonly (double, double)[] FourLegs = { (2.1, 6.9), (-2.1, 6.9), (2.96, -3.9), (-2.96, -3.9) };

        private static string Text(System.Collections.Generic.IEnumerable<GearMatch.Pick> picks)
            => string.Join(" ", picks.OrderBy(p => p.Leg).Select(p => $"{p.Leg}>{p.Wheel}"));

        [Fact]
        public void EachLegTakesTheWheelLikeIt()
            => Assert.Equal("0>2 1>1 2>0", Text(GearMatch.Match(Tricycle, new[] { (1.2, -0.5), (-1.2, -0.5), (0.0, 3.0) }, 0, keepEnds: true)));

        [Fact]
        public void APairOfNoseLegsSharesOneNoseWheel()
        {
            foreach (bool keepEnds in new[] { true, false })
            {
                var picks = GearMatch.Match(FourLegs, new[] { (0.0, 5.2), (3.4, -0.6), (-3.4, -0.6) }, 0.8, keepEnds);
                Assert.Equal("0>0 1>0 2>1 3>2", Text(picks));
                Assert.Equal(new[] { 0.3, -0.3 }, picks.Where(p => p.Shared).OrderBy(p => p.Leg).Select(p => p.X));
                Assert.Equal(3.4, picks.Single(p => p.Leg == 2).X);
            }
        }

        [Fact]
        public void ANoseLegBecomesATailWheelOnlyWhenAsked()
        {
            var tailDragger = new[] { (1.5, 1.0), (-1.5, 1.0), (0.0, -5.0) };
            Assert.Empty(GearMatch.Match(Tricycle, tailDragger, 0, keepEnds: true));
            Assert.Equal("0>2 1>1 2>0", Text(GearMatch.Match(Tricycle, tailDragger, 0, keepEnds: false)));
        }

        [Fact]
        public void SkidsStandOnThreePoints()
        {
            var gear = DesignGenerator.Generate(Templates.LightHelicopter()).Design.Gear;
            Assert.Equal(2, gear.Count(g => g.Skid));
            var on = GearMatch.Stands(gear, pairInFront: true);
            Assert.Equal(3, on.Count);
            Assert.DoesNotContain(on, g => g.Skid);
            var rear = on.Single(g => g.Position[0] == 0);
            Assert.All(on.Where(g => g != rear), g => Assert.True(g.Position[2] > rear.Position[2] + 1.5));
            Assert.All(on, g => Assert.Equal(gear[0].StrutLength, g.StrutLength));
            // A plane on wheels stands on its wheels.
            var wheels = DesignGenerator.Generate(Templates.Trainer()).Design.Gear;
            Assert.Equal(wheels, GearMatch.Stands(wheels, true));
        }
    }
}
