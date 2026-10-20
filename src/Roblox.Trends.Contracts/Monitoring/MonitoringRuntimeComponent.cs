namespace Roblox.Trends.Application.Monitoring;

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
