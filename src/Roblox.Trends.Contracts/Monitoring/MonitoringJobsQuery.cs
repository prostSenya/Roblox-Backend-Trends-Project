namespace Roblox.Trends.Application.Monitoring;

public sealed record MonitoringJobsQuery(string? SourceId, string? JobType, string? Phase,
    DateTime FromUtc, DateTime ToUtc, int Limit = 50, string? Cursor = null);
