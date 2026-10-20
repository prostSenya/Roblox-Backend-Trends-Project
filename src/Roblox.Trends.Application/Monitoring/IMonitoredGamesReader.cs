using Roblox.Trends.Application.Growth;

namespace Roblox.Trends.Application.Monitoring;

/// <summary>
/// Read-only, retained-evidence catalog. FirstSeen is the first retained discovery occurrence,
/// not a lifetime discovery date; Unmeasured means no retained compatible observation.
/// </summary>
public interface IMonitoredGamesReader
{
    Task<MonitoredGamesPage> BrowseAsync(MonitoredGamesQuery query, CancellationToken cancellationToken);
}

public sealed record MonitoredGamesQuery(
    string Source = "all", string? Search = null, string Mode = "all", string Qualification = "all",
    string Measurement = "all", string SortBy = "last_discovered", int Limit = 50, string? Cursor = null);

public sealed record MonitoredGameMetric(string Key, string Unit, decimal? Value,
    DateTime? ObservedAtUtc, string Availability, string Freshness, GrowthWindow? Window1Day,
    GrowthWindow? Window3Days, GrowthWindow? Window7Days);

public sealed record MonitoredGameItem(long UniverseId, long? RootPlaceId, string? Name,
    IReadOnlyList<string> DiscoverySources, long RetainedOriginCount,
    DateTime FirstRetainedSeenAtUtc, DateTime LastDiscoverySeenAtUtc,
    DateTime? LastRetainedMeasurementAtUtc, string MeasurementState,
    string MonitoringMode, string MonitoringModeReason, DateTime? NextDueAtUtc,
    string Qualification, string QualificationReason, string QualificationPolicyVersion,
    MonitoredGameMetric Ccu, MonitoredGameMetric Visits);

public sealed record MonitoredGamesPage(DateTime AsOfUtc, DateTime CursorExpiresAtUtc,
    string Scope, string Consistency, string PolicyVersion, MonitoredGamesQuery Query,
    IReadOnlyList<MonitoredGameItem> Items, bool HasMore, string? NextCursor,
    IReadOnlyList<string> PartialReasonCodes);

public sealed class MonitoredGamesCursorExpiredException : Exception
{
    public MonitoredGamesCursorExpiredException() : base("The retained-evidence pagination cursor has expired; restart from page one.") { }
}
