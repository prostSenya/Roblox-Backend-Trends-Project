namespace Roblox.Trends.Application.Monitoring;

public sealed record MonitoringAlertItem(Guid IncidentId, string AlertKey, string RuleCode,
    string PolicyVersion, string Severity, string State, string ReasonCode,
    string EvidenceKind, Guid? JobId, string? JobType, string? SourceId,
    DateTime OpenedAtUtc, DateTime LastConfirmedAtUtc, DateTime LastEvaluatedAtUtc,
    DateTime? ResolvedAtUtc, string? ResolutionCode, DateTime ExpiresAtUtc,
    string NextAction, string Confidence, Guid? WorkerInstanceId, string? WorkerRole);
