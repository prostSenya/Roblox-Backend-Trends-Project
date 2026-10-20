using Roblox.Trends.Application.Discovery;

namespace Roblox.Trends.Infrastructure.Persistence;

/// <summary>Only previously retained evidence; no Roblox network access or inferred current metadata.</summary>
public sealed class PostgresDiscoveryQuerySeedSource(TrendsDbContext db) : IDiscoveryQuerySeedSource
{
	public async Task<IReadOnlyList<DiscoveryQuerySeed>> ReadRetainedSeedsAsync(int limit, CancellationToken cancellationToken)
	{
		if (limit is < 1 or > 500) throw new ArgumentOutOfRangeException(nameof(limit));
		var seeds = new List<DiscoveryQuerySeed>();
		await using var command = await PostgresCommands.CreateAsync(db, """
			WITH ranked AS (
			    SELECT DISTINCT ON (universe_id)
			        universe_id, evidence_json->>'Name' AS title,
			        evidence_json->>'Genre' AS genre, origin_key, fetched_at_utc,
			        expires_at_utc, source_id, query_text
			    FROM discovery_origins
			    WHERE expires_at_utc > clock_timestamp() AND persisted_at_utc <= clock_timestamp()
			        AND source_id IN ('roblox_charts','roblox_search','roblox_recommendations')
			        AND length(evidence_json->>'Name') BETWEEN 3 AND 120
			    ORDER BY universe_id, fetched_at_utc DESC, origin_key
			)
			SELECT universe_id,title,genre,origin_key,fetched_at_utc,expires_at_utc,source_id,query_text
			FROM ranked ORDER BY fetched_at_utc DESC, universe_id LIMIT @limit
			""", cancellationToken, ("limit", limit));
		await using var reader = await command.ExecuteReaderAsync(cancellationToken);
		while (await reader.ReadAsync(cancellationToken))
			seeds.Add(new DiscoveryQuerySeed(reader.GetInt64(0), reader.GetString(1),
				reader.IsDBNull(2) ? null : reader.GetString(2), reader.GetString(3).Trim(),
				reader.GetDateTime(4), reader.GetDateTime(5), reader.GetString(6),
				reader.IsDBNull(7) ? null : reader.GetString(7)));
		return seeds;
	}
}
