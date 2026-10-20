namespace Roblox.Trends.Application.Monitoring;

/// <summary>Read-only retained diagnostics. A profile is the server-configured database,
/// never an arbitrary profile or database selected by an HTTP caller.</summary>
public interface IMonitoringDiagnosticsReader
{
    Task<MonitoringJobsPage> ReadJobsAsync(MonitoringJobsQuery query, CancellationToken cancellationToken);
    Task<MonitoringJobsSummary> ReadJobsSummaryAsync(MonitoringJobsQuery query, CancellationToken cancellationToken);
    Task<MonitoringCatalogCoverage> ReadCoverageAsync(string source, CancellationToken cancellationToken);
    Task<MonitoringRuntimeReport> ReadRuntimeAsync(CancellationToken cancellationToken);
    Task<MonitoringFreshnessPage> ReadObservationFreshnessAsync(MonitoringFreshnessQuery query, CancellationToken cancellationToken);
}

public sealed record MonitoringJobsQuery(string? SourceId, string? JobType, string? Phase,
    DateTime FromUtc, DateTime ToUtc, int Limit = 50, string? Cursor = null);

public sealed record MonitoringJobItem(Guid JobId, string JobType, string? SourceId, string Status,
    string Phase, string PhaseReason, string LeaseState, int Priority, int AttemptCount,
    int MaxAttempts, DateTime PersistedAtUtc, DateTime AvailableAtUtc, DateTime? StartedAtUtc,
    DateTime? FinishedAtUtc, DateTime? LeaseExpiresAtUtc, Guid? ResultId, string? ErrorCode,
    DateTime ExpiresAtUtc);

public sealed record MonitoringJobsPage(DateTime ObservedAtUtc, MonitoringJobsQuery Query,
    string Consistency, string Coverage, IReadOnlyList<MonitoringJobItem> Items, string? NextCursor);

public sealed record MonitoringJobsSummary(DateTime ObservedAtUtc, MonitoringJobsQuery Query,
    string Consistency, string PolicyVersion, string Coverage, long Total, long Queued,
    long Running, long RetryWait, long Deferred, long Completed, long Failed, long Unknown,
    long RecoveryDue, DateTime? OldestReadyAtUtc, double? OldestReadyAgeSeconds,
    DateTime? NextAvailableAtUtc, long CompletedInWindow, long FailedInWindow,
    string ThroughputBasis, double? CompletedPerHour, double? FailedPerHour,
    double? EstimatedDrainSeconds, string EstimateReason);

public sealed record MonitoringMetricCoverage(string Metric, long WithObservation, long Missing,
    long Fresh, long Stale, string FreshnessPolicy, long? LatestAtKnownCount);

public sealed record MonitoringCatalogCoverage(DateTime ObservedAtUtc, string Scope,
    string Source, string Consistency, string Coverage, long RetainedUniverseIds,
    long MultiOriginUniverseIds, long WithAnyObservation, long WithoutRetainedObservation,
    MonitoringMetricCoverage Ccu, MonitoringMetricCoverage Visits,
    MonitoringMetricCoverage Favorites, long FreshRising, long FreshEvaluatedNotRising,
    long UnknownOrStaleQualification, string QualificationPolicyVersion,
    string? FirstMeasurementJobStatus, IReadOnlyList<string> PartialReasonCodes);

public sealed record MonitoringRuntimeComponent(string Role, string? SourceId, bool? Expected,
    string ProcessState, string EvidenceKind, string StateReason,
    DateTime? LastHeartbeatUtc, DateTime? LastSuccessfulWorkUtc,
    DateTime? LastSuccessfulObservationUtc, DateTime? NextDueAtUtc)
{
    public Guid? InstanceId { get; init; }
    public DateTime? StartedAtUtc { get; init; }
    public DateTime? StoppedAtUtc { get; init; }
    public DateTime? LastSuccessfulCycleUtc { get; init; }
    public double? HeartbeatAgeSeconds { get; init; }
    public double? HeartbeatThresholdSeconds { get; init; }
    public string Readiness { get; init; } = "unknown";
    public string? LastErrorCode { get; init; }
    public string? ExpectationReason { get; init; }
    public DateTime? ExpectationExpiresAtUtc { get; init; }
}

public sealed record MonitoringRuntimeReport(DateTime ObservedAtUtc, string Coverage,
    string PolicyVersion, string ProfileScope, IReadOnlyList<string> PartialReasonCodes,
    IReadOnlyList<MonitoringRuntimeComponent> Components);
