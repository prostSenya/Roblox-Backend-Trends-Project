using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application.Persistence;

namespace Roblox.Trends.Infrastructure.Persistence;

public sealed class PostgresGameMetadataFreshnessReader(TrendsDbContext db) : IGameMetadataFreshnessReader
{
    public Task<DateTime?> GetObservedAtAsync(long universeId, CancellationToken cancellationToken) =>
        db.Games.AsNoTracking().Where(game => game.UniverseId == universeId)
            .Select(game => game.MetadataObservedAtUtc).SingleOrDefaultAsync(cancellationToken);
}
