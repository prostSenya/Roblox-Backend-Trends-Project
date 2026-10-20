using System.Globalization;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Growth;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Desktop.Networking;

// Server-owned DTOs are snapshotted byte-for-byte in Roblox.Trends.ServerContracts.
// This client owns only request construction and read-only transport.
internal interface IDiscoveryCatalogClient
{
    Task<ApiReadResult<DiscoveryBrowsePage>> BrowseAsync(DiscoveryBrowseFilter filter, CancellationToken cancellationToken);
    Task<ApiReadResult<GameDetailsDto>> GetGameAsync(long universeId, CancellationToken cancellationToken);
    Task<ApiReadResult<DiscoveryOriginsResponse>> GetOriginsAsync(long universeId, CancellationToken cancellationToken);
    Task<ApiReadResult<GameGrowthReport>> GetGrowthAsync(long universeId, CancellationToken cancellationToken);
    Task<ApiReadResult<GrowthHistoryPage>> GetHistoryAsync(long universeId, string metric,
        DateTime? asOfUtc, DateTime? beforeObservedAtUtc, Guid? beforeId, CancellationToken cancellationToken);
}

// The origins endpoint returns an anonymous JSON envelope, not a server-published DTO.
// The content items below are the exact server-owned DiscoveryOrigin type.
internal sealed record DiscoveryOriginsResponse(long UniverseId, IReadOnlyList<DiscoveryOrigin> Items,
    bool MoreMayExist, string? Note);

// Client-only bounded aggregate of exact server GrowthHistoryPoint records.
internal sealed record MetricHistorySeries(string Metric, DateTime AsOfUtc,
    IReadOnlyList<GrowthHistoryPoint> Points, bool Truncated);

internal sealed class DiscoveryCatalogClient(IBackendReadClient readClient) : IDiscoveryCatalogClient
{
    public Task<ApiReadResult<DiscoveryBrowsePage>> BrowseAsync(
        DiscoveryBrowseFilter filter, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(filter.Page, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(filter.Page, 10000);
        ArgumentOutOfRangeException.ThrowIfLessThan(filter.PageSize, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(filter.PageSize, 100);
        string route = "api/v1/roblox/discovery/candidates/search";
        var args = new List<string>
        {
            Field("source", filter.Source),
            Field("qualification", filter.Qualification),
            Field("sortBy", filter.SortBy),
            Field("page", filter.Page.ToString(CultureInfo.InvariantCulture)),
            Field("pageSize", filter.PageSize.ToString(CultureInfo.InvariantCulture))
        };
        if (filter.MinCcu.HasValue)
            args.Add(Field("minCcu", filter.MinCcu.Value.ToString(CultureInfo.InvariantCulture)));
        if (!string.IsNullOrWhiteSpace(filter.Search))
            args.Add(Field("search", filter.Search.Trim()));
        if (!string.IsNullOrWhiteSpace(filter.Genre))
            args.Add(Field("genre", filter.Genre.Trim()));
        if (!string.IsNullOrWhiteSpace(filter.Mode))
            args.Add(Field("mode", filter.Mode));
        return readClient.GetAsync<DiscoveryBrowsePage>(route + "?" + string.Join("&", args), cancellationToken);
    }

    public Task<ApiReadResult<GameDetailsDto>> GetGameAsync(long universeId, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(universeId);
        return readClient.GetAsync<GameDetailsDto>(
            $"api/v1/games/{universeId.ToString(CultureInfo.InvariantCulture)}", cancellationToken);
    }

    public Task<ApiReadResult<DiscoveryOriginsResponse>> GetOriginsAsync(long universeId, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(universeId);
        return readClient.GetAsync<DiscoveryOriginsResponse>(
            $"api/v1/roblox/discovery/candidates/{universeId.ToString(CultureInfo.InvariantCulture)}/origins?limit=25",
            cancellationToken);
    }

    public Task<ApiReadResult<GameGrowthReport>> GetGrowthAsync(long universeId, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(universeId);
        return readClient.GetAsync<GameGrowthReport>(
            $"api/v1/roblox/growth/games/{universeId.ToString(CultureInfo.InvariantCulture)}", cancellationToken);
    }

    public Task<ApiReadResult<GrowthHistoryPage>> GetHistoryAsync(long universeId, string metric,
        DateTime? asOfUtc, DateTime? beforeObservedAtUtc, Guid? beforeId, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(universeId);
        if (metric is not ("ccu" or "visits"))
            throw new ArgumentException("Expected ccu or visits.", nameof(metric));
        if (beforeObservedAtUtc.HasValue != beforeId.HasValue)
            throw new ArgumentException("Both history cursor fields are required.");
        string route = $"api/v1/roblox/growth/games/{universeId.ToString(CultureInfo.InvariantCulture)}/history?metric={metric}&limit=100";
        if (asOfUtc.HasValue)
            route += "&asOfUtc=" + Uri.EscapeDataString(asOfUtc.Value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
        if (beforeObservedAtUtc.HasValue)
        {
            route += "&beforeObservedAtUtc=" + Uri.EscapeDataString(beforeObservedAtUtc.Value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
            route += "&beforeId=" + Uri.EscapeDataString(beforeId!.Value.ToString());
        }
        return readClient.GetAsync<GrowthHistoryPage>(route, cancellationToken);
    }

    private static string Field(string name, string value) =>
        Uri.EscapeDataString(name) + "=" + Uri.EscapeDataString(value);
}
