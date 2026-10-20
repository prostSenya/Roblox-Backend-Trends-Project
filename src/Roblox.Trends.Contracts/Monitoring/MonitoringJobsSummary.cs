namespace Roblox.Trends.Application.Monitoring;

public sealed record MonitoringJobsSummary(DateTime ObservedAtUtc, MonitoringJobsQuery Query,
    string Consistency, string PolicyVersion, string Coverage, long Total, long Queued,
    long Running, long RetryWait, long Deferred, long Completed, long Failed, long Unknown,
    long RecoveryDue, DateTime? OldestReadyAtUtc, double? OldestReadyAgeSeconds,
    DateTime? NextAvailableAtUtc, long CompletedInWindow, long FailedInWindow,
    string ThroughputBasis, double? CompletedPerHour, double? FailedPerHour,
    double? EstimatedDrainSeconds, string EstimateReason);
