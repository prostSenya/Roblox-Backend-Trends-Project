using StackExchange.Redis;

namespace Roblox.Trends.Infrastructure.Cache;

public sealed class RedisSnapshotCache : IRedisSnapshotCache
{
	private const int MaximumPayloadBytes = 1024 * 1024;
	private static readonly TimeSpan s_operationTimeout = TimeSpan.FromSeconds(1);
	private readonly IDatabase _database;

	public RedisSnapshotCache(IConnectionMultiplexer connection)
	{
		ArgumentNullException.ThrowIfNull(connection);
		_database = connection.GetDatabase();
	}

	public async Task<byte[]?> GetAsync(string key, CancellationToken cancellationToken)
	{
		cancellationToken.ThrowIfCancellationRequested();
		RedisValue value = await _database.StringGetAsync(key).WaitAsync(s_operationTimeout, cancellationToken);
		byte[]? payload = (byte[]?)value;
		return payload is { Length: <= MaximumPayloadBytes } ? payload : null;
	}

	public async Task SetAsync(string key, byte[] value, TimeSpan timeToLive, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(value);
		cancellationToken.ThrowIfCancellationRequested();
		if (value.Length > MaximumPayloadBytes || timeToLive <= TimeSpan.Zero)
		{
			return;
		}

		await _database.StringSetAsync(key, value, timeToLive).WaitAsync(s_operationTimeout, cancellationToken);
	}

	public async Task DeleteAsync(string key, CancellationToken cancellationToken)
	{
		cancellationToken.ThrowIfCancellationRequested();
		await _database.KeyDeleteAsync(key).WaitAsync(s_operationTimeout, cancellationToken);
	}
}
