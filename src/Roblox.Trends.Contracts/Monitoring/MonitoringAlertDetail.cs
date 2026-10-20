namespace Roblox.Trends.Application.Monitoring;

public sealed record MonitoringAlertDetail(MonitoringAlertItem Incident,
    IReadOnlyList<MonitoringAlertTransition> Transitions);
