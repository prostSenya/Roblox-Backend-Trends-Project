using Roblox.Trends.Application.Growth;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class TemporalCcuCalculatorTests
{
	private static readonly DateTime s_start = new(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
	private static readonly TemporalCadenceProfile s_profile = new("test-explicit", TimeSpan.FromHours(24), 1m, 4, 1m);

	[Fact]
	public void LegacySampledMeanCharacterizesDensityBias()
	{
		GrowthPoint[] points = [new(s_start, 2000), new(s_start.AddHours(18), 10000),
			.. Enumerable.Range(19, 5).Select(h => new GrowthPoint(s_start.AddHours(h), 10000))];
		// Preserve legacy semantics while recording why the separate V2 calculation is necessary.
		Assert.NotEqual(4000m, GameGrowthCalculator.Calculate("ccu", points, s_start.AddDays(1)).Windows[0].SampledMean);
		Assert.Equal(4000m, Calculate(points).MeanForTrend);
	}

	[Fact]
	public void EveningOversamplingDoesNotChangeTimeWeightedMean()
	{
		GrowthPoint[] sparse = [new(s_start, 2000), new(s_start.AddHours(18), 10000)];
		GrowthPoint[] dense = [.. sparse, .. Enumerable.Range(19, 5).Select(h => new GrowthPoint(s_start.AddHours(h), 10000))];
		var sparseResult = Calculate(sparse);
		var denseResult = Calculate(dense);
		Assert.Equal(4000m, sparseResult.MeanForTrend);
		Assert.Equal(sparseResult.MeanForTrend, denseResult.MeanForTrend);
		Assert.NotEqual(4000m, GameGrowthCalculator.Calculate("ccu", dense, s_start.AddDays(1)).Windows[0].SampledMean);
	}

	[Fact]
	public void ExactEdgesAreHalfOpenAndCarryInIsClipped()
	{
		GrowthPoint[] points = [new(s_start.AddHours(-1), 10), new(s_start.AddHours(12), 30), new(s_start.AddDays(1), 100000)];
		var result = Calculate(points);
		Assert.Equal(20m, result.MeanForTrend);
		Assert.Equal(1m, result.Coverage);
		Assert.Equal(2, result.SampleCount);
		Assert.Equal(30m, result.PeakObservedCcu);
		Assert.Equal(s_start.AddHours(-1), result.FirstObservedAtUtc);
	}

	[Fact]
	public void GapIncludesBeginningInteriorAndStaleTail()
	{
		var profile = s_profile with { MaximumCarry = TimeSpan.FromHours(1) };
		var result = TemporalCcuCalculator.Calculate([new(s_start.AddHours(2), 10), new(s_start.AddHours(10), 30)],
			s_start, s_start.AddDays(1), s_start.AddDays(1), profile);
		Assert.Equal(7200m, result.CoveredSeconds);
		Assert.Equal(13 * 3600m, result.LongestGapSeconds);
		Assert.Equal(20m, result.ObservedTimeMean);
		Assert.Null(result.MeanForTrend);
		Assert.Equal("latest_stale", result.Reason);
	}

	[Fact]
	public void IdenticalDuplicatesAreDeduplicatedAndFutureDoesNotAffectResult()
	{
		var result = Calculate([new(s_start, 0), new(s_start, 0), new(s_start.AddDays(2), 999)]);
		Assert.Equal(0m, result.MeanForTrend);
		Assert.Equal(1, result.SampleCount);
	}

	[Fact]
	public void ConflictStopsPriorCarryUntilNextValidSample()
	{
		var result = Calculate([new(s_start, 10), new(s_start.AddHours(6), 20),
			new(s_start.AddHours(6), 30), new(s_start.AddHours(12), 40)]);
		Assert.Equal(18 * 3600m, result.CoveredSeconds);
		Assert.Equal(6 * 3600m, result.LongestGapSeconds);
		Assert.Equal(30m, result.ObservedTimeMean);
		Assert.Null(result.MeanForTrend);
		Assert.Equal("conflicting_observations", result.Reason);
	}

	[Fact]
	public void NegativeValueIsABarrierRatherThanSilentlyDropped()
	{
		var result = Calculate([new(s_start, 10), new(s_start.AddHours(6), -1)]);
		Assert.Equal(6 * 3600m, result.CoveredSeconds);
		Assert.Equal("invalid_observation", result.Reason);
	}

	[Fact]
	public void CoverageGateChecksEachPartEvenWhenTotalPasses()
	{
		var profile = s_profile with { MaximumCarry = TimeSpan.FromHours(18), MinimumCoverage = .7m, MinimumPartCoverage = .5m };
		var result = TemporalCcuCalculator.Calculate([new(s_start.AddHours(6), 10)], s_start, s_start.AddDays(1), s_start.AddDays(1), profile);
		Assert.Equal(.75m, result.Coverage);
		Assert.Equal("insufficient_part_coverage", result.Reason);
	}

	[Fact]
	public void StaleLatestCannotPassUsingOtherwiseHighCoverage()
	{
		var profile = new TemporalCadenceProfile("explicit-five-minute-pilot", TimeSpan.FromMinutes(15), .85m, 4, .5m);
		GrowthPoint[] points = Enumerable.Range(0, 24 * 12 - 12)
			.Select(i => new GrowthPoint(s_start.AddMinutes(i * 5), 100)).ToArray();
		var result = TemporalCcuCalculator.Calculate(points, s_start, s_start.AddDays(1), s_start.AddDays(1), profile);
		Assert.True(result.Coverage > .85m);
		Assert.Equal("latest_stale", result.Reason);
		Assert.Null(result.MeanForTrend);
	}

	[Fact]
	public void CoarseHistoryDoesNotQualifyAsHighFrequencyHistory()
	{
		var profile = new TemporalCadenceProfile("explicit-five-minute-pilot", TimeSpan.FromMinutes(15), .85m, 4, .5m);
		GrowthPoint[] points = Enumerable.Range(0, 4).Select(i => new GrowthPoint(s_start.AddHours(i * 6), 100)).ToArray();
		var result = TemporalCcuCalculator.Calculate(points, s_start, s_start.AddDays(1), s_start.AddDays(1), profile);
		Assert.True(result.Coverage < .05m);
		Assert.Null(result.MeanForTrend);
	}

	[Fact]
	public void SixHourWindowAndUtcAcrossDstRemainDurationBased()
	{
		DateTime start = new(2026, 10, 25, 0, 0, 0, DateTimeKind.Utc);
		var result = TemporalCcuCalculator.Calculate([new(start, 50)], start, start.AddHours(6), start.AddHours(6), s_profile);
		Assert.Equal(21600m, result.CoveredSeconds);
		Assert.Equal(50m, result.MeanForTrend);
	}

	[Theory]
	[InlineData(1)]
	[InlineData(3)]
	[InlineData(7)]
	public void AdjacentEqualWindowsUseSameAsOfAndDifferentCadences(int days)
	{
		DateTime end = s_start.AddDays(days * 2);
		GrowthPoint[] points = [.. Enumerable.Range(0, days * 12).Select(h => new GrowthPoint(s_start.AddHours(h * 2), 100)),
			.. Enumerable.Range(days * 24, days * 24 * 2).Where(h => h < days * 48).Select(h => new GrowthPoint(s_start.AddHours(h), 150))];
		var result = TemporalCcuCalculator.CompareAdjacent(points, end, TimeSpan.FromDays(days), s_profile);
		Assert.Equal(50m, result.MeanGrowthPercent);
		Assert.Equal(50m, result.MeanDeltaCcu);
		Assert.Equal(result.Previous.EndUtc, result.Current.StartUtc);
		Assert.Equal(end, result.Previous.AsOfUtc);
		Assert.Equal(end, result.Current.AsOfUtc);
	}

	[Fact]
	public void ZeroBaselinePreservesAbsoluteDelta()
	{
		var result = TemporalCcuCalculator.CompareAdjacent([new(s_start, 0), new(s_start.AddDays(1), 20)],
			s_start.AddDays(2), TimeSpan.FromDays(1), s_profile);
		Assert.Equal(20m, result.MeanDeltaCcu);
		Assert.Null(result.MeanGrowthPercent);
		Assert.Equal("zero_baseline", result.UnavailableReason);
	}

	[Fact]
	public void NewGameHasShortMeanButNoInventedWeeklyGrowth()
	{
		GrowthPoint[] points = [new(s_start, 50), new(s_start.AddDays(1), 50)];
		Assert.Equal(50m, Calculate(points).MeanForTrend);
		Assert.Equal("incomplete_window", TemporalCcuCalculator.CompareAdjacent(points,
			s_start.AddDays(2), TimeSpan.FromDays(7), s_profile).UnavailableReason);
	}

	[Fact]
	public void DecimalOverflowIsExplicitRatherThanInfinityOrCrash()
	{
		var result = Calculate([new(s_start, decimal.MaxValue)]);
		Assert.Equal("numeric_out_of_range", result.Reason);
		Assert.Null(result.ObservedTimeMean);
		Assert.Equal(1m, result.Coverage);
	}

	[Fact]
	public void EmptyWindowIsMissingAndNotZero()
	{
		var result = Calculate([]);
		Assert.Null(result.ObservedTimeMean);
		Assert.Equal(0m, result.Coverage);
		Assert.Equal(86400m, result.LongestGapSeconds);
		Assert.Equal("no_coverage", result.Reason);
	}

	[Fact]
	public void RejectsNonUtcAndInvalidProfilesAndFutureWindows()
	{
		Assert.Throws<ArgumentException>(() => TemporalCcuCalculator.Calculate([], DateTime.SpecifyKind(s_start, DateTimeKind.Local), s_start.AddDays(1), s_start.AddDays(1), s_profile));
		Assert.Throws<ArgumentException>(() => Calculate([new(DateTime.SpecifyKind(s_start, DateTimeKind.Unspecified), 10)]));
		Assert.Throws<ArgumentException>(() => TemporalCcuCalculator.Calculate([], s_start, s_start.AddDays(1), s_start, s_profile));
		Assert.Throws<ArgumentException>(() => TemporalCcuCalculator.Calculate([], s_start, s_start.AddDays(1), s_start.AddDays(1), s_profile with { MinimumCoverage = 0 }));
	}

	[Fact]
	public void PercentOverflowIsExplicitAndAbsoluteDeltaSurvives()
	{
		var end = s_start.AddSeconds(2);
		var result = TemporalCcuCalculator.CompareAdjacent([new(s_start, .0000000000000000000000000001m), new(s_start.AddSeconds(1), 100)],
			end, TimeSpan.FromSeconds(1), s_profile);
		Assert.Equal("percent_overflow", result.UnavailableReason);
		Assert.NotNull(result.MeanDeltaCcu);
	}

	private static TemporalCcuWindow Calculate(GrowthPoint[] points) =>
		TemporalCcuCalculator.Calculate(points, s_start, s_start.AddDays(1), s_start.AddDays(1), s_profile);
}
