namespace Roblox.Trends.Application.Persistence;

public interface IGameMetadataFreshnessReader
{
    Task<DateTime?> GetObservedAtAsync(long universeId, CancellationToken cancellationToken);
}
