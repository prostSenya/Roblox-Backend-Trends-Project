namespace Roblox.Trends.Application.Monitoring;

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
