using OpenPlane.Core.Physics;
using Xunit;

namespace OpenPlane.Core.Tests;

/// <summary>The AI's cruise throttle on game 0.35, where a stock plane cruises without its afterburner.</summary>
public class CruiseThrottleTests
{
    private const double StockCruise = 0.8;

    private static JetPlant Plant(double dryN, double burnerN) => new JetPlant()
        .AddEngine(dryN, 0, 0.9, 6000, 10000)
        .AddAfterburner(burnerN, 0.9, 1.0);

    private static readonly JetPlant Stock = Plant(95000, 50000);
    private const double StockKg = 8680 * 1.3;

    [Fact]
    public void ThrustFollowsTheGamesEngine()
    {
        var p = Plant(95000, 50000);
        Assert.Equal(145000, p.ThrustAt(1), 0);
        Assert.Equal(95000, p.ThrustAt(0.9), 0);              // full dry thrust, burner not lit yet
        Assert.Equal(120000, p.ThrustAt(0.95), 0);            // half the burner
        Assert.InRange(p.ThrustAt(0), 1, 95000 * 0.25);       // idle still pushes a little, as in the game
        for (double t = 0; t < 1; t += 0.01) Assert.True(p.ThrustAt(t + 0.01) >= p.ThrustAt(t));
    }

    [Fact]
    public void BurnersNeedTheEngineSpunUp()
    {
        var p = new JetPlant().AddEngine(50000, 0, 1, 5000, 10000).AddAfterburner(20000, 0.2, 0.3);
        Assert.Equal(p.ThrustAt(0.5), 50000 * (0.5 + 0.15 * 5000 / 5000), 0);   // 75 % rpm: no burner
        Assert.Equal(70000, p.ThrustAt(1), 0);
    }

    [Fact]
    public void AnUnderpoweredDesignGetsTheStockPlanesPushForItsWeight()
    {
        // The HG-II: 17 kN of its own plus the stock burner it keeps, 4.4 t.
        var ours = Plant(17000, 50000);
        double t = GameEstimates.CruiseThrottle(StockCruise, Stock, StockKg, ours, 4400);
        Assert.InRange(t, 0.9, 0.999);
        Assert.True(ours.ThrustAt(t) / 4400 >= Stock.ThrustAt(StockCruise) / StockKg);
        Assert.True(ours.ThrustAt(t - 0.01) / 4400 < Stock.ThrustAt(StockCruise) / StockKg);   // no more than needed
    }

    [Fact]
    public void AStrongEnoughDesignKeepsTheStockSetting()
        => Assert.Equal(StockCruise, GameEstimates.CruiseThrottle(StockCruise, Stock, StockKg, Plant(330000, 0), 10500));

    [Fact]
    public void NeverPastFullThrottleAndNeverLowered()
    {
        Assert.Equal(1.0, GameEstimates.CruiseThrottle(StockCruise, Stock, StockKg, Plant(7000, 0), 9000));
        for (double kg = 1000; kg < 30000; kg += 500)
            Assert.InRange(GameEstimates.CruiseThrottle(StockCruise, Stock, StockKg, Plant(49000, 30000), kg), StockCruise, 1.0);
    }

    [Theory]
    [InlineData(double.NaN, 4400)]
    [InlineData(StockKg, 0)]
    [InlineData(0, 4400)]
    [InlineData(StockKg, double.PositiveInfinity)]
    public void BadNumbersLeaveTheStockSetting(double stockKg, double ourKg)
        => Assert.Equal(StockCruise, GameEstimates.CruiseThrottle(StockCruise, Stock, stockKg, Plant(17000, 50000), ourKg));

    [Fact]
    public void APropellerPlaneIsLeftAlone()
        => Assert.Equal(StockCruise, GameEstimates.CruiseThrottle(StockCruise, new JetPlant(), StockKg, new JetPlant(), 4400));

    [Fact]
    public void BrokenBurnerRangesGiveNoThrustInsteadOfGarbage()
    {
        // The game's own defaults (99.8 to 100, never reached by a throttle of 0 to 1) and an empty range.
        Assert.Equal(20000, new JetPlant().AddEngine(20000, 0, 1, 5000, 10000).AddAfterburner(9000, 99.8, 100).ThrustAt(1), 0);
        Assert.Equal(29000, new JetPlant().AddEngine(20000, 0, 0, 5000, 10000).AddAfterburner(9000, 1, 1).ThrustAt(1), 0);
        Assert.Equal(20000, new JetPlant().AddEngine(20000, 0, 1, 5000, 10000).AddAfterburner(double.NaN, 0.9, 1).ThrustAt(1), 0);
    }
}
