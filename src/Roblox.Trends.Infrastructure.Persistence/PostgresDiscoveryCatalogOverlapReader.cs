using Roblox.Trends.Application.Discovery;

namespace Roblox.Trends.Infrastructure.Persistence;

/// <summary>Bounded retained-catalog overlap (not a lifetime novelty guarantee).</summary>
public sealed class PostgresDiscoveryCatalogOverlapReader(TrendsDbContext db) : IDiscoveryCatalogOverlapReader
{
	public async Task<IReadOnlySet<long>> ReadKnownUniverseIdsAsync(IReadOnlyCollection<long> universeIds,
		CancellationToken cancellationToken)
	{
		if (universeIds.Count > 100 || universeIds.Any(id => id <= 0))
		{
			throw new ArgumentOutOfRangeException(nameof(universeIds));
		}
		if (universeIds.Count == 0)
		{
			return new HashSet<long>();
		}
		var known = new HashSet<long>();
		await using var command = await PostgresCommands.CreateAsync(db, """
			SELECT DISTINCT universe_id FROM discovery_origins
			WHERE universe_id = ANY(@ids) AND expires_at_utc > statement_timestamp()
			    AND persisted_at_utc <= statement_timestamp()
			""", cancellationToken, ("ids", universeIds.ToArray()));
		await using var reader = await command.ExecuteReaderAsync(cancellationToken);
		while (await reader.ReadAsync(cancellationToken))
		{
			known.Add(reader.GetInt64(0));
		}
		return known;
	}
}
