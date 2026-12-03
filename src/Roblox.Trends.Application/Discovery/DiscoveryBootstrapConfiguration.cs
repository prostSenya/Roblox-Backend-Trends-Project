namespace Roblox.Trends.Application.Discovery;

/// <summary>A single finite Search pool; restarting a worker does not renew its deadline.</summary>
public sealed record DiscoveryBootstrapConfiguration(DateTime StartedAtUtc, DateTime EndsAtUtc,
	IReadOnlyList<string> Queries, int MaximumCatalogGames = 2500, int PagesPerQuery = 2);

/// <summary>Counts retained, currently visible Universe IDs rather than accumulated discovery paths.</summary>
public interface IDiscoveryBootstrapCatalogCounter
{
	Task<long> CountLiveUniverseIdsAsync(CancellationToken cancellationToken);
}
