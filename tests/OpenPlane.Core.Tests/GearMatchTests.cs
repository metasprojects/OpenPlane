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

        /// <summary>The red triplane's tail wheel (12 cm, hanging 1.3 m higher than the main wheels) got the full-size main leg, which stood up through its fin.</summary>
        [Fact]
        public void ATailWheelGetsALegOfItsOwnSize()
        {
            Assert.Equal(0.12 / 0.35, GearMatch.CopySize(0.12, 0.35, 1.31), 6);
            Assert.Equal(0.25, GearMatch.CopySize(0.02, 0.35, 1.31), 6);
            Assert.Equal(1, GearMatch.CopySize(0.5, 0.35, 1.31), 6);
            Assert.Equal(1, GearMatch.CopySize(0.12, 0.35, 0), 6);      // beside or behind its neighbour it carries the plane: as it was
        }

        private static string Text(System.Collections.Generic.IEnumerable<GearMatch.Pick> picks)
            => string.Join(" ", picks.OrderBy(p => p.Leg).Select(p => $"{p.Leg}>{p.Wheel}"));

        [Fact]
        public void EachLegTakesTheWheelLikeIt()
            => Assert.Equal("0>2 1>1 2>0", Text(GearMatch.Match(Tricycle, new[] { (1.2, -0.5), (-1.2, -0.5), (0.0, 3.0) }, 0, keepEnds: true)));

        /// <summary>The starter trainer on its stock plane: the balance point lies between the stock main legs and the wheels drawn 12 cm further on.</summary>
        [Fact]
        public void MainLegsJustBehindTheBalancePointTakeWheelsJustAheadOfIt()
        {
            var legs = new[] { (0.0, 2.37), (1.87, -0.34), (-1.85, -0.34) }; var wheels = new[] { (0.0, 2.36), (1.42, -0.22), (-1.42, -0.22) };
            foreach (double balance in new[] { -0.3, -0.25, 0.1, -0.5 })
            {
                var picks = GearMatch.Match(legs, wheels, balance, keepEnds: true);
                Assert.Equal("0>0 1>1 2>2", Text(picks)); Assert.Empty(GearMatch.Copies(picks, wheels, balance));
            }
        }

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

        private static string Copies((double, double)[] legs, (double, double)[] wheels, double z, bool keepEnds = false)
            => string.Join(" ", GearMatch.Copies(GearMatch.Match(legs, wheels, z, keepEnds), wheels, z).Select(c => $"{c.Leg}>{c.Wheel}"));

        [Fact]
        public void EveryWheelWithoutALegGetsOneLikeItsNeighbour()
        {
            // A heavy transport: a nose wheel and three main legs a side; the stock plane has one a side.
            Assert.Equal("1>3 2>4 1>5 2>6", Copies(Tricycle, new[] { (0.0, 6.0), (-2.0, -0.5), (2.0, -0.5), (-2.0, -2.0), (2.0, -2.0), (-2.0, -3.5), (2.0, -3.5) }, 0));
            // Two nose wheels side by side off the centre line and a wheel on the centre line between the mains.
            Assert.Equal("0>3", Copies(Tricycle, new[] { (0.0, 4.0), (-1.5, -1.0), (1.5, -1.0), (0.0, -1.2) }, 0));
            // A wheel under each wing tip, far out: like the main leg of its side.
            Assert.Equal("1>3 2>4", Copies(Tricycle, new[] { (0.0, 4.0), (-1.5, -1.0), (1.5, -1.0), (-6.0, -1.5), (6.0, -1.5) }, 0));
        }

        [Fact]
        public void NothingIsCopiedForAPlaneWithALegForEachWheel()
        {
            Assert.Equal("", Copies(Tricycle, new[] { (1.2, -0.5), (-1.2, -0.5), (0.0, 3.0) }, 0));
            Assert.Equal("", Copies(Tricycle, new[] { (1.5, 1.0), (-1.5, 1.0), (0.0, -5.0) }, 0));
            Assert.Equal("", Copies(FourLegs, new[] { (0.0, 5.2), (3.4, -0.6), (-3.4, -0.6) }, 0.8));
            // No leg stands at all: the stock gear stays as it is.
            Assert.Equal("", Copies(Tricycle, new[] { (1.5, 1.0), (-1.5, 1.0), (0.0, -5.0) }, 0, keepEnds: true));
            // None of the planes that come with the app.
            foreach (var t in Templates.All)
            {
                var g = DesignGenerator.Generate(t.Create()).Design;
                if (g.IsHelicopter()) continue;
                var wheels = g.Gear.Select(x => (x.Position[0], x.Position[2])).ToArray();
                Assert.True(wheels.Length <= 3, t.Id);
                Assert.Equal("", Copies(Tricycle, wheels, 0));
            }
        }

        [Fact]
        public void ANoseLegCloserToTheMainLegsIsAsStrongAsItsLoad()
        {
            // The Kite's nose wheel, 3.9 m ahead of the main ones instead of its stock plane's 7.6.
            Assert.Equal(1.96, GearMatch.NoseLoad(7.61, 3.90, 0.02), 2);
            // Where the stock leg stands, or further ahead: the stock leg. And never more than three times.
            Assert.Equal(1, GearMatch.NoseLoad(5.63, 5.63, -1.48));
            Assert.Equal(1, GearMatch.NoseLoad(5.63, 7.12, -1.48));
            Assert.Equal(3, GearMatch.NoseLoad(7.61, 1.0, 0.02));
            Assert.Equal(1, GearMatch.NoseLoad(7.61, 0.0, 0.02));
        }

        [Fact]
        public void APlaneSteersOnlyAsHardAsItsStanceTakesAtItsSpeed()
        {
            // An early Kite with its main wheels 1.2 m apart took 1.25 m/s2; 4 m from its nose wheel (45 degrees of lock) to the main ones. At walking pace all of its lock.
            Assert.Equal(1, GameEstimates.GroundSteer(0, 1.25, 3.98, 45));
            Assert.Equal(1, GameEstimates.GroundSteer(2, 1.25, 3.98, 45));
            foreach (double v in new[] { 4.0, 7, 11, 31, 60 })
            {
                double a = GameEstimates.GroundSteer(v, 1.25, 3.98, 45) * 45 * System.Math.PI / 180;
                Assert.InRange(v * v * System.Math.Tan(a) / 3.98, 1.24, 1.26);
            }
            // No jump on the way, and never more steering at a higher speed.
            for (double v = 0; v < 60; v += 0.1)
                Assert.InRange(GameEstimates.GroundSteer(v, 1.25, 3.98, 45) - GameEstimates.GroundSteer(v + 0.1, 1.25, 3.98, 45), -1e-9, 0.06);
            // A plane that hasn't stood on its wheels yet keeps its steering.
            Assert.Equal(1, GameEstimates.GroundSteer(30, 0, 3.98, 45));
        }

        [Fact]
        public void OnlyAJetWithFarTooMuchWheelDragLosesSome()
        {
            // The game's own figures (stock plane's wheels, its empty weight) for the planes that come with the app.
            Assert.InRange(GameEstimates.MostJetWheelDrag(10.4, 34100, 24500), 9.6, 9.8);      // Heron: had 13.3
            Assert.True(GameEstimates.MostJetWheelDrag(10.1, 16040, 13900) > 9.99);            // Lanner
            Assert.True(GameEstimates.MostJetWheelDrag(10.1, 16040, 12906) > 6.92);            // Sabrewing
            Assert.True(GameEstimates.MostJetWheelDrag(4.9, 8680, 6600) > 3.56);               // Kite
            Assert.Equal(0, GameEstimates.MostJetWheelDrag(0, 16040, 13900));
        }

        [Fact]
        public void NotMoreThanTheGameNeeds()
            => Assert.Equal(GearMatch.MostCopies, GearMatch.Copies(GearMatch.Match(Tricycle, Tricycle, 0, false), Tricycle.Concat(Enumerable.Range(0, 30).Select(i => (2.0, -0.2 * i))).ToArray(), 0).Count);
    }
}
