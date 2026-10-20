namespace Roblox.Trends.Application.Monitoring;

public sealed record MonitoringFreshnessPage(DateTime ObservedAtUtc, string Coverage,
    string PolicyVersion, string ScheduleEvidenceKind, int FreshnessHours,
    IReadOnlyList<string> Limitations, IReadOnlyList<MonitoringGameFreshness> Items,
    long? NextAfterUniverseId);
