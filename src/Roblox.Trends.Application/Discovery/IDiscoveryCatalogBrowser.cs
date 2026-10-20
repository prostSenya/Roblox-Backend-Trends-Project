namespace Roblox.Trends.Application.Discovery;

/// <summary>Server-side browse/filter/sort over retained sources and fresh monitoring evidence.</summary>
public sealed record DiscoveryBrowseFilter(
    string Source = "all", decimal? MinCcu = null, string Qualification = "all",
    string SortBy = "last_seen", int Page = 1, int PageSize = 25,
    string? Search = null, string? Genre = null, string? Mode = null);

public sealed record DiscoveryBrowseItem(long UniverseId, string? Name, string? Genre,
    DateTime FirstSeenAtUtc, DateTime LastSeenAtUtc, long OriginCount,
    decimal? LatestCcu, DateTime? CcuObservedAtUtc, decimal? CcuGrowthPercent,
    decimal? VisitsPerDay, string Qualification, string? MonitoringMode);

public sealed record DiscoveryBrowsePage(DiscoveryBrowseFilter Filter, long Total,
    string Coverage, string GrowthSortSemantics, IReadOnlyList<DiscoveryBrowseItem> Items);

public interface IDiscoveryCatalogBrowser
{
    Task<DiscoveryBrowsePage> BrowseAsync(DiscoveryBrowseFilter filter, CancellationToken cancellationToken);
}
