namespace Roblox.Trends.Application.Persistence;

public interface IRetentionCleanup
{
	Task<IReadOnlyDictionary<string, int>> DeleteExpiredAsync(int batchSize, CancellationToken cancellationToken);
}
