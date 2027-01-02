using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Math;
using OpenPlane.Core.Physics;
using Xunit;

namespace OpenPlane.Core.Tests
{
    public class GameEstimatesTests
    {
        [Theory]
        [InlineData("COIN", 100)]
        [InlineData("CAS1", 500)]
        [InlineData("QuadVTOL1", 0)]
        [InlineData("AttackHelo1", 0)]
        [InlineData("Multirole1", 1200)]
        [InlineData(null, 1200)]
        public void TheRunwayIsNeverShorterThanTheStockPlanes(string? donor, double metres)
        {
            Assert.Equal(metres, GameEstimates.StockTakeoffDistanceM(donor));
            // A light, powerful plane needs less than most of them; a heavy one more than any.
            Assert.True(GameEstimates.RunwayInGameM(donor, 20, 1.2) >= metres);
            Assert.True(GameEstimates.RunwayInGameM(donor, 95, 0.2) > 1200);
        }

        [Fact]
        public void ASmallTailHoldsOnlyALittleThrustOffTheBalancePoint()
        {
            // A gunship: 140 kN of jets, 3 m2 of tail 8 m back that turns 20 degrees, stalling at 60 m/s.
            double arm = GameEstimates.ThrustArmM(140000, 3 * 8, 20, 60);
            Assert.InRange(arm, 0.1, 0.25);
            // Twice the tail holds twice as much, twice the push half; past 20 degrees a tail gives no more.
            Assert.Equal(2 * arm, GameEstimates.ThrustArmM(140000, 6 * 8, 20, 60), 6);
            Assert.Equal(arm / 2, GameEstimates.ThrustArmM(280000, 3 * 8, 20, 60), 6);
            Assert.Equal(arm, GameEstimates.ThrustArmM(140000, 3 * 8, 40, 60), 6);
            // Nothing to hold, or no numbers: no limit.
            Assert.Equal(double.PositiveInfinity, GameEstimates.ThrustArmM(0, 24, 20, 60));
            Assert.Equal(double.PositiveInfinity, GameEstimates.ThrustArmM(140000, 24, 20, 0));
        }

        [Fact]
        public void EveryStockPlaneAPlayerCanPickHasARunway()
        {
            foreach (var key in DonorPicker.StockKeys) Assert.InRange(GameEstimates.StockTakeoffDistanceM(key), 0, 1200);
        }

        [Fact]
        public void ASwingWingTurnsAboutItsPivotAndKeepsItsLength()
        {
            var spec = Templates.StrikeFighter();
            var wing = spec.Wings.Find(w => !w.Vertical && w.Mirror)!;
            wing.Swing = new SwingDef { Pivot = new[] { 1.6, 0, -1 }, SweptDeg = 35 };
            foreach (var p in DesignGenerator.BuildWing(wing))
            {
                double before = SwingWing.LeadingEdgeSweepDeg(p), half = SwingWing.LeadingEdgeSweepDeg(SwingWing.Swept(p, 0.5)), full = SwingWing.LeadingEdgeSweepDeg(SwingWing.Swept(p, 1));
                Assert.InRange(full - before, 34, 36);
                Assert.InRange(half - before, 17, 18);
                double Length(WingPanel w) => (Vec3.FromArray(w.TipLeading) - Vec3.FromArray(w.RootLeading)).Length;
                Assert.Equal(Length(p), Length(SwingWing.Swept(p, 1)), 6);
                // The pivot itself stays put, on both sides.
                var at = SwingWing.Turn(p.Swing!.Pivot, p.Swing.Pivot, 20);
                for (int i = 0; i < 3; i++) Assert.Equal(p.Swing.Pivot[i], at[i], 9);
                Assert.True(p.Swing.Pivot[0] * p.TipLeading[0] > 0);
            }
            // By itself it goes with speed; by hand it doesn't care.
            var s = wing.Swing;
            Assert.Equal(0, SwingWing.Fraction(s, 0.3)); Assert.Equal(1, SwingWing.Fraction(s, 1.2));
            Assert.InRange(SwingWing.Fraction(s, (s.ForwardMach + s.SweptMach) / 2), 0.4, 0.6);
        }

        /// <summary>A light trainer with 820 kW on a slow propeller rolls over by itself; a heavy plane or a small engine doesn't.</summary>
        [Fact]
        public void AStrongPropellerRollsALightPlaneOver()
        {
            double twist = 820000 / (1900 * 2 * System.Math.PI / 60);
            double light = GameEstimates.TwistRoll(twist, 17.7, 10.1, 40), heavy = GameEstimates.TwistRoll(twist, 40, 16, 45);
            Assert.InRange(light, 15, 30);
            Assert.True(heavy < GameEstimates.TwistRollDegS, $"{heavy}");
            Assert.Equal(light, GameEstimates.TwistRoll(-twist, 17.7, 10.1, 40), 6);
            Assert.Equal(0, GameEstimates.TwistRoll(twist, 17.7, 10.1, double.PositiveInfinity));
        }
    }
}
