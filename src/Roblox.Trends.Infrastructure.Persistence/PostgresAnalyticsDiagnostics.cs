using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application.Growth;

namespace Roblox.Trends.Infrastructure.Persistence;

public sealed record DiagnosticObservation(Guid Id, long UniverseId, DateTime ObservedAtUtc,
    string MetricKey, decimal Value, string UnitScale, string DataQuality, DateTime PersistedAtUtc,
    string AdapterVersion);
public sealed record DiagnosticMetric(long UniverseId, string MetricKey, int Count,
    DateTime? FirstObservedAtUtc, DateTime? LastObservedAtUtc, decimal? AgeSeconds,
    decimal? MedianIntervalSeconds, decimal? P95IntervalSeconds, decimal? MaximumIntervalSeconds,
    int Gaps, decimal Coverage);
public sealed record DiagnosticQualification(long UniverseId, DateTime? SnapshotAtUtc,
    DateTime? ExpiresAtUtc, string? PolicyVersion, string? StoredStatus, string? StoredReason,
    string? Mode, bool FreshObservationPresent, string CatalogStatus, string DiagnosticReason,
    bool SnapshotAfterAsOfUtc);
public sealed record AnalyticsDiagnosticsReport(string Version, DateTime StartUtc, DateTime AsOfUtc,
    decimal ExpectedCadenceSeconds, IReadOnlyList<DiagnosticMetric> Metrics,
    IReadOnlyList<DiagnosticQualification> Qualifications, IReadOnlyList<DiagnosticObservation> Observations,
    JsonElement OperationalSummary, JsonElement ObservationReadPlan);

/// <summary>Operator-only bounded read; no registration in API or worker composition.</summary>
public sealed class PostgresAnalyticsDiagnostics(TrendsDbContext db)
{
    public const int MaximumRows = 50000;

