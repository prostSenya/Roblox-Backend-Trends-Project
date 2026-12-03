using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Roblox.Trends.Application.Growth;
using Roblox.Trends.Application.Monitoring;

namespace Roblox.Trends.Infrastructure.Persistence;

/// <summary>
/// Retained database diagnostics. Never performs provider requests, claims, lease renewal,
/// re-scheduling, or calls to process APIs. No attempt is made to infer worker liveness
/// from queue status or a scheduler configuration flag.
/// </summary>
public sealed class PostgresMonitoringDiagnosticsReader(TrendsDbContext db, TimeProvider clock,
    MonitoringExpectedWorkersPolicy expectedWorkers)
    : IMonitoringDiagnosticsReader
{
    private const string PhaseSql = """
        CASE
            WHEN status = 'completed' THEN 'completed'
            WHEN status = 'failed' THEN 'failed'
            WHEN status = 'running' AND lease_until_utc > @now THEN 'running'
            WHEN status = 'running' THEN 'unknown'
            WHEN status = 'queued' AND available_at_utc <= @now THEN 'queued'
            WHEN status = 'queued' AND attempt_count > 0 THEN 'retry_wait'
            WHEN status = 'queued' THEN 'deferred'
            ELSE 'unknown'
        END
        """;
    private const string QuerySql = """
        FROM jobs j
        WHERE j.expires_at_utc > @now
          AND j.persisted_at_utc >= @from AND j.persisted_at_utc < @to
          AND (@source::text IS NULL OR j.source_id = @source)
          AND (@type::text IS NULL OR j.job_type = @type)
        """;

    public async Task<MonitoringJobsPage> ReadJobsAsync(MonitoringJobsQuery query,
        CancellationToken cancellationToken)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        ValidateJobsQuery(query, now);
        CursorData? cursor = DecodeCursor(query);
        var items = new List<MonitoringJobItem>();
        string phaseExpression = PhaseSql;
        string sql = $"""
            WITH eligible AS (
                SELECT j.*, {phaseExpression} AS phase
                {QuerySql}
            )
            SELECT job_id, job_type, source_id, status, phase, priority, attempt_count,
                max_attempts, persisted_at_utc, available_at_utc, started_at_utc,
                finished_at_utc, lease_until_utc, result_id, error_code, expires_at_utc
            FROM eligible
            WHERE (@phase::text IS NULL OR phase = @phase)
              AND (@cursor_time::timestamptz IS NULL
                   OR persisted_at_utc < @cursor_time
                   OR (persisted_at_utc = @cursor_time AND job_id < @cursor_id))
            ORDER BY persisted_at_utc DESC, job_id DESC
            LIMIT @limit
            """;
        await using var command = await PostgresCommands.CreateAsync(db, sql, cancellationToken,
            ("now", now), ("from", query.FromUtc), ("to", query.ToUtc),
            ("source", query.SourceId), ("type", query.JobType), ("phase", query.Phase),
            ("cursor_time", cursor?.AtUtc), ("cursor_id", cursor?.JobId ?? Guid.Empty),
            ("limit", query.Limit + 1));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            string status = reader.GetString(3);
            string phase = reader.GetString(4);
            int attempts = reader.GetInt32(6);
            DateTime available = reader.GetDateTime(9);
            DateTime? lease = reader.IsDBNull(12) ? null : reader.GetDateTime(12);
            string leaseState = status == "running"
                ? lease.HasValue && lease.Value > now ? "active" : "recovery_due"
                : "none";
            string phaseReason = phase switch
            {
                "retry_wait" => "retry_after_attempt",
                "deferred" => "future_availability_unattributed",
                "unknown" when leaseState == "recovery_due" => "lease_expired_recovery_unverified",
                "unknown" => "unrecognized_or_incomplete_state",
                _ => "retained_job_state"
            };
            items.Add(new MonitoringJobItem(reader.GetGuid(0), reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetString(2), status, phase,
                phaseReason, leaseState, reader.GetInt32(5), attempts, reader.GetInt32(7),
                reader.GetDateTime(8), available,
                reader.IsDBNull(10) ? null : reader.GetDateTime(10),
                reader.IsDBNull(11) ? null : reader.GetDateTime(11), lease,
                reader.IsDBNull(13) ? null : reader.GetGuid(13),
                reader.IsDBNull(14) ? null : reader.GetString(14), reader.GetDateTime(15)));
        }
        bool hasNext = items.Count > query.Limit;
        if (hasNext) items.RemoveAt(items.Count - 1);
        string? nextCursor = hasNext ? EncodeCursor(query, items[^1]) : null;
        return new(now, query, "current_retained_state", "retained_rows_only", items, nextCursor);
    }

    public async Task<MonitoringJobsSummary> ReadJobsSummaryAsync(MonitoringJobsQuery query,
        CancellationToken cancellationToken)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        ValidateJobsQuery(query, now);
        if (query.Cursor is not null) throw new ArgumentException("Summary does not accept a cursor.");
        string sql = $"""
            WITH eligible AS (
                SELECT j.*, {PhaseSql} AS phase
                {QuerySql}
            ), cohort AS (
                SELECT * FROM eligible WHERE (@phase::text IS NULL OR phase = @phase)
            )
            SELECT COUNT(*)::bigint,
                COUNT(*) FILTER (WHERE phase = 'queued')::bigint,
                COUNT(*) FILTER (WHERE phase = 'running')::bigint,
                COUNT(*) FILTER (WHERE phase = 'retry_wait')::bigint,
                COUNT(*) FILTER (WHERE phase = 'deferred')::bigint,
                COUNT(*) FILTER (WHERE phase = 'completed')::bigint,
                COUNT(*) FILTER (WHERE phase = 'failed')::bigint,
                COUNT(*) FILTER (WHERE phase = 'unknown')::bigint,
                COUNT(*) FILTER (WHERE status = 'running' AND
                    (lease_until_utc IS NULL OR lease_until_utc <= @now))::bigint,
                MIN(available_at_utc) FILTER (WHERE phase = 'queued'),
                MIN(available_at_utc) FILTER (WHERE phase IN ('deferred','retry_wait'))
            FROM cohort
            """;
        long[] counts = new long[9];
        DateTime? oldest = null;
        DateTime? nextAvailable = null;
        await using (var command = await PostgresCommands.CreateAsync(db, sql, cancellationToken,
            ("now", now), ("from", query.FromUtc), ("to", query.ToUtc),
            ("source", query.SourceId), ("type", query.JobType), ("phase", query.Phase)))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            await reader.ReadAsync(cancellationToken);
            for (int i = 0; i < counts.Length; i++) counts[i] = reader.GetInt64(i);
            oldest = reader.IsDBNull(9) ? null : reader.GetDateTime(9);
            nextAvailable = reader.IsDBNull(10) ? null : reader.GetDateTime(10);
        }
        // Finished-in-window throughput is deliberately a different cohort from created-in-window.
        await using var throughput = await PostgresCommands.CreateAsync(db, """
            SELECT COUNT(*) FILTER (WHERE status = 'completed')::bigint,
                COUNT(*) FILTER (WHERE status = 'failed')::bigint
            FROM jobs
            WHERE expires_at_utc > @now AND finished_at_utc >= @from
                AND finished_at_utc < @to AND status IN ('completed','failed')
                AND (@source::text IS NULL OR source_id = @source)
                AND (@type::text IS NULL OR job_type = @type)
            """, cancellationToken, ("now", now), ("from", query.FromUtc), ("to", query.ToUtc),
            ("source", query.SourceId), ("type", query.JobType));
        await using var result = await throughput.ExecuteReaderAsync(cancellationToken);
        await result.ReadAsync(cancellationToken);
        long completedInWindow = result.GetInt64(0);
        long failedInWindow = result.GetInt64(1);
        double hours = (query.ToUtc - query.FromUtc).TotalHours;
        return new(now, query, "current_retained_state", "job-phases-v1", "retained_rows_only",
            counts[0], counts[1], counts[2], counts[3], counts[4], counts[5], counts[6], counts[7],
            counts[8], oldest, oldest.HasValue ? Math.Max(0, (now - oldest.Value).TotalSeconds) : null,
            nextAvailable, completedInWindow, failedInWindow, "terminal_jobs_by_finished_at",
            completedInWindow / hours, failedInWindow / hours,
            null, "worker_liveness_and_effective_capacity_unverified");
    }

    public async Task<MonitoringCatalogCoverage> ReadCoverageAsync(string source,
        CancellationToken cancellationToken)
    {
        if (source is not ("all" or "roblox_charts" or "roblox_search" or "roblox_recommendations" or "roblox_developer" or "roblox_universe_scan"))
            throw new ArgumentException("Invalid source.", nameof(source));
        DateTime now = clock.GetUtcNow().UtcDateTime;
        DateTime freshAfter = now.AddHours(-GameGrowthPolicy.MaximumLatestAgeHours);
        const string sql = """
            WITH cohort AS (
                SELECT universe_id, COUNT(*) AS origins
                FROM discovery_origins
                WHERE expires_at_utc > @now AND persisted_at_utc <= @now
                    AND (@source = 'all' OR source_id = @source)
                GROUP BY universe_id
            ), evidence AS (
                SELECT c.universe_id, c.origins,
                    obs.ccu_last, obs.visits_last, obs.favorites_last,
                    snap.qualification_status, snap.qualification_policy_version,
                    snap.persisted_at_utc AS qualification_time
                FROM cohort c
                LEFT JOIN LATERAL (
                    SELECT MAX(observed_at_utc) FILTER (WHERE metric_key = 'ccu'
                            AND unit_scale = 'concurrent_players') AS ccu_last,
                        MAX(observed_at_utc) FILTER (WHERE metric_key = 'visits'
                            AND unit_scale = 'count') AS visits_last,
                        MAX(observed_at_utc) FILTER (WHERE metric_key = 'favorites'
                            AND unit_scale = 'count') AS favorites_last
                    FROM game_observations o
                    WHERE o.universe_id = c.universe_id AND o.source_id = 'roblox'
                        AND o.entity_kind = 'game' AND o.data_quality = 'observed'
                        AND o.region IS NULL AND o.language IS NULL
                        AND o.window_start_utc = o.observed_at_utc
                        AND o.window_end_utc = o.observed_at_utc
                        AND o.value >= 0 AND o.expires_at_utc > @now
                        AND o.observed_at_utc <= @now
                ) obs ON true
                LEFT JOIN LATERAL (
                    SELECT qualification_status, qualification_policy_version, persisted_at_utc
                    FROM candidate_monitor_snapshots s
                    WHERE s.universe_id = c.universe_id AND s.expires_at_utc > @now
                    ORDER BY s.persisted_at_utc DESC, s.id DESC LIMIT 1
                ) snap ON true
            )
            SELECT COUNT(*)::bigint,
                COUNT(*) FILTER (WHERE origins > 1)::bigint,
                COUNT(*) FILTER (WHERE COALESCE(ccu_last, visits_last, favorites_last) IS NOT NULL)::bigint,
                COUNT(*) FILTER (WHERE ccu_last IS NOT NULL)::bigint,
                COUNT(*) FILTER (WHERE ccu_last >= @fresh)::bigint,
                COUNT(*) FILTER (WHERE visits_last IS NOT NULL)::bigint,
                COUNT(*) FILTER (WHERE visits_last >= @fresh)::bigint,
                COUNT(*) FILTER (WHERE favorites_last IS NOT NULL)::bigint,
                COUNT(*) FILTER (WHERE favorites_last >= @fresh)::bigint,
                COUNT(*) FILTER (WHERE qualification_time >= @fresh AND
                    qualification_policy_version = @policy AND qualification_status = 'rising'
                    AND (ccu_last >= @fresh OR visits_last >= @fresh))::bigint,
                COUNT(*) FILTER (WHERE qualification_time >= @fresh AND
                    qualification_policy_version = @policy
                    AND qualification_status IN ('stable_low','observed_not_rising')
                    AND (ccu_last >= @fresh OR visits_last >= @fresh))::bigint
            FROM evidence
            """;
        await using var command = await PostgresCommands.CreateAsync(db, sql, cancellationToken,
            ("now", now), ("fresh", freshAfter), ("source", source),
            ("policy", GameQualificationPolicy.Version));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        long[] c = new long[11];
        for (int i = 0; i < c.Length; i++) c[i] = reader.GetInt64(i);
        return new(now, "distinct_live_discovery_universe_ids", source,
            "current_retained_state", "partial", c[0], c[1], c[2], c[0] - c[2],
            Metric("ccu", c[0], c[3], c[4]), Metric("visits", c[0], c[5], c[6]),
            Metric("favorites", c[0], c[7], c[8]), c[9], c[10], c[0] - c[9] - c[10],
            GameQualificationPolicy.Version, null,
            ["first_measurement_job_link_not_available", "window_sufficiency_not_calculated",
                "observations_retained_only", "scope_not_snapshot_pinned"]);
    }

    /// <summary>A snapshot of currently retained scheduling decisions and observations.
    /// Scheduling checkpoints are not measurement delivery deadlines.</summary>
    public async Task<MonitoringFreshnessPage> ReadObservationFreshnessAsync(
        MonitoringFreshnessQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.Mode is not (null or "active" or "reserve" or "probe" or "charts") ||
            query.Limit is < 1 or > 100 || query.AfterUniverseId is <= 0)
            throw new ArgumentException("Invalid freshness mode, limit or cursor.");
        DateTime now = clock.GetUtcNow().UtcDateTime;
        int freshHours = GameGrowthPolicy.MaximumLatestAgeHours;
        DateTime freshAfter = now.AddHours(-freshHours);
        var items = new List<MonitoringGameFreshness>();
        // Select current snapshot before applying a mode filter: otherwise a previous
        // active snapshot could resurface after the latest switch to reserve.
        await using var command = await PostgresCommands.CreateAsync(db, """
            WITH latest AS (
                SELECT DISTINCT ON (s.universe_id)
                    s.universe_id,s.mode,s.persisted_at_utc,s.next_due_at_utc,
                    s.qualification_policy_version
                FROM candidate_monitor_snapshots s
                WHERE s.expires_at_utc > @now AND s.persisted_at_utc <= @now
                    AND s.universe_id > @after
                ORDER BY s.universe_id,s.persisted_at_utc DESC,s.id DESC
            ), selected AS (
                SELECT * FROM latest
                WHERE (@mode::text IS NULL OR mode = @mode)
                ORDER BY universe_id LIMIT @limit
            )
            SELECT s.universe_id,s.mode,s.persisted_at_utc,s.next_due_at_utc,
                   s.qualification_policy_version,
                   obs.latest_ccu,obs.latest_visits,
                   deadline.job_id,deadline.due_at_utc,deadline.job_status,
                   deadline.has_ccu,deadline.has_visits
            FROM selected s
            LEFT JOIN LATERAL (
                SELECT MAX(observed_at_utc) FILTER (WHERE metric_key='ccu') AS latest_ccu,
                       MAX(observed_at_utc) FILTER (WHERE metric_key='visits') AS latest_visits
                FROM game_observations o
                WHERE o.universe_id=s.universe_id AND o.source_id='roblox'
                    AND o.entity_kind='game' AND o.metric_key IN ('ccu','visits')
                    AND o.data_quality='observed' AND o.region IS NULL AND o.language IS NULL
                    AND o.window_start_utc=o.observed_at_utc
                    AND o.window_end_utc=o.observed_at_utc
                    AND o.value >= 0 AND o.expires_at_utc > @now
                    AND o.observed_at_utc <= @now
            ) obs ON true
            LEFT JOIN LATERAL (
                SELECT d.job_id,d.due_at_utc,j.status AS job_status,
                  EXISTS(SELECT 1 FROM game_observations o WHERE
                      o.universe_id=d.universe_id AND o.source_id='roblox'
                      AND o.entity_kind='game' AND o.metric_key='ccu'
                      AND o.unit_scale='concurrent_players' AND o.data_quality='observed'
                      AND o.region IS NULL AND o.language IS NULL
                      AND o.window_start_utc=o.observed_at_utc
                      AND o.window_end_utc=o.observed_at_utc
                      AND o.observed_at_utc >= d.created_at_utc AND o.expires_at_utc > @now) AS has_ccu,
                  EXISTS(SELECT 1 FROM game_observations o WHERE
                      o.universe_id=d.universe_id AND o.source_id='roblox'
                      AND o.entity_kind='game' AND o.metric_key='visits'
                      AND o.unit_scale='count' AND o.data_quality='observed'
                      AND o.region IS NULL AND o.language IS NULL
                      AND o.window_start_utc=o.observed_at_utc
                      AND o.window_end_utc=o.observed_at_utc
                      AND o.observed_at_utc >= d.created_at_utc AND o.expires_at_utc > @now) AS has_visits
                FROM monitoring_observation_deadlines d
                LEFT JOIN jobs j ON j.job_id=d.job_id AND j.expires_at_utc > @now
                WHERE d.universe_id=s.universe_id AND d.expires_at_utc > @now
                ORDER BY d.created_at_utc DESC,d.job_id DESC LIMIT 1
            ) deadline ON true
            ORDER BY s.universe_id
            """, cancellationToken, ("now", now), ("after", query.AfterUniverseId ?? 0L),
            ("mode", query.Mode), ("limit", query.Limit + 1));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            DateTime? ccu = reader.IsDBNull(5) ? null : reader.GetDateTime(5);
            DateTime? visits = reader.IsDBNull(6) ? null : reader.GetDateTime(6);
            DateTime? last = ccu.HasValue && visits.HasValue
                ? (ccu > visits ? ccu : visits) : ccu ?? visits;
            var checkpoint = reader.GetDateTime(3);
            string observationState = last is null ? "no_retained_observation" :
                last >= freshAfter ? "recent_observation" : "old_retained_observation";
            string reason = last is null ? "no_metric_in_retained_window" :
                last >= freshAfter ? "metric_observed_within_growth_window" :
                "metric_age_exceeds_growth_window_not_a_collection_deadline";
            items.Add(new MonitoringGameFreshness(reader.GetInt64(0), reader.GetString(1),
                reader.GetDateTime(2), reader.GetString(4), checkpoint,
                checkpoint <= now ? "scheduler_checkpoint_passed_unverified" : "scheduled_checkpoint_in_future",
                ccu, visits, last, last.HasValue ? Math.Max(0, (now - last.Value).TotalHours) : null,
                observationState, reason)
            {
                LastScheduledJobId = reader.IsDBNull(7) ? null : reader.GetGuid(7),
                ObservationDeadlineUtc = reader.IsDBNull(8) ? null : reader.GetDateTime(8),
                BothMetricsPersistedForJob = reader.IsDBNull(7) ? null :
                    reader.GetBoolean(10) && reader.GetBoolean(11),
                ObservationDeadlineState = reader.IsDBNull(7) ? "no_explicit_job_obligation" :
                    reader.GetBoolean(10) && reader.GetBoolean(11) ? "both_metrics_persisted" :
                    reader.IsDBNull(9) ? "job_evidence_no_longer_retained" :
                    reader.GetString(9) == "failed" ? "job_failed_separate_alert" :
                    reader.GetString(9) == "completed"
                        ? (reader.GetDateTime(8) <= now ? "completed_job_missing_metrics_after_deadline"
                            : "completed_job_missing_metrics_before_deadline") :
                    reader.GetDateTime(8) > now ? "deadline_in_future" :
                    "deadline_passed_job_pending_unverified"
            });
        }
        bool hasNext = items.Count > query.Limit;
        if (hasNext) items.RemoveAt(items.Count - 1);
        return new MonitoringFreshnessPage(now, "partial", "retained-freshness-v2-observation-deadlines",
            "candidate_snapshot_next_due_is_scheduler_checkpoint_not_observation_deadline",
            freshHours,
            ["scheduler_enabled_and_effective_cadence_unverified",
             "no_guarantee_of_measurement_at_next_due", "historical_observations_retained_45_days",
             "no_provider_or_worker_outage_inferred_from_age",
             "observation_contracts_only_for_opted_in_new_scheduled_jobs"], items,
            hasNext ? items[^1].UniverseId : null);
    }

    public async Task<MonitoringRuntimeReport> ReadRuntimeAsync(CancellationToken cancellationToken)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        double thresholdSeconds = MonitoringAlertPolicy.WorkerHeartbeatStaleSeconds; // Task 50 and Task 56 agree
        var instances = new List<MonitoringRuntimeComponent>();
        await using (var command = await PostgresCommands.CreateAsync(db, """
            SELECT instance_id,role,source_id,started_at_utc,last_heartbeat_utc,
                   last_successful_cycle_utc,last_successful_work_utc,last_error_code,stopped_at_utc
            FROM monitoring_worker_heartbeats
            WHERE expires_at_utc > @now
            ORDER BY role,source_id NULLS FIRST,instance_id
            LIMIT 201
            """, cancellationToken, ("now", now)))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var last = reader.GetDateTime(4);
                var stoppedAt = reader.IsDBNull(8) ? (DateTime?)null : reader.GetDateTime(8);
                var elapsed = (now - last).TotalSeconds;
                // Clock discrepancies never produce negative ages or false stale conclusions.
                var future = elapsed < -10;
                var state = stoppedAt is not null ? "stopped" : future ? "unknown" :
                    elapsed > thresholdSeconds ? "stale" : "running";
                var lastError = reader.IsDBNull(7) ? null : reader.GetString(7);
                instances.Add(new MonitoringRuntimeComponent(reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2), null,
                    state, "durable_worker_heartbeat", state switch
                    {
                        "running" => "heartbeat_fresh_process_alive_not_work_proven",
                        "stale" => "heartbeat_overdue_process_state_unconfirmed",
                        "stopped" => "graceful_shutdown_recorded",
                        _ => "clock_skew_heartbeat_in_future"
                    }, last, reader.IsDBNull(6) ? null : reader.GetDateTime(6),
                    null, null)
                {
                    InstanceId = reader.GetGuid(0), StartedAtUtc = reader.GetDateTime(3),
                    StoppedAtUtc = stoppedAt,
                    LastSuccessfulCycleUtc = reader.IsDBNull(5) ? null : reader.GetDateTime(5),
                    HeartbeatAgeSeconds = future ? null : Math.Max(0, elapsed),
                    HeartbeatThresholdSeconds = thresholdSeconds,
                    Readiness = state != "running" ? "unknown" : lastError is null ? "heartbeat_only" : "degraded",
                    LastErrorCode = lastError
                });
            }
        }
        var overflow = instances.Count > 200;
        if (overflow) instances.RemoveAt(instances.Count - 1);

        // A separate opt-in .NET owner actively starts and polls the processes it owns.
        // It cannot attest external Go-launcher children or infer a missing process
        // after the owner's own heartbeat goes stale.
        int ownerAttestations = 0;
        await using (var command = await PostgresCommands.CreateAsync(db, """
            SELECT child_instance_id,role,source_id,last_owner_heartbeat_utc,
                   exited_at_utc,owner_stopped_at_utc
            FROM monitoring_supervisor_children
            WHERE expires_at_utc > @now
            ORDER BY last_owner_heartbeat_utc DESC,child_instance_id LIMIT 101
            """, cancellationToken, ("now", now)))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                ownerAttestations++;
                Guid childId = reader.GetGuid(0);
                string role = reader.GetString(1);
                string? source = reader.IsDBNull(2) ? null : reader.GetString(2);
                DateTime pulse = reader.GetDateTime(3);
                DateTime? exited = reader.IsDBNull(4) ? null : reader.GetDateTime(4);
                DateTime? stopped = reader.IsDBNull(5) ? null : reader.GetDateTime(5);
                bool ownerFresh = pulse <= now.AddSeconds(10) && pulse > now.AddSeconds(-90);
                string? processState = ownerFresh && stopped is null
                    ? exited.HasValue ? "missing" : "running" : null;
                int at = instances.FindIndex(x => x.InstanceId == childId);
                if (at >= 0)
                {
                    var previous = instances[at];
                    instances[at] = previous with
                    {
                        Expected = ownerFresh && stopped is null ? true : previous.Expected,
                        ProcessState = processState ?? previous.ProcessState,
                        EvidenceKind = processState is null ? previous.EvidenceKind : "active_process_owner_attestation",
                        StateReason = processState == "missing"
                            ? "owned_child_exited_owner_recently_attested"
                            : processState == "running" ? "owned_child_present_owner_recently_attested"
                            : previous.StateReason,
                        Readiness = processState == "running" && previous.ProcessState != "running"
                            ? "owner_process_check_worker_heartbeat_unverified" : previous.Readiness,
                        ExpectationReason = ownerFresh && stopped is null
                            ? "supervisor_started_and_owns_child" : previous.ExpectationReason
                    };
                }
                else if (ownerFresh && stopped is null)
                    instances.Add(new MonitoringRuntimeComponent(role, source, true,
                        processState!, "active_process_owner_attestation",
                        exited.HasValue ? "owned_child_exited_owner_recently_attested"
                            : "owned_child_process_exists_heartbeat_not_yet_verified",
                        null, null, null, null)
                    {
                        InstanceId = childId, ExpectationReason = "supervisor_started_and_owns_child",
                        Readiness = exited.HasValue ? "child_exited" : "owner_process_check_only"
                    });
            }
        }

        // Expiring operator configuration supplies expectations, but no host process
        // ownership. Matching a pulse proves only the recorded incarnation's heartbeat.
        int expiredDeclarations = 0;
        foreach (ExpectedWorkerDeclaration declaration in expectedWorkers.Declarations)
        {
            if (declaration.ExpiresAtUtc <= now)
            {
                expiredDeclarations++;
                continue;
            }
            var matching = instances.Where(x => x.Role == declaration.Role &&
                (declaration.SourceId is null || x.SourceId == declaration.SourceId)).ToArray();
            if (matching.Length > 0)
            {
                foreach (var instance in matching)
                {
                    int index = instances.IndexOf(instance);
                    instances[index] = instance with
                    {
                        Expected = true,
                        ExpectationReason = "operator_declared_owner_not_attested",
                        ExpectationExpiresAtUtc = declaration.ExpiresAtUtc
                    };
                }
            }
            else
            {
                instances.Add(new MonitoringRuntimeComponent(declaration.Role, declaration.SourceId,
                    true, "unknown", "operator_declaration_only",
                    "declared_expected_without_observed_heartbeat_owner_not_verified",
                    null, null, null, null)
                {
                    ExpectationReason = "operator_declared_owner_not_attested",
                    ExpectationExpiresAtUtc = declaration.ExpiresAtUtc
                });
            }
        }
        string[] roles = ["collection", "scheduler", "cleanup"];
        foreach (string role in roles)
            if (!instances.Any(x => x.Role == role))
                instances.Add(new MonitoringRuntimeComponent(role, null, null,
                    "unknown", "none", "no_retained_heartbeat_for_role_expected_unknown",
                    null, null, null, null));
        instances.Insert(0, new MonitoringRuntimeComponent("api", null, true,
            "running", "http_request", "request_handler_served_at_observed_time",
            null, null, null, null) { Readiness = "request_served" });
        var reasons = new List<string> { "host_owner_attestation_unavailable",
            "no_owner_host_scope", "last_observation_not_linked_to_worker" };
        if (expectedWorkers.Declarations.Count == 0) reasons.Add("expected_roles_not_configured");
        if (expiredDeclarations > 0) reasons.Add("expected_worker_declarations_expired");
        if (overflow) reasons.Add("instance_capacity_exceeded");
        if (ownerAttestations > 100) reasons.Add("supervisor_attestation_capacity_exceeded");
        if (ownerAttestations == 0) reasons.Add("no_attested_supervisor_process_set");
        if (instances.Count(x => x.Role == "scheduler" && x.ProcessState == "running") > 1)
            reasons.Add("multiple_live_scheduler_instances_expectation_unconfirmed");
        return new MonitoringRuntimeReport(now, "partial", "runtime-heartbeat-v2-operator-expectations",
            "server_configured_database", reasons, instances);
    }

    private static MonitoringMetricCoverage Metric(string metric, long total, long measured, long fresh) =>
        new(metric, measured, total - measured, fresh, measured - fresh,
            $"last_retained_observation_within_{GameGrowthPolicy.MaximumLatestAgeHours}h", measured);

    private static void ValidateJobsQuery(MonitoringJobsQuery q, DateTime now)
    {
        if (q.FromUtc.Kind != DateTimeKind.Utc || q.ToUtc.Kind != DateTimeKind.Utc
            || q.FromUtc >= q.ToUtc || q.ToUtc > now || q.FromUtc < now.AddDays(-45)
            || q.Limit is < 1 or > 200
            || q.SourceId?.Length > 128 || q.JobType?.Length > 128
            || q.Phase is not (null or "queued" or "running" or "retry_wait" or "deferred"
                or "completed" or "failed" or "unknown")
            || !SafeFilter(q.SourceId) || !SafeFilter(q.JobType))
            throw new ArgumentException("Invalid 45-day UTC jobs query or filters.");
    }

    private static bool SafeFilter(string? value) => value is null
        || (value.Length > 0 && value.All(c => char.IsLetterOrDigit(c) || c is '_' or '-' or '.'));

    private static string FilterFingerprint(MonitoringJobsQuery q)
    {
        string payload = $"v1|{q.FromUtc.Ticks}|{q.ToUtc.Ticks}|{q.SourceId}|{q.JobType}|{q.Phase}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
    }

    private static string EncodeCursor(MonitoringJobsQuery q, MonitoringJobItem item)
    {
        var data = new CursorData(FilterFingerprint(q), item.PersistedAtUtc, item.JobId);
        return Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(data))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private static CursorData? DecodeCursor(MonitoringJobsQuery q)
    {
        if (q.Cursor is null) return null;
        if (q.Cursor.Length is < 1 or > 512) throw new ArgumentException("Invalid cursor.");
        try
        {
            string base64 = q.Cursor.Replace('-', '+').Replace('_', '/');
            base64 = base64.PadRight((base64.Length + 3) / 4 * 4, '=');
            CursorData? data = JsonSerializer.Deserialize<CursorData>(Convert.FromBase64String(base64));
            if (data is null || data.Fingerprint != FilterFingerprint(q)
                || data.AtUtc.Kind != DateTimeKind.Utc || data.AtUtc < q.FromUtc
                || data.AtUtc >= q.ToUtc || data.JobId == Guid.Empty)
                throw new ArgumentException("Cursor does not match the selected query.");
            return data;
        }
        catch (Exception ex) when (ex is FormatException or JsonException or OverflowException)
        {
            throw new ArgumentException("Invalid cursor.", nameof(q), ex);
        }
    }

    private sealed record CursorData(string Fingerprint, DateTime AtUtc, Guid JobId);
}
