namespace Roblox.Trends.Application.Discovery;

/// <summary>Known retained UniverseIds before inserting new discovery origins.</summary>
public interface IDiscoveryCatalogOverlapReader
{
	Task<IReadOnlySet<long>> ReadKnownUniverseIdsAsync(IReadOnlyCollection<long> universeIds,
		CancellationToken cancellationToken);
}
