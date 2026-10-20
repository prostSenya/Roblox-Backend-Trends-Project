namespace Roblox.Trends.Application.Monitoring;

public sealed record MonitoringEventPage(
    DateTime ObservedAtUtc, DateTime? HistoryAvailableFromUtc, bool EarlierHistoryUnknown,
    string Coverage, string Order, long WatermarkId, IReadOnlyList<MonitoringEventItem> Items,
    string? NextCursor, string? PollCursor, bool HasMore, bool RetentionBoundaryReached);
