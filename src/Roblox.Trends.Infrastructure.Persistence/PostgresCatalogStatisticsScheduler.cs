using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Monitoring;

namespace Roblox.Trends.Infrastructure.Persistence;

/// <summary>Persisted, bounded statistics rounds; unfinished work survives scheduler restarts.</summary>
public sealed class PostgresCatalogStatisticsScheduler(TrendsDbContext db, IJobQueue queue, TimeProvider clock)
    : ICatalogStatisticsScheduler
{
    private const long LockKey = 1800232026L;
    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);

    public async Task<CatalogStatisticsOutcome> RunOnceAsync(bool chartsMeasurementsEnabled,
        bool candidateMonitoringEnabled, CancellationToken cancellationToken)
    {
        if (!chartsMeasurementsEnabled && !candidateMonitoringEnabled) return new(0, 0, true);
        DateTime now = clock.GetUtcNow().UtcDateTime;
        DateTime roundStart = new(now.Ticks / TimeSpan.FromMinutes(5).Ticks * TimeSpan.FromMinutes(5).Ticks, DateTimeKind.Utc);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await using (var acquire = await PostgresCommands.CreateAsync(db,
            "SELECT pg_try_advisory_xact_lock(@key)", cancellationToken, ("key", LockKey)))
        {
            if (await acquire.ExecuteScalarAsync(cancellationToken) is not true) return new(0, 0, false);
        }

        // Underestimated candidate counts can otherwise repeat bitmap history scans for thousands of games.
        // Keep the indexed latest-row plan and compilation policy local to this atomic scheduling transaction.
        await db.Database.ExecuteSqlRawAsync(
            "SET LOCAL enable_bitmapscan = off; SET LOCAL jit = off;", cancellationToken);

        var ids = new List<long>();
        await using (var command = await PostgresCommands.CreateAsync(db, """
            WITH live AS (
                SELECT universe_id, scan_trial_active FROM universe_candidate_eligibility
            ), pending AS (
                SELECT DISTINCT value::bigint AS universe_id
                FROM jobs CROSS JOIN LATERAL jsonb_array_elements_text(payload_json->'universeIds')
                WHERE job_type='catalog_statistics' AND source_id='roblox'
                  AND status IN ('queued','running') AND expires_at_utc > statement_timestamp()
            ), attempts AS (
                SELECT value::bigint AS universe_id, MAX(persisted_at_utc) AS last_attempt
                FROM jobs CROSS JOIN LATERAL jsonb_array_elements_text(payload_json->'universeIds')
                WHERE job_type='catalog_statistics' AND source_id='roblox'
                  AND persisted_at_utc >= @reserve_after AND expires_at_utc > statement_timestamp()
                GROUP BY value::bigint
            )
            SELECT live.universe_id
            FROM live
            LEFT JOIN LATERAL (
                SELECT CASE WHEN live.scan_trial_active IS TRUE THEN 'active' ELSE mode END AS mode
                FROM candidate_monitor_snapshots
                WHERE universe_id=live.universe_id AND persisted_at_utc <= @now
                  AND expires_at_utc > statement_timestamp()
                ORDER BY persisted_at_utc DESC, id DESC LIMIT 1
            ) candidate ON true
            LEFT JOIN LATERAL (
                SELECT observed_at_utc AS last_observed FROM game_observations
                WHERE universe_id=live.universe_id AND source_id='roblox' AND entity_kind='game'
                  AND metric_key='ccu' AND unit_scale='concurrent_players' AND data_quality='observed'
                  AND value >= 0 AND value = TRUNC(value)
                  AND region IS NULL AND language IS NULL AND observed_at_utc <= @now
                  AND window_start_utc=observed_at_utc AND window_end_utc=observed_at_utc
                  AND expires_at_utc > statement_timestamp()
                ORDER BY observed_at_utc DESC, id DESC LIMIT 1
            ) obs ON true
            LEFT JOIN attempts ON attempts.universe_id=live.universe_id
            WHERE NOT EXISTS (SELECT 1 FROM pending WHERE pending.universe_id=live.universe_id)
              AND (attempts.last_attempt IS NULL OR
                   (candidate.mode IS DISTINCT FROM 'reserve' AND attempts.last_attempt < @retry_after))
              AND (obs.last_observed IS NULL OR (candidate.mode='reserve' AND obs.last_observed <= @reserve_after)
                   OR (candidate.mode IS DISTINCT FROM 'reserve' AND obs.last_observed < @fresh_after))
              AND CASE WHEN EXISTS (
                  SELECT 1 FROM roblox_chart_tracking_snapshots charts
                  WHERE charts.universe_id=live.universe_id AND charts.expires_at_utc > statement_timestamp()
                    AND (charts.last_top_seen_at_utc IS NOT NULL OR charts.last_up_seen_at_utc IS NOT NULL)
              ) THEN @charts ELSE @candidates END
            ORDER BY obs.last_observed NULLS FIRST, live.universe_id
            LIMIT 5000
            """, cancellationToken, ("now", now), ("retry_after", roundStart),
            ("fresh_after", roundStart), ("reserve_after", now.AddHours(-24)),
            ("charts", chartsMeasurementsEnabled), ("candidates", candidateMonitoringEnabled)))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken)) ids.Add(reader.GetInt64(0));
        }

        int batches = 0;
        long slot = now.Ticks / TimeSpan.FromMinutes(5).Ticks;
        foreach (long[] batch in ids.Chunk(CatalogStatisticsJobPayload.MaximumBatchSize))
        {
            string payload = JsonSerializer.Serialize(new CatalogStatisticsJobPayload(batch), s_json);
            Guid id = new(SHA256.HashData(Encoding.UTF8.GetBytes($"catalog-statistics-v1:{slot}:{payload}"))[..16]);
            await queue.EnqueueAsync(new JobRequest(CatalogStatisticsJobPayload.JobType, payload,
                "roblox", Priority: 2, JobId: id), cancellationToken);
            batches++;
        }
        await transaction.CommitAsync(cancellationToken);
        return new(ids.Count, batches, true);
    }
}
