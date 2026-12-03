using Roblox.Trends.Application.Growth;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class TemporalVisitsCalculatorTests
{
	private static readonly DateTime s_start = new(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
	private static readonly TemporalCadenceProfile s_profile = new("test-explicit", TimeSpan.FromHours(2), .85m, 4, .5m);

	[Fact]
	public void UnequalIntervalsUseActualElapsedTimeAndDeduplicate()
	{
		GrowthPoint[] points = [new(s_start, 100), new(s_start.AddMinutes(30), 200),
			new(s_start.AddMinutes(30), 200), new(s_start.AddHours(2), 300)];
		var result = Calculate(points);
		Assert.Equal(200m, result.VisitsDelta);
		Assert.Equal(2400m, decimal.Round(result.VisitsPerDay!.Value, 10));
		Assert.Equal(3, result.SampleCount);
	}

	[Fact]
	public void CounterResetAnywhereInvalidatesTheWindow()
	{
		var result = Calculate([new(s_start, 100), new(s_start.AddHours(1), 10), new(s_start.AddHours(2), 300)]);
		Assert.Equal("counter_reset", result.Reason);
		Assert.Null(result.VisitsPerDay);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void BoundariesAreNeverInterpolated(bool missingEnd)
	{
		var result = Calculate([new(s_start.AddMinutes(missingEnd ? 0 : 1), 100),
			new(s_start.AddHours(2).AddMinutes(missingEnd ? -1 : 0), 300)]);
		Assert.Equal("boundary_observation_missing", result.Reason);
		Assert.Null(result.VisitsDelta);
	}

	[Fact]
	public void LongGapDoesNotCreateVisitsRate()
	{
		var result = TemporalVisitsCalculator.Calculate([new(s_start, 100), new(s_start.AddHours(2), 300)],
			s_start, s_start.AddHours(2), s_start.AddHours(2), s_profile with { MaximumCarry = TimeSpan.FromMinutes(15) });
		Assert.Equal("interior_gap", result.Reason);
		Assert.Null(result.VisitsDelta);
	}

	[Fact]
	public void ConflictingOrNegativeCounterCannotProduceRate()
	{
		var conflict = Calculate([new(s_start, 100), new(s_start, 200), new(s_start.AddHours(2), 300)]);
		Assert.Equal("conflicting_observations", conflict.Reason);
		Assert.Null(conflict.VisitsPerDay);
		var negative = Calculate([new(s_start, -100), new(s_start.AddHours(2), 300)]);
		Assert.Equal("invalid_observation", negative.Reason);
	}

	[Fact]
	public void FutureCounterIgnoredAndObservedZeroIsValid()
	{
		var result = Calculate([new(s_start, 0), new(s_start.AddHours(2), 0), new(s_start.AddHours(3), 999999)]);
		Assert.Equal(0m, result.VisitsDelta);
		Assert.Equal(0m, result.VisitsPerDay);
	}

	[Fact]
	public void OverflowCannotBecomeAnInflatedRate()
	{
		var result = Calculate([new(s_start, 0), new(s_start.AddHours(2), decimal.MaxValue)]);
		Assert.Equal("rate_overflow", result.Reason);
		Assert.Equal(decimal.MaxValue, result.VisitsDelta);
		Assert.Null(result.VisitsPerDay);
	}

	[Theory]
	[InlineData(2)]
	[InlineData(24)]
	[InlineData(72)]
	[InlineData(168)]
	public void AdjacentEqualWindowsNormalizeIrregularCadenceToActualDuration(int hours)
	{
		TimeSpan duration = TimeSpan.FromHours(hours);
		DateTime boundary = s_start + duration;
		DateTime end = boundary + duration;
		GrowthPoint[] points = [new(s_start, 100), new(s_start + duration / 4, 100 + hours * 2.5m),
			new(boundary, 100 + hours * 10m), new(boundary + duration / 2, 100 + hours * 17.5m),
			new(end, 100 + hours * 25m)];
		var result = TemporalVisitsCalculator.CompareAdjacent(points, end, duration,
			s_profile with { MaximumCarry = duration });
		Assert.Equal(240m, decimal.Round(result.Previous.VisitsPerDay!.Value, 10));
		Assert.Equal(360m, decimal.Round(result.Current.VisitsPerDay!.Value, 10));
		Assert.Equal(120m, decimal.Round(result.VisitsRateDeltaPerDay!.Value, 10));
		Assert.Equal(50m, decimal.Round(result.VisitsRateGrowthPercent!.Value, 10));
		Assert.Equal(result.Previous.EndUtc, result.Current.StartUtc);
		Assert.Equal(end, result.Previous.AsOfUtc);
		Assert.Equal(end, result.Current.AsOfUtc);
	}

	[Fact]
	public void AdjacentZeroBaselinePreservesAbsoluteRateDelta()
	{
		var result = TemporalVisitsCalculator.CompareAdjacent([new(s_start, 100), new(s_start.AddDays(1), 100),
			new(s_start.AddDays(2), 200)], s_start.AddDays(2), TimeSpan.FromDays(1),
			s_profile with { MaximumCarry = TimeSpan.FromDays(1) });
		Assert.Equal(100m, result.VisitsRateDeltaPerDay);
		Assert.Null(result.VisitsRateGrowthPercent);
		Assert.Equal("zero_baseline", result.UnavailableReason);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void ResetInEitherAdjacentWindowBlocksComparisonAndPreservesReasons(bool resetCurrent)
	{
		GrowthPoint[] points = [new(s_start, 100), new(s_start.AddHours(1), resetCurrent ? 150 : 50),
			new(s_start.AddHours(2), 200), new(s_start.AddHours(3), resetCurrent ? 100 : 250),
			new(s_start.AddHours(4), 300)];
		var result = TemporalVisitsCalculator.CompareAdjacent(points, s_start.AddHours(4), TimeSpan.FromHours(2), s_profile);
		Assert.Equal("incomplete_window", result.UnavailableReason);
		Assert.Null(result.VisitsRateDeltaPerDay);
		Assert.Null(result.VisitsRateGrowthPercent);
		Assert.Equal("counter_reset", (resetCurrent ? result.Current : result.Previous).Reason);
		Assert.Null((resetCurrent ? result.Previous : result.Current).Reason);
	}

	[Fact]
	public void MissingAdjacentBoundaryDoesNotGenerateComparison()
	{
		var result = TemporalVisitsCalculator.CompareAdjacent([new(s_start.AddHours(2), 100), new(s_start.AddHours(4), 200)],
			s_start.AddHours(4), TimeSpan.FromHours(2), s_profile);
		Assert.Equal("incomplete_window", result.UnavailableReason);
		Assert.Equal("boundary_observation_missing", result.Previous.Reason);
		Assert.Null(result.Current.Reason);
		Assert.Null(result.VisitsRateGrowthPercent);
	}

	[Fact]
	public void AdjacentPercentOverflowPreservesRateDelta()
	{
		var result = TemporalVisitsCalculator.CompareAdjacent([new(s_start, 0), new(s_start.AddDays(1), .0000000000000000000000000001m),
			new(s_start.AddDays(2), 100)], s_start.AddDays(2), TimeSpan.FromDays(1),
			s_profile with { MaximumCarry = TimeSpan.FromDays(1) });
		Assert.Equal("percent_overflow", result.UnavailableReason);
		Assert.NotNull(result.VisitsRateDeltaPerDay);
		Assert.Null(result.VisitsRateGrowthPercent);
	}

	private static TemporalVisitsWindow Calculate(GrowthPoint[] observations) =>
		TemporalVisitsCalculator.Calculate(observations, s_start, s_start.AddHours(2), s_start.AddHours(2), s_profile);
}
