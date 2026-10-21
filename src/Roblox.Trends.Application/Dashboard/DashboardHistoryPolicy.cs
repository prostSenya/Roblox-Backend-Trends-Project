using Roblox.Trends.Contracts;

namespace Roblox.Trends.Application.Dashboard;

/// <summary>Observed daily counts; never a reconstruction of past catalog membership.</summary>
public static class DashboardHistoryPolicy
{
	public const string Version = "dashboard-kpi-history-v1";
	public const int MaximumCaptureBytes = 32768;
	public static readonly TimeSpan EarliestCaptureTime = TimeSpan.FromMinutes(5);
	public static IReadOnlyList<string> Keys { get; } = Array.AsReadOnly(new[]
	{
		"retained_games", "newly_seen_7d", "qualified_rising", "active_monitoring"
	});

	public static bool IsValidHistoryDays(int historyDays) => historyDays is 7 or 14 or 30;

	public static bool IsValidCapture(DashboardCaptureDto capture) =>
		capture.DayUtc.Kind == DateTimeKind.Utc && capture.DayUtc == capture.DayUtc.Date
		&& capture.StartedAtUtc.Kind == DateTimeKind.Utc && capture.CompletedAtUtc.Kind == DateTimeKind.Utc
		&& capture.StartedAtUtc >= capture.DayUtc + EarliestCaptureTime
		&& capture.CompletedAtUtc >= capture.StartedAtUtc && capture.CompletedAtUtc < capture.DayUtc.AddDays(1)
		&& string.IsNullOrWhiteSpace(capture.PolicyVersion) == false && capture.PolicyVersion.Length <= 128
		&& capture.Values is not null && capture.Values.Count == Keys.Count
		&& capture.Values.All(value => value is not null) && capture.Values.Select(value => value.Key).Distinct().Count() == Keys.Count
		&& capture.Values.All(value => Keys.Contains(value.Key) && value.Value is not < 0
			&& value.Denominator is not < 0 && value.UnknownOrStale is not < 0
			&& (value.Value is null || value.Denominator is null || value.Value <= value.Denominator)
			&& (value.UnknownOrStale is null || value.Denominator is null || value.UnknownOrStale <= value.Denominator)
			&& value.Unit == "count" && string.IsNullOrWhiteSpace(value.Scope) == false && value.Scope.Length <= 128
			&& string.IsNullOrWhiteSpace(value.PolicyVersion) == false && value.PolicyVersion.Length <= 128
			&& value.AsOfUtc.Kind == DateTimeKind.Utc && value.AsOfUtc >= capture.StartedAtUtc
			&& value.AsOfUtc <= capture.CompletedAtUtc && value.Reasons is not null && value.Reasons.Count <= 16
			&& ((value.WindowStartUtc is null && value.WindowEndUtc is null)
				|| (value.WindowStartUtc?.Kind == DateTimeKind.Utc && value.WindowEndUtc?.Kind == DateTimeKind.Utc
					&& value.WindowStartUtc < value.WindowEndUtc && value.WindowEndUtc <= value.AsOfUtc))
			&& value.Reasons.All(reason => reason is { Length: > 0 and <= 256 }));

	public static DashboardHistoryDto Build(int historyDays, DateTime nowUtc, IReadOnlyList<DashboardCaptureDto> captures)
	{
		if (IsValidHistoryDays(historyDays) == false || nowUtc.Kind != DateTimeKind.Utc)
		{
			throw new ArgumentException("Use 7, 14 or 30 history days and a UTC clock.");
		}
		DateTime today = nowUtc.Date;
		DateTime firstDay = today.AddDays(1 - historyDays);
		if (captures.Count > historyDays + 1 || captures.Any(capture => IsValidCapture(capture) == false
			|| capture.DayUtc < firstDay.AddDays(-1) || capture.DayUtc > today || capture.CompletedAtUtc > nowUtc)
			|| captures.Select(capture => capture.DayUtc).Distinct().Count() != captures.Count)
		{
			throw new ArgumentException("History requires at most one bounded valid capture per UTC day.", nameof(captures));
		}
		var byDay = captures.ToDictionary(capture => capture.DayUtc);
		List<DashboardHistoryDayDto> days = [];
		for (DateTime day = firstDay; day <= today; day = day.AddDays(1))
		{
			byDay.TryGetValue(day, out var current);
			byDay.TryGetValue(day.AddDays(-1), out var previous);
			days.Add(new(day, current is null ? "not_captured" : "captured", current,
				Keys.Select(key => Change(key, current, previous)).ToArray()));
		}
		return new(Version, nowUtc, historyDays, days,
			["immutable_daily_counts_not_backfilled", "retained_catalog_not_roblox_population",
				"reads_have_separate_as_of_clocks", "capture_changes_are_not_live_kpi_changes",
				"no_cross_metric_normalization", "history_limited_to_45_day_retention"]);
	}

	private static DashboardKpiChangeDto Change(string key, DashboardCaptureDto? current, DashboardCaptureDto? previous)
	{
		if (current is null || previous is null)
		{
			return new(key, null, null, previous?.DayUtc,
				[current is null ? "current_day_not_captured" : "previous_day_not_captured"]);
		}
		var currentValue = current.Values.Single(value => value.Key == key);
		var previousValue = previous.Values.Single(value => value.Key == key);
		if (current.PolicyVersion != previous.PolicyVersion || currentValue.PolicyVersion != previousValue.PolicyVersion
			|| currentValue.Scope != previousValue.Scope || currentValue.Unit != previousValue.Unit)
		{
			return new(key, null, null, previous.DayUtc, ["scope_or_policy_changed"]);
		}
		if (currentValue.Value is null || previousValue.Value is null)
		{
			return new(key, null, null, previous.DayUtc, ["value_unknown"]);
		}
		decimal difference = (decimal)currentValue.Value.Value - previousValue.Value.Value;
		return new(key, difference, previousValue.Value == 0 ? null : 100m * difference / previousValue.Value.Value,
			previous.DayUtc, previousValue.Value == 0 ? ["zero_baseline"] : []);
	}
}
