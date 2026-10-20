using Roblox.Trends.Application.Growth;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class GameGrowthCalculatorTests
{
    private static readonly DateTime Now = new(2026, 10, 19, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void OnePointReportsActualValueButNoGrowth()
    {
        MetricGrowth result = GameGrowthCalculator.Calculate("ccu", [new(Now, 7)], Now);
        Assert.Equal(7m, result.LatestValue);
        Assert.Null(result.SincePreviousSample);
        Assert.All(result.Windows, window => Assert.Null(window.Change));
        Assert.All(result.Windows, window => Assert.Equal("insufficient", window.Status));
    }

    [Fact]
    public void TwoSamplesShowObservedDurationWithoutInventingOneDayGrowth()
    {
        MetricGrowth result = GameGrowthCalculator.Calculate("ccu",
            [new(Now.AddHours(-6), 4), new(Now, 8)], Now);
        Assert.Equal(6d, result.SincePreviousSample!.ActualHours);
        Assert.Equal(4m, result.SincePreviousSample.Difference);
        Assert.Null(result.Windows[0].Change);
        Assert.Equal("insufficient", result.Windows[0].Status);
    }

    [Fact]
    public void SevenDayHistoryProvidesSeparatePeriodsAndVisitsPerDay()
    {
        var visits = Enumerable.Range(0, 57).Select(i => new GrowthPoint(Now.AddHours(-14 * 24 + i * 6), 100m + 6m * i)).ToArray();
        // 14 days are needed only for comparing the previous seven-day *rate*.
        MetricGrowth result = GameGrowthCalculator.Calculate("visits", visits, Now);
        foreach (var window in result.Windows)
        {
            Assert.Equal("complete", window.Status);
            Assert.Equal((double)(window.Days * 24), window.ActualDurationHours);
            Assert.Equal(window.Days * 24, window.Change!.Difference);
            Assert.Equal(24m, window.VisitsPerDay);
            Assert.Equal(1m, window.Coverage);
        }
        Assert.Equal(0m, result.Windows[2].VisitsRateChangePercent);
        Assert.Equal(24m, result.Windows[2].PreviousVisitsPerDay);
    }

    [Fact]
    public void ZeroVisitsBaseKeepsAbsoluteDifferenceButUnknownPercentage()
    {
        var points = Enumerable.Range(0, 5).Select(i => new GrowthPoint(Now.AddHours(-24 + i * 6), i * 10m)).ToArray();
        var window = GameGrowthCalculator.Calculate("visits", points, Now).Windows[0];
        Assert.Equal("complete", window.Status);
        Assert.Equal(40m, window.Change!.Difference);
        Assert.Null(window.Change.Percent);
        Assert.Equal("zero_baseline", window.Change.PercentUnavailableReason);
        Assert.Equal(40m, window.VisitsPerDay);
        Assert.Null(window.VisitsRateChangePercent);
    }

    [Fact]
    public void VisitsResetInvalidatesClaimOfGrowth()
    {
        GrowthPoint[] points = [new(Now.AddDays(-1), 100), new(Now.AddHours(-18), 150),
            new(Now.AddHours(-12), 20), new(Now.AddHours(-6), 30), new(Now, 40)];
        GrowthWindow window = GameGrowthCalculator.Calculate("visits", points, Now).Windows[0];
        Assert.Equal("partial", window.Status);
        Assert.Equal("counter_reset", window.Reason);
        Assert.Null(window.Change);
    }

    [Fact]
    public void LargeInteriorGapDoesNotProduceCompleteWindowOrFilledZeros()
    {
        GrowthPoint[] points = [new(Now.AddDays(-1), 10), new(Now, 100)];
        GrowthWindow window = GameGrowthCalculator.Calculate("ccu", points, Now).Windows[0];
        Assert.Equal("partial", window.Status);
        Assert.Equal("interior_gap", window.Reason);
        Assert.Null(window.Change);
        Assert.Equal(1, window.Samples);
    }

    [Fact]
    public void DuplicateConflictingReadingsDoNotChooseAnArbitraryValue()
    {
        var points = Enumerable.Range(0, 5).Select(i => new GrowthPoint(Now.AddHours(-24 + i * 6), 10m + i)).ToList();
        points.Add(new GrowthPoint(Now.AddHours(-12), 999));
        GrowthWindow window = GameGrowthCalculator.Calculate("ccu", points, Now).Windows[0];
        Assert.Equal("partial", window.Status);
        Assert.Equal("conflicting_observations", window.Reason);
        Assert.Null(window.Change);
    }

    [Fact]
    public void StaleLatestObservationDoesNotProduceARecentWindow()
    {
        var points = Enumerable.Range(0, 5).Select(i => new GrowthPoint(Now.AddHours(-34 + i * 6), i)).ToArray();
        MetricGrowth result = GameGrowthCalculator.Calculate("ccu", points, Now);
        Assert.Equal("latest_stale", result.LatestUnavailableReason);
        Assert.All(result.Windows, window => Assert.Null(window.Change));
    }

    [Fact]
    public void BaselineOutsideThreeHourToleranceIsNotOneDayGrowth()
    {
        GrowthPoint[] points = [new(Now.AddHours(-30), 10), new(Now.AddHours(-28), 20),
            new(Now.AddHours(-12), 30), new(Now.AddHours(-6), 40), new(Now, 50)];
        GrowthWindow window = GameGrowthCalculator.Calculate("ccu", points, Now).Windows[0];
        Assert.Equal("insufficient", window.Status);
        Assert.Equal("baseline_outside_tolerance", window.Reason);
    }

    [Fact]
    public void PreviousVisitsRateRequiresTwoComparableWindows()
    {
        var points = Enumerable.Range(0, 5).Select(i => new GrowthPoint(Now.AddHours(-24 + i * 6), 100 + 10 * i)).ToArray();
        var window = GameGrowthCalculator.Calculate("visits", points, Now).Windows[0];
        Assert.Equal("complete", window.Status);
        Assert.Equal("previous_window_insufficient", window.VisitsRateChangeUnavailableReason);
        Assert.Null(window.VisitsRateChangePercent);
    }
}
