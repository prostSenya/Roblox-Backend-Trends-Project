namespace Roblox.Trends.Application.Discovery;

public sealed record DiscoveryBrowseItem(long UniverseId, string? Name, string? Genre,
    DateTime FirstSeenAtUtc, DateTime LastSeenAtUtc, long OriginCount,
    decimal? LatestCcu, DateTime? CcuObservedAtUtc, decimal? CcuGrowthPercent,
    decimal? VisitsPerDay, string Qualification, string? MonitoringMode);
