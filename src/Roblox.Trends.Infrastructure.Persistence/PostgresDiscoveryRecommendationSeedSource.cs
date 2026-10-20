using Roblox.Trends.Application.Discovery;

namespace Roblox.Trends.Infrastructure.Persistence;

/// <summary>
/// Most recently observed unique Universe IDs, NOT smallest IDs, highest popularity or a guess
/// about mean daily CCU. Missing titles are allowed for recommendation exploration.
/// </summary>
public sealed class PostgresDiscoveryRecommendationSeedSource(TrendsDbContext db)
    : IDiscoveryRecommendationSeedSource
{
    public async Task<IReadOnlyList<long>> ReadRecentUniverseIdsAsync(int limit,
        CancellationToken cancellationToken)
    {
        if (limit is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(limit));
        var seeds = new List<long>();
        await using var command = await PostgresCommands.CreateAsync(db, """
            SELECT universe_id FROM discovery_origins
            WHERE expires_at_utc > clock_timestamp() AND persisted_at_utc <= clock_timestamp()
                AND source_id IN ('roblox_charts','roblox_search','roblox_recommendations','roblox_developer')
            GROUP BY universe_id
            ORDER BY MAX(fetched_at_utc) DESC, universe_id
            LIMIT @limit
            """, cancellationToken, ("limit", limit));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) seeds.Add(reader.GetInt64(0));
        return seeds;
    }
}
