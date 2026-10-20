namespace Roblox.Trends.Application.Discovery;

/// <summary>Source-neutral handoff for future Search, recommendations and monitoring 18/B.</summary>
public interface IDiscoveryCatalog
{
	Task<int> IngestAsync(IReadOnlyList<DiscoveryOrigin> origins, DateTime? sourceExpiresAtUtc, CancellationToken cancellationToken);
	Task<int> ImportRetainedChartsAsync(int maximumRuns, CancellationToken cancellationToken);
	Task<IReadOnlyList<DiscoveryCandidate>> ListCandidatesAsync(int limit, long? afterUniverseId, CancellationToken cancellationToken);
	Task<DiscoveryCatalogCounts> CountAsync(DateTime fromUtc, DateTime untilUtc, CancellationToken cancellationToken);
	Task<IReadOnlyList<DiscoveryOrigin>> GetOriginsAsync(long universeId, int limit, CancellationToken cancellationToken);
}
