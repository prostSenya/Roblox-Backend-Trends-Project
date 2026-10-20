namespace Roblox.Trends.Application.Monitoring;

public sealed record MonitoringRuntimeReport(DateTime ObservedAtUtc, string Coverage,
    string PolicyVersion, string ProfileScope, IReadOnlyList<string> PartialReasonCodes,
    IReadOnlyList<MonitoringRuntimeComponent> Components);
