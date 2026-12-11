namespace Roblox.Trends.Application.Growth;

/// <summary>Diagnostic temporal analytics only; caller must choose a calibrated cadence profile.</summary>
public static class TemporalCcuCalculator
{
	public const string Version = "roblox-temporal-v2-draft";

	public static TemporalCcuWindow Calculate(IReadOnlyList<GrowthPoint> observations,
		DateTime startUtc, DateTime endUtc, DateTime asOfUtc, TemporalCadenceProfile profile)
		=> CalculateCore(observations, startUtc, endUtc, asOfUtc, profile, captureFacts: false, out _);

	internal static TemporalCcuWindow CalculateWithFacts(IReadOnlyList<GrowthPoint> observations,
		DateTime startUtc, DateTime endUtc, DateTime asOfUtc, TemporalCadenceProfile profile,
		out TemporalCcuIntegralFacts facts)
	{
		TemporalCcuWindow window = CalculateCore(observations, startUtc, endUtc, asOfUtc, profile,
			captureFacts: true, out TemporalCcuIntegralFacts? captured);
		facts = captured!;
		return window;
	}

	private static TemporalCcuWindow CalculateCore(IReadOnlyList<GrowthPoint> observations,
		DateTime startUtc, DateTime endUtc, DateTime asOfUtc, TemporalCadenceProfile profile,
		bool captureFacts, out TemporalCcuIntegralFacts? facts)
	{
		ArgumentNullException.ThrowIfNull(observations);
		ArgumentNullException.ThrowIfNull(profile);
		Validate(startUtc, endUtc, asOfUtc, profile);
		if (observations.Any(point => point.ObservedAtUtc.Kind != DateTimeKind.Utc))
			throw new ArgumentException("Observation timestamps must be UTC.", nameof(observations));

		long windowTicks = (endUtc - startUtc).Ticks;
		long earliestTicks = Math.Max(DateTime.MinValue.Ticks, startUtc.Ticks - profile.MaximumCarry.Ticks);
		var groups = observations.Where(point => point.ObservedAtUtc.Ticks >= earliestTicks
			&& point.ObservedAtUtc < endUtc && point.ObservedAtUtc <= asOfUtc)
			.GroupBy(point => point.ObservedAtUtc).OrderBy(group => group.Key).ToArray();
		var intervals = new List<(long Start, long End)>();
		long coveredTicks = 0;
		decimal weightedSeconds = 0;
		decimal? peak = null;
		decimal? minimum = null;
		DateTime? first = null;
		DateTime? last = null;
		int sampleCount = 0;
		bool conflict = false;
		bool invalid = false;
		bool overflow = false;
		for (int i = 0; i < groups.Length; i++)
		{
			var group = groups[i];
			long from = Math.Max(startUtc.Ticks, group.Key.Ticks);
			// Subtraction avoids overflowing DateTime at extreme UTC boundaries.
			long availableTicks = Math.Min(profile.MaximumCarry.Ticks, endUtc.Ticks - group.Key.Ticks);
			long until = group.Key.Ticks + availableTicks;
			if (i + 1 < groups.Length) until = Math.Min(until, groups[i + 1].Key.Ticks);
			if (until <= from) continue;
			decimal[] values = group.Select(point => point.Value).Distinct().ToArray();
			if (values.Length != 1 || values[0] < 0)
			{
				conflict |= values.Length != 1;
				invalid |= values.Any(value => value < 0);
				continue;
			}
			long ticks = until - from;
			long newCoveredTicks = coveredTicks + ticks;
			try
			{
				weightedSeconds += values[0] * ((decimal)ticks / TimeSpan.TicksPerSecond);
			}
			catch (OverflowException) { overflow = true; }
			coveredTicks = newCoveredTicks;
			intervals.Add((from, until));
			first ??= group.Key;
			last = group.Key;
			sampleCount++;
			if (group.Key >= startUtc)
			{
				peak = peak is null ? values[0] : Math.Max(peak.Value, values[0]);
				if (captureFacts) minimum = minimum is null ? values[0] : Math.Min(minimum.Value, values[0]);
			}
		}

		long cursor = startUtc.Ticks;
		long longestGap = 0;
		foreach (var interval in intervals)
		{
			longestGap = Math.Max(longestGap, interval.Start - cursor);
			cursor = interval.End;
		}
		longestGap = Math.Max(longestGap, endUtc.Ticks - cursor);
		var partCoverage = new decimal[profile.CoverageParts];
		long[]? partCoveredTicks = captureFacts ? new long[profile.CoverageParts] : null;
		for (int part = 0; part < partCoverage.Length; part++)
		{
			long partStart = startUtc.Ticks + (long)((decimal)windowTicks * part / profile.CoverageParts);
			long partEnd = startUtc.Ticks + (long)((decimal)windowTicks * (part + 1) / profile.CoverageParts);
			long covered = intervals.Sum(interval => Math.Max(0, Math.Min(interval.End, partEnd) - Math.Max(interval.Start, partStart)));
			if (partCoveredTicks is not null) partCoveredTicks[part] = covered;
			partCoverage[part] = (decimal)covered / (partEnd - partStart);
		}
		decimal coverage = (decimal)coveredTicks / windowTicks;
		string? reason = overflow ? "numeric_out_of_range" : conflict ? "conflicting_observations"
			: invalid ? "invalid_observation" : coveredTicks == 0 ? "no_coverage"
			: last is not null && endUtc - last.Value > profile.MaximumCarry ? "latest_stale"
			: coverage < profile.MinimumCoverage ? "insufficient_coverage"
			: partCoverage.Any(part => part < profile.MinimumPartCoverage) ? "insufficient_part_coverage" : null;
		decimal? observedMean = coveredTicks == 0 || overflow ? null
			: weightedSeconds / ((decimal)coveredTicks / TimeSpan.TicksPerSecond);
		facts = partCoveredTicks is null ? null : new(overflow ? null : weightedSeconds, coveredTicks, Array.AsReadOnly(partCoveredTicks),
			intervals.Count == 0 ? windowTicks : intervals[0].Start - startUtc.Ticks,
			endUtc.Ticks - cursor, minimum, conflict, invalid, overflow);
		return new(Version, profile.Name, startUtc, endUtc, asOfUtc, profile.MaximumCarry,
			(decimal)coveredTicks / TimeSpan.TicksPerSecond, coverage, sampleCount,
			(decimal)longestGap / TimeSpan.TicksPerSecond, first, last, observedMean,
			reason is null ? observedMean : null, peak, Array.AsReadOnly(partCoverage),
			reason is null ? "complete" : coveredTicks == 0 ? "insufficient" : "partial", reason);
	}

