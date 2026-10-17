namespace Roblox.Trends.Infrastructure.Cache;

public interface IRedisSnapshotCache
{
	Task<byte[]?> GetAsync(string key, CancellationToken cancellationToken);
	Task SetAsync(string key, byte[] value, TimeSpan timeToLive, CancellationToken cancellationToken);
	Task DeleteAsync(string key, CancellationToken cancellationToken);
}
