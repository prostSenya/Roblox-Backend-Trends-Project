using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application.Monitoring;

namespace Roblox.Trends.Infrastructure.Persistence;

/// <summary>
/// Opt-in Task 56 evaluator over retained job states and per-instance worker heartbeats.
/// A stale heartbeat means overdue telemetry, NOT a confirmed process or provider outage.
/// Evidence rows must still exist to close incidents; missing evidence is not recovery.
/// </summary>
public sealed class PostgresMonitoringAlertStore(TrendsDbContext db, TimeProvider clock)
    : IMonitoringAlertStore
{
    private const int MaximumFacts = 3000;

    public async Task<MonitoringAlertEvaluation> EvaluateOnceAsync(CancellationToken cancellationToken)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        DateTime staleCutoff = now.AddSeconds(-MonitoringAlertPolicy.WorkerHeartbeatStaleSeconds);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        // Serialize all evaluators: heartbeat and job incidents share the same transaction.
        await using (var @lock = await PostgresCommands.CreateAsync(db,
            "SELECT pg_advisory_xact_lock(718552, 56)", cancellationToken))
        {
            await @lock.ExecuteScalarAsync(cancellationToken);
        }

        var candidates = new Dictionary<string, AlertEvidence>(StringComparer.Ordinal);
        const string readJobCandidates = """
            SELECT job_id,
                   CASE WHEN job_type ~ '^[a-zA-Z0-9_.-]{1,128}$'
                        THEN job_type ELSE 'unrecognized_job_type' END,
                   CASE WHEN source_id ~ '^[a-zA-Z0-9_.-]{1,128}$'
                        THEN source_id ELSE NULL END,
                   CASE WHEN status='failed' THEN 'terminal_job_failure'
                        ELSE 'expired_job_lease' END
            FROM jobs
            WHERE expires_at_utc > @now
              AND (status = 'failed' OR (status='running' AND lease_until_utc <= @now))
            ORDER BY persisted_at_utc DESC,job_id
            LIMIT @limit
            """;
        await using (var command = await PostgresCommands.CreateAsync(db, readJobCandidates,
            cancellationToken, ("now", now), ("limit", MaximumFacts + 1)))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                Guid jobId = reader.GetGuid(0);
                string rule = reader.GetString(3);
                var evidence = new AlertEvidence(rule + ":" + jobId.ToString("N"), rule,
                    "retained_job_state", jobId, reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2), null, null);
                candidates.Add(evidence.AlertKey, evidence);
            }
        }

        // A worker is eligible ONLY after it has emitted at least one retained pulse.
        // Do not infer missing roles or unobserved processes from an empty table.
        const string readStaleHeartbeats = """
            SELECT instance_id,role,source_id
            FROM monitoring_worker_heartbeats
            WHERE expires_at_utc > @now AND stopped_at_utc IS NULL
              AND last_heartbeat_utc <= @cutoff AND started_at_utc <= @cutoff
            ORDER BY last_heartbeat_utc DESC,instance_id
            LIMIT @limit
            """;
        await using (var command = await PostgresCommands.CreateAsync(db, readStaleHeartbeats,
            cancellationToken, ("now", now), ("cutoff", staleCutoff),
            ("limit", MaximumFacts + 1)))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                Guid workerId = reader.GetGuid(0);
                const string rule = "stale_worker_heartbeat";
                var evidence = new AlertEvidence(rule + ":" + workerId.ToString("N"), rule,
                    "retained_worker_heartbeat", null, null,
                    reader.IsDBNull(2) ? null : reader.GetString(2),
                    workerId, reader.GetString(1));
                candidates.Add(evidence.AlertKey, evidence);
            }
        }

        // Authoritative only for child processes actually started by this supervisor.
        // An old or graceful-stopped owner never proves a child is missing.
        const string ownerExits = """
            SELECT child_instance_id, role, source_id
            FROM monitoring_supervisor_children
            WHERE expires_at_utc > @now AND exited_at_utc IS NOT NULL
              AND owner_stopped_at_utc IS NULL
              AND last_owner_heartbeat_utc > @cutoff
              AND last_owner_heartbeat_utc <= @now + INTERVAL '10 seconds'
            ORDER BY last_owner_heartbeat_utc DESC,child_instance_id LIMIT @limit
            """;
        await using (var command = await PostgresCommands.CreateAsync(db, ownerExits,
            cancellationToken,("now",now),("cutoff",staleCutoff),("limit",MaximumFacts+1)))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                Guid child = reader.GetGuid(0);
                const string rule = "supervised_worker_missing";
                var evidence = new AlertEvidence(rule + ":" + child.ToString("N"), rule,
                    "supervisor_child_exit", null, null,
                    reader.IsDBNull(2) ? null : reader.GetString(2), child, reader.GetString(1));
                candidates.Add(evidence.AlertKey,evidence);
            }
        }

        // A job is an SLA candidate only after it COMPLETED. Queued/running/retrying,
        // quota backoff and terminal failures have independent semantics.
        const string deadlineCandidates = """
            SELECT d.job_id
            FROM monitoring_observation_deadlines d
            JOIN jobs j ON j.job_id=d.job_id AND j.expires_at_utc > @now
              AND j.status='completed' AND j.finished_at_utc >= d.created_at_utc
            WHERE d.expires_at_utc > @now AND d.due_at_utc < @now
              AND NOT (
                EXISTS (SELECT 1 FROM game_observations o WHERE
                  o.universe_id=d.universe_id AND o.source_id='roblox' AND o.entity_kind='game'
                  AND o.metric_key='ccu' AND o.unit_scale='concurrent_players'
                  AND o.data_quality='observed' AND o.region IS NULL AND o.language IS NULL
                  AND o.observed_at_utc >= d.created_at_utc AND o.observed_at_utc <= @now
                  AND o.expires_at_utc > @now AND o.window_start_utc=o.observed_at_utc
                  AND o.window_end_utc=o.observed_at_utc AND o.value >= 0)
                AND EXISTS (SELECT 1 FROM game_observations o WHERE
                  o.universe_id=d.universe_id AND o.source_id='roblox' AND o.entity_kind='game'
                  AND o.metric_key='visits' AND o.unit_scale='count'
                  AND o.data_quality='observed' AND o.region IS NULL AND o.language IS NULL
                  AND o.observed_at_utc >= d.created_at_utc AND o.observed_at_utc <= @now
                  AND o.expires_at_utc > @now AND o.window_start_utc=o.observed_at_utc
                  AND o.window_end_utc=o.observed_at_utc AND o.value >= 0)
              )
            ORDER BY d.due_at_utc,d.job_id LIMIT @limit
            """;
        await using (var command = await PostgresCommands.CreateAsync(db, deadlineCandidates,
            cancellationToken,("now",now),("limit",MaximumFacts+1)))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                Guid job = reader.GetGuid(0);
                const string rule = "measurement_due_missed";
                var evidence = new AlertEvidence(rule + ":" + job.ToString("N"),rule,
                    "completed_job_observation_deadline",job,"collection","roblox",null,null);
                candidates.Add(evidence.AlertKey,evidence);
            }
        }

        var openIncidents = new List<OpenIncident>();
        await using (var command = await PostgresCommands.CreateAsync(db, """
            SELECT i.incident_id,i.alert_key,i.rule_code,
                   j.status,j.lease_until_utc,
                   h.last_heartbeat_utc,h.stopped_at_utc,h.instance_id,
                   s.child_instance_id,s.owner_stopped_at_utc,
                   d.job_id,
                   CASE WHEN d.job_id IS NULL THEN NULL ELSE
                       EXISTS(SELECT 1 FROM game_observations o WHERE
                         o.universe_id=d.universe_id AND o.source_id='roblox' AND o.entity_kind='game'
                         AND o.metric_key='ccu' AND o.unit_scale='concurrent_players'
                         AND o.data_quality='observed' AND o.region IS NULL AND o.language IS NULL
                         AND o.observed_at_utc >= d.created_at_utc AND o.expires_at_utc > @now
                         AND o.window_start_utc=o.observed_at_utc AND o.window_end_utc=o.observed_at_utc)
                       AND EXISTS(SELECT 1 FROM game_observations o WHERE
                         o.universe_id=d.universe_id AND o.source_id='roblox' AND o.entity_kind='game'
                         AND o.metric_key='visits' AND o.unit_scale='count'
                         AND o.data_quality='observed' AND o.region IS NULL AND o.language IS NULL
                         AND o.observed_at_utc >= d.created_at_utc AND o.expires_at_utc > @now
                         AND o.window_start_utc=o.observed_at_utc AND o.window_end_utc=o.observed_at_utc)
                   END
            FROM monitoring_alert_incidents i
            LEFT JOIN jobs j ON j.job_id=i.job_id AND j.expires_at_utc > @now
            LEFT JOIN monitoring_worker_heartbeats h
                ON h.instance_id=i.worker_instance_id AND h.expires_at_utc > @now
            LEFT JOIN monitoring_supervisor_children s
                ON s.child_instance_id=i.worker_instance_id AND s.expires_at_utc > @now
            LEFT JOIN monitoring_observation_deadlines d
                ON d.job_id=i.job_id AND d.expires_at_utc > @now
            WHERE i.state='open' AND i.expires_at_utc > @now
            ORDER BY i.opened_at_utc,i.incident_id LIMIT @limit
            """, cancellationToken, ("now", now), ("limit", MaximumFacts + 1)))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                openIncidents.Add(new OpenIncident(reader.GetGuid(0), reader.GetString(1),
                    reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetString(3),
                    reader.IsDBNull(4) ? null : reader.GetDateTime(4),
                    reader.IsDBNull(5) ? null : reader.GetDateTime(5),
                    reader.IsDBNull(6) ? null : reader.GetDateTime(6),
                    !reader.IsDBNull(7),
                    !reader.IsDBNull(8), reader.IsDBNull(9) ? null : reader.GetDateTime(9),
                    !reader.IsDBNull(10),reader.IsDBNull(11) ? null : reader.GetBoolean(11)));
            }
        }

        // Incomplete scans never mutate incident state or imply that an issue resolved.
        if (candidates.Count > MaximumFacts || openIncidents.Count > MaximumFacts)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new MonitoringAlertEvaluation(now, "capacity_exceeded",
                MonitoringAlertPolicy.Version, candidates.Count, 0, 0, 0, 0,
                MonitoringAlertPolicy.UnsupportedEvidence,
                "candidate_or_open_incident_limit_exceeded_no_mutations");
        }

        var known = openIncidents.ToDictionary(incident => incident.AlertKey, StringComparer.Ordinal);
        int opened = 0;
        int confirmed = 0;
        int resolved = 0;
        int unverified = 0;

        foreach (AlertEvidence evidence in candidates.Values)
        {
            if (known.TryGetValue(evidence.AlertKey, out OpenIncident? current))
            {
                await using var command = await PostgresCommands.CreateAsync(db, """
                    UPDATE monitoring_alert_incidents
                       SET last_confirmed_at_utc=@now,last_evaluated_at_utc=@now
                     WHERE incident_id=@id AND state='open'
                    """, cancellationToken, ("now", now), ("id", current.IncidentId));
                await command.ExecuteNonQueryAsync(cancellationToken);
                confirmed++;
                continue;
            }

            Guid incidentId = Guid.NewGuid();
            string reason = evidence.RuleCode switch
            {
                "terminal_job_failure" => "terminal_job_failure_recorded",
                "expired_job_lease" => "job_lease_deadline_expired",
                "stale_worker_heartbeat" => "worker_heartbeat_overdue_90_seconds",
                "supervised_worker_missing" => "supervisor_attested_child_process_exit",
                _ => "completed_job_lacked_required_ccu_or_visits_at_deadline"
            };
            string severity = evidence.RuleCode is "terminal_job_failure" or "supervised_worker_missing"
                ? "error" : "warning";
            await using (var command = await PostgresCommands.CreateAsync(db, """
                INSERT INTO monitoring_alert_incidents
                    (incident_id,alert_key,rule_code,policy_version,job_id,job_type,source_id,
                     worker_instance_id,worker_role,
                     severity,state,reason_code,evidence_kind,opened_at_utc,
                     last_confirmed_at_utc,last_evaluated_at_utc,expires_at_utc)
                VALUES (@id,@key,@rule,@policy,@job,@type,@source,@worker,@role,
                        @severity,'open',@reason,@kind,@now,@now,@now,@expiry)
                """, cancellationToken,
                ("id", incidentId), ("key", evidence.AlertKey), ("rule", evidence.RuleCode),
                ("policy", MonitoringAlertPolicy.Version), ("job", evidence.JobId),
                ("type", evidence.JobType), ("source", evidence.SourceId),
                ("worker", evidence.WorkerInstanceId), ("role", evidence.WorkerRole),
                ("severity", severity), ("reason", reason), ("kind", evidence.EvidenceKind),
                ("now", now), ("expiry", now.AddDays(45))))
            {
                await command.ExecuteNonQueryAsync(cancellationToken);
            }
            await InsertTransitionAsync(incidentId, "opened", reason, now, cancellationToken);
            opened++;
        }

        foreach (OpenIncident incident in openIncidents)
        {
            if (candidates.ContainsKey(incident.AlertKey)) continue;

            string? resolution = ResolveReason(incident, now, staleCutoff);
            if (resolution is null)
            {
                unverified++;
                continue;
            }
            await using (var command = await PostgresCommands.CreateAsync(db, """
                UPDATE monitoring_alert_incidents
                   SET state='resolved',resolved_at_utc=@now,resolution_code=@resolution,
                       last_evaluated_at_utc=@now
                 WHERE incident_id=@id AND state='open'
                """, cancellationToken, ("now", now), ("resolution", resolution),
                ("id", incident.IncidentId)))
            {
                await command.ExecuteNonQueryAsync(cancellationToken);
            }
            await InsertTransitionAsync(incident.IncidentId, "resolved", resolution, now, cancellationToken);
            resolved++;
        }

        await using (var command = await PostgresCommands.CreateAsync(db, """
            INSERT INTO monitoring_alert_evaluations
              (evaluation_id,policy_version,evaluated_at_utc,expires_at_utc,
               candidates,opened,confirmed,resolved,unverified)
            VALUES (@id,@policy,@now,@expiry,@candidates,@opened,@confirmed,@resolved,@unknown)
            """, cancellationToken, ("id", Guid.NewGuid()),
            ("policy", MonitoringAlertPolicy.Version), ("now", now),
            ("expiry", now.AddDays(45)), ("candidates", candidates.Count),
            ("opened", opened), ("confirmed", confirmed), ("resolved", resolved),
            ("unknown", unverified)))
        {
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
        return new MonitoringAlertEvaluation(now, "completed", MonitoringAlertPolicy.Version,
            candidates.Count, opened, confirmed, resolved, unverified,
            MonitoringAlertPolicy.UnsupportedEvidence, null);
    }

    private async Task InsertTransitionAsync(Guid incidentId, string kind, string reason,
        DateTime now, CancellationToken cancellationToken)
    {
        await using var command = await PostgresCommands.CreateAsync(db, """
            INSERT INTO monitoring_alert_transitions
              (transition_id,incident_id,kind,reason_code,recorded_at_utc,expires_at_utc)
            SELECT @id,i.incident_id,@kind,@reason,@now,
                   LEAST(i.expires_at_utc,@now + INTERVAL '45 days')
              FROM monitoring_alert_incidents i WHERE i.incident_id=@incident
            """, cancellationToken, ("id", Guid.NewGuid()), ("incident", incidentId),
            ("kind", kind), ("reason", reason), ("now", now));
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
            throw new InvalidOperationException("Alert transition parent was not retained.");
    }

    private static string? ResolveReason(OpenIncident incident, DateTime now, DateTime staleCutoff)
    {
        if (incident.RuleCode == "supervised_worker_missing")
        {
            // An owner stopping is not recovery of the dead child.
            return incident.HasSupervisorEvidence && incident.OwnerStoppedAtUtc is not null
                ? "supervisor_scope_ended_not_worker_recovered" : null;
        }
        if (incident.RuleCode == "measurement_due_missed")
            return incident.HasDeadlineEvidence && incident.BothMeasurementsObserved == true
                ? "required_measurements_persisted_after_dispatch" : null;
        if (incident.RuleCode == "stale_worker_heartbeat")
        {
            if (!incident.HasWorkerEvidence) return null;
            if (incident.WorkerStoppedAtUtc is not null)
                return "same_worker_gracefully_stopped";
            return incident.LastHeartbeatUtc > staleCutoff
                ? "same_worker_heartbeat_resumed" : null;
        }
        if (incident.JobStatus is null) return null;
        if (incident.RuleCode == "terminal_job_failure")
            return incident.JobStatus == "failed" ? null : "same_job_terminal_state_changed";
        if (incident.RuleCode == "expired_job_lease")
        {
            if (incident.JobStatus != "running")
                return incident.JobStatus == "completed"
                    ? "same_job_completed_after_expired_lease" : "same_job_left_expired_lease";
            return incident.LeaseUntilUtc > now ? "same_job_lease_renewed" : null;
        }
        return null;
    }

    private sealed record AlertEvidence(string AlertKey, string RuleCode, string EvidenceKind,
        Guid? JobId, string? JobType, string? SourceId, Guid? WorkerInstanceId, string? WorkerRole);

    private sealed record OpenIncident(Guid IncidentId, string AlertKey, string RuleCode,
        string? JobStatus, DateTime? LeaseUntilUtc, DateTime? LastHeartbeatUtc,
        DateTime? WorkerStoppedAtUtc, bool HasWorkerEvidence,
        bool HasSupervisorEvidence, DateTime? OwnerStoppedAtUtc,
        bool HasDeadlineEvidence, bool? BothMeasurementsObserved);
}