	public static TemporalCcuComparison CompareAdjacent(IReadOnlyList<GrowthPoint> observations,
		DateTime asOfUtc, TimeSpan duration, TemporalCadenceProfile profile)
	{
		if (duration <= TimeSpan.Zero || duration.Ticks > asOfUtc.Ticks / 2)
			throw new ArgumentOutOfRangeException(nameof(duration));
		TemporalCcuWindow current = Calculate(observations, asOfUtc - duration, asOfUtc, asOfUtc, profile);
		TemporalCcuWindow previous = Calculate(observations, asOfUtc - duration - duration,
			asOfUtc - duration, asOfUtc, profile);
		if (current.MeanForTrend is null || previous.MeanForTrend is null)
			return new(current, previous, null, null, "incomplete_window");
		decimal delta = current.MeanForTrend.Value - previous.MeanForTrend.Value;
		if (previous.MeanForTrend == 0) return new(current, previous, delta, null, "zero_baseline");
		try { return new(current, previous, delta, delta / previous.MeanForTrend.Value * 100m, null); }
		catch (OverflowException) { return new(current, previous, delta, null, "percent_overflow"); }
	}

	internal static void Validate(DateTime startUtc, DateTime endUtc, DateTime asOfUtc, TemporalCadenceProfile profile)
	{
		if (startUtc.Kind != DateTimeKind.Utc || endUtc.Kind != DateTimeKind.Utc || asOfUtc.Kind != DateTimeKind.Utc
			|| startUtc >= endUtc || endUtc > asOfUtc)
			throw new ArgumentException("A positive UTC window ending no later than as-of is required.");
		if (string.IsNullOrWhiteSpace(profile.Name) || profile.MaximumCarry <= TimeSpan.Zero
			|| profile.MinimumCoverage is <= 0 or > 1 || profile.CoverageParts is < 1 or > 168
			|| profile.MinimumPartCoverage is < 0 or > 1 || (endUtc - startUtc).Ticks < profile.CoverageParts)
			throw new ArgumentException("An explicit, valid cadence and coverage profile is required.", nameof(profile));
	}
}

public sealed record TemporalCadenceProfile(string Name, TimeSpan MaximumCarry,
	decimal MinimumCoverage, int CoverageParts, decimal MinimumPartCoverage);

public sealed record TemporalCcuWindow(string PolicyVersion, string ProfileName,
	DateTime StartUtc, DateTime EndUtc, DateTime AsOfUtc, TimeSpan MaximumCarry,
	decimal CoveredSeconds, decimal Coverage, int SampleCount, decimal LongestGapSeconds,
	DateTime? FirstObservedAtUtc, DateTime? LastObservedAtUtc, decimal? ObservedTimeMean,
	decimal? MeanForTrend, decimal? PeakObservedCcu, IReadOnlyList<decimal> PartCoverage,
	string Status, string? Reason);

public sealed record TemporalCcuComparison(TemporalCcuWindow Current, TemporalCcuWindow Previous,
	decimal? MeanDeltaCcu, decimal? MeanGrowthPercent, string? UnavailableReason);

internal sealed record TemporalCcuIntegralFacts(decimal? WeightedPlayerSeconds, long CoveredTicks,
	IReadOnlyList<long> PartCoveredTicks, long LeadingGapTicks, long TrailingGapTicks,
	decimal? MinimumObservedCcu, bool HasConflict, bool HasInvalid, bool HasOverflow);
