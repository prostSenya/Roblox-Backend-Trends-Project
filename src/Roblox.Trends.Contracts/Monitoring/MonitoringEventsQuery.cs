namespace Roblox.Trends.Application.Monitoring;

public sealed record MonitoringEventsQuery(
    string? Kind, string? SourceId, long? UniverseId, Guid? JobId, Guid? RunId,
    int Limit = 50, string? Cursor = null);
