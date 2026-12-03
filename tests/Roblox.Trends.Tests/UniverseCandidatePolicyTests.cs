using Roblox.Trends.Application.Growth;
using Roblox.Trends.Application.Monitoring;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class UniverseCandidatePolicyTests
{
	private static readonly DateTime s_now = new(2026, 10, 24, 12, 0, 0, DateTimeKind.Utc);

	[Fact]
	public void NewlyFoundZeroIsObservedAndSevenSuccessfulDaysCanEndTheTrial()
	{
		Assert.Equal("probation", Decide(6, Samples(6, _ => 0), Samples(6, _ => 0)).Status);
		var result = Decide(7, Samples(7, _ => 0), Samples(7, _ => 0));
		Assert.Equal("excluded", result.Status);
		Assert.Equal("seven_days_confirmed_zero_activity", result.Reason);
	}

	[Theory]
	[InlineData(7)]
	[InlineData(14)]
	public void MissingSamplesNeverProveInactivity(int days)
	{
		var result = Decide(days, [new(s_now, 0)], [new(s_now, 0)]);
		Assert.Equal("probation", result.Status);
		Assert.Equal("insufficient_history_kept_observed", result.Reason);
	}

	[Fact]
	public void ConflictAndVisitsResetPreventLowActivityExclusion()
	{
		GrowthPoint[] zero = Samples(14, _ => 0);
		var conflict = zero.Append(new GrowthPoint(s_now.AddHours(-6), 1)).ToArray();
		Assert.Equal("probation", Decide(14, conflict, zero).Status);
		GrowthPoint[] reset = Samples(14, instant => instant < s_now.AddHours(-12) ? 100 : 0);
		Assert.Equal("probation", Decide(14, zero, reset).Status);
	}

	[Fact]
	public void SmallStableActivityGetsFourteenDays()
	{
		Assert.Equal("probation", Decide(13, Samples(13, _ => 1), Samples(13, _ => 5)).Status);
		Assert.Equal("fourteen_days_without_confirmed_growth",
			Decide(14, Samples(14, _ => 1), Samples(14, _ => 5)).Reason);
	}

	[Fact]
	public void EarlyGrowthIsRememberedUntilTheThirtyDayLimit()
	{
		var early = Decide(3, Samples(3, instant => instant <= s_now.AddDays(-1) ? 1 : 8), Samples(3, _ => 0));
		Assert.Equal("growing", early.Status);
		Assert.Equal("growing", Decide(20, Samples(7, _ => 2), Samples(7, _ => 0), "growing").Status);
		Assert.Equal("excluded", Decide(30, Samples(7, _ => 2), Samples(7, _ => 0), "growing").Status);
	}

	[Fact]
	public void ExpiredCampaignWithNoHistoryDoesNotClaimZeroActivity()
	{
		var result = Decide(30, [], []);
		Assert.Equal("excluded", result.Status);
		Assert.Equal("trial_expired_insufficient_history", result.Reason);
	}

	[Theory]
	[InlineData(25, "probation")]
	[InlineData(26, "promoted")]
	public void FullDayMeanUsesStrictTwentyFiveThreshold(int ccu, string expected)
	{
		Assert.Equal(expected, Decide(2, Samples(2, _ => ccu), []).Status);
	}

	[Fact]
	public void ShortDenseBurstDoesNotOutweighTheRestOfTheDay()
	{
		GrowthPoint[] samples = Samples(2, _ => 0).Where(point => point.ObservedAtUtc < s_now.AddMinutes(-5))
			.Concat(Enumerable.Range(0, 6).Select(minute => new GrowthPoint(s_now.AddMinutes(-minute), 100))).ToArray();
		Assert.Equal("probation", Decide(2, samples, []).Status);
	}

	[Theory]
	[InlineData("promoted")]
	[InlineData("excluded")]
	public void RechecksCannotRestartTerminalCampaigns(string status)
	{
		Assert.Equal(status, Decide(31, Samples(7, _ => 100), [], status).Status);
	}

	[Fact]
	public void FactsAfterTheThirtyDayDeadlineCannotPromoteAnExpiredCampaign()
	{
		var result = Decide(31, Samples(1, _ => 26), []);
		Assert.Equal("excluded", result.Status);
	}

	[Fact]
	public void DelayedEvaluationKeepsQualificationEarnedBeforeTheDeadline()
	{
		DateTime deadline = s_now.AddDays(-1);
		GrowthPoint[] earned = Enumerable.Range(0, 5)
			.Select(index => new GrowthPoint(deadline.AddHours(-index * 6), 26)).ToArray();
		GrowthPoint[] later = Samples(1, _ => 0).Where(point => point.ObservedAtUtc > deadline).ToArray();
		var result = Decide(31, [.. earned, .. later], []);
		Assert.Equal("promoted", result.Status);
	}

	private static UniverseCandidateDecision Decide(int ageDays, GrowthPoint[] ccu, GrowthPoint[] visits,
		string previous = "probation") => UniverseCandidatePolicy.Decide(previous, s_now.AddDays(-ageDays), ccu, visits, s_now);

	private static GrowthPoint[] Samples(int days, Func<DateTime, decimal> value) =>
		Enumerable.Range(0, days * 4 + 1).Select(index => s_now.AddHours(-index * 6))
			.Select(instant => new GrowthPoint(instant, value(instant))).ToArray();
}
