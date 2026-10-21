using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application;
using Roblox.Trends.Application.Dashboard;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Monitoring;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.Persistence.Entities;

namespace Roblox.Trends.Infrastructure.Persistence;

public sealed class PostgresDashboardHistory(TrendsDbContext db, IDiscoveryCatalog catalog,
	ICandidateMonitoringReader monitoring, TimeProvider clock) : IDashboardHistory
{
	public async Task<DashboardCaptureResult> CaptureCurrentDayAsync(CancellationToken cancellationToken)
	{
		DateTime started = clock.GetUtcNow().UtcDateTime;
		DateTime day = started.Date;
		if (started.TimeOfDay < DashboardHistoryPolicy.EarliestCaptureTime)
		{
			return new("not_captured", day, "before_capture_time");
		}
		await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
		await using (var command = await PostgresCommands.CreateAsync(db,
			"SELECT pg_advisory_xact_lock(846184, @day)", cancellationToken, ("day", DateOnly.FromDateTime(day).DayNumber)))
		{
			await command.ExecuteNonQueryAsync(cancellationToken);
		}
		started = clock.GetUtcNow().UtcDateTime;
		if (started.Date != day || started.TimeOfDay < DashboardHistoryPolicy.EarliestCaptureTime)
		{
			return new("not_captured", day, "capture_window_changed");
		}
		if (await db.DashboardCaptures.IgnoreQueryFilters().AnyAsync(row => row.DayUtc == day
			&& row.PolicyVersion == DashboardHistoryPolicy.Version, cancellationToken))
		{
			return new("already_captured", day);
		}

		// These readers share the scoped DbContext. Sequential awaits also preserve each actual clock.
		var counts = await catalog.CountAsync(started.AddDays(-7), started, cancellationToken);
		DateTime countsReadAt = clock.GetUtcNow().UtcDateTime;
		var qualification = await monitoring.GetRetainedQualificationAsync(cancellationToken);
		var status = await monitoring.GetStatusAsync(false, cancellationToken);
		DateTime completed = clock.GetUtcNow().UtcDateTime;
		DashboardKpiValueDto[] values =
		[
			new("retained_games", counts.RetainedCandidates, "count", "live_retained_discovery_origins_only",
				"retained-discovery-counts-v1", countsReadAt, ["retained_observed_sources_only", "read_completion_clock"], counts.RetainedCandidates),
			new("newly_seen_7d", counts.NewlySeenWithinRetainedEvidence, "count", "rolling_7d_retained_origin_first_seen",
				"retained-discovery-counts-v1", countsReadAt, ["earliest_unexpired_origin_not_lifetime_first_seen", "read_completion_clock"],
				counts.RetainedCandidates, WindowStartUtc: counts.FromUtc, WindowEndUtc: counts.UntilUtc),
			new("qualified_rising", qualification.FreshQualifiedRising, "count", qualification.Scope,
				qualification.PolicyVersion, qualification.AsOfUtc, [qualification.CountMeaning, qualification.Coverage],
				qualification.RetainedCandidates, qualification.UnknownOrStale),
			new("active_monitoring", status.ActiveGames, "count", "retained_candidates_active_mode_only",
				status.PolicyVersion, status.CheckedAtUtc, ["excludes_reserve_probe_and_charts_owned"], status.EligibleGames)
		];
		var capture = new DashboardCaptureDto(day, started, completed, DashboardHistoryPolicy.Version, values);
		if (DashboardHistoryPolicy.IsValidCapture(capture) == false)
		{
			return new("not_captured", day, "invalid_capture_or_clock_changed");
		}
		string json = JsonSerializer.Serialize(capture);
		if (Encoding.UTF8.GetByteCount(json) > DashboardHistoryPolicy.MaximumCaptureBytes)
		{
			return new("not_captured", day, "capture_capacity_exceeded");
		}
		db.DashboardCaptures.Add(new()
		{
			DayUtc = day, PolicyVersion = capture.PolicyVersion, StartedAtUtc = started, CompletedAtUtc = completed,
			ContentJson = json, PersistedAtUtc = completed, ExpiresAtUtc = completed.AddDays(45)
		});
		await db.SaveChangesAsync(cancellationToken);
		await transaction.CommitAsync(cancellationToken);
		return new("captured", day);
	}

	public async Task<BackendResult<DashboardHistoryDto>> ReadAsync(int historyDays, CancellationToken cancellationToken)
	{
		if (DashboardHistoryPolicy.IsValidHistoryDays(historyDays) == false)
		{
			return BackendResult<DashboardHistoryDto>.Invalid("invalid_dashboard_history_days");
		}
		DateTime now = clock.GetUtcNow().UtcDateTime;
		DateTime firstWithBaseline = now.Date.AddDays(-historyDays);
		// DISTINCT ON selects the newest policy capture per day before the bounded page.
		// Keep retention explicit here: no GroupBy.First projection/client materialization fallback.
		var rows = await db.DashboardCaptures.FromSqlInterpolated($"""
			SELECT DISTINCT ON (day_utc) * FROM dashboard_captures
			WHERE day_utc >= {firstWithBaseline} AND day_utc <= {now.Date}
			    AND completed_at_utc <= {now} AND persisted_at_utc <= {now} AND expires_at_utc > {now}
			ORDER BY day_utc, persisted_at_utc DESC, policy_version DESC
			""").IgnoreQueryFilters().AsNoTracking()
			.OrderBy(row => row.DayUtc).Take(historyDays + 1).ToArrayAsync(cancellationToken);
		try
		{
			var captures = rows.Select(row => JsonSerializer.Deserialize<DashboardCaptureDto>(row.ContentJson)
				?? throw new JsonException("Missing dashboard capture.")).ToArray();
			if (rows.Where((row, index) => row.DayUtc != captures[index].DayUtc
				|| row.PolicyVersion != captures[index].PolicyVersion).Any())
			{
				return BackendResult<DashboardHistoryDto>.Unavailable("dashboard_history_payload_invalid");
			}
			return BackendResult<DashboardHistoryDto>.Success(DashboardHistoryPolicy.Build(historyDays, now, captures));
		}
		catch (Exception exception) when (exception is JsonException or ArgumentException)
		{
			return BackendResult<DashboardHistoryDto>.Unavailable("dashboard_history_payload_invalid");
		}
	}
}
