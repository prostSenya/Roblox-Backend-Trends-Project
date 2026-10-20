namespace Roblox.Trends.Application.Monitoring;

public sealed record MonitoringEventItem(
    long EventId, int SchemaVersion, string Kind, string Severity, string ReasonCode,
    DateTime OccurredAtUtc, DateTime RecordedAtUtc, string? SourceId,
    long? UniverseId, Guid? JobId, Guid? RunId, int? AttemptNumber,
    string? CorrelationId);
