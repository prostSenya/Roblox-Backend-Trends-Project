namespace Roblox.Trends.Application.Growth;

/// <summary>
/// Conservative counter calculation: exact boundary observations are required.
/// No counter delta is interpolated across a window edge or an unobserved long gap.
/// </summary>
public static class TemporalVisitsCalculator
{
	public static TemporalVisitsWindow Calculate(IReadOnlyList<GrowthPoint> observations,
		DateTime startUtc, DateTime endUtc, DateTime asOfUtc, TemporalCadenceProfile profile)
	{
		ArgumentNullException.ThrowIfNull(observations);
		ArgumentNullException.ThrowIfNull(profile);
		TemporalCcuCalculator.Validate(startUtc, endUtc, asOfUtc, profile);
		if (observations.Any(point => point.ObservedAtUtc.Kind != DateTimeKind.Utc))
			throw new ArgumentException("Observation timestamps must be UTC.", nameof(observations));
		var groups = observations.Where(point => point.ObservedAtUtc >= startUtc
			&& point.ObservedAtUtc <= endUtc && point.ObservedAtUtc <= asOfUtc)
			.GroupBy(point => point.ObservedAtUtc).OrderBy(group => group.Key).ToArray();
		string? reason = groups.Any(group => group.Select(point => point.Value).Distinct().Skip(1).Any())
			? "conflicting_observations" : groups.Any(group => group.Any(point => point.Value < 0))
			? "invalid_observation" : null;
		GrowthPoint[] samples = groups.Select(group => group.First()).ToArray();
		if (reason is null && (samples.Length < 2 || samples[0].ObservedAtUtc != startUtc || samples[^1].ObservedAtUtc != endUtc))
			reason = "boundary_observation_missing";
		long longestTicks = 0;
		for (int i = 1; i < samples.Length; i++)
		{
			long gap = (samples[i].ObservedAtUtc - samples[i - 1].ObservedAtUtc).Ticks;
			longestTicks = Math.Max(longestTicks, gap);
			if (samples[i].Value < samples[i - 1].Value) reason ??= "counter_reset";
			if (gap > profile.MaximumCarry.Ticks) reason ??= "interior_gap";
		}
		decimal? delta = reason is null ? samples[^1].Value - samples[0].Value : null;
		decimal? perDay = null;
		if (delta is not null)
		{
			try { perDay = delta.Value / ((decimal)(endUtc - startUtc).Ticks / TimeSpan.TicksPerDay); }
			catch (OverflowException) { reason = "rate_overflow"; }
		}
		return new(TemporalCcuCalculator.Version, profile.Name, startUtc, endUtc, asOfUtc,
			samples.Length, (decimal)longestTicks / TimeSpan.TicksPerSecond, delta, perDay,
			reason is null ? "complete" : "insufficient", reason);
	}

	public static TemporalVisitsComparison CompareAdjacent(IReadOnlyList<GrowthPoint> observations,
		DateTime asOfUtc, TimeSpan duration, TemporalCadenceProfile profile)
	{
		if (duration <= TimeSpan.Zero || duration.Ticks > asOfUtc.Ticks / 2)
			throw new ArgumentOutOfRangeException(nameof(duration));
		TemporalVisitsWindow current = Calculate(observations, asOfUtc - duration, asOfUtc, asOfUtc, profile);
		TemporalVisitsWindow previous = Calculate(observations, asOfUtc - duration - duration,
			asOfUtc - duration, asOfUtc, profile);
		if (current.VisitsPerDay is null || previous.VisitsPerDay is null)
			return new(current, previous, null, null, "incomplete_window");
		decimal delta = current.VisitsPerDay.Value - previous.VisitsPerDay.Value;
		if (previous.VisitsPerDay == 0) return new(current, previous, delta, null, "zero_baseline");
		try { return new(current, previous, delta, delta / previous.VisitsPerDay.Value * 100m, null); }
		catch (OverflowException) { return new(current, previous, delta, null, "percent_overflow"); }
	}
}

public sealed record TemporalVisitsWindow(string PolicyVersion, string ProfileName,
	DateTime StartUtc, DateTime EndUtc, DateTime AsOfUtc, int SampleCount,
	decimal LongestIntervalSeconds, decimal? VisitsDelta, decimal? VisitsPerDay,
	string Status, string? Reason);

public sealed record TemporalVisitsComparison(TemporalVisitsWindow Current, TemporalVisitsWindow Previous,
	decimal? VisitsRateDeltaPerDay, decimal? VisitsRateGrowthPercent, string? UnavailableReason);