    public async Task<AnalyticsDiagnosticsReport> ReadAsync(long[] universeIds, DateTime startUtc,
        DateTime asOfUtc, TimeSpan expectedCadence, CancellationToken cancellationToken)
    {
        if (universeIds.Length is < 1 or > 10 || universeIds.Any(id => id <= 0)
            || universeIds.Distinct().Count() != universeIds.Length)
            throw new ArgumentException("Specify 1..10 distinct positive Universe IDs.", nameof(universeIds));
        if (startUtc.Kind != DateTimeKind.Utc || asOfUtc.Kind != DateTimeKind.Utc
            || startUtc >= asOfUtc || asOfUtc - startUtc > TimeSpan.FromDays(14)
            || asOfUtc > db.RetentionNowUtc || expectedCadence <= TimeSpan.Zero)
            throw new ArgumentException("Use UTC bounds, at most 14 days, no future as-of and positive cadence.");
        if (db.Database.CurrentTransaction is not null)
            throw new InvalidOperationException("Diagnostics requires its own read-only transaction.");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        await db.Database.ExecuteSqlRawAsync(
            "SET TRANSACTION READ ONLY; SET LOCAL statement_timeout = '10s'; SET LOCAL lock_timeout = '1s'; SET LOCAL jit = off;",
            cancellationToken);
        var rows = new List<DiagnosticObservation>();
        JsonElement readPlan;
        await using (var command = await PostgresCommands.CreateAsync(db, """
            SELECT id, universe_id, observed_at_utc, metric_key, value, unit_scale,
                data_quality, persisted_at_utc, adapter_version
            FROM game_observations
            WHERE universe_id = ANY(@ids) AND observed_at_utc >= @start AND observed_at_utc <= @as_of
                AND source_id='roblox' AND entity_kind='game' AND data_quality='observed'
                AND ((metric_key='ccu' AND unit_scale='concurrent_players') OR (metric_key='visits' AND unit_scale='count'))
                AND region IS NULL AND language IS NULL AND window_start_utc=observed_at_utc
                AND window_end_utc=observed_at_utc AND value >= 0 AND value=TRUNC(value)
                AND persisted_at_utc <= @as_of AND expires_at_utc > statement_timestamp()
            ORDER BY universe_id, metric_key, observed_at_utc, id LIMIT @limit
            """, cancellationToken, ("ids", universeIds), ("start", startUtc), ("as_of", asOfUtc), ("limit", MaximumRows + 1)))
        {
            command.CommandTimeout = 10;
            string selectSql = command.CommandText;
            command.CommandText = "EXPLAIN (FORMAT JSON) " + selectSql;
            using (var plan = JsonDocument.Parse((string)(await command.ExecuteScalarAsync(cancellationToken))!))
                readPlan = plan.RootElement.Clone();
            command.CommandText = selectSql;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                rows.Add(new(reader.GetGuid(0), reader.GetInt64(1), reader.GetDateTime(2), reader.GetString(3),
                    reader.GetDecimal(4), reader.GetString(5), reader.GetString(6), reader.GetDateTime(7), reader.GetString(8)));
        }
        if (rows.Count > MaximumRows)
            throw new InvalidOperationException("Diagnostic capacity exceeded; reduce IDs or period. No partial export produced.");
        var qualifications = new List<DiagnosticQualification>();
        await using (var command = await PostgresCommands.CreateAsync(db, """
            SELECT selected.universe_id, s.persisted_at_utc, s.expires_at_utc,
                s.qualification_policy_version, s.qualification_status, s.reason, s.mode,
                EXISTS (SELECT 1 FROM game_observations o WHERE o.universe_id=selected.universe_id
                    AND o.source_id='roblox' AND o.entity_kind='game' AND o.metric_key IN ('ccu','visits')
                    AND o.data_quality='observed' AND o.expires_at_utc > statement_timestamp()
                    AND o.observed_at_utc BETWEEN @fresh AND @as_of)
            FROM unnest(@ids) selected(universe_id)
            LEFT JOIN LATERAL (SELECT * FROM candidate_monitor_snapshots m
                WHERE m.universe_id=selected.universe_id AND m.expires_at_utc > statement_timestamp()
                ORDER BY m.persisted_at_utc DESC, m.id DESC LIMIT 1) s ON true
            ORDER BY selected.universe_id
            """, cancellationToken, ("ids", universeIds), ("fresh", asOfUtc.AddHours(-GameGrowthPolicy.MaximumLatestAgeHours)), ("as_of", asOfUtc)))
        {
            command.CommandTimeout = 10;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                DateTime? at = reader.IsDBNull(1) ? null : reader.GetDateTime(1);
                string? version = reader.IsDBNull(3) ? null : reader.GetString(3);
                string? status = reader.IsDBNull(4) ? null : reader.GetString(4);
                bool fresh = reader.GetBoolean(7);
                string reason = at is null ? "missing_retained_snapshot"
                    : at < asOfUtc.AddHours(-GameGrowthPolicy.MaximumLatestAgeHours) ? "stale_snapshot"
                    : version != GameQualificationPolicy.Version ? "version_mismatch"
                    : !fresh ? "no_fresh_observation"
                    : status == "undetermined" ? "stored_undetermined" : "current";
                qualifications.Add(new(reader.GetInt64(0), at, reader.IsDBNull(2) ? null : reader.GetDateTime(2),
                    version, status, reader.IsDBNull(5) ? null : reader.GetString(5),
                    reader.IsDBNull(6) ? null : reader.GetString(6), fresh,
                    reason is "current" or "stored_undetermined" ? status! : "undetermined", reason, at > asOfUtc));
            }
        }
        var metrics = universeIds.SelectMany(id => new[] { "ccu", "visits" }.Select(metric =>
            Summarize(id, metric, rows, startUtc, asOfUtc, expectedCadence))).ToArray();
        JsonElement operational;
        await using (var command = await PostgresCommands.CreateAsync(db, """
            SELECT jsonb_build_object(
                'scope','jobs_in_requested_period_and_selected_game_metadata; table_stats_are_estimates',
                'jobs',COALESCE((SELECT jsonb_agg(to_jsonb(q)) FROM (
                    SELECT job_type,status,error_code,count(*) AS count,min(available_at_utc) AS oldest_available_at_utc
                    FROM jobs WHERE expires_at_utc > statement_timestamp()
                        AND persisted_at_utc BETWEEN @start AND @as_of
                    GROUP BY job_type,status,error_code) q),'[]'::jsonb),
                'selectedMetadata',COALESCE((SELECT jsonb_agg(to_jsonb(g)) FROM (
                    SELECT universe_id,name,creator_id IS NOT NULL AS has_creator_id,metadata_observed_at_utc
                    FROM games WHERE universe_id=ANY(@ids) AND expires_at_utc > statement_timestamp()) g),'[]'::jsonb),
                'selectedLabels',COALESCE((SELECT jsonb_agg(to_jsonb(c)) FROM (
                    SELECT label_type,count(*) AS accepted_current_count FROM classifications
                    WHERE target_kind='game' AND target_id=ANY(@targets)
                        AND status='accepted' AND evidence_current AND label_type IN ('mechanic','theme')
                        AND expires_at_utc > statement_timestamp() GROUP BY label_type) c),'[]'::jsonb),
                'tableStats',COALESCE((SELECT jsonb_agg(to_jsonb(t)) FROM (
                    SELECT relname,n_live_tup,n_dead_tup,last_autovacuum,last_autoanalyze,
                        pg_table_size(relid) AS table_bytes,pg_indexes_size(relid) AS index_bytes
                    FROM pg_stat_user_tables WHERE relname IN
                        ('game_observations','candidate_monitor_snapshots','jobs','games','classifications')) t),'[]'::jsonb),
                'historyIndexes',COALESCE((SELECT jsonb_agg(indexdef) FROM pg_indexes
                    WHERE schemaname=current_schema() AND tablename='game_observations'),'[]'::jsonb))::text
            """, cancellationToken, ("ids", universeIds),
            ("targets", universeIds.Select(id => id.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray()),
            ("start", startUtc), ("as_of", asOfUtc)))
        {
            command.CommandTimeout = 10;
            string json = (string)(await command.ExecuteScalarAsync(cancellationToken))!;
            using var document = JsonDocument.Parse(json);
            operational = document.RootElement.Clone();
        }
        await transaction.CommitAsync(cancellationToken);
        return new("analytics-diagnostics-v1", startUtc, asOfUtc, (decimal)expectedCadence.TotalSeconds,
            metrics, qualifications, rows, operational, readPlan);
    }

