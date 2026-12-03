using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application.Growth;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Monitoring;

namespace Roblox.Trends.Infrastructure.Persistence;

/// <summary>
/// A bounded, opt-in handoff from retained Discovery origins into ordinary collection jobs.
/// Charts continues to own its legacy follow-up. Source-neutral work is serialized in PG.
/// </summary>
public sealed class PostgresCandidateMonitoring(TrendsDbContext db, IJobQueue queue, TimeProvider clock,
    IObservationDeadlineStore deadlines, CandidateMonitoringLimits? limits = null)
    : ICandidateMonitoringScheduler, ICandidateMonitoringReader
{
    private const long SchedulerLockKey = 1800222026L;
    private const int HistoryDays = 15;
    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);
    private readonly CandidateMonitoringLimits _limits = ValidatedLimits(limits);

    public async Task<CandidateMonitoringOutcome> RunOnceAsync(CancellationToken cancellationToken)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await using (var acquire = await PostgresCommands.CreateAsync(db,
            "SELECT pg_try_advisory_xact_lock(@key)", cancellationToken, ("key", SchedulerLockKey)))
        {
            if (await acquire.ExecuteScalarAsync(cancellationToken) is not true)
                return new(0, 0, 0, 0, false);
        }

        var due = new List<CandidateDue>();
        await using (var command = await PostgresCommands.CreateAsync(db, """
            WITH live_candidates AS (
                SELECT universe_id, scan_trial_active FROM universe_candidate_eligibility
            )
            SELECT c.universe_id,
                EXISTS (
                    SELECT 1 FROM roblox_chart_tracking_snapshots charts
                    WHERE charts.universe_id = c.universe_id
                        AND charts.expires_at_utc > statement_timestamp()
                        AND (charts.last_top_seen_at_utc IS NOT NULL
                            OR charts.last_up_seen_at_utc IS NOT NULL)
                ) AS charts_owned,
                s.mode, s.mode_since_utc,
                s.next_due_at_utc, c.scan_trial_active
            FROM live_candidates c
            LEFT JOIN LATERAL (
                SELECT mode, mode_since_utc, next_due_at_utc
                FROM candidate_monitor_snapshots
                WHERE universe_id = c.universe_id AND expires_at_utc > statement_timestamp()
                ORDER BY persisted_at_utc DESC, id DESC LIMIT 1
            ) s ON true
            WHERE s.next_due_at_utc IS NULL OR s.next_due_at_utc <= @now
                OR (c.scan_trial_active IS TRUE AND s.mode = 'reserve')
            ORDER BY s.next_due_at_utc NULLS FIRST, c.universe_id
            LIMIT @limit
            """, cancellationToken, ("now", now),
            ("limit", _limits.MaximumCandidatesPerTick)))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
                due.Add(new CandidateDue(reader.GetInt64(0), reader.GetBoolean(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetDateTime(3),
                    !reader.IsDBNull(5) && reader.GetBoolean(5)));
        }

        if (due.Count == 0)
        {
            await transaction.CommitAsync(cancellationToken);
            return new(0, 0, 0, 0, true);
        }
        var records = new Dictionary<(long, string), List<GrowthPoint>>();
        await using (var command = await PostgresCommands.CreateAsync(db, """
            SELECT universe_id, metric_key, observed_at_utc, value
            FROM game_observations
            WHERE universe_id = ANY(@ids) AND source_id = 'roblox' AND entity_kind = 'game'
                AND ((metric_key = 'ccu' AND unit_scale = 'concurrent_players')
                    OR (metric_key = 'visits' AND unit_scale = 'count'))
                AND data_quality = 'observed' AND region IS NULL AND language IS NULL
                AND window_start_utc = observed_at_utc AND window_end_utc = observed_at_utc
                AND value >= 0 AND value = TRUNC(value)
                AND observed_at_utc <= @now AND observed_at_utc >= @since
                AND expires_at_utc > statement_timestamp()
            ORDER BY universe_id, metric_key, observed_at_utc
            """, cancellationToken, ("ids", due.Select(item => item.UniverseId).ToArray()),
            ("now", now), ("since", now.AddDays(-HistoryDays))))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var key = (reader.GetInt64(0), reader.GetString(1));
                if (!records.TryGetValue(key, out var list)) records[key] = list = [];
                list.Add(new GrowthPoint(reader.GetDateTime(2), reader.GetDecimal(3)));
            }
        }

        int scheduled = 0;
        int chartsOwned = 0;
        int deferred = 0;
        foreach (CandidateDue candidate in due)
        {
            IReadOnlyList<GrowthPoint> ccu = records.TryGetValue((candidate.UniverseId, "ccu"), out var c) ? c : [];
            IReadOnlyList<GrowthPoint> visits = records.TryGetValue((candidate.UniverseId, "visits"), out var v) ? v : [];
            GrowthQualification qualification = GameQualificationEvaluator.Evaluate(ccu, visits, now);
            CandidateObservationDecision decision = CandidateObservationPolicy.Decide(
                candidate.Mode, candidate.ModeSinceUtc, qualification, ccu, visits,
                candidate.ChartsOwned, now);
            if (candidate.ScanTrialActive && candidate.ChartsOwned == false)
            {
                decision = new("active", "universe_scan_trial_kept_active", CandidateObservationPolicy.ActiveInterval);
            }
            if (!candidate.ChartsOwned && scheduled >= _limits.MaximumJobsPerTick)
            {
                deferred++;
                continue; // Not acknowledged: remains due for next tick.
            }
            if (candidate.ChartsOwned) chartsOwned++;
            else
            {
                DateTime slot = SixHourSlot(now);
                Guid id = StableId($"{CandidateObservationPolicy.Version}:{candidate.UniverseId}:{slot:O}");
                await queue.EnqueueAsync(new JobRequest("collection",
                    JsonSerializer.Serialize(new CollectionJobPayload(candidate.UniverseId), s_json),
                    "roblox", JobId: id), cancellationToken);
                await deadlines.RecordScheduledAsync(id, candidate.UniverseId, "candidate", cancellationToken);
                scheduled++;
            }

            DateTime modeSince = candidate.Mode == decision.Mode && candidate.ModeSinceUtc.HasValue
                ? candidate.ModeSinceUtc.Value : now;
            await using var save = await PostgresCommands.CreateAsync(db, """
                INSERT INTO candidate_monitor_snapshots (
                    id, universe_id, mode, reason, qualification_status, qualification_policy_version,
                    mode_since_utc, persisted_at_utc, next_due_at_utc, expires_at_utc)
                VALUES (@id, @universe, @mode, @reason, @qualification, @policy,
                    @since, @now, @next, @expiry)
                """, cancellationToken, ("id", Guid.NewGuid()),
                ("universe", candidate.UniverseId), ("mode", decision.Mode),
                ("reason", decision.Reason), ("qualification", qualification.Status),
                ("policy", qualification.PolicyVersion), ("since", modeSince),
                ("now", now), ("next", now + decision.Interval),
                ("expiry", now.AddDays(45)));
            await save.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
        return new(due.Count, scheduled, deferred, chartsOwned, true);
    }

    public async Task<CandidateMonitoringStatus> GetStatusAsync(bool enabled, CancellationToken cancellationToken)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        await using var command = await PostgresCommands.CreateAsync(db, """
            WITH live AS (
                SELECT universe_id, scan_trial_active FROM universe_candidate_eligibility
            ), latest AS (
                SELECT DISTINCT ON (universe_id) universe_id, mode, next_due_at_utc
                FROM candidate_monitor_snapshots
                WHERE expires_at_utc > statement_timestamp()
                ORDER BY universe_id, persisted_at_utc DESC, id DESC
            )
            SELECT COUNT(*)::int, COUNT(*) FILTER (WHERE latest.mode = 'active' OR live.scan_trial_active IS TRUE)::int,
                COUNT(*) FILTER (WHERE latest.mode = 'reserve' AND live.scan_trial_active IS NOT TRUE)::int,
                COUNT(*) FILTER (WHERE latest.mode = 'probe' AND live.scan_trial_active IS NOT TRUE)::int,
                COUNT(*) FILTER (WHERE latest.mode = 'charts')::int,
                COUNT(*) FILTER (WHERE latest.next_due_at_utc IS NULL OR latest.next_due_at_utc <= @now
                    OR (live.scan_trial_active IS TRUE AND latest.mode = 'reserve'))::int,
                MIN(CASE WHEN live.scan_trial_active IS TRUE AND latest.mode = 'reserve'
                    THEN @now ELSE latest.next_due_at_utc END)
            FROM live LEFT JOIN latest ON live.universe_id = latest.universe_id
            """, cancellationToken, ("now", now));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        int eligible = reader.GetInt32(0);
        int active = reader.GetInt32(1);
        int reserve = reader.GetInt32(2);
        int probe = reader.GetInt32(3);
        int chartsOwned = reader.GetInt32(4);
        int due = reader.GetInt32(5);
        DateTime? next = reader.IsDBNull(6) ? null : reader.GetDateTime(6);
        return new(CandidateObservationPolicy.Version, now, eligible, active, reserve, probe, chartsOwned,
            due, Math.Max(0, due - _limits.MaximumJobsPerTick), next, enabled);
    }

    /// <summary>
    /// Bounded, set-based read: no on-demand recalculation of 50k histories. A recent
    /// persisted decision ALSO requires a recent successful metric observation; otherwise
    /// an enqueued or failed job cannot sustain a false `rising` classification.
    /// </summary>
    public async Task<RetainedQualificationSummary> GetRetainedQualificationAsync(CancellationToken cancellationToken)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        await using var command = await PostgresCommands.CreateAsync(db, """
            WITH live AS (
                SELECT universe_id, from_genre FROM universe_candidate_eligibility
            ), classified AS (
                SELECT live.universe_id, live.from_genre,
                    (snap.persisted_at_utc >= @fresh_after
                        AND snap.persisted_at_utc <= @now
                        AND snap.qualification_policy_version = @version
                        AND EXISTS (
                            SELECT 1 FROM game_observations obs
                            WHERE obs.universe_id = live.universe_id
                                AND obs.source_id = 'roblox' AND obs.entity_kind = 'game'
                                AND obs.metric_key IN ('ccu', 'visits')
                                AND obs.data_quality = 'observed'
                                AND obs.observed_at_utc >= @fresh_after
                                AND obs.observed_at_utc <= @now
                                AND obs.expires_at_utc > statement_timestamp()
                        )) AS fresh,
                    snap.qualification_status AS status
                FROM live LEFT JOIN LATERAL (
                    SELECT qualification_status, qualification_policy_version, persisted_at_utc
                    FROM candidate_monitor_snapshots
                    WHERE universe_id = live.universe_id
                        AND expires_at_utc > statement_timestamp()
                    ORDER BY persisted_at_utc DESC, id DESC LIMIT 1
                ) snap ON true
            )
            SELECT COUNT(*)::bigint,
                COUNT(*) FILTER (WHERE fresh IS TRUE AND status = 'rising')::bigint,
                COUNT(*) FILTER (WHERE fresh IS TRUE AND status IN ('stable_low','observed_not_rising'))::bigint,
                COUNT(*) FILTER (WHERE from_genre)::bigint
            FROM classified
            """, cancellationToken, ("fresh_after", now.AddHours(-GameGrowthPolicy.MaximumLatestAgeHours)),
            ("now", now), ("version", GameQualificationPolicy.Version));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        long total = reader.GetInt64(0);
        long rising = reader.GetInt64(1);
        long notRising = reader.GetInt64(2);
        long genres = reader.GetInt64(3);
        long unknown = total - rising - notRising;
        return new(now, GameQualificationPolicy.Version, total, rising, notRising,
            unknown, genres, unknown == 0 ? "complete" : "partial_unknown");
    }

    public async Task<CandidateGameMonitoringStatus> GetGameStatusAsync(long universeId,
        bool enabled, CancellationToken cancellationToken)
    {
        if (universeId <= 0) throw new ArgumentOutOfRangeException(nameof(universeId));
        DateTime now = clock.GetUtcNow().UtcDateTime;
        var sources = new List<string>();
        await using (var origins = await PostgresCommands.CreateAsync(db, """
            SELECT DISTINCT source_id FROM discovery_origins
            WHERE universe_id = @universe AND expires_at_utc > statement_timestamp()
                AND persisted_at_utc <= statement_timestamp()
            ORDER BY source_id
            """, cancellationToken, ("universe", universeId)))
        await using (var reader = await origins.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken)) sources.Add(reader.GetString(0));
        }
        string? mode = null;
        string? reason = null;
        string? status = null;
        string? version = null;
        DateTime? since = null;
        DateTime? due = null;
        await using (var snapshots = await PostgresCommands.CreateAsync(db, """
            SELECT mode, reason, qualification_status, qualification_policy_version,
                mode_since_utc, next_due_at_utc
            FROM candidate_monitor_snapshots
            WHERE universe_id = @universe AND expires_at_utc > statement_timestamp()
            ORDER BY persisted_at_utc DESC, id DESC LIMIT 1
            """, cancellationToken, ("universe", universeId)))
        await using (var reader = await snapshots.ExecuteReaderAsync(cancellationToken))
        {
            if (await reader.ReadAsync(cancellationToken))
            {
                mode = reader.GetString(0);
                reason = reader.GetString(1);
                status = reader.GetString(2);
                version = reader.GetString(3);
                since = reader.GetDateTime(4);
                due = reader.GetDateTime(5);
            }
        }
        await using var observations = await PostgresCommands.CreateAsync(db, """
            SELECT MAX(observed_at_utc) FROM game_observations
            WHERE universe_id = @universe AND source_id = 'roblox'
                AND entity_kind = 'game' AND data_quality = 'observed'
                AND metric_key IN ('ccu', 'visits') AND region IS NULL AND language IS NULL
                AND window_start_utc = observed_at_utc AND window_end_utc = observed_at_utc
                AND expires_at_utc > statement_timestamp()
                AND observed_at_utc <= @now
            """, cancellationToken, ("universe", universeId), ("now", now));
        DateTime? last = await observations.ExecuteScalarAsync(cancellationToken) is DateTime instant ? instant : null;
        bool eligible;
        bool campaignExcluded = false;
        await using (var campaign = await PostgresCommands.CreateAsync(db, """
            SELECT EXISTS (SELECT 1 FROM universe_candidate_eligibility WHERE universe_id = @universe),
                status, CASE WHEN status IN ('probation','growing')
                    AND first_observed_at_utc + INTERVAL '720 hours' <= statement_timestamp()
                    THEN 'trial_expired_pending_evaluation' ELSE reason END AS reason
            FROM (SELECT 1) singleton LEFT JOIN universe_scan_candidates ON universe_id = @universe
                AND expires_at_utc > statement_timestamp()
            """, cancellationToken, ("universe", universeId)))
        await using (var reader = await campaign.ExecuteReaderAsync(cancellationToken))
        {
            await reader.ReadAsync(cancellationToken);
            eligible = reader.GetBoolean(0);
            if (reader.IsDBNull(1) == false && sources.Contains("roblox_universe_scan") == false)
            {
                sources.Add("roblox_universe_scan");
                sources.Sort(StringComparer.Ordinal);
            }
            if (eligible == false && reader.IsDBNull(2) == false)
            {
                campaignExcluded = true;
                reason = reader.GetString(2);
                version = UniverseCandidatePolicy.Version;
            }
        }
        return new(universeId, now, eligible, sources, eligible ? mode : null,
            eligible || campaignExcluded ? reason : null, eligible ? status : null,
            eligible || campaignExcluded ? version : null,
            eligible ? since : null, eligible ? due : null, last, enabled);
    }

    private static CandidateMonitoringLimits ValidatedLimits(CandidateMonitoringLimits? limits)
    {
        CandidateMonitoringLimits configured = limits ?? CandidateMonitoringLimits.Default;
        configured.Validate();
        return configured;
    }

    private static DateTime DaySlot(DateTime instant) => DateTime.SpecifyKind(instant.Date, DateTimeKind.Utc);
    private static DateTime SixHourSlot(DateTime instant) => DaySlot(instant).AddHours(instant.Hour / 6 * 6);
    private static Guid StableId(string value) => new(SHA256.HashData(Encoding.UTF8.GetBytes(value)).AsSpan(0, 16));
    private sealed record CandidateDue(long UniverseId, bool ChartsOwned, string? Mode, DateTime? ModeSinceUtc,
        bool ScanTrialActive);
}
