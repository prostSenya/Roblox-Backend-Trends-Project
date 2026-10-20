namespace Roblox.Trends.Application.Discovery;

public sealed record DiscoveryBrowsePage(DiscoveryBrowseFilter Filter, long Total,
    string Coverage, string GrowthSortSemantics, IReadOnlyList<DiscoveryBrowseItem> Items);