    public static DiagnosticMetric Summarize(long id, string metric, IEnumerable<DiagnosticObservation> observations,
        DateTime start, DateTime end, TimeSpan cadence)
    {
        var times = observations.Where(row => row.UniverseId == id && row.MetricKey == metric)
            .Select(row => row.ObservedAtUtc).Distinct().Order().ToArray();
        decimal[] intervals = times.Zip(times.Skip(1), (a, b) => (decimal)(b - a).TotalSeconds).Order().ToArray();
        decimal? Percentile(decimal p) => intervals.Length == 0 ? null : intervals[(int)Math.Ceiling(p * intervals.Length) - 1];
        decimal? median = intervals.Length == 0 ? null
            : (intervals[(intervals.Length - 1) / 2] + intervals[intervals.Length / 2]) / 2;
        // Cadence slots measure sampling coverage, not a CCU time-weighted average.
        int slots = times.Where(at => at < end).Select(at => (long)((at - start).Ticks / cadence.Ticks)).Distinct().Count();
        decimal totalSlots = (decimal)Math.Ceiling((end - start).TotalSeconds / cadence.TotalSeconds);
        return new(id, metric, times.Length, times.Length == 0 ? null : times[0], times.Length == 0 ? null : times[^1],
            times.Length == 0 ? null : (decimal)(end - times[^1]).TotalSeconds,
            median, Percentile(.95m), intervals.Length == 0 ? null : intervals[^1],
            times.Length == 0 ? 1 : intervals.Count(value => value > (decimal)cadence.TotalSeconds)
                + (times[0] - start > cadence ? 1 : 0) + (end - times[^1] > cadence ? 1 : 0),
            totalSlots == 0 ? 0 : slots / totalSlots);
    }
}
