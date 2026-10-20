namespace Roblox.Trends.Application.Monitoring;

/// <summary>Explicit configuration only; not evidence of a running supervisor or a child process.
/// A declaration expires at its configured UTC instant and never alone proves `missing`.</summary>
public sealed record ExpectedWorkerDeclaration(string Role, string? SourceId, DateTime ExpiresAtUtc);

public sealed record MonitoringExpectedWorkersPolicy(IReadOnlyList<ExpectedWorkerDeclaration> Declarations)
{
    public static MonitoringExpectedWorkersPolicy Empty { get; } = new([]);
}

public sealed record MonitoringFreshnessQuery(string? Mode = null, int Limit = 50,
    long? AfterUniverseId = null);

/// <summary>`NextSchedulerCheckAtUtc` is an old decision's scheduling checkpoint,
/// NOT an observation deadline. A passed checkpoint is never by itself an incident.</summary>
public sealed record MonitoringGameFreshness(long UniverseId, string Mode,
    DateTime SnapshotPersistedAtUtc, string QualificationPolicyVersion,
    DateTime NextSchedulerCheckAtUtc, string SchedulerCheckpointState,
    DateTime? LatestCcuObservedAtUtc, DateTime? LatestVisitsObservedAtUtc,
    DateTime? LatestMetricObservedAtUtc, double? MetricAgeHours,
    string ObservationFreshnessState, string EvidenceReason)
{
    // An independent, explicitly scheduled collection-job obligation, if present.
    // Not derived from the candidate scheduler checkpoint.
    public Guid? LastScheduledJobId { get; init; }
    public DateTime? ObservationDeadlineUtc { get; init; }
    public string? ObservationDeadlineState { get; init; }
    public bool? BothMetricsPersistedForJob { get; init; }
}

public sealed record MonitoringFreshnessPage(DateTime ObservedAtUtc, string Coverage,
    string PolicyVersion, string ScheduleEvidenceKind, int FreshnessHours,
    IReadOnlyList<string> Limitations, IReadOnlyList<MonitoringGameFreshness> Items,
    long? NextAfterUniverseId);
