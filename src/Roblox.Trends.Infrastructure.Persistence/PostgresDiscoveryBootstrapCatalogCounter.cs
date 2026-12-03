using Roblox.Trends.Application.Discovery;

namespace Roblox.Trends.Infrastructure.Persistence;

/// <summary>Counts retained, already persisted identities rather than source memberships.</summary>
public sealed class PostgresDiscoveryBootstrapCatalogCounter(TrendsDbContext db) : IDiscoveryBootstrapCatalogCounter
{
    public async Task<long> CountLiveUniverseIdsAsync(CancellationToken cancellationToken)
    {
        await using var command = await PostgresCommands.CreateAsync(db, """
            SELECT COUNT(DISTINCT universe_id)
            FROM discovery_origins
            WHERE expires_at_utc > statement_timestamp()
                AND persisted_at_utc <= statement_timestamp()
            """, cancellationToken);
        return (long)(await command.ExecuteScalarAsync(cancellationToken))!;
    }
}
