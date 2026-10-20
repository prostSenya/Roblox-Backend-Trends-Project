namespace Roblox.Trends.Application.Monitoring;

public sealed record MonitoringJobItem(Guid JobId, string JobType, string? SourceId, string Status,
    string Phase, string PhaseReason, string LeaseState, int Priority, int AttemptCount,
    int MaxAttempts, DateTime PersistedAtUtc, DateTime AvailableAtUtc, DateTime? StartedAtUtc,
    DateTime? FinishedAtUtc, DateTime? LeaseExpiresAtUtc, Guid? ResultId, string? ErrorCode,
    DateTime ExpiresAtUtc);
