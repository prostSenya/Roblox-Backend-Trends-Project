using Roblox.Trends.Application.Growth;

namespace Roblox.Trends.Application.Monitoring;

/// <summary>
/// Experimental 7/14/30-day observation policy. Missing or conflicting samples never become zero.
/// Means are time weighted with at most six hours between samples and bounded carry-forward to now.
/// </summary>
public static class UniverseCandidatePolicy
{
	public const string Version = "universe-candidate-v1-experimental";
	public const decimal MainMonitoringMeanCcu = 25m;
	public const int ZeroTrialDays = 7;
	public const int LowTrialDays = 14;
	public const int MaximumTrialDays = 30;
	public static readonly TimeSpan MaximumSampleGap = TimeSpan.FromHours(6);
	public static readonly TimeSpan EvaluationInterval = TimeSpan.FromHours(6);

	public static UniverseCandidateDecision Decide(string previousStatus, DateTime firstObservedAtUtc,
		IReadOnlyList<GrowthPoint> ccu, IReadOnlyList<GrowthPoint> visits, DateTime nowUtc)
	{
		if (nowUtc.Kind != DateTimeKind.Utc || firstObservedAtUtc.Kind != DateTimeKind.Utc || firstObservedAtUtc > nowUtc)
		{
			throw new ArgumentException("A valid UTC observation interval is required.");
		}
		ArgumentNullException.ThrowIfNull(ccu);
		ArgumentNullException.ThrowIfNull(visits);
		if (previousStatus is "promoted" or "excluded")
		{
			return new(previousStatus, "terminal_campaign_state");
		}

		// A delayed evaluator can recognize an earned in-campaign result, but later
		// measurements must never renew the trial or qualify an already expired game.
		DateTime deadline = firstObservedAtUtc.AddDays(MaximumTrialDays);
		DateTime evaluationAt = nowUtc < deadline ? nowUtc : deadline;
		GrowthPoint[] ccuPoints = ccu.Where(point => point.ObservedAtUtc >= firstObservedAtUtc
			&& point.ObservedAtUtc <= evaluationAt).ToArray();
		GrowthPoint[] visitPoints = visits.Where(point => point.ObservedAtUtc >= firstObservedAtUtc
			&& point.ObservedAtUtc <= evaluationAt).ToArray();
		bool dayCcuComplete = TrySummarize(ccuPoints, evaluationAt.AddDays(-1), evaluationAt, false, out var dayCcu);
		if (dayCcuComplete && dayCcu.Mean > MainMonitoringMeanCcu)
		{
			return new("promoted", "mean_ccu_24h_above_25");
		}

		TimeSpan age = nowUtc - firstObservedAtUtc;
		bool weekCcuComplete = TrySummarize(ccuPoints, evaluationAt.AddDays(-ZeroTrialDays), evaluationAt, false, out var weekCcu);
		bool weekVisitsComplete = TrySummarize(visitPoints, evaluationAt.AddDays(-ZeroTrialDays), evaluationAt, true, out var weekVisits);
		bool complete = weekCcuComplete && weekVisitsComplete;
		if (age >= TimeSpan.FromDays(MaximumTrialDays))
		{
			return new("excluded", complete ? "trial_expired_below_threshold" : "trial_expired_insufficient_history");
		}
		if (previousStatus == "growing" || ConfirmedGrowth(ccuPoints, visitPoints, nowUtc))
		{
			return new("growing", "growth_extends_trial_to_30_days");
		}

		if (age < TimeSpan.FromDays(ZeroTrialDays))
		{
			return new("probation", "initial_observation_period");
		}
		if (complete && weekCcu.Maximum == 0 && weekVisits.Delta == 0)
		{
			return new("excluded", "seven_days_confirmed_zero_activity");
		}
		if (age >= TimeSpan.FromDays(LowTrialDays) && complete)
		{
			return new("excluded", "fourteen_days_without_confirmed_growth");
		}
		return new("probation", complete ? "low_activity_observation_period" : "insufficient_history_kept_observed");
	}

	private static bool ConfirmedGrowth(GrowthPoint[] ccu, GrowthPoint[] visits, DateTime nowUtc)
	{
		if (TrySummarize(ccu, nowUtc.AddDays(-1), nowUtc, false, out var currentCcu)
			&& TrySummarize(ccu, nowUtc.AddDays(-2), nowUtc.AddDays(-1), false, out var previousCcu)
			&& currentCcu.Mean >= previousCcu.Mean * 1.25m && currentCcu.Mean - previousCcu.Mean >= 2m)
		{
			return true;
		}
		return TrySummarize(visits, nowUtc.AddDays(-1), nowUtc, true, out var currentVisits)
			&& TrySummarize(visits, nowUtc.AddDays(-2), nowUtc.AddDays(-1), true, out var previousVisits)
			&& currentVisits.Delta >= 20m && currentVisits.Delta - previousVisits.Delta >= 10m
			&& currentVisits.Delta >= previousVisits.Delta * 1.25m;
	}

	private static bool TrySummarize(GrowthPoint[] points, DateTime startUtc, DateTime endUtc,
		bool cumulative, out WindowSummary summary)
	{
		summary = new(0, 0, 0);
		var groups = points.Where(point => point.ObservedAtUtc.Kind == DateTimeKind.Utc
				&& point.ObservedAtUtc <= endUtc && point.ObservedAtUtc >= startUtc - MaximumSampleGap)
			.OrderBy(point => point.ObservedAtUtc).GroupBy(point => point.ObservedAtUtc).ToArray();
		if (groups.Any(group => group.Any(point => point.Value < 0)
			|| group.Select(point => point.Value).Distinct().Skip(1).Any()))
		{
			return false;
		}
		GrowthPoint[] samples = groups.Select(group => group.First()).ToArray();
		int baselineIndex = Array.FindLastIndex(samples, point => point.ObservedAtUtc <= startUtc);
		if (baselineIndex < 0 || samples.Length < 2 || endUtc - samples[^1].ObservedAtUtc > MaximumSampleGap)
		{
			return false;
		}
		decimal weighted = 0;
		decimal maximum = 0;
		for (int i = baselineIndex; i < samples.Length; i++)
		{
			GrowthPoint point = samples[i];
			DateTime until = i + 1 < samples.Length ? samples[i + 1].ObservedAtUtc : endUtc;
			if (until - point.ObservedAtUtc > MaximumSampleGap
				|| (cumulative && i + 1 < samples.Length && samples[i + 1].Value < point.Value))
			{
				return false;
			}
			DateTime from = point.ObservedAtUtc < startUtc ? startUtc : point.ObservedAtUtc;
			weighted += point.Value * ((decimal)(until - from).Ticks / (endUtc - startUtc).Ticks);
			maximum = Math.Max(maximum, point.Value);
		}
		summary = new(weighted, maximum, samples[^1].Value - samples[baselineIndex].Value);
		return true;
	}

	private sealed record WindowSummary(decimal Mean, decimal Maximum, decimal Delta);
}

public sealed record UniverseCandidateDecision(string Status, string Reason);
