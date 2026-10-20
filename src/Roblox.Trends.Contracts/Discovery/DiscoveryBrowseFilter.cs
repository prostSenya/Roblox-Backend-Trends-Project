namespace Roblox.Trends.Application.Discovery;

/// <summary>Server-side browse/filter/sort over retained sources and fresh monitoring evidence.</summary>
public sealed record DiscoveryBrowseFilter(
    string Source = "all", decimal? MinCcu = null, string Qualification = "all",
    string SortBy = "last_seen", int Page = 1, int PageSize = 25,
    string? Search = null, string? Genre = null, string? Mode = null);
