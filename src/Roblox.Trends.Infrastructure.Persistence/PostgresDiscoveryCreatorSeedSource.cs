using Roblox.Trends.Application.Discovery;

namespace Roblox.Trends.Infrastructure.Persistence;

/// <summary>
/// Only typed, retained Search/Recommendations owner evidence. Unknown-type Search creators
/// are deliberately excluded; no user/group heuristic is applied.
/// </summary>
public sealed class PostgresDiscoveryCreatorSeedSource(TrendsDbContext db) : IDiscoveryCreatorSeedSource
{
    public async Task<IReadOnlyList<DiscoveryCreatorSeed>> ReadTypedCreatorsAsync(int limit,
        CancellationToken cancellationToken)
    {
        if (limit is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(limit));
        var seeds = new List<DiscoveryCreatorSeed>();
        await using var command = await PostgresCommands.CreateAsync(db, """
            WITH typed AS (
                SELECT universe_id, origin_key, fetched_at_utc,
                    evidence_json->>'CreatorKind' AS creator_kind,
                    CASE WHEN evidence_json->>'CreatorId' ~ '^[1-9][0-9]{0,17}$'
                        THEN (evidence_json->>'CreatorId')::bigint END AS creator_id
                FROM discovery_origins
                WHERE expires_at_utc > clock_timestamp()
                    AND persisted_at_utc <= clock_timestamp()
                    AND source_id IN ('roblox_search', 'roblox_recommendations')
                    AND evidence_json->>'CreatorKind' IN ('User', 'Group')
            ), ranked AS (
                SELECT DISTINCT ON (creator_kind, creator_id)
                    creator_kind, creator_id, universe_id, origin_key, fetched_at_utc
                FROM typed WHERE creator_id > 0
                ORDER BY creator_kind, creator_id, fetched_at_utc DESC, universe_id
            )
            SELECT creator_kind, creator_id, universe_id, origin_key, fetched_at_utc
            FROM ranked ORDER BY fetched_at_utc DESC, creator_kind, creator_id
            LIMIT @limit
            """, cancellationToken, ("limit", limit));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            DiscoveryCreatorKind kind = reader.GetString(0) == "Group"
                ? DiscoveryCreatorKind.Group : DiscoveryCreatorKind.User;
            seeds.Add(new DiscoveryCreatorSeed(kind, reader.GetInt64(1), reader.GetInt64(2),
                reader.GetString(3), reader.GetDateTime(4)));
        }
        return seeds;
    }
}
