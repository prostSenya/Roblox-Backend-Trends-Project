using Roblox.Trends.Application.Persistence;

namespace Roblox.Trends.Infrastructure.Persistence;

public sealed class PostgresRetentionCleanup(TrendsDbContext db) : IRetentionCleanup
{
	private static readonly (string Table, string Key, string Extra)[] s_tables =
	[
		("universe_scan_candidates", "universe_id", ""),
        ("monitoring_supervisor_children", "child_instance_id", ""),
        ("monitoring_observation_deadlines", "job_id", ""),
        ("monitoring_worker_heartbeats", "instance_id", ""),
        ("monitoring_alert_transitions", "transition_id", ""),
        ("monitoring_alert_evaluations", "evaluation_id", ""),
        ("monitoring_alert_incidents", "incident_id", ""),
        ("monitoring_events", "event_id", ""),
		("trend_lifecycle_captures", "id", ""),
		("dashboard_captures", "day_utc, policy_version", ""),
        ("candidate_monitor_snapshots", "id", ""),
		("roblox_chart_tracking_snapshots", "id", ""),
		("discovery_route_budgets", "route_key", ""),
		("discovery_work_paths", "work_id", ""),
		("discovery_work_items", "work_id", ""),
		("discovery_work_plans", "plan_key", ""),
		("discovery_origins", "origin_key", ""),
		("discovery_catalog_imports", "run_id", ""),
		("discovery_candidates", "universe_id", ""),
		("roblox_discovery_runs", "id", ""),
		("search_imports", "id", ""),
		("snapshot_rows", "id", ""), ("export_jobs", "job_id", ""),
		("game_observations", "id", ""), ("external_observations", "id", ""),
		("classifications", "id", ""), ("notes", "id", ""), ("games", "universe_id", ""), ("external_entities", "id", ""),
		("analysis_snapshots", "snapshot_id", "AND NOT EXISTS (SELECT 1 FROM snapshot_rows c WHERE c.snapshot_id = target.snapshot_id)"),
		("jobs", "job_id", "AND NOT EXISTS (SELECT 1 FROM export_jobs c WHERE c.job_id = target.job_id)")
	];

	public async Task<IReadOnlyDictionary<string, int>> DeleteExpiredAsync(int batchSize, CancellationToken cancellationToken)
	{
		if (batchSize is < 1 or > 10000)
		{
			throw new ArgumentOutOfRangeException(nameof(batchSize));
		}
		var result = new Dictionary<string, int>();
		foreach (var (table, key, extra) in s_tables)
		{
			// Identifiers and predicates come only from this closed, internal table list.
			await using var command = await PostgresCommands.CreateAsync(db, $"""
				WITH expired AS (
				    SELECT ctid FROM {table} target WHERE expires_at_utc <= statement_timestamp() {extra}
				    ORDER BY expires_at_utc, {key} FOR UPDATE SKIP LOCKED LIMIT @limit
				)
				DELETE FROM {table} target USING expired WHERE target.ctid = expired.ctid
				""", cancellationToken, ("limit", batchSize));
			result[table] = await command.ExecuteNonQueryAsync(cancellationToken);
		}
		return result;
	}
}

