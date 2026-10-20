namespace Roblox.Trends.Application.Monitoring;

public sealed record MonitoringAlertsPage(DateTime ObservedAtUtc, string Coverage,
    string PolicyVersion, DateTime? LastEvaluationAtUtc, string EvaluationStatus,
    IReadOnlyList<string> UnsupportedEvidence, IReadOnlyList<MonitoringAlertItem> Items,
    string? NextCursor);
