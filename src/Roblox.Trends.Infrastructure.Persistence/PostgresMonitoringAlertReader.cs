using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Roblox.Trends.Application.Monitoring;

namespace Roblox.Trends.Infrastructure.Persistence;

/// <summary>Read-only, bounded local alert ledger. A stale or missing evaluation
/// is reported as unknown, never as a healthy system.</summary>
public sealed class PostgresMonitoringAlertReader(TrendsDbContext db, TimeProvider clock)
    : IMonitoringAlertReader
{
    public async Task<MonitoringAlertsPage> ReadAsync(MonitoringAlertsQuery query,
        CancellationToken cancellationToken)
    {
        Validate(query);
        DateTime now = clock.GetUtcNow().UtcDateTime;
        Cursor? cursor = DecodeCursor(query);
        var items = new List<MonitoringAlertItem>(query.Limit + 1);
        await using (var command = await PostgresCommands.CreateAsync(db, """
            SELECT incident_id,alert_key,rule_code,policy_version,severity,state,reason_code,
                evidence_kind,job_id,job_type,source_id,opened_at_utc,
                last_confirmed_at_utc,last_evaluated_at_utc,resolved_at_utc,
                resolution_code,expires_at_utc,worker_instance_id,worker_role
            FROM monitoring_alert_incidents
            WHERE expires_at_utc > @now
              AND (@state = 'all' OR state = @state)
              AND (@severity::text IS NULL OR severity = @severity)
              AND (@rule::text IS NULL OR rule_code = @rule)
              AND (@source::text IS NULL OR source_id = @source)
              AND (@role::text IS NULL OR worker_role = @role)
              AND (@worker::uuid IS NULL OR worker_instance_id = @worker)
              AND (@after::timestamptz IS NULL OR opened_at_utc < @after
                   OR (opened_at_utc = @after AND incident_id < @cursor_id))
            ORDER BY opened_at_utc DESC,incident_id DESC LIMIT @limit
            """, cancellationToken, ("now", now), ("state", query.Status),
            ("severity", query.Severity), ("rule", query.RuleCode), ("source", query.SourceId),
            ("role", query.WorkerRole), ("worker", query.WorkerInstanceId),
            ("after", cursor?.AtUtc), ("cursor_id", cursor?.IncidentId ?? Guid.Empty),
            ("limit", query.Limit + 1)))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                items.Add(ReadItem(reader));
            }
        }

        bool hasNext = items.Count > query.Limit;
        if (hasNext) items.RemoveAt(items.Count - 1);
        string? next = hasNext ? EncodeCursor(query, items[^1]) : null;
        DateTime? lastEvaluation = null;
        await using (var command = await PostgresCommands.CreateAsync(db, """
            SELECT MAX(evaluated_at_utc)
            FROM monitoring_alert_evaluations WHERE expires_at_utc > @now
              AND policy_version = @policy
            """, cancellationToken, ("now", now), ("policy", MonitoringAlertPolicy.Version)))
        {
            object? value = await command.ExecuteScalarAsync(cancellationToken);
            if (value is DateTime date) lastEvaluation = date;
        }

        return new MonitoringAlertsPage(now, "retained_job_and_worker_heartbeat_facts_only",
            MonitoringAlertPolicy.Version, lastEvaluation,
            lastEvaluation is null ? "never_evaluated" : "last_known_evaluation",
            MonitoringAlertPolicy.UnsupportedEvidence, items, next);
    }

    public async Task<MonitoringAlertDetail?> ReadDetailAsync(Guid incidentId,
        CancellationToken cancellationToken)
    {
        if (incidentId == Guid.Empty) throw new ArgumentException("Incident ID must be nonempty.");
        DateTime now = clock.GetUtcNow().UtcDateTime;
        MonitoringAlertItem? incident = null;
        await using (var command = await PostgresCommands.CreateAsync(db, """
            SELECT incident_id,alert_key,rule_code,policy_version,severity,state,reason_code,
                evidence_kind,job_id,job_type,source_id,opened_at_utc,
                last_confirmed_at_utc,last_evaluated_at_utc,resolved_at_utc,
                resolution_code,expires_at_utc,worker_instance_id,worker_role
            FROM monitoring_alert_incidents
            WHERE incident_id=@id AND expires_at_utc > @now
            """, cancellationToken, ("id", incidentId), ("now", now)))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (await reader.ReadAsync(cancellationToken)) incident = ReadItem(reader);
        }
        if (incident is null) return null;

        var transitions = new List<MonitoringAlertTransition>();
        await using (var command = await PostgresCommands.CreateAsync(db, """
            SELECT transition_id,kind,reason_code,recorded_at_utc
            FROM monitoring_alert_transitions
            WHERE incident_id=@id AND expires_at_utc > @now
            ORDER BY recorded_at_utc,transition_id LIMIT 16
            """, cancellationToken, ("id", incidentId), ("now", now)))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                transitions.Add(new MonitoringAlertTransition(reader.GetGuid(0),
                    reader.GetString(1), reader.GetString(2), reader.GetDateTime(3)));
            }
        }
        return new MonitoringAlertDetail(incident, transitions);
    }

    private static MonitoringAlertItem ReadItem(System.Data.Common.DbDataReader reader)
    {
        string rule = reader.GetString(2);
        string action = rule switch
        {
            "terminal_job_failure" => "inspect_failed_job_and_retry_policy",
            "expired_job_lease" => "inspect_expired_lease_and_recovery_queue",
            "supervised_worker_missing" => "inspect_supervisor_owned_child_exit",
            "measurement_due_missed" => "inspect_completed_job_and_persisted_ccu_visits",
            _ => "inspect_worker_instance_and_heartbeat_persistence"
        };
        return new MonitoringAlertItem(reader.GetGuid(0), reader.GetString(1), rule,
            reader.GetString(3), reader.GetString(4), reader.GetString(5),
            reader.GetString(6), reader.GetString(7),
            reader.IsDBNull(8) ? null : reader.GetGuid(8),
            reader.IsDBNull(9) ? null : reader.GetString(9),
            reader.IsDBNull(10) ? null : reader.GetString(10),
            reader.GetDateTime(11), reader.GetDateTime(12), reader.GetDateTime(13),
            reader.IsDBNull(14) ? null : reader.GetDateTime(14),
            reader.IsDBNull(15) ? null : reader.GetString(15),
            reader.GetDateTime(16), action,
            rule switch
            {
                "stale_worker_heartbeat" => "overdue_telemetry_not_proven_worker_failure",
                "supervised_worker_missing" => "active_owner_attested_child_exit_not_host_wide_health",
                "measurement_due_missed" => "completed_job_missing_required_observations",
                _ => "last_confirmed_retained_job_state_not_live_worker_health"
            },
            reader.IsDBNull(17) ? null : reader.GetGuid(17),
            reader.IsDBNull(18) ? null : reader.GetString(18));
    }

    private static void Validate(MonitoringAlertsQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.Status is not ("all" or "open" or "resolved") ||
            query.Severity is not (null or "warning" or "error") ||
            query.RuleCode is not (null or "terminal_job_failure" or "expired_job_lease" or "stale_worker_heartbeat" or
                "supervised_worker_missing" or "measurement_due_missed") ||
            query.Limit is < 1 or > 100 || !SafeSource(query.SourceId) ||
            query.WorkerRole is not (null or "collection" or "scheduler" or "cleanup" or "analysis" or "export") ||
            query.WorkerInstanceId == Guid.Empty ||
            query.Cursor?.Length > 512)
            throw new ArgumentException("Invalid alert filters or limit.", nameof(query));
    }

    private static bool SafeSource(string? value) => value is null ||
        (value.Length is > 0 and <= 128 &&
         value.All(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_' or '-' or '.'));

    private static string EncodeCursor(MonitoringAlertsQuery query, MonitoringAlertItem item)
    {
        string raw = string.Join('|', "v1", item.OpenedAtUtc.Ticks.ToString(CultureInfo.InvariantCulture),
            item.IncidentId.ToString("N"), Fingerprint(query));
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(raw))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private static Cursor? DecodeCursor(MonitoringAlertsQuery query)
    {
        if (query.Cursor is null) return null;
        try
        {
            string base64 = query.Cursor.Replace('-', '+').Replace('_', '/');
            if (base64.Length % 4 == 1) throw new FormatException();
            string[] parts = Encoding.UTF8.GetString(Convert.FromBase64String(
                base64.PadRight((base64.Length + 3) / 4 * 4, '='))).Split('|');
            if (parts.Length != 4 || parts[0] != "v1" || parts[3] != Fingerprint(query) ||
                !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out long ticks) ||
                !Guid.TryParseExact(parts[2], "N", out Guid id) || id == Guid.Empty)
                throw new FormatException();
            DateTime at = new(ticks, DateTimeKind.Utc);
            return new Cursor(at, id);
        }
        catch (Exception exception) when (exception is FormatException or OverflowException or ArgumentOutOfRangeException)
        {
            throw new ArgumentException("Invalid or mismatched alert cursor.", nameof(query), exception);
        }
    }

    private static string Fingerprint(MonitoringAlertsQuery query)
    {
        string canonical = string.Join('|', query.Status, query.Severity, query.RuleCode,
            query.SourceId, query.WorkerRole, query.WorkerInstanceId?.ToString("N"));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))[..24];
    }

    private sealed record Cursor(DateTime AtUtc, Guid IncidentId);
}
