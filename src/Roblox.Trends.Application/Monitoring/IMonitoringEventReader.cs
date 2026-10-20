namespace Roblox.Trends.Application.Monitoring;

/// <summary>Immutable fact stream. It begins at the first deployment of the event migration;
/// earlier job/measurement history cannot be reconstructed from current rows.</summary>
public interface IMonitoringEventReader
{
    Task<MonitoringEventPage> ReadAsync(MonitoringEventsQuery query, CancellationToken cancellationToken);
}

public sealed record MonitoringEventsQuery(
    string? Kind, string? SourceId, long? UniverseId, Guid? JobId, Guid? RunId,
    int Limit = 50, string? Cursor = null);

public sealed record MonitoringEventItem(
    long EventId, int SchemaVersion, string Kind, string Severity, string ReasonCode,
    DateTime OccurredAtUtc, DateTime RecordedAtUtc, string? SourceId,
    long? UniverseId, Guid? JobId, Guid? RunId, int? AttemptNumber,
    string? CorrelationId);

public sealed record MonitoringEventPage(
    DateTime ObservedAtUtc, DateTime? HistoryAvailableFromUtc, bool EarlierHistoryUnknown,
    string Coverage, string Order, long WatermarkId, IReadOnlyList<MonitoringEventItem> Items,
    string? NextCursor, string? PollCursor, bool HasMore, bool RetentionBoundaryReached);

public sealed class MonitoringEventCursorExpiredException : Exception
{
    public MonitoringEventCursorExpiredException() : base("Monitoring event cursor is outside the retained history; resync is required.") { }
}
