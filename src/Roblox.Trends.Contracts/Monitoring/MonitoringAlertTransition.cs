namespace Roblox.Trends.Application.Monitoring;

public sealed record MonitoringAlertTransition(Guid TransitionId, string Kind, string ReasonCode,
    DateTime RecordedAtUtc);
