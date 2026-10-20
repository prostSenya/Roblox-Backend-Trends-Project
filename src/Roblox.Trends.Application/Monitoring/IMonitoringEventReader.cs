namespace Roblox.Trends.Application.Monitoring;

/// <summary>Immutable fact stream. It begins at the first deployment of the event migration;
/// earlier job/measurement history cannot be reconstructed from current rows.</summary>
public interface IMonitoringEventReader
{
    Task<MonitoringEventPage> ReadAsync(MonitoringEventsQuery query, CancellationToken cancellationToken);
}

public sealed class MonitoringEventCursorExpiredException : Exception
{
    public MonitoringEventCursorExpiredException() : base("Monitoring event cursor is outside the retained history; resync is required.") { }
}
