namespace Roblox.Trends.Application.Monitoring;

public sealed record MonitoringAlertsQuery(string Status = "all", string? Severity = null,
    string? RuleCode = null, string? SourceId = null, int Limit = 50, string? Cursor = null,
    string? WorkerRole = null, Guid? WorkerInstanceId = null);
