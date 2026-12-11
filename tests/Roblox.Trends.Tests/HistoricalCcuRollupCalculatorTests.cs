using Roblox.Trends.Application.Growth;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class HistoricalCcuRollupCalculatorTests
{
	private static readonly DateTime s_start = new(2026, 11, 27, 0, 0, 0, DateTimeKind.Utc);
	private static readonly TemporalCadenceProfile s_profile = new("rollup-test", TimeSpan.FromMinutes(15), .85m, 4, .85m);

	[Theory]
	[InlineData(6)]
	[InlineData(12)]
	[InlineData(24)]
	public void AlignedMergeMatchesDirectWindow(int hours)
	{
		GrowthPoint[] points = Enumerable.Range(-1, hours * 12 + 1)
			.Select(i => new GrowthPoint(s_start.AddMinutes(i * 5 + 2), 100 + i))
			.Where(p => p.Value >= 0).ToArray();
		AssertParity(points, hours);
	}

	[Fact]
	public void GapsAcrossHoursAndConflictsArePreserved()
	{
		GrowthPoint[] points = [new(s_start.AddMinutes(-2), 50), new(s_start.AddMinutes(58), 10),
			new(s_start.AddMinutes(58), 20), new(s_start.AddHours(3), -1),
			new(s_start.AddHours(4).AddMinutes(58), 100), new(s_start.AddHours(5).AddMinutes(50), 0)];
		AssertParity(points, 6);
		Assert.Equal("conflicting_observations", Merge(points, 6).Window.Reason);
	}

	[Fact]
	public void EmptyHoursAreNotZeroCcu()
	{
		AssertParity([], 6);
		var result = Merge([], 6);
		Assert.Null(result.Window.MeanForTrend);
		Assert.Equal("no_coverage", result.Window.Reason);
		Assert.Equal(6 * TimeSpan.TicksPerHour, result.LeadingGapTicks);
	}

	[Fact]
	public void ZeroOnlineIsARealObservation()
	{
		GrowthPoint[] points = Enumerable.Range(0, 72).Select(i => new GrowthPoint(s_start.AddMinutes(i * 5), 0)).ToArray();
		AssertParity(points, 6);
		Assert.Equal(0m, Merge(points, 6).Window.MeanForTrend);
	}

	[Fact]
	public void MixedAsOfAndMissingHoursAreRejected()
	{
		var hours = Enumerable.Range(0, 6).Select(i => HistoricalCcuRollupCalculator.BuildHour([], s_start.AddHours(i), s_start.AddHours(6), s_profile)).ToArray();
		hours[2] = HistoricalCcuRollupCalculator.BuildHour([], s_start.AddHours(2), s_start.AddHours(7), s_profile);
		Assert.Throws<ArgumentException>(() => HistoricalCcuRollupCalculator.MergeHours(hours));
		Assert.Throws<ArgumentException>(() => HistoricalCcuRollupCalculator.MergeHours(hours.Take(5).ToArray()));
	}

	private static HistoricalCcuRollup Merge(GrowthPoint[] points, int hours)
		=> HistoricalCcuRollupCalculator.MergeHours(Enumerable.Range(0, hours)
			.Select(i => HistoricalCcuRollupCalculator.BuildHour(points, s_start.AddHours(i), s_start.AddHours(hours), s_profile)).ToArray());

	private static void AssertParity(GrowthPoint[] points, int hours)
	{
		TemporalCcuWindow direct = TemporalCcuCalculator.Calculate(points, s_start, s_start.AddHours(hours), s_start.AddHours(hours), s_profile);
		TemporalCcuWindow merged = Merge(points, hours).Window;
		Assert.Equal(direct.ObservedTimeMean, merged.ObservedTimeMean);
		Assert.Equal(direct.MeanForTrend, merged.MeanForTrend);
		Assert.Equal(direct.CoveredSeconds, merged.CoveredSeconds);
		Assert.Equal(direct.Coverage, merged.Coverage);
		Assert.Equal(direct.PartCoverage.ToArray(), merged.PartCoverage.ToArray());
		Assert.Equal(direct.LongestGapSeconds, merged.LongestGapSeconds);
		Assert.Equal(direct.SampleCount, merged.SampleCount);
		Assert.Equal(direct.PeakObservedCcu, merged.PeakObservedCcu);
		Assert.Equal(direct.FirstObservedAtUtc, merged.FirstObservedAtUtc);
		Assert.Equal(direct.LastObservedAtUtc, merged.LastObservedAtUtc);
		Assert.Equal(direct.Status, merged.Status);
		Assert.Equal(direct.Reason, merged.Reason);
	}
}
