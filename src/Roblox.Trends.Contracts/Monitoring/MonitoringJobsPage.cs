namespace Roblox.Trends.Application.Monitoring;

public sealed record MonitoringJobsPage(DateTime ObservedAtUtc, MonitoringJobsQuery Query,
    string Consistency, string Coverage, IReadOnlyList<MonitoringJobItem> Items, string? NextCursor);
