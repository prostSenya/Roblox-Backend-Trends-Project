namespace Roblox.Trends.Application.Monitoring;

/// <summary>
/// A bounded evaluation of retained job facts and worker-incarnation heartbeats.
/// A stale pulse never proves that a process is dead or that data collection is unhealthy.
/// </summary>
public interface IMonitoringAlertStore
{
    Task<MonitoringAlertEvaluation> EvaluateOnceAsync(CancellationToken cancellationToken);
}

public interface IMonitoringAlertReader
{
    Task<MonitoringAlertsPage> ReadAsync(MonitoringAlertsQuery query, CancellationToken cancellationToken);
    Task<MonitoringAlertDetail?> ReadDetailAsync(Guid incidentId, CancellationToken cancellationToken);
}

public sealed record MonitoringAlertEvaluation(DateTime EvaluatedAtUtc, string Status, string PolicyVersion,
    int Candidates, int Opened, int Confirmed, int Resolved, int Unverified,
    IReadOnlyList<string> UnsupportedEvidence, string? Reason);

/// <summary>Shared incident policy. The timeout agrees with Task 50 runtime reporting.
/// Future changes to the 20-second producer interval or grace require reviewing this policy.</summary>
public static class MonitoringAlertPolicy
{
    public const string Version = "monitoring-incidents-v3";
    public const int WorkerHeartbeatStaleSeconds = 90;
    public static readonly string[] UnsupportedEvidence =
    [
        "external_go_launcher_inventory_unavailable_without_opt_in_supervisor",
        "supervisor_runtime_not_verified",
        "measurement_deadlines_opt_in_only_on_new_chart_and_candidate_jobs",
        "no_alerts_for_queued_or_retrying_measurement_jobs",
        "shared_budget_cooldown_not_instrumented",
        "provider_health_unverified",
        "automatic_alert_evaluator_runtime_not_verified"
    ];
}
