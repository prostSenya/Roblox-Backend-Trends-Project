using Roblox.Trends.Contracts;
using Roblox.Trends.Domain.Analytics;

namespace Roblox.Trends.Infrastructure.Analysis;

public static class VisitsAccelerationBuilder
{
	public static VisitsAccelerationEvidenceDto Build(IReadOnlyList<ObservationDto> points, ObservationDto? current,
		ObservationDto? baseline, DateTime comparisonAtUtc, DateTime capturedAtUtc)
	{
		ArgumentNullException.ThrowIfNull(points);
		if (comparisonAtUtc.Kind != DateTimeKind.Utc || capturedAtUtc.Kind != DateTimeKind.Utc || comparisonAtUtc > capturedAtUtc)
		{
			return Missing("acceleration_comparison_time_invalid");
		}
		if (current is null)
		{
			return Missing("acceleration_current_missing");
		}
		if (!IsEligible(current, comparisonAtUtc, capturedAtUtc))
		{
			return Missing("acceleration_current_invalid");
		}
		if (comparisonAtUtc - current.ObservedAtUtc > AnalysisTemporalPolicy.MaximumCurrentAge)
		{
			return Missing("acceleration_current_stale");
		}
		if (baseline is null)
		{
			return Missing("acceleration_weekly_baseline_missing");
		}
		long requiredTicks = 2 * AnalysisTemporalPolicy.VisitsWindow.Ticks + AnalysisTemporalPolicy.BaselineTolerance.Ticks;
		if (current.ObservedAtUtc.Ticks < requiredTicks)
		{
			return Missing("acceleration_temporal_bounds_invalid");
		}
		DateTime weeklyTarget = current.ObservedAtUtc - AnalysisTemporalPolicy.VisitsWindow;
		if (!IsEligible(baseline, comparisonAtUtc, capturedAtUtc) || !SameScope(current, baseline)
			|| Math.Abs((baseline.ObservedAtUtc - weeklyTarget).Ticks) > AnalysisTemporalPolicy.BaselineTolerance.Ticks)
		{
			return Missing("acceleration_weekly_baseline_invalid");
		}
		DateTime previousTarget = current.ObservedAtUtc - AnalysisTemporalPolicy.VisitsWindow - AnalysisTemporalPolicy.VisitsWindow;
		ObservationDto[] history = points.Append(current).Append(baseline)
			.Where(point => IsEligible(point, comparisonAtUtc, capturedAtUtc) && SameScope(current, point)).ToArray();
		ObservationDto[] candidates = history.Where(point => point.ObservedAtUtc >= previousTarget - AnalysisTemporalPolicy.BaselineTolerance
			&& point.ObservedAtUtc <= previousTarget + AnalysisTemporalPolicy.BaselineTolerance).ToArray();
		if (candidates.Length == 0)
		{
			return Missing("acceleration_previous_baseline_missing");
		}
		DateTime nearest = candidates.OrderBy(point => Math.Abs((point.ObservedAtUtc - previousTarget).Ticks))
			.ThenBy(point => point.ObservedAtUtc).First().ObservedAtUtc;
		ObservationDto[] selected = candidates.Where(point => point.ObservedAtUtc == nearest).ToArray();
		if (selected.Select(point => point.Value).Distinct().Count() != 1)
		{
			return Missing("acceleration_conflicting_measurements");
		}
		ObservationDto previousBaseline = selected.OrderByDescending(point => point.CollectedAtUtc)
			.ThenBy(point => point.AdapterVersion, StringComparer.Ordinal).ThenBy(point => point.Provenance, StringComparer.Ordinal).First();
		decimal previousElapsed = (baseline.ObservedAtUtc - previousBaseline.ObservedAtUtc).Ticks / (decimal)TimeSpan.TicksPerSecond;
		decimal previousOffset = (previousBaseline.ObservedAtUtc - previousTarget).Ticks / (decimal)TimeSpan.TicksPerSecond;
		bool approximate = previousOffset != 0m || baseline.ObservedAtUtc != weeklyTarget;
		ObservationDto[] interval = history.Where(point => point.ObservedAtUtc >= previousBaseline.ObservedAtUtc
			&& point.ObservedAtUtc <= current.ObservedAtUtc).ToArray();
		if (string.IsNullOrWhiteSpace(current.AdapterVersion)
			|| interval.Any(point => string.IsNullOrWhiteSpace(point.AdapterVersion) || point.AdapterVersion != current.AdapterVersion))
		{
			return Unavailable("acceleration_incompatible_adapter_version");
		}
		decimal previousValue = previousBaseline.Value;
		foreach (var group in interval.GroupBy(point => point.ObservedAtUtc).OrderBy(group => group.Key))
		{
			decimal[] values = group.Select(point => point.Value).Distinct().ToArray();
			if (values.Length != 1)
			{
				return Unavailable("acceleration_conflicting_measurements");
			}
			if (values[0] < previousValue)
			{
				return Unavailable("acceleration_counter_decreased");
			}
			previousValue = values[0];
		}
		try
		{
			decimal previousDays = (baseline.ObservedAtUtc - previousBaseline.ObservedAtUtc).Ticks / (decimal)TimeSpan.TicksPerDay;
			decimal currentDays = (current.ObservedAtUtc - baseline.ObservedAtUtc).Ticks / (decimal)TimeSpan.TicksPerDay;
			decimal previousVelocity = (baseline.Value - previousBaseline.Value) / previousDays;
			decimal currentVelocity = (current.Value - baseline.Value) / currentDays;
			return new VisitsAccelerationEvidenceDto(previousBaseline, previousElapsed, previousOffset, previousVelocity,
				currentVelocity - previousVelocity, approximate, approximate ? ["acceleration_approximate_windows"] : []);
		}
		catch (OverflowException)
		{
			return Unavailable("acceleration_arithmetic_overflow");
		}

		VisitsAccelerationEvidenceDto Unavailable(string reason) => new(previousBaseline, previousElapsed, previousOffset,
			null, null, approximate, [reason]);
	}

	private static bool IsEligible(ObservationDto point, DateTime comparisonAtUtc, DateTime capturedAtUtc) => point.SourceId == "roblox"
		&& point.EntityKind == "game" && point.MetricKey == "visits" && point.UnitScale == "count" && point.DataQuality == "observed"
		&& point.Value >= 0m && decimal.Truncate(point.Value) == point.Value
		&& point.ObservedAtUtc.Kind == DateTimeKind.Utc && point.CollectedAtUtc.Kind == DateTimeKind.Utc
		&& point.WindowStartUtc.Kind == DateTimeKind.Utc && point.WindowEndUtc.Kind == DateTimeKind.Utc
		&& point.WindowStartUtc == point.ObservedAtUtc && point.WindowEndUtc == point.ObservedAtUtc
		&& point.ObservedAtUtc <= comparisonAtUtc && point.CollectedAtUtc >= point.ObservedAtUtc && point.CollectedAtUtc <= capturedAtUtc;

	private static bool SameScope(ObservationDto current, ObservationDto point) => point.ExternalEntityId == current.ExternalEntityId
		&& point.Region == current.Region && point.Language == current.Language;

	private static VisitsAccelerationEvidenceDto Missing(string reason) => new(null, null, null, null, null, null, [reason]);
}
