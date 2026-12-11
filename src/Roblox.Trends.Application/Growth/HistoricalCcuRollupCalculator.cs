namespace Roblox.Trends.Application.Growth;

/// <summary>
/// Experimental TASK 111/118 rollups. Pure calculation only: no persistence,
/// retention changes, or operational qualification integration.
/// All constituent hours must come from the same visible snapshot and profile.
/// </summary>
public static class HistoricalCcuRollupCalculator
{
	public const string Version = "roblox-ccu-rollup-v1-draft";

	public static HistoricalCcuRollup BuildHour(IReadOnlyList<GrowthPoint> points,
		DateTime startUtc, DateTime asOfUtc, TemporalCadenceProfile profile)
	{
		ArgumentNullException.ThrowIfNull(profile);
		if (startUtc.Ticks % TimeSpan.TicksPerHour != 0 || profile.CoverageParts != 4)
			throw new ArgumentException("UTC-aligned hours and four coverage parts are required.");
		TemporalCcuWindow window = TemporalCcuCalculator.CalculateWithFacts(points,
			startUtc, startUtc.AddHours(1), asOfUtc, profile, out TemporalCcuIntegralFacts facts);
		return new(Version, profile, window, facts.WeightedPlayerSeconds, facts.CoveredTicks,
			facts.PartCoveredTicks, facts.LeadingGapTicks, facts.TrailingGapTicks,
			facts.MinimumObservedCcu, facts.HasConflict, facts.HasInvalid, facts.HasOverflow);
	}

	/// <summary>Merge 6, 12 or 24 aligned hourly buckets, not arbitrary sliding windows.</summary>
	public static HistoricalCcuRollup MergeHours(IReadOnlyList<HistoricalCcuRollup> hours)
	{
		ArgumentNullException.ThrowIfNull(hours);
		if (hours.Count is not (6 or 12 or 24))
			throw new ArgumentException("Six, twelve or twenty-four hours are required.", nameof(hours));
		HistoricalCcuRollup firstHour = hours[0];
		DateTime start = firstHour.Window.StartUtc;
		DateTime end = start.AddHours(hours.Count);
		long duration = (end - start).Ticks;
		TemporalCadenceProfile profile = firstHour.Profile;
		DateTime asOf = firstHour.Window.AsOfUtc;
		if (start.Kind != DateTimeKind.Utc || start.Ticks % duration != 0 || profile.CoverageParts != 4)
			throw new ArgumentException("The rollup must start on its UTC calendar boundary.", nameof(hours));
		TemporalCcuCalculator.Validate(start, end, asOf, profile);

		long covered = 0, leading = 0, trailing = 0, longest = 0;
		var parts = new long[4];
		decimal area = 0;
		decimal? peak = null, minimum = null;
		DateTime? first = null, last = null;
		int count = 0;
		bool conflict = false, invalid = false, overflow = false;
		for (int i = 0; i < hours.Count; i++)
		{
			HistoricalCcuRollup h = hours[i];
			TemporalCcuWindow w = h.Window;
			if (h.RollupVersion != Version || h.Profile != profile || w.PolicyVersion != TemporalCcuCalculator.Version
				|| w.AsOfUtc != asOf || w.StartUtc != start.AddHours(i) || w.EndUtc != start.AddHours(i + 1)
				|| h.PartCoveredTicks.Count != 4)
				throw new ArgumentException("Buckets must be contiguous and use the same policy and as-of.", nameof(hours));
			covered += h.CoveredTicks;
			for (int part = 0; part < 4; part++)
				parts[(i * 4 + part) / hours.Count] += h.PartCoveredTicks[part];
			longest = Math.Max(longest, Math.Max(trailing + h.LeadingGapTicks,
				(long)(w.LongestGapSeconds * TimeSpan.TicksPerSecond)));
			if (first is null) leading += h.LeadingGapTicks;
			if (h.CoveredTicks > 0)
			{
				first ??= w.FirstObservedAtUtc;
				// One carry-in observation can contribute to both adjacent hours.
				count += w.SampleCount - (last is not null && last == w.FirstObservedAtUtc ? 1 : 0);
				last = w.LastObservedAtUtc;
				trailing = h.TrailingGapTicks;
			}
			else trailing += TimeSpan.TicksPerHour;
			if (w.PeakObservedCcu is decimal p) peak = peak is null ? p : Math.Max(peak.Value, p);
			if (h.MinimumObservedCcu is decimal m) minimum = minimum is null ? m : Math.Min(minimum.Value, m);
			conflict |= h.HasConflict;
			invalid |= h.HasInvalid;
			overflow |= h.HasOverflow || h.WeightedPlayerSeconds is null;
			if (!overflow)
			{
				try { area += h.WeightedPlayerSeconds!.Value; }
				catch (OverflowException) { overflow = true; }
			}
		}
		decimal coverage = (decimal)covered / duration;
		decimal[] partCoverage = parts.Select(p => (decimal)p / (duration / 4)).ToArray();
		string? reason = overflow ? "numeric_out_of_range" : conflict ? "conflicting_observations"
			: invalid ? "invalid_observation" : covered == 0 ? "no_coverage"
			: last is not null && end - last.Value > profile.MaximumCarry ? "latest_stale"
			: coverage < profile.MinimumCoverage ? "insufficient_coverage"
			: partCoverage.Any(p => p < profile.MinimumPartCoverage) ? "insufficient_part_coverage" : null;
		decimal coveredSeconds = (decimal)covered / TimeSpan.TicksPerSecond;
		decimal? mean = covered == 0 || overflow ? null : area / coveredSeconds;
		var window = new TemporalCcuWindow(TemporalCcuCalculator.Version, profile.Name, start, end, asOf,
			profile.MaximumCarry, coveredSeconds, coverage, count, (decimal)longest / TimeSpan.TicksPerSecond,
			first, last, mean, reason is null ? mean : null, peak, Array.AsReadOnly(partCoverage),
			reason is null ? "complete" : covered == 0 ? "insufficient" : "partial", reason);
		return new(Version, profile, window, overflow ? null : area, covered, Array.AsReadOnly(parts),
			leading, trailing, minimum, conflict, invalid, overflow);
	}
}

public sealed record HistoricalCcuRollup(string RollupVersion, TemporalCadenceProfile Profile,
	TemporalCcuWindow Window, decimal? WeightedPlayerSeconds, long CoveredTicks,
	IReadOnlyList<long> PartCoveredTicks, long LeadingGapTicks, long TrailingGapTicks,
	decimal? MinimumObservedCcu, bool HasConflict, bool HasInvalid, bool HasOverflow);
